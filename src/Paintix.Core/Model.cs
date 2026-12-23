using System;
using System.Collections.Generic;
using System.Linq;

namespace Paintix.Core
{
    public enum BoxKind { Rect, RoundRect, Ellipse }
    public enum TextAlign { Left, Center, Right }

    /// <summary>Объект поверх холста. Неизменяемый: любая правка создаёт новый экземпляр с тем же Id.</summary>
    public abstract record DocObject
    {
        static int lastId;
        public int Id { get; init; } = ++lastId;
        public static int NewId() => ++lastId;
        /// <summary>Слой скрыт глазом в панели «Слои»: его не видно на холсте и в файле, мышью он не хватается.</summary>
        public bool Hidden { get; init; }

        /// <summary>Рамка объекта на холсте.</summary>
        public abstract Rc Bounds { get; }
        public abstract DocObject Offset(double dx, double dy);
        /// <summary>Поворот на q четвертей по часовой внутри листа размером w x h.</summary>
        public abstract DocObject RotateIn(int q, double w, double h);
        public abstract DocObject FlipIn(bool horizontal, double w, double h);
        /// <summary>Масштабирование вместе со всем листом.</summary>
        public abstract DocObject ScaleAll(double kx, double ky);

        public DocObject MoveTo(double x, double y) { var b = Bounds; return Offset(x - b.X, y - b.Y); }

        public DocObject RotateInPlace(int q)
        {
            var c = Bounds.Center;
            var r = RotateIn(q, 0, 0); var b = r.Bounds;
            return r.MoveTo(Num.Round(c.X - b.W / 2), Num.Round(c.Y - b.H / 2));
        }

        public DocObject FlipInPlace(bool horizontal)
        {
            var b = Bounds;
            return FlipIn(horizontal, 0, 0).MoveTo(b.X, b.Y);
        }

        protected static Rc TurnRect(Rc r, int q, double w, double h)
        {
            for (q = ((q % 4) + 4) % 4; q > 0; q--) { r = new Rc(h - r.Bottom, r.X, r.H, r.W); (w, h) = (h, w); }
            return r;
        }
        protected static Pt TurnPoint(Pt p, int q, double w, double h)
        {
            for (q = ((q % 4) + 4) % 4; q > 0; q--) { p = new Pt(h - p.Y, p.X); (w, h) = (h, w); }
            return p;
        }
        protected static Rc FlipRect(Rc r, bool hor, double w, double h) =>
            hor ? new Rc(w - r.Right, r.Y, r.W, r.H) : new Rc(r.X, h - r.Bottom, r.W, r.H);
    }

    /// <summary>Картинка. Исходные пиксели хранятся целиком, поэтому уменьшение и увеличение не портят качество.</summary>
    public sealed record ImageObject : DocObject
    {
        public Raster Pixels { get; init; }
        public Rc Place { get; init; }
        /// <summary>Слой карандаша: лежит на весь холст, рамкой считается только нарисованное.</summary>
        public bool Ink { get; init; }
        /// <summary>Получена склейкой слоёв.</summary>
        public bool Merged { get; init; }

        public override Rc Bounds => Ink ? Pixels.ContentBounds.Offset(Place.X, Place.Y) : Place;
        public override DocObject Offset(double dx, double dy) => this with { Place = Place.Offset(dx, dy) };
        public override DocObject RotateIn(int q, double w, double h) =>
            this with { Pixels = Pixels.Rotate(q), Place = TurnRect(Place, q, w, h) };
        public override DocObject FlipIn(bool hor, double w, double h) =>
            this with { Pixels = Pixels.Flip(hor), Place = FlipRect(Place, hor, w, h) };
        public override DocObject ScaleAll(double kx, double ky)
        {
            var t = Ink ? (ImageObject)Detach() : this;
            double x = Num.Round(t.Place.X * kx), y = Num.Round(t.Place.Y * ky);
            return t with { Place = new Rc(x, y, Math.Max(1, Num.Round(t.Place.W * kx)), Math.Max(1, Num.Round(t.Place.H * ky))) };
        }

        /// <summary>Превращает слой карандаша в обычную картинку по размеру нарисованного.</summary>
        public ImageObject Detach()
        {
            if (!Ink) return this;
            var c = Pixels.ContentBounds;
            if (c.IsEmpty) return this with { Ink = false };
            return this with { Ink = false, Pixels = Pixels.Crop((int)c.X, (int)c.Y, (int)c.W, (int)c.H), Place = Bounds };
        }
    }

