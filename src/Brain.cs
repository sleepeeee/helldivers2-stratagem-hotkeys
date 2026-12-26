using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;

namespace HD2Hotkeys
{
    /// <summary>截螢幕的一小塊。只截圖，不碰遊戲程式。</summary>
    sealed class Screen : IDisposable
    {
        readonly Dictionary<long, IntPtr[]> pads = new Dictionary<long, IntPtr[]>(); // 同樣大小的畫布重用
        readonly Dictionary<long, Img> bigs = new Dictionary<long, Img>();           // 大塊的圖也重用，不然每秒要丟掉好幾 MB

        /// <summary>截一塊畫面。大塊的（卡片、選單）下次截同樣大小時會蓋掉，要留的話用 Crop 複製。</summary>
        public unsafe Img Grab(int x, int y, int w, int h)
        {
            var dc = Native.GetDC(IntPtr.Zero);
            try
            {
                long key = ((long)w << 32) | (uint)h;
                if (!pads.TryGetValue(key, out var p))
                {
                    if (pads.Count >= 6) Dispose();
                    var b = new Native.BMI { size = 40, w = w, h = -h, planes = 1, bits = 32 };
                    var mem = Native.CreateCompatibleDC(dc);
                    var bmp = Native.CreateDIBSection(dc, ref b, 0, out var bits, IntPtr.Zero, 0);
                    if (mem == IntPtr.Zero || bmp == IntPtr.Zero) throw new InvalidOperationException("截圖失敗");
                    pads[key] = p = new[] { mem, bmp, bits, Native.SelectObject(mem, bmp) };
                }
                if (!Native.BitBlt(p[0], 0, 0, w, h, dc, x, y, 0x00CC0020)) throw new InvalidOperationException("截圖失敗");
                Native.GdiFlush();
                if (!bigs.TryGetValue(key, out var r)) { r = new Img(w, h); if (w * h > 20000) bigs[key] = r; }
                byte* s = (byte*)p[2];
                for (int i = 0; i < w * h; i++) { r.P[i * 3] = s[i * 4 + 2]; r.P[i * 3 + 1] = s[i * 4 + 1]; r.P[i * 3 + 2] = s[i * 4]; }
                return r;
            }
            finally { Native.ReleaseDC(IntPtr.Zero, dc); }
        }

        public void Dispose()
        {
            foreach (var p in pads.Values) { Native.SelectObject(p[0], p[3]); Native.DeleteObject(p[1]); Native.DeleteDC(p[0]); }
            pads.Clear(); bigs.Clear();
        }
    }

    /// <summary>遊戲畫面。視窗太小時圖示只剩二十幾個點，所以先放大成 1440 高再認，座標也用放大後的。</summary>
    struct View
    {
        public int X, Y, Real, H;
        public View(int x, int y, int h) { X = x; Y = y; Real = h; H = h >= 1000 ? h : 1440; }

        public Img Shot(Screen s, Box b)
        {
            double k = (double)Real / H;
            int x0 = (int)Math.Round(b.X0 * k), y0 = (int)Math.Round(b.Y0 * k), x1 = (int)Math.Round(b.X1 * k), y1 = (int)Math.Round(b.Y1 * k);
            var a = s.Grab(X + x0, Y + y0, x1 - x0, y1 - y0);
            return k == 1 ? a : a.Cubic(b.X1 - b.X0, b.Y1 - b.Y0);
        }

        /// <summary>這個視窗裡，畫面可能的擺法。16:9 只有一種；更寬或更高的螢幕多試幾種（沒有真截圖可以驗證）。</summary>
        public static List<View> Of(IntPtr hwnd, bool card)
        {
            var r = new List<View>();
            if (!Native.GetClientRect(hwnd, out var c) || c.r < 600 || c.b < 400) return r;
            var p = new Native.POINT();
            Native.ClientToScreen(hwnd, ref p);
            r.Add(new View(p.x, p.y, c.b));
            int w16 = (int)Math.Round(c.b * 16 / 9.0), h16 = (int)Math.Round(c.r * 9 / 16.0);
            if (c.r > w16 * 1.02) r.Add(new View(p.x + (c.r - w16) / 2, p.y, c.b));
            else if (c.r < w16 * 0.98)
            {
                r.Add(new View(p.x, card ? p.y + c.b - h16 : p.y, h16));
                r.Add(new View(p.x, p.y + (c.b - h16) / 2, h16));
            }
            return r;
        }
    }

