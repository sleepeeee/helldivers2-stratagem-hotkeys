// 認戰備圖示。位置、顏色和門檻的數字，以及「拿圖示當樣板逐點比對」的方法，
// 來自 xiaodoudou/streamdeck-helldivers2-stratagems-plugin（Apache-2.0），這裡用 C# 重寫並修改過。授權全文見 LICENSES 資料夾。
using System;
using System.Collections.Generic;
using System.Linq;

namespace HD2Hotkeys
{
    public struct Box
    {
        public int X0, Y0, X1, Y1;
        public Box(double x0, double y0, double x1, double y1)
        { X0 = (int)Math.Round(x0); Y0 = (int)Math.Round(y0); X1 = (int)Math.Round(x1); Y1 = (int)Math.Round(y1); }
    }

    public enum Seen { Empty, Unknown, Known }

    public struct Slot
    {
        public Seen State; public int Id; public float Score, Odd; public bool Vague; // Vague：形狀認得，但顏色褪掉，跟同形狀的另一個戰備分不出來。Odd：跟樣板差最多的那一小塊，比一般小塊多差多少
        public bool Equal(Slot o) => State == o.State && (State != Seen.Known || Id == o.Id);
    }

    /// <summary>選戰備畫面讀到的內容。</summary>
    public sealed class Card
    {
        public Slot[] Mine = new Slot[4];
        public bool FromMenu;                            // 從任務中的選單讀的，不是選戰備畫面
        public List<int> Mission = new List<int>();      // 任務給的、確定認得的
        public List<string> Unsure = new List<string>(); // 任務給的、分不出來的（給人看的說明）
        public int Known => Mine.Count(m => m.State == Seen.Known);
        public bool Equal(Card o) => o != null && Mine.Zip(o.Mine, (a, b) => a.Equal(b)).All(x => x)
            && Mission.SequenceEqual(o.Mission) && Unsure.SequenceEqual(o.Unsure);
        public const string Murky = "一個看不準的戰備";
        /// <summary>跟 o 比，只多了看不準的任務戰備，其他都一樣。</summary>
        public bool OnlyMurkier(Card o) => o != null && Mine.Zip(o.Mine, (a, b) => a.Equal(b)).All(x => x) && Mission.SequenceEqual(o.Mission)
            && Unsure.Count > o.Unsure.Count && Unsure.Where(u => u != Murky).SequenceEqual(o.Unsure.Where(u => u != Murky));
        public override string ToString() => string.Join("、", Mine.Select(m => m.State == Seen.Known ? Data.All[m.Id].Name : m.State == Seen.Empty ? "（空）" : "（看不準）"))
            + "｜任務：" + string.Join("、", Mission.Select(i => Data.All[i].Name).Concat(Unsure.Select(u => "？" + u)));
    }

    public sealed partial class Recog
    {
        public const double RefH = 1440;
        const double Band = 0.12;                       // 同類圖示的外框都一樣，所以認圖只看框內
        const float Sure = 0.85f, Margin = 0.08f;        // 任務中的選單：分數夠高，或明顯贏過第二名，才算確定
        const float Clear = 0.10f, OwnOdd = 45, MisOdd = 42, Alone = 0.25f, AloneOdd = 68; // Alone：遠遠贏過第二名時，小塊可以寬一點。 選戰備畫面更嚴：最不像的那一小塊也不能差太多，沒看過的新戰備才會留空
        const float CardMin = 0.65f, EmptyMax = 0.40f;   // 真截圖的空格約 0.24，沒看過的圖示約 0.54
        const float RowMin = 0.55f, RowFloor = 0.30f, AnchorMin = 0.80f;
        // 選戰備畫面（1440p）：左、上、邊長、間距。自己選的那一列，格子 98 點，圖示只畫 93 點
        static readonly double[] Mis = { 80, 1037, 60, 81.3 }, Own = { 80.5, 1121.5, 93, 114 };
        // 任務中的選單（1440p、介面 100%）
        const double RowX = 70, RowY = 108, RowSize = 57, Pitch0 = 60, Pitch1 = 80;

