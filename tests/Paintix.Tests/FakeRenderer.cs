using System;
using Paintix.Core;

/// <summary>Простая графическая часть для тестов: без сглаживания и без Windows.</summary>
sealed class FakeRenderer : IRenderer
{
    public Raster Rasterize(DocObject o, out Pt origin)
    {
        var b = o.Bounds.RoundOut(); origin = new Pt(b.X, b.Y);
        int w = (int)b.W, h = (int)b.H; var px = new byte[w * h * 4];
        Draw(o, px, w, h, b.X, b.Y);
        return Raster.FromPixels(px, w, h);
    }

    public Raster Flatten(DocState s, Rc r)
    {
        r = r.RoundOut(); int w = (int)r.W, h = (int)r.H; var px = new byte[w * h * 4];
        if (!s.Transparent) for (int i = 0; i < px.Length; i++) px[i] = 255;
        if (s.Background != null) Blend(s.Background, new Rc(0, 0, s.Background.Width, s.Background.Height), px, w, h, r.X, r.Y);
        foreach (var o in s.Objects) if (!o.Hidden) Draw(o, px, w, h, r.X, r.Y);
        return Raster.FromPixels(px, w, h);
    }

    public TextObject Measure(TextObject t, double maxWidth)
    {
        double line = t.Text.Length * t.Size * 0.5 + 4, w = t.AutoWidth ? Math.Min(maxWidth, line) : t.BoxW;
        return t.WithBox(Math.Ceiling(w), Math.Ceiling(Math.Ceiling(line / w) * t.Size * 1.3));
    }

    static void Draw(DocObject o, byte[] px, int w, int h, double ox, double oy)
    {
        switch (o)
        {
            case ImageObject m: Blend(m.Pixels, m.Place, px, w, h, ox, oy); break;
            case TextObject t:
                var solid = Raster.Solid((int)t.Place.W, (int)t.Place.H, t.Color);
                if (t.Mask != null) { var a = solid.ToPixels(); var k = t.Mask.ToPixels(); for (int i = 0; i < a.Length; i++) a[i] = (byte)(a[i] * k[i | 3] / 255); solid = Raster.FromPixels(a, solid.Width, solid.Height); }
                Blend(solid, t.Place, px, w, h, ox, oy); break;
            case BoxObject b: Fill(px, w, h, ox, oy, b.Color, p => b.Place.Contains(p) && !b.Place.Inflate(-b.Thickness).Contains(p)); break;
            case LineObject l:
                var d = l.B - l.A; double len2 = d.X * d.X + d.Y * d.Y;
                Fill(px, w, h, ox, oy, l.Color, p => { var q = p - l.A; double u = len2 > 0 ? Num.Clamp((q.X * d.X + q.Y * d.Y) / len2, 0, 1) : 0; return (q - d * u).Length <= l.Thickness / 2; });
                break;
        }
    }

    static void Fill(byte[] px, int w, int h, double ox, double oy, uint c, Func<Pt, bool> inside)
    {
        for (int y = 0; y < h; y++) for (int x = 0; x < w; x++)
            if (inside(new Pt(x + ox + .5, y + oy + .5))) Put(px, (y * w + x) * 4, c);
    }
    static void Put(byte[] px, int i, uint c)
    {
        int keep = 255 - (int)(c >> 24);
        for (int k = 0; k < 4; k++) px[i + k] = (byte)(px[i + k] * keep / 255 + (byte)(c >> (8 * k)));
    }
    static void Blend(Raster r, Rc place, byte[] px, int w, int h, double ox, double oy)
    {
        for (int y = 0; y < h; y++) for (int x = 0; x < w; x++)
        {
            double u = (x + .5 + ox - place.X) * r.Width / place.W, v = (y + .5 + oy - place.Y) * r.Height / place.H;
            uint c = r.Pixel((int)Math.Floor(u), (int)Math.Floor(v));
            if (c >> 24 != 0) Put(px, (y * w + x) * 4, c);
        }
    }
}
