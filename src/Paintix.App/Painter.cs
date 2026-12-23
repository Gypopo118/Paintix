using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Paintix.Core;

namespace Paintix
{
    /// <summary>Рисует документ на экране, в файл и на печать одним и тем же кодом.</summary>
    sealed class Painter : IRenderer
    {
        const double TextPad = 2;   // столько же отступает поле ввода WPF, поэтому буквы не прыгают

        sealed class Cached { public Raster Raster; public WriteableBitmap Bitmap; }
        sealed class Shot { public Raster Raster; public Pt Origin; }

        readonly Dictionary<int, Cached> bitmaps = new Dictionary<int, Cached>();
        readonly ConditionalWeakTable<DocObject, Shot> shots = new ConditionalWeakTable<DocObject, Shot>();
        static readonly byte[] EmptyTile = new byte[Raster.TileStride * Raster.TileSize];
        static readonly Brush Checker = MakeChecker();

        static Brush MakeChecker()
        {
            var g = new DrawingGroup();
            g.Children.Add(new GeometryDrawing(Brushes.White, null, new RectangleGeometry(new Rect(0, 0, 16, 16))));
            var dark = new GeometryGroup();
            dark.Children.Add(new RectangleGeometry(new Rect(0, 0, 8, 8))); dark.Children.Add(new RectangleGeometry(new Rect(8, 8, 8, 8)));
            g.Children.Add(new GeometryDrawing(new SolidColorBrush(Color.FromRgb(214, 217, 221)), null, dark));
            var b = new DrawingBrush(g) { TileMode = TileMode.Tile, Viewport = new Rect(0, 0, 16, 16), ViewportUnits = BrushMappingMode.Absolute };
            b.Freeze(); return b;
        }

        /// <summary>Картинка WPF для набора плиток. Обновляются только изменившиеся плитки.</summary>
        WriteableBitmap Bitmap(int key, Raster r)
        {
            Cached c;
            if (!bitmaps.TryGetValue(key, out c) || c.Bitmap.PixelWidth != r.Width || c.Bitmap.PixelHeight != r.Height)
                bitmaps[key] = c = new Cached { Bitmap = new WriteableBitmap(r.Width, r.Height, 96, 96, PixelFormats.Pbgra32, null) };
            if (ReferenceEquals(c.Raster, r)) return c.Bitmap;
            for (int i = 0; i < r.TileCount; i++)
            {
                var t = r.Tile(i); var old = c.Raster?.Tile(i);
                if (ReferenceEquals(t, old)) continue;
                int x = i % r.Cols * Raster.TileSize, y = i / r.Cols * Raster.TileSize;
                c.Bitmap.WritePixels(new Int32Rect(x, y, Math.Min(Raster.TileSize, r.Width - x), Math.Min(Raster.TileSize, r.Height - y)), t ?? EmptyTile, Raster.TileStride, 0);
            }
            c.Raster = r;
            return c.Bitmap;
        }

        /// <summary>Освобождает память картинок, которых больше нет в документе.</summary>
        public void Trim(DocState s)
        {
            var live = new HashSet<int> { 0 };
            foreach (var o in s.Objects) { live.Add(o.Id); live.Add(-o.Id); }
            foreach (var k in bitmaps.Keys.Where(k => !live.Contains(k)).ToList()) bitmaps.Remove(k);
        }

        public static Brush Solid(uint c)
        {
            var b = new SolidColorBrush(Color.FromArgb((byte)(c >> 24), (byte)(c >> 16), (byte)(c >> 8), (byte)c)); b.Freeze(); return b;
        }
        static Rect R(Rc r) => new Rect(r.X, r.Y, Math.Max(0, r.W), Math.Max(0, r.H));

        /// <summary>scale — сколько физических точек экрана приходится на пиксель холста.</summary>
        public void Draw(DrawingContext dc, DocState s, double scale, int hiddenId = 0, bool checker = false)
        {
            var canvas = new Rect(0, 0, s.W, s.H);
            dc.PushClip(new RectangleGeometry(canvas));
            if (!s.Transparent) dc.DrawRectangle(Brushes.White, null, canvas);
            else if (checker)
            {
                var b = Checker.Clone(); ((DrawingBrush)b).Viewport = new Rect(0, 0, 16 / scale, 16 / scale);
                dc.DrawRectangle(b, null, canvas);
            }
            if (s.Background != null) DrawImage(dc, Bitmap(0, s.Background), new Rect(0, 0, s.Background.Width, s.Background.Height), scale);
            foreach (var o in s.Objects) if (o.Id != hiddenId && !o.Hidden) DrawObject(dc, o, scale);
            dc.Pop();
        }

