using System;
using System.Collections.Generic;
using System.Linq;

namespace Paintix.Core
{
    public enum Tool { Cursor, SelectRect, SelectEllipse, Text, Pencil, Eraser, Picker, Line, Arrow, Rect, RoundRect, Ellipse }
    public enum CursorKind { Arrow, Move, SizeNWSE, SizeNESW, SizeWE, SizeNS, Cross, Text, Brush, Picker }
    public enum CanvasGrip { None, E, S, SE }

    /// <summary>Что ядру нужно от графической части.</summary>
    public interface IRenderer
    {
        /// <summary>Превращает объект в пиксели; origin — левый верхний угол на холсте.</summary>
        Raster Rasterize(DocObject o, out Pt origin);
        /// <summary>Видимый результат в области r.</summary>
        Raster Flatten(DocState s, Rc r);
        /// <summary>Подбирает высоту (и ширину, если она автоматическая) текстового блока.</summary>
        TextObject Measure(TextObject t, double maxWidth);
    }

    /// <summary>Вся логика инструментов. Не зависит от окна, поэтому проверяется автотестами.</summary>
    public sealed class Editor
    {
        readonly IRenderer renderer;
        History history;
        DocState saved, preview;

        public event Action Changed;
        public event Action ToolChanged;
        /// <summary>Открыть редактор текста: существующий объект или заготовка нового.</summary>
        public event Action<TextObject, bool> EditText;

        public Editor(IRenderer r) { renderer = r; Reset(new DocState()); }

        // ---- состояние ----
        public DocState State => preview ?? history.Current;
        public DocState Committed => history.Current;
        public bool IsDirty => !ReferenceEquals(saved, history.Current);
        public bool CanUndo => history.CanUndo;
        public bool CanRedo => history.CanRedo;
        public int SelectedId { get; private set; }
        public DocObject Selected => SelectedId == 0 ? null : State.Find(SelectedId);
        public Region Marquee { get; private set; }
        public bool HasSelection => Marquee != null || Selected != null;
        public bool Busy => action != Act.None;

        Tool tool = Tool.Cursor, toolBeforePicker = Tool.Cursor;
        public Tool Tool { get => tool; set => SetTool(value); }
        public uint Color { get; private set; } = 0xFF000000;
        public double LineThickness { get; private set; } = 5;
        public double PencilSize { get; private set; } = 3;
        public double EraserSize { get; private set; } = 24;
        public TextObject TextStyle { get; private set; } = new TextObject();

        /// <summary>Сколько единиц экрана в одном пикселе холста.</summary>
        public double ViewScale { get; set; } = 1;
        /// <summary>Левый верхний угол видимой части холста: сюда вставляются картинки.</summary>
        public Pt ViewOrigin { get; set; }

        public void Reset(DocState s)
        {
            history = new History(s); saved = s; preview = null; action = Act.None;
            SelectedId = 0; Marquee = null; Raise();
        }
        public void MarkSaved() { saved = history.Current; Raise(); }
        void Raise() => Changed?.Invoke();

        void Push(DocState s, string key = null) { preview = null; history.Push(s, key); Raise(); }

        public void SetTool(Tool t)
        {
            Cancel();
            if (t == Tool.Picker && tool != Tool.Picker) toolBeforePicker = tool;
            tool = t;
            if (t != Tool.Cursor && t != Tool.Picker) SelectedId = 0;
            if (t != Tool.SelectRect && t != Tool.SelectEllipse && t != Tool.Picker) Marquee = null;
            history.BreakSeries();
            ToolChanged?.Invoke(); Raise();
        }

        /// <summary>После вставки и рисования объект сразу активен.</summary>
        void Activate(int id) { SelectedId = id; Marquee = null; if (tool != Tool.Cursor) { tool = Tool.Cursor; ToolChanged?.Invoke(); } }

        public void Select(int id) { SelectedId = State.Find(id) == null ? 0 : id; Marquee = null; Raise(); }
        public void ClearSelection() { SelectedId = 0; Marquee = null; Raise(); }

        // ---- настройки инструментов; действуют и на выбранный объект ----
        public void SetColor(uint c)
        {
            Color = c; TextStyle = TextStyle with { Color = c };
            var o = Selected; DocObject n = null;
            if (o is TextObject t) n = t with { Color = c };
            else if (o is BoxObject b) n = b with { Color = c };
            else if (o is LineObject l) n = l with { Color = c };
            if (n != null && n != o) Push(State.Replace(n), "color" + o.Id); else Raise();
        }

