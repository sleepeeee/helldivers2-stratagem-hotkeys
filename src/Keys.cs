using System;
using System.Collections.Generic;
using System.Globalization;

namespace HD2Hotkeys
{
    /// <summary>
    /// 一顆實體按鍵用一個數字代表：
    /// 鍵盤是掃描碼（鍵的位置），加 0x100 代表右側的延伸鍵；F13~F24 和沒有掃描碼的鍵用 0x1000 + 虛擬鍵碼；滑鼠是 0x2000 + 第幾顆。
    /// 用位置而不用文字，NumLock 開或關、換輸入法都是同一顆。
    /// </summary>
    public static class Key
    {
        public const int Ext = 0x100, Vk = 0x1000, Mouse = 0x2000;
        public const int F10 = 0x44;
        public const int Middle = Mouse | 3, X1 = Mouse | 4, X2 = Mouse | 5;
        public const int Esc = 0x01, LCtrl = 0x1D, RCtrl = 0x11D, LShift = 0x2A, RShift = 0x36, LAlt = 0x38, RAlt = 0x138, LWin = 0x15B, RWin = 0x15C;
        public const int Up = 0x148, Down = 0x150, Left = 0x14B, Right = 0x14D, W = 0x11, A = 0x1E, S = 0x1F, D = 0x20;

        static readonly Dictionary<int, string> names = new Dictionary<int, string>();
        static readonly Dictionary<string, int> game = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        static readonly Dictionary<int, int> padVk = new Dictionary<int, int> { [0x53] = 0x6E };

        static Key()
        {
            void Row(int first, string s) { foreach (var c in s) { names[first] = c.ToString(); game[c.ToString()] = first++; } }
            Row(0x02, "1234567890-="); Row(0x10, "QWERTYUIOP[]"); Row(0x1E, "ASDFGHJKL;'`"); Row(0x2B, "\\ZXCVBNM,./");
            for (int i = 0; i < 10; i++) Add(0x3B + i, "F" + (i + 1), "f" + (i + 1));
            Add(0x57, "F11", "f11"); Add(0x58, "F12", "f12");
            for (int i = 0; i < 12; i++) Add(Vk | (0x7C + i), "F" + (13 + i), "f" + (13 + i));
            int[] pad = { 0x52, 0x4F, 0x50, 0x51, 0x4B, 0x4C, 0x4D, 0x47, 0x48, 0x49 };
            for (int i = 0; i < 10; i++)
            {
                Add(pad[i], "數字鍵盤 " + i, "numpad " + i, "num " + i, "keypad " + i);
                padVk[pad[i]] = 0x60 + i;
            }
            Add(0x53, "數字鍵盤 .", "numpad .", "num .", "numpad decimal", "numpad period"); Add(0x37, "數字鍵盤 *", "numpad *", "num *", "numpad multiply");
            Add(0x4A, "數字鍵盤 -", "numpad -", "num -", "numpad minus", "numpad subtract"); Add(0x4E, "數字鍵盤 +", "numpad +", "num +", "numpad plus", "numpad add");
            Add(0x135, "數字鍵盤 /", "numpad /", "num /", "numpad divide"); Add(0x11C, "數字鍵盤 Enter", "numpad enter", "num enter");
            Add(0x145, "NumLock", "num lock", "numlock");
            Add(Esc, "Esc", "esc", "escape"); Add(0x0E, "Backspace", "backspace"); Add(0x0F, "Tab", "tab"); Add(0x1C, "Enter", "enter", "return");
            Add(0x39, "空白鍵", "space"); Add(0x3A, "Caps Lock", "caps lock", "capslock"); Add(0x46, "Scroll Lock", "scroll lock"); Add(0x45, "Pause", "pause");
            Add(LCtrl, "左 Ctrl", "left ctrl", "left control"); Add(RCtrl, "右 Ctrl", "right ctrl", "right control");
            Add(LShift, "左 Shift", "left shift"); Add(RShift, "右 Shift", "right shift"); Add(LAlt, "左 Alt", "left alt"); Add(RAlt, "右 Alt", "right alt", "alt gr");
            Add(LWin, "左 Win", "left win"); Add(RWin, "右 Win", "right win"); Add(0x15D, "選單鍵", "menu", "apps");
            Add(Up, "↑", "up"); Add(Down, "↓", "down"); Add(Left, "←", "left"); Add(Right, "→", "right");
            Add(0x147, "Home", "home"); Add(0x14F, "End", "end"); Add(0x149, "Page Up", "page up"); Add(0x151, "Page Down", "page down");
            Add(0x152, "Insert", "insert"); Add(0x153, "Delete", "delete"); Add(0x137, "Print Screen", "print screen"); Add(0x56, "\\（左下）", "oem_102", "<");
            Add(Mouse | 1, "滑鼠左鍵", "mousebuttonleft"); Add(Mouse | 2, "滑鼠右鍵", "mousebuttonright"); Add(Middle, "滑鼠中鍵", "mousebuttonmiddle");
            Add(X1, "滑鼠側鍵 1（後退）", "mousebutton4"); Add(X2, "滑鼠側鍵 2（前進）", "mousebutton5");
            foreach (var p in new[] { "minus:0C", "equals:0D", "comma:33", "period:34", "slash:35", "semicolon:27", "apostrophe:28", "grave:29", "backslash:2B", "left bracket:1A", "right bracket:1B" })
                game[p.Split(':')[0]] = int.Parse(p.Split(':')[1], NumberStyles.HexNumber);
        }

