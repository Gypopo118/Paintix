using System;

namespace Paintix.Core
{
    public enum Grip { None, Move, NW, N, NE, E, SE, S, SW, W, PointA, PointB }

    /// <summary>Правила перемещения, изменения размера и попадания курсором.</summary>
    public static class Rules
    {
        /// <summary>Объект не выходит за холст. Если он больше холста, то двигается, пока закрывает холст целиком.</summary>
        public static Pt ClampMove(double x, double y, double w, double h, double cw, double ch) =>
            new Pt(Axis(x, w, cw), Axis(y, h, ch));

        static double Axis(double v, double size, double canvas) =>
            size <= canvas ? Num.Clamp(v, 0, canvas - size) : Num.Clamp(v, canvas - size, 0);

        /// <summary>
        /// Размер картинки с постоянными пропорциями. Тянуть можно за угол и за край,
        /// противоположная сторона стоит на месте, за холст картинка не выходит.
        /// aspect — отношение ширины к высоте исходника.
        /// </summary>
        public static Rc ResizeLocked(Rc s, Grip g, Pt delta, double aspect, double cw, double ch)
        {
            bool left = g == Grip.NW || g == Grip.W || g == Grip.SW, top = g == Grip.NW || g == Grip.N || g == Grip.NE;
            bool hor = g == Grip.E || g == Grip.W, ver = g == Grip.N || g == Grip.S;
            double dw = left ? -delta.X : delta.X, dh = top ? -delta.Y : delta.Y;
            double k;
            if (hor) k = (s.W + dw) / s.W;
            else if (ver) k = (s.H + dh) / s.H;
            else k = ((s.W + dw) * s.W + (s.H + dh) * s.H) / (s.W * s.W + s.H * s.H);

            double ax = left ? s.Right : s.X, ay = top ? s.Bottom : s.Y;
            double roomW = Math.Max(s.W, left ? ax : cw - ax), roomH = Math.Max(s.H, top ? ay : ch - ay);
            k = Math.Min(k, Math.Min(roomW / s.W, roomH / s.H));
            var size = LockedSize(s.W * k, aspect);
            return new Rc(left ? ax - size.X : ax, top ? ay - size.Y : ay, size.X, size.Y);
        }

        /// <summary>Целый размер с нужными пропорциями, не меньше одного пикселя.</summary>
        public static Pt LockedSize(double w, double aspect)
        {
            double minW = Math.Max(1, aspect);
            w = Math.Max(w, minW);
            return aspect >= 1
                ? new Pt(Num.Round(w), Math.Max(1, Num.Round(Num.Round(w) / aspect)))
                : new Pt(Math.Max(1, Num.Round(Num.Round(w / aspect) * aspect)), Num.Round(w / aspect));
        }

        /// <summary>Свободный размер для фигур; square — держать квадрат.</summary>
        public static Rc ResizeFree(Rc s, Grip g, Pt delta, bool square, double cw, double ch)
        {
            double l = s.X, t = s.Y, r = s.Right, b = s.Bottom;
            bool left = g == Grip.NW || g == Grip.W || g == Grip.SW, right = g == Grip.NE || g == Grip.E || g == Grip.SE;
            bool top = g == Grip.NW || g == Grip.N || g == Grip.NE, bottom = g == Grip.SW || g == Grip.S || g == Grip.SE;
            if (left) l = Num.Clamp(Num.Round(l + delta.X), Math.Min(0, s.X), r - 1);
            if (right) r = Num.Clamp(Num.Round(r + delta.X), l + 1, Math.Max(cw, s.Right));
            if (top) t = Num.Clamp(Num.Round(t + delta.Y), Math.Min(0, s.Y), b - 1);
            if (bottom) b = Num.Clamp(Num.Round(b + delta.Y), t + 1, Math.Max(ch, s.Bottom));
            if (square && (left || right) && (top || bottom))
            {
                double side = Math.Min(r - l, b - t);
                if (left) l = r - side; else r = l + side;
                if (top) t = b - side; else b = t + side;
            }
            return new Rc(l, t, r - l, b - t);
        }

        /// <summary>Прямоугольник, протянутый от точки a к b внутри холста.</summary>
        public static Rc DragRect(Pt a, Pt b, bool square, double cw, double ch)
        {
            double ax = Num.Clamp(Math.Floor(a.X), 0, cw), ay = Num.Clamp(Math.Floor(a.Y), 0, ch);
            double bx = Num.Clamp(Num.Round(b.X), 0, cw), by = Num.Clamp(Num.Round(b.Y), 0, ch);
            if (square)
            {
                double side = Math.Min(Math.Abs(bx - ax), Math.Abs(by - ay));
                bx = ax + side * Math.Sign(bx - ax); by = ay + side * Math.Sign(by - ay);
            }
            return Rc.FromPoints(new Pt(ax, ay), new Pt(bx, by));
        }

        public static Pt SnapAngle(Pt a, Pt b)
        {
            var d = b - a; double step = Math.PI / 4, ang = Math.Round(Math.Atan2(d.Y, d.X) / step) * step, len = d.Length;
            return new Pt(a.X + Math.Cos(ang) * len, a.Y + Math.Sin(ang) * len);
        }

        // ---- попадание курсором; всё в единицах экрана, масштаб картинки не влияет ----

        public const double SmallSide = 40;    // короче — маркеры выносятся наружу
        public const double Outset = 11;       // на сколько выносятся
        public const double GripReach = 8;     // радиус попадания в маркер
        public const double MoveCore = 8;      // половина стороны гарантированной зоны перемещения

        static readonly Grip[] Order = { Grip.SE, Grip.NW, Grip.NE, Grip.SW, Grip.E, Grip.S, Grip.W, Grip.N };

        public static bool HasGrip(Rc r, Grip g)
        {
            if (g == Grip.N || g == Grip.S) return r.W >= SmallSide;
            if (g == Grip.E || g == Grip.W) return r.H >= SmallSide;
            return true;
        }

        /// <summary>Где нарисован маркер. r — рамка объекта на экране.</summary>
        public static Pt GripPoint(Rc r, Grip g)
        {
            double ox = r.W < SmallSide ? Outset : 0, oy = r.H < SmallSide ? Outset : 0;
            double x = g == Grip.NW || g == Grip.W || g == Grip.SW ? r.X - ox : g == Grip.N || g == Grip.S ? r.X + r.W / 2 : r.Right + ox;
            double y = g == Grip.NW || g == Grip.N || g == Grip.NE ? r.Y - oy : g == Grip.W || g == Grip.E ? r.Y + r.H / 2 : r.Bottom + oy;
            return new Pt(x, y);
        }

        public static Grip HitBox(Rc r, Pt p, Func<Grip, bool> shown = null)
        {
            var c = r.Center;
            double coreX = Math.Max(MoveCore, r.W / 4), coreY = Math.Max(MoveCore, r.H / 4);
            if (Math.Abs(p.X - c.X) <= coreX && Math.Abs(p.Y - c.Y) <= coreY) return Grip.Move;
            Grip best = Grip.None; double bestD = GripReach;
            foreach (var g in Order)
            {
                if (!(shown == null ? HasGrip(r, g) : shown(g))) continue;
                double d = (GripPoint(r, g) - p).Length;
                if (d <= bestD) { bestD = d; best = g; }
            }
            if (best != Grip.None) return best;
            double px = Math.Max(0, MoveCore - r.W / 2), py = Math.Max(0, MoveCore - r.H / 2);
            return new Rc(r.X - px, r.Y - py, r.W + 2 * px, r.H + 2 * py).Contains(p) ? Grip.Move : Grip.None;
        }
    }
}
