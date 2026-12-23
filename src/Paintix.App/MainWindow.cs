using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using Paintix.Core;
using Path = System.IO.Path;

namespace Paintix
{
    sealed class MainWindow : Window
    {
        readonly Painter painter = new Painter(); readonly Editor ed; readonly Workspace work;
        readonly List<OpenDoc> docs = new List<OpenDoc>(); readonly DocTabs tabs = new DocTabs(); OpenDoc cur; readonly LayersPanel layers;
        readonly DispatcherTimer thumbTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        bool refreshing;
        readonly Queue<string[]> inbox = new Queue<string[]>(); bool closed;      // файлы от других запусков; под lock (inbox)
        readonly DispatcherTimer inboxTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };

        readonly Dictionary<Tool, ToggleButton> tools = new Dictionary<Tool, ToggleButton>();
        readonly List<(MenuItem item, Func<bool> enabled)> guarded = new List<(MenuItem, Func<bool>)>();
        Button undo, redo, crop; Border status; readonly Border[] colorFrames = new Border[2], colorBoxes = new Border[2]; MenuItem rulers, grid, statusItem;
        StackPanel sizePanel, textPanel; TextBlock hint, posText, selText, sizeText, fileText, sizeLabel; TextBox sizeBox; Slider slider;
        ComboBox fonts, fontSize, zoomBox; ToggleButton bold, italic, underline, strike, alignL, alignC, alignR;

        static readonly uint[,] Palette =
        {   // тёмный, основной, светлый
            { 0xFF000000, 0xFF404347, 0xFF7F8388 }, { 0xFFA6AAAF, 0xFFD3D6D9, 0xFFFFFFFF },
            { 0xFF9B1C1C, 0xFFE53935, 0xFFF4A09C }, { 0xFFB45309, 0xFFF57C00, 0xFFFFC48A },
            { 0xFFB28704, 0xFFFFD21F, 0xFFFFF0A3 }, { 0xFF1B6E33, 0xFF34A853, 0xFFA8DDB5 },
            { 0xFF0B7285, 0xFF22B8CF, 0xFFA5E3EC }, { 0xFF123F8C, 0xFF1E6FE0, 0xFFA3C7F7 },
            { 0xFF55239A, 0xFF8E44E0, 0xFFD3B6F5 }, { 0xFFA61E66, 0xFFEC4899, 0xFFF9BBD9 },
        };

        public MainWindow(string[] startFiles)
        {
            ed = new Editor(painter); work = new Workspace(ed, painter); layers = new LayersPanel(painter);
            Width = 1240; Height = 820; MinWidth = 820; MinHeight = 520; FontFamily = new FontFamily("Segoe UI"); FontSize = 12.5;
            WindowStartupLocation = WindowStartupLocation.CenterScreen; UseLayoutRounding = true; AllowDrop = true;
            SetResourceReference(BackgroundProperty, "Panel"); SetResourceReference(ForegroundProperty, "Ink");
            Native.DarkTitle(this); WindowMemory.Restore(this);

            var root = new DockPanel();
            Dock(root, TopRow(), System.Windows.Controls.Dock.Top); Dock(root, ToolBand(), System.Windows.Controls.Dock.Top);
            Dock(root, Options(), System.Windows.Controls.Dock.Top); Dock(root, status = StatusRow(), System.Windows.Controls.Dock.Bottom);
            Dock(root, layers, System.Windows.Controls.Dock.Right);
            root.Children.Add(work); Content = root;
            layers.SetOpen(Settings.Bool("layers", true), false);

            work.Rulers = rulers.IsChecked = Settings.Bool("rulers", true);
            work.GridLines = grid.IsChecked = Settings.Bool("grid", false);
            statusItem.IsChecked = Settings.Bool("status", true); status.Visibility = statusItem.IsChecked ? Visibility.Visible : Visibility.Collapsed;

            ed.Changed += Refresh; ed.ToolChanged += Refresh; work.ViewChanged += Refresh; work.PointerMoved += RefreshPointer;
            ed.CanvasSized += () => { if (cur != null && cur.Blank) { Settings.Set("w", ed.State.W); Settings.Set("h", ed.State.H); Settings.Save(); } };
            work.MenuRequested += o => OpenMenu(o);
            PreviewKeyDown += OnKey; PreviewKeyUp += (s, e) => { if (e.Key == Key.System && altUsed) { altUsed = false; e.Handled = true; } };
            PreviewMouseDown += (s, e) => { if ((Keyboard.Modifiers & ModifierKeys.Alt) != 0) altUsed = true; };
            DragOver += (s, e) => { e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None; e.Handled = true; };
            Drop += OnDropFiles; Closing += OnClosing;
            Loaded += (s, e) => { foreach (var f in startFiles) OpenFile(f); if (docs.Count == 0) NewDocument(); work.FocusView(); };
            tabs.Picked += d => { ShowDoc(d); work.FocusView(); }; tabs.CloseAsked += CloseDoc;
            tabs.Moved += (d, i) => { docs.Remove(d); docs.Insert(i, d); };
            layers.Picked += PickLayer; layers.MergeAsked += MergeLayers; layers.DeleteAsked += DeleteLayer;
            layers.HideAsked += (id, h) => { work.CommitText(); ed.SetHidden(id, h); Refresh(); work.FocusView(); };
            layers.MoveAsked += (id, i) => { work.CommitText(); ed.MoveLayer(id, i); Refresh(); work.FocusView(); };
            layers.OpenChanged += v => { Settings.Set("layers", v); Settings.Save(); work.FocusView(); };
            inboxTimer.Tick += (s, e) => TakeInbox();
            thumbTimer.Tick += (s, e) => { if (!ed.Busy) { thumbTimer.Stop(); RefreshThumb(); tabs.Sync(docs, cur); } };
        }
        bool altUsed; string sizeOwner;

