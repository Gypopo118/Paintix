using System;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Paintix.Core;

namespace Paintix
{
    /// <summary>Масштаб и прокрутка: у каждой вкладки свои.</summary>
    sealed class ViewState { public double Zoom, X, Y; }

    /// <summary>Рабочая область: холст, линейки, прокрутка, масштаб, ввод текста.</summary>
    sealed class Workspace : Grid
    {
        public const double MinZoom = 0.1, MaxZoom = 8;
        const double Gap = 20;

        readonly Editor ed; readonly Painter painter;
        readonly Page page; readonly Ghosts ghosts; readonly Overlay overlay; readonly Ruler top, left;
        readonly ScrollBar vbar = new ScrollBar(), hbar = new ScrollBar { Orientation = Orientation.Horizontal };
        readonly Canvas textLayer = new Canvas { ClipToBounds = true };
        readonly Border corner = new Border();
        readonly Grid view = new Grid { ClipToBounds = true, Focusable = true, FocusVisualStyle = null, Background = Brushes.Transparent };

        TextBox box; TextObject editing;
        double dpi = 1; bool panning; Point panStart; double panX, panY;
        Point baseOrigin;                                 // без учёта сдвига при растягивании холста влево и вверх
        internal Point Origin => new Point(baseOrigin.X + ed.CanvasShift.X * Scale, baseOrigin.Y + ed.CanvasShift.Y * Scale);
        internal Point BaseOrigin => baseOrigin;
        internal double Dpi => dpi;
        internal Pt Pointer; internal bool PointerInside;
        internal bool ShowGrid;

        public double Zoom { get; private set; } = 1;
        public event Action ViewChanged;
        public event Action PointerMoved;
        public event Action<bool> MenuRequested;          // true — меню объекта
        public bool IsEditingText => box != null;
        public TextObject EditingText => editing;

        internal double Scale => Zoom / dpi;              // единиц WPF на пиксель холста
        internal int HiddenId => editing?.Id ?? 0;
        internal Editor Ed => ed; internal Painter Painter => painter;

        public Workspace(Editor ed, Painter painter)
        {
            this.ed = ed; this.painter = painter;
            SetResourceReference(BackgroundProperty, "Work"); UseLayoutRounding = true;
            foreach (var w in new[] { GridLength.Auto, new GridLength(1, GridUnitType.Star), GridLength.Auto })
            { ColumnDefinitions.Add(new ColumnDefinition { Width = w }); RowDefinitions.Add(new RowDefinition { Height = w }); }
            page = new Page(this); ghosts = new Ghosts(this); overlay = new Overlay(this); top = new Ruler(this, true); left = new Ruler(this, false);
            view.Children.Add(page); view.Children.Add(ghosts); view.Children.Add(overlay); view.Children.Add(textLayer);
            corner.SetResourceReference(Border.BackgroundProperty, "Panel");
            Put(corner, 0, 0); Put(top, 0, 1); Put(left, 1, 0); Put(view, 1, 1); Put(vbar, 1, 2); Put(hbar, 2, 1);

            ed.Changed += OnEditorChanged; ed.EditText += (t, isNew) => Dispatcher.BeginInvoke(new Action(() => BeginText(t)));
            ed.ToolChanged += () => overlay.InvalidateVisual();
            view.SizeChanged += (s, e) => Relayout();
            vbar.Scroll += (s, e) => Relayout(); hbar.Scroll += (s, e) => Relayout();
            view.MouseDown += OnDown; view.MouseMove += OnMove; view.MouseUp += OnUp; view.MouseWheel += OnWheel;
            view.MouseLeave += (s, e) => { PointerInside = false; overlay.InvalidateVisual(); PointerMoved?.Invoke(); };
            view.LostMouseCapture += (s, e) => { if (ed.Busy) ed.Cancel(); panning = false; };
            Loaded += (s, e) => { dpi = VisualTreeHelper.GetDpi(this).DpiScaleX; Relayout(); };
        }

        void Put(UIElement e, int row, int col) { SetRow(e, row); SetColumn(e, col); Children.Add(e); }