        public double ActiveSize
        {
            get
            {
                if (Selected is BoxObject b) return b.Thickness;
                if (Selected is LineObject l) return l.Thickness;
                return tool == Tool.Eraser ? EraserSize : tool == Tool.Pencil ? PencilSize : LineThickness;
            }
        }

        public void SetSize(double v)
        {
            var o = Selected;
            if (tool == Tool.Eraser) EraserSize = Num.Clamp(v, 1, 200);
            else if (tool == Tool.Pencil) PencilSize = Num.Clamp(v, 1, 50);
            else LineThickness = v = Num.Clamp(v, 1, 50);
            DocObject n = null;
            if (o is BoxObject b) n = b with { Thickness = v };
            else if (o is LineObject l) n = l with { Thickness = v };
            if (n != null && n != o) Push(State.Replace(n), "size" + o.Id); else Raise();
        }

        /// <summary>Меняет оформление: выбранного текста и всех следующих.</summary>
        public void SetTextStyle(Func<TextObject, TextObject> f)
        {
            TextStyle = f(TextStyle);
            if (Selected is TextObject t)
            {
                var n = f(t) with { Mask = null };
                Push(State.Replace(Fit(n)), "style" + t.Id);
            }
            else Raise();
        }

        TextObject Fit(TextObject t)
        {
            var m = renderer.Measure(t, Math.Max(20, (t.Turn % 2 == 0 ? State.W : State.H) - (t.Turn % 2 == 0 ? t.Place.X : t.Place.Y)));
            var p = Rules.ClampMove(m.Place.X, m.Place.Y, m.Place.W, m.Place.H, State.W, State.H);
            return (TextObject)m.MoveTo(p.X, p.Y);
        }

        /// <summary>Принимает текст из поля ввода. Пустой текст удаляет объект.</summary>
        public void CommitText(TextObject t)
        {
            var old = Committed.Find(t.Id) as TextObject;
            if (string.IsNullOrWhiteSpace(t.Text)) { if (old != null) Push(Committed.Remove(t.Id)); SelectedId = 0; Raise(); return; }
            TextStyle = t with { Id = TextStyle.Id, Text = "", Mask = null, Turn = 0, FlipH = false, FlipV = false, AutoWidth = true };
            if (old != null && old with { Mask = null } == t with { Mask = null }) { Activate(t.Id); Raise(); return; }
            t = t with { Mask = null };
            Push(old != null ? Committed.Replace(t) : Committed.Add(t));
            Activate(t.Id); Raise();
        }

        // ---- попадание ----
        public Rc ToView(Rc r) => new Rc(r.X * ViewScale, r.Y * ViewScale, r.W * ViewScale, r.H * ViewScale);

        public DocObject HitObject(Pt p, double reach = 0)
        {
            double tol = reach > 0 ? reach : 5 / ViewScale;
            for (int i = State.Objects.Count - 1; i >= 0; i--) if (HitVisible(State.Objects[i], p, tol)) return State.Objects[i];
            for (int i = State.Objects.Count - 1; i >= 0; i--)
                if (State.Objects[i] is ImageObject m && !m.Ink && m.Bounds.Contains(p)) return m;
            return null;
        }

        bool HitVisible(DocObject o, Pt p, double tol)
        {
            if (!o.Bounds.Inflate(tol).Contains(p)) return false;
            if (o is TextObject) return o.Bounds.Contains(p);
            if (o is ImageObject m)
            {
                double k = m.Pixels.Width / m.Place.W;
                return m.Pixels.AnyInCircle((p.X - m.Place.X) * k, (p.Y - m.Place.Y) * k, (m.Ink ? tol : Math.Min(1, tol)) * k);
            }
            return HitInk(o, p, tol);
        }

        bool HitInk(DocObject o, Pt p, double radius)
        {
            if (o is ImageObject m)
            {
                double k = m.Pixels.Width / m.Place.W;
                return m.Pixels.AnyInCircle((p.X - m.Place.X) * k, (p.Y - m.Place.Y) * k, radius * k);
            }
            if (!o.Bounds.Inflate(radius + 1).Contains(p)) return false;
            var r = renderer.Rasterize(o, out var at);
            return r.AnyInCircle(p.X - at.X, p.Y - at.Y, radius);
        }