        static void DrawImage(DrawingContext dc, BitmapSource b, Rect place, double scale)
        {
            // Без масштабирования и при сильном увеличении пиксели должны оставаться чёткими.
            bool natural = Math.Abs(place.Width - b.PixelWidth) < 0.01 && Math.Abs(place.Height - b.PixelHeight) < 0.01;
            bool crisp = natural && (Math.Abs(scale - 1) < 0.001 || scale >= 2);
            var g = new DrawingGroup();
            RenderOptions.SetBitmapScalingMode(g, crisp ? BitmapScalingMode.NearestNeighbor : BitmapScalingMode.HighQuality);
            g.Children.Add(new ImageDrawing(b, place));
            dc.DrawDrawing(g);
        }

        public void DrawObject(DrawingContext dc, DocObject o, double scale)
        {
            switch (o)
            {
                case ImageObject m: DrawImage(dc, Bitmap(m.Id, m.Pixels), R(m.Place), scale); break;
                case TextObject t:
                    if (t.Mask != null)
                        dc.PushOpacityMask(new ImageBrush(Bitmap(-t.Id, t.Mask)) { Stretch = Stretch.Fill, ViewportUnits = BrushMappingMode.Absolute, Viewport = R(t.Place) });
                    dc.PushTransform(new MatrixTransform(TextMatrix(t)));
                    dc.DrawText(Format(t, Math.Max(1, t.BoxW - 2 * TextPad)), new Point(TextPad, 0));
                    dc.Pop();
                    if (t.Mask != null) dc.Pop();
                    break;
                case BoxObject b:
                {
                    double th = Math.Min(b.Thickness, Math.Min(b.Place.W, b.Place.H)), i = th / 2;
                    var pen = new Pen(Solid(b.Color), th) { LineJoin = PenLineJoin.Miter };
                    var r = new Rect(b.Place.X + i, b.Place.Y + i, Math.Max(0, b.Place.W - th), Math.Max(0, b.Place.H - th));
                    if (b.Kind == BoxKind.Ellipse) dc.DrawEllipse(null, pen, new Point(r.X + r.Width / 2, r.Y + r.Height / 2), r.Width / 2, r.Height / 2);
                    else if (b.Kind == BoxKind.RoundRect) { double q = Math.Max(0, b.CornerRadius - i * 0.5); dc.DrawRoundedRectangle(null, pen, r, q, q); }
                    else dc.DrawRectangle(null, pen, r);
                    break;
                }
                case LineObject l when !l.Arrow:
                    dc.DrawLine(new Pen(Solid(l.Color), l.Thickness) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, new Point(l.A.X, l.A.Y), new Point(l.B.X, l.B.Y));
                    break;
                case LineObject a:
                    dc.DrawGeometry(Solid(a.Color), null, Polygon(ArrowShape.Outline(a.A, a.B, a.Thickness))); break;
            }
        }

        // ---- контуры того, что осталось за холстом ----
        readonly ConditionalWeakTable<Raster, Geometry> outlines = new ConditionalWeakTable<Raster, Geometry>();

        /// <summary>Контур объекта в пикселях холста.</summary>
        public Geometry Outline(DocObject o)
        {
            switch (o)
            {
                case BoxObject b when b.Kind == BoxKind.Ellipse: return new EllipseGeometry(R(b.Place));
                case BoxObject b when b.Kind == BoxKind.RoundRect: return new RectangleGeometry(R(b.Place), b.CornerRadius, b.CornerRadius);
                case LineObject l when !l.Arrow:
                    return new LineGeometry(new Point(l.A.X, l.A.Y), new Point(l.B.X, l.B.Y)).GetWidenedPathGeometry(new Pen(Brushes.Black, l.Thickness) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }).GetOutlinedPathGeometry();
                case LineObject a: return Polygon(ArrowShape.Outline(a.A, a.B, a.Thickness));
                case TextObject t:
                {
                    var g = Format(t, Math.Max(1, t.BoxW - 2 * TextPad)).BuildGeometry(new Point(TextPad, 0));
                    return new GeometryGroup { Children = { g }, Transform = new MatrixTransform(TextMatrix(t)) };
                }
                case ImageObject m:
                {
                    Geometry g;
                    if (!outlines.TryGetValue(m.Pixels, out g)) outlines.Add(m.Pixels, g = Trace(m.Pixels));
                    var k = Matrix.Identity; k.Scale(m.Place.W / m.Pixels.Width, m.Place.H / m.Pixels.Height); k.Translate(m.Place.X, m.Place.Y);
                    return new GeometryGroup { Children = { g }, Transform = new MatrixTransform(k) };
                }
                default: return new RectangleGeometry(R(o.Bounds));
            }
        }