        static void Add(int code, string name, params string[] g) { names[code] = name; foreach (var s in g) game[s] = code; }

        public static string Name(int code) => names.TryGetValue(code, out var n) ? n : code == 0 ? "未設定" : "按鍵 " + code.ToString("X");

        public static bool CanBind(Combo c)
        {
            int k = c.Key;
            // 能由鍵碼還原成位置的鍵一律存位置，避免方案看似已綁定、實際上沒有對應按鍵。
            bool key = k > 0 && k < 0x200 && (k & 255) != 0 ||
                k > Vk + 6 && k < Vk + 255 && FromHook((uint)(k & 255), 0, false) == k ||
                k == Middle || k == X1 || k == X2;
            return key && k != (Ext | RShift) && k != LWin && k != RWin && k != Esc && c.Mods >= 0 && c.Mods <= 7 &&
                (ModOf(k) == 0 || c.Mods == 0) &&
                ((c.Mods & 2) == 0 || (k != 0x39 && k != 0x0F && k != 0x3E));
        }

        /// <summary>遊戲設定檔裡的鍵名換成按鍵。layout 是檔案裡的 fixed_layout_id（掃描碼，不分延伸鍵）。認不得回傳 0。</summary>
        public static int FromGame(string input, int layout)
        {
            if (game.TryGetValue(input.Trim(), out int c)) return c;
            return layout > 0 && layout < 0x80 ? layout : 0;
        }

        /// <summary>Windows 送來的一個鍵盤事件是哪一顆鍵。</summary>
        public static int FromHook(uint vk, uint scan, bool ext)
        {
            if (vk >= 0x7C && vk <= 0x87) return Vk | (int)vk; // F13~F24 各家裝置的掃描碼不一定一樣，只看鍵碼
            int s = (int)(scan & 0xFF);
            if (s == 0) // 有些小鍵盤和巨集軟體只給鍵碼
            {
                uint m = Native.MapVirtualKey(vk, 4);
                s = (int)(m & 0xFF);
                if ((m & 0xFF00) == 0xE000) ext = true;
                if (s == 0) return Vk | (int)vk;
            }
            if (vk == 0x13) return 0x45;                // Pause
            if (s == 0x36) ext = false;                 // 右 Shift 有時會帶延伸記號
            return s | (ext ? Ext : 0);
        }

        /// <summary>這顆鍵是哪個輔助鍵（1 Ctrl、2 Alt、4 Shift），不是就回傳 0。</summary>
        public static int ModOf(int c) => c == LCtrl || c == RCtrl ? 1 : c == LAlt || c == RAlt ? 2 : c == LShift || c == RShift ? 4 : 0;

        static int Virtual(int c) => c == Middle ? 4 : c == X1 ? 5 : c == X2 ? 6 : c == (Mouse | 1) ? 1 : c == (Mouse | 2) ? 2
            : (c & Vk) != 0 ? c & 0xFF : (int)Native.MapVirtualKey((uint)((c & Ext) != 0 ? 0xE000 | (c & 0xFF) : c), 3);
        static bool DownVk(int vk) => vk > 0 && (Native.GetAsyncKeyState(vk) & 0x8000) != 0;
        public static bool IsDown(int c) => DownVk(Virtual(c));

        // 數字鍵盤在 NumLock 開、關時有兩種鍵碼。保留實際按住的那個，放開 End 時也不會留下假的數字 1。
        internal static void RememberDown(int code, HashSet<int> down)
        {
            if ((code & Mouse) != 0) return;
            int vk = Virtual(code);
            if (DownVk(vk)) down.Add(vk);
            if (padVk.TryGetValue(code, out int number) && DownVk(number)) down.Add(number);
        }
    }

    /// <summary>觸發鍵：一顆鍵，可加 Ctrl、Alt、Shift。</summary>
    public struct Combo : IEquatable<Combo>
    {
        public int Key, Mods;
        public Combo(int key, int mods = 0) { Key = key; Mods = mods; }
        public bool Equals(Combo o) => Key == o.Key && Mods == o.Mods;
        public override string ToString() => Key == 0 ? "未設定" :
            ((Mods & 1) != 0 ? "Ctrl + " : "") + ((Mods & 2) != 0 ? "Alt + " : "") + ((Mods & 4) != 0 ? "Shift + " : "") + HD2Hotkeys.Key.Name(Key);
        public string Save() => Mods + ":" + Key.ToString("X");
        public static Combo Load(string s)
        {
            var p = (s ?? "").Split(':');
            return p.Length == 2 && int.TryParse(p[0], out int m) && int.TryParse(p[1], NumberStyles.HexNumber, null, out int k)
                && m >= 0 && m < 8 && k > 0 && k < 0x3000 ? new Combo(k, m) : new Combo();
        }
    }
}