    /// <summary>Текст. Остаётся текстом до закрытия документа.</summary>
    public sealed record TextObject : DocObject
    {
        public string Text { get; init; } = "";
        public string Font { get; init; } = "Segoe UI";
        public double Size { get; init; } = 24;
        public bool Bold { get; init; }
        public bool Italic { get; init; }
        public bool Underline { get; init; }
        public bool Strike { get; init; }
        public TextAlign Align { get; init; }
        public uint Color { get; init; } = 0xFF000000;
        /// <summary>Ширина подбирается по тексту, пока пользователь не потянул рамку.</summary>
        public bool AutoWidth { get; init; } = true;
        public Rc Place { get; init; }
        public int Turn { get; init; }
        public bool FlipH { get; init; }
        public bool FlipV { get; init; }
        /// <summary>Следы ластика (видно там, где непрозрачно). null — ничего не стёрто.</summary>
        public Raster Mask { get; init; }

        /// <summary>Размер блока до поворота.</summary>
        public double BoxW => Turn % 2 == 0 ? Place.W : Place.H;
        public double BoxH => Turn % 2 == 0 ? Place.H : Place.W;

        public TextObject WithBox(double w, double h) =>
            this with { Place = Turn % 2 == 0 ? new Rc(Place.X, Place.Y, w, h) : new Rc(Place.X, Place.Y, h, w) };

        public override Rc Bounds => Place;
        public override DocObject Offset(double dx, double dy) => this with { Place = Place.Offset(dx, dy) };
        public override DocObject RotateIn(int q, double w, double h) =>
            this with { Place = TurnRect(Place, q, w, h), Turn = (((Turn + q) % 4) + 4) % 4, Mask = Mask?.Rotate(q) };
        public override DocObject FlipIn(bool hor, double w, double h) => this with
        {
            Place = FlipRect(Place, hor, w, h), Turn = (4 - Turn) % 4, Mask = Mask?.Flip(hor),
            FlipH = hor ? !FlipH : FlipH, FlipV = hor ? FlipV : !FlipV
        };
        public override DocObject ScaleAll(double kx, double ky)
        {
            double w = Math.Max(1, Num.Round(Place.W * kx)), h = Math.Max(1, Num.Round(Place.H * ky));
            return this with
            {
                Size = Math.Max(1, Size * ky), Place = new Rc(Num.Round(Place.X * kx), Num.Round(Place.Y * ky), w, h),
                Mask = Mask?.Resize((int)w, (int)h)
            };
        }
    }

    /// <summary>Прямоугольник, скруглённый прямоугольник или овал. Контур целиком внутри рамки.</summary>
    public sealed record BoxObject : DocObject
    {
        public BoxKind Kind { get; init; }
        public Rc Place { get; init; }
        public double Thickness { get; init; } = 4;
        public uint Color { get; init; } = 0xFF000000;

        public double CornerRadius => Math.Min(Math.Min(Place.W, Place.H) / 2, Math.Max(8, Math.Min(Place.W, Place.H) * 0.18));
        public override Rc Bounds => Place;
        public override DocObject Offset(double dx, double dy) => this with { Place = Place.Offset(dx, dy) };
        public override DocObject RotateIn(int q, double w, double h) => this with { Place = TurnRect(Place, q, w, h) };
        public override DocObject FlipIn(bool hor, double w, double h) => this with { Place = FlipRect(Place, hor, w, h) };
        public override DocObject ScaleAll(double kx, double ky) => this with
        {
            Place = new Rc(Num.Round(Place.X * kx), Num.Round(Place.Y * ky), Math.Max(1, Num.Round(Place.W * kx)), Math.Max(1, Num.Round(Place.H * ky))),
            Thickness = Math.Max(0.5, Thickness * ky)
        };
    }

    /// <summary>Прямая линия или стрелка от A к B.</summary>
    public sealed record LineObject : DocObject
    {
        public bool Arrow { get; init; }
        public Pt A { get; init; }
        public Pt B { get; init; }
        public double Thickness { get; init; } = 4;
        public uint Color { get; init; } = 0xFF000000;

        public override Rc Bounds
        {
            get
            {
                if (!Arrow) return Rc.FromPoints(A, B).Inflate(Thickness / 2);
                var p = ArrowShape.Outline(A, B, Thickness);
                double x0 = p.Min(q => q.X), y0 = p.Min(q => q.Y);
                return new Rc(x0, y0, p.Max(q => q.X) - x0, p.Max(q => q.Y) - y0);
            }
        }
        public override DocObject Offset(double dx, double dy) => this with { A = A + new Pt(dx, dy), B = B + new Pt(dx, dy) };
        public override DocObject RotateIn(int q, double w, double h) => this with { A = TurnPoint(A, q, w, h), B = TurnPoint(B, q, w, h) };
        public override DocObject FlipIn(bool hor, double w, double h) => this with
        {
            A = hor ? new Pt(w - A.X, A.Y) : new Pt(A.X, h - A.Y),
            B = hor ? new Pt(w - B.X, B.Y) : new Pt(B.X, h - B.Y)
        };
        public override DocObject ScaleAll(double kx, double ky) => this with
        { A = new Pt(A.X * kx, A.Y * ky), B = new Pt(B.X * kx, B.Y * ky), Thickness = Math.Max(0.5, Thickness * ky) };
    }