        protected override void OnDpiChanged(DpiScale o, DpiScale n) { base.OnDpiChanged(o, n); work.SetDpi(n.DpiScaleX); }

        static void Dock(DockPanel p, UIElement e, Dock d) { DockPanel.SetDock(e, d); p.Children.Add(e); }
        static T Res<T>(T e, DependencyProperty p, string key) where T : FrameworkElement { e.SetResourceReference(p, key); return e; }

        // ================= верхнее меню =================
        MenuItem Item(string head, string keys, Action run, Func<bool> enabled = null)
        {
            var m = new MenuItem { Header = head, InputGestureText = keys ?? "" };
            if (run != null) m.Click += (s, e) => { work.CommitText(); run(); };
            if (enabled != null) guarded.Add((m, enabled)); return m;
        }
        static MenuItem Sub(string head, params object[] items) { var m = new MenuItem { Header = head }; foreach (var i in items) m.Items.Add(i); return m; }
        void Guard() { foreach (var g in guarded) g.item.IsEnabled = g.enabled(); }

        UIElement TopRow()
        {
            var menu = new Menu { Background = Brushes.Transparent, VerticalAlignment = VerticalAlignment.Center };
            var file = Sub("_Файл", Item("Создать", "Ctrl+N", NewDocument), Item("Открыть...", "Ctrl+O", Open), Item("Сохранить", "Ctrl+S", () => Save()),
                Item("Сохранить как...", "Ctrl+Shift+S", () => SaveAs()), new Separator(), Item("Печать...", "Ctrl+P", Print), Item("Свойства...", "", Properties), new Separator(),
                Item("Связать с картинками...", "", LinkPictures), Item("Убрать связь с картинками...", "", UnlinkPictures, () => ShellLink.Current() != null), Item("О программе...", "", About), new Separator(), Item("Выход", "Alt+F4", Close));
            var edit = Sub("_Правка", Item("Отменить", "Ctrl+Z", ed.Undo, () => ed.CanUndo), Item("Повторить", "Ctrl+Y", ed.Redo, () => ed.CanRedo), new Separator(),
                Item("Вырезать", "Ctrl+X", Cut, () => ed.HasSelection), Item("Копировать", "Ctrl+C", Copy, () => ed.HasSelection), Item("Вставить", "Ctrl+V", Paste, ClipStore.CanPaste), Item("Удалить", "Delete", ed.Delete, () => ed.HasSelection),
                new Separator(), Item("Выбрать всё", "Ctrl+A", ed.SelectAll));
            var zoom = Sub("Масштаб", Item("Увеличить", "Ctrl +", () => work.ZoomStep(1)), Item("Уменьшить", "Ctrl -", () => work.ZoomStep(-1)), Item("100%", "Ctrl+0", () => work.SetZoom(1)), Item("По размеру окна", "Ctrl+9", () => work.ZoomToFit()));
            rulers = Check("Линейки", v => work.Rulers = v, "rulers"); grid = Check("Линии сетки", v => work.GridLines = v, "grid");
            statusItem = Check("Строка состояния", v => status.Visibility = v ? Visibility.Visible : Visibility.Collapsed, "status");
            var view = Sub("_Вид", zoom, new Separator(), rulers, grid, statusItem);
            foreach (var m in new[] { file, edit, view }) { m.SubmenuOpened += (s, e) => Guard(); menu.Items.Add(m); }

            var row = new DockPanel { Margin = new Thickness(6, 3, 10, 3), LastChildFill = false };
            Dock(row, menu, System.Windows.Controls.Dock.Left);
            redo = IconButton(Icons.Redo, "Повторить (Ctrl+Y)", ed.Redo); undo = IconButton(Icons.Undo, "Отменить (Ctrl+Z)", ed.Undo);
            undo.Margin = new Thickness(10, 0, 0, 0); undo.Height = redo.Height = 26;
            // Кнопка ниже обычной: с общим отступом 4 значок 20 x 20 в неё не помещается и срезается снизу.
            undo.Padding = redo.Padding = new Thickness(4, 1, 4, 1);
            ToolTipService.SetShowOnDisabled(undo, true); ToolTipService.SetShowOnDisabled(redo, true);
            Dock(row, undo, System.Windows.Controls.Dock.Left); Dock(row, redo, System.Windows.Controls.Dock.Left);
            return row;
        }

        MenuItem Check(string head, Action<bool> set, string key)
        {
            var m = new MenuItem { Header = head, IsCheckable = true };
            m.Click += (s, e) => { set(m.IsChecked); Settings.Set(key, m.IsChecked); Settings.Save(); }; return m;
        }

        // ================= панель инструментов =================
        Button IconButton(string[] icon, string tip, Action run)
        {
            var b = new Button { Content = Icons.Make(icon), ToolTip = tip }; b.SetResourceReference(StyleProperty, "IconButton");
            b.Click += (s, e) => { work.CommitText(); run(); work.FocusView(); }; return b;
        }
        ToggleButton Toggle(object content, string tip)
        { var b = new ToggleButton { Content = content, ToolTip = tip }; b.SetResourceReference(StyleProperty, "IconToggle"); return b; }

        ToggleButton ToolButton(Tool t, string[] icon, string tip)
        {
            var b = Toggle(Icons.Make(icon), tip); tools[t] = b;
            b.Click += (s, e) => { work.CommitText(); ed.Tool = t; Refresh(); work.FocusView(); }; return b;
        }

