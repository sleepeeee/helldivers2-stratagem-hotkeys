using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using HD2Hotkeys;

static class FieldTests
{
    // 僅在 GitHub 的獨立 Windows 桌面執行，會用測試資料取代其剪貼簿。
    public static void Keyboard(MainWindow w, Brain b, Engine engine, Action<bool, string> check, string sample)
    {
        if (Environment.GetEnvironmentVariable("GITHUB_ACTIONS") != "true") throw new InvalidOperationException("限遠端測試桌面");
        void Pump()
        {
            var frame = new System.Windows.Threading.DispatcherFrame();
            var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(180) };
            timer.Tick += (o, e) => { timer.Stop(); frame.Continue = false; };
            timer.Start();
            System.Windows.Threading.Dispatcher.PushFrame(frame);
        }
        void Click(Button btn) { btn.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump(); }
        void HomeClick(string name) => Click((Button)w.FindName(name));
        w.Front();
        Pump();
        check(w.IsActive, "測試視窗取得前景");
        var presets = File.ReadAllText(Path.Combine(Path.GetDirectoryName(sample), "presets.txt"))
            .Replace("\r\n", "\n").Split(new[] { "\n\n" }, StringSplitOptions.RemoveEmptyEntries);
        var rejected = presets.Select((s, i) => Profile.ReadFour(s) == null ? i + 1 : 0).Where(i => i != 0).ToArray();
        check(presets.Length > 0 && rejected.Length == 0,
            $"逐筆核對瀏覽器複製的 {presets.Length} 套戰備清單" + (rejected.Length == 0 ? "" : "，不符序號 " + string.Join(",", rejected)));
        Clipboard.SetText(File.ReadAllText(sample));
        HomeClick("ProfilesBtn");
        HomeClick("PasteBtn");
        check(((Button)w.FindName("TempImportBtn")).IsVisible && b.Cells[0].Hand == null, "實際配裝清單貼入後只預覽");
        HomeClick("TempImportBtn");
        check(new[] { 0, 1, 3, 4 }.Select(i => b.Cells[i].Hand?.Name).SequenceEqual(
            new[] { "機炮", "軌道步行者彈幕", "飛鷹機槍掃射", "軌道120mm高爆彈彈幕" }), "瀏覽器複製的戰備和順序在 Windows 一致");
        HomeClick("UndoBtn");
        check(b.Cells.Take(6).All(c => c.Now == null), "貼上配裝後能整批復原");
        engine.Paused = false;
        Click((Button)((Panel)w.FindName("Pad")).Children[0]);
        var query = (TextBox)w.FindName("PickQuery");
        query.Focus(); query.Text = "UDRLU"; Pump();
        check(((Panel)w.FindName("Picks")).Children.Count > 0 && query.IsKeyboardFocused, "改鍵時可切到指令搜尋");
        Click((Button)((Panel)w.FindName("Pad")).Children[1]);
        HomeClick("LibraryBtn");
        var lib = (LibraryPanel)((ContentControl)w.FindName("LibraryHost")).Content;
        var feedback = (TextBlock)lib.FindName("Feedback");
        ((TextBox)lib.FindName("Query")).Text = Data.Reinforce;
        Click((Button)lib.FindName("Start"));
        bool training = w.IsActive && ((Border)lib.FindName("Training")).IsKeyboardFocused;
        check(training, "從改鍵進練習，輸入焦點在方向列");
        if (training)
            foreach (int key in new[] { Key.Up, Key.S, Key.Right, Key.A, Key.W })
            {
                if (!w.IsActive) throw new InvalidOperationException("測試桌面失焦");
                Engine.Output(key, false); Engine.Output(key, true); Pump();
            }
        check(feedback.Text.Contains("答對") && engine.History.Read().Recent.Length == 0 && b.Cells[1].On.Equals(Settings.Layout(0)[1]),
            "Windows 方向鍵與 WASD 完成練習，沒改鍵也沒送戰備");
        Click((Button)lib.FindName("Start"));
        var another = new Window { Width = 320, Height = 160, Title = "測試切換前景" };
        another.Show(); another.Activate(); Pump();
        check(!w.IsActive && feedback.Text.Contains("停止"), "實際切換視窗會停止練習");
        another.Close(); w.Hide();
    }

    public static void Model(Action<bool, string> check)
    {
        string root = Settings.Dir;
        Settings.Dir = Path.Combine(root, "profiles");
        try
        {
            Directory.CreateDirectory(Settings.Dir);
            File.WriteAllText(Path.Combine(Settings.Dir, "設定.json"), "{\"Ready\":true,\"Version\":1,\"MenuWait\":375}");
            var set = Settings.Load();
            check(set.Ready && set.MenuWait == 375 && set.Profiles.Length == 0 && set.Favorites.Length == 0 && !set.QuickPause,
                "舊版沒有方案、收藏和 F10 選項仍能讀取");
            using (var engine = new Engine { Paused = true })
            using (var b = new Brain(engine, set))
            {
                var laser = Data.Find("軌道雷射");
                var temp = Data.Find("傳送背包");
                b.SetFixed(1, laser);
                b.SetHand(1, temp);
                b.SetKeys(Settings.Layout(3));
                check(b.Cells[0].On.Key == (Key.Vk | 0x7F) && b.Cells[8].On.Key == (Key.Vk | 0x87), "F16 至 F24 排法");
                var snap = b.Snapshot();
                check(snap[1].Fixed == laser.Name && b.Cells[1].Now == temp && snap[2].Fixed == null, "只保留固定與自動，不把臨時選擇固化");
                string err = set.AddProfile("　火力　", snap);
                check(err == null && set.Profiles.Single().Name == "火力" && set.AddProfile("火力", snap) != null &&
                    set.AddProfile("  ", snap) != null && set.AddProfile("換\n行", snap) != null && set.AddProfile(new string('x', 25), snap) != null, "方案名字正規化與防止誤蓋");
                snap[1].Fixed = null;
                check(set.Profiles[0].Cells[1].Fixed == laser.Name, "方案不可跟著物件變動");
                b.SetKeys(Settings.Layout(1));
                b.SetFixed(1, null);
                var before = b.Snapshot();
                bool Reject(CellSave[] bad) => !b.Apply(bad) && before.Select(x => x.On + x.Fixed).SequenceEqual(b.Snapshot().Select(x => x.On + x.Fixed));
                var invalid = b.Snapshot(); invalid[0].Fixed = "不明戰備";
                check(Reject(invalid) && Reject(null) && Reject(invalid.Take(8).ToArray()), "未知戰備和缺格要整組拒絕");
                invalid = b.Snapshot(); invalid[0] = invalid[1];
                check(Reject(invalid), "重複按鍵不套用");
                invalid = b.Snapshot(); invalid[8].Fixed = null;
                check(Reject(invalid), "固定列不能變空白");
                foreach (string raw in new[] { null, "亂", "0:15B", "0:136", "0:1041", "0:1001", "1:1D", "0:2001", "0:2009", "2:39", "0:FFF", "8:47", "0:0" })
                {
                    invalid = b.Snapshot(); invalid[0].On = raw;
                    check(Reject(invalid), "不接受無效或保留按鍵 " + raw);
                }
                check(b.Undo() && b.Cells[1].Fixed == laser && b.Cells[1].Hand == temp, "無效方案不污染復原點");
                check(b.Apply(set.Profiles[0].Cells) && b.Cells[1].Now == laser && b.Cells[0].On.Equals(Settings.Layout(3)[0]), "一次套用並取消臨時指定");
                check(b.Undo() && b.Cells[1].Now == temp && b.Cells[0].On.Equals(Settings.Layout(1)[0]), "可復原套用前的按鍵與臨時格");
                b.ClearHands();
                check(b.Cells[1].Now == laser && b.CanUndo, "清除臨時指定後保留固定戰備");
                b.ResetSlots();
                check(b.Cells[1].Now == null && b.Cells[0].On.Equals(Settings.Layout(1)[0]) && b.Cells[6].Fixed.Name == Data.Reinforce, "恢復自動與底排預設，保留鍵位");
                const string list = "守點\r\n主武器　範例\r\n戰備 1　AC-8 機炮 ↓ ← ↓ ↑ ↑ →\r\n戰備 2　LAS-99 類星體大炮 ↓ ↓ ↑ ← →\r\n戰備 3　飛鷹機槍掃射 ↑ → →\r\n戰備 4　TD-220 堡壘Mk XVI ← ↓ → ↓ ← ↓ ↑ ↓ ↑";
                var four = Profile.ReadFour(list);
                check(four != null && four.Length == 4 && four[0].Name == "機炮" && four[3].Name == "堡壘MK XVI", "配裝清單以名稱和指令雙重核對，接受型號、炮與砲");
                check(Profile.ReadFour(null) == null && Profile.ReadFour("只有文字") == null && Profile.ReadFour(list.Replace("機炮", "哨戒機炮")) == null &&
                    Profile.ReadFour(list.Replace("↑ → →", "→ → ↑")) == null && Profile.ReadFour(list.Replace("戰備 2", "戰備 3")) == null &&
                    Profile.ReadFour(list.Replace("飛鷹機槍掃射 ↑ → →", "機炮 ↓ ← ↓ ↑ ↑ →")) == null, "缺格、重複、名稱或指令不符不匯入");
                b.SetHand(2, temp);
                b.UseFour(four, false);
                check(b.Cells[0].Now == four[0] && b.Cells[1].Now == four[1] && b.Cells[3].Now == four[2] &&
                    b.Cells[4].Now == four[3] && b.Cells[2].Now == temp && b.Snapshot()[0].Fixed == null, "只套用四個自選格，保留任務格和鍵位");
                check(b.Undo() && b.Cells[0].Now == null && b.Cells[2].Now == temp, "復原四格只需一次");
                b.UseFour(four, true);
                check(Settings.Load().Cells[4].Fixed == four[3].Name && b.Undo(), "從配裝清單固定四格並復原");
                set.Favorites = new[] { null, laser.Name, "不存在", laser.Name };
                set.QuickPause = true;
                set.Save();
                var back = Settings.Load();
                check(back.Favorites.SequenceEqual(new[] { laser.Name }) && back.QuickPause && back.Profiles.Length == 1 &&
                    back.Profiles[0].Cells[1].Fixed == laser.Name && back.MenuWait == 375, "收藏、方案和既有設定存檔再載入");
                check(set.RenameProfile(set.Profiles[0], "機器人") == null && Settings.Load().Profiles[0].Name == "機器人", "方案改名後可重開");
                check(set.RemoveProfile(set.Profiles[0]) && Settings.Load().Profiles.Length == 0, "移除方案不動現在的九格");
                var bind = new Bind { On = new Combo(0x48), Strat = laser, Cell = 1 };
                for (int n = 1; n <= 40; n++) engine.History.Record(bind, n % 3 != 0, n);
                var info = engine.History.Read();
                check(info.Sent == 27 && info.Cancelled == 13 && info.Recent.Length == 30 && info.Recent.First().Milliseconds == 40 && info.Recent.Last().Milliseconds == 11,
                    "本次送出及取消分開計數，明細只保留最近 30 次");
                engine.History.Clear();
                check(engine.History.Read().Recent.Length == 0 && engine.History.Read().Sent == 0, "清空本次統計");
            }
        }
        finally { Settings.Dir = root; }
    }

    public static void Pages(MainWindow window, Brain b, Engine engine, Action<bool, string> check, Action<string> shot)
    {
        T Find<T>(string name) where T : class => (T)window.FindName(name);
        void Click(string name) => Find<Button>(name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Click("ProfilesBtn");
        Find<TextBox>("ProfileName").Text = "防守";
        Click("SaveProfileBtn");
        check(Find<ListBox>("ProfileList").Items.Count == 1 && Find<Button>("ApplyProfileBtn").IsEnabled, "介面新增並選取方案");
        shot("profiles");
        check(!window.TryPreviewFour("未選戰備") && b.Cells[0].Fixed == null, "拒絕無效清單且保持配置");
        check(window.TryPreviewFour("戰備 1　AC-8 機炮 ↓ ← ↓ ↑ ↑ →\n戰備 2　軌道步行者彈幕 → ↓ → ↓ → ↓\n戰備 3　飛鷹機槍掃射 ↑ → →\n戰備 4　軌道120mm高爆彈彈幕 → → ↓ ← → ↓") &&
            b.Cells[0].Fixed == null && b.Cells[0].Hand == null, "預覽不改動九格");
        shot("import");
        Click("CancelImportBtn");
        b.SetFixed(0, Data.Find("增援"));
        Click("ApplyProfileBtn");
        check(b.Cells[0].Fixed == null && b.Cells[0].Now?.Name == "軌道380mm高爆彈彈幕" && b.Cells[3].Unsure, "套用後重算辨識，不確定的繼續空白");
        Click("UndoBtn");
        check(b.Cells[0].Now?.Name == "增援", "首頁復原上次配置");
        b.SetHand(0, Data.Find("軌道雷射"));
        Click("ClearHandsBtn");
        check(b.Cells[0].Now?.Name == "增援", "首頁清除只換這場");
        typeof(Brain).GetMethod("NewMatch", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).Invoke(b, null);
        check(!b.CanUndo && !b.Undo() && b.Cells.All(c => c.Hand == null), "下一場不復活上一場的手動格");
        b.ResetSlots();
        engine.History.Record(new Bind { Cell = 1, On = new Combo(0x48), Strat = Data.Find("增援") }, true, 1.35);
        Click("HistoryBtn");
        check(Find<TextBlock>("ReportSummary").Text.Contains("1") && Find<Panel>("HistoryList").Children.Count == 1, "檢查頁呈現本次紀錄");
        shot("activity");
        Click("ClearHistoryBtn");
        check(engine.History.Read().Recent.Length == 0, "介面能清除紀錄");
        Click("ReportBack");
        Click("LibraryBtn");
        var panel = (LibraryPanel)Find<ContentControl>("LibraryHost").Content;
        LibraryTests.Run(panel, check, shot, () => Click("LibraryBtn"));
        check(engine.History.Read().Recent.Length == 0, "練習沒有送鍵紀錄");
    }
}
