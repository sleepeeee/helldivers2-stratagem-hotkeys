using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace HD2Hotkeys
{
    public static partial class Data
    {
        static ImageSource[] thumbs;

        /// <summary>介面用的小圖。</summary>
        public static ImageSource Thumb(Strat s)
        {
            if (thumbs == null) thumbs = new ImageSource[Icons];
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