        readonly int anchor = Data.Find(Data.Reinforce).Id;
        readonly int[] common = { Data.Find(Data.Sos).Id, Data.Find(Data.Resupply).Id };
        readonly Dictionary<long, Img> tpl = new Dictionary<long, Img>();
        readonly Dictionary<int, Tuple<Img, Slot>> last = new Dictionary<int, Tuple<Img, Slot>>();
        Img seen, cardHalf, anchorTemplate, anchorRegion;
        int anchorX, anchorY;
        float anchorScore;
        public readonly List<Slot> Rows = new List<Slot>(); // 測試用：上次讀選單每一列的分數
        public bool Soft;       // 遊戲視窗很小，圖示是放大來的，本來就比較糊
        public int Hide = -1;   // 測試用：假裝名單裡沒有這一個
        public double HudScale; // 任務選單的介面縮放，0 代表還不知道

        static int R(double v) => (int)Math.Round(v);

        // ---------- 樣板 ----------
        /// <summary>第 i 個圖示縮成 size、去掉外圈 band。kind：0 原色、1 相似度用、2 相似度用（一半大小）、3 相似度用（四分之一）。</summary>
        Img whole, cut, halved; // 做樣板的中間圖，重複用同一塊
        Img Tpl(int i, int size, int band, int kind, Img original = null)
        {
            long key = ((long)kind << 40) | ((long)band << 30) | ((long)size << 12) | (long)i;
            if (tpl.TryGetValue(key, out var t)) return t;
            if (tpl.Count > 1500) tpl.Clear();
            if (!tpl.TryGetValue(key & ((1L << 40)-1), out var plain))
            {
                plain = (original ?? Data.Load(i)).Area(size, size, kind == 0 && band == 0 ? null : whole);
                if (kind != 0 || band != 0) whole = plain;
                if (band > 0) plain = plain.Crop(band, band, size - band, size - band, kind == 0 ? null : cut);
                if (kind != 0 && band > 0) cut = plain;
            }
            if (kind < 2) return tpl[key] = kind == 0 ? plain : plain.Normal();
            // 兩種縮小的一起做，原圖只縮一次。
            var half = halved = plain.Half(halved);
            long other = key ^ (1L << 40);
            if (kind == 2 && size >= 40 && !tpl.ContainsKey(other)) tpl[other] = half.Half().Normal();
            return tpl[key] = kind == 2 ? half.Normal() : half.Half().Normal();
        }

        /// <summary>先把這個畫面高度會用到的樣板做好，選戰備時就不用等。</summary>
        public void Prepare(int h)
        {
            // 同張原圖只解碼一次，再做兩種尺寸。只保留搜尋用的縮小樣板。
            int taskSize = R(Mis[2] * h / RefH), ownSize = R(Own[2] * h / RefH);
            for (int i = 0; i < Data.Icons; i++)
            {
                var original = Data.Load(i);
                Tpl(i, taskSize, R(taskSize*Band), 2, original);
                Tpl(i, ownSize, R(ownSize*Band), 2, original);
            }
        }

        public void Forget()
        {
            ForgetMatch();
            tpl.Clear();
            whole = cut = halved = null;
            anchorTemplate = inner = coarseImage = quarter = leveled = cardHalf = null;
            offsetX = offsetY = 0;
        }

        public void ForgetMatch()
        {
            last.Clear(); lastStatus.Clear(); familiar.Clear(); text.Forget(); nativeText?.Forget(); Rows.Clear();
            seen = anchorRegion = null;
        }

