using System;
using System.Globalization;
using System.IO;
using System.Printing;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using Paintix.Core;

namespace Paintix
{
    /// <summary>Общий вид окон: тёмный фон, кнопки справа внизу, Esc закрывает.</summary>
    class Dialog : Window
    {
        protected readonly StackPanel Body = new StackPanel { Margin = new Thickness(22, 20, 22, 8) };
        protected readonly StackPanel Buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(22, 10, 22, 18) };

        protected Dialog(Window owner, string title)
        {
            Owner = owner; Title = title; SizeToContent = SizeToContent.WidthAndHeight; ResizeMode = ResizeMode.NoResize;
            WindowStartupLocation = WindowStartupLocation.CenterOwner; ShowInTaskbar = false; UseLayoutRounding = true;
            SetResourceReference(BackgroundProperty, "Panel"); SetResourceReference(ForegroundProperty, "Ink"); FontSize = 13;
            var root = new StackPanel(); root.Children.Add(Body); root.Children.Add(Buttons); Content = root;
            Native.DarkTitle(this);
        }

        protected Button AddButton(string text, Action click, bool primary = false, bool cancel = false)
        {
            var b = new Button { Content = text, IsDefault = primary, IsCancel = cancel, Margin = new Thickness(8, 0, 0, 0) };
            if (primary) b.SetResourceReference(StyleProperty, "PrimaryButton");
            if (click != null) b.Click += (s, e) => click();
            Buttons.Children.Add(b); return b;
        }

        protected static TextBlock Label(string t, bool muted = false)
        {
            var b = new TextBlock { Text = t, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap, MaxWidth = 440 };
            if (muted) b.SetResourceReference(TextBlock.ForegroundProperty, "Muted"); return b;
        }

