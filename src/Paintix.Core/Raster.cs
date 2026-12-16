using System;
using System.Collections.Generic;

namespace Paintix.Core
{
    /// <summary>
    /// Неизменяемое изображение BGRA с предумноженной прозрачностью, разбитое на плитки.
    /// Правка создаёт новое изображение, но копирует только затронутые плитки,
    /// поэтому сотня шагов отмены не занимает гигабайты.
    /// Пустая (полностью прозрачная) плитка хранится как null.
    /// </summary>
    public sealed class Raster
    {
        public const int TileSize = 128;
        public const int TileStride = TileSize * 4;
        public const int MaxSide = 16000;

        readonly byte[][] tiles;
        public readonly int Width, Height, Cols, Rows;
        Rc? content;

        Raster(int w, int h, byte[][] t)
        {
            Width = w; Height = h;
            Cols = (w + TileSize - 1) / TileSize;
            Rows = (h + TileSize - 1) / TileSize;
            tiles = t ?? new byte[Cols * Rows][];
        }

        public static Raster Empty(int w, int h) => new Raster(Math.Max(1, w), Math.Max(1, h), null);

        public int TileCount => tiles.Length;
        public byte[] Tile(int i) => tiles[i];

        internal Raster WithTiles(Dictionary<int, byte[]> changed)
        {
            var t = (byte[][])tiles.Clone();
            foreach (var kv in changed) t[kv.Key] = kv.Value;
            return new Raster(Width, Height, t);
        }

        public static Raster FromPixels(byte[] px, int w, int h)
        {
            var r = Empty(w, h);
            int stride = w * 4;
            for (int ty = 0; ty < r.Rows; ty++)
                for (int tx = 0; tx < r.Cols; tx++)
                {
                    int cw = Math.Min(TileSize, w - tx * TileSize), ch = Math.Min(TileSize, h - ty * TileSize);
                    byte[] tile = null;
                    for (int y = 0; y < ch; y++)
                    {
                        int src = (ty * TileSize + y) * stride + tx * TileStride;
                        if (tile == null)
                        {
                            bool any = false;
                            for (int i = 3; i < cw * 4; i += 4) if (px[src + i] != 0) { any = true; break; }
                            if (!any) continue;
                            tile = new byte[TileStride * TileSize];
                        }
                        Buffer.BlockCopy(px, src, tile, y * TileStride, cw * 4);
                    }
                    r.tiles[ty * r.Cols + tx] = tile;
                }
            return r;
        }

        public static Raster Solid(int w, int h, uint argb)
        {
            byte a = (byte)(argb >> 24);
            byte rr = Mul((byte)(argb >> 16), a), g = Mul((byte)(argb >> 8), a), b = Mul((byte)argb, a);
            var px = new byte[w * h * 4];
            for (int i = 0; i < px.Length; i += 4) { px[i] = b; px[i + 1] = g; px[i + 2] = rr; px[i + 3] = a; }
            return FromPixels(px, w, h);
        }

        public byte[] ToPixels()
        {
            var px = new byte[Width * Height * 4];
            int stride = Width * 4;
            for (int ty = 0; ty < Rows; ty++)
                for (int tx = 0; tx < Cols; tx++)
                {
                    var t = tiles[ty * Cols + tx];
                    if (t == null) continue;
                    int cw = Math.Min(TileSize, Width - tx * TileSize), ch = Math.Min(TileSize, Height - ty * TileSize);
                    for (int y = 0; y < ch; y++)
                        Buffer.BlockCopy(t, y * TileStride, px, (ty * TileSize + y) * stride + tx * TileStride, cw * 4);
                }
            return px;
        }

        /// <summary>Цвет точки (ARGB, предумноженный). За границей изображения — прозрачный.</summary>
        public uint Pixel(int x, int y)
        {
            if (x < 0 || y < 0 || x >= Width || y >= Height) return 0;
            var t = tiles[(y / TileSize) * Cols + x / TileSize];
            if (t == null) return 0;
            int i = (y % TileSize) * TileStride + (x % TileSize) * 4;
            return (uint)(t[i + 3] << 24 | t[i + 2] << 16 | t[i + 1] << 8 | t[i]);
        }

