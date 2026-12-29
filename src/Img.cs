using System;
using System.Numerics;

namespace HD2Hotkeys
{
    /// <summary>一張 RGB 小圖，每點 3 個 float（0~255）。</summary>
    public sealed class Img
    {
        public readonly int W, H;
        public readonly float[] P;
        public Img(int w, int h) { W = w; H = h; P = new float[w * h * 3]; }

        Img Output(Img reuse, int w, int h) =>
            reuse != null && reuse != this && reuse.W == w && reuse.H == h ? reuse : new Img(w,h);

        public Img Crop(int x0, int y0, int x1, int y1, Img reuse = null)
        {
            x0 = Math.Max(0, x0); y0 = Math.Max(0, y0); x1 = Math.Min(W, x1); y1 = Math.Min(H, y1);
            var r = Output(reuse, Math.Max(0, x1 - x0), Math.Max(0, y1 - y0));
            for (int y = 0; y < r.H; y++) Array.Copy(P, ((y + y0) * W + x0) * 3, r.P, y * r.W * 3, r.W * 3);
            return r;
        }

        // 只有兩次縮放中間的暫存可以覆寫。限制常駐容量，避免保留整張螢幕。
        [ThreadStatic] static float[] scaled;
        static float[] Temp(int length)
        {
            if (length > 256 * 256 * 3) return new float[length];
            if (scaled == null || scaled.Length < length) scaled = new float[length];
            else Array.Clear(scaled, 0, length);
            return scaled;
        }

        /// <summary>縮小：每個新點是它蓋到的舊點的加權平均（跟 OpenCV 的 INTER_AREA 同一個算法）。</summary>
        public Img Area(int dw, int dh, Img reuse = null)
        {
            var t = Temp(dw * H * 3);
            Weights(W, dw, (d, s, w) =>
            {
                for (int y = 0; y < H; y++)
                {
                    int a = (y * W + s) * 3, b = (y * dw + d) * 3;
                    t[b] += P[a] * w; t[b + 1] += P[a + 1] * w; t[b + 2] += P[a + 2] * w;
                }
            });
            var r = Output(reuse, dw, dh);
            if (r == reuse) Array.Clear(r.P, 0, r.P.Length);
            Weights(H, dh, (d, s, w) =>
            {
                int a = s * dw * 3, b = d * dw * 3;
                for (int i = 0; i < dw * 3; i++) r.P[b + i] += t[a + i] * w;
            });
            return r;
        }

        static void Weights(int src, int dst, Action<int, int, float> put)
        {
            double k = (double)src / dst;
            for (int d = 0; d < dst; d++)
            {
                double lo = d * k, hi = Math.Min(src, lo + k);
                for (int s = (int)lo; s < hi - 1e-9; s++)
                {
                    double w = (Math.Min(hi, s + 1) - Math.Max(lo, s)) / (hi - lo);
                    if (w > 1e-9) put(d, s, (float)w);
                }
            }
        }

        /// <summary>縮一半，每 2×2 點平均成一點。</summary>
        public Img Half(Img reuse = null)
        {
            int dw = (int)Math.Round(W * 0.5), dh = (int)Math.Round(H * 0.5);
            var r = Output(reuse, dw, dh);
            for (int y = 0; y < dh; y++)
                for (int x = 0; x < dw; x++)
                {
                    int x1 = Math.Min(2 * x + 1, W - 1), y1 = Math.Min(2 * y + 1, H - 1);
                    int a = (2 * y * W + 2 * x) * 3, b = (2 * y * W + x1) * 3, c = (y1 * W + 2 * x) * 3, e = (y1 * W + x1) * 3, o = (y * dw + x) * 3;
                    for (int k = 0; k < 3; k++) r.P[o + k] = (P[a + k] + P[b + k] + P[c + k] + P[e + k]) * 0.25f;
                }
            return r;
        }

        /// <summary>放大或縮小成任意大小（雙三次）。小視窗的截圖放大後再認圖用。</summary>
        public Img Cubic(int dw, int dh) => dw == W && dh == H ? this : new Scale(this,dw,dh).Apply(this);

        // 與截圖緩衝同壽命。下次呼叫會覆寫結果，不能拿這張圖本身做前後幀比較。
        Scale scale;
        internal Img CubicFrame(int dw, int dh)
        {
            if (dw == W && dh == H) return this;
            if (scale == null || scale.Result.W != dw || scale.Result.H != dh) scale = new Scale(this,dw,dh);
            return scale.Apply(this);
        }