        public void SetDpi(double d) { dpi = d; Relayout(); }
        public bool Rulers { get => top.Visibility == Visibility.Visible; set { top.Visibility = left.Visibility = corner.Visibility = value ? Visibility.Visible : Visibility.Collapsed; } }
        public bool GridLines { get => ShowGrid; set { ShowGrid = value; page.InvalidateVisual(); } }
        public void FocusView() { if (box != null) box.Focus(); else view.Focus(); }

        void OnEditorChanged() { if (!ed.Busy) Relayout(); else Redraw(); }

        // ---- масштаб и прокрутка ----
        void Relayout()
        {
            double vw = view.ActualWidth, vh = view.ActualHeight; if (vw <= 0 || vh <= 0) return;
            baseOrigin = new Point(Place(hbar, ed.State.W * Scale, vw), Place(vbar, ed.State.H * Scale, vh));
            ed.ViewScale = Scale;
            ed.ViewOrigin = new Pt(Math.Max(0, -baseOrigin.X / Scale), Math.Max(0, -baseOrigin.Y / Scale));
            Redraw(); ViewChanged?.Invoke();
        }

        double Place(ScrollBar b, double size, double room)
        {
            double total = size + 2 * Gap;
            if (total <= room) { b.Visibility = Visibility.Collapsed; b.Value = 0; return Snap((room - size) / 2); }
            b.Visibility = Visibility.Visible; b.Maximum = total - room; b.ViewportSize = room; b.SmallChange = 40; b.LargeChange = room * 0.9;
            b.Value = Num.Clamp(b.Value, 0, b.Maximum);
            return Snap(Gap - b.Value);
        }
        double Snap(double v) => Math.Round(v * dpi) / dpi;

        void Redraw() { page.InvalidateVisual(); ghosts.InvalidateVisual(); overlay.InvalidateVisual(); top.InvalidateVisual(); left.InvalidateVisual(); PlaceText(); }

        internal Pt ToCanvas(Point p) => new Pt((p.X - baseOrigin.X) / Scale, (p.Y - baseOrigin.Y) / Scale);
        internal Point ToView(Pt p) => new Point(p.X * Scale + Origin.X, p.Y * Scale + Origin.Y);

        public void SetZoom(double z, Point? at = null)
        {
            var p = at ?? new Point(view.ActualWidth / 2, view.ActualHeight / 2);
            var c = ToCanvas(p);
            Zoom = Num.Clamp(z, MinZoom, MaxZoom);
            ScrollTo(Gap + c.X * Scale - p.X, Gap + c.Y * Scale - p.Y);
        }

        public ViewState SaveView() => new ViewState { Zoom = Zoom, X = hbar.Value, Y = vbar.Value };
        public void RestoreView(ViewState v) { Zoom = v.Zoom; ScrollTo(v.X, v.Y); }
        void ScrollTo(double x, double y)
        {
            hbar.Maximum = vbar.Maximum = double.MaxValue / 4;      // границы пересчитает Relayout
            hbar.Value = Math.Max(0, x); vbar.Value = Math.Max(0, y); Relayout();
        }

        static readonly double[] Steps = { 0.1, 0.25, 0.5, 0.75, 1, 1.5, 2, 3, 4, 6, 8 };
        public void ZoomStep(int dir, Point? at = null) =>
            SetZoom(dir > 0 ? Steps.FirstOrDefault(s => s > Zoom * 1.01) is var up && up > 0 ? up : MaxZoom : Steps.LastOrDefault(s => s < Zoom * 0.99) is var dn && dn > 0 ? dn : MinZoom, at);

        public void ZoomToFit(bool onlyShrink = false)
        {
            dpi = VisualTreeHelper.GetDpi(this).DpiScaleX;
            double w = view.ActualWidth - 2 * Gap, h = view.ActualHeight - 2 * Gap; if (w <= 0 || h <= 0) return;
            double z = Math.Min(w / ed.State.W, h / ed.State.H) * dpi;
            SetZoom(Math.Min(z, onlyShrink ? 1 : MaxZoom));
        }

        /// <summary>Размер листа, который при 100% заполнит рабочую область почти до краёв.</summary>
        public Pt SheetSize() { dpi = VisualTreeHelper.GetDpi(this).DpiScaleX; return Placement.Sheet(view.ActualWidth * dpi, view.ActualHeight * dpi, Gap * dpi); }

        // ---- мышь ----
        bool Shift => (Keyboard.Modifiers & ModifierKeys.Shift) != 0;

