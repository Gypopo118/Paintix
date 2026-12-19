using System;

namespace System.Runtime.CompilerServices
{
#if NETFRAMEWORK
    internal static class IsExternalInit { }
#endif
}

namespace Paintix.Core
{
    /// <summary>Точка в пикселях холста.</summary>
    public struct Pt
    {
        public double X, Y;
        public Pt(double x, double y) { X = x; Y = y; }
        public static Pt operator +(Pt a, Pt b) => new Pt(a.X + b.X, a.Y + b.Y);
        public static Pt operator -(Pt a, Pt b) => new Pt(a.X - b.X, a.Y - b.Y);
        public static Pt operator *(Pt a, double k) => new Pt(a.X * k, a.Y * k);
        public double Length => Math.Sqrt(X * X + Y * Y);
        public override string ToString() => $"({X:0.##}; {Y:0.##})";
    }

    /// <summary>Прямоугольник в пикселях холста.</summary>
    public struct Rc
    {
        public double X, Y, W, H;
        public Rc(double x, double y, double w, double h) { X = x; Y = y; W = w; H = h; }
        public double Right => X + W;
        public double Bottom => Y + H;
        public Pt Center => new Pt(X + W / 2, Y + H / 2);
        public bool IsEmpty => W <= 0 || H <= 0;

        public bool Contains(Pt p) => p.X >= X && p.X < Right && p.Y >= Y && p.Y < Bottom;
        public bool Contains(Rc r) => r.X >= X && r.Y >= Y && r.Right <= Right && r.Bottom <= Bottom;
        public bool Intersects(Rc r) => r.X < Right && r.Right > X && r.Y < Bottom && r.Bottom > Y;
        public Rc Inflate(double d) => new Rc(X - d, Y - d, W + 2 * d, H + 2 * d);
        public Rc Offset(double dx, double dy) => new Rc(X + dx, Y + dy, W, H);

        public Rc Intersect(Rc r)
        {
            double x = Math.Max(X, r.X), y = Math.Max(Y, r.Y);
            double rr = Math.Min(Right, r.Right), b = Math.Min(Bottom, r.Bottom);
            return rr <= x || b <= y ? new Rc(0, 0, 0, 0) : new Rc(x, y, rr - x, b - y);
        }

        /// <summary>Общая рамка двух прямоугольников.</summary>
        public Rc Union(Rc r)
        {
            double x = Math.Min(X, r.X), y = Math.Min(Y, r.Y);
            return new Rc(x, y, Math.Max(Right, r.Right) - x, Math.Max(Bottom, r.Bottom) - y);
        }

        /// <summary>Наименьший прямоугольник с целыми координатами, который накрывает этот.</summary>
        public Rc RoundOut()
        {
            double x = Math.Floor(X + 1e-6), y = Math.Floor(Y + 1e-6);
            return new Rc(x, y, Math.Ceiling(Right - 1e-6) - x, Math.Ceiling(Bottom - 1e-6) - y);
        }

        public static Rc FromPoints(Pt a, Pt b) =>
            new Rc(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Abs(a.X - b.X), Math.Abs(a.Y - b.Y));

        public override string ToString() => $"[{X:0.##}; {Y:0.##}; {W:0.##} x {H:0.##}]";
    }

    /// <summary>Выделенная область: прямоугольник или овал.</summary>
    public sealed class Region
    {
        public readonly Rc Rect;
        public readonly bool Ellipse;
        public Region(Rc rect, bool ellipse) { Rect = rect; Ellipse = ellipse; }

        /// <summary>Доля точки внутри области (0..1), край овала сглажен.</summary>
        public double Coverage(double x, double y)
        {
            if (!Ellipse) return Rect.Contains(new Pt(x, y)) ? 1 : 0;
            double rx = Rect.W / 2, ry = Rect.H / 2;
            if (rx <= 0 || ry <= 0) return 0;
            double nx = (x - Rect.X - rx) / rx, ny = (y - Rect.Y - ry) / ry;
            double f = nx * nx + ny * ny - 1;
            double gx = 2 * nx / rx, gy = 2 * ny / ry;
            double g = Math.Sqrt(gx * gx + gy * gy);
            if (g < 1e-9) return 1;
            return Num.Clamp(0.5 - f / g, 0, 1);
        }
    }

    public static class Num
    {
        public static double Clamp(double v, double lo, double hi) => v < lo ? lo : v > hi ? hi : v;
        public static int Clamp(int v, int lo, int hi) => v < lo ? lo : v > hi ? hi : v;
        public static double Round(double v) => Math.Floor(v + 0.5);
    }
}