    /// <summary>Контур стрелки: тонкий хвост, плавное расширение к наконечнику.</summary>
    public static class ArrowShape
    {
        public static Pt[] Outline(Pt a, Pt b, double t)
        {
            var d = b - a; double len = d.Length;
            if (len < 0.5) return new[] { a + new Pt(-.5, -.5), a + new Pt(.5, -.5), a + new Pt(.5, .5), a + new Pt(-.5, .5) };
            var u = d * (1 / len); var n = new Pt(-u.Y, u.X);

            double head = 4.2 * t + 7, half = 1.5 * t + 3.2;      // длина и полуширина наконечника
            double neck = Math.Max(1, t) / 2, tail = Math.Max(0.5, t * 0.175);
            double k = Math.Min(1, len * 0.55 / head);             // короткая стрелка: всё уменьшается вместе
            head *= k; half *= k; neck *= k; tail = Math.Min(tail, neck);

            double bodyEnd = len - head * 0.82;                    // выемка за наконечником
            const int steps = 14;
            var left = new List<Pt>(); var right = new List<Pt>();
            for (int i = 0; i <= steps; i++)
            {
                double s = (double)i / steps;
                double w = tail + (neck - tail) * Math.Pow(s, 1.7);
                var c = a + u * (bodyEnd * s);
                left.Add(c + n * w); right.Add(c - n * w);
            }
            var basePt = a + u * (len - head);
            left.Add(basePt + n * half);
            left.Add(b);
            left.Add(basePt - n * half);
            right.Reverse(); left.AddRange(right);
            return left.ToArray();
        }
    }

    /// <summary>Состояние документа. Неизменяемое, шаг отмены — это просто ссылка на прежнее состояние.</summary>
    public sealed record DocState
    {
        public int W { get; init; } = 1280;
        public int H { get; init; } = 720;
        /// <summary>Под содержимым прозрачность, а не белый лист.</summary>
        public bool Transparent { get; init; }
        /// <summary>Пиксели самого листа, если он уже не просто белый: остаются после обрезки овалом. null — чистый лист.</summary>
        public Raster Background { get; init; }
        public IReadOnlyList<DocObject> Objects { get; init; } = new DocObject[0];

        /// <summary>Документ из открытого файла: холст по размеру картинки, а сама она — обычный объект, как после вставки.</summary>
        public static DocState FromImage(Raster r) => new DocState
        {
            W = r.Width, H = r.Height, Transparent = r.HasTransparency,
            Objects = new DocObject[] { new ImageObject { Pixels = r, Place = new Rc(0, 0, r.Width, r.Height) } }
        };

        public Rc Canvas => new Rc(0, 0, W, H);
        public DocObject Find(int id) => Objects.FirstOrDefault(o => o.Id == id);
        public DocObject Top => Objects.Count == 0 ? null : Objects[Objects.Count - 1];

        public DocState Add(DocObject o) => this with { Objects = Objects.Concat(new[] { o }).ToArray() };
        public DocState Remove(int id) => this with { Objects = Objects.Where(o => o.Id != id).ToArray() };
        public DocState Replace(DocObject n) => this with { Objects = Objects.Select(o => o.Id == n.Id ? n : o).ToArray() };
        public DocState Map(Func<DocObject, DocObject> f) => this with { Objects = Objects.Select(f).Where(o => o != null).ToArray() };

        /// <summary>Ставит объект на место index в списке (0 — самый нижний).</summary>
        public DocState MoveLayer(int id, int index)
        {
            var o = Find(id); if (o == null) return this;
            var rest = Objects.Where(x => x.Id != id).ToList();
            index = Math.Max(0, Math.Min(rest.Count, index));
            if (Objects[index] == o) return this;
            rest.Insert(index, o);
            return this with { Objects = rest.ToArray() };
        }

        public DocState SetHidden(int id, bool hidden)
        {
            var o = Find(id);
            return o == null || o.Hidden == hidden ? this : Replace(o with { Hidden = hidden });
        }

        public DocState ToFront(int id) { var o = Find(id); return o == null ? this : Remove(id).Add(o); }
        public DocState ToBack(int id)
        {
            var o = Find(id);
            return o == null ? this : this with { Objects = new[] { o }.Concat(Objects.Where(x => x.Id != id)).ToArray() };
        }

        static int Side(double v) => (int)Num.Clamp(Num.Round(v), 1, Raster.MaxSide);

        /// <summary>Размер холста без масштабирования содержимого.</summary>
        public DocState ResizeCanvas(double w, double h)
        {
            int nw = Side(w), nh = Side(h);
            var bg = Background;
            if (bg != null && (bg.Width > nw || bg.Height > nh)) bg = bg.Crop(0, 0, Math.Min(nw, bg.Width), Math.Min(nh, bg.Height));
            return this with { W = nw, H = nh, Background = bg };
        }