        sealed class Scale
        {
            public readonly Img Result;
            readonly float[] temp;
            readonly float[][] wx, wy;
            readonly int[] sx, sy;
            public Scale(Img source, int w, int h)
            {
                Result = new Img(w,h);
                temp = new float[source.H*w*3];
                sx = new int[w]; sy = new int[h];
                wx = new float[w][]; wy = new float[h][];
                for (int x=0; x<w; x++) Kernel(source.W,w,x,out sx[x],out wx[x]);
                for (int y=0; y<h; y++) Kernel(source.H,h,y,out sy[y],out wy[y]);
            }

            public Img Apply(Img source)
            {
                int stride = Result.W*3;
                var pixels = source.P;
                // 逐列處理，讓相鄰輸出重用已讀進處理器的像素。每點均完整覆寫。
                for (int y=0; y<source.H; y++)
                    for (int x=0; x<Result.W; x++)
                    {
                        var weights = wx[x];
                        int a=(y*source.W+sx[x])*3, b=y*stride+x*3;
                        // 雙三次放大的內部點各用四個係數。展開後仍依原順序加總。
                        if (weights.Length==4)
                        {
                            float u=weights[0], v=weights[1], z=weights[2], w=weights[3];
                            temp[b]=pixels[a]*u+pixels[a+3]*v+pixels[a+6]*z+pixels[a+9]*w;
                            temp[b+1]=pixels[a+1]*u+pixels[a+4]*v+pixels[a+7]*z+pixels[a+10]*w;
                            temp[b+2]=pixels[a+2]*u+pixels[a+5]*v+pixels[a+8]*z+pixels[a+11]*w;
                            continue;
                        }
                        float red=0,green=0,blue=0;
                        for (int i=0; i<weights.Length; i++,a+=3)
                        {
                            red+=pixels[a]*weights[i];
                            green+=pixels[a+1]*weights[i];
                            blue+=pixels[a+2]*weights[i];
                        }
                        temp[b]=red; temp[b+1]=green; temp[b+2]=blue;
                    }
                var dest = Result.P;
                for (int y=0; y<Result.H; y++)
                {
                    var weights=wy[y];
                    int b=y*stride;
                    if (weights.Length==4)
                    {
                        int first=sy[y]*stride, second=first+stride, third=second+stride, fourth=third+stride;
                        float u=weights[0],v=weights[1],z=weights[2],w=weights[3];
                        for (int x=0; x<stride; x++)
                        {
                            float sum=temp[first+x]*u+temp[second+x]*v+temp[third+x]*z+temp[fourth+x]*w;
                            dest[b+x]=sum<0 ? 0 : sum>255 ? 255 : sum;
                        }
                        continue;
                    }
                    for (int i=0; i<weights.Length; i++)
                    {
                        int a=(sy[y]+i)*stride;
                        float w=weights[i];
                        if (i==0)
                            for (int x=0; x<stride; x++) dest[b+x]=temp[a+x]*w;
                        else
                            for (int x=0; x<stride; x++) dest[b+x]+=temp[a+x]*w;
                    }
                    for (int i=b; i<b+stride; i++) dest[i]=dest[i]<0 ? 0 : dest[i]>255 ? 255 : dest[i];
                }
                return Result;
            }
        }

        static void Kernel(int src, int dst, int d, out int s0, out float[] w)
        {
            double k = (double)src / dst, f = Math.Max(k, 1), c = (d + 0.5) * k;
            s0 = Math.Max(0, (int)(c - 2 * f + 0.5));
            int s1 = Math.Min(src, (int)(c + 2 * f + 0.5));
            w = new float[s1 - s0];
            double sum = 0;
            var q = new double[w.Length];
            for (int i = 0; i < q.Length; i++)
            {
                double x = Math.Abs((s0 + i + 0.5 - c) / f);
                q[i] = x < 1 ? (1.5 * x - 2.5) * x * x + 1 : x < 2 ? ((-0.5 * x + 2.5) * x - 4) * x + 2 : 0;
                sum += q[i];
            }
            for (int i = 0; i < q.Length; i++) w[i] = (float)(q[i] / sum);
        }

        /// <summary>兩張圖幾乎一樣（平均每點差不到 1.5）。</summary>
        public bool Same(Img o) => SameRegion(o,0,0,W,H);