    public sealed class Cell
    {
        public Combo On;
        public Strat Fixed;     // 每場都用這個；null 代表自動
        public Strat Hand;      // 只換這一場
        public Strat Auto;      // 這一場認到的
        public bool Unsure;     // 有東西，但看不準
        public Strat Now => Hand ?? Fixed ?? Auto;
    }

    /// <summary>看遊戲畫面，決定 9 格各放什麼。</summary>
    public sealed class Brain : IDisposable
    {
        public readonly Cell[] Cells;              // 由左到右、由上到下：7 8 9 4 5 6 1 2 3
        static readonly int[] mineAt = { 0, 1, 3, 4 }, extraAt = { 2, 5 };
        public List<string> Left = new List<string>(); // 放不下，或分不出來的
        public string Status = "等待遊戲", Sub = "開遊戲後，選好 4 個戰備就會自動放好";
        public event Action Changed;
        public double HudScale;

        readonly Engine engine;
        readonly Settings set;
        readonly object gate = new object();
        readonly ManualResetEvent stop = new ManualResetEvent(false);
        readonly Thread thread;
        Card shown;            // 現在格子裡用的那一次讀取
        bool full;             // 自己選的 4 個都認到了
        volatile bool doubt;   // 離開過遊戲，格子可能是上一場的，要再核對
        static readonly System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew(); // 不用開機時間，開機太久會變負數
        public event Action Tick; // 遊戲在最前面時，約每 5 秒一次

        public Brain(Engine e, Settings s)
        {
            engine = e; set = s; HudScale = s.HudScale;
            Cells = s.Cells.Select(c => new Cell { On = Combo.Load(c.On), Fixed = Data.Find(c.Fixed) }).ToArray();
            Push();
            thread = new Thread(Loop) { IsBackground = true, Priority = ThreadPriority.AboveNormal, Name = "watch" };
            thread.Start();
        }

        // ---------- 使用者改格子 ----------
        public void SetKey(int i, Combo c) { lock (gate) { for (int j = 0; j < 9; j++) if (j != i && Cells[j].On.Equals(c)) Cells[j].On = Cells[i].On; Cells[i].On = c; } Keep(); }
        public void SetKeys(Combo[] c) { lock (gate) for (int j = 0; j < 9; j++) Cells[j].On = c[j]; Keep(); }
        public void SetFixed(int i, Strat s) { lock (gate) { Cells[i].Fixed = s; Cells[i].Hand = null; Assign(); } Keep(); }
        public void SetHand(int i, Strat s) { lock (gate) { Cells[i].Hand = s; Assign(); } Push(); }

        void Keep()
        {
            lock (gate) set.Cells = Cells.Select(c => new CellSave { On = c.On.Save(), Fixed = c.Fixed?.Name }).ToArray();
            set.Save();
            Push();
        }

        /// <summary>把 9 格交給送鍵的部分，並通知介面。</summary>
        void Push()
        {
            lock (gate) engine.Set(Cells.Select((c, i) => new Bind { On = c.On, Strat = c.Now, Cell = i }));
            Changed?.Invoke();
        }

        void Say(string status, string sub) { if (status == Status && sub == Sub) return; Status = status; Sub = sub; Changed?.Invoke(); }