        Grip HitSelected(Pt p)
        {
            var o = Selected;
            if (o == null) return Grip.None;
            var v = new Pt(p.X * ViewScale, p.Y * ViewScale);
            if (o is LineObject l)
            {
                if ((new Pt(l.B.X * ViewScale, l.B.Y * ViewScale) - v).Length <= Rules.GripReach) return Grip.PointB;
                if ((new Pt(l.A.X * ViewScale, l.A.Y * ViewScale) - v).Length <= Rules.GripReach) return Grip.PointA;
                return HitVisible(l, p, 7 / ViewScale) ? Grip.Move : Grip.None;
            }
            var box = ToView(o.Bounds);
            var g = Rules.HitBox(box, v, x => ShowsGrip(o, box, x));
            if (g != Grip.Move) return g;
            // Объект, лежащий выше выбранного, важнее: иначе текст на картинке не выбрать.
            if (Math.Min(box.W, box.H) >= Rules.SmallSide)
            {
                var top = HitObject(p);
                if (top != null && top.Id != o.Id)
                {
                    if (IndexOf(top.Id) > IndexOf(o.Id)) return Grip.None;
                    // Рамка вокруг текста не должна мешать выбрать сам текст.
                    if (o is BoxObject && !(top is ImageObject) && !HitVisible(o, p, 5 / ViewScale)) return Grip.None;
                }
            }
            return Grip.Move;
        }

        static bool IsShapeTool(Tool t) => t >= Tool.Line;

        /// <summary>Активная рамка: у «Курсора» — любого объекта, у фигур — только что нарисованной.</summary>
        Grip HitActive(Pt p)
        {
            if (tool == Tool.Cursor) return HitSelected(p);
            if (!IsShapeTool(tool) || Selected == null) return Grip.None;
            var g = HitSelected(p);
            return g == Grip.Move && !HitVisible(Selected, p, 4 / ViewScale) ? Grip.None : g;
        }

        int IndexOf(int id) { for (int i = 0; i < State.Objects.Count; i++) if (State.Objects[i].Id == id) return i; return -1; }

        /// <summary>У текста рамкой меняется только ширина строки.</summary>
        public static bool TextGrip(TextObject t, Grip g) => t.Turn % 2 == 0 ? g == Grip.E || g == Grip.W : g == Grip.N || g == Grip.S;

        /// <summary>Какие маркеры есть у рамки box. У текста боковые видны при любой высоте строки.</summary>
        public static bool ShowsGrip(DocObject o, Rc box, Grip g) => o is TextObject t ? TextGrip(t, g) : Rules.HasGrip(box, g);

        public CanvasGrip HitCanvasGrip(Pt p)
        {
            if (HitActive(p) != Grip.None) return CanvasGrip.None;
            var v = new Pt(p.X * ViewScale, p.Y * ViewScale);
            foreach (var g in new[] { CanvasGrip.SE, CanvasGrip.E, CanvasGrip.S })
            { var c = CanvasGripPoint(g); if (Math.Abs(c.X - v.X) <= 7 && Math.Abs(c.Y - v.Y) <= 7) return g; }
            return CanvasGrip.None;
        }

        /// <summary>Маркеры холста стоят чуть снаружи, чтобы не совпадать с маркерами картинки во весь холст.</summary>
        public Pt CanvasGripPoint(CanvasGrip g)
        {
            double w = State.W * ViewScale, h = State.H * ViewScale; const double o = 12;
            return g == CanvasGrip.E ? new Pt(w + o, h / 2) : g == CanvasGrip.S ? new Pt(w / 2, h + o) : new Pt(w + o, h + o);
        }

        public CursorKind CursorAt(Pt p)
        {
            var g = active != Grip.None && Busy ? active : Grip.None;
            if (action == Act.Canvas) return canvasGrip == CanvasGrip.E ? CursorKind.SizeWE : canvasGrip == CanvasGrip.S ? CursorKind.SizeNS : CursorKind.SizeNWSE;
            if (action == Act.None)
            {
                g = HitActive(p);
                if (g == Grip.None)
                    switch (HitCanvasGrip(p))
                    {
                        case CanvasGrip.E: return CursorKind.SizeWE;
                        case CanvasGrip.S: return CursorKind.SizeNS;
                        case CanvasGrip.SE: return CursorKind.SizeNWSE;
                    }
            }
            switch (g)
            {
                case Grip.Move: return CursorKind.Move;
                case Grip.NW: case Grip.SE: return CursorKind.SizeNWSE;
                case Grip.NE: case Grip.SW: return CursorKind.SizeNESW;
                case Grip.E: case Grip.W: return CursorKind.SizeWE;
                case Grip.N: case Grip.S: return CursorKind.SizeNS;
                case Grip.PointA: case Grip.PointB: return CursorKind.Cross;
            }
            switch (tool)
            {
                case Tool.Cursor: return HitObject(p) != null ? CursorKind.Move : CursorKind.Arrow;
                case Tool.Text: return CursorKind.Text;
                case Tool.Pencil: case Tool.Eraser: return CursorKind.Brush;
                case Tool.Picker: return CursorKind.Picker;
                default: return CursorKind.Cross;
            }
        }