        // 圖示沿用原本的容差。位置搜尋只有整個範圍逐點一致才能省略。
        public unsafe bool SameRegion(Img previous, int x, int y, int w, int h, bool exact = false)
        {
            if (previous == null || previous.W != w || previous.H != h ||
                x < 0 || y < 0 || w <= 0 || h <= 0 || x > W-w || y > H-h) return false;
            double sum = 0, limit = 1.5 * previous.P.Length;
            int width = w*3;
            fixed (float* pixels=P, last=previous.P)
                for (int j=0; j<h; j++)
                {
                    float* a=pixels+((j+y)*W+x)*3, b=last+j*width;
                    // 像素值為有限的 0~255。連續相同的資料略過，遇到差異仍照 float 數值比較。
                    int i=0;
                    for (; i<=width-2 && *(long*)(a+i)==*(long*)(b+i); i+=2) { }
                    if (exact)
                    {
                        for (; i<width; i++) if (a[i]!=b[i]) return false;
                    }
                    else
                    {
                        for (; i<width; i++) sum+=Math.Abs(a[i]-b[i]);
                        if (sum>=limit) return false;
                    }
                }
            return sum < limit;
        }

        /// <summary>這一塊跟之前認過的那一塊是不是同一個圖示：形狀幾乎一樣，顏色也沒變。只看外框裡面。</summary>
        public unsafe bool Resembles(Img o, int x, int y, int band)
        {
            if (o == null || x < 0 || y < 0 || x+o.W > W || y+o.H > H) return false;
            int n = (o.W-2*band)*(o.H-2*band);
            double ab = 0, aa = 0, bb = 0, away = 0;
            double* sa = stackalloc double[3], sb = stackalloc double[3];
            for (int c = 0; c < 3; c++) sa[c] = sb[c] = 0;
            fixed (float* pa = P, pb = o.P)
                for (int j = band; j < o.H-band; j++)
                {
                    float* p = pa+((y+j)*W+x+band)*3, q = pb+(j*o.W+band)*3;
                    float r0 = 0, r1 = 0, r2 = 0, r3 = 0;
                    for (int i = o.W-2*band; i > 0; i--, p += 3, q += 3)
                        for (int c = 0; c < 3; c++)
                        {
                            float u = p[c], v = q[c];
                            r0 += u*v; r1 += u*u; r2 += v*v; r3 += Math.Abs(u-v);
                            sa[c] += u; sb[c] += v;
                        }
                    ab += r0; aa += r1; bb += r2; away += r3;
                }
            for (int c = 0; c < 3; c++) { ab -= sa[c]*sb[c]/n; aa -= sa[c]*sa[c]/n; bb -= sb[c]*sb[c]/n; }
            return away < 12.0*3*n && aa > n*30.0 && bb > n*30.0 && ab*ab > .97*.97*aa*bb && ab > 0;
        }

        /// <summary>冷卻遮罩往下退時，圖案每一橫列各自變亮變暗，形狀不變。逐列對齊亮度再比，還是同一個圖示就不用重認。</summary>
        public unsafe bool Swept(Img o, int x, int y, int band) => o != null && Sweep(o,x,y,band) > .945;
        internal unsafe double Sweep(Img o, int x, int y, int band)
        {
            if (x < 0 || y < 0 || x+o.W > W || y+o.H > H) return 0;
            int n = o.W-2*band;
            double both = 0, all = 0;
            fixed (float* pa = P, pb = o.P)
                for (int j = band; j < o.H-band; j++)
                {
                    float* p = pa+((y+j)*W+x+band)*3, q = pb+(j*o.W+band)*3;
                    float a0 = 0, a1 = 0, a2 = 0, b0 = 0, b1 = 0, b2 = 0, ab = 0, aa = 0, bb = 0;
                    for (int i = 0; i < n; i++, p += 3, q += 3)
                    {
                        float r = p[0], g = p[1], b = p[2], u = q[0], v = q[1], w = q[2];
                        a0 += r; a1 += g; a2 += b; b0 += u; b1 += v; b2 += w;
                        ab += r*u+g*v+b*w; aa += r*r+g*g+b*b; bb += u*u+v*v+w*w;
                    }
                    ab -= (a0*b0+a1*b1+a2*b2)/n; aa -= (a0*a0+a1*a1+a2*a2)/n; bb -= (b0*b0+b1*b1+b2*b2)/n;
                    // 遮罩只會把整列壓暗到三成左右。一邊有圖案、另一邊空的，就是不同的圖示，照有圖案的那邊扣分。
                    double high = Math.Max(aa,bb), low = Math.Min(aa,bb);
                    if (high <= 0) continue;
                    both += ab; all += Math.Sqrt(high*Math.Max(low,high/8));
                }
            return all > n*n*30.0 ? both/all : 0;
        }