        public byte Alpha(int x, int y) => (byte)(Pixel(x, y) >> 24);

        public bool HasTransparency
        {
            get
            {
                for (int ty = 0; ty < Rows; ty++)
                    for (int tx = 0; tx < Cols; tx++)
                    {
                        var t = tiles[ty * Cols + tx];
                        if (t == null) return true;
                        int cw = Math.Min(TileSize, Width - tx * TileSize), ch = Math.Min(TileSize, Height - ty * TileSize);
                        for (int y = 0; y < ch; y++)
                            for (int i = y * TileStride + 3, e = i + cw * 4; i < e; i += 4)
                                if (t[i] != 255) return true;
                    }
                return false;
            }
        }

        /// <summary>Прямоугольник, в котором есть хоть что-то видимое.</summary>
        public Rc ContentBounds
        {
            get
            {
                if (content.HasValue) return content.Value;
                int x0 = int.MaxValue, y0 = int.MaxValue, x1 = -1, y1 = -1;
                for (int ty = 0; ty < Rows; ty++)
                    for (int tx = 0; tx < Cols; tx++)
                    {
                        var t = tiles[ty * Cols + tx];
                        if (t == null) continue;
                        int ox = tx * TileSize, oy = ty * TileSize;
                        for (int y = 0; y < TileSize; y++)
                            for (int x = 0; x < TileSize; x++)
                                if (t[y * TileStride + x * 4 + 3] > 2)
                                {
                                    if (ox + x < x0) x0 = ox + x;
                                    if (ox + x > x1) x1 = ox + x;
                                    if (oy + y < y0) y0 = oy + y;
                                    if (oy + y > y1) y1 = oy + y;
                                }
                    }
                x1 = Math.Min(x1, Width - 1); y1 = Math.Min(y1, Height - 1);
                var r = x1 < 0 ? new Rc(0, 0, 0, 0) : new Rc(x0, y0, x1 - x0 + 1, y1 - y0 + 1);
                content = r;
                return r;
            }
        }

        public bool IsBlank => ContentBounds.IsEmpty;

        /// <summary>
        /// Граница видимого: отрезки (x0, y0, x1, y1) по краям пикселей, соседние объединены.
        /// null — отрезков больше max, контур слишком сложный.
        /// </summary>
        public List<int[]> Outline(int max)
        {
            var list = new List<int[]>();
            bool In(int x, int y) => Alpha(x, y) > 8;
            var c = ContentBounds; if (c.IsEmpty) return list;
            int x0 = (int)c.X, y0 = (int)c.Y, x1 = (int)c.Right, y1 = (int)c.Bottom;
            for (int y = y0; y <= y1; y++)
                for (int x = x0, from = -1; x <= x1; x++)
                {
                    bool edge = x < x1 && In(x, y) != In(x, y - 1);
                    if (edge && from < 0) from = x;
                    if (!edge && from >= 0) { list.Add(new[] { from, y, x, y }); from = -1; if (list.Count > max) return null; }
                }
            for (int x = x0; x <= x1; x++)
                for (int y = y0, from = -1; y <= y1; y++)
                {
                    bool edge = y < y1 && In(x, y) != In(x - 1, y);
                    if (edge && from < 0) from = y;
                    if (!edge && from >= 0) { list.Add(new[] { x, from, x, y }); from = -1; if (list.Count > max) return null; }
                }
            return list;
        }

        /// <summary>Есть ли видимое под кистью: круглой или квадратной со стороной 2 * radius.</summary>
        public bool AnyUnder(double cx, double cy, double radius, bool square = false)
        {
            int x0 = Math.Max(0, (int)Math.Floor(cx - radius)), x1 = Math.Min(Width - 1, (int)Math.Floor(cx + radius));
            int y0 = Math.Max(0, (int)Math.Floor(cy - radius)), y1 = Math.Min(Height - 1, (int)Math.Floor(cy + radius));
            double r2 = Math.Max(radius, 0.75); r2 *= r2;
            for (int y = y0; y <= y1; y++)
                for (int x = x0; x <= x1; x++)
                {
                    double dx = x + 0.5 - cx, dy = y + 0.5 - cy;
                    if ((square || dx * dx + dy * dy <= r2) && Alpha(x, y) > 8) return true;
                }
            return false;
        }

