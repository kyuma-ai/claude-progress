// Claude Code の状態を読み取る側。読むだけで、Claude のファイルには何も書かない。
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace ClaudeProgress
{
    static class Json
    {
        public static Dictionary<string, object> Parse(string s)
        {
            var j = new JavaScriptSerializer { MaxJsonLength = int.MaxValue, RecursionLimit = 200 };
            return j.DeserializeObject(s) as Dictionary<string, object>;
        }
        public static object Get(object o, string key)
        {
            var d = o as Dictionary<string, object>; object v;
            return d != null && d.TryGetValue(key, out v) ? v : null;
        }
        public static string Str(object o, string key)
        {
            var v = Get(o, key);
            return v == null ? null : Convert.ToString(v, CultureInfo.InvariantCulture);
        }
        public static double? Num(object o, string key)
        {
            double d; var s = Str(o, key);
            return s != null && double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out d) ? d : (double?)null;
        }
        public static IEnumerable<object> List(object o, string key)
        {
            var v = Get(o, key) as object[];
            return v ?? new object[0];
        }
        public static string ReadShared(string path)
        {
            using (var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (var r = new StreamReader(f, Encoding.UTF8)) return r.ReadToEnd();
        }
        public static DateTime FromMs(double ms)
        {
            return new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddMilliseconds(ms).ToLocalTime();
        }
        /// ISO形式の日時、または1970年からの秒・ミリ秒
        public static DateTime? Time(object o, string key)
        {
            var n = Num(o, key);
            if (n.HasValue) return FromMs(n.Value > 1e11 ? n.Value : n.Value * 1000);
            DateTime t; var s = Str(o, key);
            return s != null && DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out t) ? t : (DateTime?)null;
        }
    }

    class Action1 { public string Id, Label; public DateTime At; public bool Asks; }

    enum State { Waiting, Busy, Background, Idle }

    /// 会話ログ(jsonl)を、増えた分だけ読み足していく
    class Transcript
    {
        readonly string path;
        long offset;
        public readonly List<Action1> Pending = new List<Action1>();
        public readonly Dictionary<string, Action1> Background = new Dictionary<string, Action1>();
        readonly HashSet<string> known = new HashSet<string>();
        public string Prompt;
        public bool Informed;   // 進捗ファイルを書く指示(CLAUDE.md)を読み込んでいるか
        static readonly Regex ResultId = new Regex("\"tool_use_id\":\"([^\"]+)\"", RegexOptions.Compiled);
        static readonly Regex TaskId = new Regex(@"<task-id>\s*(\w+)\s*</task-id>", RegexOptions.Compiled);
        static readonly Regex BgStart = new Regex(@"^\s*Command running in background with ID: (\w+)", RegexOptions.Compiled);
        static readonly Regex Reminder = new Regex(@"<system-reminder>.*?</system-reminder>", RegexOptions.Compiled | RegexOptions.Singleline);

        public Transcript(string path) { this.path = path; }

        public void Update()
        {
            using (var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                if (f.Length < offset) { offset = 0; Pending.Clear(); Background.Clear(); known.Clear(); }
                if (f.Length == offset) return;
                f.Position = offset;
                var chunk = new byte[1 << 20];
                var line = new MemoryStream();
                int n;
                while ((n = f.Read(chunk, 0, chunk.Length)) > 0)
                {
                    int from = 0;
                    for (int i = 0; i < n; i++)
                    {
                        if (chunk[i] != 10) continue;
                        line.Write(chunk, from, i - from);
                        offset += line.Length + 1;   // 書きかけの最後の行は次の回に回す
                        Row(Encoding.UTF8.GetString(line.GetBuffer(), 0, (int)line.Length));
                        line.SetLength(0);
                        from = i + 1;
                    }
                    line.Write(chunk, from, n - from);
                }
            }
        }

        void Row(string s)
        {
            string head = s.Length > 600 ? s.Substring(0, 600) : s;
            // CLAUDE.md を読み込むたびに(開いたとき、会話を圧縮したとき)、本文つきで1行残る
            if (!Informed && s.Contains("\"type\":\"instructions\"") && s.Contains("\"type\":\"attachment\"") && s.Contains("ClaudeProgress")) { Informed = true; return; }
            bool started = head.Contains("\"type\":\"call-started\"");
            bool user = !started && head.Contains("\"type\":\"user\"");
            bool queue = !started && !user && head.Contains("\"type\":\"queue-operation\"");
            bool turnEnd = !started && !user && !queue && head.Contains("\"subtype\":\"turn_duration\"");
            // 操作は本文の tool_use に全部載る。call-started は一部だけだが、先に書かれることがある
            bool reply = !started && !user && !queue && !turnEnd && s.Contains("\"type\":\"tool_use\"") && s.Contains("\"type\":\"assistant\"");
            if (!(started || user || queue || turnEnd || reply)) return;
            try
            {
                if (user && s.Length > 200000)   // 画像などの大きな結果は、どの操作の結果かだけ見る
                {
                    foreach (Match m in ResultId.Matches(s)) Finish(m.Groups[1].Value);
                    return;
                }
                var d = Json.Parse(s);
                if (started && Json.Str(d, "type") == "call-started") Started(Json.Str(d, "toolUseId"), Json.Str(d, "name"), Json.Get(d, "input"), Json.Time(d, "timestamp"));
                else if (reply && Json.Str(d, "type") == "assistant" && !true.Equals(Json.Get(d, "isSidechain")))
                {
                    foreach (var b in Json.List(Json.Get(d, "message"), "content"))
                        if (Json.Str(b, "type") == "tool_use") Started(Json.Str(b, "id"), Json.Str(b, "name"), Json.Get(b, "input"), Json.Time(d, "timestamp"));
                }
                else if (user && Json.Str(d, "type") == "user") User(d);
                else if (queue && Json.Str(d, "operation") == "enqueue") Text(Json.Str(d, "content"), true);
                else if (turnEnd) Pending.Clear();
            }
            catch (Exception) { }   // 読めない行は飛ばす(ログの形式は Claude Code の更新で変わりうる)
        }

        void Started(string id, string name, object input, DateTime? at)
        {
            if (id == null || !known.Add(id)) return;
            name = name ?? "";
            Pending.Add(new Action1
            {
                Id = id, Label = Labels.For(name, input), At = at ?? DateTime.Now,
                Asks = name == "AskUserQuestion" || name == "ExitPlanMode"
            });
        }

        void User(Dictionary<string, object> d)
        {
            if (true.Equals(Json.Get(d, "isSidechain")) || true.Equals(Json.Get(d, "isMeta"))) return;
            var content = Json.Get(Json.Get(d, "message"), "content");
            if (content is string) { Text((string)content, false); return; }
            var parts = content as object[];
            if (parts == null) return;
            foreach (var p in parts)
            {
                string type = Json.Str(p, "type");
                if (type == "text") Text(Json.Str(p, "text"), false);
                if (type != "tool_result") continue;
                string id = Json.Str(p, "tool_use_id");
                var a = Pending.FirstOrDefault(x => x.Id == id);
                var body = Json.Get(p, "content");
                string text = body as string ?? string.Join("\n", Json.List(p, "content").Select(x => Json.Str(x, "text") ?? ""));
                var m = BgStart.Match(text);
                if (m.Success)
                    Background[m.Groups[1].Value] = new Action1
                    {
                        Id = m.Groups[1].Value,
                        Label = a != null ? a.Label : "バックグラウンドの処理",
                        At = Json.Time(d, "timestamp") ?? DateTime.Now
                    };
                Finish(id);
            }
        }

        void Text(string t, bool queued)
        {
            if (string.IsNullOrWhiteSpace(t)) return;
            if (t.TrimStart().StartsWith("<task-notification>"))
            {
                foreach (Match m in TaskId.Matches(t)) Background.Remove(m.Groups[1].Value);
                return;
            }
            if (t.StartsWith("[Request interrupted")) { Pending.Clear(); return; }
            t = Reminder.Replace(t, "").Trim();
            if (t.Length == 0 || t.StartsWith("<") || t.StartsWith("This session is being continued from")) return;   // 内部の表記や、会話を圧縮したときの要約
            Prompt = Labels.OneLine(t, 300);
            if (!queued) Pending.Clear();
        }

        void Finish(string id) { if (id != null) known.Add(id); Pending.RemoveAll(x => x.Id == id); }
    }

    static class Labels
    {
        public static string OneLine(string s, int max)
        {
            s = Regex.Replace(s ?? "", @"\s+", " ").Trim();
            return s.Length > max ? s.Substring(0, max) + "…" : s;
        }
        public static string Waiting(string why)
        {
            if (why == null) return "確認を待っています";
            if (why == "dialog open") return "選択画面が開いています";
            if (why.Contains("permission") || why.Contains("approve")) return "許可の確認を待っています";
            return why;
        }
        static string FileOf(object input)
        {
            string p = Json.Str(input, "file_path") ?? Json.Str(input, "notebook_path") ?? "";
            return p.Substring(p.LastIndexOfAny(new[] { '\\', '/' }) + 1);
        }
        public static string For(string tool, object input)
        {
            switch (tool)
            {
                case "Bash":
                case "PowerShell": return OneLine(Json.Str(input, "description") ?? Json.Str(input, "command"), 160);
                case "Read": return "読む: " + FileOf(input);
                case "Write": return "作成: " + FileOf(input);
                case "Edit":
                case "NotebookEdit": return "編集: " + FileOf(input);
                case "Grep":
                case "Glob": return "検索: " + OneLine(Json.Str(input, "pattern"), 80);
                case "WebSearch": return "Web検索: " + OneLine(Json.Str(input, "query"), 80);
                case "WebFetch": return "Webを読む: " + OneLine(Json.Str(input, "url"), 80);
                case "Agent":
                case "Task": return "サブエージェント: " + OneLine(Json.Str(input, "description"), 80);
                case "Skill": return "スキル: " + Json.Str(input, "skill");
                case "ToolSearch": return "ツールの準備";
                case "AskUserQuestion": return "質問への回答を待っています";
                case "ExitPlanMode": return "計画の承認を待っています";
            }
            if (tool.StartsWith("mcp__"))
            {
                var p = tool.Substring(5).Split(new[] { "__" }, 2, StringSplitOptions.None);
                return p.Length == 2 ? p[0] + ": " + p[1] : tool;
            }
            return tool;
        }
    }

    class Step { public string Name, Status; public double? Fraction; }   // Fraction: 進行中で手がかりがないときは null

    class Job
    {
        public string Name, State, Note;   // State: 完了 / 計算中 / 停止 / 待機
        public double Fraction, Weight, LeftSec;
        public bool Live;   // プロセスが今も動いていると確かめられた
    }

    /// 進捗ファイル1つ分。書き方は README.md を参照
    class ProgressFile
    {
        public string Path, Title, Session, Note;
        public DateTime Written;
        public List<Step> Steps = new List<Step>();
        public List<Job> Jobs = new List<Job>();
        public double Fraction, LeftSec;
        public double? Told;   // Claude が書いた、全部終わるまでの見込み(書いた時点からの秒数)
        public bool Estimated, Done;

        public static string Norm(string s)
        {
            switch ((s ?? "").Trim().ToLowerInvariant())
            {
                case "done": case "completed": case "完了": return "完了";
                case "running": case "in_progress": case "進行中": return "進行中";
                case "error": case "failed": case "停止": return "停止";
                default: return "未着手";
            }
        }

        public static ProgressFile Load(string path, DateTime now)
        {
            var d = Json.Parse(Json.ReadShared(path));
            if (d == null) return null;
            var p = new ProgressFile
            {
                Path = path, Written = File.GetLastWriteTime(path), Session = Json.Str(d, "session"), Note = Json.Str(d, "note"), Told = Json.Num(d, "left_min") * 60,
                Title = Json.Str(d, "title") ?? System.IO.Path.GetFileNameWithoutExtension(path)
            };
            foreach (var s in Json.List(d, "steps"))
                p.Steps.Add(new Step { Name = Json.Str(s, "name") ?? "", Status = Norm(Json.Str(s, "status")), Fraction = Json.Num(s, "percent") / 100 });
            foreach (var j in Json.List(d, "jobs")) p.Jobs.Add(LoadJob(j, now));

            double total = p.Jobs.Sum(j => j.Weight);
            double jobs = total > 0 ? p.Jobs.Sum(j => j.Weight * j.Fraction) / total : 0;
            p.LeftSec = p.Jobs.Count > 0 ? p.Jobs.Max(j => j.LeftSec) : 0;
            // 工程ごとの%。進行中は、書かれた percent、なければ計算ジョブの平均。どちらもなければ「分からない」のままにする
            foreach (var s in p.Steps)
            {
                if (s.Status == "完了") s.Fraction = 1;
                else if (s.Status == "未着手") s.Fraction = 0;
                else if (s.Fraction == null && s.Status == "進行中" && total > 0) s.Fraction = jobs;
                if (s.Fraction != null && s.Status != "完了") s.Fraction = Math.Max(0, Math.Min(.99, s.Fraction.Value));
            }
            var percent = Json.Num(d, "percent");
            if (percent.HasValue) p.Fraction = percent.Value / 100;
            else if (p.Steps.Count == 0) { p.Fraction = jobs; p.Estimated = p.LeftSec > 0; }
            else
            {
                // 全体は工程ごとの%の平均。%の分からない進行中の工程は、半分まで進んだとみなす
                p.Fraction = p.Steps.Sum(s => s.Fraction ?? (s.Status == "進行中" ? .5 : 0)) / p.Steps.Count;
                p.Estimated = p.LeftSec > 0 && p.Steps.Any(s => s.Status == "進行中");
            }
            p.Fraction = Math.Max(0, Math.Min(1, p.Fraction));
            p.Done = p.Steps.Count > 0 ? p.Steps.All(s => s.Status == "完了") : p.Jobs.Count > 0 ? p.Jobs.All(j => j.State == "完了") : p.Fraction >= 1;
            if (!p.Done) p.Fraction = Math.Min(p.Fraction, .99);
            return p;
        }

        static Job LoadJob(object j, DateTime now)
        {
            double expect = (Json.Num(j, "expect_min") ?? 0) * 60;
            var r = new Job { Name = Json.Str(j, "name") ?? "", Weight = expect > 0 ? expect : 60, State = "待機", Note = "" };
            string file = Json.Str(j, "done_file"), status = Norm(Json.Str(j, "status"));
            var start = Json.Time(j, "start"); var pid = Json.Num(j, "pid");
            if (status == "完了" || (file != null && File.Exists(file) && (start == null || File.GetLastWriteTime(file) >= start.Value)))
            {
                r.State = "完了"; r.Fraction = 1; r.Note = "終わりました";
            }
            else if (status == "停止") { r.State = "停止"; r.Note = "エラーで止まりました"; }
            else if (pid.HasValue && !Alive((int)pid.Value, null))
            {
                r.State = "停止"; r.Note = file != null ? "結果のファイルがないまま終了しました" : "プロセスが終了しました(結果は未確認)";
            }
            else if (start.HasValue && start.Value <= now)
            {
                double e = (now - start.Value).TotalSeconds; r.State = "計算中"; r.Live = pid.HasValue;
                if (expect > 0)
                {
                    r.Fraction = Math.Min(.99, e / expect); r.LeftSec = Math.Max(0, expect - e);
                    r.Note = "開始から " + Text.Span(e) + (r.LeftSec > 0 ? "、残り 約" + Text.Span(Math.Max(60, r.LeftSec)) : "(見込みより長くかかっています)");
                }
                else r.Note = "開始から " + Text.Span(e);
            }
            return r;
        }

        public static bool Alive(int pid, long? started)
        {
            try
            {
                using (var p = Process.GetProcessById(pid))
                {
                    if (p.HasExited) return false;
                    // 番号の使い回しを見分けるため、開始時刻も比べる
                    return started == null || Math.Abs(p.StartTime.ToFileTimeUtc() - started.Value) < 20000000;
                }
            }
            catch (ArgumentException) { return false; }
            catch (Exception) { return true; }   // 権限の都合で見られないときは、動いているとみなす
        }
    }

    static class Text
    {
        public static string Span(double sec)
        {
            if (sec < 60) return Math.Max(0, (int)sec) + "秒";
            int m = (int)(sec / 60);
            return m < 60 ? m + "分" : (m / 60) + "時間" + (m % 60 > 0 ? (m % 60) + "分" : "");
        }
        public static string Clock(DateTime t)
        {
            return t.Date == DateTime.Today ? t.ToString("H:mm") : t.ToString("M/d H:mm");
        }
    }

    /// 画面の1項目(1セッション、または閉じたセッションが残した計算)
    class Item
    {
        public string Key, Name, Folder, Prompt, Now;
        public DateTime NowAt, Since, Asked;   // Asked: 今の依頼を受けた時刻(裏の計算が終わって動き出しても変わらない)
        public State State;
        public int MorePending;
        public bool Informed = true;
        public List<Action1> Background = new List<Action1>();
        public ProgressFile Progress;
        public bool Estimating;    // 完了予想を出す場面か(作業中で、この依頼の進捗が書かれている)
        public double? LeftSec;    // Claude の見込みの残り。書かれていなければ null、予想の時刻を過ぎたら負
    }

    /// 進捗を書いてから、実際に動いていた秒数。返事待ちと PC のスリープ中は数えない
    class Clock { public DateTime Written, Polled; public double Used; }

    class Watcher
    {
        readonly string claudeDir, progressDir;
        readonly Dictionary<string, Transcript> logs = new Dictionary<string, Transcript>();
        readonly Dictionary<string, DateTime> readAt = new Dictionary<string, DateTime>();
        readonly Dictionary<string, Dictionary<string, object>> lastGood = new Dictionary<string, Dictionary<string, object>>();
        readonly Dictionary<string, ProgressFile> lastProgress = new Dictionary<string, ProgressFile>();
        readonly Dictionary<string, DateTime> turnStart = new Dictionary<string, DateTime>();
        readonly Dictionary<string, Clock> clocks = new Dictionary<string, Clock>();

        public Watcher(string claudeDir, string progressDir) { this.claudeDir = claudeDir; this.progressDir = progressDir; }

        public List<Item> Poll()
        {
            var now = DateTime.Now;
            var items = new List<Item>();
            string dir = Path.Combine(claudeDir, "sessions");
            if (Directory.Exists(dir))
                foreach (var f in Directory.GetFiles(dir, "*.json"))
                {
                    Dictionary<string, object> d = null;
                    DateTime at = File.GetLastWriteTimeUtc(f), seen;
                    if (!readAt.TryGetValue(f, out seen) || seen != at)
                        try { d = Json.Parse(Json.ReadShared(f)); } catch (Exception) { }
                    if (d != null) { lastGood[f] = d; readAt[f] = at; } else lastGood.TryGetValue(f, out d);   // 変化なし、または書き換え中は前回の内容を使う
                    var it = d == null ? null : FromSession(d, now);
                    if (it != null) items.Add(it);
                }
            foreach (var p in LoadProgress(now)) Attach(p, items, now);
            return items.OrderBy(i => (int)i.State).ThenByDescending(i => i.Since).ToList();
        }

        Item FromSession(Dictionary<string, object> d, DateTime now)
        {
            string id = Json.Str(d, "sessionId"); var pid = Json.Num(d, "pid");
            long started; bool has = long.TryParse(Json.Str(d, "procStart"), out started);
            if (id == null || pid == null || !ProgressFile.Alive((int)pid.Value, has ? started : (long?)null)) return null;
            string cwd = Json.Str(d, "cwd") ?? "", status = Json.Str(d, "status") ?? "idle";
            var it = new Item
            {
                Key = id, Folder = cwd,
                Name = Json.Str(d, "name") ?? Path.GetFileName(cwd.TrimEnd('\\', '/'))
            };
            var begun = Json.Time(d, "startedAt") ?? DateTime.MinValue;
            var changed = Json.Time(d, "statusUpdatedAt") ?? begun;
            var log = LogOf(id);
            if (log != null)
            {
                it.Prompt = log.Prompt; it.Informed = log.Informed;
                it.Background = log.Background.Values.Where(b => b.At >= begun).OrderBy(b => b.At).ToList();
            }
            bool asks = log != null && log.Pending.Any(p => p.Asks);
            bool shell = status == "shell", rest = status == "idle" || shell;   // shell: Claude の番は終わり、裏の処理だけが動いている
            if (rest) it.State = shell || it.Background.Count > 0 ? State.Background : State.Idle;
            else it.State = status != "busy" || asks ? State.Waiting : State.Busy;
            // /bg や --bg のセッションは、/exit や窓を閉じただけではプロセスが残る。どの画面でも開かれておらず、動いてもいなければ、閉じたものとして扱う
            if (it.State == State.Idle && Json.Str(d, "kind") == "bg" && Json.Str(d, "unwatched") == "True") return null;
            // 作業の開始時刻。途中で確認待ちを挟んでも数え直さない
            if (rest) turnStart[id] = DateTime.MaxValue;
            else if (!turnStart.ContainsKey(id)) turnStart[id] = Json.Time(d, "promptedAt") ?? changed;
            else if (turnStart[id] == DateTime.MaxValue) turnStart[id] = changed;
            it.Asked = Json.Time(d, "promptedAt") ?? (rest ? DateTime.MinValue : turnStart[id]);
            it.Since = it.State == State.Busy ? turnStart[id] : it.State == State.Background && it.Background.Count > 0 ? it.Background[0].At : changed;
            if (it.State == State.Busy || it.State == State.Waiting)
            {
                var a = log == null ? null : (asks ? log.Pending.Last(p => p.Asks) : log.Pending.LastOrDefault());
                it.Now = a != null ? a.Label : it.State == State.Busy ? "考えています" : Labels.Waiting(Json.Str(d, "waitingFor"));
                it.NowAt = a != null ? a.At : DateTime.MinValue;
                it.MorePending = log == null ? 0 : Math.Max(0, log.Pending.Count - 1);
            }
            return it;
        }

        Transcript LogOf(string id)
        {
            Transcript t;
            try
            {
                if (!logs.TryGetValue(id, out t))
                {
                    string root = Path.Combine(claudeDir, "projects");
                    string file = !Directory.Exists(root) ? null : Directory.GetDirectories(root)
                        .Select(p => Path.Combine(p, id + ".jsonl")).Where(File.Exists)
                        .OrderByDescending(File.GetLastWriteTime).FirstOrDefault();
                    if (file == null) return null;
                    logs[id] = t = new Transcript(file);
                }
                t.Update();
                return t;   // 増えていなければ、ファイルの長さを見るだけで終わる
            }
            catch (IOException) { return logs.TryGetValue(id, out t) ? t : null; }
            catch (UnauthorizedAccessException) { return null; }
        }

        IEnumerable<ProgressFile> LoadProgress(DateTime now)
        {
            var list = new List<ProgressFile>();
            if (!Directory.Exists(progressDir)) return list;
            foreach (var f in Directory.GetFiles(progressDir, "*.json"))
            {
                if (File.GetLastWriteTime(f) < now.AddDays(-3)) continue;   // 古いファイルが溜まっても遅くならないように
                ProgressFile p = null;
                try { p = ProgressFile.Load(f, now); } catch (Exception) { }
                if (p != null) lastProgress[f] = p; else lastProgress.TryGetValue(f, out p);
                if (p != null) list.Add(p);
            }
            return list.OrderByDescending(p => p.Written);
        }

        void Attach(ProgressFile p, List<Item> items, DateTime now)
        {
            var owner = items.FirstOrDefault(i => p.Session != null && i.Key == p.Session);
            if (owner != null)
            {
                owner.Informed = true;   // 一度でも書いていれば、指示は届いている
                bool stale = p.Done && owner.State == State.Busy && owner.Since > p.Written;   // 次の依頼が始まったら、終わった進捗は下げる
                if (owner.Progress != null || stale) return;
                owner.Progress = p;
                if (owner.State == State.Idle && p.Jobs.Any(j => j.State == "計算中")) owner.State = State.Background;
                Estimate(owner, p, now);
                return;
            }
            // 閉じたセッションの進捗は出さない。ただし、残していった計算のプロセスがまだ動いている間は出す
            if (!p.Jobs.Any(j => j.Live)) return;
            items.Add(new Item { Key = p.Path, Name = p.Title, Progress = p, Since = p.Written, State = State.Background });
        }

        /// 完了予想。Claude が書いた見込みから、そのあと動いていた時間を引くだけで、アプリでは予測しない
        void Estimate(Item o, ProgressFile p, DateTime now)
        {
            Clock c;
            if (!clocks.TryGetValue(o.Key, out c) || c.Written != p.Written)
                clocks[o.Key] = c = new Clock { Written = p.Written, Polled = now, Used = Math.Max(0, (now - p.Written).TotalSeconds) };
            if (o.State == State.Busy || o.State == State.Background) c.Used += Math.Min(5, (now - c.Polled).TotalSeconds);
            c.Polled = now;
            // 前の依頼のときの進捗しかなければ、今の依頼の予想はまだない
            if (p.Done || o.State == State.Idle || p.Written < o.Asked) return;
            o.Estimating = true; o.LeftSec = p.Told - c.Used;
        }
    }
}