        /// <summary>截圖的原始資料先不轉換，要用到哪一塊才轉。整塊都轉要一兩毫秒，實際只看圖示那一欄和有戰備的幾列。</summary>
        internal IntPtr Raw;
        bool[] done;
        internal void Load(IntPtr raw)
        {
            Raw = raw;
            if (done == null) done = new bool[(W+Block-1)/Block*H]; else Array.Clear(done, 0, done.Length);
        }
        const int Block = 64;
        /// <summary>要讀這一塊之前先呼叫。不是截圖，或已經轉過的，什麼都不做。</summary>
        public unsafe void Need(int x0, int y0, int x1, int y1)
        {
            if (Raw == IntPtr.Zero) return;
            x0 = Math.Max(0, x0); y0 = Math.Max(0, y0); x1 = Math.Min(W, x1); y1 = Math.Min(H, y1);
            int wide = (W+Block-1)/Block;
            byte* from = (byte*)Raw;
            fixed (float* start = P)
                for (int y = y0; y < y1; y++)
                    for (int b = x0/Block; b*Block < x1; b++)
                    {
                        if (done[y*wide+b]) continue;
                        done[y*wide+b] = true;
                        int at = y*W+b*Block;
                        byte* s = from+at*4;
                        float* d = start+at*3;
                        for (int i = Math.Min(Block, W-b*Block); i > 0; i--, s += 4, d += 3) { d[0] = s[2]; d[1] = s[1]; d[2] = s[0]; }
                    }
        }

        /// <summary>每個顏色各自減掉平均，再把長度變成 1。兩張這樣的圖相乘就是相似度（-1~1）。</summary>
        public Img Normal()
        {
            var r = new Img(W, H);
            int n = W * H;
            double sq = 0;
            for (int c = 0; c < 3; c++)
            {
                double m = 0;
                for (int i = c; i < P.Length; i += 3) m += P[i];
                m /= n;
                for (int i = c; i < P.Length; i += 3) { r.P[i] = (float)(P[i] - m); sq += (double)r.P[i] * r.P[i]; }
            }
            float k = (float)(1 / Math.Max(Math.Sqrt(sq), 1e-3));
            for (int i = 0; i < r.P.Length; i++) r.P[i] *= k;
            return r;
        }

        /// <summary>樣板 t（要先 Normal）放在 (x,y) 時的相似度。</summary>
        public unsafe float At(Img t, int x, int y)
        {
            double dot = 0, r = 0, g = 0, b = 0, sq = 0;
            fixed (float* pp = P, tp = t.P)
                for (int j = 0; j < t.H; j++)
                {
                    float* a = pp + ((y + j) * W + x) * 3, q = tp + j * t.W * 3;
                    float d0 = 0, r0 = 0, g0 = 0, b0 = 0, s0 = 0;
                    for (int i = 0; i < t.W; i++, a += 3, q += 3)
                    {
                        float u = a[0], v = a[1], w = a[2];
                        d0 += u * q[0] + v * q[1] + w * q[2];
                        r0 += u; g0 += v; b0 += w;
                        s0 += u * u + v * v + w * w;
                    }
                    dot += d0; r += r0; g += g0; b += b0; sq += s0;
                }
            double n = t.W * t.H, e = sq - (r * r + g * g + b * b) / n;
            return e < 1 ? 0 : (float)(dot / Math.Sqrt(e));
        }

        /// <summary>在 [x0,x1]×[y0,y1] 裡找最像的位置。</summary>
        public float Best(Img t, int x0, int y0, int x1, int y1, out int bx, out int by)
        {
            x0 = Math.Max(0, x0); y0 = Math.Max(0, y0); x1 = Math.Min(W - t.W, x1); y1 = Math.Min(H - t.H, y1);
            if (x0 <= x1 && y0 < y1 && t.W > 0 && t.H > 0)
            {
                int count = (x1-x0+1)*(y1-y0+1);
                // 只保留數值緩衝，避免在辨識執行緒上留下整張截圖。
                if (count <= 16384)
                {
                    if (window == null || window.Length < count) window = new double[count];
                    Norms(t.W,t.H,x0,y0,x1,y1,window);
                    return Match(t,x0,y0,x1,y1,window,out bx,out by);
                }
            }
            // 單列沒有可重用的縱向重疊。超出小圖範圍時維持固定記憶體用量。
            float s = -1; bx = by = 0;
            for (int y = y0; y <= y1; y++)
                for (int x = x0; x <= x1; x++)
                {
                    float v = At(t, x, y);
                    if (v > s) { s = v; bx = x; by = y; }
                }
            return s;
        }

        public float Best(Img t, out int bx, out int by) => Best(t, 0, 0, W, H, out bx, out by);

        [ThreadStatic] static double[] sums;
        [ThreadStatic] static double[] window;

