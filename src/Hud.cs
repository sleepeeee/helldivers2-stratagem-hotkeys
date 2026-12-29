using System;
using System.Collections.Generic;

namespace HD2Hotkeys
{
    public sealed partial class Recog
    {
        readonly HudText text = new HudText();
        HudText nativeText;
        readonly Dictionary<int, Tuple<Img, Slot, bool>> lastStatus = new Dictionary<int, Tuple<Img, Slot, bool>>();

        public Box StatusBox(int h)
        {
            double k = h / RefH * HudScale;
            return new Box(0, 0, (RowX + RowSize*5.9 + 16)*k + offsetX*h/RefH,
                Math.Min(h, (RowY + RowSize*14.8)*k + offsetY*h/RefH));
        }

        // 量外框水平邊緣。收起選單後可能只剩最上面的增援和中間一列，不假定戰備連在一起。
        static int Edge(Img a, int x, int y, int s, int points=8)
        {
            int line = (a.W*y+x)*3;
            int lo = 255, hi = 0;
            for (int k = 1; k <= points; k++)
            {
                int n = line + (s*k/10)*3;
                int v = (int)(a.P[n]+a.P[n+1]+a.P[n+2])/3;
                lo = Math.Min(lo, v);
                hi = Math.Max(hi, v);
                if (lo < 65 || hi-lo >= 48) return 0; // 大部分的列第一兩點就不是外框
            }
            return lo;
        }

        static double Frame(Img a, int x, int y, int s)
        {
            int inset = Math.Max(1, R(s*0.025));
            int top = Math.Max(Edge(a,x,y+inset,s),Edge(a,x,y,s));
            if (top == 0) return 0;
            int bottom = Math.Max(Edge(a,x,y+s-1-inset,s),Edge(a,x,y+s-1,s));
            // 次數角標可能蓋住右下角。上邊仍需完整，下邊另外檢查不含角標的七點。
            if (bottom == 0) bottom = Math.Max(Edge(a,x,y+s-1-inset,s,7),Edge(a,x,y+s-1,s,7));
            if (bottom == 0) return 0;
            // 外框和框旁應該有明暗或顏色差，排除天空或背景中的大色塊。
            double strength = 0;
            for (int j = 1; j < 10; j++)
            {
                int n = ((y+j*s/10)*a.W+x+inset)*3;
                for (int c = 0; c < 3; c++) strength += Math.Abs(a.P[n+c] - a.P[n-3*(inset*2+1)+c]);
            }
            // 文字底板也可能是一片純色。外框本身的亮度用來將候選列對到框線。
            double contrast = strength/27;
            return contrast > 16 ? contrast + (top+bottom)*0.22 : 0;
        }

        // 半亮的冷卻遮罩會橫過圖案。消掉各橫列的底色差再辨識，避免把亮暗交界當作圖案。
        static void Level(Img cell)
        {
            int w = cell.W, inner = R(w*0.19);
            for (int y = 0; y < cell.H; y++)
                for (int c = 0; c < 3; c++)
                {
                    int start = y*w*3+c;
                    float low = 255, high = 0;
                    for (int x = inner; x < w-inner; x++)
                    {
                        float v = cell.P[start+x*3];
                        low = Math.Min(low,v);
                        high = Math.Max(high,v);
                    }
                    float gain = 150/Math.Max(64, high-low);
                    for (int x = 0; x < w; x++) cell.P[start+x*3] = (cell.P[start+x*3]-low)*gain;
                }
        }

        // 小視窗先用放大的圖認圖示。分秒筆畫可能在放大時黏在一起，回看同一幀的原始字帶。
        CooldownReading ReadLine(Img image, Img native, int x, int y, int size, int id, int row)
        {
            var value = text.Read(image,x,y,size,id,row);
            if (native==null || value.Seconds>=0 || value.Phase!=CooldownPhase.Unknown &&
                value.Phase!=CooldownPhase.Cooling && value.Phase!=CooldownPhase.Inbound) return value;
            if (nativeText==null) nativeText=new HudText();
            double sx=(double)native.W/image.W, sy=(double)native.H/image.H;
            var raw=nativeText.Read(native,R(x*sx),R(y*sy),R(size*sy),id,row);
            if (raw.Phase==CooldownPhase.Busy) return raw;
            if (raw.Seconds<0 || value.Phase!=CooldownPhase.Unknown && raw.Phase!=value.Phase) return value;
            return raw;
        }

        readonly List<int> found = new List<int>();
        double[] frames = new double[0];
        void FindRows(Img a, int x, int y, int size)
        {
            found.Clear();
            int first = y+size, last = a.H-size, count = last-first+1;
            if (count <= 0) return;
            if (frames.Length < count) frames = new double[count];
            for (int j = 0; j < count; j++) frames[j] = Frame(a, x, first+j, size);
            int gap = R(size*.95);
            while (found.Count < 15)
            {
                int at = 0;
                for (int j = 1; j < count; j++) if (frames[j] > frames[at]) at = j;
                if (frames[at] <= 17) break;
                found.Add(first+at);
                for (int j = Math.Max(0,at-gap); j < Math.Min(count,at+gap); j++) frames[j] = 0;
            }
            found.Sort();
            // 軌道彩紙秀這類圖示的外框是虛線，量不到整條邊。上下兩列都在、中間剛好空一列時，那一列也讀。
            for (int n = found.Count-1; n >= 0 && found.Count < 15; n--)
            {
                int above = n == 0 ? y : found[n-1], span = found[n]-above;
                if (span > size*2.2 && span < size*2.45) found.Insert(n, above+span/2);
            }
        }

