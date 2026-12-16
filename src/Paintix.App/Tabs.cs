using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Paintix.Core;

namespace Paintix
{
    /// <summary>Открытый документ и всё, что вкладка помнит о нём.</summary>
    sealed class OpenDoc
    {
        public Document Doc;
        public string Path;                 // null — ещё не сохранялся
        public string Untitled = "Безымянный";
        public double Dpi = 96;
        public bool Blank;                  // начат с чистого листа, а не из файла
        public string FileSize = "";
        public ViewState View;              // null — ещё не показывали
        public ImageSource Thumb; public DocState ThumbState;
        public string Name => Path == null ? Untitled : System.IO.Path.GetFileName(Path);
    }

    /// <summary>Полоса вкладок с превью: переключение, закрытие, перестановка мышью.</summary>
    sealed class DocTabs : DockPanel
    {
        const double MaxTab = 128, MinTab = 102, Gap = 4;

        sealed class Tab
        {
            public OpenDoc Doc; public Border Root; public ImageBrush Picture; public TextBlock Name;
            public readonly TranslateTransform Shift = new TranslateTransform();
        }

        readonly List<Tab> tabs = new List<Tab>();
        readonly StackPanel strip = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Left };
        readonly ScrollViewer scroll = new ScrollViewer { HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false };
        readonly Button prev, next;
        OpenDoc active; Tab held; double grab, pressed; bool dragging; double step = MaxTab + Gap;

        public event Action<OpenDoc> Picked;
        public event Action<OpenDoc> CloseAsked;
        public event Action<OpenDoc, int> Moved;

        public DocTabs()
        {
            Background = Brushes.Transparent; Margin = new Thickness(10, 5, 8, 0);
            prev = Arrow(Icons.Prev, "Предыдущие вкладки", -1); next = Arrow(Icons.Next, "Следующие вкладки", 1);
            SetDock(prev, Dock.Left); SetDock(next, Dock.Right); Children.Add(prev); Children.Add(next);
            scroll.Content = strip; Children.Add(scroll);
            SizeChanged += (s, e) => Arrange();
            scroll.ScrollChanged += (s, e) => RefreshArrows();
            PreviewMouseWheel += (s, e) => { scroll.ScrollToHorizontalOffset(scroll.HorizontalOffset - e.Delta / 120.0 * step); e.Handled = true; };
            strip.MouseLeftButtonDown += OnDown; strip.MouseMove += OnDrag;
            strip.MouseLeftButtonUp += (s, e) => Release(); strip.LostMouseCapture += (s, e) => Release();
        }

        Button Arrow(string[] icon, string tip, int dir)
        {
            var b = new Button { Content = Icons.Make(icon, 14), ToolTip = tip, Visibility = Visibility.Collapsed };
            b.SetResourceReference(StyleProperty, "IconButton"); b.Width = 22; b.VerticalAlignment = VerticalAlignment.Center;
            b.Click += (s, e) => scroll.ScrollToHorizontalOffset(scroll.HorizontalOffset + dir * step);
            return b;
        }

        /// <summary>Приводит полосу в соответствие со списком документов.</summary>
        public void Sync(IList<OpenDoc> docs, OpenDoc current)
        {
            bool changed = !docs.SequenceEqual(tabs.Select(t => t.Doc)), switched = current != active;
            if (changed)
            {
                var list = docs.Select(d => tabs.FirstOrDefault(t => t.Doc == d) ?? Make(d)).ToList();
                tabs.Clear(); tabs.AddRange(list);
                strip.Children.Clear(); foreach (var t in tabs) strip.Children.Add(t.Root);
            }
            active = current;
            foreach (var t in tabs)
            {
                bool on = t.Doc == current;
                t.Name.Text = (t.Doc.Doc.IsDirty ? "*" : "") + t.Doc.Name; t.Root.ToolTip = t.Doc.Path ?? t.Doc.Name;
                t.Root.SetResourceReference(Border.BackgroundProperty, on ? "Line" : "Raised");
                t.Root.SetResourceReference(Border.BorderBrushProperty, on ? "Accent" : "Raised");
                t.Name.SetResourceReference(TextBlock.ForegroundProperty, on ? "Ink" : "Muted");
                if (t.Picture.ImageSource != t.Doc.Thumb) t.Picture.ImageSource = t.Doc.Thumb;
            }
            if (changed || switched) Arrange();
        }

