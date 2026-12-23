# Claude 進捗

起動中の Claude Code の進み具合を、いつも見えるところに出しておく Windows アプリ。
`ClaudeProgress.exe` をダブルクリックで開く(リポジトリには入れていない。下の「入れ方」で作る)。
読むだけで、通信はせず、Claude のファイルも書き換えない。

## 入れ方

PowerShell を開いて、次の全部をコピーして貼り、Enter を押す。更新するときも同じ。

```powershell
& {
  if (-not (Get-Command git -ErrorAction SilentlyContinue)) {
    winget install --id Git.Git -e --source winget --accept-source-agreements --accept-package-agreements
    $env:Path += ";$env:ProgramFiles\Git\cmd"
  }
  $d = "$HOME\claude-progress"
  if (Test-Path "$d\.git") { git -C $d pull --ff-only } else { git clone https://github.com/kyuma-ai/claude-progress.git $d }
  if ($LASTEXITCODE -ne 0) { Write-Host 'ダウンロードできませんでした。上の表示を確認してください。'; return }
  powershell -NoProfile -ExecutionPolicy Bypass -File "$d\install.ps1"
}
```

- 非公開のリポジトリなので、初回は GitHub のログイン画面が開く。見る権限のあるアカウントでログインする。
- Git がなければ先に入れる(Windows の確認画面が出たら「はい」)。Claude Code は入れないので、別に入れておく。
- `ユーザーフォルダー\claude-progress` に入り、`~/.claude/CLAUDE.md` に下の「Claude への指示」を足して、アプリが開く。

## 操作

| したいこと | 操作 |
|---|---|
| 文字の拡大・縮小 | 右上の虫めがね、`Ctrl`+ホイール、`Ctrl`+`+` / `-`(`Ctrl`+`0` で100%) |
| 窓の大きさ | 端をドラッグ |
| 細い帯にする(ミニ表示) | 右上の矢印、または `Ctrl`+`M` |
| 最小化 | `—`。タスクバーのアイコンにも進み具合が出る |
| 最前面の固定・解除 | ピン |
| 詳しく見る | 項目をクリック(依頼の全文、終わった作業の工程) |
| Windows の起動時に開く | 右クリックのメニュー(初期値はオフ) |

## 表示の元

- **状態・今の操作・裏の処理:** `~/.claude/sessions/*.json` と会話ログから自動で出る。
  Claude Code の内部ファイルなので、更新で形式が変わると出なくなることがある。直すのは `src/Watcher.cs`。
- **%・工程・計算ごとのバー:** 下の進捗ファイルがあるときだけ出る。
  Claude に書いてもらうために、`~/.claude/CLAUDE.md` に「手順のある作業では進捗ファイルを書く」という指示を入れておく。文面は下の「Claude への指示」。
  指示が読み込まれるのは、セッションを開いたときと、会話が自動で圧縮されたとき。
  まだ届いていないセッションには、その旨と、代わりに送る文のコピーボタンを出す。届いたかは、会話ログの `instructions` の行に `ClaudeProgress` の文字があるかで見る。

## 進捗ファイル

`%LOCALAPPDATA%\ClaudeProgress\progress\<セッションID>.json`(UTF-8)。
セッションIDは環境変数 `CLAUDE_CODE_SESSION_ID`。1秒ごとに読み直す。

```json
{
  "title": "GFM並列の改善",
  "session": "<セッションID>",
  "left_min": 12,
  "steps": [
    {"name": "原因の分析", "status": "done"},
    {"name": "PSIMでの検証", "status": "running", "percent": 40},
    {"name": "グラフ作成", "status": "todo"}
  ],
  "jobs": [
    {"name": "分担 5:1", "start": "2026-12-22T16:24:00", "expect_min": 9,
     "done_file": "C:/path/to/result.npz", "pid": 1234}
  ]
}
```

- `status`: `done` / `running` / `todo` / `error`
- 工程の `percent`(0〜100): その工程の中でどこまで進んだか。`done` は100%、`todo` は0%と出るので、`running` だけに書く。
  `running` に `percent` がなければ `jobs` の平均を使い、それもなければ%なしで「進行中」とだけ出す。