        // ---------- 放格子 ----------
        /// <summary>自己選的 4 個由左到右放 7、8、4、5；任務給的放 9、6，武器優先。</summary>
        void Assign()
        {
            foreach (var c in Cells) { c.Auto = null; c.Unsure = false; }
            var left = new List<string>();
            var steady = new HashSet<Strat>(Cells.Select(c => c.Hand ?? c.Fixed).Where(s => s != null)); // 已經在固定格或手動選的
            if (shown != null)
            {
                var mine = new HashSet<Strat>();
                for (int k = 0; k < 4; k++)
                {
                    var s = shown.Mine[k];
                    var c = Cells[mineAt[k]];
                    if (s.State == Seen.Unknown) { if (c.Hand == null && c.Fixed == null) c.Unsure = true; else left.Add($"你選的第 {k + 1} 個（看不準）"); }
                    if (s.State != Seen.Known) continue;
                    var st = Data.All[s.Id];
                    mine.Add(st);
                    if (c.Hand == null && c.Fixed == null) c.Auto = st;
                    else if (!steady.Contains(st)) left.Add(st.Name);
                }
                var extra = new Queue<Strat>(shown.Mission.Select(Data.Given).Distinct().Where(s => !steady.Contains(s) && !mine.Contains(s)).OrderBy(Rank));
                foreach (int i in extraAt)
                    if (extra.Count > 0 && Cells[i].Hand == null && Cells[i].Fixed == null) Cells[i].Auto = extra.Dequeue();
                left.AddRange(extra.Select(s => s.Name));
                left.AddRange(shown.Unsure.Select(u => u.Contains("或") ? u + "（圖示一樣，分不出來）" : u));
            }
            Left = left;
        }

        static int Rank(Strat s) => s.Festive ? 3 : s.Mission ? 2 : s.Cat == "武器" ? 0 : 1;

        void Use(Card c, string how)
        {
            lock (gate) { shown = c; full = c != null && c.Known == 4; doubt = false; Assign(); }
            if (c != null) Log.Write(how + "：" + c + "　→　" + string.Join("　", Cells.Select(x => x.On + "=" + (x.Now?.Name ?? (x.Unsure ? "看不準" : "空")))));
            Push();
        }

        void NewMatch() { lock (gate) { foreach (var c in Cells) c.Hand = null; } Use(null, ""); }

