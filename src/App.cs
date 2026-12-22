using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

[assembly: AssemblyTitle("Claude 進捗")]
[assembly: AssemblyProduct("Claude 進捗")]
[assembly: AssemblyVersion("1.0.0.0")]
[assembly: TargetFramework(".NETFramework,Version=v4.8", FrameworkDisplayName = ".NET Framework 4.8")]

namespace ClaudeProgress
{
    static class App
    {
        public static string ProgressDir;
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int SetCurrentProcessExplicitAppUserModelID(string id);

        public static ImageSource LoadIcon()
        {
            using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("app.ico"))
                return s == null ? null : BitmapFrame.Create(s, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
        }

        /// 引数(動作確認用): --claude <.claudeの場所> --data <設定と進捗ファイルの場所>
        [STAThread]
        static int Main(string[] args)
        {
            string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            string claude = Environment.GetEnvironmentVariable("CLAUDE_CONFIG_DIR") ?? Path.Combine(home, ".claude");
            string data = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ClaudeProgress");
            for (int i = 0; i + 1 < args.Length; i += 2)
            {
                if (args[i] == "--claude") claude = args[i + 1];
                if (args[i] == "--data") data = args[i + 1];
            }
            string id = "ClaudeProgress-" + Path.GetFullPath(data).ToLowerInvariant().GetHashCode().ToString("x");
            bool first;
            using (var mutex = new Mutex(true, id, out first))
            using (var show = new EventWaitHandle(false, EventResetMode.AutoReset, id + "-show"))
            {
                if (!first) { show.Set(); return 0; }   // 2つ目は開かず、今ある窓を前に出す
                SetCurrentProcessExplicitAppUserModelID("ClaudeProgress");
                ProgressDir = Path.Combine(data, "progress");
                Directory.CreateDirectory(ProgressDir);
                string settings = Path.Combine(data, "settings.json");
                var app = new Application();
                var win = new MainWindow(new Watcher(claude, ProgressDir), Settings.Load(settings), settings);
                ThreadPool.RegisterWaitForSingleObject(show, (o, t) => win.Dispatcher.BeginInvoke(new System.Action(() =>
                {
                    if (win.WindowState == WindowState.Minimized) win.WindowState = WindowState.Normal;
                    win.Activate();
                })), null, -1, false);
                app.Run(win);
            }
            return 0;
        }
    }
}