        // ---- мышь ----
        enum Act { None, Move, Resize, Point, Canvas, Marquee, Shape, Stroke }
        Act action; Grip active; CanvasGrip canvasGrip;
        Pt down, last; DocObject original; bool moved, wasSelected;
        StrokeSession stroke; int strokeTarget; DocState strokeBase; Pt strokePrev; bool strokeBackground;
        const int NoTarget = -1;

        public void MouseDown(Pt p, bool shift)
        {
            if (Busy) Cancel();
            down = last = p; moved = false; active = Grip.None; history.BreakSeries();

            if (tool == Tool.Picker) { PickColor(p); SetTool(toolBeforePicker); return; }

            var hot = HitActive(p);
            if (tool == Tool.Cursor || hot != Grip.None)
            {
                var g = hot;
                wasSelected = g != Grip.None;
                if (g == Grip.None)
                {
                    if (BeginCanvas(p)) return;
                    var o = HitObject(p);
                    SelectedId = o?.Id ?? 0; Marquee = null;
                    if (o == null) { Raise(); return; }
                    g = Grip.Move;
                }
                original = Selected; active = g;
                action = g == Grip.Move ? Act.Move : g == Grip.PointA || g == Grip.PointB ? Act.Point : Act.Resize;
                Raise(); return;
            }
            if (BeginCanvas(p)) return;

            switch (tool)
            {
                case Tool.SelectRect: case Tool.SelectEllipse:
                    Marquee = null; action = Act.Marquee; Raise(); break;
                case Tool.Text:
                    var hit = State.Objects.LastOrDefault(o => o is TextObject && o.Bounds.Contains(p)) as TextObject;
                    if (hit != null) { SelectedId = hit.Id; Raise(); EditText?.Invoke(hit, false); }
                    else if (State.Canvas.Contains(p))
                        EditText?.Invoke(TextStyle with { Id = DocObject.NewId(), Text = "", Color = Color, AutoWidth = true, Place = new Rc(Math.Floor(p.X), Math.Max(0, Math.Floor(p.Y - TextStyle.Size * 0.65)), 4, TextStyle.Size * 1.35) }, true);
                    break;
                case Tool.Pencil: case Tool.Eraser: BeginStroke(p); break;
                default: SelectedId = 0; action = Act.Shape; original = null; Raise(); break;
            }
        }

        bool BeginCanvas(Pt p)
        {
            canvasGrip = HitCanvasGrip(p);
            if (canvasGrip == CanvasGrip.None) return false;
            action = Act.Canvas; return true;
        }

        public void MouseMove(Pt p, bool shift)
        {
            if (!Busy) return;
            if (!moved && action != Act.Stroke && (p - down).Length * ViewScale < 2) return;
            moved = true; last = p; var d = p - down; var s = Committed;
            switch (action)
            {
                case Act.Move:
                {
                    var b = original.Bounds;
                    double nx = Num.Round(b.X + d.X), ny = Num.Round(b.Y + d.Y);
                    if (original is LineObject) { nx = b.X + Num.Round(d.X); ny = b.Y + Num.Round(d.Y); }
                    var c = Rules.ClampMove(nx, ny, b.W, b.H, s.W, s.H);
                    preview = s.Replace(Loose(original).MoveTo(c.X, c.Y)); break;
                }
                case Act.Resize: preview = s.Replace(ResizeBy(original, active, d, shift)); break;
                case Act.Point:
                {
                    var l = (LineObject)original;
                    var q = new Pt(Num.Clamp(p.X, 0, s.W), Num.Clamp(p.Y, 0, s.H));
                    if (shift) q = Rules.SnapAngle(active == Grip.PointA ? l.B : l.A, q);
                    preview = s.Replace(active == Grip.PointA ? l with { A = q } : l with { B = q }); break;
                }
                case Act.Canvas:
                    preview = s.ResizeCanvas(canvasGrip == CanvasGrip.S ? s.W : s.W + d.X, canvasGrip == CanvasGrip.E ? s.H : s.H + d.Y); break;
                case Act.Marquee:
                {
                    var r = Rules.DragRect(down, p, shift, s.W, s.H);
                    Marquee = r.IsEmpty ? null : new Region(r, tool == Tool.SelectEllipse); break;
                }
                case Act.Shape: UpdateShape(p, shift); break;
                case Act.Stroke: ContinueStroke(p); break;
            }
            Raise();
        }