        static Geometry Polygon(Pt[] p)
        {
            var g = new StreamGeometry();
            using (var c = g.Open()) { c.BeginFigure(new Point(p[0].X, p[0].Y), true, true); c.PolyLineTo(p.Skip(1).Select(q => new Point(q.X, q.Y)).ToList(), true, true); }
            g.Freeze(); return g;
        }

        /// <summary>Картинка обводится по видимым пикселям; слишком сложная — просто рамкой.</summary>
        static Geometry Trace(Raster r)
        {
            bool solid = !r.HasTransparency; var lines = solid ? null : r.Outline(20000);
            if (lines == null) { var b = new RectangleGeometry(R(solid ? new Rc(0, 0, r.Width, r.Height) : r.ContentBounds)); b.Freeze(); return b; }
            var g = new StreamGeometry();
            using (var c = g.Open()) foreach (var l in lines) { c.BeginFigure(new Point(l[0], l[1]), false, false); c.LineTo(new Point(l[2], l[3]), true, false); }
            g.Freeze(); return g;
        }

        // ---- текст ----
        public static FormattedText Format(TextObject t, double maxWidth)
        {
            var f = new FormattedText(t.Text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
                new Typeface(new FontFamily(t.Font), t.Italic ? FontStyles.Italic : FontStyles.Normal, t.Bold ? FontWeights.Bold : FontWeights.Normal, FontStretches.Normal),
                Math.Max(1, t.Size), Solid(t.Color), null, TextFormattingMode.Ideal, 1);
            if (maxWidth > 0) f.MaxTextWidth = maxWidth;
            f.TextAlignment = Alignment(t.Align);
            var d = Decorations(t); if (d.Count > 0) f.SetTextDecorations(d);
            return f;
        }
        public static TextAlignment Alignment(TextAlign a) => a == TextAlign.Center ? TextAlignment.Center : a == TextAlign.Right ? TextAlignment.Right : TextAlignment.Left;
        public static TextDecorationCollection Decorations(TextObject t)
        {
            var d = new TextDecorationCollection();
            if (t.Underline) foreach (var x in TextDecorations.Underline) d.Add(x);
            if (t.Strike) foreach (var x in TextDecorations.Strikethrough) d.Add(x);
            return d;
        }

        /// <summary>Переход от текстового блока к его месту на холсте с учётом поворота и отражения.</summary>
        public static Matrix TextMatrix(TextObject t)
        {
            var m = Matrix.Identity;
            m.Translate(-t.BoxW / 2, -t.BoxH / 2);
            m.Scale(t.FlipH ? -1 : 1, t.FlipV ? -1 : 1);
            m.Rotate(90 * t.Turn);
            m.Translate(t.Place.X + t.Place.W / 2, t.Place.Y + t.Place.H / 2);
            return m;
        }

        public TextObject Measure(TextObject t, double maxWidth)
        {
            double w = t.BoxW;
            if (t.AutoWidth)
            {
                var one = Format(t with { Align = TextAlign.Left }, 0);
                w = Math.Min(Math.Max(20, maxWidth), Math.Ceiling(one.WidthIncludingTrailingWhitespace) + 2 * TextPad + 2);
            }
            var f = Format(t, Math.Max(1, w - 2 * TextPad));
            double line = Format(t with { Text = "Ay" }, 0).Height;
            // Пустая последняя строка тоже занимает место.
            double h = Math.Max(line, f.Height + (t.Text.EndsWith("\n") ? line : 0));
            return t.WithBox(Math.Ceiling(w), Math.Ceiling(h));
        }