        /// <summary>Вырезка. Область может выходить за границы, недостающее будет прозрачным.</summary>
        public Raster Crop(int x, int y, int w, int h)
        {
            if (x == 0 && y == 0 && w == Width && h == Height) return this;
            var src = ToPixels();
            var dst = new byte[w * h * 4];
            int sx = Math.Max(0, x), ex = Math.Min(Width, x + w);
            if (ex > sx)
                for (int yy = Math.Max(0, y); yy < Math.Min(Height, y + h); yy++)
                    Buffer.BlockCopy(src, (yy * Width + sx) * 4, dst, ((yy - y) * w + sx - x) * 4, (ex - sx) * 4);
            return FromPixels(dst, w, h);
        }

        /// <summary>Поворот по часовой стрелке на q четвертей.</summary>
        public Raster Rotate(int q)
        {
            q = ((q % 4) + 4) % 4;
            if (q == 0) return this;
            int w = Width, h = Height, nw = q == 2 ? w : h, nh = q == 2 ? h : w;
            return Remap(nw, nh, (x, y) =>
                q == 1 ? (h - 1 - x) * w + y :
                q == 2 ? (h - 1 - y) * w + (w - 1 - x) :
                         x * w + (w - 1 - y));
        }

        public Raster Flip(bool horizontal)
        {
            int w = Width, h = Height;
            return Remap(w, h, (x, y) => horizontal ? y * w + (w - 1 - x) : (h - 1 - y) * w + x);
        }

        Raster Remap(int nw, int nh, Func<int, int, int> source)
        {
            var s = ToPixels();
            var d = new byte[nw * nh * 4];
            int o = 0;
            for (int y = 0; y < nh; y++)
                for (int x = 0; x < nw; x++, o += 4)
                {
                    int i = source(x, y) * 4;
                    d[o] = s[i]; d[o + 1] = s[i + 1]; d[o + 2] = s[i + 2]; d[o + 3] = s[i + 3];
                }
            return FromPixels(d, nw, nh);
        }

        /// <summary>
        /// Стирает всё внутри области (или снаружи, если outside). Область задана в пикселях холста,
        /// само изображение лежит на холсте в прямоугольнике place.
        /// </summary>
        public Raster Erase(Region region, Rc place, bool outside)
        {
            double kx = place.W / Width, ky = place.H / Height;
            var changed = new Dictionary<int, byte[]>();
            for (int ty = 0; ty < Rows; ty++)
                for (int tx = 0; tx < Cols; tx++)
                {
                    int idx = ty * Cols + tx;
                    var t = tiles[idx];
                    if (t == null) continue;
                    var area = new Rc(place.X + tx * TileSize * kx, place.Y + ty * TileSize * ky, TileSize * kx, TileSize * ky);
                    if (!outside && !area.Intersects(region.Rect.Inflate(1))) continue;
                    byte[] n = null; bool any = false;
                    for (int y = 0; y < TileSize; y++)
                        for (int x = 0; x < TileSize; x++)
                        {
                            int i = y * TileStride + x * 4;
                            if (t[i + 3] == 0) continue;
                            double c = region.Coverage(area.X + (x + 0.5) * kx, area.Y + (y + 0.5) * ky);
                            if (outside) c = 1 - c;
                            if (c <= 0) { any = true; continue; }
                            if (n == null) n = (byte[])t.Clone();
                            int keep = 255 - (int)(c * 255 + 0.5);
                            for (int k = 0; k < 4; k++) n[i + k] = Div255(t[i + k] * keep);
                            if (n[i + 3] != 0) any = true;
                        }
                    if (n != null) changed[idx] = any ? n : null;
                }
            return changed.Count == 0 ? this : WithTiles(changed);
        }

