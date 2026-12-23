using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using Paintix.Core;

namespace Paintix
{
    /// <summary>
    /// Панель «Слои» справа от холста. Верхний слой в списке — верхний на холсте.
    /// Галочки отмечают слои для склейки; щелчок по строке выбирает объект на холсте.
    /// Свёрнутая панель — узкая полоса с превью.
    /// </summary>
    sealed class LayersPanel : Border
    {
        const double OpenWidth = 252, ClosedWidth = 58, Thumb = 40, SmallThumb = 36;

        sealed class Row
        {
            public DocObject Obj; public Border Root, Pic, Box; public Path Tick; public TextBlock Name, Info; public Image Image; public Button Trash;
        }

        readonly Painter painter;
        readonly Dictionary<Document, HashSet<int>> checks = new Dictionary<Document, HashSet<int>>();
        readonly Dictionary<int, Row> rows = new Dictionary<int, Row>();
        readonly StackPanel list = new StackPanel();
        readonly ScrollViewer scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false };
        readonly Button merge, all, toggle;
        readonly TextBlock title, hint, count;
        readonly FrameworkElement actions;
        readonly Row background;
        Document doc; DocState shown; int shownSelected = -1; bool open = true;

        public event Action<int> Picked;          // 0 — фон: снять выбор
        public event Action<int[]> MergeAsked;
        public event Action<int> DeleteAsked;
        /// <summary>Слой перетащили: id и новое место в списке объектов (0 — самый нижний).</summary>
        public event Action<int, int> MoveAsked;

        // перетаскивание строки
        readonly Canvas overlay = new Canvas { IsHitTestVisible = false };
        readonly Border dropLine = new Border { Height = 3, CornerRadius = new CornerRadius(1.5), Visibility = Visibility.Collapsed };
        Row held; Point pressAt; bool dragging; int dropSlot;
        public event Action<bool> OpenChanged;