        void OnDown(object s, MouseButtonEventArgs e)
        {
            if (e.Source is TextBox) return;
            var p = e.GetPosition(view); Pointer = ToCanvas(p);
            if (e.ChangedButton == MouseButton.Middle) { panning = true; panStart = p; panX = hbar.Value; panY = vbar.Value; view.CaptureMouse(); view.Cursor = Cursors.ScrollAll; return; }
            if (box != null) { CommitText(); e.Handled = true; if (e.ChangedButton == MouseButton.Left) { view.Focus(); return; } }
            view.Focus();
            if (e.ChangedButton == MouseButton.Left)
            {
                if ((Keyboard.Modifiers & ModifierKeys.Alt) != 0 && ed.Tool >= Tool.Text) { ed.PickColor(Pointer); return; }
                view.CaptureMouse(); ed.MouseDown(Pointer, Shift);
                if (!ed.Busy) view.ReleaseMouseCapture();
            }
            else if (e.ChangedButton == MouseButton.Right && !ed.Busy)
            {
                if (ed.Marquee == null || !ed.Marquee.Rect.Contains(Pointer))
                {
                    var o = ed.HitObject(Pointer);
                    if (o != null) { if (ed.Tool != Tool.Cursor) ed.Tool = Tool.Cursor; ed.Select(o.Id); } else ed.ClearSelection();
                }
                MenuRequested?.Invoke(ed.Selected != null);
            }
            UpdateCursor();
        }

        void OnMove(object s, MouseEventArgs e)
        {
            var p = e.GetPosition(view);
            if (panning) { hbar.Value = panX - (p.X - panStart.X); vbar.Value = panY - (p.Y - panStart.Y); Relayout(); return; }
            Pointer = ToCanvas(p); PointerInside = true;
            if (ed.Busy) ed.MouseMove(Pointer, Shift);
            UpdateCursor(); overlay.InvalidateVisual(); top.InvalidateVisual(); left.InvalidateVisual(); PointerMoved?.Invoke();
        }

        void OnUp(object s, MouseButtonEventArgs e)
        {
            if (e.ChangedButton == MouseButton.Middle && panning) { panning = false; view.ReleaseMouseCapture(); UpdateCursor(); return; }
            if (e.ChangedButton != MouseButton.Left) return;
            Pointer = ToCanvas(e.GetPosition(view));
            if (ed.Busy)
            {
                var at = Origin; bool shifted = ed.CanvasShift.X != 0 || ed.CanvasShift.Y != 0;
                ed.MouseUp(Pointer, Shift);
                if (shifted) ScrollTo(Gap - at.X, Gap - at.Y);      // картинка остаётся на том же месте экрана
                Pointer = ToCanvas(e.GetPosition(view));
            }
            if (view.IsMouseCaptured) view.ReleaseMouseCapture();
            UpdateCursor();
        }

        void OnWheel(object s, MouseWheelEventArgs e)
        {
            if (ed.Busy) return;
            if ((Keyboard.Modifiers & ModifierKeys.Control) != 0) ZoomStep(e.Delta, e.GetPosition(view));
            else if (Shift) { hbar.Value -= e.Delta; Relayout(); }
            else { vbar.Value -= e.Delta; Relayout(); }
            e.Handled = true;
        }

        public void UpdateCursor()
        {
            switch (ed.CursorAt(Pointer))
            {
                case CursorKind.Move: view.Cursor = Cursors.SizeAll; break;
                case CursorKind.SizeNWSE: view.Cursor = Cursors.SizeNWSE; break;
                case CursorKind.SizeNESW: view.Cursor = Cursors.SizeNESW; break;
                case CursorKind.SizeWE: view.Cursor = Cursors.SizeWE; break;
                case CursorKind.SizeNS: view.Cursor = Cursors.SizeNS; break;
                case CursorKind.Text: view.Cursor = Cursors.IBeam; break;
                case CursorKind.Brush: view.Cursor = Cursors.None; break;
                case CursorKind.Cross: case CursorKind.Picker: view.Cursor = Cursors.Cross; break;
                default: view.Cursor = Cursors.Arrow; break;
            }
        }

