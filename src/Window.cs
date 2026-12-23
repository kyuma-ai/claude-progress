using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Shell;
using System.Windows.Threading;
using Microsoft.Win32;

namespace ClaudeProgress
{
    class Settings
    {
        public double Left = double.NaN, Top = double.NaN, Width = 360, Height = 460, MiniWidth = 340, Zoom = 1;
        public bool Pin = true, Mini, Maximized;

        public static Settings Load(string path)
        {
            var s = new Settings();
            try
            {
                var d = Json.Parse(Json.ReadShared(path));
                s.Left = Json.Num(d, "left") ?? s.Left; s.Top = Json.Num(d, "top") ?? s.Top;
                s.Width = Json.Num(d, "width") ?? s.Width; s.Height = Json.Num(d, "height") ?? s.Height;
                s.MiniWidth = Json.Num(d, "miniWidth") ?? s.MiniWidth; s.Zoom = Json.Num(d, "zoom") ?? 1;
                s.Pin = !false.Equals(Json.Get(d, "pin")); s.Mini = true.Equals(Json.Get(d, "mini"));
                s.Maximized = true.Equals(Json.Get(d, "maximized"));
            }
            catch (Exception) { }   // 初回、または壊れているときは初期値
            return s;
        }
        public void Save(string path)
        {
            var d = new Dictionary<string, object> {
                {"left", Left}, {"top", Top}, {"width", Width}, {"height", Height}, {"miniWidth", MiniWidth},
                {"zoom", Zoom}, {"pin", Pin}, {"mini", Mini}, {"maximized", Maximized} };
            try { File.WriteAllText(path, new JavaScriptSerializer().Serialize(d), new UTF8Encoding(false)); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    class MainWindow : Window
    {
        const double Bar = 30, MiniHeight = 37, MinZoom = .6, MaxZoom = 3;
        const double Base = 11.5 / 14;   // 一覧は本文14で組んである。倍率100%で本文が11.5になるように縮める
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run", RunName = "ClaudeProgress";

        readonly Settings set; readonly string setPath; readonly Watcher watcher;
        readonly ScaleTransform zoom = new ScaleTransform(1, 1), miniZoom = new ScaleTransform(1, 1);
        readonly StackPanel list = new StackPanel { Margin = new Thickness(18, 6, 18, 18) };
        readonly Grid full = new Grid(), mini = new Grid(), root = new Grid();
        readonly HashSet<string> open = new HashSet<string>();
        readonly WindowChrome chrome = new WindowChrome { GlassFrameThickness = new Thickness(0, 0, 0, 1), ResizeBorderThickness = new Thickness(6), CornerRadius = new CornerRadius(0), UseAeroCaptionButtons = false };
        TextBlock caption, percent, miniTitle, miniSub; Button pin, pinMini, max; Ellipse miniDot; Grid miniBar;
        List<Item> items = new List<Item>(); string drawn = ""; volatile bool closing;

        public MainWindow(Watcher w, Settings s, string settingsPath)
        {
            watcher = w; set = s; setPath = settingsPath;
            Resources.MergedDictionaries.Add((ResourceDictionary)XamlReader.Parse(Xaml.Styles));
            Theme();
            Title = "Claude 進捗"; Icon = App.LoadIcon();
            FontFamily = new FontFamily("Yu Gothic UI, Meiryo"); FontSize = 14;
            SetResourceReference(BackgroundProperty, "Bg"); SetResourceReference(ForegroundProperty, "Fg");
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Ideal); UseLayoutRounding = true;
            TaskbarItemInfo = new TaskbarItemInfo();
            WindowChrome.SetWindowChrome(this, chrome);
            BuildFull(); BuildMini();
            root.Children.Add(full); root.Children.Add(mini);
            Content = root; ContextMenu = Menu();

            set.Zoom = Math.Max(MinZoom, Math.Min(MaxZoom, set.Zoom));
            Scale();
            WindowStartupLocation = WindowStartupLocation.Manual;
            Shape(); Place();
            if (set.Maximized && !set.Mini) WindowState = WindowState.Maximized;
            SetPin(set.Pin); ZoomLabel();

            PreviewMouseWheel += (o, e) => { if (Ctrl()) { SetZoom(set.Zoom * (e.Delta > 0 ? 1.1 : 1 / 1.1)); e.Handled = true; } };
            PreviewKeyDown += Keys;
            StateChanged += (o, e) => { Fit(); if (WindowState != WindowState.Minimized) { set.Maximized = WindowState == WindowState.Maximized; Save(); } };
            SizeChanged += (o, e) => { Remember(); percent.Visibility = ActualWidth > 300 ? Visibility.Visible : Visibility.Collapsed; };
            LocationChanged += (o, e) => Remember();
            Closing += (o, e) => { closing = true; Save(); };
            SystemEvents.UserPreferenceChanged += OnTheme;
            Closed += (o, e) => SystemEvents.UserPreferenceChanged -= OnTheme;
            Loaded += (o, e) => new Thread(Loop) { IsBackground = true }.Start();
        }

        static bool Ctrl() { return (Keyboard.Modifiers & ModifierKeys.Control) != 0; }
        void OnTheme(object o, UserPreferenceChangedEventArgs e) { if (e.Category == UserPreferenceCategory.General) Dispatcher.BeginInvoke(new Action(Theme)); }

        // ---- 監視 ----
        void Loop()
        {
            while (!closing)
            {
                List<Item> r = null;
                try { r = watcher.Poll(); } catch (Exception) { }   // 一時的に読めないときは次の回でやり直す
                if (r != null) Dispatcher.BeginInvoke(new Action(() => { items = r; Draw(); }));
                Thread.Sleep(1000);
            }
        }

        // ---- 見た目(テーマ) ----
        void Theme()
        {
            bool light = true;
            using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
                if (k != null) light = !0.Equals(k.GetValue("AppsUseLightTheme", 1));
            var c = light
                ? new[] { "#FFFFFF", "#191919", "#666666", "#E6E6E6", "#257DE0", "#F0F0F0", "#B45309", "#C62828" }
                : new[] { "#191919", "#EFEFEF", "#9C9C9C", "#333333", "#338CED", "#2A2A2A", "#F0A840", "#F07070" };
            var n = new[] { "Bg", "Fg", "Sub", "Line", "Accent", "Hover", "Warn", "Err" };
            for (int i = 0; i < n.Length; i++) Resources[n[i]] = new SolidColorBrush((Color)ColorConverter.ConvertFromString(c[i]));
        }

        TextBlock T(string text, double size = 14, string color = "Fg", bool bold = false, bool wrap = false)
        {
            var t = new TextBlock { Text = text, FontSize = size, VerticalAlignment = VerticalAlignment.Center };
            t.SetResourceReference(TextBlock.ForegroundProperty, color);
            if (bold) t.FontWeight = FontWeights.SemiBold;
            if (wrap) t.TextWrapping = TextWrapping.Wrap; else t.TextTrimming = TextTrimming.CharacterEllipsis;
            return t;
        }
        Button Glyph(string g, string tip, System.Action act, string style = "Glyph")
        {
            var b = new Button { Content = g, ToolTip = tip }; b.SetResourceReference(StyleProperty, style);
            System.Windows.Automation.AutomationProperties.SetName(b, tip);
            WindowChrome.SetIsHitTestVisibleInChrome(b, true);
            b.Click += (o, e) => act(); return b;
        }
        Grid Progress(double f, double h, string color = "Accent")
        {
            var g = new Grid { Height = h };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(0, f), GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(0, 1 - f), GridUnitType.Star) });
            var back = new Border { CornerRadius = new CornerRadius(h / 2) }; back.SetResourceReference(Border.BackgroundProperty, "Line"); Grid.SetColumnSpan(back, 2);
            var fill = new Border { CornerRadius = new CornerRadius(h / 2) }; fill.SetResourceReference(Border.BackgroundProperty, color);
            g.Children.Add(back); g.Children.Add(fill); return g;
        }
        static DockPanel Row(UIElement left, UIElement right, double top = 0)
        {
            var d = new DockPanel { Margin = new Thickness(0, top, 0, 0) };
            DockPanel.SetDock(right, Dock.Right); ((FrameworkElement)right).Margin = new Thickness(12, 0, 0, 0);
            d.Children.Add(right); d.Children.Add(left); return d;
        }
        Ellipse Dot(string color)
        {
            var e = new Ellipse { Width = 9, Height = 9, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
            e.SetResourceReference(Shape_Fill, color); return e;
        }
        static readonly DependencyProperty Shape_Fill = System.Windows.Shapes.Shape.FillProperty;

        // ---- 組み立て ----
        void BuildFull()
        {
            full.RowDefinitions.Add(new RowDefinition { Height = new GridLength(Bar) });
            full.RowDefinitions.Add(new RowDefinition());
            var top = new DockPanel { LastChildFill = true };
            var btn = new StackPanel { Orientation = Orientation.Horizontal };
            btn.Children.Add(Glyph("\uE71F", "縮小 (Ctrl + −)", () => SetZoom(set.Zoom / 1.1)));
            percent = T("100%", 9.5, "Sub"); percent.Width = 30; percent.TextAlignment = TextAlignment.Center; percent.Cursor = Cursors.Hand; percent.ToolTip = "100% に戻す (Ctrl + 0)";
            WindowChrome.SetIsHitTestVisibleInChrome(percent, true); percent.MouseLeftButtonDown += (o, e) => { SetZoom(1); e.Handled = true; };
            btn.Children.Add(percent);
            btn.Children.Add(Glyph("\uE8A3", "拡大 (Ctrl + ＋)", () => SetZoom(set.Zoom * 1.1)));
            btn.Children.Add(pin = Glyph("\uE718", "最前面に固定", () => SetPin(!set.Pin)));
            btn.Children.Add(Glyph("\uE73F", "ミニ表示にする", () => SetMini(true)));
            btn.Children.Add(Glyph("\uE921", "最小化", () => WindowState = WindowState.Minimized));
            btn.Children.Add(max = Glyph("\uE922", "最大化", () => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized));
            btn.Children.Add(Glyph("\uE8BB", "閉じる", Close, "GlyphClose"));
            DockPanel.SetDock(btn, Dock.Right); top.Children.Add(btn);
            caption = T("", 10, "Sub"); caption.Margin = new Thickness(15, 0, 6, 0); top.Children.Add(caption);
            full.Children.Add(top);
            list.LayoutTransform = zoom;
            var sv = new ScrollViewer { Content = list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false };
            Grid.SetRow(sv, 1); full.Children.Add(sv);
        }

        void BuildMini()
        {
            var g = new Grid { LayoutTransform = miniZoom, Height = MiniHeight, VerticalAlignment = VerticalAlignment.Top };
            var d = new DockPanel { Margin = new Thickness(10, 0, 2, 2) };
            var btn = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            btn.Children.Add(pinMini = Glyph("\uE718", "最前面に固定", () => SetPin(!set.Pin), "GlyphMini"));
            btn.Children.Add(Glyph("\uE740", "元の大きさに戻す", () => SetMini(false), "GlyphMini"));
            btn.Children.Add(Glyph("\uE921", "最小化", () => WindowState = WindowState.Minimized, "GlyphMini"));
            btn.Children.Add(Glyph("\uE8BB", "閉じる", Close, "GlyphMini"));
            DockPanel.SetDock(btn, Dock.Right); d.Children.Add(btn);
            miniDot = Dot("Sub"); miniDot.Width = miniDot.Height = 7; DockPanel.SetDock(miniDot, Dock.Left); d.Children.Add(miniDot);
            var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            text.Children.Add(miniTitle = T("", 11.5, "Fg", true)); text.Children.Add(miniSub = T("", 9.5, "Sub"));
            d.Children.Add(text); g.Children.Add(d);
            miniBar = new Grid { Height = 2, VerticalAlignment = VerticalAlignment.Bottom }; g.Children.Add(miniBar);
            mini.Children.Add(g);
        }

        ContextMenu Menu()
        {
            var m = new ContextMenu();
            MenuItem top = new MenuItem { Header = "最前面に固定" }, small = new MenuItem { Header = "ミニ表示" }, auto = new MenuItem { Header = "Windows の起動時に開く" }, folder = new MenuItem { Header = "進捗ファイルのフォルダを開く" }, quit = new MenuItem { Header = "終了" };
            top.Click += (o, e) => SetPin(!set.Pin); small.Click += (o, e) => SetMini(!set.Mini);
            auto.Click += (o, e) => { using (var k = Registry.CurrentUser.CreateSubKey(RunKey)) { if (AutoStart()) k.DeleteValue(RunName, false); else k.SetValue(RunName, "\"" + System.Reflection.Assembly.GetExecutingAssembly().Location + "\""); } };
            folder.Click += (o, e) => System.Diagnostics.Process.Start("explorer.exe", "\"" + App.ProgressDir + "\"");
            quit.Click += (o, e) => Close();
            foreach (var i in new object[] { top, small, new Separator(), auto, folder, new Separator(), quit }) m.Items.Add(i);
            m.Opened += (o, e) => { top.IsChecked = set.Pin; small.IsChecked = set.Mini; auto.IsChecked = AutoStart(); };
            return m;
        }
        static bool AutoStart() { using (var k = Registry.CurrentUser.OpenSubKey(RunKey)) return k != null && k.GetValue(RunName) != null; }

        // ---- 窓の操作 ----
        void Keys(object o, KeyEventArgs e)
        {
            if (!Ctrl()) return;
            e.Handled = true;
            if (e.Key == Key.Add || e.Key == Key.OemPlus) SetZoom(set.Zoom * 1.1);
            else if (e.Key == Key.Subtract || e.Key == Key.OemMinus) SetZoom(set.Zoom / 1.1);
            else if (e.Key == Key.D0 || e.Key == Key.NumPad0) SetZoom(1);
            else if (e.Key == Key.M) SetMini(!set.Mini);
            else e.Handled = false;
        }
        void SetZoom(double z)
        {
            if (Math.Abs(z - 1) < .04) z = 1;
            set.Zoom = Math.Max(MinZoom, Math.Min(MaxZoom, z)); Scale();
            if (set.Mini) Shape();
            ZoomLabel(); Save();
        }
        void Scale() { zoom.ScaleX = zoom.ScaleY = set.Zoom * Base; miniZoom.ScaleX = miniZoom.ScaleY = set.Zoom; }
        void ZoomLabel() { percent.Text = Math.Round(set.Zoom * 100) + "%"; }
        void SetPin(bool on)
        {
            set.Pin = Topmost = on;
            foreach (var b in new[] { pin, pinMini })
            {
                b.Content = on ? "\uE841" : "\uE718"; b.ToolTip = on ? "最前面の固定を外す" : "最前面に固定";
                b.SetResourceReference(ForegroundProperty, on ? "Accent" : "Sub");
            }
            Save();
        }
        void SetMini(bool on)
        {
            if (set.Mini == on) return;
            if (WindowState != WindowState.Normal) WindowState = WindowState.Normal;
            double right = Left + ActualWidth;
            set.Mini = on; Shape();
            Left = right - Width; Place(); Save();   // 右上の角をそろえて切り替える
        }
        /// 通常表示とミニ表示で、窓の大きさの決まりを切り替える
        void Shape()
        {
            bool m = set.Mini; double h = MiniHeight * set.Zoom, w = set.MiniWidth;
            full.Visibility = m ? Visibility.Collapsed : Visibility.Visible; mini.Visibility = m ? Visibility.Visible : Visibility.Collapsed;
            resizing = true;
            MinHeight = 0; MaxHeight = double.PositiveInfinity;
            MinWidth = m ? 200 * set.Zoom : 260;
            if (m) { Height = MinHeight = MaxHeight = h; Width = Math.Max(MinWidth, w); }
            else { MinHeight = 160; Height = Math.Max(MinHeight, set.Height); Width = Math.Max(MinWidth, set.Width); }
            chrome.CaptionHeight = m ? h : Bar;
            resizing = false;
        }
        bool resizing;
        void Remember()
        {
            if (resizing || !IsLoaded || WindowState != WindowState.Normal) return;
            set.Left = Left; set.Top = Top;
            if (set.Mini) set.MiniWidth = ActualWidth; else { set.Width = ActualWidth; set.Height = ActualHeight; }
        }
        /// 画面の外に出ていたら戻す。初回は右上に置く
        void Place()
        {
            var a = SystemParameters.WorkArea;
            if (double.IsNaN(Left)) { Left = set.Left; Top = set.Top; }
            if (double.IsNaN(Left) || double.IsNaN(Top)) { Left = a.Right - Width - 16; Top = a.Top + 16; }
            double x0 = SystemParameters.VirtualScreenLeft, y0 = SystemParameters.VirtualScreenTop, x1 = x0 + SystemParameters.VirtualScreenWidth, y1 = y0 + SystemParameters.VirtualScreenHeight;
            Left = Math.Max(x0, Math.Min(Left, x1 - Math.Min(Width, 120))); Top = Math.Max(y0, Math.Min(Top, y1 - 80));
        }
        void Fit()
        {
            bool z = WindowState == WindowState.Maximized;
            root.Margin = z ? new Thickness(7) : new Thickness(0);   // 最大化すると枠の分だけ画面からはみ出すため
            max.Content = z ? "\uE923" : "\uE922"; max.ToolTip = z ? "元に戻す" : "最大化";
        }
        void Save() { if (IsLoaded) set.Save(setPath); }

        // ---- 描画 ----
        static string Status(Item i, DateTime now)
        {
            switch (i.State)
            {
                case State.Waiting: return "あなたの返事待ち";
                case State.Busy: return "作業中 " + ((now - i.Since).TotalSeconds < 60 ? "" : Text.Span((now - i.Since).TotalSeconds));
                case State.Background: return "裏で計算中";
                default: return i.Progress != null && i.Progress.Done ? "完了 " + Text.Clock(i.Since) : "待機中 " + Text.Clock(i.Since) + "〜";
            }
        }
        static string Age(Action1 a, DateTime now) { double s = (now - a.At).TotalSeconds; return s < 60 ? "1分未満" : Text.Span(s); }
        static string ColorOf(Item i) { return i.State == State.Waiting ? "Warn" : i.State == State.Idle ? "Sub" : "Accent"; }
        static string Sub(ProgressFile p)
        {
            var s = new List<string>();
            if (p.Steps.Count > 0) s.Add(p.Steps.Count(x => x.Status == "完了") + " / " + p.Steps.Count + " 工程が完了");
            if (p.Jobs.Count > 0) s.Add("計算 " + p.Jobs.Count(x => x.State == "完了") + " / " + p.Jobs.Count + " 件完了");
            if (p.LeftSec > 0) s.Add("計算の残り 約" + Text.Span(Math.Max(60, p.LeftSec)));
            return string.Join("、", s);
        }
        /// Claude が書いた見込みを { 時刻, 残り } で返す。長いほど粗く丸める。見込みがなければ null
        static string[] Eta(Item i, DateTime now)
        {
            if (!i.Estimating || i.LeftSec == null) return null;
            bool late = i.LeftSec <= 0, wait = i.State == State.Waiting;
            double m = i.LeftSec.Value / 60, unit = m < 30 ? 1 : m < 180 ? 5 : 10;
            string left = late ? "予想より長引いています" : (wait ? "返事のあと 約" : "あと 約") + Text.Span(Math.Ceiling(m / unit) * unit * 60);
            if (wait) return new[] { "", left };   // 返事がいつになるか分からないので、時刻は出さない
            var t = now.AddMinutes(m); long tick = TimeSpan.FromMinutes(unit).Ticks;
            return new[] { Text.Clock(new DateTime((t.Ticks + tick / 2) / tick * tick)) + "ごろ", left };
        }
        static string Pct(double f) { return Math.Floor(f * 100 + 1e-6) + "%"; }
        static string MiniEta(Item i, DateTime now) { var e = Eta(i, now); return e == null || e[0] == "" ? "" : i.LeftSec <= 0 ? "  予想より長引き中" : "  " + e[0] + "完了"; }
        /// ミニ表示の2行目。細かい操作は出さず、今の工程だけを出す
        static string MiniDetail(Item i)
        {
            if (i.State == State.Waiting) return "  " + i.Now;
            var f = i.Progress; if (f == null || f.Done) return "";
            var s = f.Steps.FirstOrDefault(x => x.Status == "進行中");
            return "  " + (s != null ? s.Name + (s.Fraction != null ? " " + Pct(s.Fraction.Value) : "") + "(" + (f.Steps.Count(x => x.Status == "完了") + 1) + " / " + f.Steps.Count + ")" : Sub(f));
        }
        static string NowText(Item i, DateTime now)
        {
            if (i.Now == null) return null;
            double s = i.NowAt == DateTime.MinValue ? 0 : (now - i.NowAt).TotalSeconds;
            return i.Now + (i.MorePending > 0 ? " ほか" + i.MorePending + "件" : "") + (s >= 5 ? "(" + Text.Span(s < 60 ? Math.Floor(s / 5) * 5 : s) + ")" : "");
        }

        void Draw()
        {
            var now = DateTime.Now;
            string sig = Signature(now); if (sig == drawn) return; drawn = sig;   // 変化がなければ描き直さない
            Summary(now);
            list.Children.Clear();
            if (items.Count == 0) { var t = T("起動中の Claude Code はありません。\nClaude Code を開くと、ここに自動で出ます。", 14, "Sub", false, true); t.Margin = new Thickness(0, 14, 0, 0); list.Children.Add(t); }
            for (int n = 0; n < items.Count; n++) list.Children.Add(Card(items[n], now, n > 0));
        }

        string Signature(DateTime now)
        {
            var b = new StringBuilder();
            foreach (var i in items)
            {
                b.Append(i.Key).Append(i.Name).Append(Status(i, now)).Append(i.Prompt).Append(NowText(i, now)).Append(open.Contains(i.Key)).Append(i.Informed).Append(i.Estimating).Append(string.Join(" ", Eta(i, now) ?? new string[0]));
                foreach (var g in i.Background) b.Append(g.Label).Append(Age(g, now));
                if (i.Progress == null) continue;
                b.Append(i.Progress.Title).Append(i.Progress.Note).Append(i.Progress.Fraction.ToString("F3")).Append(Sub(i.Progress));
                foreach (var s in i.Progress.Steps) b.Append(s.Name).Append(s.Status).Append(s.Fraction == null ? "" : Pct(s.Fraction.Value));
                foreach (var j in i.Progress.Jobs) b.Append(j.Name).Append(j.State).Append(j.Note).Append(j.Fraction.ToString("F3"));
            }
            return b.ToString();
        }

        UIElement Card(Item i, DateTime now, bool line)
        {
            bool more = open.Contains(i.Key), idle = i.State == State.Idle;
            var p = new StackPanel();
            var name = new DockPanel(); name.Children.Add(Dot(ColorOf(i))); name.Children.Add(T(i.Name, 14, idle ? "Sub" : "Fg", !idle));
            p.Children.Add(Row(name, T(Status(i, now), 12.5, ColorOf(i), i.State == State.Waiting)));
            if (i.Prompt != null && (!idle || more)) { var t = T("依頼: " + i.Prompt, 12.5, "Sub", false, more); t.Margin = new Thickness(17, 3, 0, 0); p.Children.Add(t); }
            string act = NowText(i, now);
            if (act != null) { var t = T("今: " + act, 13, i.State == State.Waiting ? "Warn" : "Fg", false, true); t.Margin = new Thickness(17, 3, 0, 0); p.Children.Add(t); }
            foreach (var b in i.Background) p.Children.Add(Row(Pad(T("裏で実行中: " + b.Label, 12.5, "Fg", false, more)), T(Age(b, now), 12.5, "Sub"), 3));
            if (i.Progress != null) Detail(p, i, now, more); else NoPercent(p, i, now, more);
            var c = new Border { Child = p, Padding = new Thickness(0, 11, 0, 11), Background = Brushes.Transparent, Cursor = Cursors.Hand, ToolTip = more ? null : "クリックで詳しく表示" };
            ToolTipService.SetInitialShowDelay(c, 1200);
            if (line) { c.BorderThickness = new Thickness(0, 1, 0, 0); c.SetResourceReference(Border.BorderBrushProperty, "Line"); }
            c.MouseLeftButtonDown += (o, e) => { if (!open.Remove(i.Key)) open.Add(i.Key); Draw(); };
            return c;
        }
        static TextBlock Pad(TextBlock t) { t.Margin = new Thickness(17, 0, 0, 0); return t; }

        const string Ask = "~/.claude/CLAUDE.md を読み直して、「進捗ファイル」の指示に従ってください。今の作業の分も書いてください。";
        /// %が出ない理由と、出し方
        void NoPercent(StackPanel p, Item i, DateTime now, bool more)
        {
            if (i.Informed)
            {
                if (i.State != State.Busy || (now - i.Since).TotalSeconds < 60) return;
                var w = T("%はまだありません(短い作業では出ません)", 12.5, "Sub", false, true); w.Margin = new Thickness(17, 3, 0, 0); p.Children.Add(w); return;
            }
            if (i.State == State.Idle && !more) return;
            var t = T("%なし: 進捗の指示が届く前に開いたセッションです。開き直すか、次の文を送ると出ます。", 12.5, "Sub", false, true); t.Margin = new Thickness(17, 3, 0, 0); p.Children.Add(t);
            var copy = CopyAsk(); copy.Margin = new Thickness(17, 2, 0, 0); copy.HorizontalAlignment = HorizontalAlignment.Left;
            p.Children.Add(copy);
        }
        TextBlock CopyAsk()
        {
            var copy = T("送る文をコピー", 12.5, "Accent");
            copy.MouseLeftButtonDown += (o, e) =>
            {
                e.Handled = true;   // 項目の開閉はしない
                try { Clipboard.SetText(Ask); copy.Text = "コピーしました"; } catch (System.Runtime.InteropServices.ExternalException) { copy.Text = "コピーできませんでした。もう一度押してください"; }
            };
            return copy;
        }

        void Detail(StackPanel p, Item i, DateTime now, bool more)
        {
            var f = i.Progress;
            if (f.Title != i.Name) { var t = T(f.Title, 14, "Fg", true, true); t.Margin = new Thickness(0, 10, 0, 0); p.Children.Add(t); }
            var big = T(Math.Floor(f.Fraction * 100 + 1e-6) + " %", 34, "Fg", true); var eta = Eta(i, now);
            if (!i.Estimating) p.Children.Add(big);
            else
            {
                var r = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom };
                bool clock = eta != null && eta[0] != "";
                r.Children.Add(T(clock ? "完了予想 " + eta[0] : eta != null ? "完了予想" : "完了予想はまだ届いていません", clock ? 15 : 12.5, clock ? "Fg" : "Sub", clock));
                var l = eta != null ? T(eta[1], 12.5, "Sub") : CopyAsk(); l.Margin = new Thickness(0, 1, 0, 6); r.Children.Add(l);
                foreach (TextBlock t in r.Children) t.HorizontalAlignment = HorizontalAlignment.Right;
                p.Children.Add(Row(big, r));
            }
            p.Children.Add(Progress(f.Fraction, 8));
            foreach (var s in new[] { Sub(f), f.Note }) if (!string.IsNullOrEmpty(s)) { var t = T(s, 12.5, "Sub", false, true); t.Margin = new Thickness(0, 4, 0, 0); p.Children.Add(t); }
            if (f.Done && !more) return;   // 終わったものは短く。クリックで工程を出す
            if (f.Steps.Count > 0) p.Children.Add(Head("作業の流れ"));
            foreach (var s in f.Steps)
            {
                string c = s.Status == "停止" ? "Err" : s.Status == "進行中" ? "Accent" : s.Status == "完了" ? "Fg" : "Sub";
                var right = new StackPanel { Orientation = Orientation.Horizontal };
                right.Children.Add(T(s.Status, 12.5, c));
                var pct = T(s.Fraction == null ? "" : Pct(s.Fraction.Value), 13, c, true); pct.Width = 44; pct.TextAlignment = TextAlignment.Right; right.Children.Add(pct);
                p.Children.Add(Row(T(s.Name, 13.5, s.Status == "未着手" ? "Sub" : "Fg", false, true), right, 6));
                var bar = Progress(s.Fraction ?? 0, 3, s.Status == "停止" ? "Err" : "Accent"); bar.Margin = new Thickness(0, 4, 0, 0); p.Children.Add(bar);
            }
            if (f.Jobs.Count > 0) p.Children.Add(Head("計算"));
            foreach (var j in f.Jobs)
            {
                bool err = j.State == "停止";
                p.Children.Add(Row(T(j.Name, 13.5, "Fg", false, true), T(j.State + (j.State == "計算中" && j.Fraction > 0 ? " " + Math.Floor(j.Fraction * 100) + " %" : ""), 13, err ? "Err" : "Fg", true), 8));
                var bar = Progress(j.Fraction, 6); bar.Margin = new Thickness(0, 3, 0, 0); p.Children.Add(bar);
                if (j.Note != "") p.Children.Add(T(j.Note, 12, err ? "Err" : "Sub", false, true));
            }
        }
        TextBlock Head(string s) { var t = T(s, 13.5, "Fg", true); t.Margin = new Thickness(0, 14, 0, 4); return t; }