        static UIElement Group(string name, params UIElement[] items)
        {
            var g = new UniformGrid { Rows = 2, Columns = (items.Length + 1) / 2, VerticalAlignment = VerticalAlignment.Top };
            // Заполняем по столбцам, чтобы парные кнопки стояли друг под другом.
            for (int r = 0; r < 2; r++) for (int c = 0; c < g.Columns; c++) { int i = c * 2 + r; g.Children.Add(i < items.Length ? items[i] : new Border()); }
            return Labeled(name, g);
        }
        static UIElement Labeled(string name, UIElement body)
        {
            var s = new DockPanel { Margin = new Thickness(10, 4, 10, 4) };
            var l = Res(new TextBlock { Text = name, FontSize = 11, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 3, 0, 0) }, TextBlock.ForegroundProperty, "Muted");
            DockPanel.SetDock(l, System.Windows.Controls.Dock.Bottom); s.Children.Add(l); s.Children.Add(body);
            return Res(new Border { Child = s, BorderThickness = new Thickness(0, 0, 1, 0) }, Border.BorderBrushProperty, "Line");
        }

        UIElement ToolBand()
        {
            var p = new StackPanel { Orientation = Orientation.Horizontal };
            p.Children.Add(Group("Выделение", ToolButton(Tool.Cursor, Icons.Cursor, "Курсор: выбрать, двигать, менять размер (V)"), IconButton(Icons.SelectAll, "Выбрать всё (Ctrl+A)", ed.SelectAll),
                ToolButton(Tool.SelectRect, Icons.SelectRect, "Выделение прямоугольником"), ToolButton(Tool.SelectEllipse, Icons.SelectEllipse, "Выделение овалом (Shift — круг)")));
            crop = IconButton(Icons.Crop, "Обрезать холст по выделению или по краям выбранной картинки", ed.Crop);
            p.Children.Add(Group("Изображение", crop, IconButton(Icons.Resize, "Изменить размер", Resize), IconButton(Icons.RotateLeft, "Повернуть влево", () => ed.Rotate(3)), IconButton(Icons.RotateRight, "Повернуть вправо", () => ed.Rotate(1)),
                IconButton(Icons.FlipH, "Отразить по горизонтали", () => ed.Flip(true)), IconButton(Icons.FlipV, "Отразить по вертикали", () => ed.Flip(false))));
            p.Children.Add(Group("Инструменты", ToolButton(Tool.Pencil, Icons.Pencil, "Карандаш"), ToolButton(Tool.SquareEraser, Icons.SquareEraser, "Квадратный ластик: стирает верхний слой, открывая нижний"),
                ToolButton(Tool.Picker, Icons.Picker, "Пипетка: взять цвет с холста (или Alt + щелчок)"), ToolButton(Tool.Eraser, Icons.RoundEraser, "Круглый ластик: стирает верхний слой, открывая нижний")));
            p.Children.Add(Group("Фигуры", ToolButton(Tool.Line, Icons.Line, "Прямая линия (Shift — ровно по 45°)"), ToolButton(Tool.Arrow, Icons.Arrow, "Стрелка"), ToolButton(Tool.Rect, Icons.Rect, "Прямоугольник"),
                ToolButton(Tool.RoundRect, Icons.RoundRect, "Прямоугольник со скруглёнными углами"), ToolButton(Tool.Ellipse, Icons.Ellipse, "Овал (Shift — круг)"), ToolButton(Tool.Text, Icons.Text, "Текст")));
            p.Children.Add(Colors());
            var band = new DockPanel(); Dock(band, p, System.Windows.Controls.Dock.Left); band.Children.Add(tabs);
            return Res(new Border { Child = band, BorderThickness = new Thickness(0, 1, 0, 1) }, Border.BorderBrushProperty, "Line");
        }

        UIElement Colors()
        {
            var p = new StackPanel { Orientation = Orientation.Horizontal };
            var pair = new StackPanel { Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
            for (int i = 0; i < 2; i++)
            {
                int n = i;
                colorBoxes[i] = new Border { CornerRadius = new CornerRadius(3), BorderThickness = new Thickness(1), BorderBrush = Painter.Solid(0x55FFFFFF) };
                colorFrames[i] = new Border
                {
                    Width = 31, Height = 31, CornerRadius = new CornerRadius(6), BorderThickness = new Thickness(2), Padding = new Thickness(2), Background = Brushes.Transparent, Cursor = Cursors.Hand,
                    Child = colorBoxes[i], ToolTip = "Быстрый цвет: щёлкните, чтобы рисовать им. Палитра меняет цвет в выделенном квадрате"
                };
                colorFrames[i].MouseLeftButtonDown += (s, e) => { ActivateColor(n); e.Handled = true; };
                pair.Children.Add(colorFrames[i]);
            }
            p.Children.Add(pair);
            var g = new UniformGrid { Rows = 3, Columns = Palette.GetLength(0), VerticalAlignment = VerticalAlignment.Center };
            for (int r = 0; r < 3; r++) for (int c = 0; c < Palette.GetLength(0); c++)
            {
                uint v = Palette[c, r];
                var b = new Border { Width = 17, Height = 17, Margin = new Thickness(1.5), CornerRadius = new CornerRadius(3), Background = Painter.Solid(v), BorderThickness = new Thickness(1), Cursor = Cursors.Hand, BorderBrush = Painter.Solid(0x55FFFFFF) };
                b.MouseEnter += (s, e) => b.BorderBrush = Brushes.White; b.MouseLeave += (s, e) => b.BorderBrush = Painter.Solid(0x55FFFFFF);
                b.MouseLeftButtonDown += (s, e) => { SetColor(v); e.Handled = true; }; g.Children.Add(b);
            }
            p.Children.Add(g);
            var more = IconButton(Icons.Plus, "Другой цвет", () => { }); more.Margin = new Thickness(8, 0, 0, 0);
            more.Click += (s, e) => { var d = new ColorDialog(this, ed.Color); if (d.ShowDialog() == true) SetColor(d.Value); };
            p.Children.Add(more);
            return Labeled("Цвет", p);
        }

        void ActivateColor(int i)
        {
            if (work.IsEditingText) ed.ClearSelection();
            ed.ActivateColor(i); if (work.IsEditingText) work.Restyle(t => t with { Color = ed.Color });
            work.FocusView(); Refresh();
        }
        void SetColor(uint c) { if (work.IsEditingText) { ed.ClearSelection(); ed.SetColor(c); work.Restyle(t => t with { Color = c }); } else ed.SetColor(c); work.FocusView(); Refresh(); }

        // ================= строка настроек =================
        UIElement Options()
        {
            var host = new Grid { Height = 38, Margin = new Thickness(12, 0, 12, 0) };
            hint = Res(new TextBlock { VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis }, TextBlock.ForegroundProperty, "Muted");

            sizePanel = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            sizeLabel = new TextBlock { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
            slider = new Slider { Width = 220, Minimum = 1, Maximum = 50, VerticalAlignment = VerticalAlignment.Center };
            sizeBox = new TextBox { Width = 52, Margin = new Thickness(12, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center };
            slider.ValueChanged += (s, e) => { if (!refreshing) ed.SetSize(Math.Round(slider.Value)); };
            Action take = () => { if (!refreshing && double.TryParse(sizeBox.Text, out var v)) ed.SetSize(Math.Round(v)); Refresh(); };
            sizeBox.KeyDown += (s, e) => { if (e.Key == Key.Enter) { take(); work.FocusView(); } }; sizeBox.LostKeyboardFocus += (s, e) => take();
            sizePanel.Children.Add(sizeLabel); sizePanel.Children.Add(slider); sizePanel.Children.Add(sizeBox);
            sizePanel.Children.Add(Res(new TextBlock { Text = "пикселей", VerticalAlignment = VerticalAlignment.Center }, TextBlock.ForegroundProperty, "Muted"));

            textPanel = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            fonts = new ComboBox { Width = 210, ToolTip = "Шрифт" };
            foreach (var f in System.Windows.Media.Fonts.SystemFontFamilies.Select(f => f.Source).OrderBy(x => x, StringComparer.CurrentCultureIgnoreCase)) fonts.Items.Add(f);
            fonts.SelectionChanged += (s, e) => { if (!refreshing && fonts.SelectedItem is string f) ApplyStyle(t => t with { Font = f }); };
            fonts.DropDownClosed += (s, e) => work.FocusView();
            fontSize = new ComboBox { Width = 72, IsEditable = true, ToolTip = "Размер", Margin = new Thickness(8, 0, 10, 0), IsTextSearchEnabled = false };
            foreach (var n in new[] { 10, 12, 14, 16, 18, 20, 24, 28, 32, 36, 48, 60, 72, 96, 144, 200 }) fontSize.Items.Add(n.ToString());
            fontSize.SelectionChanged += (s, e) => { if (!refreshing && fontSize.SelectedItem is string v) TakeSize(v); };
            fontSize.DropDownClosed += (s, e) => work.FocusView();
            fontSize.KeyDown += (s, e) => { if (e.Key == Key.Enter) { TakeSize(fontSize.Text); work.FocusView(); } };
            fontSize.LostKeyboardFocus += (s, e) => { if (!refreshing && !fontSize.IsKeyboardFocusWithin) TakeSize(fontSize.Text); };
            textPanel.Children.Add(fonts); textPanel.Children.Add(fontSize);
            bold = Letter("Ж", "Полужирный", t => t.FontWeight = FontWeights.Bold, t => t with { Bold = !t.Bold });
            italic = Letter("К", "Курсив", t => t.FontStyle = FontStyles.Italic, t => t with { Italic = !t.Italic });
            underline = Letter("Ч", "Подчёркнутый", t => t.TextDecorations = TextDecorations.Underline, t => t with { Underline = !t.Underline });
            strike = Letter("З", "Зачёркнутый", t => t.TextDecorations = TextDecorations.Strikethrough, t => t with { Strike = !t.Strike });
            alignL = Align(Icons.AlignLeft, "По левому краю", TextAlign.Left); alignL.Margin = new Thickness(12, 0, 0, 0);
            alignC = Align(Icons.AlignCenter, "По центру", TextAlign.Center); alignR = Align(Icons.AlignRight, "По правому краю", TextAlign.Right);
            host.Children.Add(hint); host.Children.Add(sizePanel); host.Children.Add(textPanel);
            return host;
        }

        ToggleButton Letter(string c, string tip, Action<TextBlock> look, Func<TextObject, TextObject> f)
        {
            var t = new TextBlock { Text = c, FontSize = 15, FontFamily = new FontFamily("Segoe UI") }; look(t);
            var b = Toggle(t, tip); b.Click += (s, e) => ApplyStyle(f); textPanel.Children.Add(b); return b;
        }
        ToggleButton Align(string[] icon, string tip, TextAlign a)
        { var b = Toggle(Icons.Make(icon), tip); b.Click += (s, e) => ApplyStyle(t => t with { Align = a }); textPanel.Children.Add(b); return b; }

        void TakeSize(string v) { if (double.TryParse(v.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var n) && n >= 1 && n <= 1000 && Math.Abs(n - CurrentText.Size) > 0.01) ApplyStyle(t => t with { Size = n }); }

        TextObject CurrentText => work.EditingText ?? ed.Selected as TextObject ?? ed.TextStyle;

        void ApplyStyle(Func<TextObject, TextObject> f)
        {
            if (work.IsEditingText) work.Restyle(f); else ed.SetTextStyle(f);
            Refresh();
        }

        // ================= строка состояния =================
        Border StatusRow()
        {
            var d = new DockPanel { Margin = new Thickness(12, 0, 8, 0), Height = 30, LastChildFill = false };
            Func<double, TextBlock> cell = w => { var t = Res(new TextBlock { MinWidth = w, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 18, 0) }, TextBlock.ForegroundProperty, "Muted"); Dock(d, t, System.Windows.Controls.Dock.Left); return t; };
            posText = cell(90); selText = cell(150); sizeText = cell(130); fileText = cell(80);
            var plus = IconButton(Icons.Plus, "Увеличить", () => work.ZoomStep(1)); var minus = IconButton(Icons.Minus, "Уменьшить", () => work.ZoomStep(-1));
            zoomBox = new ComboBox { Width = 92, Height = 24, ToolTip = "Масштаб", VerticalAlignment = VerticalAlignment.Center };
            foreach (var z in new[] { "По окну", "10%", "25%", "50%", "75%", "100%", "150%", "200%", "300%", "400%", "600%", "800%" }) zoomBox.Items.Add(z);
            zoomBox.SelectionChanged += (s, e) =>
            {
                if (refreshing || !(zoomBox.SelectedItem is string z)) return;
                Dispatcher.BeginInvoke(new Action(() => { if (z.EndsWith("%")) work.SetZoom(double.Parse(z.TrimEnd('%')) / 100); else work.ZoomToFit(); work.FocusView(); }));
            };
            plus.Height = minus.Height = 26; plus.VerticalAlignment = minus.VerticalAlignment = VerticalAlignment.Center;
            Dock(d, plus, System.Windows.Controls.Dock.Right); Dock(d, zoomBox, System.Windows.Controls.Dock.Right); Dock(d, minus, System.Windows.Controls.Dock.Right);
            return Res(new Border { Child = d, BorderThickness = new Thickness(0, 1, 0, 0) }, Border.BorderBrushProperty, "Line");
        }

        public static string Bytes(long n) => n < 1024 ? n + " Б" : n < 1048576 ? (n / 1024.0).ToString("0.#") + " КБ" : (n / 1048576.0).ToString("0.#") + " МБ";

        // ================= обновление =================
        void Refresh()
        {
            if (refreshing || !IsInitializedUi) return;
            refreshing = true;
            try
            {
                foreach (var p in tools) p.Value.IsChecked = p.Key == ed.Tool;
                undo.IsEnabled = ed.CanUndo; redo.IsEnabled = ed.CanRedo; crop.IsEnabled = ed.CanCrop;
                for (int i = 0; i < 2; i++)
                {
                    colorBoxes[i].Background = Painter.Solid(ed.ColorAt(i));
                    if (i == ed.ActiveColor) Res(colorFrames[i], Border.BorderBrushProperty, "Accent"); else colorFrames[i].BorderBrush = Brushes.Transparent;
                }
                Title = (ed.IsDirty ? "*" : "") + DocName + " — Paintix";
                if (cur != null)
                {
                    fileText.Text = cur.FileSize; tabs.Sync(docs, cur);
                    if (cur.ThumbState != ed.State && !thumbTimer.IsEnabled) thumbTimer.Start();
                }

                bool text = work.IsEditingText || ed.Selected is TextObject || ed.Tool == Tool.Text;
                bool size = !text && (ed.Selected is BoxObject || ed.Selected is LineObject || ed.Tool == Tool.Pencil || ed.IsEraser || ed.Tool >= Tool.Line);
                textPanel.Visibility = text ? Visibility.Visible : Visibility.Collapsed; sizePanel.Visibility = size ? Visibility.Visible : Visibility.Collapsed;
                hint.Visibility = text || size ? Visibility.Collapsed : Visibility.Visible;
                if (size)
                {
                    slider.Maximum = ed.IsEraser ? 200 : 50; slider.Value = ed.ActiveSize;
                    string owner = ed.Tool + "/" + ed.SelectedId;
                    if (!sizeBox.IsKeyboardFocused || owner != sizeOwner) sizeBox.Text = ed.ActiveSize.ToString("0.#");
                    sizeOwner = owner; sizeLabel.Text = ed.IsEraser ? "Размер ластика" : "Толщина";
                }
                else if (text)
                {
                    var t = CurrentText; fonts.SelectedItem = t.Font; string fs = t.Size.ToString("0.#", CultureInfo.InvariantCulture);
                    if (!fontSize.IsKeyboardFocusWithin || fontSize.IsDropDownOpen) { fontSize.SelectedItem = fontSize.Items.Contains(fs) ? fs : null; fontSize.Text = fs; }
                    bold.IsChecked = t.Bold; italic.IsChecked = t.Italic; underline.IsChecked = t.Underline; strike.IsChecked = t.Strike;
                    alignL.IsChecked = t.Align == TextAlign.Left; alignC.IsChecked = t.Align == TextAlign.Center; alignR.IsChecked = t.Align == TextAlign.Right;
                }
                else hint.Text = Hint();

                var b = ed.Marquee != null ? ed.Marquee.Rect : ed.Selected?.Bounds.RoundOut() ?? new Rc();
                selText.Text = b.IsEmpty ? "" : $"Выделено: {b.W:0} × {b.H:0}"; sizeText.Text = $"Холст: {ed.State.W} × {ed.State.H}";
                string z = (work.Zoom * 100).ToString("0") + "%"; if (!zoomBox.Items.Contains(z)) { if (zoomBox.Items.Count > 12) zoomBox.Items.RemoveAt(12); zoomBox.Items.Add(z); }
                zoomBox.SelectedItem = z;
                if (!ed.Busy) { painter.Trim(ed.State); if (cur != null) layers.Sync(cur.Doc, ed.State, ed.SelectedId); }
            }
            finally { refreshing = false; }
            RefreshPointer();
        }
        bool IsInitializedUi => zoomBox != null && work != null;

        string Hint()
        {
            switch (ed.Tool)
            {
                case Tool.SelectRect: case Tool.SelectEllipse: return ed.Marquee == null ? "Обведите область. Инструмент только выделяет и ничего не двигает." : "Шарики на рамке меняют размер области, картинка при этом не растягивается. Можно копировать, вырезать, удалить или обрезать холст по выделению.";
                case Tool.Picker: return "Щёлкните по цвету на холсте.";
                default: return ed.Selected is ImageObject ? "Тяните картинку, чтобы двигать, или маркеры, чтобы менять размер. «Обрезать» подгонит холст по её краям." : "Щёлкните по картинке, тексту или фигуре, чтобы снова их править.";
            }
        }

        void RefreshPointer()
        {
            var p = work.Pointer; posText.Text = work.PointerInside && ed.State.Canvas.Contains(p) ? $"{Math.Floor(p.X):0}, {Math.Floor(p.Y):0}" : "";
        }

        // ================= контекстное меню =================
        void OpenMenu(bool onObject)
        {
            var sel = ed.HasSelection; guarded.RemoveAll(g => g.item.Tag as string == "ctx");
            var turn = Sub("Повернуть", Item("Вправо на 90°", "", () => ed.Rotate(1)), Item("Влево на 90°", "", () => ed.Rotate(3)), Item("На 180°", "", () => ed.Rotate(2)));
            var flip = Sub("Отразить", Item("По горизонтали", "", () => ed.Flip(true)), Item("По вертикали", "", () => ed.Flip(false)));
            var m = new ContextMenu { PlacementTarget = work, Placement = PlacementMode.MousePoint };
            Action<MenuItem, bool> add = (i, on) => { i.IsEnabled = on; m.Items.Add(i); };
            add(Item("Вырезать", "Ctrl+X", Cut), sel); add(Item("Копировать", "Ctrl+C", Copy), sel); add(Item("Вставить", "Ctrl+V", Paste), ClipStore.CanPaste());
            m.Items.Add(new Separator());
            add(Item("Обрезать", "", ed.Crop), ed.CanCrop); if (!onObject) add(Item("Выбрать всё", "Ctrl+A", ed.SelectAll), true); add(Item("Удалить", "Delete", ed.Delete), sel);
            m.Items.Add(new Separator());
            m.Items.Add(turn); m.Items.Add(flip); add(Item("Изменить размер...", "", Resize), true);
            if (onObject) { m.Items.Add(new Separator()); add(Item("На передний план", "", ed.ToFront), true); add(Item("На задний план", "", ed.ToBack), true); }
            m.IsOpen = true;
        }

        // ================= команды =================
        void Copy() { var r = ed.CopyPixels(); if (r != null) ClipStore.Copy(r, ed.CopyObject()); }
        void Cut() { if (!ed.HasSelection) return; Copy(); ed.Delete(); }
        void Paste()
        {
            int w = ed.State.W, h = ed.State.H;
            try { ClipStore.Paste(ed); }
            catch (Exception e) when (e is NotSupportedException || e is IOException || e is InvalidOperationException || e is FormatException)
            { Dialogs.Error(this, "Не удалось вставить", e is InvalidOperationException ? e.Message : "В буфере нет картинки, которую можно прочитать."); return; }
            if (ed.State.W != w || ed.State.H != h) work.ZoomToFit(true);
        }
        void Resize()
        {
            string what = ed.Marquee != null ? "Выделение" : ed.Selected != null ? "Объект" : "Весь рисунок";
            var d = new ResizeDialog(this, ed.CurrentSize, what); if (d.ShowDialog() == true) ed.Resize(d.Result.X, d.Result.Y);
        }
        void Properties()
        {
            var d = new PropertiesDialog(this, ed.State, cur.Path, cur.Dpi); if (d.ShowDialog() != true) return;
            if (d.W != ed.State.W || d.H != ed.State.H || d.Transparent != ed.State.Transparent) ed.SetCanvas(d.W, d.H, d.Transparent);
        }
        void Print() => new PrintDialogEx(this, painter.FlattenBitmap(ed.State with { Transparent = false }, ed.State.Canvas), cur.Dpi, DocName).ShowDialog();

        void About() => Dialogs.Info(this, "О программе", $"Paintix {App.Version}\n\nФайл программы: {App.ExePath}");

        // ================= связь с картинками =================
        static readonly string LinkTypes = string.Join(", ", FileLinks.Extensions.Select(x => x.TrimStart('.').ToUpperInvariant()));

        void LinkPictures()
        {
            if (!Dialogs.Ask(this, "Связать с картинками", $"Paintix появится в меню «Открыть с помощью» для файлов {LinkTypes}.\n\nПрограмма по умолчанию при этом не изменится. Запись делается в настройках Windows текущего пользователя, убрать её можно командой «Убрать связь с картинками».\n\nБудет записан путь: {App.ExePath}\nЕсли потом переместите программу, выполните эту команду ещё раз.", "Связать")) return;
            if (TryLink(() => ShellLink.Add(App.ExePath)))
                Dialogs.Info(this, "Связь создана", "Чтобы картинки всегда открывались в Paintix: щёлкните по файлу правой кнопкой, «Открыть с помощью» → «Выбрать другое приложение» → Paintix → «Всегда». Это нужно сделать для каждого типа файлов отдельно.");
        }
        void UnlinkPictures()
        {
            if (Dialogs.Ask(this, "Убрать связь", "Paintix исчезнет из меню «Открыть с помощью». Если он был выбран программой по умолчанию, Windows предложит выбрать другую.", "Убрать")) TryLink(() => ShellLink.Remove());
        }
        bool TryLink(Action a)
        {
            try { a(); return true; }
            catch (Exception e) when (e is UnauthorizedAccessException || e is System.Security.SecurityException || e is IOException) { Dialogs.Error(this, "Не удалось изменить настройки Windows", e.Message); return false; }
        }

        // ================= файлы от других запусков =================
        /// <summary>Вызывается из фонового потока. false — окно уже закрывается.</summary>
        public bool Receive(string[] files)
        {
            lock (inbox) { if (closed) return false; inbox.Enqueue(files); }
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (WindowState == WindowState.Minimized) SystemCommands.RestoreWindow(this);
                (OwnedWindows.Cast<Window>().LastOrDefault(w => w.IsVisible) ?? this).Activate(); TakeInbox();   // открыт вопрос — фокус ему
            }));
            return true;
        }

        void TakeInbox()
        {
            // Посреди вопроса о сохранении или движения мыши менять вкладку нельзя, ждём.
            while (IsLoaded && !ComponentDispatcher.IsThreadModal && !ed.Busy)
            {
                string[] files; lock (inbox) { if (inbox.Count == 0) { inboxTimer.Stop(); return; } files = inbox.Dequeue(); }
                if (files.Length == 0 && (cur.Path != null || ed.IsDirty)) NewDocument();
                foreach (var f in files) OpenFile(f);
                work.FocusView();
            }
            inboxTimer.Start();
        }

        // ================= файлы =================
        string DocName => cur?.Name ?? "Безымянный";

        void NewDocument()
        {
            // Размер, который человек задал чистому листу в прошлый раз; если не задавал — почти до краёв окна.
            int w = Settings.Int("w", 0), h = Settings.Int("h", 0); if (w <= 0 || h <= 0) { var fit = work.SheetSize(); w = (int)fit.X; h = (int)fit.Y; }
            var d = new OpenDoc { Blank = true, View = new ViewState { Zoom = 1 }, Doc = new Document(new DocState { W = Math.Min(w, Raster.MaxSide), H = Math.Min(h, Raster.MaxSide) }) };
            for (int n = 2; docs.Any(x => x.Path == null && x.Untitled == d.Untitled); n++) d.Untitled = "Безымянный " + n;
            AddDoc(d);
        }

        /// <summary>Новый документ встаёт последней вкладкой и сразу открывается.</summary>
        void AddDoc(OpenDoc d) { work.CommitText(); docs.Add(d); ShowDoc(d); ed.ResetColors(); }

        void ShowDoc(OpenDoc d)
        {
            if (d == cur) return;
            work.CommitText();
            if (cur != null && docs.Contains(cur)) { cur.View = work.SaveView(); RefreshThumb(); }
            thumbTimer.Stop(); cur = d; ed.Show(d.Doc);
            if (d.View == null) work.ZoomToFit(true); else work.RestoreView(d.View);
            RefreshThumb(); Refresh();
        }

        /// <summary>Щелчок по слою выбирает его объект на холсте; щелчок по фону снимает выбор.</summary>
        void PickLayer(int id)
        {
            work.CommitText();
            if (id == 0) ed.ClearSelection();
            else { if (ed.Tool != Tool.Cursor) ed.Tool = Tool.Cursor; ed.Select(id); }
            Refresh(); work.FocusView();
        }

        void DeleteLayer(int id)
        {
            work.CommitText();
            var o = ed.State.Find(id); if (o == null) return;
            if (Dialogs.Ask(this, "Удалить слой", $"Слой {Layers.Name(o)} будет удалён с холста.\n\nВернуть его можно командой «Отменить» (Ctrl+Z).", "Удалить")) ed.RemoveLayer(id);
            Refresh(); work.FocusView();
        }

        void MergeLayers(int[] ids)
        {
            work.CommitText();
            if (!ed.CanMerge(ids)) return;
            ed.Merge(ids); layers.ClearChecks(); Refresh(); work.FocusView();
        }

        void RefreshThumb()
        {
            if (cur == null || cur.ThumbState == ed.State) return;
            cur.Thumb = painter.Thumbnail(ed.State, 256, 128); cur.ThumbState = ed.State;
        }

        void CloseDoc(OpenDoc d)
        {
            var back = cur; work.CommitText();
            if (d.Doc.IsDirty) { ShowDoc(d); if (!AskSave()) return; }
            int i = docs.IndexOf(d); docs.RemoveAt(i); layers.Forget(d.Doc);
            if (docs.Count == 0) NewDocument();             // окно без документа не бывает
            else if (back != d) ShowDoc(back);
            else ShowDoc(docs[Math.Min(i, docs.Count - 1)]);
            Refresh(); work.FocusView();
        }

        bool AskSave()
        {
            work.CommitText(); if (!ed.IsDirty) return true;
            var a = Dialogs.AskSave(this, DocName); return a == null ? false : a == false || Save();
        }

        void Open()
        {
            var d = new OpenFileDialog { Filter = Files.OpenFilter }; if (d.ShowDialog(this) == true) OpenFile(d.FileName);
        }

        bool OpenFile(string file)
        {
            try
            {
                string full = Path.GetFullPath(file);
                var same = docs.FirstOrDefault(x => string.Equals(x.Path, full, StringComparison.OrdinalIgnoreCase));
                if (same != null) { ShowDoc(same); return true; }      // две вкладки одного файла затирали бы друг друга
                var r = Files.Load(full, out var dpi);
                AddDoc(new OpenDoc { Path = full, Dpi = dpi, FileSize = Bytes(new FileInfo(full).Length), Doc = new Document(DocState.FromImage(r)) });
                return true;
            }
            catch (Exception e) when (e is IOException || e is NotSupportedException || e is UnauthorizedAccessException || e is InvalidOperationException || e is FormatException || e is ArgumentException)
            { Dialogs.Error(this, "Не удалось открыть файл", Files.WhyUnreadable(file, e)); return false; }
        }

        bool Save() { work.CommitText(); return cur.Path != null && Files.CanSaveAs(cur.Path) ? Write(cur.Path) : SaveAs(); }

        bool SaveAs()
        {
            work.CommitText(); string path = cur.Path;
            var d = new SaveFileDialog { Filter = Files.SaveFilter, AddExtension = true, DefaultExt = ".png", FileName = path == null ? "Рисунок" : Path.GetFileNameWithoutExtension(path) };
            if (path != null) { d.InitialDirectory = Path.GetDirectoryName(path); var x = Path.GetExtension(path).ToLowerInvariant(); d.FilterIndex = x.StartsWith(".j") ? 2 : x == ".bmp" ? 3 : 1; }
            if (d.ShowDialog(this) != true) return false;
            string f = d.FileName; if (!Files.CanSaveAs(f)) f += ".png";
            return Write(f);
        }

        bool Write(string file)
        {
            try { Files.Save(painter, ed.State, file, cur.Dpi); }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is NotSupportedException) { Dialogs.Error(this, "Не удалось сохранить", e.Message); return false; }
            cur.Path = file; cur.FileSize = Bytes(new FileInfo(file).Length); ed.MarkSaved(); Refresh(); return true;
        }

        void OnDropFiles(object s, DragEventArgs e)
        {
            if (!(e.Data.GetData(DataFormats.FileDrop) is string[] f) || f.Length == 0) return;
            work.CommitText(); int w = ed.State.W, h = ed.State.H;
            try { ed.PasteImage(Files.Load(f[0], out _)); }
            catch (Exception x) when (x is IOException || x is NotSupportedException || x is InvalidOperationException || x is FormatException || x is UnauthorizedAccessException)
            { Dialogs.Error(this, "Не удалось вставить файл", Files.WhyUnreadable(f[0], x)); return; }
            if (ed.State.W != w || ed.State.H != h) work.ZoomToFit(true);
        }

        void OnClosing(object s, CancelEventArgs e)
        {
            work.CommitText();
            foreach (var d in docs.Where(x => x.Doc.IsDirty).ToList()) { ShowDoc(d); if (!AskSave()) { e.Cancel = true; return; } }
            lock (inbox) { if (inbox.Count > 0) e.Cancel = true; else closed = true; }   // пока отвечали, пришёл файл: окно остаётся с ним
            if (!e.Cancel) { WindowMemory.Keep(this); Settings.Save(); }
        }

        // ================= клавиатура =================
        void OnKey(object s, KeyEventArgs e)
        {
            bool ctrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0, shift = (Keyboard.Modifiers & ModifierKeys.Shift) != 0, alt = (Keyboard.Modifiers & ModifierKeys.Alt) != 0;
            bool typing = Keyboard.FocusedElement is TextBox;
            if (e.Key == Key.Escape && layers.CancelDrag()) { e.Handled = true; return; }
            if (e.Key == Key.Escape)
            {
                if (work.IsEditingText) { work.CommitText(); e.Handled = true; }
                else if (typing) { work.FocusView(); e.Handled = true; }
                else if (!(Keyboard.FocusedElement is MenuItem)) { ed.Escape(); e.Handled = true; }
                return;
            }
            Action run = null;
            if (ctrl && !alt)
                switch (e.Key)
                {
                    case Key.N: run = NewDocument; break;
                    case Key.O: run = Open; break;
                    case Key.S: run = () => { if (shift) SaveAs(); else Save(); }; break;
                    case Key.P: run = Print; break;
                    case Key.OemPlus: case Key.Add: run = () => work.ZoomStep(1); break;
                    case Key.OemMinus: case Key.Subtract: run = () => work.ZoomStep(-1); break;
                    case Key.D0: case Key.NumPad0: run = () => work.SetZoom(1); break;
                    case Key.D9: case Key.NumPad9: run = () => work.ZoomToFit(); break;
                }
            if (run != null) { e.Handled = true; if (!ed.Busy) { work.CommitText(); run(); } return; }
            if (typing || ed.Busy || Keyboard.FocusedElement is ComboBox || Keyboard.FocusedElement is ComboBoxItem || Keyboard.FocusedElement is MenuItem) return;
            if (ctrl && !alt)
                switch (e.Key)
                {
                    case Key.Z: run = shift ? (Action)ed.Redo : ed.Undo; break;
                    case Key.Y: run = ed.Redo; break;
                    case Key.X: run = Cut; break;
                    case Key.C: run = Copy; break;
                    case Key.V: run = Paste; break;
                    case Key.A: run = ed.SelectAll; break;
                }
            else if (!alt)
            {
                double step = shift ? 10 : 1;
                switch (e.Key)
                {
                    case Key.Delete: run = ed.Delete; break;
                    case Key.Left: run = () => ed.Nudge(-step, 0); break;
                    case Key.Right: run = () => ed.Nudge(step, 0); break;
                    case Key.Up: run = () => ed.Nudge(0, -step); break;
                    case Key.Down: run = () => ed.Nudge(0, step); break;
                    case Key.V: run = () => ed.Tool = Tool.Cursor; break;
                }
            }
            if (run != null) { run(); e.Handled = true; }
        }
    }
}