        // ---------- 認一格 ----------
        /// <summary>粗選：全部圖示縮一半比一次，回傳最像的 4 個 {第幾個, 大約 x, 大約 y}。</summary>
        Img inner, coarseImage, quarter, leveled;
        float[] rough, ranked;
        readonly Img.Search search = new Img.Search();
        struct Candidate
        {
            public int Id, X, Y;
            public float Score;
        }
        readonly Candidate[] candidates = new Candidate[4];
        int Closest(Img win, int size, int band)
        {
            var a = coarseImage = win.Half(coarseImage);
            // 再縮一半先比一輪，只留最像的 30 個細比，不用每次都跟整本圖鑑細比。
            quarter = a.Half(quarter);
            if (rough == null) { rough = new float[Data.Icons]; ranked = new float[Data.Icons]; }
            bool pick = size >= 40;
            for (int i = 0, first = 1; pick && i < Data.Icons; i++)
            {
                Tpl(i, size, band, 2);
                var t = Tpl(i, size, band, 3);
                if (quarter.W < t.W || quarter.H < t.H) { pick = false; break; }
                if (first == 1) { first = 0; search.Prepare(quarter, t.W, t.H); }
                ranked[i] = rough[i] = i == Hide ? -2 : search.Best(t, out _, out _);
            }
            float cut = -9;
            if (pick) { Array.Sort(ranked); cut = ranked[Data.Icons-30]; }
            // 只保留四名，平手照圖鑑順序，與穩定排序後取前四名一致。
            int count=0;
            for (int i = 0; i < Data.Icons; i++)
            {
                if (i == Hide || pick && rough[i] < cut) continue;
                var t = Tpl(i, size, band, 2);
                if (a.W < t.W || a.H < t.H) return 0;
                if (count == 0) search.Prepare(a, t.W, t.H);
                float v = search.Best(t, out int x, out int y);
                int rank=count;
                while (rank>0 && v>candidates[rank-1].Score) rank--;
                if (rank==candidates.Length) continue;
                if (count<candidates.Length) count++;
                for (int j=count-1; j>rank; j--) candidates[j]=candidates[j-1];
                candidates[rank]=new Candidate { Id=i, X=x*2, Y=y*2, Score=v };
            }
            return count;
        }

        Slot Identify(Img cell, int size, float floor, float min, float sure = Sure, float margin = Margin, float oddMax = 999)
        {
            int band = R(size * Band), side = size - 2 * band;
            var win = inner = cell.Crop(band, band, cell.W - band, cell.H - band, inner);
            if (win.W < side || win.H < side) return default(Slot);
            int count=Closest(win,size,band), id=-1;
            float a=float.NegativeInfinity, b=float.NegativeInfinity;
            for(int i=0; i<count; i++) // 只在各自大約位置的前後 2 點細比
            {
                var c=candidates[i];
                int x=Math.Max(0,Math.Min(c.X,win.W-side)-2), y=Math.Max(0,Math.Min(c.Y,win.H-side)-2);
                float score=win.Best(Tpl(c.Id,size,band,1),x,y,x+4,y+4,out _,out _);
                // 形狀一樣的那個不算第二名，要靠下面比顏色分
                bool twin=id>=0 && Data.All[id].Alike.Contains(c.Id);
                if (score>a) { if (!twin) b=a; a=score; id=c.Id; }
                else if (score>b && !twin) b=score;
            }
            if (count<2 || a<floor || id<0) return default(Slot);
            if (Data.All[id].Alike.Length > 0) // 形狀一樣的（軌道精準攻擊是紅的，SEAF大炮是黃的），再細比一次。相似度有算顏色，又不受畫面亮度影響
            {
                float best=win.Best(Tpl(id,size,band,1),out _,out _);
                foreach (int j in Data.All[id].Alike)
                {
                    float score=win.Best(Tpl(j,size,band,1),out _,out _);
                    if (score>best) { best=score; id=j; }
                }
            }
            float odd = oddMax < 999 ? new[] { size, size - 1, size + 1 }.Min(z => Oddest(win, id, z, band)) : 0; // 縮放後可能差半個點，大小都試
            return new Slot { State = a >= min && (a >= sure || a - b >= margin) && odd < (a - b >= Alone && oddMax == OwnOdd ? AloneOdd : oddMax) ? Seen.Known : Seen.Unknown, Id = id, Score = a, Odd = odd };
        }