        // ---------- 看畫面 ----------
        const int Gone = 45000;
        void Loop()
        {
            var eye = new Recog { HudScale = HudScale };
            var scr = new Screen();
            var handles = new WaitHandle[] { stop, engine.Front };
            int which = 0, ready = 0, lower = 0, wait;
            long cardAt = -100000, menuAt = -100000, lastAt = 0, tickAt = 0, closed = Gone; // closed：遊戲在最前面、卡片沒開，累計多久
            bool left = false;                                                             // 上次看到卡片後，離開過遊戲 5 秒以上
            Card was = null;
            IntPtr hwnd = IntPtr.Zero;
            while (true)
            {
                // 遊戲不在最前面就不看。遊戲開著時每 5 秒確認它還在，關了就完全不動
                int got = WaitHandle.WaitAny(handles, hwnd != IntPtr.Zero ? 5000 : Timeout.Infinite);
                if (got == 0) break;
                if (got == WaitHandle.WaitTimeout)
                {
                    if (Native.IsWindow(hwnd)) continue;
                    hwnd = IntPtr.Zero; ready = 0; was = null; closed = Gone; left = false;
                    eye.Forget(); scr.Dispose();
                    engine.GameClosed();
                    Log.Write("遊戲關了");
                    NewMatch();
                    Say("等待遊戲", "開遊戲後，選好 4 個戰備就會自動放好");
                    GC.Collect();
                    continue;
                }
                hwnd = engine.GameWindow;
                wait = 700;
                try
                {
                    long now = clock.ElapsedMilliseconds, step = now - lastAt;
                    lastAt = now;
                    if (step > 5000) { left = true; if (shown != null) doubt = true; } // 剛從別的視窗回來
                    if (now - tickAt > 5000) { tickAt = now; Tick?.Invoke(); }
                    var views = View.Of(hwnd, true);
                    if (views.Count == 0) { stop.WaitOne(1000); continue; }
                    if (which >= views.Count) which = 0;
                    if (views[which].H != ready) // 第一次或改了解析度：先把樣板做好
                    {
                        eye.Forget();
                        ready = views[which].H;
                        eye.Prepare(ready);
                        System.Runtime.GCSettings.LargeObjectHeapCompactionMode = System.Runtime.GCLargeObjectHeapCompactionMode.CompactOnce; // 做樣板用掉的記憶體還給 Windows
                        GC.Collect();
                    }
                    bool open = false;
                    for (int n = 0; n < views.Count && !open; n++)
                    {
                        int i = (which + n) % views.Count;
                        open = eye.CardOpen(views[i].Shot(scr, Recog.AnchorBox(views[i].H)), views[i].H);
                        if (open) { which = i; eye.Soft = views[i].Real < 700; }
                    }
                    if (open)
                    {
                        // 卡片不見夠久，才算新的一場。切出去、或打開戰備清單蓋住卡片都不算，手動選的才不會不見
                        if (closed >= Gone) { NewMatch(); was = null; left = false; }
                        closed = 0;
                        cardAt = now;
                        wait = 250;
                        var v = views[which];
                        var b = Recog.CardBox(v.H);
                        var c = eye.ReadCard(v.Shot(scr, b), b.X0, b.Y0, v.H);
                        if (c != null)
                        {
                            // 連續兩次讀到一樣才換。變少時要更多次，畫面正在關掉的時候才不會誤清
                            lower = shown != null && c.Known < shown.Known ? lower + 1 : 0;
                            if (c.Equal(was))
                            {
                                if (left && shown != null && !c.Mission.SequenceEqual(shown.Mission)) NewMatch(); // 離開的時候換了任務
                                left = false;
                                if (c.Equal(shown)) doubt = false;
                                else if (lower == 0 || lower >= 4) Use(c, "選戰備畫面");
                            }
                            else wait = 100;
                            was = c;
                            int unsure = c.Mine.Count(m => m.State == Seen.Unknown);
                            Say(c.Known == 4 ? "放好了" : $"選戰備中 {c.Known + unsure}/4", unsure > 0 ? $"有 {unsure} 個看不準，先留空。點那一格可以自己選" : c.Known == 4 ? "4 個戰備都放好了" : "選好 4 個就會自動放好");
                        }
                    }
                    else
                    {
                        was = null;
                        closed += Math.Min(step, 1000);
                        // 沒認齊（例如任務中才開這個程式），或離開過遊戲：從任務中的戰備選單補認。都對了就不再看
                        if ((shown == null || doubt || !full && (shown.FromMenu || shown.Mine.Any(m => m.State == Seen.Empty))) && now - cardAt > 1500 && FromMenu(eye, scr, hwnd, now, ref menuAt)) wait = 150;
                        int blank;
                        lock (gate) blank = mineAt.Count(i => Cells[i].Now == null);
                        if (shown == null && blank > 0) Say("遊戲開著", "還沒看到選戰備畫面。任務中打開一次戰備選單也可以");
                        else if (blank > 0) Say("可以用了", $"你選的戰備有 {blank} 格是空的。" + (shown == null || doubt || shown.FromMenu || shown.Mine.Any(m => m.State == Seen.Empty) ? "打開一次戰備選單會再認，也可以點那一格自己選" : "點那一格可以自己選"));
                        else if (doubt) Say("可以用了", "剛剛離開過遊戲。如果換過戰備，打開一次戰備選單就會更新");
                        else if (shown != null && shown.FromMenu) Say("可以用了", "這次是從任務中的選單認的，比較容易認錯。先看一眼格子對不對");
                        else Say("可以用了", "你選的 4 個都放好了。下一場選戰備時會自動更新");
                    }
                }
                catch (Exception e) { Log.Write("看畫面時出錯：" + e); wait = 5000; }
                if (stop.WaitOne(wait)) break;
            }
            scr.Dispose();
        }