        void Summary(DateTime now)
        {
            int busy = items.Count(i => i.State == State.Busy), wait = items.Count(i => i.State == State.Waiting), back = items.Count(i => i.State == State.Background);
            var parts = new List<string>();
            if (wait > 0) parts.Add("返事待ち " + wait); if (busy > 0) parts.Add("作業中 " + busy); if (back > 0) parts.Add("裏で計算中 " + back);
            caption.Text = parts.Count > 0 ? string.Join("・", parts) : items.Count > 0 ? "すべて待機中" : "Claude 進捗";

            // ミニ表示とタスクバーには、いちばん上の項目を出す
            var m = items.FirstOrDefault(); var f = m == null ? null : m.Progress;
            string pct = f == null ? "" : Math.Floor(f.Fraction * 100 + 1e-6) + "%  ";
            miniTitle.Text = m == null ? "Claude は起動していません" : pct + (f != null ? f.Title : m.Name);
            miniSub.Text = m == null ? "" : Status(m, now) + MiniEta(m, now) + MiniDetail(m) + (busy + wait + back > 1 ? "  ほか" + (busy + wait + back - 1) + "件" : "");
            miniDot.SetResourceReference(Shape_Fill, m == null ? "Sub" : ColorOf(m));
            miniBar.Children.Clear(); if (f != null) miniBar.Children.Add(Progress(f.Fraction, 2));
            Title = m == null ? "Claude 進捗" : pct + (m.State == State.Idle ? "" : Status(m, now) + " - ") + (f != null ? f.Title : m.Name);
            var bar = TaskbarItemInfo; bool active = m != null && m.State != State.Idle;
            bar.ProgressValue = f != null ? f.Fraction : 1;
            bar.ProgressState = !active ? TaskbarItemProgressState.None : m.State == State.Waiting ? TaskbarItemProgressState.Paused : f != null ? TaskbarItemProgressState.Normal : TaskbarItemProgressState.Indeterminate;
        }
    }

    static class Xaml
    {
        public const string Styles = @"
<ResourceDictionary xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'>
  <Style x:Key='Glyph' TargetType='Button'>
    <Setter Property='Width' Value='27'/><Setter Property='Height' Value='30'/><Setter Property='FontSize' Value='9.5'/>
    <Setter Property='FontFamily' Value='Segoe Fluent Icons, Segoe MDL2 Assets'/><Setter Property='Foreground' Value='{DynamicResource Sub}'/>
    <Setter Property='Background' Value='Transparent'/><Setter Property='IsTabStop' Value='False'/><Setter Property='Focusable' Value='False'/>
    <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='Button'>
      <Border Background='{TemplateBinding Background}'><ContentPresenter HorizontalAlignment='Center' VerticalAlignment='Center'/></Border>
    </ControlTemplate></Setter.Value></Setter>
    <Style.Triggers><Trigger Property='IsMouseOver' Value='True'><Setter Property='Background' Value='{DynamicResource Hover}'/></Trigger></Style.Triggers>
  </Style>
  <Style x:Key='GlyphClose' TargetType='Button' BasedOn='{StaticResource Glyph}'>
    <Style.Triggers><Trigger Property='IsMouseOver' Value='True'><Setter Property='Background' Value='#C42B1C'/><Setter Property='Foreground' Value='White'/></Trigger></Style.Triggers>
  </Style>
  <Style x:Key='GlyphMini' TargetType='Button' BasedOn='{StaticResource Glyph}'><Setter Property='Width' Value='21'/><Setter Property='Height' Value='22'/><Setter Property='FontSize' Value='8.5'/></Style>
  <Style TargetType='ScrollBar'>
    <Setter Property='Width' Value='8'/><Setter Property='MinWidth' Value='8'/><Setter Property='Background' Value='Transparent'/>
    <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='ScrollBar'>
      <Track x:Name='PART_Track' IsDirectionReversed='True'><Track.Thumb><Thumb><Thumb.Template><ControlTemplate TargetType='Thumb'>
        <Border Background='{DynamicResource Sub}' Opacity='0.45' CornerRadius='3' Margin='2,2,2,2'/></ControlTemplate></Thumb.Template></Thumb></Track.Thumb></Track>
    </ControlTemplate></Setter.Value></Setter>
  </Style>
</ResourceDictionary>";
    }
}