        // 最鮮豔的一成像素有多鮮豔，以及偏紅還是偏黃（0 是紅，1 是黃）。
        readonly List<Tuple<float,float>> vivid = new List<Tuple<float,float>>();
        void Tint(Img a, int edge, out double chroma, out double hue)
        {
            vivid.Clear();
            for (int y=edge; y<a.H-edge; y++)
                for (int x=edge; x<a.W-edge; x++)
                {
                    int n=(y*a.W+x)*3;
                    float red=a.P[n], green=a.P[n+1], blue=a.P[n+2];
                    vivid.Add(Tuple.Create(Math.Max(red,Math.Max(green,blue))-Math.Min(red,Math.Min(green,blue)),green-blue));
                }
            vivid.Sort((p,q)=>q.Item1.CompareTo(p.Item1));
            int count=Math.Max(1,vivid.Count/10);
            chroma=hue=0;
            for (int i=0; i<count; i++) { chroma+=vivid[i].Item1/count; hue+=vivid[i].Item2/count; }
            hue/=Math.Max(1,chroma);
        }

        // 冷卻遮罩剛蓋滿時整個圖案變灰，軌道精準攻擊和 SEAF大炮 就只剩一樣的形狀。
        // 有顏色時直接看紅或黃，沒有顏色就標成分不出來，由配裝決定是哪一個。
        void Color(ref Slot hit, Img cell, int size)
        {
            if (hit.State!=Seen.Known || Data.All[hit.Id].Alike.Length==0 || Data.All[hit.Id].Twin) return;
            Tint(Tpl(hit.Id,size,R(size*Band),0),0,out _,out double own);
            double other=own;
            int pair=-1;
            foreach (int j in Data.All[hit.Id].Alike)
            {
                Tint(Tpl(j,size,R(size*Band),0),0,out _,out double tone);
                if (Math.Abs(tone-own)>.3) { pair=j; other=tone; }
            }
            if (pair<0) return;
            Tint(cell,(cell.W-size)/2+R(size*Band),out double chroma,out double hue);
            hit.Vague=chroma<60;
            if (!hit.Vague && Math.Abs(hue-other)<Math.Abs(hue-own)) hit.Id=pair;
        }

        /// <summary>
        /// 切成 6×6 小塊，看最不像的那一塊比一般的多差多少。同款不同型的戰備（例如重機槍和麥西極槍）整體很像，
        /// 只差一小塊，只看整體分數會認成同一個。亮度和色調整體不同沒關係，會先對齊。
        /// </summary>
        float Oddest(Img win, int id, int size, int band)
        {
            const int G = 6;
            var t = Tpl(id, size, band, 0);
            if (t.W > win.W || t.H > win.H) return 999;
            win.Best(Tpl(id, size, band, 1), out int x, out int y);
            var p = win.Crop(x, y, x + t.W, y + t.H);
            int n = t.W * t.H;
            double[] mt = new double[3], mp = new double[3];
            for (int i = 0; i < t.P.Length; i++) { mt[i % 3] += t.P[i] / n; mp[i % 3] += p.P[i] / n; }
            double up = 0, down = 0;
            for (int i = 0; i < t.P.Length; i++) { double a = t.P[i] - mt[i % 3]; up += a * (p.P[i] - mp[i % 3]); down += a * a; }
            double gain = Math.Max(up / down, 0.05);
            var sum = new double[G * G];
            var cnt = new int[G * G];
            for (int v = 0; v < t.H; v++)
                for (int u = 0; u < t.W; u++)
                {
                    int k = v * G / t.H * G + u * G / t.W, i = (v * t.W + u) * 3;
                    for (int c = 0; c < 3; c++) sum[k] += Math.Abs(p.P[i + c] - mp[c] - gain * (t.P[i + c] - mt[c]));
                    cnt[k] += 3;
                }
            var r = sum.Select((s, k) => s / cnt[k] / gain).OrderBy(s => s).ToArray();
            return (float)(r[G * G - 1] - r[G * G / 2]);
        }

        // ---------- 選戰備畫面 ----------
        public static Box AnchorBox(int h)
        {
            double f = h / RefH;
            return new Box((Mis[0] - 8) * f, (Mis[1] - 8) * f, (Mis[0] + Mis[2] + 8) * f, (Mis[1] + Mis[2] + 8) * f);
        }