        public LayersPanel(Painter painter)
        {
            this.painter = painter;
            SetResourceReference(BackgroundProperty, "Panel"); SetResourceReference(BorderBrushProperty, "Line");
            BorderThickness = new Thickness(1, 0, 0, 0); Width = OpenWidth;

            toggle = new Button { Width = 28, Height = 28, Focusable = false };
            toggle.SetResourceReference(StyleProperty, "IconButton"); toggle.Width = 28; toggle.Height = 28;
            toggle.Click += (s, e) => SetOpen(!open, true);
            title = new TextBlock { Text = "Слои", FontWeight = FontWeights.SemiBold, FontSize = 13, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 0, 0) };
            title.SetResourceReference(TextBlock.ForegroundProperty, "Ink");
            count = new TextBlock { FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 1, 0, 0) };
            count.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
            var head = new DockPanel { Margin = new Thickness(8, 6, 6, 4) };
            DockPanel.SetDock(toggle, Dock.Right); head.Children.Add(toggle);
            var name = new StackPanel { Orientation = Orientation.Horizontal }; name.Children.Add(title); name.Children.Add(count);
            head.Children.Add(name);

            merge = TextButton(Icons.Merge, "Склеить слои", "Склеить отмеченные слои в одну картинку.\nВерхний слой остаётся поверх нижнего, текст становится частью картинки.\nОтменить: Ctrl+Z", true);
            merge.Click += (s, e) => { var ids = Checked.ToArray(); if (ids.Length >= 2) MergeAsked?.Invoke(ids); };
            all = TextButton(null, "Выделить все", "Отметить галочками все слои", false);
            all.Click += (s, e) => ToggleAll();
            var buttons = new Grid { Margin = new Thickness(8, 2, 8, 4) };
            // «Склеить слои» длиннее и важнее: ей больше места.
            buttons.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(3, GridUnitType.Star) }); buttons.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(6) }); buttons.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(2, GridUnitType.Star) });
            Grid.SetColumn(all, 2); buttons.Children.Add(merge); buttons.Children.Add(all);
            hint = new TextBlock { FontSize = 11, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(10, 0, 10, 6) };
            hint.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
            var top = new StackPanel(); top.Children.Add(buttons); top.Children.Add(hint); actions = top;

            background = MakeRow(null);
            var sep = new Border { Height = 1, Margin = new Thickness(0, 0, 0, 0) }; sep.SetResourceReference(Border.BackgroundProperty, "Line");
            var bottom = new StackPanel(); bottom.Children.Add(sep); bottom.Children.Add(background.Root);

            dropLine.SetResourceReference(Border.BackgroundProperty, "Accent");
            overlay.Children.Add(dropLine);
            var stack = new Grid(); stack.Children.Add(list); stack.Children.Add(overlay);
            scroll.Content = stack;
            list.MouseMove += OnDrag; list.MouseLeftButtonUp += (s, e) => DropHeld(); list.LostMouseCapture += (s, e) => { held = null; EndDrag(); };

            var body = new DockPanel();
            DockPanel.SetDock(head, Dock.Top); DockPanel.SetDock(actions, Dock.Top); DockPanel.SetDock(bottom, Dock.Bottom);
            body.Children.Add(head); body.Children.Add(actions); body.Children.Add(bottom); body.Children.Add(scroll);
            Child = body;
            SetOpen(true, false);
        }

        Button TextButton(string[] icon, string text, string tip, bool primary)
        {
            var label = new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
            var content = new StackPanel { Orientation = Orientation.Horizontal };
            if (icon != null) { var i = Icons.Make(icon, 16); i.Margin = new Thickness(0, 0, 5, 0); content.Children.Add(i); }
            content.Children.Add(label);
            var b = new Button { Content = content, ToolTip = tip, Focusable = false, MinWidth = 0, Padding = new Thickness(6, 5, 6, 5) };
            if (primary) b.SetResourceReference(StyleProperty, "PrimaryButton");
            ToolTipService.SetShowOnDisabled(b, true);
            return b;
        }

        HashSet<int> Checked
        {
            get
            {
                if (doc == null) return new HashSet<int>();
                if (!checks.TryGetValue(doc, out var c)) checks[doc] = c = new HashSet<int>();
                return c;
            }
        }

        public bool IsOpen => open;

        public void SetOpen(bool v, bool tell)
        {
            open = v; Width = v ? OpenWidth : ClosedWidth;
            toggle.Content = Icons.Make(v ? Icons.Collapse : Icons.Expand, 16);
            toggle.ToolTip = v ? "Свернуть панель слоёв" : "Развернуть панель слоёв";
            title.Visibility = count.Visibility = actions.Visibility = v ? Visibility.Visible : Visibility.Collapsed;
            // В узкой полосе полоса прокрутки съела бы превью: прокручивается колесом.
            scroll.VerticalScrollBarVisibility = v ? ScrollBarVisibility.Auto : ScrollBarVisibility.Hidden;
            foreach (var r in rows.Values.Concat(new[] { background })) Shape(r);
            if (tell) OpenChanged?.Invoke(v);
        }

        /// <summary>Приводит список в соответствие с документом. Во время движения мышью не вызывается.</summary>
        public void Sync(Document d, DocState s, int selected)
        {
            bool docChanged = d != doc;
            if (!docChanged && ReferenceEquals(s, shown) && selected == shownSelected) return;
            doc = d; shown = s; shownSelected = selected;
            if (docChanged) { rows.Clear(); list.Children.Clear(); backgroundOf = null; }

            var live = new HashSet<int>(s.Objects.Select(o => o.Id));
            Checked.RemoveWhere(id => !live.Contains(id));
            foreach (var id in rows.Keys.Where(id => !live.Contains(id)).ToList()) rows.Remove(id);

            list.Children.Clear();
            for (int i = s.Objects.Count - 1; i >= 0; i--)
            {
                var o = s.Objects[i];
                if (!rows.TryGetValue(o.Id, out var r)) rows[o.Id] = r = MakeRow(o);
                if (!ReferenceEquals(r.Obj, o)) Fill(r, o);
                list.Children.Add(r.Root);
            }
            FillBackground(s);
            foreach (var r in rows.Values) Mark(r, r.Obj.Id == selected);
            Mark(background, false);
            if (selected != 0 && rows.TryGetValue(selected, out var sel)) sel.Root.BringIntoView();
            RefreshActions();
        }

        void RefreshActions()
        {
            int n = shown?.Objects.Count ?? 0, c = Checked.Count;
            count.Text = n.ToString();
            foreach (var r in rows.Values) { bool on = Checked.Contains(r.Obj.Id); r.Tick.Visibility = on ? Visibility.Visible : Visibility.Hidden; Box(r, on); }
            merge.IsEnabled = c >= 2;
            bool every = n > 0 && c == n;
            ((TextBlock)((StackPanel)all.Content).Children[0]).Text = every ? "Снять все" : "Выделить все";
            all.ToolTip = every ? "Снять галочки со всех слоёв" : "Отметить галочками все слои";
            all.IsEnabled = n >= 1;
            hint.Text = n < 2 ? "Каждая вставка, текст и фигура — отдельный слой. Новый слой появляется сверху."
                : c < 2 ? "Отметьте галочками два слоя или больше, чтобы склеить их в одну картинку."
                : $"Отмечено слоёв: {c}. Они склеятся так, как видны на холсте.";
        }

        void ToggleAll()
        {
            if (shown == null) return;
            var c = Checked; bool every = shown.Objects.Count > 0 && c.Count == shown.Objects.Count;
            c.Clear(); if (!every) foreach (var o in shown.Objects) c.Add(o.Id);
            RefreshActions();
        }

        /// <summary>Документ закрыт: его галочки больше не нужны.</summary>
        public void Forget(Document d) => checks.Remove(d);

        /// <summary>После склейки галочки снимаются.</summary>
        public void ClearChecks() { Checked.Clear(); RefreshActions(); }

        // ---- строка ----
        Row MakeRow(DocObject o)
        {
            var r = new Row { Obj = o };
            r.Image = new Image { Stretch = Stretch.Uniform };
            RenderOptions.SetBitmapScalingMode(r.Image, BitmapScalingMode.HighQuality);
            r.Pic = new Border { CornerRadius = new CornerRadius(3), BorderThickness = new Thickness(1), Background = Painter.CheckerTile, Child = r.Image, ClipToBounds = true };
            r.Pic.SetResourceReference(Border.BorderBrushProperty, "Line");

            r.Tick = new Path { Data = Geometry.Parse("M2.5,7 L5.8,10.2 L11.5,3.8"), StrokeThickness = 1.8, Stroke = Brushes.White, StrokeLineJoin = PenLineJoin.Round, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, Visibility = Visibility.Hidden };
            r.Box = new Border { Width = 16, Height = 16, CornerRadius = new CornerRadius(3), BorderThickness = new Thickness(1.5), Child = r.Tick, Background = Brushes.Transparent, Cursor = Cursors.Hand, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
            Box(r, false);
            if (o == null) { r.Box.Visibility = Visibility.Hidden; r.Box.ToolTip = null; }
            else
            {
                r.Box.ToolTip = "Отметить для склейки";
                r.Box.MouseLeftButtonDown += (s, e) =>
                {
                    e.Handled = true; var c = Checked; int id = r.Obj.Id;
                    if (!c.Remove(id)) c.Add(id);
                    RefreshActions();
                };
            }

            r.Name = new TextBlock { FontSize = 12.5, TextTrimming = TextTrimming.CharacterEllipsis };
            r.Info = new TextBlock { FontSize = 11, Margin = new Thickness(0, 1, 0, 0) };
            r.Info.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
            var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
            text.Children.Add(r.Name); text.Children.Add(r.Info);

            var line = new DockPanel();
            DockPanel.SetDock(r.Box, Dock.Left); DockPanel.SetDock(r.Pic, Dock.Left);
            line.Children.Add(r.Box); line.Children.Add(r.Pic);
            if (o != null)
            {
                r.Trash = new Button { Content = Icons.Make(Icons.Trash, 16), ToolTip = "Удалить слой", Visibility = Visibility.Collapsed, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 0, 0) };
                r.Trash.SetResourceReference(StyleProperty, "IconButton"); r.Trash.Width = 26; r.Trash.Height = 26;
                r.Trash.SetResourceReference(Control.ForegroundProperty, "Muted");
                r.Trash.MouseEnter += (s, e) => r.Trash.SetResourceReference(Control.ForegroundProperty, "Ink");
                r.Trash.MouseLeave += (s, e) => r.Trash.SetResourceReference(Control.ForegroundProperty, "Muted");
                r.Trash.Click += (s, e) => DeleteAsked?.Invoke(r.Obj.Id);
                DockPanel.SetDock(r.Trash, Dock.Right); line.Children.Add(r.Trash);
            }
            line.Children.Add(text);
            r.Root = new Border { Child = line, CornerRadius = new CornerRadius(5), BorderThickness = new Thickness(1), Margin = new Thickness(4, 1, 4, 1), Background = Brushes.Transparent, Cursor = Cursors.Hand };
            r.Root.MouseEnter += (s, e) => { if (held != null) return; if (!IsSelected(r)) r.Root.SetResourceReference(Border.BackgroundProperty, "Hover"); ShowTrash(r, true); };
            r.Root.MouseLeave += (s, e) => { if (held != null) return; Mark(r, IsSelected(r)); ShowTrash(r, false); };
            r.Root.MouseLeftButtonDown += (s, e) =>
            {
                e.Handled = true; Picked?.Invoke(r.Obj?.Id ?? 0);
                if (r.Obj == null || !list.Children.Contains(r.Root)) return;
                held = r; pressAt = e.GetPosition(list); dragging = false; list.CaptureMouse();
            };
            if (o != null) Fill(r, o);
            Shape(r);
            return r;
        }

        bool IsSelected(Row r) => r.Obj != null && r.Obj.Id == shownSelected;

        void Fill(Row r, DocObject o)
        {
            r.Obj = o; r.Name.Text = Layers.Name(o); r.Info.Text = Layers.Size(o);
            r.Image.Source = painter.LayerThumb(o, (int)Math.Ceiling(Thumb * Dpi));
            ToolTipService.SetToolTip(r.Root, r.Name.Text + "\n" + r.Info.Text);
        }

        DocState backgroundOf;
        void FillBackground(DocState s)
        {
            background.Name.Text = Layers.Background;
            background.Info.Text = $"{s.W} × {s.H}";
            ToolTipService.SetToolTip(background.Root, "Фон: сам лист. Щелчок снимает выбор с объектов");
            if (backgroundOf == null || backgroundOf.W != s.W || backgroundOf.H != s.H || backgroundOf.Transparent != s.Transparent || !ReferenceEquals(backgroundOf.Background, s.Background))
            { background.Image.Source = painter.SheetThumb(s, (int)Math.Ceiling(Thumb * Dpi)); backgroundOf = s; }
        }

        double Dpi => VisualTreeHelper.GetDpi(this).DpiScaleX;

        /// <summary>Развёрнутая строка: галочка, превью, подпись. Свёрнутая: только превью.</summary>
        void Shape(Row r)
        {
            bool full = open;
            double t = full ? Thumb : SmallThumb;
            r.Pic.Width = r.Pic.Height = t;
            ((FrameworkElement)r.Name.Parent).Visibility = full ? Visibility.Visible : Visibility.Collapsed;
            r.Box.Visibility = full && r.Obj != null ? Visibility.Visible : full ? Visibility.Hidden : Visibility.Collapsed;
            r.Root.Padding = full ? new Thickness(6, 4, 6, 4) : new Thickness(3);
            r.Root.HorizontalAlignment = full ? HorizontalAlignment.Stretch : HorizontalAlignment.Center;
        }

        /// <summary>Esc во время перетаскивания: слой остаётся на месте. Фокус клавиатуры при этом на холсте, поэтому зовёт окно.</summary>
        public bool CancelDrag()
        {
            if (held == null) return false;
            held = null; EndDrag(); return true;
        }

        void ShowTrash(Row r, bool on)
        {
            if (r.Trash != null) r.Trash.Visibility = on && open ? Visibility.Visible : Visibility.Collapsed;
        }

        // ---- перетаскивание ----
        void OnDrag(object sender, MouseEventArgs e)
        {
            if (held == null) return;
            var p = e.GetPosition(list);
            if (!dragging)
            {
                if (Math.Abs(p.Y - pressAt.Y) < 5) return;
                dragging = true; held.Root.Opacity = 0.45; ShowTrash(held, false); list.Cursor = Cursors.SizeNS;
            }
            // место вставки: сколько строк выше середины под курсором
            var kids = list.Children.Cast<FrameworkElement>().ToList();
            int slot = kids.Count(k => p.Y > k.TranslatePoint(new Point(), list).Y + k.ActualHeight / 2);
            // полоска ложится в зазор между строками
            double y = slot < kids.Count ? kids[slot].TranslatePoint(new Point(), list).Y - 1
                : kids.Count == 0 ? 0 : kids[kids.Count - 1].TranslatePoint(new Point(), list).Y + kids[kids.Count - 1].ActualHeight + 1;
            dropSlot = slot;
            int from = kids.IndexOf(held.Root);
            bool same = slot == from || slot == from + 1;
            dropLine.Visibility = same ? Visibility.Collapsed : Visibility.Visible;
            dropLine.Width = Math.Max(0, list.ActualWidth - 12); Canvas.SetLeft(dropLine, 6); Canvas.SetTop(dropLine, Math.Max(0, y - 1.5));
            // у края список прокручивается сам
            double at = e.GetPosition(scroll).Y;
            if (at < 16) scroll.ScrollToVerticalOffset(scroll.VerticalOffset - 8);
            else if (at > scroll.ActualHeight - 16) scroll.ScrollToVerticalOffset(scroll.VerticalOffset + 8);
        }

        void DropHeld()
        {
            var r = held; bool moved = dragging; int slot = dropSlot;
            held = null; EndDrag();
            if (r == null || !moved || shown == null) return;
            int n = list.Children.Count, from = list.Children.IndexOf(r.Root);
            if (from < 0 || slot == from || slot == from + 1) return;
            int to = slot > from ? slot - 1 : slot;          // место в списке сверху вниз
            MoveAsked?.Invoke(r.Obj.Id, n - 1 - to);
        }

        void EndDrag()
        {
            dropLine.Visibility = Visibility.Collapsed; list.Cursor = null;
            foreach (var r in rows.Values) { r.Root.Opacity = 1; if (!r.Root.IsMouseOver) { Mark(r, IsSelected(r)); ShowTrash(r, false); } }
            dragging = false;
            if (list.IsMouseCaptured) list.ReleaseMouseCapture();
        }

        static void Box(Row r, bool on)
        {
            if (on) { r.Box.SetResourceReference(Border.BackgroundProperty, "Accent"); r.Box.SetResourceReference(Border.BorderBrushProperty, "Accent"); }
            else { r.Box.Background = Brushes.Transparent; r.Box.SetResourceReference(Border.BorderBrushProperty, "Muted"); }
        }

        static void Mark(Row r, bool on)
        {
            r.Root.SetResourceReference(Border.BackgroundProperty, on ? "AccentDim" : "Panel");
            if (on) r.Root.SetResourceReference(Border.BorderBrushProperty, "Accent"); else r.Root.BorderBrush = Brushes.Transparent;
            r.Name.SetResourceReference(TextBlock.ForegroundProperty, "Ink");
        }
    }
}