        public void MouseUp(Pt p, bool shift)
        {
            if (!Busy) return;
            if (moved || action == Act.Stroke) MouseMove(p, shift);
            var a = action; var result = preview;
            action = Act.None; preview = null;
            switch (a)
            {
                case Act.Stroke: EndStroke(result); break;
                case Act.Shape:
                    if (result != null && moved)
                    {
                        // Инструмент остаётся активным: можно ставить стрелки одну за другой.
                        // Последняя фигура выбрана: её можно сразу перекрасить или поправить.
                        Push(result); SelectedId = original.Id;
                    }
                    break;
                case Act.Move:
                    if (moved && result != null) Push(result);
                    else if (!moved && wasSelected && original is TextObject t) EditText?.Invoke(t, false);
                    break;
                case Act.Marquee: case Act.None: break;
                default: if (moved && result != null) Push(result); break;
            }
            active = Grip.None; stroke = null; Raise();
        }

        /// <summary>Прерывает незаконченное движение мышью.</summary>
        public bool Cancel()
        {
            if (!Busy) return false;
            action = Act.None; preview = null; stroke = null; active = Grip.None; Raise(); return true;
        }

        public void Escape()
        {
            if (Cancel()) return;
            if (tool == Tool.Picker) { SetTool(toolBeforePicker); return; }
            ClearSelection();
        }

        static DocObject Loose(DocObject o) => o is ImageObject m && m.Ink ? m.Detach() : o;

        DocObject ResizeBy(DocObject o, Grip g, Pt d, bool shift)
        {
            var s = Committed;
            switch (Loose(o))
            {
                case ImageObject m:
                    return m with { Place = Rules.ResizeLocked(m.Place, g, d, (double)m.Pixels.Width / m.Pixels.Height, s.W, s.H) };
                case BoxObject b:
                    return b with { Place = Rules.ResizeFree(b.Place, g, d, shift, s.W, s.H) };
                case TextObject t:
                {
                    var r = Rules.ResizeFree(t.Place, g, d, false, s.W, s.H);
                    bool odd = t.Turn % 2 != 0; double w = Math.Max(16, odd ? r.H : r.W);
                    if (g == Grip.W) r.X = t.Place.Right - w;
                    if (g == Grip.N) r.Y = t.Place.Bottom - w;
                    var n = (t with { AutoWidth = false, Mask = null, Place = new Rc(r.X, r.Y, t.Place.W, t.Place.H) }).WithBox(w, t.BoxH);
                    return renderer.Measure(n, w);
                }
                default: return o;
            }
        }

        void UpdateShape(Pt p, bool shift)
        {
            var s = Committed; DocObject o;
            if (original == null) original = new LineObject();   // держим один Id на всё рисование
            int id = original.Id;
            if (tool == Tool.Line || tool == Tool.Arrow)
            {
                var a = ClampPoint(down); var b = shift ? ClampPoint(Rules.SnapAngle(a, p)) : ClampPoint(p);
                o = new LineObject { Id = id, A = a, B = b, Arrow = tool == Tool.Arrow, Thickness = LineThickness, Color = Color };
            }
            else
            {
                var r = Rules.DragRect(down, p, shift, s.W, s.H);
                if (r.IsEmpty) { preview = null; return; }
                var kind = tool == Tool.Rect ? BoxKind.Rect : tool == Tool.RoundRect ? BoxKind.RoundRect : BoxKind.Ellipse;
                o = new BoxObject { Id = id, Place = r, Kind = kind, Thickness = LineThickness, Color = Color };
            }
            preview = s.Add(o);
        }

        Pt ClampPoint(Pt p) => new Pt(Num.Clamp(p.X, 0, Committed.W), Num.Clamp(p.Y, 0, Committed.H));