        public static Box CardBox(int h) { double f = h / RefH; return new Box(70 * f, 1029 * f, 740 * f, 1225 * f); }

        /// <summary>快速檢查：選戰備卡片的第一格是不是「增援」。a 是 AnchorBox 那一塊。</summary>
        public bool CardOpen(Img a, int h)
        {
            if (seen != null && seen.Same(a)) return true;
            int size = R(Mis[2] * h / RefH), band = R(size * Band);
            cardHalf = a.Half(cardHalf);
            if (cardHalf.Best(Tpl(anchor, size, band, 2), out int x, out int y) < 0.5f) return false;
            bool ok = a.Best(Tpl(anchor, size, band, 1), 2 * x - 3, 2 * y - 3, 2 * x + 3, 2 * y + 3, out _, out _) >= Sure - 0.1f;
            seen = ok ? a.Crop(0, 0, a.W, a.H, seen) : null; // 大塊的截圖下次會被蓋掉，所以存一份複製
            return ok;
        }

        /// <summary>自己的卡片。a 的左上角在畫面的 (ox,oy)。沒有卡片時回傳 null。</summary>
        public Card ReadCard(Img a, int ox, int oy, int h)
        {
            double f = h / RefH;
            Slot At(double[] p, int k, int who)
            {
                int size = R(p[2] * f), pad = Math.Max(2, R(4 * f));
                int x0 = R((p[0] + p[3] * k) * f) - ox - pad, y0 = R(p[1] * f) - oy - pad;
                int width = size + 2*pad;
                if (last.TryGetValue(who, out var was) && a.SameRegion(was.Item1,x0,y0,width,width)) return was.Item2;
                var win = a.Crop(x0, y0, x0 + width, y0 + width, was?.Item1);
                if (win.P.Length == 0) return default(Slot);
                var r = Identify(win, size, EmptyMax, CardMin, Sure, Clear, who >= 100 ? OwnOdd : Soft ? 62 : MisOdd);
                last[who] = Tuple.Create(win, r);
                return r;
            }
            var first = At(Mis, 0, 0);
            if (first.State != Seen.Known || first.Id != anchor) return null; // 這一列第一個一定是「增援」
            var card = new Card();
            for (int k = 0; k < 4; k++)
            {
                var s = At(Own, k, 100 + k);
                if (s.State == Seen.Known && Data.All[s.Id].Mission) s.State = Seen.Unknown; // 任務道具不能自己選
                card.Mine[k] = s;
            }
            for (int k = 1; k < 8; k++)
            {
                var s = At(Mis, k, k);
                if (s.State == Seen.Empty) { if (k < 3) continue; break; }
                var it = Data.All[s.Id];
                if (s.State == Seen.Unknown) card.Unsure.Add(Card.Murky);
                else if (it.Twin) card.Unsure.Add(string.Join("或", new[] { it.Name }.Concat(it.Alike.Where(j => Data.All[j].Twin).Select(j => Data.All[j].Name)).OrderBy(n => n, StringComparer.Ordinal)));
                else if (s.Id != anchor) card.Mission.Add(s.Id);
            }
            return card;
        }

        // ---------- 任務中的選單 ----------
        double offsetX, offsetY;
        Img coarseAnchor, coarseHalf, halfTemplate;
        public Box MenuBox(int h, bool full)
        {
            double f = h / RefH, s = HudScale;
            double x = RowX*s+offsetX, y = RowY*s+offsetY;
            if (full) return new Box(0, 0, (x+(RowSize+20)*s+14)*f, h);
            return s > 0 ? new Box(Math.Max(0, x - 16) * f, Math.Max(0, y - 16) * f, (x + RowSize*s + 18) * f, (y + RowSize*s + 18) * f)
                         : new Box(0, 0, 290 * f, 360 * f);
        }