        List<int> menuWas;
        /// <summary>回傳 true 代表剛讀到一次，馬上再看一次確認。</summary>
        bool FromMenu(Recog eye, Screen scr, IntPtr hwnd, long now, ref long scanAt)
        {
            foreach (var v in View.Of(hwnd, false))
            {
                double old = eye.HudScale;
                bool scan = old == 0 || now - scanAt > 60000;
                if (old == 0)
                {   // 還沒量過介面大小：大部分人是 100%，每次都先試這個，很快。全部大小都試比較花時間，10 秒才做一次
                    eye.HudScale = 1;
                    var q = eye.MenuBox(v.H, false);
                    if (eye.FindMenu(v.Shot(scr, q), q.X0, q.Y0, v.H, false, out _, out _)) { old = 1; scan = false; }
                    else eye.HudScale = 0;
                }
                if (scan && now - scanAt < 10000) return false;
                if (scan) { scanAt = now; eye.HudScale = 0; }
                var b = eye.MenuBox(v.H, false);
                if (!eye.FindMenu(v.Shot(scr, b), b.X0, b.Y0, v.H, scan, out _, out _)) { eye.HudScale = old; continue; }
                HudScale = eye.HudScale;
                if (set.HudScale != HudScale) { set.HudScale = HudScale; set.Save(); }
                b = eye.MenuBox(v.H, true);
                var rows = eye.ReadMenu(v.Shot(scr, b), 0, 0, v.H);
                if (rows == null) { menuWas = null; return false; }
                if (menuWas == null || !menuWas.SequenceEqual(rows)) { menuWas = rows; return true; }
                menuWas = null;
                var c = Decide(shown, doubt, rows, out bool fresh, out bool same);
                if (same) doubt = false;
                if (c == null) return false;
                if (fresh) NewMatch();
                Use(c, "任務中的選單");
                return false;
            }
            return false;
        }