        // ---- пиксели ----
        static RenderTargetBitmap Render(int w, int h, Action<DrawingContext> draw)
        {
            var v = new DrawingVisual();
            using (var dc = v.RenderOpen()) draw(dc);
            var b = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
            b.Render(v); return b;
        }

        public static Raster ToRaster(BitmapSource b)
        {
            if (b.Format != PixelFormats.Pbgra32) b = new FormatConvertedBitmap(b, PixelFormats.Pbgra32, null, 0);
            var px = new byte[b.PixelWidth * b.PixelHeight * 4]; b.CopyPixels(px, b.PixelWidth * 4, 0);
            return Raster.FromPixels(px, b.PixelWidth, b.PixelHeight);
        }

        public static BitmapSource ToBitmap(Raster r, double dpi = 96)
        {
            var b = BitmapSource.Create(r.Width, r.Height, dpi, dpi, PixelFormats.Pbgra32, null, r.ToPixels(), r.Width * 4); b.Freeze(); return b;
        }

        public Raster Rasterize(DocObject o, out Pt origin)
        {
            Shot s;
            if (!shots.TryGetValue(o, out s))
            {
                var b = o.Bounds.RoundOut();
                s = new Shot { Origin = new Pt(b.X, b.Y) };
                s.Raster = ToRaster(Render((int)Math.Max(1, b.W), (int)Math.Max(1, b.H), dc =>
                { dc.PushTransform(new TranslateTransform(-b.X, -b.Y)); DrawObject(dc, o, 1); dc.Pop(); }));
                shots.Add(o, s);
            }
            origin = s.Origin; return s.Raster;
        }

        public RenderTargetBitmap FlattenBitmap(DocState s, Rc r)
        {
            r = r.RoundOut();
            return Render((int)Math.Max(1, r.W), (int)Math.Max(1, r.H), dc => { dc.PushTransform(new TranslateTransform(-r.X, -r.Y)); Draw(dc, s, 1); dc.Pop(); });
        }
        /// <summary>Превью для вкладки: картинка закрывает w x h целиком, лишнее по краям обрезано.</summary>
        public ImageSource Thumbnail(DocState s, int w, int h)
        {
            double k = Math.Max((double)w / s.W, (double)h / s.H);
            var b = Render(w, h, dc =>
            { dc.PushTransform(new MatrixTransform(k, 0, 0, k, (w - s.W * k) / 2, (h - s.H * k) / 2)); Draw(dc, s, k, 0, true); dc.Pop(); });
            b.Freeze(); return b;
        }
        public Raster Flatten(DocState s, Rc r) => ToRaster(FlattenBitmap(s, r));

        /// <summary>Клетка под превью слоёв: видно, где слой прозрачный.</summary>
        public static Brush CheckerTile { get; } = MakeTile();
        static Brush MakeTile()
        {
            var b = (DrawingBrush)Checker.Clone(); b.Viewport = new Rect(0, 0, 10, 10); b.Freeze(); return b;
        }

        /// <summary>Превью одного слоя: объект вписан в квадрат size x size, вокруг прозрачно.</summary>
        public ImageSource LayerThumb(DocObject o, int size)
        {
            var b = o.Bounds;
            if (b.IsEmpty || size < 1) return null;
            double k = Math.Min(8, Math.Min(size / b.W, size / b.H));
            double ox = (size - b.W * k) / 2 - b.X * k, oy = (size - b.H * k) / 2 - b.Y * k;
            var bmp = Render(size, size, dc => { dc.PushTransform(new MatrixTransform(k, 0, 0, k, ox, oy)); DrawObject(dc, o, k); dc.Pop(); });
            bmp.Freeze(); return bmp;
        }

        /// <summary>Превью фона: сам лист без объектов, вписанный в квадрат.</summary>
        public ImageSource SheetThumb(DocState s, int size)
        {
            if (size < 1) return null;
            double k = Math.Min((double)size / s.W, (double)size / s.H);
            var sheet = s with { Objects = new DocObject[0] };
            var bmp = Render(size, size, dc => { dc.PushTransform(new MatrixTransform(k, 0, 0, k, (size - s.W * k) / 2, (size - s.H * k) / 2)); Draw(dc, sheet, k, 0, true); dc.Pop(); });
            bmp.Freeze(); return bmp;
        }
    }
}
