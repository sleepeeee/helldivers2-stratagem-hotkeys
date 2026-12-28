using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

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
}
