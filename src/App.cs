using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Microsoft.Win32;
using Forms = System.Windows.Forms;

namespace HD2Hotkeys
{
    static class Program
    {
        /// <summary>參數：--tray 開啟時直接縮到右下角；--data 資料夾：換一個放設定的地方（測試用）；--quit 請正在跑的那一個關掉（安裝程式用）。</summary>
        [STAThread]
        static int Main(string[] a)
        {
            if (a.Length == 2 && a[0] == "--guard" && int.TryParse(a[1], out int pid)) { Guard.Run(pid); return 0; } // 備援，不載入介面
            return Start(a);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static int Start(string[] a)
        {
            int d = Array.IndexOf(a, "--data");
            if (d >= 0 && d + 1 < a.Length) Settings.Dir = Path.GetFullPath(a[d + 1]);
            using (var one = new Mutex(false, @"Local\HD2Hotkeys.one"))
            using (var show = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\HD2Hotkeys.show"))
            using (var quit = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\HD2Hotkeys.quit"))
            {
                bool mine;
                try { mine = one.WaitOne(0); } catch (AbandonedMutexException) { mine = true; } // 上一個沒有正常結束
                if (a.Contains("--quit"))
                {
                    if (mine) return 0;
                    quit.Set();
                    try { return one.WaitOne(8000) ? 0 : 1; } catch (AbandonedMutexException) { return 0; }
                }
                if (!mine) { show.Set(); return 0; } // 已經開著，把它叫出來
                quit.Reset();
                try { return new App(a.Contains("--tray")).Go(show, quit); }
                finally { one.ReleaseMutex(); }
            }
        }
    }

    sealed class App : Application
    {
        readonly bool tray;
        Engine engine;
        Brain brain;
        MainWindow win;
        Forms.NotifyIcon icon;
        Forms.MenuItem pause;
        GameConfig cfg;

        public App(bool t) { tray = t; }

        public int Go(WaitHandle show, WaitHandle quit)
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly; // 不用顯示卡，全部留給遊戲
            DispatcherUnhandledException += (o, e) => { Log.Write("介面出錯：" + e.Exception); e.Handled = true; };
            AppDomain.CurrentDomain.UnhandledException += (o, e) => { Log.Write("出錯關閉：" + e.ExceptionObject); engine?.Dispose(); };
            Log.Write("程式開啟 " + typeof(App).Assembly.GetName().Version.ToString(3));

            var set = Settings.Load();
            cfg = GameConfig.Read();
            if (set.FollowGame && cfg?.Keys != null) set.Keys = cfg.Keys;
            engine = new Engine { Plan = set.ToPlan(), Paused = !set.Ready }; // 還沒看過風險說明之前不送按鍵
            engine.QuickPause = set.QuickEnabled(cfg);
            engine.Played += (b, ok, ms) => Log.Write($"{b.On} → {b.Strat.Name} {b.Strat.Code}　{(ok ? "送完" : "中途取消")}　第一鍵 {ms:F2} 毫秒");
            engine.Trouble += t => { Log.Write(t); Tell("有問題", t); };
            engine.FrontChanged += on => { if (on) ThreadPool.QueueUserWorkItem(_ => Reread(set)); };
            brain = new Brain(engine, set);
            brain.Tick += () => Reread(set); // 在遊戲裡改按鍵，不用切出去也會跟著換

            icon = new Forms.NotifyIcon { Icon = System.Drawing.Icon.ExtractAssociatedIcon(Process.GetCurrentProcess().MainModule.FileName), Text = "絕地自動戰備快捷鍵", Visible = true };
            pause = new Forms.MenuItem("暫停", (o, e) => { if (set.Ready) Window().TogglePause(); else Window().Front(); }); // 看完風險說明才能開始送鍵
            icon.ContextMenu = new Forms.ContextMenu(new[] { new Forms.MenuItem("打開", (o, e) => Window().Front()) { DefaultItem = true }, pause, new Forms.MenuItem("-"), new Forms.MenuItem("離開", (o, e) => Bye()) });
            icon.MouseClick += (o, e) => { if (e.Button == Forms.MouseButtons.Left) Window().Front(); };
            var r1 = ThreadPool.RegisterWaitForSingleObject(show, (o, t) => Dispatcher.BeginInvoke(new Action(() => Window().Front())), null, -1, false);
            var r2 = ThreadPool.RegisterWaitForSingleObject(quit, (o, t) => Dispatcher.BeginInvoke(new Action(Bye)), null, -1, true);
            SessionEnding += (o, e) => Bye();
            if (!tray || !set.Ready) Window(set).Show();
            pause.Checked = engine.Paused;
            engine.QuickChanged += () => Dispatcher.BeginInvoke(new Action(() =>
            {
                pause.Checked = engine.Paused;
                Log.Write(engine.Paused ? "F10 暫停" : "F10 繼續");
                Tell("絕地自動戰備快捷鍵", engine.Paused ? "快捷鍵已暫停，回到遊戲按 F10 繼續。" : "已恢復快捷鍵。");
            }));
            Settings_ = set;
            var done = new System.Windows.Threading.DispatcherTimer(System.Windows.Threading.DispatcherPriority.ApplicationIdle) { Interval = TimeSpan.FromSeconds(4) };
            done.Tick += (o, e) => { done.Stop(); Native.GiveBack(); }; // 開好了，只用一次的還回去
            done.Start();
            int code = Run();
            r1.Unregister(null); r2.Unregister(null);
            icon.Visible = false;
            icon.Dispose();
            brain.Dispose();
            engine.Dispose();
            set.Save();
            Log.Write("程式關閉");
            return code;
        }

        Settings Settings_;

        /// <summary>視窗用到才建，縮在右下角開啟時可以省記憶體。</summary>
        MainWindow Window(Settings s = null)
        {
            if (win != null) return win;
            win = new MainWindow(s ?? Settings_, engine, brain, cfg);
            win.PauseChanged += () => pause.Checked = engine.Paused;
            win.Hidden_ += first => { if (first) Tell("還在這裡", "程式縮到右下角繼續工作。要關掉請在圖示上按右鍵，選「離開」。"); };
            win.Closed += (o, e) => Bye();
            return win;
        }

        void Tell(string title, string text) => Dispatcher.BeginInvoke(new Action(() => icon?.ShowBalloonTip(5000, title, text, Forms.ToolTipIcon.Info)));

        /// <summary>切回遊戲時，看遊戲的按鍵設定檔有沒有變。</summary>
        void Reread(Settings set)
        {
            var f = GameConfig.Find();
            if (f == null || cfg != null && cfg.File == f && cfg.Time == File.GetLastWriteTimeUtc(f)) return;
            var c = GameConfig.Read(f);
            if (c == null) return;
            cfg = c;
            Log.Write("遊戲按鍵設定有更新");
            Dispatcher.BeginInvoke(new Action(() =>
            {
                engine.QuickPause = set.QuickEnabled(c);
                if (win != null) { win.ConfigChanged(c); return; }
                if (set.FollowGame && c.Keys != null) { set.Keys = c.Keys; engine.Plan = set.ToPlan(); set.Save(); }
            }));
        }

        void Bye()
        {
            if (win != null) { win.Quit = true; }
            Shutdown();
        }
    }

    /// <summary>開機自動啟動（只寫在目前這個 Windows 帳號，不用管理員）。</summary>
    static class Boot
    {
        const string Run = @"Software\Microsoft\Windows\CurrentVersion\Run", Name = "HD2Hotkeys";
        static string Cmd => "\"" + Process.GetCurrentProcess().MainModule.FileName + "\" --tray";
        public static bool On
        {
            get { using (var k = Registry.CurrentUser.OpenSubKey(Run)) return string.Equals(k?.GetValue(Name) as string, Cmd, StringComparison.OrdinalIgnoreCase); }
            set
            {
                try
                {
                    using (var k = Registry.CurrentUser.CreateSubKey(Run))
                        if (value) k.SetValue(Name, Cmd); else k.DeleteValue(Name, false);
                }
                catch (UnauthorizedAccessException e) { Log.Write("開機啟動改不了：" + e.Message); }
            }
        }
    }
}