        // 選單開關時同一個戰備會換到別列，冷卻時也在幾種明暗之間來回。這一場認過的樣子都留著，一樣的不用重認。
        readonly List<Tuple<Img, Slot, bool>> familiar = new List<Tuple<Img, Slot, bool>>();
        Tuple<Img, Slot, bool> Familiar(Img a, int x, int y, int side, int band, bool gray)
        {
            for (int i = familiar.Count-1; i >= 0; i--)
                if (familiar[i].Item3 == gray && familiar[i].Item1.W == side && a.Resembles(familiar[i].Item1,x,y,band)) return familiar[i];
            for (int i = familiar.Count-1; i >= 0; i--)
                if (familiar[i].Item3 == gray && familiar[i].Item1.W == side && Data.All[familiar[i].Item2.Id].Alike.Length==0 && a.Swept(familiar[i].Item1,x,y,band)) return familiar[i];
            return null;
        }

        /// <summary>輸入左上角區域。錨點使用該區域內的座標，不含螢幕偏移。只回傳看得懂的狀態。</summary>
        public List<CooldownReading> ReadCooldowns(Img a, int x, int y, int h, Img native = null)
        {
            int size = R(RowSize * HudScale * h/RefH);
            var result = new List<CooldownReading>();
            if (native!=null)
            {
                double sx=(double)native.W/a.W, sy=(double)native.H/a.H;
                int side=R(size*sy);
                if (sx<=0 || sx>=1 || sy<=0 || sy>=1 || side<18 || side>=35) native=null;
                else
                {
                    // 放大圖中的一兩點定位誤差就會改變樣板尺寸，先對齊來源像素。
                    x=R(R(x*sx)/sx);
                    y=R(R(y*sy)/sy);
                    size=R(side/sy);
                }
            }
            if (size < 18 || x < size*0.06+2 || y < 0 || x+size*3 >= a.W || y+size > a.H) return result;
            a.Need(0, y-3, a.W, y+size+3);
            var first = ReadLine(a,native,x,y,size,anchor,0);
            if (first.Phase != CooldownPhase.Unknown) result.Add(first);
            int pad = Math.Max(2, R(3*h/RefH));
            // 每列高度會隨名稱長短改變，收起選單時中間也會空好幾列。照固定間距找會越往下偏越多，
            // 所以整欄都找外框，由最清楚的開始留，重疊的不要。
            a.Need(x-size/10-4, y, x+size+4, a.H);
            FindRows(a, x, y, size);
            for (int n = 0; n < found.Count; n++)
            {
                int at = found[n], row = n+1;
                a.Need(0, at-size/4, a.W, at+size+size/4);
                var value = ReadLine(a,native,x,at,size,-1,row);
                if (value.Phase == CooldownPhase.Unknown) continue;
                // 圖示獨立於秒數。先直接比對來源範圍，改變時才複製和重認。
                Slot hit;
                bool gray=value.Phase==CooldownPhase.Unavailable;
                if (lastStatus.TryGetValue(row,out var prior) && prior.Item3==gray &&
                    (a.SameRegion(prior.Item1,x-pad,at-pad,size+2*pad,size+2*pad) ||
                    prior.Item2.State==Seen.Known && (a.Resembles(prior.Item1,x-pad,at-pad,pad+R(size*Band)) ||
                    Data.All[prior.Item2.Id].Alike.Length==0 && a.Swept(prior.Item1,x-pad,at-pad,pad+R(size*Band))))) hit = prior.Item2;
                else if (Familiar(a,x-pad,at-pad,size+2*pad,pad+R(size*Band),gray) is Tuple<Img, Slot, bool> old)
                {
                    lastStatus[row] = old;
                    hit = old.Item2;
                }
                else
                {
                    var cell = a.Crop(x-pad, at-pad, x+size+pad, at+size+pad);
                    hit = Identify(cell, size, RowFloor, 0.46f);
                    if (hit.State != Seen.Known)
                    {
                        var plain = leveled = cell.Crop(0,0,cell.W,cell.H,leveled);
                        Level(plain);
                        var normalized = Identify(plain, size, RowFloor, 0.58f);
                        // 低對比圖示可能落在半個像素之間。原圖和調亮後都提名同一圖示，
                        // 再以相鄰尺寸獨立確認，門檻不變。只用於灰色圖示，不能讓戰備誤亮。
                        if (gray && hit.State==Seen.Unknown &&
                            normalized.State==Seen.Unknown && hit.Id==normalized.Id)
                        {
                            for (int delta=-1; delta<=1; delta+=2)
                            {
                                var alt=Identify(cell,size+delta,RowFloor,0.46f);
                                if (alt.State!=Seen.Known) alt=Identify(plain,size+delta,RowFloor,0.58f);
                                if (alt.State==Seen.Known)
                                {
                                    if (alt.Id==hit.Id) normalized=alt;
                                    break;
                                }
                            }
                        }
                        hit = normalized;
                    }
                    Color(ref hit, cell, size);
                    lastStatus[row] = Tuple.Create(cell,hit,gray);
                    if (hit.State == Seen.Known)
                    {
                        if (familiar.Count == 48) familiar.RemoveAt(0);
                        familiar.Add(lastStatus[row]);
                    }
                }
                if (hit.State != Seen.Known || Data.All[hit.Id].Twin) continue;
                value.Icon = hit.Id;
                value.Vague = hit.Vague;
                result.Add(value);
            }
            return result;
        }
    }
}
