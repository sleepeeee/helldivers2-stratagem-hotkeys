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
            }
            return lo >= 65 && hi-lo < 48 ? lo : 0;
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
            var first = ReadLine(a,native,x,y,size,anchor,0);
            if (first.Phase != CooldownPhase.Unknown) result.Add(first);
            int pad = Math.Max(2, R(3*h/RefH));
            // 每列可能稍微上下移動，先找外框再比對內部圖案，不能照選裝格子的順序猜。
            for (int row = 1; row < 16; row++)
            {
                int middle = y+R(size*1.216*row);
                int lower = middle-R(size*0.37), upper = Math.Min(a.H-size, middle+R(size*0.37));
                if (lower > upper) break;
                int at = 0;
                double best = 17;
                for (int j = lower; j <= upper; j++)
                {
                    double score = Frame(a, x, j, size) - Math.Abs(middle-j)*0.05;
                    if (score > best) { best = score; at = j; }
                }
                if (at == 0) continue;
                var value = ReadLine(a,native,x,at,size,-1,row);
                if (value.Phase == CooldownPhase.Unknown) continue;
                // 圖示獨立於秒數。先直接比對來源範圍，改變時才複製和重認。
                Slot hit;
                bool gray=value.Phase==CooldownPhase.Unavailable;
                if (lastStatus.TryGetValue(row,out var prior) && prior.Item3==gray &&
                    a.SameRegion(prior.Item1,x-pad,at-pad,size+2*pad,size+2*pad)) hit = prior.Item2;
                else
                {
                    var cell = a.Crop(x-pad, at-pad, x+size+pad, at+size+pad, prior?.Item1);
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
                    lastStatus[row] = Tuple.Create(cell,hit,gray);
                }
                if (hit.State != Seen.Known || Data.All[hit.Id].Twin) continue;
                value.Icon = hit.Id;
                result.Add(value);
            }
            return result;
        }
    }
}