        // ---- ввод текста прямо на холсте ----
        void BeginText(TextObject t)
        {
            CommitText();
            editing = t;
            box = new TextBox { Style = (Style)FindResource("CanvasText"), Text = t.Text, Cursor = Cursors.IBeam };
            box.TextChanged += (s, e) => Restyle(x => x with { Text = box.Text.Replace("\r\n", "\n") });
            Canvas.SetLeft(box, 0); Canvas.SetTop(box, 0); textLayer.Children.Add(box);
            Restyle(x => x);
            box.Loaded += (s, e) => { box.Focus(); box.CaretIndex = box.Text.Length; };
            Redraw(); ViewChanged?.Invoke();
        }

        /// <summary>Меняет оформление набираемого текста.</summary>
        public void Restyle(Func<TextObject, TextObject> f)
        {
            if (box == null) return;
            editing = f(editing);
            double room = editing.Turn % 2 == 0 ? ed.State.W - editing.Place.X : ed.State.H - editing.Place.Y;
            editing = painter.Measure(editing, Math.Max(40, room));
            box.FontFamily = new FontFamily(editing.Font); box.FontSize = editing.Size;
            box.FontWeight = editing.Bold ? FontWeights.Bold : FontWeights.Normal; box.FontStyle = editing.Italic ? FontStyles.Italic : FontStyles.Normal;
            box.TextDecorations = Painter.Decorations(editing); box.TextAlignment = Painter.Alignment(editing.Align);
            box.Foreground = Painter.Solid(editing.Color); box.CaretBrush = Painter.Solid(editing.Color == 0xFFFFFFFF ? 0xFF808080 : editing.Color);
            PlaceText(); overlay.InvalidateVisual();
        }

        void PlaceText()
        {
            if (box == null) return;
            box.Width = Math.Max(8, editing.BoxW); box.MinHeight = editing.BoxH;
            var m = Painter.TextMatrix(editing); m.Scale(Scale, Scale); m.Translate(Origin.X, Origin.Y);
            box.RenderTransform = new MatrixTransform(m);
        }

        public void CommitText()
        {
            if (box == null) return;
            if (!box.IsKeyboardFocused) view.Focus();   // поле размера шрифта успеет применить введённое
            var t = editing; var b = box; box = null; editing = null;
            textLayer.Children.Remove(b);
            var at = Rules.ClampMove(t.Place.X, t.Place.Y, t.Place.W, t.Place.H, ed.State.W, ed.State.H);
            ed.CommitText((TextObject)t.MoveTo(at.X, at.Y));
            view.Focus(); Redraw(); ViewChanged?.Invoke();
        }
    }

    /// <summary>Сам документ.</summary>
    sealed class Page : FrameworkElement
    {
        readonly Workspace w;
        public Page(Workspace w) { this.w = w; IsHitTestVisible = false; }
        protected override void OnRender(DrawingContext dc)
        {
            var s = w.Ed.State; double k = w.Scale;
            var r = new Rect(w.Origin.X, w.Origin.Y, s.W * k, s.H * k);
            dc.DrawRectangle(null, new Pen(Painter.Solid(0x66000000), 4), new Rect(r.X - 1, r.Y - 1, r.Width + 2, r.Height + 2));
            dc.PushTransform(new MatrixTransform(k, 0, 0, k, w.Origin.X, w.Origin.Y));
            w.Painter.Draw(dc, s, w.Zoom, w.HiddenId, true);
            dc.Pop();
            if (w.ShowGrid) DrawGrid(dc, r, w.Zoom >= 6 ? k : 10 * k);
        }

        void DrawGrid(DrawingContext dc, Rect r, double step)
        {
            while (step < 5) step *= 5;
            double x0 = Math.Max(r.Left, 0), x1 = Math.Min(r.Right, ActualWidth), y0 = Math.Max(r.Top, 0), y1 = Math.Min(r.Bottom, ActualHeight);
            if (x1 <= x0 || y1 <= y0) return;
            var g = new StreamGeometry();
            using (var c = g.Open())
            {
                for (double x = r.Left + Math.Ceiling((x0 - r.Left) / step) * step; x <= x1; x += step) { c.BeginFigure(new Point(x, y0), false, false); c.LineTo(new Point(x, y1), true, false); }
                for (double y = r.Top + Math.Ceiling((y0 - r.Top) / step) * step; y <= y1; y += step) { c.BeginFigure(new Point(x0, y), false, false); c.LineTo(new Point(x1, y), true, false); }
            }
            g.Freeze(); dc.DrawGeometry(null, new Pen(Painter.Solid(0x50707880), 1), g);
        }
    }

