using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace HD2Hotkeys
{
    /// <summary>一個戰備：官方繁中名、分類、指令（U D L R）。</summary>
    public sealed class Strat
    {
        public int Id, Icon;   // Icon：用哪一張圖。同圖示、不同指令的，圖示跟原本那個一樣
        public string Name, Cat, Code;
        public bool Twin;      // 跟別的任務道具共用同一張圖，看圖分不出來
        public int[] Alike;    // 形狀一樣、顏色不同的，要再比顏色
        public bool Mission => Cat == "任務";
        public bool Festive => Name == "軌道彩紙秀" || Name == "飛鷹掠空秀"; // 節慶限定，沒有傷害
        public string Arrows => new string(Code.Select(c => c == 'U' ? '↑' : c == 'D' ? '↓' : c == 'L' ? '←' : '→').ToArray());
    }

    /// <summary>程式自帶的戰備名單和圖示。</summary>
    public static class Data
    {
        public const string Reinforce = "增援", Resupply = "重新補給", Sos = "SOS信標";
        public static readonly string[] Cats = { "軌道", "飛鷹", "武器", "背包載具", "防禦", "任務" };
        /// <summary>前 Icons 個各有自己的圖示，可以認出來。後面的是同圖示、不同指令的，只能靠它是誰給的來分（見 Given）。</summary>
        public static readonly Strat[] All;
        public static readonly int Icons;
        static readonly Dictionary<int, Strat> given = new Dictionary<int, Strat>();
        static readonly Dictionary<string, Strat> byName;
        static readonly byte[][] png;
        static readonly ImageSource[] thumbs;

        static Data()
        {
            using (var r = new StreamReader(Res("stratagems.tsv"), Encoding.UTF8))
                All = r.ReadToEnd().Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries).Select((l, i) =>
                {
                    var f = l.TrimEnd('\r').Split('\t');
                    return new Strat { Id = i, Icon = i, Name = f[0], Cat = f[1], Code = f[2], Twin = f[3] == "1",
                        Alike = f[4].Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries).Select(int.Parse).ToArray() };
                }).ToArray();
            Icons = All.Length;
            using (var r = new StreamReader(Res("variants.tsv"), Encoding.UTF8))
                foreach (var f in r.ReadToEnd().Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries).Select(l => l.TrimEnd('\r').Split('\t')))
                {
                    var b = All.First(s => s.Name == f[0]);
                    var v = new Strat { Id = All.Length, Icon = b.Id, Name = f[1], Cat = b.Cat, Code = f[2], Twin = b.Twin, Alike = new int[0] };
                    All = All.Concat(new[] { v }).ToArray();
                    if (f[3] == "1") given[b.Id] = v;
                }
            byName = All.ToDictionary(s => s.Name);
            png = new byte[Icons][];
            thumbs = new ImageSource[Icons];
            using (var b = new BinaryReader(Res("icons.bin")))
                for (int i = 0; i < png.Length; i++) png[i] = b.ReadBytes(b.ReadInt32());
        }

        internal static Stream Res(string n) => typeof(Data).Assembly.GetManifestResourceStream("HD2Hotkeys.data." + n)
                                       ?? throw new InvalidOperationException("缺少內建資料 " + n);

        /// <summary>
        /// 這個戰備不是自己選的時候，該用哪一組指令。隊友裝了「給戰備」的強化時，指令跟自己選的不一樣
        /// （例如焚燒者FRV 自己選是 ←↓→←↓↑↑，強化給的是 ↓←↓→←↓↑↑↑）。遊戲 2026-09-22、2026-12-08 改版加入。
        /// </summary>
        public static Strat Given(int id) => given.TryGetValue(id, out var v) ? v : All[id];

        public static Strat Find(string name) => name != null && byName.TryGetValue(name, out var s) ? s : null;

        [ThreadStatic] static Img big;

        /// <summary>認圖用的原圖（256×256）。每次都用同一塊記憶體，下次呼叫就會蓋掉，要留的話自己複製。</summary>
        public static unsafe Img Load(int id)
        {
            using (var m = new MemoryStream(png[id]))
            using (var f = new System.Drawing.Bitmap(m))
            {
                if (big == null || big.W != f.Width || big.H != f.Height) big = new Img(f.Width, f.Height);
                var d = f.LockBits(new System.Drawing.Rectangle(0, 0, f.Width, f.Height), System.Drawing.Imaging.ImageLockMode.ReadOnly, System.Drawing.Imaging.PixelFormat.Format24bppRgb);
                for (int y = 0; y < big.H; y++)
                {
                    byte* s = (byte*)d.Scan0 + y * d.Stride;
                    for (int x = 0, o = y * big.W * 3; x < big.W; x++, o += 3, s += 3) { big.P[o] = s[2]; big.P[o + 1] = s[1]; big.P[o + 2] = s[0]; }
                }
                f.UnlockBits(d);
                return big;
            }
        }

        /// <summary>介面用的小圖。</summary>
        public static ImageSource Thumb(Strat s)
        {
            if (thumbs[s.Icon] == null)
            {
                var b = new BitmapImage();
                b.BeginInit();
                b.CacheOption = BitmapCacheOption.OnLoad;
                b.DecodePixelWidth = 128; // 介面最大 62 點，螢幕放大到 200% 也清楚
                b.StreamSource = new MemoryStream(png[s.Icon]);
                b.EndInit();
                b.Freeze();
                thumbs[s.Icon] = b;
            }
            return thumbs[s.Icon];
        }
    }
}
