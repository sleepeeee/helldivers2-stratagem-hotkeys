// 把介面每一頁畫成圖檔，不會跳出視窗。用法：ui.exe 輸出資料夾 [縮放]
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using HD2Hotkeys;

static partial class U
{
    static int failed;
    static void Is(bool ok, string name)
    {
        if (!ok) failed++;
        Console.WriteLine((ok ? "過 " : "★沒過 ") + name);
    }
    const BindingFlags F = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
    static object Call(object o, string m, params object[] a) => o.GetType().GetMethod(m, F).Invoke(o, a);
    static Img Open(string name)
    {
        var f = new FormatConvertedBitmap(BitmapFrame.Create(new Uri(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "frames", name)), BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad), PixelFormats.Rgb24, null, 0);
        var raw = new byte[f.PixelWidth * f.PixelHeight * 3];
        f.CopyPixels(raw, f.PixelWidth * 3, 0);
        var r = new Img(f.PixelWidth, f.PixelHeight);
        for (int i = 0; i < raw.Length; i++) r.P[i] = raw[i];
        return r;
    }
    static void Test()
    {
        CooldownBookTests.Run(Is);
        FieldTests.Model(Is);
        string K(string t, string dev, string inp, int id) => "{\n trigger = \"" + t + "\"\n device_type = \"" + dev + "\"\n input = \"" + inp + "\"\n threshold = 0.2\n input_type = \"Button\"\n fixed_layout_id = " + id + "\n}\n";
        var d = GameConfig.Parse("// x\nsettings = {\n mouse_sensitivity = [\n 0.07\n 0.07\n ]\n}\n");
        Is(d.AllDefault && d.Keys.Menu == Key.LCtrl && d.Keys.Hold && d.Keys.Dirs[0] == Key.W, "沒改過按鍵：用預設，按住左 Ctrl + WASD");
        var m = GameConfig.Parse("Stratagem = {\n Start = [\n" + K("Hold", "Mouse", "MouseButton4", 0) + "]\n Up = [\n" + K("Press", "Keyboard", "numpad 8", 72) + "]\n}\n");
        Is(m.Keys != null && m.Keys.Menu == Key.X1 && m.Keys.Hold && m.Keys.Dirs[0] == 0x48, "選單鍵是滑鼠側鍵、方向上是數字鍵盤 8（不會跟 ↑ 搞混）");
        var x = GameConfig.Parse("Stratagem = {\n Start = [\n" + K("DoubleTap", "Keyboard", "q", 16) + "]\n}\n");
        Is(x.Keys == null, "看不懂的打開方式：請使用者自己選");
        var g = GameConfig.Parse("Stratagem = {\n Start = [\n" + K("Hold", "PadXBOX", "XboxLeftShoulder", 0) + "]\n}\n");
        Is(g.AllDefault && g.Keys != null, "只改過手把：鍵盤用預設");
        Is(new[] { "", "// 無內容", "亂七八糟 {{{ ]]]", "Stratagem = {\n Start = [", "settings = { ]" }
            .All(text => GameConfig.Parse(text) == null), "空白、亂碼、未寫完和括號錯誤的設定不覆寫上次的按鍵");
        Is(Combo.Load("1:47").Equals(new Combo(0x47, 1)) && Combo.Load("爛").Key == 0 && Combo.Load(null).Key == 0, "觸發鍵存讀");
        Is(Key.FromHook(0x24, 0x47, false) == Key.FromHook(0x67, 0x47, false), "NumLock 開或關，數字鍵盤 7 是同一顆");
        Is(Key.FromHook(0x24, 0x47, true) == 0x147, "真的 Home 鍵不是數字鍵盤 7");
        Is(Key.FromHook(0x7C, 0x64, false) == Key.FromHook(0x7C, 0, false), "F13 不管掃描碼是什麼都一樣");
        // 強化給的戰備，指令跟自己選的不一樣
        var bs = HD2Hotkeys.Settings.Load(); var be = new Engine { Paused = true }; var br = new Brain(be, bs);
        Slot Sl(string n) => new Slot { State = Seen.Known, Id = Data.Find(n).Id };
        void Put(string[] mine, params string[] mission) => Call(br, "Use", new Card { Mine = mine.Select(Sl).ToArray(), Mission = mission.Select(n => Data.Find(n).Id).ToList() }, "測試");
        Put(new[] { "哨戒機槍", "哨戒格林炮", "哨戒機炮", "哨戒迫擊炮" }, "軌道彩紙秀", "焚燒者FRV");
        Is(br.Cells[2].Now?.Code == "DLDRLDUUU" && br.Cells[2].Now.Name == "焚燒者FRV（強化）", "任務列的焚燒者FRV：用強化的指令，放在 9");
        Put(new[] { "焚燒者FRV", "哨戒格林炮", "哨戒機炮", "哨戒迫擊炮" }, "反坦克消耗品");
        Is(br.Cells[0].Now?.Code == "LDRLDUU" && br.Cells[2].Now?.Code == "DDLUU", "自己選的焚燒者FRV：用一般指令；強化給的反坦克用另一組");
        Is(Data.Icons == 122 && Data.All.Select(q => q.Code).Distinct().Count() == Data.All.Length && Data.Thumb(Data.Find("焚燒者FRV（強化）")) == Data.Thumb(Data.Find("焚燒者FRV")), "每個戰備的指令都不重複，圖示共用");
        void Feed(Strat item, int seconds, long at)
        {
            var rows = new List<CooldownReading> { new CooldownReading(item.Icon, CooldownPhase.Cooling, seconds, .5) };
            Call(br, "ObserveCooldowns", rows, at);
            Call(br, "ObserveCooldowns", rows, at+250);
        }
        var received = br.Cells[2].Now;
        var carried = br.Cells[0].Now;
        var before = br.Cells.Select(c=>c.Now).ToArray();
        // 直接使用下載頁的繁中畫面。示範圖已縮小且與程式並排，固定增援位置，只測讀秒與交給九格的路徑。
        var sample = Path.GetFullPath(Path.Combine(Directory.Exists("public/images") ? "public/images" : "docs/images","mission2.jpg"));
        var game = Open(sample).Crop(0,0,150,66);
        var timers = new Recog { HudScale=1 }.ReadCooldowns(game,16,35,480);
        Call(br, "ObserveCooldowns", timers, 100L);
        Call(br, "ObserveCooldowns", timers, 400L);
        var reinforcement = br.Cooldowns.Read(Data.Find(Data.Reinforce).Id, 400);
        Is(reinforcement.Phase==CooldownPhase.Cooling && reinforcement.Seconds==24 && !reinforcement.Manual,
            "繁中示範圖增援 0:24 經兩次確認後進入九格，秒數由畫面取得");
        Feed(received, 45, 1000);
        Feed(carried, 60, 1500);
        Is(before.SequenceEqual(br.Cells.Select(c=>c.Now)) && br.Cooldowns.Read(received.Id, 2000).Seconds == 44 &&
            br.Cooldowns.Read(received.Icon, 2000).Phase == CooldownPhase.Unknown,
            "自選已滿仍核對任務額外給的戰備，單列校時保留九格");
        Put(new[] { "哨戒機炮", "哨戒格林炮", "焚燒者FRV", "哨戒迫擊炮" }, "反坦克消耗品");
        Is(br.Cells[3].Now == carried && br.Cooldowns.Read(br.Cells[3].Now.Id, 2500).Seconds == 59 &&
            br.Cooldowns.Read(br.Cells[0].Now.Id, 2500).Phase == CooldownPhase.Unknown, "配裝換位，冷卻跟著戰備移動");
        var ordinary = Data.All[received.Icon];
        var boosted = Data.Given(carried.Icon);
        br.SetHand(2,ordinary);
        br.SetHand(3,boosted);
        Feed(ordinary,25,2600);
        Feed(boosted,30,3000);
        Is(br.Cooldowns.Read(ordinary.Id,3400).Phase==CooldownPhase.Unknown &&
            br.Cooldowns.Read(boosted.Id,3400).Phase==CooldownPhase.Unknown,
            "手動切換成同圖不同指令時，不能把強化的倒數給自選，或把自選的給強化");
        Call(br, "NewMatch");
        Put(new[] { "焚燒者FRV", "哨戒格林炮", "哨戒機炮", "哨戒迫擊炮" }, "焚燒者FRV");
        Feed(carried, 45, 3000);
        Is(br.Cooldowns.Read(carried.Id, 3500).Phase == CooldownPhase.Unknown &&
            br.Cooldowns.Read(Data.Given(carried.Icon).Id, 3500).Phase == CooldownPhase.Unknown &&
            br.Cooldowns.Read(received.Id, 3500).Phase == CooldownPhase.Unknown, "換場清舊倒數，強化與自選同圖時不套錯戰備");
        br.Dispose(); be.Dispose();
        // 玩家的真畫面（2560×1440，畫面比較亮）：以前「軌道精準攻擊」「飛鷹機槍掃射」認不出來
        var card = new Recog().ReadCard(Open("card_bright.png"), 70, 1029, 1440);
        Is(card != null && string.Join("、", card.Mine.Select(q => q.State == Seen.Known ? Data.All[q.Id].Name : "?")) == "軌道精準攻擊、飛鷹機槍掃射、軌道雷射、軌道毒氣攻擊"
            && card.Mine.All(q => q.Score > 0.93f) && card.Mission.Contains(Data.Find("禿鷹凝固汽油彈幕").Id), "真畫面：4 個自選和任務給的都認對　" + card);
        // 任務中的選單怎麼用
        int I(string n) => Data.Find(n).Id;
        Slot Kn(string n) => new Slot { State = Seen.Known, Id = I(n) };
        Slot un = new Slot { State = Seen.Unknown }, em = new Slot();
        Card C(bool menu, string mission, params Slot[] mine) => new Card { FromMenu = menu, Mine = mine, Mission = mission.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries).Select(I).ToList() };
        string Go(Card shown, bool doubt, string menu, out bool fresh, out bool same)
        {   // ? 是看不準的列
            var n = menu.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            var c = Brain.Decide(shown, doubt, n.Select(q => q == "?" ? -1 : I(q)).ToList(), out fresh, out same);
            return c == null ? null : string.Join(" ", c.Mine.Select(q => q.State == Seen.Known ? Data.All[q.Id].Name : q.State == Seen.Empty ? "空" : "?")) + "/" + string.Join(" ", c.Mission.Select(q => Data.All[q].Name));
        }
        const string four = "哨戒機槍 哨戒格林炮 哨戒機炮 哨戒迫擊炮", bomb = "禿鷹凝固汽油彈幕 ", basic = "SOS信標 重新補給 ", other = "軌道雷射 雷射大炮 傳送背包 炮手FRV";
        Slot[] all = four.Split(' ').Select(Kn).ToArray(), hole = { all[0], un, all[2], all[3] }, three = { all[0], all[1], all[2], em };
        string z = Go(null, false, basic + four, out bool f, out bool e);
        Is(z == four + "/SOS信標 重新補給" && !f, "任務中才開程式：從選單認到 4 個");
        z = Go(C(false, basic + bomb, hole), false, basic + bomb + four, out f, out e);
        Is(z == null, "選戰備畫面留空的，不讓選單亂填");
        z = Go(C(false, basic + bomb, hole), true, basic + bomb + four, out f, out e);
        Is(z == null && e, "同上，切走再回來也一樣");
        z = Go(C(false, basic + bomb, three), true, basic + bomb + "哨戒機槍 哨戒格林炮 哨戒機炮", out f, out e);
        Is(z == null && e, "只選 3 個、任務另外給 1 個，切走再回來：位置不變");
        z = Go(C(false, basic + bomb, all), true, basic + bomb + four, out f, out e);
        Is(z == null && e, "切走再回來，什麼都沒換");
        z = Go(C(false, basic + bomb, all), true, basic + "絕地彈 " + four, out f, out e);
        Is(z != null && z.StartsWith(four + "/") && z.Contains("絕地彈") && !z.Contains("禿鷹") && f, "離開時換了任務、自選沒換：任務給的跟著換");
        z = Go(C(false, basic + "絕地彈", all), true, basic + four, out f, out e);
        Is(z != null && z.StartsWith(four + "/") && !z.Contains("絕地彈") && !f, "只有任務道具不同：道具更新，手動選的留著");
        z = Go(C(false, basic + bomb, all), true, basic + bomb + other, out f, out e);
        Is(z != null && z.StartsWith(other + "/") && f, "離開時換了一場、自選也換：全部跟著換");
        z = Go(C(false, basic + bomb, all), true, basic + bomb + "哨戒機槍 哨戒格林炮 ? ?", out f, out e);
        Is(z != null && z.StartsWith(four + "/") && !f, "有兩列看不準：原本認對的先留著，下次再比");
        z = Go(C(false, basic, three), true, basic + "焚燒者FRV 哨戒機槍 哨戒格林炮 哨戒機炮", out f, out e);
        Is(z != null && z.StartsWith("哨戒機槍 哨戒格林炮 哨戒機炮 空/") && z.Contains("焚燒者FRV"), "只選 3 個、任務後來多給 1 個：放到任務那一格");
        z = Go(C(false, basic, three), true, basic + "軌道雷射 雷射大炮 傳送背包", out f, out e);
        Is(z != null && z.StartsWith("軌道雷射 雷射大炮 傳送背包 空/") && f, "只選 3 個、換了一場也只選 3 個：會更新");
        z = Go(C(false, basic + bomb, all), true, basic + bomb + "哨戒機槍 軌道雷射 哨戒機炮 哨戒迫擊炮", out f, out e);
        Is(z != null && z.StartsWith("哨戒機槍 軌道雷射 哨戒機炮 哨戒迫擊炮/") && f, "離開時換了一場、只換 1 個戰備：會更新");
        z = Go(C(false, basic + bomb, three), true, basic + "焚燒者FRV 哨戒機槍 哨戒格林炮 哨戒機炮", out f, out e);
        Is(z != null && z.StartsWith("哨戒機槍 哨戒格林炮 哨戒機炮 空/") && z.Contains("焚燒者FRV") && f, "只選 3 個、換了任務：自選的位置不變");
        z = Go(C(false, basic + bomb, all), true, basic + "? " + four, out f, out e);
        Is(z == null && !e, "任務給的那一列看不準：不當成核對過，下次再比");
        z = Go(C(false, basic + bomb, three), false, basic + bomb + four, out f, out e);
        Is(z != null && z.StartsWith(four + "/"), "剛選完第 4 個就出發：從選單補上");
        z = Go(C(false, basic + bomb, three), true, basic + bomb + "哨戒機槍 哨戒格林炮 哨戒機炮 焚燒者FRV", out f, out e);
        Is(z != null && z.StartsWith("哨戒機槍 哨戒格林炮 哨戒機炮 焚燒者FRV/") && !f, "剛選完第 4 個就切出遊戲：回來補在自選那一格");
        z = Go(C(false, basic, three), true, basic + "焚燒者FRV " + four, out f, out e);
        Is(z != null && z.StartsWith(four + "/") && z.Contains("焚燒者FRV"), "同時多了任務給的和自選的：各放各的");
        z = Go(C(false, basic + bomb, all), false, basic + bomb + other, out f, out e);
        Is(z == null, "沒離開過遊戲：相信選戰備畫面");
        z = Go(null, false, basic + "哨戒機槍 ? 哨戒機炮 哨戒迫擊炮", out f, out e);
        Is(z != null && z.StartsWith("哨戒機槍 ? 哨戒機炮 哨戒迫擊炮/"), "看不清楚的列先留空");
        z = Go(C(true, basic, hole), false, basic + "? 哨戒格林炮 哨戒機炮 哨戒迫擊炮", out f, out e);
        Is(z != null && z.StartsWith(four + "/"), "下次看清楚了就補上");
    }

    /// <summary>視窗開在螢幕外、不搶焦點，把每一頁都走一次，看各用多少記憶體。用法：ui.exe 輸出資料夾 mem</summary>
    static void Memory(MainWindow w, Brain b, HD2Hotkeys.Settings s, Engine e)
    {
        void Say(string n)
        {
            var until = DateTime.Now.AddMilliseconds(900);
            while (DateTime.Now < until) { w.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle); System.Threading.Thread.Sleep(20); }
            var p = System.Diagnostics.Process.GetCurrentProcess();
            Console.WriteLine($"{n}：工作集 {p.WorkingSet64 >> 20} 私有 {p.PrivateMemorySize64 >> 20} 受管 {GC.GetTotalMemory(false) >> 20} MB");
        }
        Say("視窗還沒開");
        w.ShowActivated = false; w.ShowInTaskbar = false; w.WindowStartupLocation = WindowStartupLocation.Manual; w.Left = -9000; w.Top = -9000; w.Show();
        Say("精靈 1");
        for (int i = 2; i <= 4; i++) { Call(w, "ShowWizard", i); Say("精靈 " + i); }
        s.Ready = true;
        ((FrameworkElement)w.FindName("Wizard")).Visibility = Visibility.Collapsed; ((FrameworkElement)w.FindName("Home")).Visibility = Visibility.Visible;
        Call(w, "Draw"); Say("主畫面");
        new Recog().Prepare(1440); Say("做好樣板");
        Call(w, "StartEdit", 1); Say("編輯");
        foreach (var c in Data.Cats) { w.GetType().GetField("cat", F).SetValue(w, c); Call(w, "ShowPicks"); Say("編輯 " + c); }
        Call(w, "StopEdit"); Call(w, "OnSettings", null, null); Say("設定");
        GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect(); Say("清過一次");
        w.Hide(); Say("縮到右下角");
    }

    [STAThread]
    static void Main(string[] a)
    {
        if (a[0] == "--guard") return; // 備援會用同一個執行檔再開一次，測試時不需要
        bool interactive = a.Length == 3 && a[1] == "--keyboard";
        bool perf = a.Length == 2 && a[1] == "--perf";
        if (perf) Console.WriteLine("UI_START 載入設定");
        string dir = a[0]; double k = !interactive && !perf && a.Length > 1 && a[1] != "mem" ? double.Parse(a[1]) : 1;
        Directory.CreateDirectory(dir);
        HD2Hotkeys.Settings.Dir = Path.Combine(dir, "data");
        new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        var s = HD2Hotkeys.Settings.Load();
        if (perf)
        {
            // 使用與正式版相同的 WPF 訊息迴圈，避免在一連串巢狀迴圈中等待視窗預熱。
            var application = Application.Current;
            application.Startup += async (sender, args) =>
            {
                try { await CooldownPerf(s, dir); }
                catch (Exception x) { Is(false, "九格量測中斷 " + x); }
                application.Shutdown(failed == 0 ? 0 : 1);
            };
            using (var watchdog = new System.Threading.Timer(_ =>
            {
                Console.WriteLine("★ 九格視窗逾時，停止量測");
                Environment.Exit(2);
            }, null, 60000, System.Threading.Timeout.Infinite))
                Environment.Exit(application.Run());
            return;
        }
        var cfg = GameConfig.Read(); if (cfg?.Keys != null) s.Keys = cfg.Keys;
        Console.WriteLine(cfg == null ? "沒有設定檔" : $"選單 {Key.Name(s.Keys.Menu)} 按住={s.Keys.Hold} 方向 {string.Join(" ", System.Linq.Enumerable.Select(s.Keys.Dirs, Key.Name))}\n" + string.Join("\n", System.Linq.Enumerable.Select(cfg.Used, u => Key.Name(u.Key) + "=" + u.Value)));
        if (!interactive) try { Test(); } catch (Exception x) { while (x.InnerException != null) x = x.InnerException; Is(false, "測試中斷：" + x.GetType() + " " + x.Message + x.StackTrace); }
        if (interactive) { s.Ready = true; s.Save(); }
        var e = new Engine { Paused = true };
        var b = new Brain(e, s);
        var w = new MainWindow(s, e, b, GameConfig.Read());
        if (interactive)
        {
            CooldownKeyboard(w, b);
            FieldTests.Keyboard(w, b, e, Is, a[2]);
            Environment.Exit(failed == 0 ? 0 : 1);
        }
        void Shot(string n, double W = 1044, double H = 681)
        {
            var c = (FrameworkElement)w.Content;
            c.Measure(new Size(W, H)); c.Arrange(new Rect(0, 0, W, H)); c.UpdateLayout();
            var r = new RenderTargetBitmap((int)(W * k), (int)(H * k), 96 * k, 96 * k, PixelFormats.Pbgra32);
            var bg = new DrawingVisual(); using (var d = bg.RenderOpen()) d.DrawRectangle(w.Background, null, new Rect(0, 0, W, H));
            r.Render(bg); r.Render(c);
            var p = new PngBitmapEncoder(); p.Frames.Add(BitmapFrame.Create(r));
            using (var f = File.Create(Path.Combine(dir, n + ".png"))) p.Save(f);
        }
        if (a.Length > 1 && a[1] == "mem") { Memory(w, b, s, e); Environment.Exit(0); }
        for (int i = 1; i <= 4; i++) { Call(w, "ShowWizard", i); Shot("w" + i); }
        s.Ready = true;
        ((FrameworkElement)w.FindName("Wizard")).Visibility = Visibility.Collapsed; ((FrameworkElement)w.FindName("Home")).Visibility = Visibility.Visible;
        e.Paused = false; Call(w, "Draw"); Shot("home0");
        var card = new Card(); Slot K(string n) => new Slot { State = Seen.Known, Id = Data.Find(n).Id };
        card.Mine = new[] { K("軌道380mm高爆彈彈幕"), K("可攜式絕地彈"), new Slot { State = Seen.Unknown }, K("毒氣彈哨戒迫擊炮") };
        card.Mission = new List<int> { Data.Find("絕地彈").Id, Data.Find("類星體大砲").Id, Data.Find("軌道彩紙秀").Id }; card.Unsure.Add("SSSD傳遞或上傳資料");
        Call(b, "Use", card, "測試"); Call(w, "Draw"); Shot("home1");
        CooldownPages(w, b, Shot);
        Call(w, "StartEdit", 1); Shot("edit");
        Call(w, "StopEdit"); Call(w, "OnSettings", null, null); Shot("set"); Shot("setfull", 1044, 1300);
        Call(w, "OnBack", null, null);
        FieldTests.Pages(w, b, e, Is, n => { Shot(n); Shot(n + "-small", 924, 601); });
        Console.WriteLine($"介面和設定檔測試結束，沒過 {failed} 項");
        Environment.Exit(failed == 0 ? 0 : 1);
    }
}