        const float CoarseMin = .5f;
        /// <summary>縮一半的定位區裡，(x,y) 附近以外還有沒有像增援的地方。</summary>
        bool Elsewhere(int x, int y)
        {
            int w = coarseHalf.W-halfTemplate.W, h = coarseHalf.H-halfTemplate.H, near = 3;
            bool Any(int x0, int y0, int x1, int y1) =>
                x0 <= x1 && y0 <= y1 && coarseHalf.Best(halfTemplate,x0,y0,x1,y1,out _,out _) >= CoarseMin;
            return Any(0,0,w,y-near-1) || Any(0,y+near+1,w,h)
                || Any(0,Math.Max(0,y-near),x-near-1,Math.Min(h,y+near)) || Any(x+near+1,Math.Max(0,y-near),w,Math.Min(h,y+near));
        }

        float AnchorAt(Img a, double s, double f, int ox, int oy, out int bx, out int by, bool coarse = false)
        {
            // coarse：a 已經縮一半，拿來粗找
            int size = R(RowSize * s * f), m = R(28 * f), cut = R(size * 0.55); // 右下角會被次數蓋住，只看上半部
            int x0 = Math.Max(0, R((RowX*s + offsetX - 14)*f) - ox), y0 = Math.Max(0, R((RowY*s + offsetY - 14)*f) - oy);
            if (coarse)
            {
                var t = Tpl(anchor, size, 0, 0).Crop(0, 0, size, cut);
                return a.Best(t.Half().Normal(), x0 / 2, y0 / 2, (x0 + m) / 2, (y0 + m) / 2, out bx, out by);
            }
            if (anchorTemplate == null || anchorTemplate.W != size)
            {
                anchorTemplate = Tpl(anchor,size,0,0).Crop(0,0,size,cut).Normal();
                anchorRegion = halfTemplate = null;
            }
            // 小塊定位與完整畫面分別檢查。搜尋區有任何變化就重新找全域最佳位置。
            a.Need(x0, y0, x0+m+size, y0+m+cut);
            if (s != HudScale || x0+m+size > a.W || y0+m+cut > a.H)
                return a.Best(anchorTemplate,x0,y0,x0+m,y0+m,out bx,out by);
            if (a.SameRegion(anchorRegion,x0,y0,m+size,m+cut,true))
            {
                bx=anchorX+x0; by=anchorY+y0;
                return anchorScore;
            }
            // 大部分時候選單沒開。縮一半先看，完全不像就不用細找。
            coarseAnchor = a.Crop(x0,y0,x0+m+size,y0+m+cut,coarseAnchor);
            coarseHalf = coarseAnchor.Half(coarseHalf);
            if (halfTemplate == null) halfTemplate = Tpl(anchor,size,0,0).Crop(0,0,size,cut).Half().Normal();
            // 通常還在上次的位置。它比旁邊 8 個都像，別處也沒有像的，就不用整片重找。
            if (anchorRegion != null && anchorScore >= AnchorMin)
            {
                float near = a.Best(anchorTemplate,x0+anchorX-1,y0+anchorY-1,x0+anchorX+1,y0+anchorY+1,out bx,out by);
                if (near >= AnchorMin && bx == x0+anchorX && by == y0+anchorY && !Elsewhere(anchorX/2,anchorY/2)) return near;
            }
            if (coarseHalf.Best(halfTemplate,out _,out _) < CoarseMin)
            {
                bx = x0; by = y0; anchorRegion = null;
                return anchorScore = 0;
            }
            anchorScore = a.Best(anchorTemplate,x0,y0,x0+m,y0+m,out bx,out by);
            anchorX=bx-x0; anchorY=by-y0;
            anchorRegion=a.Crop(x0,y0,x0+m+size,y0+m+cut,anchorRegion);
            return anchorScore;
        }