    /// <summary>Тонкие контуры объектов, часть которых осталась за краем холста.</summary>
    sealed class Ghosts : FrameworkElement
    {
        readonly Workspace w;
        static readonly Brush Ink = Painter.Solid(0xFFA2A9B1);
        public Ghosts(Workspace w) { this.w = w; IsHitTestVisible = false; RenderOptions.SetEdgeMode(this, EdgeMode.Aliased); }
        protected override void OnRender(DrawingContext dc)
        {
            var s = w.Ed.State; double k = w.Scale; var at = w.Origin;
            var hidden = s.Objects.Where(o => o.Id != w.HiddenId && !o.Hidden && s.Overflows(o)).ToList(); if (hidden.Count == 0) return;
            var pen = new Pen(Ink, 1 / w.Dpi);
            dc.PushClip(new CombinedGeometry(GeometryCombineMode.Exclude, new RectangleGeometry(new Rect(0, 0, ActualWidth, ActualHeight)), new RectangleGeometry(new Rect(at.X, at.Y, s.W * k, s.H * k))));
            foreach (var o in hidden)
                dc.DrawGeometry(null, pen, new GeometryGroup { Children = { w.Painter.Outline(o) }, Transform = new MatrixTransform(k, 0, 0, k, at.X, at.Y) });
            dc.Pop();
        }
    }

    /// <summary>Рамки, маркеры, выделение, кружок кисти.</summary>
    sealed class Overlay : FrameworkElement
    {
        readonly Workspace w;
        static readonly Brush Accent = Painter.Solid(0xFF2F8FD6);
        static readonly Pen AccentPen = new Pen(Accent, 1.4), White = new Pen(Brushes.White, 1), Dark = new Pen(Painter.Solid(0xFF202225), 1);
        static readonly Pen Dash = new Pen(Painter.Solid(0xFF202225), 1) { DashStyle = new DashStyle(new double[] { 4, 4 }, 0) };
        public Overlay(Workspace w) { this.w = w; IsHitTestVisible = false; }

        Rect View(Rc r) => new Rect(w.ToView(new Pt(r.X, r.Y)), new Size(r.W * w.Scale, r.H * w.Scale));

        protected override void OnRender(DrawingContext dc)
        {
            var ed = w.Ed;
            foreach (var g in Editor.CanvasGrips)
            { var p = ed.CanvasGripPoint(g); dc.DrawRectangle(Painter.Solid(0xFFA2A9B1), null, new Rect(p.X + w.Origin.X - 3.5, p.Y + w.Origin.Y - 3.5, 7, 7)); }

            if (w.IsEditingText) { Frame(dc, View(w.EditingText.Place)); }
            else if (ed.Marquee != null)
            {
                var r = View(ed.Marquee.Rect);
                foreach (var pen in new[] { White, Dash })
                    if (ed.Marquee.Ellipse) dc.DrawEllipse(null, pen, new Point(r.X + r.Width / 2, r.Y + r.Height / 2), r.Width / 2, r.Height / 2);
                    else dc.DrawRectangle(null, pen, r);
                if (ed.Tool == Tool.SelectRect || ed.Tool == Tool.SelectEllipse)
                {
                    var box = ed.ToView(ed.Marquee.Rect);
                    foreach (var g in new[] { Grip.NW, Grip.N, Grip.NE, Grip.E, Grip.SE, Grip.S, Grip.SW, Grip.W })
                    {
                        if (!Rules.HasGrip(box, g)) continue;
                        var p = Rules.GripPoint(box, g); Dot(dc, new Point(p.X + w.Origin.X, p.Y + w.Origin.Y));
                    }
                }
            }
            else if (ed.Selected != null) DrawSelection(dc, ed.Selected);

            if (w.PointerInside && (ed.IsEraser || ed.Tool == Tool.Pencil) && !w.IsEditingText && ed.HitCanvasGrip(w.Pointer) == CanvasGrip.None)
            {
                var c = w.ToView(ed.BrushCenter(w.Pointer)); double q = Math.Max(1.5, (ed.IsEraser ? ed.EraserSize : ed.PencilSize) / 2 * w.Scale);
                if (ed.Tool == Tool.SquareEraser)
                { dc.DrawRectangle(null, White, new Rect(c.X - q - 1, c.Y - q - 1, 2 * q + 2, 2 * q + 2)); dc.DrawRectangle(null, Dark, new Rect(c.X - q, c.Y - q, 2 * q, 2 * q)); }
                else { dc.DrawEllipse(null, White, c, q + 1, q + 1); dc.DrawEllipse(null, Dark, c, q, q); }
                if (q < 4) foreach (var d in new[] { new Vector(1, 0), new Vector(-1, 0), new Vector(0, 1), new Vector(0, -1) })
                { dc.DrawLine(new Pen(Brushes.White, 3), c + d * 6, c + d * 11); dc.DrawLine(Dark, c + d * 6, c + d * 11); }
            }
        }