        /// <summary>Меняет размер холста с указанных сторон. При сдвиге левого или верхнего края картинка относительно объектов не двигается.</summary>
        public DocState ResizeCanvasFrom(double w, double h, bool left, bool top)
        {
            int nw = Side(w), nh = Side(h), dx = left ? nw - W : 0, dy = top ? nh - H : 0;
            if (dx == 0 && dy == 0) return ResizeCanvas(nw, nh);
            var bg = Background;
            if (bg != null) bg = bg.Crop(-dx, -dy, Math.Max(1, Math.Min(nw, bg.Width + dx)), Math.Max(1, Math.Min(nh, bg.Height + dy)));
            return this with { W = nw, H = nh, Background = bg, Objects = Objects.Select(o => o.Offset(dx, dy)).ToArray() };
        }

        /// <summary>Часть объекта скрыта за краем холста. У линии важны концы: толщина у самого края не считается.</summary>
        public bool Overflows(DocObject o)
        {
            var b = o is LineObject l ? Rc.FromPoints(l.A, l.B) : o.Bounds; const double e = 0.5;
            return b.X < -e || b.Y < -e || b.Right > W + e || b.Bottom > H + e;
        }

        /// <summary>Холст растёт, если объект в него не помещается. Уменьшаться сам не может.</summary>
        public DocState GrowTo(double w, double h) =>
            w <= W && h <= H ? this : this with { W = Side(Math.Max(W, w)), H = Side(Math.Max(H, h)) };

        public DocState CropTo(Rc r)
        {
            r = r.RoundOut();
            return this with
            {
                W = Side(r.W), H = Side(r.H),
                Background = Background?.Crop((int)r.X, (int)r.Y, Side(r.W), Side(r.H)),
                Objects = Objects.Where(o => o.Bounds.Intersects(r)).Select(o => o.Offset(-r.X, -r.Y)).ToArray()
            };
        }

        public DocState Rotate(int q)
        {
            bool odd = q % 2 != 0;
            var bg = Background;
            // фон может быть меньше холста: перед поворотом дополняем его до полного листа
            if (bg != null) bg = bg.Crop(0, 0, W, H).Rotate(q);
            return this with { W = odd ? H : W, H = odd ? W : H, Background = bg, Objects = Objects.Select(o => o.RotateIn(q, W, H)).ToArray() };
        }

        public DocState Flip(bool hor) => this with
        {
            Background = Background?.Crop(0, 0, W, H).Flip(hor),
            Objects = Objects.Select(o => o.FlipIn(hor, W, H)).ToArray()
        };

        public DocState Scale(double w, double h)
        {
            int nw = Side(w), nh = Side(h);
            return this with
            {
                W = nw, H = nh, Background = Background?.Crop(0, 0, W, H).Resize(nw, nh),
                Objects = Objects.Select(o => o.ScaleAll((double)nw / W, (double)nh / H)).ToArray()
            };
        }
    }

    /// <summary>Открытый документ: содержимое, история отмены, выбранный объект. Инструменты и цвета общие, они в Editor.</summary>
    public sealed class Document
    {
        internal readonly History History;
        internal DocState Saved;
        internal int SelectedId;
        public Document(DocState s) { History = new History(s); Saved = s; }
        public DocState State => History.Current;
        public bool IsDirty => !ReferenceEquals(Saved, History.Current);
    }

    /// <summary>Отмена и повтор.</summary>
    public sealed class History
    {
        public const int Limit = 200;
        readonly List<DocState> undo = new List<DocState>();
        readonly List<DocState> redo = new List<DocState>();
        string lastKey;
        public DocState Current { get; private set; }
        public History(DocState s) { Current = s; }
        public bool CanUndo => undo.Count > 0;
        public bool CanRedo => redo.Count > 0;

        /// <summary>key объединяет серию одинаковых мелких правок (ползунок, стрелки клавиатуры) в один шаг.</summary>
        public void Push(DocState s, string key = null)
        {
            if (ReferenceEquals(s, Current)) return;
            if (key == null || key != lastKey) { undo.Add(Current); if (undo.Count > Limit) undo.RemoveAt(0); }
            redo.Clear(); Current = s; lastKey = key;
        }
        public void BreakSeries() => lastKey = null;
        public void Undo() { if (!CanUndo) return; redo.Add(Current); Current = undo[undo.Count - 1]; undo.RemoveAt(undo.Count - 1); lastKey = null; }
        public void Redo() { if (!CanRedo) return; undo.Add(Current); Current = redo[redo.Count - 1]; redo.RemoveAt(redo.Count - 1); lastKey = null; }
    }
}