        /// <summary>找選單最上面的「增援」，順便量介面縮放。找不到回傳 false。</summary>
        public bool FindMenu(Img a, int ox, int oy, int h, bool scan, out int x, out int y)
        {
            double f = h / RefH;
            x = y = 0;
            if (HudScale > 0 && AnchorAt(a, HudScale, f, ox, oy, out x, out y) >= AnchorMin) return true;
            if (!scan) return false;
            offsetX = offsetY = 0;
            var half = a.Half();
            var tries = new List<Tuple<float, double>>(); // 先用一半大小粗找，再細比最像的幾個
            for (int i = 0; i <= 60; i++)
            {
                double s = 0.5 + i * 0.025;
                tries.Add(Tuple.Create(AnchorAt(half, s, f, ox, oy, out _, out _, true), s));
            }
            float best = 0;
            double scale = 0;
            foreach (var t in tries.OrderByDescending(v => v.Item1).Take(6).Where(v => v.Item1 > 0.5f))
            {
                float v = AnchorAt(a, t.Item2, f, ox, oy, out int px, out int py);
                if (v > best) { best = v; scale = t.Item2; x = px; y = py; }
            }
            if (best < AnchorMin && ox == 0 && oy == 0)
            {
                // 畫面安全區較窄時，增援會貼近左緣。先在縮圖找位置，再用原圖核對。
                var small = half.Half();
                for (int i = 0; i <= 60; i++)
                {
                    double s = 0.5 + i*0.025;
                    int side = R(RowSize*s*f);
                    var part = Tpl(anchor,side,0,0).Crop(0,0,side,R(side*0.55));
                    float similarity = small.Best(part.Half().Half().Normal(), 1, R(30*s*f/4),
                        R(110*s*f/4), R(150*s*f/4), out int cx, out int cy);
                    if (similarity < 0.55f) continue;
                    float v = a.Best(part.Normal(), 4*cx-4, 4*cy-4, 4*cx+4, 4*cy+4, out int px, out int py);
                    if (v > best) { best=v; scale=s; x=px; y=py; }
                }
                if (best >= AnchorMin) { offsetX=x/f-RowX*scale; offsetY=y/f-RowY*scale; }
            }
            if (best < AnchorMin) return false;
            HudScale = scale;
            return true;
        }

        /// <summary>選單由上到下的內容，看不準的列是 -1。選單沒開時回傳 null。</summary>
        public List<int> ReadMenu(Img a, int ox, int oy, int h)
        {
            if (!FindMenu(a, ox, oy, h, false, out int x, out int y)) return null;
            double f = h / RefH, s = HudScale;
            int size = R(RowSize * s * f), pad = Math.Max(2, R(3 * f));
            double lo = Pitch0 * s * f, hi = Pitch1 * s * f;
            var rows = new List<int>();
            int vague = -1;
            Rows.Clear();
            for (int n = 0; n < 16; n++)
            {
                int top = R(y + lo);
                var win = a.Crop(x - pad, top, x + size + pad, R(y + hi) + size);
                if (win.H < size) break;
                if (n == 0 && common.Max(i => win.Best(Tpl(i, size, 0, 1), out _, out _)) < RowMin) return null; // 選單沒開
                float best = -1;
                int by = 0;
                int count=Closest(win,size,0);
                for (int i=0;i<count;i++)
                {
                    var c=candidates[i];
                    float v=win.Best(Tpl(c.Id,size,0,1),c.X-3,c.Y-3,c.X+3,c.Y+3,out _,out int py);
                    if (v > best) { best = v; by = py; }
                }
                if (best < RowMin) break;
                y = top + by;
                var cell = a.Crop(x - pad, y - pad, x + size + pad, y + size + pad);
                var r = Identify(cell, size, RowFloor, RowFloor, Sure, Margin, 998);
                Color(ref r, cell, size);
                if (r.State == Seen.Known && r.Vague) vague = rows.Count;
                Rows.Add(r);
                rows.Add(r.State == Seen.Known ? r.Id : -1);
            }
            // 自己選的 4 個一定排在最後。褪色又分不出來時，下面不到 4 列就是自己選的那一個，否則是任務給的。
            if (vague >= 0)
            {
                bool own = rows.Count-vague <= 4;
                if (Data.All[rows[vague]].Mission == own)
                    foreach (int j in Data.All[rows[vague]].Alike) if (Data.All[j].Mission != own) { rows[vague] = j; break; }
            }
            return rows.Any(i => common.Contains(i)) ? rows : null;
        }
    }
}