        static void Frame(DrawingContext dc, Rect r) { dc.DrawRectangle(null, White, r); dc.DrawRectangle(null, Dash, r); }

        void DrawSelection(DrawingContext dc, DocObject o)
        {
            if (o is LineObject l) { Dot(dc, w.ToView(l.A)); Dot(dc, w.ToView(l.B)); return; }
            Frame(dc, View(o.Bounds));
            var box = w.Ed.ToView(o.Bounds);
            foreach (var g in new[] { Grip.NW, Grip.N, Grip.NE, Grip.E, Grip.SE, Grip.S, Grip.SW, Grip.W })
            {
                if (!Editor.ShowsGrip(o, box, g)) continue;
                var p = Rules.GripPoint(box, g); Dot(dc, new Point(p.X + w.Origin.X, p.Y + w.Origin.Y));
            }
        }
        static void Dot(DrawingContext dc, Point p) => dc.DrawEllipse(Brushes.White, AccentPen, p, 4.2, 4.2);
    }

    sealed class Ruler : FrameworkElement
    {
        const double Thick = 20;
        static readonly double[] Steps = { 1, 2, 5, 10, 20, 50, 100, 200, 500, 1000, 2000, 5000 };
        static readonly Brush Back = Painter.Solid(0xFF2A2D31), Ink = Painter.Solid(0xFFA2A9B1);
        static readonly Pen Tick = new Pen(Painter.Solid(0xFF6A7078), 1), Mark = new Pen(Painter.Solid(0xFF5AA9E6), 1);
        readonly Workspace w; readonly bool hor;
        public Ruler(Workspace w, bool hor) { this.w = w; this.hor = hor; ClipToBounds = true; if (hor) Height = Thick; else Width = Thick; }

        protected override void OnRender(DrawingContext dc)
        {
            double len = hor ? ActualWidth : ActualHeight, o = hor ? w.Origin.X : w.Origin.Y, k = w.Scale;
            dc.DrawRectangle(Back, null, new Rect(0, 0, ActualWidth, ActualHeight));
            double step = Steps.FirstOrDefault(s => s * k >= 64); if (step == 0) step = 10000;
            double sub = step / (step.ToString(CultureInfo.InvariantCulture)[0] == '2' ? 4 : 5);
            for (double v = Math.Floor(-o / k / sub) * sub; v * k + o < len; v += sub)
            {
                double p = Math.Round(v * k + o) + 0.5; bool big = Math.Abs(v / step - Math.Round(v / step)) < 1e-6;
                Line(dc, Tick, p, big ? 8 : 15, Thick);
                if (!big) continue;
                var t = new FormattedText(Math.Round(v).ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface("Segoe UI"), 9.5, Ink, 1.25);
                if (hor) dc.DrawText(t, new Point(p + 3, 1));
                else { dc.PushTransform(new TranslateTransform(1, p - 3)); dc.PushTransform(new RotateTransform(-90)); dc.DrawText(t, new Point(0, 0)); dc.Pop(); dc.Pop(); }
            }
            if (w.PointerInside) Line(dc, Mark, hor ? w.Pointer.X * k + w.BaseOrigin.X : w.Pointer.Y * k + w.BaseOrigin.Y, 0, Thick);
        }
        void Line(DrawingContext dc, Pen p, double at, double from, double to)
        { if (hor) dc.DrawLine(p, new Point(at, from), new Point(at, to)); else dc.DrawLine(p, new Point(from, at), new Point(to, at)); }
    }
}