        /// <summary>Изменение размера с качественным сглаживанием (фильтр Катмулла — Рома).</summary>
        public Raster Resize(int w, int h)
        {
            if (w == Width && h == Height) return this;
            var src = ToPixels();
            var fx = Filter(Width, w); var fy = Filter(Height, h);
            var mid = new float[w * Height * 4];
            System.Threading.Tasks.Parallel.For(0, Height, y =>
            {
                for (int x = 0; x < w; x++)
                {
                    float b = 0, g = 0, r = 0, a = 0; var k = fx.weights[x]; int s = (y * Width + fx.start[x]) * 4;
                    for (int i = 0; i < k.Length; i++, s += 4)
                    { b += src[s] * k[i]; g += src[s + 1] * k[i]; r += src[s + 2] * k[i]; a += src[s + 3] * k[i]; }
                    int d = (y * w + x) * 4; mid[d] = b; mid[d + 1] = g; mid[d + 2] = r; mid[d + 3] = a;
                }
            });
            var dst = new byte[w * h * 4];
            System.Threading.Tasks.Parallel.For(0, h, y =>
            {
                var k = fy.weights[y]; int st = fy.start[y];
                for (int x = 0; x < w; x++)
                {
                    float b = 0, g = 0, r = 0, a = 0;
                    for (int i = 0; i < k.Length; i++)
                    { int s = ((st + i) * w + x) * 4; b += mid[s] * k[i]; g += mid[s + 1] * k[i]; r += mid[s + 2] * k[i]; a += mid[s + 3] * k[i]; }
                    int d = (y * w + x) * 4;
                    byte aa = ToByte(a, 255);
                    dst[d] = ToByte(b, aa); dst[d + 1] = ToByte(g, aa); dst[d + 2] = ToByte(r, aa); dst[d + 3] = aa;
                }
            });
            return FromPixels(dst, w, h);
        }

        static (int[] start, float[][] weights) Filter(int from, int to)
        {
            double scale = (double)from / to, support = 2 * Math.Max(1, scale), norm = Math.Max(1, scale);
            var start = new int[to]; var ws = new float[to][];
            for (int i = 0; i < to; i++)
            {
                double c = (i + 0.5) * scale;
                int s = Math.Max(0, (int)Math.Floor(c - support)), e = Math.Min(from - 1, (int)Math.Ceiling(c + support));
                var w = new float[e - s + 1]; double sum = 0;
                for (int j = s; j <= e; j++) { double v = Cubic(Math.Abs((j + 0.5 - c) / norm)); w[j - s] = (float)v; sum += v; }
                for (int j = 0; j < w.Length; j++) w[j] = (float)(w[j] / sum);
                start[i] = s; ws[i] = w;
            }
            return (start, ws);
        }

        static double Cubic(double x) =>
            x < 1 ? (1.5 * x - 2.5) * x * x + 1 : x < 2 ? ((-0.5 * x + 2.5) * x - 4) * x + 2 : 0;

        static byte ToByte(float v, byte max) => v <= 0 ? (byte)0 : v >= max ? max : (byte)(v + 0.5f);
        internal static byte Div255(int v) { v += 128; return (byte)((v + (v >> 8)) >> 8); }
        internal static byte Mul(byte a, byte b) => Div255(a * b);
    }

    /// <summary>
    /// Один штрих карандаша или ластика, круглый или квадратный. Соседние отрезки штриха объединяются,
    /// поэтому на стыках нет утолщений и ряби.
    /// </summary>
    public sealed class StrokeSession
    {
        readonly Raster start;
        readonly double radius;
        readonly bool erase, square;
        readonly byte cb, cg, cr;
        readonly Dictionary<int, byte[]> coverage = new Dictionary<int, byte[]>();
        public Raster Current { get; private set; }

        public StrokeSession(Raster start, double radius, bool erase, uint color, bool square = false)
        {
            this.square = square;
            this.start = Current = start;
            this.radius = Math.Max(0.5, radius);
            this.erase = erase;
            cb = (byte)color; cg = (byte)(color >> 8); cr = (byte)(color >> 16);
        }