        Tab Make(OpenDoc d)
        {
            var t = new Tab { Doc = d, Picture = new ImageBrush { Stretch = Stretch.UniformToFill } };
            t.Name = new TextBlock { FontSize = 11, TextTrimming = TextTrimming.CharacterEllipsis, TextAlignment = TextAlignment.Center, Margin = new Thickness(2, 2, 2, 3) };
            var close = new Button { ToolTip = "Закрыть", HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 2, 2, 0) };
            close.SetResourceReference(StyleProperty, "TabClose");
            close.Click += (s, e) => CloseAsked?.Invoke(d);
            var frame = new Border { CornerRadius = new CornerRadius(4), Background = t.Picture };
            RenderOptions.SetBitmapScalingMode(frame, BitmapScalingMode.HighQuality);
            var pic = new Grid(); pic.Children.Add(frame); pic.Children.Add(close);
            var body = new DockPanel(); SetDock(t.Name, Dock.Bottom); body.Children.Add(t.Name); body.Children.Add(pic);
            t.Root = new Border
            {
                Child = body, CornerRadius = new CornerRadius(8, 8, 0, 0), BorderThickness = new Thickness(0, 2, 0, 0),
                Padding = new Thickness(5, 4, 5, 0), Margin = new Thickness(0, 0, Gap, 0), RenderTransform = t.Shift
            };
            return t;
        }

        /// <summary>Вкладки сжимаются, пока помещаются; дальше полоса прокручивается к активной.</summary>
        void Arrange()
        {
            if (tabs.Count == 0 || ActualWidth <= 0) return;
            double w = Math.Floor(ActualWidth / tabs.Count) - Gap; bool over = w < MinTab;
            prev.Visibility = next.Visibility = over ? Visibility.Visible : Visibility.Collapsed;
            w = Num.Clamp(w, MinTab, MaxTab); step = w + Gap;
            foreach (var t in tabs) t.Root.Width = w;
            UpdateLayout(); RefreshArrows();
            int i = tabs.FindIndex(t => t.Doc == active); if (i < 0 || dragging) return;
            if (i * step < scroll.HorizontalOffset) scroll.ScrollToHorizontalOffset(i * step);
            else if ((i + 1) * step > scroll.HorizontalOffset + scroll.ViewportWidth) scroll.ScrollToHorizontalOffset((i + 1) * step - scroll.ViewportWidth);
            UpdateLayout();
        }
        void RefreshArrows() { prev.IsEnabled = scroll.HorizontalOffset > 0.5; next.IsEnabled = scroll.HorizontalOffset < scroll.ScrollableWidth - 0.5; }

        // ---- мышь ----
        void OnDown(object s, MouseButtonEventArgs e)
        {
            int i = (int)(e.GetPosition(strip).X / step);
            if (i < 0 || i >= tabs.Count) return;
            var t = tabs[i]; e.Handled = true;
            Picked?.Invoke(t.Doc);
            if (!tabs.Contains(t) || Mouse.LeftButton != MouseButtonState.Pressed) return;
            // Выбранная вкладка могла прокрутиться в видимую часть, поэтому точку захвата берём заново.
            held = t; pressed = e.GetPosition(strip).X; grab = pressed - tabs.IndexOf(t) * step; dragging = false;
            strip.CaptureMouse();
        }

        void OnDrag(object s, MouseEventArgs e)
        {
            if (held == null) return;
            double x = e.GetPosition(strip).X;
            if (!dragging && Math.Abs(x - pressed) < 5) return;
            if (!dragging) { dragging = true; Panel.SetZIndex(held.Root, 1); held.Root.Opacity = 0.9; }
            double left = Num.Clamp(x - grab, 0, (tabs.Count - 1) * step);
            int from = tabs.IndexOf(held), to = Num.Clamp((int)Math.Round(left / step), 0, tabs.Count - 1);
            if (to != from)
            {
                tabs.RemoveAt(from); tabs.Insert(to, held);
                strip.Children.RemoveAt(from); strip.Children.Insert(to, held.Root);
                Moved?.Invoke(held.Doc, to);
            }
            held.Shift.X = left - to * step;
            double at = e.GetPosition(scroll).X;        // у края полоса прокручивается сама
            if (at < 12) scroll.ScrollToHorizontalOffset(scroll.HorizontalOffset - 12);
            else if (at > scroll.ActualWidth - 12) scroll.ScrollToHorizontalOffset(scroll.HorizontalOffset + 12);
        }

        void Release()
        {
            if (held == null) return;
            var t = held; held = null; dragging = false;
            t.Shift.X = 0; t.Root.Opacity = 1; Panel.SetZIndex(t.Root, 0);
            if (strip.IsMouseCaptured) strip.ReleaseMouseCapture();
        }
    }
}