        // ---- карандаш и ластик ----
        void BeginStroke(Pt p)
        {
            action = Act.Stroke; strokeBase = Committed; stroke = null; strokePrev = p; strokeBackground = false; strokeTarget = NoTarget;
            if (tool == Tool.Pencil)
            {
                var s = strokeBase; var ink = s.Top as ImageObject;
                var canvas = new Rc(0, 0, s.W, s.H);
                if (ink != null && ink.Ink)
                    ink = ink with { Pixels = ink.Pixels.Crop((int)-ink.Place.X, (int)-ink.Place.Y, s.W, s.H), Place = canvas };
                else ink = new ImageObject { Ink = true, Pixels = Raster.Empty(s.W, s.H), Place = canvas };
                strokeBase = s.Find(ink.Id) == null ? s.Add(ink) : s.Replace(ink);
                strokeTarget = ink.Id;
                stroke = new StrokeSession(ink.Pixels, PencilSize / 2, false, Color);
            }
            ContinueStroke(p); Raise();
        }

        void ContinueStroke(Pt p)
        {
            if (stroke == null && tool == Tool.Eraser) FindEraserTarget(strokePrev, p);
            if (stroke != null)
            {
                if (strokeBackground)
                {
                    stroke.Segment(strokePrev, p);
                    preview = strokeBase with { Background = stroke.Current };
                }
                else
                {
                    var m = (ImageObject)null; var o = strokeBase.Find(strokeTarget); Rc place; double kx, ky;
                    if (o is TextObject t) { place = t.Place; kx = ky = 1; }
                    else { m = (ImageObject)o; place = m.Place; kx = m.Pixels.Width / place.W; ky = m.Pixels.Height / place.H; }
                    stroke.Segment(new Pt((strokePrev.X - place.X) * kx, (strokePrev.Y - place.Y) * ky), new Pt((p.X - place.X) * kx, (p.Y - place.Y) * ky));
                    preview = strokeBase.Replace(m != null ? m with { Pixels = stroke.Current } : (DocObject)(((TextObject)o) with { Mask = stroke.Current }));
                }
            }
            strokePrev = p;
        }

        /// <summary>
        /// Ластик стирает один слой: верхний из тех, которых коснулся первым. Под ним открывается то, что ниже.
        /// </summary>
        void FindEraserTarget(Pt from, Pt to)
        {
            double r = EraserSize / 2; var s = strokeBase;
            // Слой ищем ближе к центру кисти: по краям от прошлого прохода остаётся полупрозрачная кромка.
            double core = r * 0.6;
            int n = Math.Max(1, (int)((to - from).Length / Math.Max(1, r / 2)));
            for (int i = 0; i <= n; i++)
            {
                var p = from + (to - from) * ((double)i / n);
                for (int k = s.Objects.Count - 1; k >= 0; k--)
                {
                    var o = s.Objects[k];
                    if (!HitInk(o, p, core)) continue;
                    if (o is TextObject t)
                    {
                        var mask = t.Mask ?? Raster.Solid((int)Math.Ceiling(t.Place.W), (int)Math.Ceiling(t.Place.H), 0xFFFFFFFF);
                        stroke = new StrokeSession(mask, r, true, 0);
                    }
                    else
                    {
                        var m = o as ImageObject;
                        if (m == null) { m = ToImage(o); strokeBase = s.Replace(m); }
                        stroke = new StrokeSession(m.Pixels, r * m.Pixels.Width / m.Place.W, true, 0);
                    }
                    strokeTarget = o.Id; strokePrev = p; return;
                }
                if (s.Background != null && s.Background.AnyInCircle(p.X, p.Y, core))
                { strokeBackground = true; stroke = new StrokeSession(s.Background, r, true, 0); strokePrev = p; return; }
            }
        }

        ImageObject ToImage(DocObject o)
        {
            var r = renderer.Rasterize(o, out var at);
            return new ImageObject { Id = o.Id, Pixels = r, Place = new Rc(at.X, at.Y, r.Width, r.Height) };
        }

        void EndStroke(DocState result)
        {
            stroke = null;
            if (result == null) return;
            if (tool == Tool.Eraser && !strokeBackground && IsGone(result.Find(strokeTarget))) result = result.Remove(strokeTarget);
            Push(result);
        }

        bool IsGone(DocObject o)
        {
            if (o is ImageObject m) return m.Pixels.IsBlank;
            if (o is TextObject t && t.Mask != null) return renderer.Rasterize(t, out _).IsBlank;
            return false;
        }

