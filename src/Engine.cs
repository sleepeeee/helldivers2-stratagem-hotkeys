using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO.MemoryMappedFiles;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace HD2Hotkeys
{
    /// <summary>怎麼打開戰備選單、怎麼輸入方向，和各段時間（毫秒）。</summary>
    public sealed class Plan
    {
        public int Menu = Key.LCtrl;
        public bool Hold = true;                 // true：整段按住；false：按一下打開
        public int[] Dirs = { Key.W, Key.S, Key.A, Key.D }; // 上 下 左 右
        public int MenuDown = 50, MenuWait = 200, KeyDown = 50, KeyGap = 50;
        public int Dir(char c) => Dirs["UDLR".IndexOf(c)];
        public bool Uses(int k) => k == Menu || Array.IndexOf(Dirs, k) >= 0;
        internal void CopyKeys(List<int> keys)
        {
            keys.Clear();
            keys.Add(Menu);
            foreach (int key in Dirs) if (!keys.Contains(key)) keys.Add(key);
        }
    }

    public sealed class Bind { public Combo On; public Strat Strat; public int Cell; }

    /// <summary>
    /// 聽快捷鍵、送出按鍵。遊戲在最前面時才聽，切走就完全放掉，所以平常打字不受影響。
    /// 只用 Windows 公開的 SetWindowsHookEx 和 SendInput，不碰遊戲程式。
    /// </summary>
    public sealed class Engine : IDisposable
    {
        const int WM_POKE = 0x8001, WM_STOP = 0x8002, WM_CAPTURE = 0x8003;

        public volatile Plan Plan = new Plan();
        volatile Bind[] binds = new Bind[0];
        volatile bool paused, playing, capturing, quickPaused;
        IntPtr captureWindow;
        public volatile bool QuickPause;
        public bool QuickAvailable => QuickPause && !Plan.Uses(Key.F10) && !binds.Any(b => b.On.Key == Key.F10);
        public bool QuickPaused => quickPaused;
        public event Action QuickChanged;
        public readonly History History = new History();

        public IntPtr GameWindow { get; private set; }
        public bool InGame { get; private set; }
        public readonly ManualResetEvent Front = new ManualResetEvent(false); // 遊戲在最前面時是開的

        public event Action<bool> FrontChanged;       // 遊戲到最前面、離開
        public event Action<Bind, bool, double> Played; // 哪一格、有沒有完整送出、觸發到第一鍵的毫秒
        public event Action<Combo> Captured;
        public event Action<string> Trouble;

        readonly Thread thread, sender;
        readonly AutoResetEvent go = new AutoResetEvent(false);
        readonly ManualResetEvent cancel = new ManualResetEvent(false), ready = new ManualResetEvent(false);
        Native.HookProc kbProc, msProc;
        Native.EventProc evProc;
        IntPtr kb, ms;
        uint tid;
        volatile bool stop;
        Bind next;
        long firedAt;
        // 監聽、送鍵兩條執行緒各自保有暫存。只有 lift 透過 go 交接，送完才接受下一次觸發。
        readonly List<int> triggerKeys = new List<int>(5), restoreKeys = new List<int>(5), lift = new List<int>(5);
        static readonly int[] modifiers = { Key.LCtrl, Key.RCtrl, Key.LAlt, Key.RAlt, Key.LShift, Key.RShift, Key.LWin, Key.RWin };
        static readonly int inputSize = Marshal.SizeOf(typeof(Native.INPUT));
        int captureMod;                               // 設定按鍵時，先按下的輔助鍵

        readonly bool[] eaten = new bool[0x3000];           // 按下時被攔下的鍵，放開時也要攔
        readonly bool[] held = new bool[0x3000];            // 真的手指按著的鍵
        readonly HashSet<int> heldAtEntry = new HashSet<int>();
        readonly List<int> pressed = new List<int>();       // 程式自己按著、還沒放開的鍵
        readonly Guard guard = new Guard();

        public Engine()
        {
            thread = new Thread(Loop) { IsBackground = true, Priority = ThreadPriority.Highest, Name = "hook" };
            sender = new Thread(Send) { IsBackground = true, Priority = ThreadPriority.Highest, Name = "send" };
            thread.Start();
            sender.Start();
            ready.WaitOne();
        }

        public void Set(IEnumerable<Bind> b)
        {
            binds = b.Where(x => x.On.Key != 0).ToArray();
            Post(WM_POKE); // 可能要多裝或拆掉滑鼠那一個
        }

        public bool Paused
        {
            get => paused || quickPaused;
            set { paused = value; quickPaused = false; if (value) cancel.Set(); Post(WM_POKE); }
        }

        /// <summary>開始等使用者按一顆鍵。只在自己的視窗設定按鍵時用，按到就停。</summary>
        public void Capture(IntPtr owner)
        {
            captureWindow = owner;
            capturing = owner != IntPtr.Zero;
            captureMod = 0;
            Post(WM_CAPTURE);
        }

        void Post(uint m) => Native.PostThreadMessage(tid, m, IntPtr.Zero, IntPtr.Zero);

        // ---------- 聽按鍵的執行緒 ----------
        void Loop()
        {
            tid = Native.GetCurrentThreadId();
            Native.PeekMessage(out _, IntPtr.Zero, 0, 0, 0);
            kbProc = OnKey; msProc = OnMouse;
            evProc = (h, e, w, o, c, t, time) => { Look(); Later(); };
            var ev = Native.SetWinEventHook(3, 3, IntPtr.Zero, evProc, 0, 0, 0); // 最前面的視窗換了，Windows 會來通知
            ready.Set();
            Look();
            int again = 0;
            while (Native.GetMessage(out var m, IntPtr.Zero, 0, 0) > 0)
            {
                if (m.m == WM_STOP) break;
                if (m.m == WM_POKE || m.m == WM_CAPTURE) Look();
                else if (m.m == 0x113) // 遊戲剛開時視窗標題可能晚一點才出現，所以換視窗後 2 秒和 6 秒各再看一次
                {
                    Native.KillTimer(IntPtr.Zero, new UIntPtr((ulong)m.w.ToInt64()));
                    if (new UIntPtr((ulong)m.w.ToInt64()) != timer) continue;
                    Look();
                    timer = !InGame && again++ == 0 ? Native.SetTimer(IntPtr.Zero, UIntPtr.Zero, 4000, IntPtr.Zero) : UIntPtr.Zero;
                    if (timer == UIntPtr.Zero) again = 0;
                }
                else Native.DispatchMessage(ref m);
            }
            Hooks(false, false);
            Native.UnhookWinEvent(ev);
        }

        UIntPtr timer;
        void Later()
        {
            if (timer != UIntPtr.Zero) Native.KillTimer(IntPtr.Zero, timer);
            timer = InGame ? UIntPtr.Zero : Native.SetTimer(IntPtr.Zero, UIntPtr.Zero, 2000, IntPtr.Zero);
        }

        /// <summary>看最前面是不是遊戲，決定要不要聽按鍵。</summary>
        void Look()
        {
            var w = Native.GetForegroundWindow();
            bool on = Game.Is(w);
            if (on) GameWindow = w;
            if (on != InGame)
            {
                InGame = on;
                if (on) { guard.Start(); Front.Set(); }
                else { cancel.Set(); Front.Reset(); }
                FrontChanged?.Invoke(on);
            }
            if (!Paused && on && !playing) cancel.Reset();
            bool listen = on && !paused;
            var p = Plan;
            Hooks(capturing || listen, capturing || listen && (binds.Any(b => (b.On.Key & Key.Mouse) != 0) || p.Uses(Key.Middle) || p.Uses(Key.X1) || p.Uses(Key.X2)));
        }

        void Hooks(bool wantKb, bool wantMs)
        {
            if (wantKb && kb == IntPtr.Zero)
            {
                for (int i = 0; i < held.Length; i++) held[i] = eaten[i] = false;
                Plan.CopyKeys(triggerKeys);
                foreach (int k in modifiers) held[k] = Key.IsDown(k);
                foreach (int k in triggerKeys) held[k] = Key.IsDown(k);
                // 只在恢復監聽時查詢快捷鍵。切到別的視窗或手動暫停時仍完全不聽按鍵。
                heldAtEntry.Clear();
                foreach (var b in binds) Key.RememberDown(b.On.Key, heldAtEntry);
                if (QuickAvailable) Key.RememberDown(Key.F10, heldAtEntry);
                kb = Native.SetWindowsHookEx(13, kbProc, Native.GetModuleHandle(null), 0);
                if (kb == IntPtr.Zero) Trouble?.Invoke("Windows 不讓程式聽按鍵（代號 " + Marshal.GetLastWin32Error() + "）。請重開程式。");
            }
            else if (!wantKb && kb != IntPtr.Zero) { Native.UnhookWindowsHookEx(kb); kb = IntPtr.Zero; }
            if (wantMs && ms == IntPtr.Zero) ms = Native.SetWindowsHookEx(14, msProc, Native.GetModuleHandle(null), 0);
            else if (!wantMs && ms != IntPtr.Zero) { Native.UnhookWindowsHookEx(ms); ms = IntPtr.Zero; }
        }

        unsafe IntPtr OnKey(int n, IntPtr w, IntPtr l)
        {
            if (n == 0)
            {
                var k = *(Native.KBD*)l;
                if (k.extra != Native.Tag)
                {
                    if ((k.scan & 0x200) != 0) // NumLock 開著又按住 Shift 時，Windows 會自己補假的 Shift 放開和按下
                    {
                        if (k.vk == 0x10 || k.vk == 0xA0 || k.vk == 0xA1) return new IntPtr(1);
                    }
                    else if (Handle(Key.FromHook(k.vk, k.scan, (k.flags & 1) != 0), (k.flags & 0x80) != 0,
                        heldAtEntry.Remove((int)k.vk))) return new IntPtr(1);
                }
            }
            return Native.CallNextHookEx(IntPtr.Zero, n, w, l);
        }

        unsafe IntPtr OnMouse(int n, IntPtr w, IntPtr l)
        {
            int m = w.ToInt32();
            if (n == 0 && (m == 0x207 || m == 0x208 || m == 0x20B || m == 0x20C))
            {
                var s = *(Native.MSL*)l;
                int code = m < 0x209 ? Key.Middle : (s.data >> 16) == 1 ? Key.X1 : Key.X2;
                if (s.extra != Native.Tag && Handle(code, m == 0x208 || m == 0x20C)) return new IntPtr(1);
            }
            return Native.CallNextHookEx(IntPtr.Zero, n, w, l);
        }

        /// <summary>處理一個真的按鍵。回傳 true 代表攔下來，遊戲收不到。</summary>
        bool Handle(int code, bool up, bool alreadyDown = false)
        {
            if (code <= 0 || code >= held.Length) return false;
            bool repeat = (held[code] || alreadyDown) && !up;
            held[code] = !up;
            if (capturing) return Native.GetForegroundWindow() == captureWindow && (repeat ? eaten[code] : CaptureKey(code, up));
            if (up)
            {
                if (eaten[code]) { eaten[code] = false; return true; }
                return playing && Plan.Uses(code);
            }
            if (eaten[code]) return true; // 按著不放的重複訊號
            if (repeat) return playing && Plan.Uses(code); // 第一下放行的鍵，即使換了輔助鍵或暫停狀態也不重新判斷
            if (paused || !InGame) return false;
            if (code == Key.F10 && Mods == 0 && QuickAvailable && Native.GetForegroundWindow() == GameWindow)
            {
                // 手動暫停和首次設定仍然完全不聽鍵。只有玩家自己打開這項才留 F10。
                eaten[code] = true;
                quickPaused = !quickPaused;
                if (quickPaused) cancel.Set();
                else if (!playing) cancel.Reset();
                QuickChanged?.Invoke();
                return true;
            }
            if (quickPaused) return false;
            var b = Match(code);
            if (b != null)
            {
                // 保險：通知還沒到，但遊戲已經不在最前面，就不要攔
                if (Native.GetForegroundWindow() != GameWindow) { Post(WM_POKE); return false; }
                eaten[code] = true;
                if (!playing && b.Strat != null)
                {
                    firedAt = Stopwatch.GetTimestamp();
                    next = b;
                    Plan.CopyKeys(triggerKeys);
                    lift.Clear();
                    foreach (int k in triggerKeys) if (held[k] && !eaten[k]) lift.Add(k);
                    playing = true;
                    go.Set();
                }
                return true;
            }
            return playing && Plan.Uses(code); // 送指令時手上按到的方向鍵先攔著，才不會打亂指令
        }

        /// <summary>找對應的格子。加了輔助鍵的優先；沒加的不管 Shift 有沒有按著都算，衝刺時才能用。</summary>
        Bind Match(int code)
        {
            int mods = Mods;
            Bind best = null;
            foreach (var b in binds)
                if (b.On.Key == code && (b.On.Mods & mods) == b.On.Mods && (best == null || Bits(b.On.Mods) > Bits(best.On.Mods))) best = b;
            return best;
        }

        int Mods => (held[Key.LCtrl] || held[Key.RCtrl] ? 1 : 0) | (held[Key.LAlt] || held[Key.RAlt] ? 2 : 0) | (held[Key.LShift] || held[Key.RShift] ? 4 : 0);
        static int Bits(int m) => (m & 1) + (m >> 1 & 1) + (m >> 2 & 1);

        bool CaptureKey(int code, bool up)
        {
            int mod = Key.ModOf(code);
            if (up)
            {
                if (captureMod == code) Done(new Combo(code, 0)); // 單獨按一下 Ctrl、Alt、Shift
                bool was = eaten[code];
                eaten[code] = false;
                return was;
            }
            if (eaten[code]) return true;
            if (mod != 0) { captureMod = code; return false; } // 輔助鍵不攔，Alt+Tab 才切得出去
            int mods = Mods;
            bool win = code == Key.LWin || code == Key.RWin || held[Key.LWin] || held[Key.RWin];
            if (win || (mods & 2) != 0 && (code == 0x0F || code == Key.Esc || code == 0x3E) || (mods & 1) != 0 && code == Key.Esc)
            { captureMod = 0; return false; } // Windows 自己的組合鍵（Alt+Tab、Alt+F4、Win…）照常用，不拿來設定
            eaten[code] = true;
            Done(new Combo(code, mods));
            return true;
        }

        void Done(Combo c) { captureMod = 0; ThreadPool.QueueUserWorkItem(_ => Captured?.Invoke(c)); }

        // ---------- 送按鍵的執行緒 ----------
        void Send()
        {
            while (true)
            {
                go.WaitOne();
                if (stop) return;
                var b = next;
                var p = Plan;
                bool ok = false;
                double ms = 0;
                Native.timeBeginPeriod(1);
                try { ok = Play(p, b.Strat.Code, ref ms); }
                catch (Exception e) { Trouble?.Invoke("送按鍵時出錯：" + e.Message); }
                finally
                {
                    foreach (int k in pressed.ToArray()) Press(k, true); // 不管怎麼結束，都把自己按的放開
                    playing = false;                                     // 從這裡開始，手指放開的訊號會直接給遊戲
                    Restore(p);
                    Native.timeEndPeriod(1);
                    Post(WM_POKE);                                       // 讓那條執行緒重看一次，把「取消」清掉
                }
                History.Record(b, ok, ms);
                Played?.Invoke(b, ok, ms);
                if (stop) return;
            }
        }

        bool Play(Plan p, string code, ref double first)
        {
            foreach (int k in lift) Output(k, true); // 手上正按著的先放開，不然遊戲看不出又按了一次
            if (!Alive) return false;
            Press(p.Menu, false);
            first = (Stopwatch.GetTimestamp() - firedAt) * 1000.0 / Stopwatch.Frequency;
            if (!Wait(p.MenuDown)) return false;
            if (!p.Hold) Press(p.Menu, true);
            if (!Wait(p.MenuWait)) return false;
            foreach (char c in code)
            {
                int k = p.Dir(c);
                if (!Alive) return false;
                Press(k, false);
                if (!Wait(p.KeyDown)) return false;
                Press(k, true);
                if (!Wait(p.KeyGap)) return false;
            }
            return true;
        }

        bool Alive => !cancel.WaitOne(0) && Native.GetForegroundWindow() == GameWindow;
        bool Wait(int ms) => !cancel.WaitOne(ms);

        /// <summary>送完後，手指還按著的鍵再按回去，走路才不會停下來。</summary>
        void Restore(Plan p)
        {
            if (cancel.WaitOne(0) || Native.GetForegroundWindow() != GameWindow) return;
            p.CopyKeys(restoreKeys);
            foreach (int k in restoreKeys)
            {
                if (!Volatile.Read(ref held[k]) || Volatile.Read(ref eaten[k])) continue; // 被攔下的觸發鍵，遊戲本來就不知道它按著
                Output(k, false);
                if (!Volatile.Read(ref held[k])) Output(k, true); // 剛好在這一瞬間放開，就補一次放開，才不會卡住
            }
        }

        void Press(int k, bool up)
        {
            if (!up) { pressed.Add(k); guard.Mark(pressed); } // 先記下來再按：這時程式被強制關掉，另一個小程式會幫忙放開
            bool ok = Output(k, up);
            if (up) { pressed.Remove(k); guard.Mark(pressed); }
            if (!ok && !up) throw new InvalidOperationException("Windows 不讓程式送按鍵。如果遊戲是用系統管理員身分開的，請改用一般方式開。");
        }

        public static bool Output(int k, bool up)
        {
            var i = new Native.INPUT();
            if ((k & Key.Mouse) != 0)
            {
                int b = k & 0xF;
                i.type = 0;
                i.u.m.flags = b == 1 ? (up ? 4u : 2u) : b == 2 ? (up ? 0x10u : 8u) : b == 3 ? (up ? 0x40u : 0x20u) : up ? 0x100u : 0x80u;
                i.u.m.data = b == 4 ? 1u : b == 5 ? 2u : 0;
                i.u.m.extra = Native.Tag;
            }
            else
            {
                i.type = 1;
                if ((k & Key.Vk) != 0) i.u.k.vk = (ushort)(k & 0xFF);
                else { i.u.k.scan = (ushort)(k & 0xFF); i.u.k.flags = 8u | ((k & Key.Ext) != 0 ? 1u : 0); }
                if (up) i.u.k.flags |= 2;
                i.u.k.extra = Native.Tag;
            }
            return Native.SendInput(1, ref i, inputSize) == 1;
        }

        /// <summary>遊戲關掉了，備援的小程式也可以收起來。</summary>
        public void GameClosed() => guard.Stop();

        public void Dispose()
        {
            stop = true;
            cancel.Set();
            go.Set();
            sender.Join(2000);
            Post(WM_STOP);
            thread.Join(2000);
            guard.Stop();
        }
    }

    /// <summary>哪個視窗是遊戲。只看視窗標題、類型和 Windows 給的程式清單，不打開遊戲程式。</summary>
    public static class Game
    {
        static IntPtr known;
        static readonly string[] titles = { "HELLDIVERS™ 2", "HELLDIVERS 2" };

        public static bool Is(IntPtr w)
        {
            if (w == IntPtr.Zero) return false;
            var b = new StringBuilder(64);
            Native.GetWindowText(w, b, 64);
            if (Array.IndexOf(titles, b.ToString().Trim().ToUpperInvariant()) < 0) { if (w == known) known = IntPtr.Zero; return false; }
            if (w == known) return true;
            b.Clear();
            Native.GetClassName(w, b, 64); // 名字剛好一樣的資料夾、瀏覽器視窗不算
            string c = b.ToString();
            if (c == "CabinetWClass" || c.StartsWith("Chrome_", StringComparison.Ordinal) || c.StartsWith("Mozilla", StringComparison.Ordinal) || c == "ApplicationFrameWindow") return false;
            known = w;
            return true;
        }

        public static IntPtr Find() => titles.Select(t => Native.FindWindow(null, t)).FirstOrDefault(h => h != IntPtr.Zero && Is(h));
    }

    /// <summary>
    /// 備援：同一個程式另外開一份很小的，只做一件事。主程式萬一在按著鍵的時候被強制關掉，它就幫忙把鍵放開，然後自己結束。
    /// 工作管理員看得到它，名字一樣。
    /// </summary>
    sealed class Guard
    {
        const int Max = 15;
        MemoryMappedFile map;
        MemoryMappedViewAccessor view;
        EventWaitHandle bye;
        Process proc;

        static string Name(int pid) => "HD2Hotkeys.guard." + pid;

        public void Start()
        {
            try
            {
                int me = Process.GetCurrentProcess().Id;
                if (map == null)
                {
                    map = MemoryMappedFile.CreateNew(Name(me), 64);
                    view = map.CreateViewAccessor();
                    bye = new EventWaitHandle(false, EventResetMode.ManualReset, Name(me) + ".bye");
                }
                if (proc != null && !proc.HasExited) return;
                bye.Reset();
                proc = Process.Start(new ProcessStartInfo(Process.GetCurrentProcess().MainModule.FileName, "--guard " + me) { UseShellExecute = false });
            }
            catch (Exception e) { Log.Write("備援沒有開起來：" + e.Message); }
        }

        public void Mark(List<int> keys)
        {
            if (view == null) return;
            int n = Math.Min(Max, keys.Count);
            for (int i = 0; i < n; i++) view.Write(4 + i * 4, keys[i]);
            view.Write(0, n);
        }

        public void Stop() { try { bye?.Set(); } catch (ObjectDisposedException) { } }

        /// <summary>備援那一份跑的內容。</summary>
        public static void Run(int parent)
        {
            Process p;
            try { p = Process.GetProcessById(parent); } catch (ArgumentException) { return; }
            using (var m = MemoryMappedFile.OpenExisting(Name(parent)))
            using (var v = m.CreateViewAccessor())
            using (var bye = EventWaitHandle.OpenExisting(Name(parent) + ".bye"))
            using (var died = new ManualResetEvent(false))
            {
                died.SafeWaitHandle = new Microsoft.Win32.SafeHandles.SafeWaitHandle(p.Handle, false);
                if (WaitHandle.WaitAny(new WaitHandle[] { died, bye }) != 0) return;
                int n = Math.Min(Max, v.ReadInt32(0));
                for (int i = 0; i < n; i++) Engine.Output(v.ReadInt32(4 + i * 4), true);
            }
        }
    }
}