        /// <summary>
        /// 拿任務中的選單跟現在的格子比。回傳要換成的內容，null 代表不換。
        /// rows：選單由上到下，-1 是看不準；doubt：離開過遊戲；fresh：其實是另一場；same：核對過，沒換場。
        /// </summary>
        public static Card Decide(Card shown, bool doubt, List<int> rows, out bool fresh, out bool same)
        {
            fresh = same = false;
            var arms = rows.Where(i => i < 0 || !Data.All[i].Mission).ToList(); // 任務給的排在前面，自己選的 4 個排在最後
            var tasks = rows.Where(i => i >= 0 && Data.All[i].Mission && !Data.All[i].Twin && Data.All[i].Name != Data.Reinforce).ToList();
            var twins = rows.Where(i => i >= 0 && Data.All[i].Twin).Select(i => Data.All[i].Name + "或同圖示的任務道具").ToList();
            Card Make(Slot[] mine, List<int> others) => new Card
            {
                FromMenu = true, Mine = mine, Mission = others.Where(i => i >= 0).Concat(tasks).ToList(),
                Unsure = others.Where(i => i < 0).Select(i => "一個看不準的戰備").Concat(twins).ToList()
            };
            Card Four() // 照位置拿最後 4 個
            {
                if (arms.Count < 4 || arms.All(i => i < 0)) return null;
                return Make(arms.Skip(arms.Count - 4).Select(i => new Slot { State = i < 0 ? Seen.Unknown : Seen.Known, Id = Math.Max(0, i) }).ToArray(), arms.Take(arms.Count - 4).ToList());
            }
            var own = shown == null ? new List<int>() : shown.Mine.Where(q => q.State == Seen.Known).Select(q => q.Id).ToList();
            if (own.Count == 0) return Four();

            int lost = own.Count(i => !rows.Contains(i)), blur = arms.Count(i => i < 0);
            if (lost > 0 && !doubt && !(shown.FromMenu && lost <= blur)) return null; // 沒離開過遊戲，就相信原本的
            if (lost > 0 && doubt)
            {
                fresh = lost > blur; // 看不準的列不夠解釋，一定是換了一場
                if (fresh && arms.Count > 0 && arms.Count < 4 && blur == 0) // 這一場選不到 4 個
                    return Make(Enumerable.Range(0, 4).Select(k => k < arms.Count ? new Slot { State = Seen.Known, Id = arms[k] } : default(Slot)).ToArray(), new List<int>());
                var c = Four();
                if (c != null && !fresh) // 還說不準有沒有換場：看不準的位置先留著原本的，下次再補
                    for (int k = 0; k < 4; k++)
                        if (c.Mine[k].State == Seen.Unknown && shown.Mine[k].State == Seen.Known && !rows.Contains(shown.Mine[k].Id)) c.Mine[k] = shown.Mine[k];
                return c;
            }
            // 認得的自選都還在
            var want = shown.Mission.Where(i => !Data.All[i].Mission).ToList();
            var rest = arms.Where(i => !own.Contains(i)).ToList();
            var extra = rest.Where(i => i >= 0 && !want.Contains(i)).ToList();
            int unsure = shown.Mine.Count(q => q.State == Seen.Unknown) + shown.Unsure.Count;
            int empty = shown.Mine.Count(q => q.State == Seen.Empty);
            // 選單裡任務給的排在自己選的前面。所以排在第一個自選後面、又多出來的，是最後才選、選戰備畫面沒看到的
            var late = extra.Where(i => arms.IndexOf(i) > arms.FindIndex(own.Contains)).ToList();
            Slot[] Fill() { var q = new Queue<int>(late); return shown.Mine.Select(m => m.State == Seen.Empty && q.Count > 0 ? new Slot { State = Seen.Known, Id = q.Dequeue() } : m).ToArray(); }
            if (!doubt)
            {
                if (shown.FromMenu)
                {   // 上次從選單只讀到一部分，把這次看清楚的補上
                    var more = Four();
                    if (more == null) return null;
                    for (int k = 0; k < 4; k++)
                    {
                        if (shown.Mine[k].State != Seen.Known) continue;
                        if (more.Mine[k].State == Seen.Known && more.Mine[k].Id != shown.Mine[k].Id) return null;
                        more.Mine[k] = shown.Mine[k];
                    }
                    return more.Known > shown.Known ? more : null;
                }
                // 選戰備畫面最後看到的還有空格（剛選完就出發）：補上多出來的。看不準的不補，因為選單比較容易認錯
                if (unsure > 0 || late.Count == 0 || late.Count > empty) return null;
                return new Card { FromMenu = true, Mission = shown.Mission, Unsure = shown.Unsure, Mine = Fill() };
            }
            // 離開過。再看任務給的有沒有換
            int gone = want.Count(i => !rows.Contains(i));
            if (extra.Count > unsure || gone > blur)
            {
                bool fits = unsure == 0 && late.Count > 0 && late.Count <= empty;
                fresh = gone > blur || extra.Count - (fits ? late.Count : 0) > unsure;
                var c = fits ? Make(Fill(), rest.Where(i => !late.Contains(i)).ToList()) : Make(shown.Mine, rest); // 自己選的留在原位，多出來的算任務給的
                c.FromMenu = shown.FromMenu || fits;
                return c;
            }
            if (gone > 0) return null; // 看不準的那一列可能就是它，下次再比
            same = true;
            if (blur > 0 || new HashSet<int>(shown.Mission.Where(i => Data.All[i].Mission)).SetEquals(tasks)) return null;
            return new Card { Mine = shown.Mine, FromMenu = shown.FromMenu, Mission = want.Concat(tasks).ToList(), Unsure = shown.Unsure }; // 只有任務道具不同
        }

        public void Dispose() { stop.Set(); thread.Join(2000); }
    }
}
