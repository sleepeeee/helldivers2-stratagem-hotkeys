using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;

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
            public readonly float[] Peaks = new float[W];
            public Img Source;
            public int Size, Seconds;
            public string Word;
            public int LabelIndex=-1, DX, DY;
            public int ZhLabel=-1;       // 上次認到的繁中文字，和它的位置
            public double TimeX=double.NaN, TimeY;
            public bool KnownTime;
        }
        readonly Line[] lines = new Line[16];
        float[] strip;
        public void Forget() { Array.Clear(lines,0,lines.Length); strip = peak = null; }
        readonly float[] row = new float[32 * 9];
        float[] peak;
        readonly List<int> runs = new List<int>();
        
        static readonly Set digits;
        static readonly Set softDigits;
        static readonly double[] softDiagonals;
        static readonly string[] labels;
        static readonly Set references, zh, zhDigits;
        static readonly string[] zhLabels = { "ZhCooldown", "ZhInbound", "ZhReady", "ZhActivating", "ZhImpact" };
        readonly double[] scores = new double[Math.Max(labels.Length,10)];
        bool small;

        static HudText()
        {
            var samples = new Dictionary<string, double[]>(); // 只在準備時用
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
            var sharp = Enumerable.Range(0, 10).Select(i => samples[i.ToString()]).ToArray();
            var soft = sharp.Select(Soften).ToArray();
            digits = new Set(sharp);
            softDigits = new Set(soft);
            softDiagonals = soft.Select(v => Diagonal(v.Select(q => (float)q).ToArray())).ToArray();
            labels = samples.Keys.Where(k => k.Length > 1 && !k.StartsWith("Zh",StringComparison.Ordinal)).ToArray();
            references = new Set(labels.Select(k=>samples[k]).ToArray());
            zh = new Set(zhLabels.Select(k => samples[k]).ToArray());
            zhDigits = new Set(Enumerable.Range(0, 10).Select(i => samples["Zh"+i]).ToArray());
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

        // 每行只做一次水平插值。相鄰兩行共用的那行不再讀四次 RGB。
        readonly int[] sourceCol = new int[W];
        readonly float[] mix = new float[W];
        float[] upper = new float[W], lower = new float[W];
        void Horizontal(Img image, int y, float[] dest)
        {
            int start = 3*y*image.W;
            for (int i=78; i<W; i++)
            {
                int n = sourceCol[i];
                if (n < 0) { dest[i]=0; continue; }
                float u=mix[i];
                dest[i]=Light(image,start+n)*(1-u) + Light(image,start+n+3)*u;
            }
        }

        void Sample(Img image, int x, int y, int size, Line line)
        {
            strip = line.Pixels;
            peak = line.Peaks;
            if (line.Size != size) { line.Size = size; line.Word = null; line.KnownTime = false; line.Source = null; line.LabelIndex=line.ZhLabel=-1; line.TimeX=double.NaN; }
            double scale = size / 57.0;
            bool direct = size == 57 && x >= 0 && y >= 0 && x+W < image.W && y+29+H < image.H;
            // 只快取原尺寸及較小的字帶，包含右、下插值鄰點。畫面缺邊時重新讀，避免裁切後沿用前一幀。
            if (size <= 57)
            {
                int x0=(int)(x+78.5*scale-.5), y0=(int)(y+29.5*scale-.5);
                int x1=(int)(x+(W-.5)*scale-.5)+2, y1=(int)(y+(28.5+H)*scale-.5)+2;
                if (x0>=0 && y0>=0 && x1<=image.W && y1<=image.H)
                {
                    if (image.SameRegion(line.Source,x0,y0,x1-x0,y1-y0,true)) return;
                    line.Source=image.Crop(x0,y0,x1,y1,line.Source);
                }
                else line.Source=null;
            }
            if (!direct)
                for (int i=78; i<W; i++)
                {
                    double sx=x+(i+.5)*scale-.5;
                    sourceCol[i]=sx<0 || sx>=image.W-1 ? -1 : (int)sx*3;
                    mix[i]=(float)(sx-(int)sx);
                }
            Array.Clear(peak,78,W-78);
            int last=-2;
            for (int j=0; j<H; j++)
            {
                float dy=0;
                int start=((y+29+j)*image.W+x)*3;
                bool outside=false;
                if (!direct)
                {
                    double sy=y+(j+29.5)*scale-.5;
                    outside=sy<0 || sy>=image.H-1;
                    if (!outside)
                    {
                        int iy=(int)sy;
                        dy=(float)(sy-iy);
                        if (iy!=last)
                        {
                            if (iy==last+1) { var tmp=upper; upper=lower; lower=tmp; }
                            else Horizontal(image,iy,upper);
                            Horizontal(image,iy+1,lower);
                            last=iy;
                        }
                    }
                }
                for (int i=78; i<W; i++)
                {
                    float v=direct ? Light(image,start+i*3) : outside ? 0 : upper[i]*(1-dy)+lower[i]*dy;
                    int n = j*W+i;
                    if (strip[n] != v)
                    {
                        strip[n] = v;
                        line.KnownTime = false;
                        // Word 最右取到繁中第 4 個字的第 186 欄（含雙線性插值）。
                        if (i < 192) line.Word = null;
                    }
                    if (j >= 5 && j < 26 && v > peak[i]) peak[i] = v;
                }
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
                    row[k++] = (float)z;
                    sum += z; sq += z*z;
                }
            }
            double norm = sq-sum*sum/(cols*rows);
            return norm < 100*cols*rows ? 0 : Math.Sqrt(norm);
        }

        // 每 4 個候選疊成一組，同一點的 4 個數一次乘完。
        sealed class Set
        {
            public readonly int Count, Length;
            public readonly Vector4[] V;
            public Set(double[][] t)
            {
                Count = t.Length; Length = t[0].Length;
                V = new Vector4[(Count+3)/4*Length];
                for (int g=0, n=0; g<Count; g+=4)
                    for (int j=0; j<Length; j++)
                        V[n++] = new Vector4((float)t[g][j], g+1<Count ? (float)t[g+1][j] : 0, g+2<Count ? (float)t[g+2][j] : 0, g+3<Count ? (float)t[g+3][j] : 0);
            }
        }
        unsafe void Compare(Set set, double norm)
        {
            int n = set.Length;
            float scale = (float)(1/norm);
            fixed (Vector4* start = set.V)
            fixed (float* pixels = row)
                for (int d=0; d<set.Count; d+=4)
                {
                    Vector4* t = start+d/4*n;
                    Vector4 a = Vector4.Zero, b = Vector4.Zero;
                    int j=0;
                    for (; j+1<n; j+=2)
                    {
                        a += t[j]*pixels[j];
                        b += t[j+1]*pixels[j+1];
                    }
                    if (j<n) a += t[j]*pixels[j];
                    a = (a+b)*scale;
                    scores[d]=a.X;
                    if (d+1<set.Count) scores[d+1]=a.Y;
                    if (d+2<set.Count) scores[d+2]=a.Z;
                    if (d+3<set.Count) scores[d+3]=a.W;
                }
        }

        string Word(Line line)
        {
            // 只把上次的位置當搜尋起點。這一幀仍逐一檢查所有文字，只有清楚且明顯勝出才提早結束。
            int hint=line.LabelIndex;
            if (hint>=0)
            {
                double norm=Project(118.35+line.DX,15.5+line.DY,62.7,19.38,32,9);
                if (norm>0)
                {
                    Compare(references,norm);
                    double other=0;
                    for(int i=0;i<labels.Length;i++) if (i!=hint) other=Math.Max(other,scores[i]);
                    if (scores[hint]>=.87 && scores[hint]-other>=.20) return labels[hint];
                }
            }
            if (line.ZhLabel>=0)
            {
                double norm=Project(135+line.DX,15+line.DY,93.9,22,24,7);
                if (norm>0)
                {
                    Compare(zh,norm);
                    double other=0;
                    for(int i=0;i<zh.Count;i++) if (i!=line.ZhLabel) other=Math.Max(other,scores[i]);
                    if (scores[line.ZhLabel]>(line.ZhLabel>1 ? .70 : .55) && scores[line.ZhLabel]-other>.075) return zhLabels[line.ZhLabel];
                }
            }
            line.LabelIndex=line.ZhLabel=-1;
            // 遊戲的語言不會中途換。上次認到哪一種就先找哪一種，很清楚就不用再找另一種。
            if (chinese)
            {
                string found = Translated(line, out double sure, out double apart);
                if (sure >= .70 && apart > .10) return found;
                string other = English(line);
                return other.Length > 0 ? other : found;
            }
            string label = English(line);
            return label.Length > 0 ? label : Translated(line, out _, out _);
        }
        bool chinese;

        // 字的位置只差一兩點，分數是平緩變化的。左右先隔一點找，再細看最高的地方。上下差一點分數就掉很多，每一點都找。
        delegate void Try(int dx, int dy);
        static void Around(int wide, int high, Try test, Func<(int X, int Y)> top)
        {
            for (int dx = -wide; dx <= wide; dx += 2)
                for (int dy = -high; dy <= high; dy++) test(dx, dy);
            var at = top();
            if (at.X > 99) return;
            for (int dx = at.X-1; dx <= at.X+1; dx += 2)
                for (int dy = at.Y-1; dy <= at.Y+1; dy++)
                    if (Math.Abs(dx) <= wide && Math.Abs(dy) <= high) test(dx, dy);
        }

        string English(Line line)
        {
            double high = 0;
            int top = -1, x = 100, y = 0;
            Around(4, 4, (dx, dy) =>
            {
                double norm = Project(118.35+dx, 15.5+dy, 62.7, 19.38, 32, 9);
                if (norm == 0) return;
                Compare(references,norm);
                for (int i = 0; i < labels.Length; i++)
                    if (scores[i] > high) { high = scores[i]; top = i; x = dx; y = dy; }
            }, () => (x, y));
            if (high <= .63) return "";
            line.LabelIndex = top; line.DX = x; line.DY = y;
            chinese = false;
            return labels[top];
        }

        string Translated(Line line, out double sure, out double apart)
        {
            // 繁中「冷卻時間」和「抵達時間」寬度相同。看完整四字，不能只靠最後兩字。
            // 較短的「就緒」「啟動中」「著陸」右邊是空的，也用同樣寬度比，數字才不會被切一半去湊。
            double high = 0, margin = 0;
            int label = -1, x = 100, y = 0;
            Around(5, 4, (dx, dy) =>
            {
                double norm = Project(135+dx, 15+dy, 93.9, 22, 24, 7);
                if (norm == 0) return;
                Compare(zh,norm);
                int top = 0;
                for (int i = 1; i < zh.Count; i++) if (scores[i] > scores[top]) top = i;
                if (scores[top] <= high) return;
                high = scores[top]; label = top; x = dx; y = dy;
                margin = 1;
                for (int i = 0; i < zh.Count; i++) if (i != top) margin = Math.Min(margin, high-scores[i]);
            }, () => (x, y));
            sure = high; apart = margin;
            if (margin <= .075 || high <= (label > 1 ? .70 : .52)) { sure = apart = 0; return ""; }
            line.ZhLabel = label; line.DX = x; line.DY = y;
            chinese = true;
            return zhLabels[label];
        }

        // 小字的筆畫只剩一兩個像素。比較左右兩側的明暗在上下半部如何變化，
        // 例如 5 在左下有開口，6 沒有。扣除同列背景後再和整個字的對比一起歸一化。
        static double Diagonal(float[] pixels)
        {
            double diff = 0;
            for (int i=0; i<3; i++)
                for (int j=3; j<=4; j++)
                {
                    int top = j*9, bottom = (11-j)*9;
                    diff += pixels[top+i]-pixels[top+8-i]+pixels[bottom+8-i]-pixels[bottom+i];
                }
            return diff/6;
        }

        int Digit(double x, double y, double scale, bool compact, out double confidence)
        {
            int number = -1;
            double best = 0, next = 0;
            for (int dx = -1; dx <= 1; dx++)
            {
                double norm = Project(x+0.62*dx, y, 12.8*scale, 17.5*scale, 9, 12);
                if (norm == 0) continue;
                double diagonal = compact ? Diagonal(row)/norm : 0;
                Compare(small ? softDigits : digits,norm);
                for (int d = 0; d < 10; d++)
                {
                    double score = scores[d];
                    // 只替整體筆畫已經相似、兩邊開口方向又一致的字補分。
                    if (compact && score > .40)
                        score += (1-score)*Math.Max(0,Math.Min(1,5*diagonal*softDiagonals[d]));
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
        // 繁中介面的數字格比英文寬，每一位的位置固定。整組對齊同一個偏移，不讓單一位自己移去湊別的數字。
        static readonly double[] zhOffset = { -25.75, -10.75, 10.75, 25.75 };
        // 在一個位置讀四位數。margin 是最難分的那一位贏第二名多少。讀不出來回傳 -1。
        int ReadAt(double dx, double dy, out double quality, out double margin)
        {
            int total = 0, n = 0;
            quality = 0; margin = 1;
            foreach (double off in zhOffset)
            {
                double norm = Project(239.75+dx+off, 14.75+dy, 15, 21, 9, 12);
                if (norm == 0) return -1;
                Compare(zhDigits, norm);
                int d = 0;
                for (int i = 1; i < 10; i++) if (scores[i] > scores[d]) d = i;
                double next = 0;
                for (int i = 0; i < 10; i++) if (i != d) next = Math.Max(next, scores[i]);
                if (scores[d] < ZhMin || n == 2 && d > 5) return -1;
                margin = Math.Min(margin, scores[d]-next);
                total = (n == 2 ? total*6 : total*10) + d;
                quality += scores[d];
                n++;
            }
            return total;
        }

        int ReadTranslated(Line line)
        {
            int winner = -1;
            double high = 0, second = 0;
            // 位置不會動。上次的位置讀得很清楚就不用再找。
            if (!double.IsNaN(line.TimeX))
            {
                int again = ReadAt(line.TimeX, line.TimeY, out double sure, out double apart);
                if (again >= 0 && sure >= 3.7 && apart >= .06) return again;
            }
            seen.Clear();
            // 圖示邊長取整數後，小視窗的比例最多差 2%，離圖示遠的數字會偏得比較多。
            double reach = small ? 6 : 3, top = 0;
            for (double dx = -reach; dx <= reach; dx += .75)
                for (double dy = -3; dy <= 3; dy += .75)
                {
                    int total = ReadAt(dx, dy, out double quality, out double margin);
                    if (total < 0) continue;
                    if (quality > top) { top = quality; line.TimeX = dx; line.TimeY = dy; }
                    seen.TryGetValue(total, out var best);
                    seen[total] = (Math.Max(best.Quality, quality), Math.Max(best.Margin, margin));
                }
            // 每種讀法只要在某個位置能把四位數都分清楚，就算候選。候選之間比對得最準的那一次。
            // 只看分得清的位置會把 6 看成 8，只看對得準的位置會把 3 看成 8。
            foreach (var read in seen)
            {
                if (read.Value.Margin < ZhMargin) continue;
                if (read.Value.Quality > high) { second = high; high = read.Value.Quality; winner = read.Key; }
                else second = Math.Max(second, read.Value.Quality);
            }
            // 換秒時新舊兩個字會疊在一起，看起來像第三個數字。真的讀清楚都在 3.8 上下，不夠清楚就等下一張。
            return high >= 3.5 && high-second > .04 ? winner : -1;
        }
        readonly Dictionary<int,(double Quality, double Margin)> seen = new Dictionary<int,(double, double)>();
        const double ZhMin = .75, ZhMargin = .03;

        // 冒號左右都要有兩位，而且秒的十位不能大於 5。相近的兩種讀法不猜。
        int ReadClock(bool translated)
        {
            int winner = -1;
            double high = 0, second = 0;
            bool compact = translated && small;
            void TryCenter(double colon)
            {
                if (translated && (colon < 225 || colon > 265)) return;
                foreach (double scale in scales)
                    for (double dy = -3; dy <= 3; dy += compact ? .5 : 1)
                    {
                        if (compact && scale < 1.1) continue;
                        int total = 0, n = 0;
                        double quality = 0;
                        foreach (int dx in offset)
                        {
                            int d = Digit(colon+dx*scale, 15.5+dy, scale, compact, out double score);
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
            if (translated && (compact || high < 2.72))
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
            // 完整等距箭頭列沒有分秒欄，仍需核對邊框、亮度和圖示。混有其他筆畫時走完整判讀。
            int arrows = 0;
            for (int i = 0; i+1 < runs.Count && i < 16; i+=2)
            {
                int a = runs[i], b = runs[i+1];
                if (b-a < 15 || b-a > 25 || Math.Abs(a-88-28.5*arrows) > 5) break;
                // 單條橫線也會產生相同的欄寬峰值，亮部必須跨越多個高度。
                int height=0;
                for (int j=5; j<26 && height<6; j++)
                    for (int k=a; k<b; k++)
                        if (strip[j*W+k]>threshold) { height++; break; }
                if (height<6) break;
                arrows++;
            }
            bool onlyArrows=arrows>=3 && runs.Count==arrows*2 && white==0;
            string word = onlyArrows ? "" : line.Word ?? (line.Word = Word(line));
            if (!onlyArrows && !line.KnownTime)
            {
                bool translated = word == "ZhCooldown" || word == "ZhInbound";
                // 就緒、啟動中、著陸這三種沒有秒數。縮得很小的字仍用模糊化的筆畫比對。
                line.Seconds = translated && size >= 24 ? ReadTranslated(line)
                    : word.StartsWith("Zh",StringComparison.Ordinal) && !translated ? -1 : ReadClock(translated);
                line.KnownTime = true;
            }
            int seconds = onlyArrows ? -1 : line.Seconds;
            if (word == "ZhCooldown") word = "Cooldown";
            if (word == "ZhInbound") word = "Inbound";
            if (word == "ZhReady") word = "Ready";
            if (word == "ZhActivating") word = "Activating";
            if (word == "ZhImpact") word = "Impact";
            if (seconds == 0 && word == "Cooldown") return new CooldownReading(id, CooldownPhase.Cooling, 0, 0);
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
            // 遮罩比例 0 代表球還在手上，跟已經落地的「著陸」分開。
            if (word == "Activating") return new CooldownReading(id, CooldownPhase.Busy, -1, white == 0 ? 0 : -1);
            if (word == "Impact") return new CooldownReading(id, CooldownPhase.Busy);
            if (word == "Ready" && white == 0) return new CooldownReading(id, CooldownPhase.Ready);
            // 看得到完整的方向箭頭才判可用。暗掉、被遮住的圖示不因箭頭仍在就亮綠燈。
            if (arrows >= 3 && white == 0)
            {
                float frame = 0;
                for (int j = 0; j < 4; j++) frame = Math.Max(frame, Pixel(image, x+size*0.025, y+size*(0.28+j*0.03))); // 外框可能是虛線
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
