using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace HD2Hotkeys
{
    /// <summary>只讀單列下半部的分秒。數字以冒號定位，不要求冷卻文字為英文。</summary>
    sealed class HudText
    {
        // 以遊戲的 57 點圖示為單位。此物件只給看畫面的執行緒使用。
        const int W = 326, H = 32;
        // 每列最多保留一組亮度取樣。按像素比對，不能把圖案相似當成秒數相同。
        sealed class Line
        {
            public readonly float[] Pixels = new float[W * H];
            public int Size, Seconds;
            public string Word;
            public bool KnownTime;
        }
        readonly Line[] lines = new Line[16];
        float[] strip;
        public void Forget() { Array.Clear(lines,0,lines.Length); strip = null; }
        readonly double[] row = new double[32 * 9];
        readonly float[] peak = new float[W];
        readonly List<int> runs = new List<int>();
        static readonly Dictionary<string, double[]> samples = new Dictionary<string, double[]>();
        static readonly double[][] digits;
        static readonly double[][] softDigits;
        static readonly string[] labels;
        static readonly double[][] references;
        bool small;

        static HudText()
        {
            using (var file = new StreamReader(Data.Res("hud.tsv")))
            {
                string line;
                while ((line = file.ReadLine()) != null)
                {
                    var p = line.Split('\t');
                    var sample = Convert.FromBase64String(p[1]);
                    double avg = sample.Average(v => (double)v);
                    double norm = Math.Sqrt(sample.Sum(v => (v-avg)*(v-avg)));
                    samples.Add(p[0], sample.Select(v => (v-avg)/norm).ToArray());
                }
            }
            digits = Enumerable.Range(0, 10).Select(i => samples[i.ToString()]).ToArray();
            softDigits = digits.Select(Soften).ToArray();
            labels = samples.Keys.Where(k => k.Length > 1 && !k.StartsWith("Zh",StringComparison.Ordinal)).ToArray();
            references = labels.Select(k=>samples[k]).ToArray();
        }

        // 字高很小時，一個螢幕像素會混到相鄰筆畫。以相同的低通濾波處理參照數字。
        static double[] Soften(double[] source)
        {
            var dest = new double[source.Length];
            for (int y=0;y<12;y++)
                for (int x=0;x<9;x++)
                    for (int j=-2;j<=2;j++)
                        for (int i=-2;i<=2;i++)
                        {
                            int u = Math.Min(8,Math.Max(0,x+i)), v = Math.Min(11,Math.Max(0,y+j));
                            dest[y*9+x]+=source[v*9+u]*(3-Math.Abs(i))*(3-Math.Abs(j));
                        }
            double avg = dest.Average();
            double norm = Math.Sqrt(dest.Sum(v=>(v-avg)*(v-avg)));
            return dest.Select(v=>(v-avg)/norm).ToArray();
        }

        static float Light(Img a, int n) => (a.P[n]+a.P[n+1]+a.P[n+2]) / 3;
        static float Pixel(Img a, double x, double y)
        {
            if (x < 0 || y < 0 || x >= a.W-1 || y >= a.H-1) return 0;
            int i = (int)x, j = (int)y, n = (i+j*a.W)*3, m = n + a.W*3;
            float u = (float)(x-i), v = (float)(y-j);
            return (Light(a,n)*(1-u) + Light(a,n+3)*u)*(1-v) + (Light(a,m)*(1-u) + Light(a,m+3)*u)*v;
        }

        // 只保留亮度，背景顏色和曝光變化不影響比對。
        void Sample(Img image, int x, int y, int size, Line line)
        {
            strip = line.Pixels;
            if (line.Size != size) { line.Size = size; line.Word = null; line.KnownTime = false; }
            double scale = size / 57.0;
            bool direct = size == 57 && x >= 0 && y >= 0 && x+W < image.W && y+29+H < image.H;
            for (int i = 78; i < W; i++)
            {
                double sx = x+(i+0.5)*scale-0.5;
                float max = 0;
                for (int j = 0; j < H; j++)
                {
                    float v = direct ? Light(image,((y+29+j)*image.W+x+i)*3)
                                     : Pixel(image,sx,y+(j+29.5)*scale-0.5);
                    int n = j*W+i;
                    if (strip[n] != v)
                    {
                        strip[n] = v;
                        line.KnownTime = false;
                        // Word 最右取到繁中第 4 個字的第 186 欄（含雙線性插值）。
                        if (i < 192) line.Word = null;
                    }
                    if (j >= 5 && j < 26 && v > max) max = v;
                }
                peak[i] = max;
            }
        }

        // 以相同大小分區對齊筆畫，回傳亮度向量的長度。
        readonly int[] col = new int[32];
        readonly double[] weight = new double[32];
        double Project(double cx, double cy, double w, double h, int cols, int rows)
        {
            double sum = 0, sq = 0;
            for (int i = 0; i < cols; i++)
            {
                double x = cx-0.5 + ((i+0.5)/cols - 0.5)*w;
                int ix = (int)x;
                if (ix < 78 || ix+1 >= W) return 0;
                col[i] = ix;
                weight[i] = x-ix;
            }
            for (int j = 0, k = 0; j < rows; j++)
            {
                double y = cy-0.5 + ((j+0.5)/rows - 0.5)*h;
                int iy = (int)y;
                if (iy < 0 || iy+1 >= H) return 0;
                double v = y - iy;
                for (int i = 0; i < cols; i++)
                {
                    int n = iy*W+col[i];
                    double u = weight[i];
                    double z = (strip[n]*(1-u)+strip[n+1]*u)*(1-v) + (strip[n+W]*(1-u)+strip[n+W+1]*u)*v;
                    row[k++] = z;
                    sum += z; sq += z*z;
                }
            }
            double norm = sq-sum*sum/(cols*rows);
            return norm < 100*cols*rows ? 0 : Math.Sqrt(norm);
        }

        double Match(double[] refRow, double norm)
        {
            double dot = 0;
            for (int i = 0; i < refRow.Length; i++) dot += refRow[i]*row[i];
            return dot / norm;
        }

        string Word()
        {
            double best = 0.63;
            string label = "";
            for (int dx = -4; dx <= 4; dx++)
                for (int dy = -4; dy <= 4; dy++)
                {
                    double norm = Project(118.35+dx, 15.5+dy, 62.7, 19.38, 32, 9);
                    if (norm == 0) continue;
                    for (int i = 0; i < labels.Length; i++)
                    {
                        double v = Match(references[i], norm);
                        if (v > best) { best = v; label = labels[i]; }
                    }
                }
            if (label.Length > 0) return label;
            // 繁中「冷卻時間」和「抵達時間」寬度相同。看完整四字，不能只靠最後兩字。
            double margin = 0;
            best = .52;
            for (int dx = -5; dx <= 5; dx++)
                for (int dy = -4; dy <= 4; dy++)
                {
                    double norm = Project(135+dx, 15+dy, 93.9, 22, 24, 7);
                    if (norm == 0) continue;
                    double c = Match(samples["ZhCooldown"], norm), t = Match(samples["ZhInbound"], norm);
                    if (Math.Max(c,t) > best)
                    {
                        best = Math.Max(c,t);
                        margin = Math.Abs(c-t);
                        label = c>t ? "ZhCooldown" : "ZhInbound";
                    }
                }
            return margin > .075 ? label : "";
        }

        int Digit(double x, double y, double scale, out double confidence)
        {
            int number = -1;
            double best = 0, next = 0;
            for (int dx = -1; dx <= 1; dx++)
            {
                double norm = Project(x+0.62*dx, y, 12.8*scale, 17.5*scale, 9, 12);
                if (norm == 0) continue;
                for (int d = 0; d < 10; d++)
                {
                    double score = Match(small ? softDigits[d] : digits[d], norm);
                    if (score > best)
                    {
                        if (number != d) next = best;
                        best = score; number = d;
                    }
                    else if (d != number && score > next) next = score;
                }
            }
            confidence = best;
            return best >= 0.53 && best - next >= 0.022 ? number : -1;
        }

        static readonly int[] offset = { -22, -9, 9, 22 };
        static readonly double[] scales = { 1, 0.95, 1.05, 1.1, 1.15, 1.2, 1.225 };
        // 冒號左右都要有兩位，而且秒的十位不能大於 5。相近的兩種讀法不猜。
        int ReadClock(bool translated)
        {
            int winner = -1;
            double high = 0, second = 0;
            void TryCenter(double colon)
            {
                if (translated && (colon < 225 || colon > 265)) return;
                foreach (double scale in scales)
                    for (int dy = -3; dy <= 3; dy++)
                    {
                        if (translated && small && scale < 1.1) continue;
                        int total = 0, n = 0;
                        double quality = 0;
                        foreach (int dx in offset)
                        {
                            int d = Digit(colon+dx*scale, 15.5+dy, scale, out double score);
                            if (d < 0 || n == 2 && d > 5) break;
                            total = (n == 2 ? total*6 : total*10) + d;
                            quality += score;
                            n++;
                        }
                        if (n != 4) continue;
                        if (quality > high)
                        {
                            if (total != winner) second = high;
                            high = quality; winner = total;
                        }
                        else if (total != winner) second = Math.Max(second, quality);
                    }
            }
            for (int k = runs.Count - 6; k >= 4; k -= 2)
            {
                if (runs[k+1] - runs[k] > 6) continue;
                double colon = (runs[k] + runs[k+1])*0.5;
                if (colon < 155 || colon > W-30) continue;
                if (Math.Abs(0.5*(runs[k-3]+runs[k-4])-colon+22) > 6 ||
                    Math.Abs(0.5*(runs[k+4]+runs[k+5])-colon-22) > 6) continue;
                TryCenter(colon);
            }
            if (translated && high < 2.72)
            {
                // 縮小後兩個 0 可能連在一起。只有已認出文字，且分秒寬度吻合才嘗試整串對齊。
                int left = 200, right = 284;
                float cutoff = 0;
                for (int i = 210; i <= 270; i++) cutoff = Math.Max(cutoff, peak[i]);
                while (left < right && peak[left] < cutoff*.78) left++;
                while (right > left && peak[right] < cutoff*.78) right--;
                if (right-left >= 50 && right-left <= 72)
                    for (int i=-2; i<=2; i++) TryCenter(.5*(left+right+1)+i*.65);
            }
            return high >= (small ? 2.87 : 2.72) && high - second > 0.04 ? winner : -1;
        }

        public CooldownReading Read(Img image, int x, int y, int size, int id, int index = 0)
        {
            var line = lines[index] ?? (lines[index] = new Line());
            Sample(image, x, y, size, line);
            small = size < 35;
            float low = 255, high = 0;
            for (int i = 85; i < 160; i++) { low = Math.Min(low, peak[i]); high = Math.Max(high, peak[i]); }
            if (high < 130 || high-low < 30) return new CooldownReading(id, CooldownPhase.Unknown);
            float threshold = low + (high-low)*0.57f;
            runs.Clear();
            bool lit = false;
            for (int i = 81; i < W; i++)
                if ((peak[i] > threshold) != lit) { runs.Add(i); lit = !lit; }
            if (lit) runs.Add(W);

            // 圖示外框的反白區段可直接量得剩餘比例。抵達由上填、冷卻從下退。
            int white = 0, top = 0, bottom = 0;
            for (int j = 0; j < size; j++)
            {
                float v = Pixel(image,x+size*0.027,y+j);
                if (v < 216) continue;
                white++;
                if (j < size*0.12) top++;
                if (j >= size*0.88) bottom++;
            }
            double fill = white / (double)size;
            string word = line.Word ?? (line.Word = Word());
            if (!line.KnownTime)
            {
                line.Seconds = ReadClock(word == "ZhCooldown" || word == "ZhInbound");
                line.KnownTime = true;
            }
            int seconds = line.Seconds;
            if (word == "ZhCooldown") word = "Cooldown";
            if (word == "ZhInbound") word = "Inbound";
            if (seconds >= 0)
            {
                bool inbound = word == "Inbound" || word != "Cooldown" && top > bottom;
                // 抵達倒數為零時可能和滿格冷卻完全相同，此時不宣告就緒。
                if (seconds == 0) return new CooldownReading(id, CooldownPhase.Busy);
                if (!inbound && word != "Cooldown" && bottom == 0)
                    return new CooldownReading(id, CooldownPhase.Unknown);
                if (inbound) return new CooldownReading(id, CooldownPhase.Inbound, seconds, fill > 0 && fill < 1 ? 1-fill : -1);
                return new CooldownReading(id, CooldownPhase.Cooling, seconds, fill > 0.02 ? fill : -1);
            }
            if (word == "Cooldown") return new CooldownReading(id, CooldownPhase.Cooling, -1, fill > 0.02 ? fill : -1);
            if (word == "Inbound") return new CooldownReading(id, CooldownPhase.Inbound);
            if (word == "Unavailable" || word == "Super") return new CooldownReading(id, CooldownPhase.Unavailable);
            if (word == "Activating" || word == "Impact") return new CooldownReading(id, CooldownPhase.Busy);
            if (word == "Ready" && white == 0) return new CooldownReading(id, CooldownPhase.Ready);
            // 看得到完整的方向箭頭才判可用。暗掉、被遮住的圖示不因箭頭仍在就亮綠燈。
            int arrows = 0;
            for (int i = 0; i+1 < runs.Count && i < 12; i+=2)
            {
                int a = runs[i], b = runs[i+1];
                if (b-a < 15 || b-a > 25 || Math.Abs(a-88-28.5*arrows) > 5) break;
                arrows++;
            }
            if (arrows >= 3 && white == 0)
            {
                float frame = Pixel(image, x+size*0.025, y+size*0.28);
                float brightest = 0;
                for (int j = size/7; j < size*6/7; j+=2)
                    for (int i = size/7; i < size*6/7; i+=2)
                        brightest = Math.Max(brightest, Pixel(image,x+i,y+j));
                if (frame > 85 && brightest > 150) return new CooldownReading(id, CooldownPhase.Ready);
                // 方向仍在但整個圖案已變灰。待外層確認同一圖示兩次，立即撤掉先前的綠燈。
                if (brightest < 135 && high-brightest > 32) return new CooldownReading(id, CooldownPhase.Unavailable);
            }
            return new CooldownReading(id, CooldownPhase.Unknown);
        }
    }
}