        protected static FrameworkElement Row(string label, UIElement field, string unit = null)
        {
            var p = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 4) };
            var l = Label(label, true); l.Width = 130; p.Children.Add(l); p.Children.Add(field);
            if (unit != null) { var u = Label(unit, true); u.Margin = new Thickness(8, 0, 0, 0); p.Children.Add(u); }
            return p;
        }

        protected static bool Number(TextBox b, out double v) =>
            double.TryParse(b.Text.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out v) && v > 0;
    }

    static class Dialogs
    {
        sealed class Message : Dialog
        {
            public int Answer;
            public Message(Window o, string title, string text, params string[] buttons) : base(o, title)
            {
                Body.Children.Add(Label(text));
                for (int i = 0; i < buttons.Length; i++) { int n = i + 1; AddButton(buttons[i], () => { Answer = n; Close(); }, i == 0, i == buttons.Length - 1); }
            }
        }
        public static bool Ask(Window o, string title, string text, string yes)
        { var d = new Message(o, title, text, yes, "Отмена"); d.ShowDialog(); return d.Answer == 1; }
        public static void Info(Window o, string title, string text) => new Message(o, title, text, "Понятно").ShowDialog();
        public static void Error(Window o, string title, string text) => new Message(o, title, text, "Понятно").ShowDialog();
        /// <summary>true — сохранить, false — не сохранять, null — отмена.</summary>
        public static bool? AskSave(Window o, string name)
        {
            var m = new Message(o, "Paintix", $"Сохранить изменения в «{name}»?", "Сохранить", "Не сохранять", "Отмена"); m.ShowDialog();
            return m.Answer == 1 ? true : m.Answer == 2 ? false : (bool?)null;
        }
    }

    sealed class ResizeDialog : Dialog
    {
        readonly RadioButton percent = new RadioButton { Content = "В процентах", IsChecked = true, Margin = new Thickness(0, 0, 24, 0) }, pixels = new RadioButton { Content = "В пикселях" };
        readonly TextBox w = new TextBox { Width = 100 }, h = new TextBox { Width = 100 };
        readonly Pt size; readonly TextBlock result; bool busy;
        public Pt Result;

        public ResizeDialog(Window o, Pt size, string what) : base(o, "Изменить размер")
        {
            this.size = size;
            var t = Label($"{what}: {size.X:0} × {size.Y:0} пикселей", true); t.Margin = new Thickness(0, 0, 0, 12); Body.Children.Add(t);
            var p = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 10) }; p.Children.Add(percent); p.Children.Add(pixels); Body.Children.Add(p);
            Body.Children.Add(Row("По горизонтали", w)); Body.Children.Add(Row("По вертикали", h));
            result = Label("", true); result.Margin = new Thickness(0, 10, 0, 0); Body.Children.Add(result);
            AddButton("Применить", Accept, true); AddButton("Отмена", null, false, true);
            percent.Checked += (s, e) => Fill(); pixels.Checked += (s, e) => Fill();
            w.TextChanged += (s, e) => Link(true); h.TextChanged += (s, e) => Link(false);
            Fill(); Loaded += (s, e) => { w.Focus(); w.SelectAll(); };
        }

        bool Percent => percent.IsChecked == true;
        void Fill() { busy = true; w.Text = Percent ? "100" : size.X.ToString("0"); h.Text = Percent ? "100" : size.Y.ToString("0"); busy = false; Link(true); w.SelectAll(); }

        void Link(bool fromW)
        {
            if (busy) return; busy = true;
            var a = fromW ? w : h; var b = fromW ? h : w;
            if (Number(a, out var v))
            {
                double k = Percent ? v / 100 : v / (fromW ? size.X : size.Y);
                b.Text = Percent ? a.Text : Math.Max(1, Math.Round((fromW ? size.Y : size.X) * k)).ToString("0");
                Result = new Pt(Math.Max(1, Math.Round(size.X * k)), Math.Max(1, Math.Round(size.Y * k)));
                result.Text = $"Станет {Result.X:0} × {Result.Y:0}. Пропорции сохраняются.";
            }
            else { Result = new Pt(); result.Text = "Введите число больше нуля."; }
            busy = false;
        }

        void Accept()
        {
            if (Result.X < 1) return;
            if (Result.X > Raster.MaxSide || Result.Y > Raster.MaxSide) { result.Text = $"Слишком много: предел {Raster.MaxSide} пикселей по стороне."; return; }
            DialogResult = true;
        }
    }

    sealed class PropertiesDialog : Dialog
    {
        readonly TextBox w = new TextBox { Width = 90 }, h = new TextBox { Width = 90 };
        readonly RadioButton white = new RadioButton { Content = "Белый", Margin = new Thickness(0, 0, 20, 0) }, clear = new RadioButton { Content = "Прозрачный" };
        readonly TextBlock note;
        public double W, H; public bool Transparent => clear.IsChecked == true;

        public PropertiesDialog(Window o, DocState s, string path, double dpi) : base(o, "Свойства")
        {
            if (path != null && File.Exists(path))
            {
                var f = new FileInfo(path);
                Body.Children.Add(Row("Файл", Label(f.Name))); Body.Children.Add(Row("Папка", Label(f.DirectoryName)));
                Body.Children.Add(Row("Размер на диске", Label(MainWindow.Bytes(f.Length)))); Body.Children.Add(Row("Изменён", Label(f.LastWriteTime.ToString("g"))));
            }
            else Body.Children.Add(Row("Файл", Label("ещё не сохранён")));
            Body.Children.Add(Row("Разрешение", Label($"{dpi:0} точек на дюйм")));
            w.Text = s.W.ToString(); h.Text = s.H.ToString(); (s.Transparent ? clear : white).IsChecked = true;
            Body.Children.Add(Row("Ширина холста", w, "пикселей")); Body.Children.Add(Row("Высота холста", h, "пикселей"));
            var bg = new StackPanel { Orientation = Orientation.Horizontal }; bg.Children.Add(white); bg.Children.Add(clear); Body.Children.Add(Row("Фон холста", bg));
            note = Label("Картинки на холсте при этом не масштабируются.", true); note.Margin = new Thickness(0, 10, 0, 0); Body.Children.Add(note);
            AddButton("Применить", () =>
            {
                if (Number(w, out W) && Number(h, out H) && W <= Raster.MaxSide && H <= Raster.MaxSide) DialogResult = true;
                else note.Text = $"Ширина и высота — числа от 1 до {Raster.MaxSide}.";
            }, true);
            AddButton("Отмена", null, false, true);
        }
    }

    /// <summary>Свой выбор цвета: поле насыщенности, полоса оттенка и код.</summary>
    sealed class ColorDialog : Dialog
    {
        const double S = 220;
        readonly Canvas field = new Canvas { Width = S, Height = S, ClipToBounds = true, Cursor = Cursors.Cross }, hue = new Canvas { Width = 22, Height = S, Margin = new Thickness(12, 0, 0, 0), Cursor = Cursors.Hand };
        readonly Rectangle tint = new Rectangle { Width = S, Height = S };
        readonly Ellipse dot = new Ellipse { Width = 12, Height = 12, Stroke = Brushes.White, StrokeThickness = 2, IsHitTestVisible = false };
        readonly Rectangle bar = new Rectangle { Width = 26, Height = 4, Stroke = Brushes.White, StrokeThickness = 1.5, IsHitTestVisible = false };
        readonly Border sample = new Border { Width = 46, Height = 27, CornerRadius = new CornerRadius(4) };
        readonly TextBox code = new TextBox { Width = 100, Margin = new Thickness(10, 0, 0, 0) };
        double hh, ss, vv; bool busy;
        public uint Value;

        public ColorDialog(Window o, uint c) : base(o, "Другой цвет")
        {
            field.Children.Add(tint);
            field.Children.Add(new Rectangle { Width = S, Height = S, Fill = new LinearGradientBrush(Colors.White, Color.FromArgb(0, 255, 255, 255), 0) });
            field.Children.Add(new Rectangle { Width = S, Height = S, Fill = new LinearGradientBrush(Color.FromArgb(0, 0, 0, 0), Colors.Black, 90) });
            field.Children.Add(dot);
            var rainbow = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
            for (int i = 0; i <= 6; i++) rainbow.GradientStops.Add(new GradientStop(Wpf(FromHsv(i * 60 % 360, 1, 1)), i / 6.0));
            hue.Children.Add(new Rectangle { Width = 22, Height = S, Fill = rainbow }); Canvas.SetLeft(bar, -2); hue.Children.Add(bar);
            Drag(field, p => { ss = p.X / S; vv = 1 - p.Y / S; }); Drag(hue, p => hh = Math.Min(359.9, p.Y / S * 360));
            var top = new StackPanel { Orientation = Orientation.Horizontal }; top.Children.Add(field); top.Children.Add(hue); Body.Children.Add(top);
            var low = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 14, 0, 0) }; low.Children.Add(sample); low.Children.Add(code); Body.Children.Add(low);
            code.TextChanged += (s, e) =>
            {
                string t = code.Text.Trim().TrimStart('#');
                if (!busy && t.Length == 6 && uint.TryParse(t, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var v)) { ToHsv(v); Show(false); }
            };
            AddButton("Выбрать", () => DialogResult = true, true); AddButton("Отмена", null, false, true);
            ToHsv(c); Show(true);
        }

        void Drag(Canvas c, Action<Point> set)
        {
            Action<MouseEventArgs> go = e => { var p = e.GetPosition(c); set(new Point(Num.Clamp(p.X, 0, S), Num.Clamp(p.Y, 0, S))); Show(true); };
            c.MouseLeftButtonDown += (s, e) => { c.CaptureMouse(); go(e); };
            c.MouseMove += (s, e) => { if (c.IsMouseCaptured) go(e); };
            c.MouseLeftButtonUp += (s, e) => c.ReleaseMouseCapture();
        }

        void Show(bool text)
        {
            Value = FromHsv(hh, ss, vv); tint.Fill = Painter.Solid(FromHsv(hh, 1, 1)); sample.Background = Painter.Solid(Value);
            Canvas.SetLeft(dot, ss * S - 6); Canvas.SetTop(dot, (1 - vv) * S - 6); Canvas.SetTop(bar, hh / 360 * S - 2);
            if (text) { busy = true; code.Text = "#" + (Value & 0xFFFFFF).ToString("X6"); busy = false; }
        }

        static Color Wpf(uint c) => Color.FromRgb((byte)(c >> 16), (byte)(c >> 8), (byte)c);
        static uint FromHsv(double h, double s, double v)
        {
            Func<double, uint> f = n => { double k = (n + h / 60) % 6; return (uint)Math.Round(255 * (v - v * s * Math.Max(0, Math.Min(Math.Min(k, 4 - k), 1)))); };
            return 0xFF000000 | f(5) << 16 | f(3) << 8 | f(1);
        }
        void ToHsv(uint c)
        {
            double r = (c >> 16 & 255) / 255.0, g = (c >> 8 & 255) / 255.0, b = (c & 255) / 255.0, max = Math.Max(r, Math.Max(g, b)), d = max - Math.Min(r, Math.Min(g, b));
            vv = max; ss = max == 0 ? 0 : d / max;
            if (d > 0) hh = 60 * (max == r ? ((g - b) / d + 6) % 6 : max == g ? (b - r) / d + 2 : (r - g) / d + 4);
        }
    }

    sealed class PrintDialogEx : Dialog
    {
        readonly BitmapSource image; readonly double dpi; readonly string name;
        readonly RadioButton fit = new RadioButton { Content = "Вписать в страницу", IsChecked = true, Margin = new Thickness(0, 0, 24, 0) }, real = new RadioButton { Content = "Реальный размер" };
        readonly Canvas sheet = new Canvas { ClipToBounds = true, Background = Brushes.White };
        readonly Image preview = new Image { Stretch = Stretch.Fill };
        readonly bool landscape;

        public PrintDialogEx(Window o, BitmapSource image, double dpi, string name) : base(o, "Печать")
        {
            this.image = image; this.dpi = dpi; this.name = name; landscape = image.PixelWidth > image.PixelHeight;
            preview.Source = image; sheet.Children.Add(preview);
            sheet.Width = landscape ? 340 : 240; sheet.Height = landscape ? 240 : 340;
            Body.Children.Add(new Border { Child = sheet, Padding = new Thickness(24), HorizontalAlignment = HorizontalAlignment.Center });
            var p = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 12, 0, 0) }; p.Children.Add(fit); p.Children.Add(real); Body.Children.Add(p);
            fit.Checked += (s, e) => Preview(); real.Checked += (s, e) => Preview(); Preview();
            AddButton("Печать...", Print, true); AddButton("Отмена", null, false, true);
        }

        /// <summary>Место картинки на странице, единица — 1/96 дюйма.</summary>
        Rect Place(double pw, double ph)
        {
            double w = image.PixelWidth * 96 / dpi, h = image.PixelHeight * 96 / dpi, m = 24;
            if (fit.IsChecked == true) { double k = Math.Min((pw - 2 * m) / w, (ph - 2 * m) / h); w *= k; h *= k; }
            return new Rect((pw - w) / 2, (ph - h) / 2, w, h);
        }

        void Preview()
        {
            double pw = landscape ? 1122.5 : 793.7, ph = landscape ? 793.7 : 1122.5, k = sheet.Width / pw; var r = Place(pw, ph);
            Canvas.SetLeft(preview, r.X * k); Canvas.SetTop(preview, r.Y * k); preview.Width = r.Width * k; preview.Height = r.Height * k;
        }

        void Print()
        {
            var d = new PrintDialog(); d.PrintTicket.PageOrientation = landscape ? PageOrientation.Landscape : PageOrientation.Portrait;
            if (d.ShowDialog() != true) return;
            var v = new DrawingVisual();
            using (var dc = v.RenderOpen()) dc.DrawImage(image, Place(d.PrintableAreaWidth, d.PrintableAreaHeight));
            d.PrintVisual(v, name); DialogResult = true;
        }
    }
}
