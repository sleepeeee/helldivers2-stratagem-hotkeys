using System;

namespace HD2Hotkeys
{
    /// <summary>一張 RGB 小圖，每點 3 個 float（0~255）。</summary>
    public sealed class Img
    {
        public readonly int W, H;
        public readonly float[] P;
        public Img(int w, int h) { W = w; H = h; P = new float[w * h * 3]; }

        public Img Crop(int x0, int y0, int x1, int y1)
        {
            x0 = Math.Max(0, x0); y0 = Math.Max(0, y0); x1 = Math.Min(W, x1); y1 = Math.Min(H, y1);
            var r = new Img(Math.Max(0, x1 - x0), Math.Max(0, y1 - y0));
            for (int y = 0; y < r.H; y++) Array.Copy(P, ((y + y0) * W + x0) * 3, r.P, y * r.W * 3, r.W * 3);
            return r;
        }

        /// <summary>縮小：每個新點是它蓋到的舊點的加權平均（跟 OpenCV 的 INTER_AREA 同一個算法）。</summary>
        public Img Area(int dw, int dh)
        {
            var t = new Img(dw, H);
            Weights(W, dw, (d, s, w) =>
            {
                for (int y = 0; y < H; y++)
                {
                    int a = (y * W + s) * 3, b = (y * dw + d) * 3;
                    t.P[b] += P[a] * w; t.P[b + 1] += P[a + 1] * w; t.P[b + 2] += P[a + 2] * w;
                }
            });
            var r = new Img(dw, dh);
            Weights(H, dh, (d, s, w) =>
            {
                int a = s * dw * 3, b = d * dw * 3;
                for (int i = 0; i < dw * 3; i++) r.P[b + i] += t.P[a + i] * w;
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
        public Img Half()
        {
            int dw = (int)Math.Round(W * 0.5), dh = (int)Math.Round(H * 0.5);
            var r = new Img(dw, dh);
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
        public Img Cubic(int dw, int dh)
        {
            if (dw == W && dh == H) return this;
            var t = new Img(dw, H);
            for (int d = 0; d < dw; d++)
            {
                Kernel(W, dw, d, out int s0, out float[] w);
                for (int y = 0; y < H; y++)
                    for (int i = 0; i < w.Length; i++)
                    {
                        int a = (y * W + s0 + i) * 3, b = (y * dw + d) * 3;
                        t.P[b] += P[a] * w[i]; t.P[b + 1] += P[a + 1] * w[i]; t.P[b + 2] += P[a + 2] * w[i];
                    }
            }
            var r = new Img(dw, dh);
            for (int d = 0; d < dh; d++)
            {
                Kernel(H, dh, d, out int s0, out float[] w);
                for (int i = 0; i < w.Length; i++)
                    for (int x = 0; x < dw * 3; x++) r.P[d * dw * 3 + x] += t.P[(s0 + i) * dw * 3 + x] * w[i];
            }
            for (int i = 0; i < r.P.Length; i++) r.P[i] = r.P[i] < 0 ? 0 : r.P[i] > 255 ? 255 : r.P[i];
            return r;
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
        public bool Same(Img o)
        {
            if (o == null || o.W != W || o.H != H) return false;
            double s = 0;
            for (int i = 0; i < P.Length; i++) s += Math.Abs(P[i] - o.P[i]);
            return s < 1.5 * P.Length;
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
    }
}