        public void PickColor(Pt p)
        {
            if (!State.Canvas.Contains(p)) return;
            uint c = renderer.Flatten(State, new Rc(Math.Floor(p.X), Math.Floor(p.Y), 1, 1)).Pixel(0, 0);
            uint a = c >> 24;
            if (a == 0) return;
            uint U(int sh) => Math.Min(255, (((c >> sh) & 255) * 255 + a / 2) / a);
            SetColor(0xFF000000 | U(16) << 16 | U(8) << 8 | U(0));
        }

        // ---- команды ----
        public void Undo() { Cancel(); history.Undo(); AfterJump(); }
        public void Redo() { Cancel(); history.Redo(); AfterJump(); }
        void AfterJump() { if (State.Find(SelectedId) == null) SelectedId = 0; Marquee = null; Raise(); }

        /// <summary>Вставка картинки. Если она больше холста, холст растёт под неё; меньше — холст не меняется.</summary>
        public void PasteImage(Raster r)
        {
            Cancel();
            var s = Committed.GrowTo(r.Width, r.Height);
            var at = Rules.ClampMove(Math.Floor(ViewOrigin.X), Math.Floor(ViewOrigin.Y), r.Width, r.Height, s.W, s.H);
            PasteObject(new ImageObject { Pixels = r, Place = new Rc(at.X, at.Y, r.Width, r.Height) });
        }

        public void PasteText(string text)
        {
            Cancel();
            var t = TextStyle with { Id = DocObject.NewId(), Text = text, Color = Color, AutoWidth = true, Place = new Rc(Math.Max(0, Math.Floor(ViewOrigin.X)), Math.Max(0, Math.Floor(ViewOrigin.Y)), 4, 4) };
            PasteObject(renderer.Measure(t, Math.Max(40, State.W - t.Place.X)));
        }

        /// <summary>Вставка копии объекта: текст остаётся текстом.</summary>
        public void PasteObject(DocObject o)
        {
            Cancel();
            o = o with { Id = DocObject.NewId() };
            var b = o.Bounds; var s = Committed.GrowTo(Math.Ceiling(b.W), Math.Ceiling(b.H));
            var at = Rules.ClampMove(b.X, b.Y, b.W, b.H, s.W, s.H);
            Push(s.Add(o.MoveTo(at.X, at.Y))); Activate(o.Id); Raise();
        }

        /// <summary>Что попадёт в буфер обмена.</summary>
        public Raster CopyPixels()
        {
            if (Marquee != null)
            {
                var r = renderer.Flatten(State, Marquee.Rect);
                return Marquee.Ellipse ? r.Erase(Marquee, Marquee.Rect, true) : r;
            }
            return Selected == null ? null : renderer.Rasterize(Loose(Selected), out _);
        }
        public DocObject CopyObject() => Marquee == null && Selected != null ? Loose(Selected) : null;

        public void Delete()
        {
            Cancel();
            if (Marquee != null) { var s = CutRegion(State, Marquee); Marquee = null; Push(s); }
            else if (Selected != null) { var s = State.Remove(SelectedId); SelectedId = 0; Push(s); }
            Raise();
        }

        DocState CutRegion(DocState s, Region r)
        {
            s = s.Map(o =>
            {
                if (!o.Bounds.Intersects(r.Rect)) return o;
                if (!r.Ellipse && r.Rect.Contains(o.Bounds)) return null;
                return EraseObject(o, r, false);
            });
            return s.Background == null ? s : s with { Background = s.Background.Erase(r, new Rc(0, 0, s.Background.Width, s.Background.Height), false) };
        }

        DocObject EraseObject(DocObject o, Region r, bool outside)
        {
            if (o is TextObject t)
            {
                var mask = t.Mask ?? Raster.Solid((int)Math.Ceiling(t.Place.W), (int)Math.Ceiling(t.Place.H), 0xFFFFFFFF);
                var n = t with { Mask = mask.Erase(r, t.Place, outside) };
                return IsGone(n) ? null : n;
            }
            var m = o as ImageObject ?? ToImage(o);
            m = m with { Pixels = m.Pixels.Erase(r, m.Place, outside) };
            return m.Pixels.IsBlank ? null : m;
        }

        public void SelectAll()
        {
            SetTool(Tool.SelectRect);
            Marquee = new Region(State.Canvas, false); Raise();
        }

        public bool CanCrop => HasSelection;

