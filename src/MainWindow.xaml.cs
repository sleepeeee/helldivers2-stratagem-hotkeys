using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace HD2Hotkeys
{
    public partial class MainWindow : Window
    {
        /// <summary>贊助頁的網址。空的就不顯示「贊助作者」。程式自己不連網，按了才用瀏覽器打開。</summary>
        const string Sponsor = "";
        readonly Settings set;
        readonly Engine engine;
        readonly Brain brain;
        readonly CellView[] cells = new CellView[9];
        readonly Border[] tries = new Border[9];
        readonly GameKeysPanel keysWiz, keysSet;
        public GameConfig Config;
        public event Action PauseChanged;
        public bool Quit;
        int edit = -1, step;
        string cat = "武器";
        Action<Combo> onKey;     // 現在按下的鍵要給誰
        volatile bool windowVisible, cooldownsVisible;
        int queued;
        const int CooldownRefresh = 1, FullRefresh = 2;

        public MainWindow(Settings s, Engine e, Brain b, GameConfig c)
        {
            set = s; engine = e; brain = b; Config = c;
            InitializeComponent();
            for (int i = 0; i < 9; i++)
            {
                int n = i;
                cells[i] = new CellView(this);
                cells[i].Click += (o, a) => { if (edit == n) StopEdit(); else StartEdit(n); };
                cells[i].PreviewMouseRightButtonUp += (o, a) => a.Handled = OpenCooldown(n);
                cells[i].PreviewKeyDown += (o, a) =>
                {
                    var pressed = a.Key == System.Windows.Input.Key.System ? a.SystemKey : a.Key;
                    if (pressed == System.Windows.Input.Key.Apps || (pressed == System.Windows.Input.Key.F10 && Keyboard.Modifiers == ModifierKeys.Shift))
                        a.Handled = OpenCooldown(n);
                };
                Pad.Children.Add(cells[i]);
                TryPad.Children.Add(tries[i] = new Border { Background = Res("Card"), CornerRadius = new CornerRadius(8), Margin = new Thickness(4), Padding = new Thickness(6, 9, 6, 9), Child = new TextBlock { FontSize = 13, TextAlignment = TextAlignment.Center } });
            }
            foreach (var name in Data.Cats)
            {
                var r = new RadioButton { Style = (Style)FindResource("Tab"), Content = name, GroupName = "cat", Tag = name, FontSize = 14, Padding = new Thickness(8, 5, 8, 5) };
                r.Click += (o, a) => { cat = (string)r.Tag; ShowPicks(); };
                CatBar.Children.Add(r);
            }
            GameKeysWiz.Content = keysWiz = new GameKeysPanel(this);
            GameKeysHere.Content = keysSet = new GameKeysPanel(this);
            AddTime("選單鍵按多久", 20, 500, () => set.MenuDown, v => set.MenuDown = v);
            AddTime("選單打開後等多久", 0, 1000, () => set.MenuWait, v => set.MenuWait = v);
            AddTime("方向鍵每下按多久", 15, 200, () => set.KeyDown, v => set.KeyDown = v);
            AddTime("方向鍵之間停多久", 15, 200, () => set.KeyGap, v => set.KeyGap = v);
            AboutText.Text = $"絕地自動戰備快捷鍵 {typeof(MainWindow).Assembly.GetName().Version.ToString(3)}\n玩家做的非官方工具，免費。官方沒有說能不能用，帳號風險自負。\n程式只看螢幕和送按鍵，不連網路。";
            SponsorBtn.Visibility = Sponsor.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            brain.Changed += Refresh;
            engine.Played += (bnd, ok, ms) => Refresh();
            engine.QuickChanged += Refresh;
            engine.QuickPause = set.QuickEnabled(c);
            engine.Captured += k => Dispatcher.BeginInvoke(new Action(() => GotKey(k)));
            Deactivated += (o, a) => { keysWiz.Cancel(); keysSet.Cancel(); if (onKey != null) { Listen(null); Draw(); } }; // 切走就停，不攔別的視窗的按鍵
            // 設定「Alt + 某鍵」時，程式攔下了某鍵，Windows 會以為只按了 Alt 而打開系統選單，下一鍵就沒反應。所以不理單獨的 Alt
            SourceInitialized += (o, a) => HwndSource.FromHwnd(new WindowInteropHelper(this).Handle).AddHook((IntPtr h, int m, IntPtr wp, IntPtr lp, ref bool done) => { if (m == 0x112 && ((long)wp & 0xFFF0) == 0xF100 && lp == IntPtr.Zero) done = true; return IntPtr.Zero; });
            Activated += (o, a) => { if (step == 3 && Wizard.IsVisible) ListenTry(); };
            WatchCooldowns();
            PreviewKeyDown += (o, a) =>
            {
                if (a.Key != System.Windows.Input.Key.Escape) return;
                if (cooldownIndex >= 0) OnCancelCooldown(null, null);
                else if (edit >= 0) StopEdit();
                else if (ProfilePage.IsVisible || ReportPage.IsVisible) OnHome(null, null);
                else return;
                a.Handled = true;
            };
            Draw();
            if (!set.Ready) ShowWizard(1);
        }

        Brush Res(string n) => (Brush)FindResource(n);

        // ---------- 更新畫面 ----------
        void Refresh() => QueueRefresh(true);
        void RefreshCooldowns() => QueueRefresh(false);

        // 偵測和按鍵通知可能同時從背景送來。合併成一次更新，配裝變更優先。
        void QueueRefresh(bool full)
        {
            if (!(full ? windowVisible : cooldownsVisible)) return;
            int pending = full ? Interlocked.Exchange(ref queued, FullRefresh)
                : Interlocked.CompareExchange(ref queued, CooldownRefresh, 0);
            if (pending != 0) return;
            Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
            {
                int update = Interlocked.Exchange(ref queued, 0);
                if (!windowVisible) return;
                if (update == FullRefresh) Draw();
                else if (cooldownsVisible) DrawCooldowns();
            }));
        }

        void Draw()
        {
            bool p = engine.Paused;
            StatusText.Text = p ? "暫停中" : brain.Status;
            SubText.Text = p ? "現在按快捷鍵不會有反應" : brain.Sub;
            Dot.Fill = p ? Res("Warn") : engine.InGame || brain.Status == "可以用了" || brain.Status == "放好了" ? Res("Good") : Res("Dim");
            PauseBtn.Content = p ? "繼續" : "暫停";
            if (cooldownIndex >= 0 && (brain.MatchVersion != cooldownMatch || brain.Cells[cooldownIndex].Now != cooldownTarget)) EndCooldown();
            for (int i = 0; i < 9; i++) cells[i].Show(brain.Cells[i], i, edit == i || cooldownIndex == i, edit == i && onKey != null);
            if (Home.Visibility == Visibility.Visible && WindowState != WindowState.Minimized) DrawCooldowns();
            var left = brain.Left;
            LeftBox.Visibility = left.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            DrawClash();
            LeftText.Text = string.Join("\n", left.Select(l => "・" + l));
            DrawFieldInfo();
        }

        // ---------- 等使用者按一顆鍵 ----------
        public void Listen(Action<Combo> f)
        {
            onKey = f;
            engine.Capture(f == null ? IntPtr.Zero : new WindowInteropHelper(this).Handle);
            if (edit >= 0) DrawEdit();
        }

        void GotKey(Combo c)
        {
            if (onKey == null) return;
            if (!IsActive) { Listen(null); return; }
            if (c.Key == Key.Esc) { var w = Wizard.IsVisible; keysWiz.Cancel(); keysSet.Cancel(); if (!w && edit >= 0) StopEdit(); else if (step != 3) Listen(null); return; }
            onKey(c);
        }

        /// <summary>這顆鍵不能用的原因；可以用就是 null。</summary>
        string Refuse(Combo c)
        {
            if ((c.Mods & 2) != 0 && c.Key == 0x39) return "Alt + 空白鍵是 Windows 自己要用的，請換一組。";
            if (c.Key == Key.LWin || c.Key == Key.RWin) return "Windows 鍵是電腦自己要用的，請換一顆。";
            if (!Key.CanBind(c)) return "這組鍵無法用來設定戰備，請換一組。";
            if (c.Mods == 0 && set.ToPlan().Uses(c.Key)) return $"「{c}」是遊戲裡叫戰備要按的鍵，用了會打架，請換一顆。";
            return null;
        }

        static readonly GameConfig standard = new GameConfig();

        /// <summary>9 格現在有哪些撞到遊戲按鍵。改格子、改排法、改遊戲按鍵之後都會重算。</summary>
        List<string> Clashes()
        {
            var r = new List<string>();
            var plan = set.ToPlan();
            foreach (var c in brain.Cells.Select(x => x.On).Where(k => k.Key != 0))
                if (plan.Uses(c.Key)) r.Add($"「{c}」也是遊戲裡叫戰備要按的鍵，會打架。請換一顆。");
                else { var s = Clash(c); if (s != null) r.Add(s.Substring(3)); }
            return r;
        }

        void DrawClash()
        {
            var r = Clashes();
            ClashBox.Visibility = WizClash.Visibility = SetClash.Visibility = r.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            ClashText.Text = WizClash.Text = SetClash.Text = string.Join("\n", r.Select(x => "・" + x));
            DrawQuick();
        }

        /// <summary>撞到遊戲按鍵時的提醒；沒撞到就是 null。</summary>
        string Clash(Combo c)
        {
            var used = (Config ?? standard).Used; // 讀不到遊戲設定時，用遊戲預設的按鍵提醒
            var say = new List<string>();
            bool hit = used.TryGetValue(c.Key, out var what);
            if ((c.Key & Key.Mouse) != 0) // Windows 擋不住滑鼠的原始訊號
                say.Add((hit ? $"「{Key.Name(c.Key)}」在遊戲裡是「{what}」，兩件事可能會一起發生。" : "滑鼠鍵沒辦法完全擋住，遊戲可能也會收到這一下。") + "想避開，請用滑鼠自己的軟體把這顆鍵設成 F13 到 F24。");
            else if (hit && c.Mods == 0) say.Add($"「{c}」在遊戲裡是「{what}」。用在這裡之後，遊戲就收不到這顆鍵。");
            foreach (int m in new[] { Key.LCtrl, Key.LAlt, Key.LShift })
                if ((c.Mods & Key.ModOf(m)) != 0 && used.TryGetValue(m, out var w)) say.Add($"按「{Key.Name(m)}」時，遊戲還是會做「{w}」。");
            return say.Count > 0 ? "提醒：" + string.Join("", say) : null;
        }

        // ---------- 改一格 ----------
        void StartEdit(int i)
        {
            EndCooldown();
            edit = i;
            Notice(null);
            PickQuery.Clear();
            var s = brain.Cells[i];
            if (s.Now != null) cat = s.Now.Cat;
            foreach (RadioButton r in CatBar.Children) r.IsChecked = (string)r.Tag == cat;
            Tips.Visibility = Visibility.Collapsed;
            Edit.Visibility = Visibility.Visible;
            ModeAuto.Visibility = i < 6 ? Visibility.Visible : Visibility.Collapsed;
            (s.Hand != null ? ModeHand : s.Fixed != null ? ModeFixed : ModeAuto).IsChecked = true;
            KeyWarn.Visibility = Visibility.Collapsed;
            Warn(Clash(s.On));
            ShowPicks();
            ListenCell();
            Draw();
        }

        void ListenCell() => Listen(c =>
        {
            string no = Refuse(c);
            if (no != null) { Warn(no); return; }
            int other = Array.FindIndex(brain.Cells, x => x.On.Equals(c));
            brain.SetKey(edit, c);
            Warn(other >= 0 && other != edit ? $"「{c}」本來在另一格，已經幫你對調。" : Clash(c));
            Listen(null);
            Draw();
        });

        void Warn(string s) { KeyWarn.Text = s ?? ""; KeyWarn.Visibility = s == null ? Visibility.Collapsed : Visibility.Visible; }

        void StopEdit()
        {
            EndCooldown();
            edit = -1;
            Listen(null);
            Edit.Visibility = Visibility.Collapsed;
            Tips.Visibility = Visibility.Visible;
            Draw();
        }

        static readonly string[] where = { "左上", "中上", "右上", "左中", "正中", "右中", "左下", "中下", "右下" };
        static readonly string[] auto = { "你選的第 1 個戰備", "你選的第 2 個戰備", "任務給的第 1 個戰備", "你選的第 3 個戰備", "你選的第 4 個戰備", "任務給的第 2 個戰備" };
        public static string AutoText(int i) => i < 6 ? auto[i] : "";

        void DrawEdit()
        {
            EditTitle.Text = where[edit] + "那一格";
            KeyHint.Text = onKey != null ? "現在按你想用的鍵（Esc 取消）" : "用這顆鍵。點這裡可以再換";
            KeyNow.Text = onKey != null ? "等你按…　目前是 " + brain.Cells[edit].On : brain.Cells[edit].On.ToString();
            KeyBox.BorderBrush = onKey != null ? Res("Hot") : Res("Line");
            ModeText.Text = ModeAuto.IsChecked == true ? "每場自動放" + AutoText(edit) + "。" : ModeFixed.IsChecked == true ? "選下面一個，以後每場都不變。" : "選下面一個，下一場選戰備時會變回來。";
        }

        void OnKeyBox(object o, RoutedEventArgs e) => ListenCell();
        void OnEditDone(object o, RoutedEventArgs e) => StopEdit();

        void OnMode(object o, RoutedEventArgs e)
        {
            Listen(null);
            if (ModeAuto.IsChecked == true) brain.SetFixed(edit, null);
            DrawEdit();
            ShowPicks();
            Draw();
        }

        void OnSearchFocus(object o, KeyboardFocusChangedEventArgs e) => Listen(null);
        void OnPickQuery(object o, TextChangedEventArgs e) { if (edit >= 0) ShowPicks(); }
        void OnClearSearch(object o, RoutedEventArgs e) { Listen(null); PickQuery.Clear(); PickQuery.Focus(); }

        void ShowPicks()
        {
            if (edit < 0) return;
            Picks.Children.Clear();
            var now = brain.Cells[edit].Now;
            bool search = !string.IsNullOrWhiteSpace(PickQuery.Text);
            PickHint.Visibility = PickQuery.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            CatBar.Visibility = search ? Visibility.Collapsed : Visibility.Visible;
            var options = search ? LibraryPanel.Search(PickQuery.Text) : Data.All.Where(x => x.Cat == cat);
            foreach (var s in options.OrderByDescending(x => set.Favorites.Contains(x.Name)))
            {
                var g = new StackPanel { Width = 70 };
                g.Children.Add(new Image { Source = Data.Thumb(s), Width = 46, Height = 46 });
                g.Children.Add(new TextBlock { Text = s.Name, FontSize = 12, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, Height = 34, Margin = new Thickness(0, 4, 0, 0) });
                var b = new Button { Content = g, Padding = new Thickness(3, 7, 3, 3), Margin = new Thickness(0, 0, 5, 5), ToolTip = s.Name + "　" + s.Arrows, BorderBrush = s == now ? Res("Hot") : Res("Line") };
                b.Click += (o, a) =>
                {
                    if (ModeAuto.IsChecked == true) ModeFixed.IsChecked = true;
                    if (ModeHand.IsChecked == true) brain.SetHand(edit, s); else brain.SetFixed(edit, s);
                    Listen(null);
                    ShowPicks();
                    Draw();
                };
                Picks.Children.Add(b);
            }
            if (Picks.Children.Count == 0) Picks.Children.Add(new TextBlock { Text = "找不到戰備，請縮短關鍵字或清除搜尋。", Foreground = Res("Dim") });
            PickScroll.ScrollToTop();
        }

        // ---------- 設定 ----------
        void OnPause(object o, RoutedEventArgs e) => TogglePause();
        public void TogglePause() { if (!set.Ready) return; engine.Paused = !engine.Paused; Draw(); PauseChanged?.Invoke(); }

        void OnSettings(object o, RoutedEventArgs e)
        {
            StopEdit();
            Home.Visibility = Visibility.Collapsed;
            SetPage.Visibility = Visibility.Visible;
            TrayBox.IsChecked = set.CloseToTray;
            QuickBox.IsChecked = set.QuickPause;
            BootBox.IsChecked = Boot.On;
            LayoutText.Text = "";
            DrawClash();
            keysSet.Show(set, Config);
        }

        void OnBack(object o, RoutedEventArgs e)
        {
            keysSet.Cancel();
            Listen(null);
            SetPage.Visibility = Visibility.Collapsed;
            Home.Visibility = Visibility.Visible;
            Draw();
        }

        readonly List<Action> times = new List<Action>();
        void AddTime(string name, int a, int b, Func<int> get, Action<int> put)
        {
            var g = new Grid { Margin = new Thickness(0, 3, 0, 3) };
            foreach (double w in new[] { 190.0, 0, 90 }) g.ColumnDefinitions.Add(new ColumnDefinition { Width = w == 0 ? new GridLength(1, GridUnitType.Star) : new GridLength(w) });
            var s = new Slider { Minimum = a, Maximum = b, TickFrequency = 5, SmallChange = 5, LargeChange = 20, Value = get(), VerticalAlignment = VerticalAlignment.Center };
            var t = new TextBlock { Text = get() + " 毫秒", TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
            var n = new TextBlock { Text = name, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(s, 1); Grid.SetColumn(t, 2);
            g.Children.Add(n); g.Children.Add(s); g.Children.Add(t);
            s.ValueChanged += (o, e) => { put((int)s.Value); t.Text = (int)s.Value + " 毫秒"; SaveKeys(); };
            times.Add(() => s.Value = get());
            Times.Children.Add(g);
        }

        void OnTimesReset(object o, RoutedEventArgs e)
        {
            set.MenuDown = set.KeyDown = set.KeyGap = 50; set.MenuWait = 200;
            foreach (var f in times) f();
            SaveKeys();
        }

        readonly DispatcherTimer saver = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
        public void SaveKeys()
        {
            engine.Plan = set.ToPlan();
            DrawClash();
            if (saver.Tag == null) { saver.Tag = 1; saver.Tick += (o, e) => { saver.Stop(); set.Save(); }; }
            saver.Stop(); saver.Start(); // 拉滑桿時不要一直寫檔
        }

        /// <summary>遊戲的按鍵設定變了（或剛開程式），重讀一次。</summary>
        public void ConfigChanged(GameConfig c)
        {
            Config = c;
            engine.QuickPause = set.QuickEnabled(c);
            if (set.FollowGame && c?.Keys != null) { set.Keys = c.Keys; SaveKeys(); }
            keysWiz.Show(set, c); keysSet.Show(set, c);
        }

        void OnLayout(object o, RoutedEventArgs e)
        {
            brain.SetKeys(Settings.Layout(int.Parse((string)((Button)o).Tag)));
            LayoutText.Text = "換好了：" + ((Button)o).Content;
            DrawClash();
        }

        void OnTrayBox(object o, RoutedEventArgs e) { set.CloseToTray = TrayBox.IsChecked == true; set.Save(); }
        void OnBootBox(object o, RoutedEventArgs e) { Boot.On = BootBox.IsChecked == true; BootBox.IsChecked = Boot.On; }
        void OnAgain(object o, RoutedEventArgs e) => ShowWizard(1);
        void OnFolder(object o, RoutedEventArgs e) { Directory.CreateDirectory(Settings.Dir); Process.Start("explorer.exe", "\"" + Settings.Dir + "\""); }
        void OnSponsor(object o, RoutedEventArgs e) => Process.Start(new ProcessStartInfo(Sponsor) { UseShellExecute = true });
        void OnLicense(object o, RoutedEventArgs e)
        {
            string d = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "LICENSES");
            if (Directory.Exists(d)) Process.Start("explorer.exe", "\"" + d + "\"");
            else MessageBox.Show(this, "找不到授權檔。重新安裝一次就會有。", Title);
        }

        // ---------- 第一次開啟 ----------
        void ShowWizard(int n)
        {
            step = n;
            Listen(null);
            keysWiz.Cancel();
            Home.Visibility = SetPage.Visibility = Visibility.Collapsed;
            Wizard.Visibility = Visibility.Visible;
            var w = new FrameworkElement[] { W1, W2, W3, W4 };
            for (int i = 0; i < 4; i++) w[i].Visibility = i == n - 1 ? Visibility.Visible : Visibility.Collapsed;
            WizStep.Text = $"第 {n} 步，共 4 步";
            WizTitle.Text = new[] { "歡迎", "遊戲裡的按鍵", "你的鍵盤", "設定好了" }[n - 1];
            WizBack.Visibility = n > 1 ? Visibility.Visible : Visibility.Hidden;
            WizNext.Content = n == 4 ? "開始使用" : "下一步";
            Agree.IsChecked = Agree.IsChecked == true || set.Ready;
            WizNext.IsEnabled = n != 1 || Agree.IsChecked == true;
            if (n == 2) keysWiz.Show(set, Config);
            if (n == 3)
            {
                for (int i = 0; i < 3; i++) (new[] { L0, L1, L2 })[i].IsChecked = brain.Cells.Select(c => c.On).SequenceEqual(Settings.Layout(i));
                DrawTry(-1);
                ListenTry();
            }
            if (n == 4) BootWiz.IsChecked = Boot.On;
        }

        void ListenTry() => Listen(c =>
        {
            int i = Array.FindIndex(brain.Cells, x => x.On.Equals(c));
            DrawTry(i);
            TryText.Text = i >= 0 ? $"按對了：{c}" : $"你按的是「{c}」，不在這 9 顆裡。沒有這些鍵的話，換一種排法。";
            engine.Capture(new WindowInteropHelper(this).Handle);
        });

        void DrawTry(int on)
        {
            for (int i = 0; i < 9; i++)
            {
                var t = (TextBlock)tries[i].Child;
                t.Text = brain.Cells[i].On.ToString();
                tries[i].Background = i == on ? Res("Hot") : Res("Card");
                t.Foreground = i == on ? Brushes.Black : Res("Ink");
            }
        }

        void OnAgree(object o, RoutedEventArgs e) => WizNext.IsEnabled = Agree.IsChecked == true;
        void OnWizLayout(object o, RoutedEventArgs e) { brain.SetKeys(Settings.Layout(int.Parse((string)((RadioButton)o).Tag))); DrawTry(-1); DrawClash(); }
        void OnWizBack(object o, RoutedEventArgs e) => ShowWizard(step - 1);

        void OnWizNext(object o, RoutedEventArgs e)
        {
            if (step < 4) { ShowWizard(step + 1); return; }
            if (Boot.On != (BootWiz.IsChecked == true)) Boot.On = BootWiz.IsChecked == true;
            set.Ready = true;
            engine.QuickPause = set.QuickEnabled(Config);
            set.Save();
            step = 0;
            Wizard.Visibility = Visibility.Collapsed;
            Home.Visibility = Visibility.Visible;
            engine.Paused = false;
            PauseChanged?.Invoke();
            Draw();
        }

        // ---------- 關視窗 ----------
        public event Action<bool> Hidden_; // true：第一次縮下去，要跟使用者說在哪裡
        protected override void OnClosing(CancelEventArgs e)
        {
            if (LibraryHost.Visibility == Visibility.Visible) OnHome(null, null);
            Listen(null);
            if (!Quit && set.Ready && set.CloseToTray)
            {
                e.Cancel = true;
                StopEdit();
                Hide();
                bool first = !set.TrayTold;
                if (first) { set.TrayTold = true; set.Save(); }
                Hidden_?.Invoke(first);
            }
            base.OnClosing(e);
        }

        public void Front()
        {
            Show();
            if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
            Activate();
            Native.SetForegroundWindow(new WindowInteropHelper(this).Handle);
        }
    }

    /// <summary>一格：按鍵、圖示、名字。</summary>
    sealed partial class CellView : Button
    {
        readonly MainWindow win;
        readonly TextBlock key = new TextBlock { FontWeight = FontWeights.Bold, FontSize = 13, Foreground = Brushes.Black, TextTrimming = TextTrimming.CharacterEllipsis }, tag = new TextBlock { FontSize = 12 }, name = new TextBlock
        { TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, MaxHeight = 40, FontSize = 14 };
        readonly Border chip;
        readonly Image img = new Image { Width = 62, Height = 62 };
        readonly TextBlock none = new TextBlock { FontSize = 34, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        Combo shownKey;
        bool drawn, selected, shownUnsure, shownListening;

        public CellView(MainWindow w)
        {
            win = w;
            Style = (Style)w.FindResource(typeof(Button));
            Margin = new Thickness(4);
            Padding = new Thickness(7);
            HorizontalContentAlignment = HorizontalAlignment.Stretch;
            VerticalContentAlignment = VerticalAlignment.Stretch;
            chip = new Border { CornerRadius = new CornerRadius(5), Padding = new Thickness(5, 3, 5, 3), HorizontalAlignment = HorizontalAlignment.Left, Child = key };
            var top = new DockPanel();
            DockPanel.SetDock(tag, Dock.Right);
            tag.VerticalAlignment = VerticalAlignment.Center;
            top.Children.Add(tag);
            top.Children.Add(chip);
            var g = new Grid();
            foreach (var h in new[] { GridLength.Auto, new GridLength(1, GridUnitType.Star), new GridLength(40) }) g.RowDefinitions.Add(new RowDefinition { Height = h });
            BuildCooldown();
            Grid.SetRow(cooldown, 1); Grid.SetRow(none, 1); Grid.SetRow(name, 2);
            name.VerticalAlignment = VerticalAlignment.Center;
            g.Children.Add(top); g.Children.Add(cooldown); g.Children.Add(none); g.Children.Add(name);
            Content = g;
        }

        public void Show(Cell c, int i, bool on, bool listening)
        {
            Brush R(string n) => (Brush)win.FindResource(n);
            if (!drawn || selected != on)
            {
                selected = on;
                Background = on ? R("CardHot") : R("Card");
                BorderBrush = on ? R("Hot") : R("Line");
                BorderThickness = new Thickness(on ? 2 : 1);
            }
            var s = c.Now;
            var mode = c.Hand != null ? "只換這場" : c.Fixed != null ? "固定" : "自動";
            if (drawn && s == Current && mode == tag.Text && shownKey.Equals(c.On) &&
                shownUnsure == c.Unsure && shownListening == listening) return;
            drawn = true;
            Current = s;
            shownKey = c.On;
            shownUnsure = c.Unsure;
            shownListening = listening;
            cooldown.Visibility = s == null ? Visibility.Collapsed : Visibility.Visible;
            key.Text = listening ? "請按鍵…" : shownKey.ToString();
            chip.Background = R("Hot");
            tag.Text = mode;
            tag.Foreground = R("Dim");
            img.Source = s == null ? null : Data.Thumb(s);
            none.Text = s != null ? "" : c.Unsure ? "？" : "—";
            none.Foreground = c.Unsure ? R("Warn") : R("Line");
            name.Text = s != null ? s.Name : c.Unsure ? "看不準，點我自己選" : MainWindow.AutoText(i);
            name.Foreground = s != null ? R("Ink") : c.Unsure ? R("Warn") : R("Dim");
            string hint = s == null ? "點一下可以改按鍵或自己選戰備" : "左鍵改鍵或選戰備，右鍵或 Shift+F10 校正冷卻";
            ToolTip = s == null ? hint : shownKey + "　" + s.Name + "　" + s.Arrows + "\n" + hint;
            System.Windows.Automation.AutomationProperties.SetHelpText(this, hint);
            cooldownDrawn = false;
        }
    }

    /// <summary>遊戲裡怎麼叫戰備：自動讀到的，或自己選。</summary>
    sealed class GameKeysPanel : StackPanel
    {
        readonly MainWindow win;
        Settings set;
        GameConfig cfg;
        readonly TextBlock note = new TextBlock { TextWrapping = TextWrapping.Wrap, LineHeight = 25 };
        readonly CheckBox follow = new CheckBox { Content = "自動跟著遊戲的設定", Margin = new Thickness(0, 12, 0, 12) };
        readonly Button menu = new Button { MinWidth = 150 };
        readonly RadioButton hold, tap, arrows, wasd, other;
        readonly WrapPanel four = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
        readonly Button[] dir = new Button[4];
        readonly StackPanel manual = new StackPanel();
        Button waiting;

        public GameKeysPanel(MainWindow w)
        {
            win = w;
            RadioButton Tab(string t, string g) => new RadioButton { Content = t, GroupName = g + GetHashCode(), Style = (Style)w.FindResource("Tab") };
            hold = Tab("按住", "h"); tap = Tab("按一下", "h"); arrows = Tab("↑↓←→", "d"); wasd = Tab("WASD", "d"); other = Tab("其他鍵", "d");
            Children.Add(note); Children.Add(follow); Children.Add(manual);
            void Row(string t, params UIElement[] e)
            {
                var p = new WrapPanel { Margin = new Thickness(0, 5, 0, 5) };
                p.Children.Add(new TextBlock { Text = t, Width = 170, VerticalAlignment = VerticalAlignment.Center });
                foreach (var x in e) p.Children.Add(x);
                manual.Children.Add(p);
            }
            Row("打開戰備選單的鍵", menu);
            Row("打開的方式", hold, tap);
            Row("輸入方向用", arrows, wasd, other);
            manual.Children.Add(four);
            for (int i = 0; i < 4; i++)
            {
                int n = i;
                dir[i] = new Button { Margin = new Thickness(0, 0, 8, 0) };
                dir[i].Click += (o, a) => Wait(dir[n], k => { var d = (int[])set.Keys.Dirs.Clone(); d[n] = k; Put(set.Keys.Menu, set.Keys.Hold, d); });
                four.Children.Add(dir[i]);
            }
            follow.Click += (o, a) => { set.FollowGame = follow.IsChecked == true; if (set.FollowGame && cfg?.Keys != null) set.Keys = cfg.Keys; win.SaveKeys(); Draw(); };
            menu.Click += (o, a) => Wait(menu, k => Put(k, set.Keys.Hold, set.Keys.Dirs));
            hold.Click += (o, a) => Put(set.Keys.Menu, true, set.Keys.Dirs);
            tap.Click += (o, a) => Put(set.Keys.Menu, false, set.Keys.Dirs);
            arrows.Click += (o, a) => Put(set.Keys.Menu, set.Keys.Hold, new[] { Key.Up, Key.Down, Key.Left, Key.Right });
            wasd.Click += (o, a) => Put(set.Keys.Menu, set.Keys.Hold, new[] { Key.W, Key.S, Key.A, Key.D });
            other.Click += (o, a) => { four.Visibility = Visibility.Visible; };
        }

        void Wait(Button b, Action<int> f)
        {
            Cancel();
            waiting = b;
            b.Content = "請按鍵…";
            win.Listen(c => { waiting = null; win.Listen(null); f(c.Key); });
        }

        public void Cancel() { if (waiting == null) return; waiting = null; win.Listen(null); Draw(); }

        void Put(int m, bool h, int[] d)
        {
            var k = new GameKeys { Menu = m, Hold = h, Dirs = d };
            if (!k.Ok) { Draw(); note.Text = "同一顆鍵不能用兩次，請換一顆。"; return; }
            set.Keys = k;
            win.SaveKeys();
            Draw();
        }

        public void Show(Settings s, GameConfig c) { set = s; cfg = c; if (waiting == null) Draw(); }

        void Draw()
        {
            if (set == null) return;
            bool can = cfg?.Keys != null;
            string how = $"{(set.Keys.Hold ? "按住" : "按一下")}「{Key.Name(set.Keys.Menu)}」，再按 {string.Join(" ", set.Keys.Dirs.Select(Key.Name))}";
            note.Text = !can ? (cfg == null ? "找不到遊戲的設定檔，請照你在遊戲裡的設定選。" : "遊戲設定檔裡的戰備按鍵看不懂，請自己選。")
                : !set.FollowGame ? "現在用你自己選的：" + how
                : cfg.AllDefault ? $"你沒有改過遊戲的戰備按鍵，所以用遊戲預設：{how}。如果跟你在遊戲裡看到的不一樣，取消勾選再自己選。"
                : $"已經從遊戲設定讀到了：{how}。";
            follow.Visibility = can ? Visibility.Visible : Visibility.Collapsed;
            follow.IsChecked = set.FollowGame && can;
            manual.IsEnabled = !can || !set.FollowGame;
            manual.Opacity = manual.IsEnabled ? 1 : 0.55;
            var k = set.Keys;
            menu.Content = Key.Name(k.Menu);
            (k.Hold ? hold : tap).IsChecked = true;
            bool a = k.Dirs.SequenceEqual(new[] { Key.Up, Key.Down, Key.Left, Key.Right }), b = k.Dirs.SequenceEqual(new[] { Key.W, Key.S, Key.A, Key.D });
            (a ? arrows : b ? wasd : other).IsChecked = true;
            four.Visibility = a || b ? Visibility.Collapsed : Visibility.Visible;
            for (int i = 0; i < 4; i++) dir[i].Content = "上下左右"[i] + "：" + Key.Name(k.Dirs[i]);
        }
    }
}