- `jobs` は時間のかかる計算用で、省略できる。経過時間 ÷ `expect_min` で%と残り時間を**見込み**として出す。
  `done_file` が `start` より後にできたら完了、`pid` のプロセスが結果なしで消えたら停止と出す。
- 全体の%は、工程ごとの%の平均。%の分からない進行中の工程は、半分まで進んだとみなす。いちばん外側に `"percent": 55` と書けばそれを優先する。
- `left_min`: 全部終わるまで、あと何分かの Claude の見込み。書いた時刻から数えて「完了予想」に出す。返事待ちの時間は数えない。
  アプリは予測しない。`left_min` がなければ「まだ届いていません」と出し、送る文のコピーボタンを付ける。予想の時刻を過ぎたら「予想より長引いています」と出す。
- 閉じたセッションの分は出さない。ただし、`jobs` に書いた `pid` のプロセスがまだ動いている間は出す。3日以上前のファイルは読まない。
  `/bg` や `--bg` のセッションは、閉じてもプロセスが裏に残る。どの画面でも開いておらず、動いてもいなければ、閉じたものとして扱う(もう一度開けば、また出る)。

## Claude への指示

`install.ps1` が、次の全文を `~/.claude/CLAUDE.md`(`C:\Users\<ユーザー名>\.claude\CLAUDE.md`)に足す。足したあとに開いたセッションから、%と工程が出る。
すでに指示があるときは変えない。文面を新しくしたいときは、手で貼り替える。

```markdown
# 進捗ファイル

道具を3回以上使いそうな作業では、最初の操作と同じ回に進捗ファイルを書く。裏で長い計算を流すときも書く。
常駐アプリ「Claude 進捗」がこれを読んで、作業中の%と工程を表示する。質問に答えるだけのときや、1〜2手で終わる作業では書かない。

- 場所: `%LOCALAPPDATA%\ClaudeProgress\progress\<ID>.json`(UTF-8)。`<ID>` は環境変数 `CLAUDE_CODE_SESSION_ID`
- 形式: `{"title":"作業名","session":"<ID>","left_min":12,"steps":[{"name":"工程名","status":"done|running|todo|error","percent":40}],"jobs":[]}`
- `percent` は、その工程の中で終わった割合(0〜100)。`running` の工程には必ず書く。数えられるもの(ファイル数、確認する項目数など)から出し、
  工程の途中でも、進んだら次の操作と同じ回に更新する。`done` と `todo` には要らない。`jobs` の計算を待つ工程にも書かない(アプリが出す)。
- `left_min` は、全部の工程が終わるまで、あと何分かの見込み(1分未満は 0.5 など)。必ず書き、ファイルを書くたびに見直す。
  人がやる時間ではなく、自分が終えるまでの時間。作業の中身、残りの操作の数、ここまでにかかった時間、計算の所要時間から出す。返事待ちの時間は入れない。
- Bash なら `"$LOCALAPPDATA/ClaudeProgress/progress/$CLAUDE_CODE_SESSION_ID.json"` に1回で書ける。
- 最初に工程を3〜6個並べ、1つ目を `running` にする。工程が変わったら、次の操作と同じ回に更新する。終わったら全部 `done` にする。
- 新しい依頼が来たら、前の内容を消して書き直す。
- 長い計算は `jobs` に1件ずつ書く: `{"name":"…","start":"2026-01-31T16:24:00","expect_min":9,"done_file":"C:/…","pid":1234}`。
  アプリが経過時間から%を出すので、計算中の更新は要らない。`expect_min` は実績などの根拠があるときだけ書く。
- サブエージェントは書かない。書けないときは、作業を止めずにそのまま続ける。
```

## 作り直す

Windows と .NET Framework 4.8 があればよい。アプリを終了してから `powershell -ExecutionPolicy Bypass -File build.ps1`。
設定(位置・倍率など)は `%LOCALAPPDATA%\ClaudeProgress\settings.json`。