        /// <summary>Холст подгоняется под выделение или под края выбранного объекта.</summary>
        public void Crop()
        {
            Cancel(); var s = State;
            if (Marquee != null)
            {
                var m = Marquee; Marquee = null;
                if (m.Ellipse)
                {
                    // Углы становятся прозрачными, поэтому белый лист превращаем в настоящие пиксели.
                    var sheet = s.Transparent ? Raster.Empty(s.W, s.H) : Raster.Solid(s.W, s.H, 0xFFFFFFFF);
                    if (s.Background != null) sheet = s.Transparent ? s.Background.Crop(0, 0, s.W, s.H) : renderer.Flatten(s with { Objects = new DocObject[0] }, s.Canvas);
                    s = s with { Transparent = true, Background = sheet.Erase(m, s.Canvas, true) };
                    s = s.Map(o => o.Bounds.Intersects(m.Rect) ? EraseObject(o, m, true) : null);
                }
                Push(s.CropTo(m.Rect));
            }
            else if (Selected != null) Push(s.CropTo(Selected.Bounds));
        }

        public void Rotate(int q)
        {
            Cancel(); Lift();
            if (Selected != null) ReplaceGrown(Loose(Selected).RotateInPlace(q)); else Push(State.Rotate(q));
        }

        public void Flip(bool horizontal)
        {
            Cancel(); Lift();
            if (Selected != null) ReplaceGrown(Loose(Selected).FlipInPlace(horizontal)); else Push(State.Flip(horizontal));
        }

        /// <summary>Выделенная область превращается в отдельную картинку. Шаг отмены добавит следующая команда.</summary>
        void Lift()
        {
            if (Marquee == null) return;
            if (!Marquee.Ellipse && Marquee.Rect.Contains(State.Canvas)) { Marquee = null; SelectedId = 0; return; }
            var m = Marquee; var px = CopyPixels();
            var o = new ImageObject { Pixels = px, Place = m.Rect };
            preview = CutRegion(State, m).Add(o); Activate(o.Id);
        }

        void ReplaceGrown(DocObject o)
        {
            var b = o.Bounds; var s = State.GrowTo(Math.Ceiling(b.W), Math.Ceiling(b.H));
            var at = Rules.ClampMove(b.X, b.Y, b.W, b.H, s.W, s.H);
            Push(s.Replace(o.MoveTo(at.X, at.Y)));
        }

        /// <summary>Текущий размер для окна «Изменить размер».</summary>
        public Pt CurrentSize { get { if (Marquee != null) return new Pt(Marquee.Rect.W, Marquee.Rect.H); var o = Selected; return o == null ? new Pt(State.W, State.H) : new Pt(o.Bounds.W, o.Bounds.H); } }

        /// <summary>Точный размер по ширине, высота считается сама. Без выделения масштабируется весь документ.</summary>
        public void Resize(double w, double h)
        {
            Cancel(); Lift();
            var sel = Selected;
            if (sel == null) { Push(State.Scale(w, h)); return; }
            var o = Loose(sel); var b = o.Bounds; double k = w / b.W;
            DocObject n;
            if (o is ImageObject m)
            {
                var z = Rules.LockedSize(w, (double)m.Pixels.Width / m.Pixels.Height);
                n = m with { Place = new Rc(b.X, b.Y, z.X, z.Y) };
            }
            else if (o is TextObject t) n = renderer.Measure((t with { Size = Math.Max(1, t.Size * k), Mask = null }).WithBox(t.BoxW * k, t.BoxH * k), t.BoxW * k + 2);
            else n = o.ScaleAll(k, k);
            ReplaceGrown(n.MoveTo(b.X, b.Y));
        }

        public void SetCanvas(double w, double h, bool transparent) => Push((Committed with { Transparent = transparent }).ResizeCanvas(w, h));
        public void ToFront() { if (Selected != null) Push(State.ToFront(SelectedId)); }
        public void ToBack() { if (Selected != null) Push(State.ToBack(SelectedId)); }

        public void Nudge(double dx, double dy)
        {
            var o = Selected; if (o == null || Busy) return;
            o = Loose(o); var b = o.Bounds;
            var c = Rules.ClampMove(b.X + dx, b.Y + dy, b.W, b.H, State.W, State.H);
            if (c.X == b.X && c.Y == b.Y) return;
            Push(State.Replace(o.MoveTo(c.X, c.Y)), "nudge" + o.Id);
        }
    }
}