        // 每個候選位置的標準差。橫向、縱向都用滑動加總，視窗移一格只加一條、減一條。
        // 截圖是整數，縮一半後是 1/16 的倍數，用 double 加減沒有誤差。
        unsafe void Norms(int w, int h, int x0, int y0, int x1, int y1, double[] norms)
        {
            int wide = x1-x0+1, count = wide*4, rows = y1-y0+h;
            if (sums == null || sums.Length < count*(h+1)) sums = new double[count*(h+1)]; // 最後一段是目前整個視窗的合計，前面各段是最近 h 列
            double area = 1.0/(w*h);
            fixed (float* pixels = P)
            fixed (double* ring = sums, dest = norms)
            {
                double* total = ring+count*h;
                for (int k=0; k<count; k++) total[k]=0;
                for (int j=0; j<rows; j++)
                {
                    float* add = pixels+((y0+j)*W+x0)*3, drop = add;
                    double r=0, g=0, b=0, sq=0;
                    for (int i=0; i<w; i++, add+=3)
                    {
                        double u=add[0], v=add[1], z=add[2];
                        r+=u; g+=v; b+=z; sq+=u*u+v*v+z*z;
                    }
                    double* line = ring+count*(j%h);
                    bool full = j >= h;
                    for (int x=0, k=0; ; )
                    {
                        if (full) { total[k]+=r-line[k]; total[k+1]+=g-line[k+1]; total[k+2]+=b-line[k+2]; total[k+3]+=sq-line[k+3]; }
                        else { total[k]+=r; total[k+1]+=g; total[k+2]+=b; total[k+3]+=sq; }
                        line[k]=r; line[k+1]=g; line[k+2]=b; line[k+3]=sq;
                        if (++x == wide) break;
                        k+=4;
                        double u=add[0], v=add[1], z=add[2], n=drop[0], o=drop[1], q=drop[2];
                        r+=u-n; g+=v-o; b+=z-q; sq+=u*u+v*v+z*z-n*n-o*o-q*q;
                        add+=3; drop+=3;
                    }
                    if (j < h-1) continue;
                    double* to = dest+(j-h+1)*wide;
                    for (int x=0, k=0; x<wide; x++, k+=4)
                    {
                        double e = total[k+3]-(total[k]*total[k]+total[k+1]*total[k+1]+total[k+2]*total[k+2])*area;
                        to[x] = e<1 ? 0 : Math.Sqrt(e);
                    }
                }
            }
        }

        unsafe float Match(Img t, int x0, int y0, int x1, int y1, double[] norms, out int bx, out int by)
        {
            int k=0, width=t.W*3, quads=width&~7;
            float best=-1;
            bx=by=0;
            fixed (float* pixels=P, template=t.P)
                for (int y=y0; y<=y1; y++)
                    for (int x=x0; x<=x1; x++,k++)
                    {
                        double norm=norms[k], dot=0;
                        // 一次算 8 個數。
                        if (norm>0)
                        {
                            float* q=template;
                            for (int j=0; j<t.H; j++, q+=width)
                            {
                                float* p=pixels+((y+j)*W+x)*3;
                                Vector4 a=Vector4.Zero, b=Vector4.Zero;
                                int i=0;
                                for (; i<quads; i+=8)
                                {
                                    a+=*(Vector4*)(p+i)**(Vector4*)(q+i);
                                    b+=*(Vector4*)(p+i+4)**(Vector4*)(q+i+4);
                                }
                                float row=Vector4.Dot(a+b,Vector4.One);
                                for (; i<width; i++) row+=p[i]*q[i];
                                dot+=row;
                            }
                        }
                        float score=norm>0 ? (float)(dot/norm) : 0;
                        if (score>best) { best=score; bx=x; by=y; }
                    }
            return best;
        }

        // 同一格會與整本圖鑑比較。每個位置的亮度與標準差只看輸入，不隨樣板改變。
        // 先算一次分母，逐一比對時只做內積。
        internal sealed class Search
        {
            Img source;
            int width, height;
            double[] norms = Array.Empty<double>();

            public void Prepare(Img a, int w, int h)
            {
                source = a; width = w; height = h;
                if (w<=0 || h<=0 || w>a.W || h>a.H) throw new ArgumentException("搜尋尺寸不符");
                int count = (a.W-w+1)*(a.H-h+1);
                if (norms.Length < count) norms = new double[count];
                a.Norms(w,h,0,0,a.W-w,a.H-h,norms);
            }

            public float Best(Img t, out int bx, out int by)
            {
                var a=source;
                if (t.W!=width || t.H!=height) throw new ArgumentException("樣板尺寸不符");
                return a.Match(t,0,0,a.W-width,a.H-height,norms,out bx,out by);
            }
        }
    }
}