        public void Segment(Pt a, Pt b)
        {
            const int T = Raster.TileSize;
            double pad = radius + 1;
            int x0 = Math.Max(0, (int)Math.Floor(Math.Min(a.X, b.X) - pad)), x1 = Math.Min(start.Width - 1, (int)Math.Ceiling(Math.Max(a.X, b.X) + pad));
            int y0 = Math.Max(0, (int)Math.Floor(Math.Min(a.Y, b.Y) - pad)), y1 = Math.Min(start.Height - 1, (int)Math.Ceiling(Math.Max(a.Y, b.Y) + pad));
            if (x1 < x0 || y1 < y0) return;
            double dx = b.X - a.X, dy = b.Y - a.Y, len2 = dx * dx + dy * dy;
            var changed = new Dictionary<int, byte[]>();
            for (int ty = y0 / T; ty <= y1 / T; ty++)
                for (int tx = x0 / T; tx <= x1 / T; tx++)
                {
                    int idx = ty * start.Cols + tx;
                    var src = start.Tile(idx);
                    if (erase && src == null) continue;
                    byte[] cov; bool touched = false;
                    if (!coverage.TryGetValue(idx, out cov)) cov = null;
                    for (int y = Math.Max(y0, ty * T); y <= Math.Min(y1, ty * T + T - 1); y++)
                        for (int x = Math.Max(x0, tx * T); x <= Math.Min(x1, tx * T + T - 1); x++)
                        {
                            double px = x + 0.5 - a.X, py = y + 0.5 - a.Y;
                            double dist;
                            if (square) dist = SquareDistance(px, py, dx, dy);
                            else
                            {
                                double u = len2 > 0 ? Num.Clamp((px * dx + py * dy) / len2, 0, 1) : 0;
                                px -= u * dx; py -= u * dy;
                                dist = Math.Sqrt(px * px + py * py);
                            }
                            double c = radius + 0.5 - dist;
                            if (c <= 0) continue;
                            byte v = c >= 1 ? (byte)255 : (byte)(c * 255);
                            if (cov == null) coverage[idx] = cov = new byte[T * T];
                            int i = (y - ty * T) * T + x - tx * T;
                            if (v > cov[i]) { cov[i] = v; touched = true; }
                        }
                    if (touched) changed[idx] = Apply(src, cov);
                }
            if (changed.Count > 0) Current = Current.WithTiles(changed);
        }

        /// <summary>Наименьшее по отрезку значение max(|x|, |y|): так квадратная кисть заметает след без зазоров.</summary>
        static double SquareDistance(double px, double py, double dx, double dy)
        {
            double best = Math.Max(Math.Abs(px), Math.Abs(py));
            void Try(double num, double den)
            {
                if (den == 0) return;
                double u = Num.Clamp(num / den, 0, 1);
                best = Math.Min(best, Math.Max(Math.Abs(px - u * dx), Math.Abs(py - u * dy)));
            }
            Try(1, 1); Try(px, dx); Try(py, dy); Try(px - py, dx - dy); Try(px + py, dx + dy);
            return best;
        }

        byte[] Apply(byte[] src, byte[] cov)
        {
            var d = src != null ? (byte[])src.Clone() : new byte[Raster.TileStride * Raster.TileSize];
            for (int p = 0, i = 0; p < cov.Length; p++, i += 4)
            {
                int c = cov[p];
                if (c == 0) continue;
                int keep = 255 - c;
                if (erase)
                {
                    d[i] = Raster.Div255(d[i] * keep); d[i + 1] = Raster.Div255(d[i + 1] * keep);
                    d[i + 2] = Raster.Div255(d[i + 2] * keep); d[i + 3] = Raster.Div255(d[i + 3] * keep);
                }
                else
                {
                    d[i] = (byte)Math.Min(255, Raster.Div255(d[i] * keep) + Raster.Div255(cb * c));
                    d[i + 1] = (byte)Math.Min(255, Raster.Div255(d[i + 1] * keep) + Raster.Div255(cg * c));
                    d[i + 2] = (byte)Math.Min(255, Raster.Div255(d[i + 2] * keep) + Raster.Div255(cr * c));
                    d[i + 3] = (byte)Math.Min(255, Raster.Div255(d[i + 3] * keep) + c);
                }
            }
            return d;
        }
    }
}
