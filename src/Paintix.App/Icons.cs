using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Shapes;

namespace Paintix
{
    /// <summary>Значки в поле 20 x 20. Первая строка — обводка, вторая — заливка, третья — пунктир, четвёртая — готовые штрихи с прямыми углами.</summary>
    static class Icons
    {
        public static readonly string[] Cursor = { "M5,2.5 L5,15.5 L8.4,12.4 L10.7,17.3 L12.8,16.3 L10.6,11.6 L15.2,11.3 Z" };
        // Автоматический пунктир не попадает штрихами в углы, поэтому рамка нарисована явно: четыре уголка и по штриху посередине сторон.
        const string DashedSquare = "M3,6 V3 H6 M8,3 H12 M14,3 H17 V6 M17,8 V12 M17,14 V17 H14 M12,17 H8 M6,17 H3 V14 M3,12 V8";
        public static readonly string[] SelectRect = { null, null, null, DashedSquare };
        public static readonly string[] SelectEllipse = { null, null, "M2.5,10 A7.5,6.5 0 1 1 17.5,10 A7.5,6.5 0 1 1 2.5,10 Z" };
        public static readonly string[] SelectAll = { null, "M7,7 H13 V13 H7 Z", null, DashedSquare };
        public static readonly string[] Crop = { "M6,2 V14 H18 M2,6 H14 V18" };
        public static readonly string[] Resize = { "M3,3 H17 V17 H3 Z M3,10.5 H9.5 V17 M11.5,8.5 L14.5,5.5 M11,5.5 H14.5 V9" };
        public static readonly string[] RotateLeft = { "M4.2,7.5 A6.6,6.6 0 1 1 3.6,12 M4,3 V7.6 H8.6" };
        public static readonly string[] RotateRight = { "M15.8,7.5 A6.6,6.6 0 1 0 16.4,12 M16,3 V7.6 H11.4" };
        public static readonly string[] FlipH = { "M12.5,5 L17.8,15 H12.5 Z", "M7.5,5 L2.2,15 H7.5 Z", "M10,2 V18" };
        public static readonly string[] FlipV = { "M5,12.5 L15,17.8 V12.5 Z", "M5,7.5 L15,2.2 V7.5 Z", "M2,10 H18" };
        public static readonly string[] Text = { "M4,6 V3.5 H16 V6 M10,3.5 V16.5 M7.3,16.5 H12.7" };
        public static readonly string[] Pencil = { "M3,17 L4,13 L13.8,3.2 L16.8,6.2 L7,16 Z M11.8,5.2 L14.8,8.2" };
        // Пара ластиков: рабочая половина залита, под ней стёртая полоса.
        public static readonly string[] SquareEraser = { "M9.6,2.6 L16.2,9.2 L9.6,15.8 L3,9.2 Z M4,18 H16.5", "M6.3,5.9 L12.9,12.5 L9.6,15.8 L3,9.2 Z" };
        public static readonly string[] RoundEraser = { "M3.4,9.2 A6.3,6.3 0 1 1 16,9.2 A6.3,6.3 0 1 1 3.4,9.2 Z M4,18 H16.5", "M5.25,4.75 L14.15,13.65 A6.3,6.3 0 0 1 5.25,4.75 Z" };
        public static readonly string[] Prev = { "M12.5,4 L6.5,10 L12.5,16" };
        public static readonly string[] Next = { "M7.5,4 L13.5,10 L7.5,16" };
        // Панель слоёв: свернуть вправо и развернуть обратно, стопка листов, склейка.
        public static readonly string[] Collapse = { "M5,4 L11,10 L5,16 M11,4 L17,10 L11,16" };
        public static readonly string[] Expand = { "M15,4 L9,10 L15,16 M9,4 L3,10 L9,16" };
        public static readonly string[] Layers = { "M10,3 L17.5,7 L10,11 L2.5,7 Z M2.5,10.5 L10,14.5 L17.5,10.5 M2.5,14 L10,18 L17.5,14" };
        public static readonly string[] Eye = { "M2,10 C4.5,5.5 7,4.5 10,4.5 C13,4.5 15.5,5.5 18,10 C15.5,14.5 13,15.5 10,15.5 C7,15.5 4.5,14.5 2,10 Z M7.6,10 A2.4,2.4 0 1 1 12.4,10 A2.4,2.4 0 1 1 7.6,10 Z" };
        public static readonly string[] EyeOff = { "M2,10 C4.5,5.5 7,4.5 10,4.5 C13,4.5 15.5,5.5 18,10 C15.5,14.5 13,15.5 10,15.5 C7,15.5 4.5,14.5 2,10 Z M7.6,10 A2.4,2.4 0 1 1 12.4,10 A2.4,2.4 0 1 1 7.6,10 Z M3.5,16.5 L16.5,3.5" };
        public static readonly string[] Trash = { "M3.5,5.5 H16.5 M8,5.5 V3.5 H12 V5.5 M5.2,5.5 L6.1,16.5 H13.9 L14.8,5.5 M8.4,8.5 V13.5 M11.6,8.5 V13.5" };
        public static readonly string[] Merge = { "M2.5,13 L10,17 L17.5,13", "M10,3 L17.5,7.5 L10,12 L2.5,7.5 Z" };
        public static readonly string[] Picker = { "M9.6,7.6 L12.4,10.4 L6.2,16.6 L3,17.2 L3.4,13.8 Z", "M8.2,6.2 L9.4,5 L11,6.6 L13.4,4.2 A1.9,1.9 0 0 1 16,6.8 L13.6,9.2 L15.2,10.8 L14,12 Z" };
        public static readonly string[] Line = { "M3.5,16.5 L16.5,3.5" };
        public static readonly string[] Arrow = { null, "M2.6,17 L11.2,7.6 L9.2,5.6 L17.5,2.5 L14.4,10.8 L12.4,8.8 L3,17.4 Z" };
        public static readonly string[] Rect = { "M3,4.5 H17 V15.5 H3 Z" };
        public static readonly string[] RoundRect = { "M6.5,4.5 H13.5 A3.5,3.5 0 0 1 17,8 V12 A3.5,3.5 0 0 1 13.5,15.5 H6.5 A3.5,3.5 0 0 1 3,12 V8 A3.5,3.5 0 0 1 6.5,4.5 Z" };
        public static readonly string[] Ellipse = { "M2.5,10 A7.5,6 0 1 1 17.5,10 A7.5,6 0 1 1 2.5,10 Z" };
        public static readonly string[] Undo = { "M4,8 H12 A4.2,4.2 0 0 1 12,16.4 H7.5 M7.5,4.2 L3.6,8 L7.5,11.8" };
        public static readonly string[] Redo = { "M16,8 H8 A4.2,4.2 0 0 0 8,16.4 H12.5 M12.5,4.2 L16.4,8 L12.5,11.8" };
        public static readonly string[] AlignLeft = { "M3,5 H17 M3,10 H11 M3,15 H14" };
        public static readonly string[] AlignCenter = { "M3,5 H17 M6,10 H14 M4.5,15 H15.5" };
        public static readonly string[] AlignRight = { "M3,5 H17 M9,10 H17 M6,15 H17" };
        public static readonly string[] Minus = { "M5,10 H15" };
        public static readonly string[] Plus = { "M5,10 H15 M10,5 V15" };

        public static FrameworkElement Make(string[] icon, double size = 20)
        {
            var c = new Canvas { Width = 20, Height = 20 };
            for (int i = 0; i < icon.Length; i++)
            {
                if (icon[i] == null) continue;
                var p = new Path { Data = Geometry.Parse(icon[i]), StrokeLineJoin = PenLineJoin.Round, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round };
                var ink = new Binding("Foreground") { RelativeSource = new RelativeSource(RelativeSourceMode.FindAncestor, typeof(Control), 1) };
                p.SetBinding(i == 1 ? Shape.FillProperty : Shape.StrokeProperty, ink);
                p.StrokeThickness = 1.5;
                if (i == 2) { p.StrokeDashArray = new DoubleCollection { 2, 1.6 }; p.StrokeStartLineCap = p.StrokeEndLineCap = PenLineCap.Flat; }
                if (i == 3) { p.StrokeLineJoin = PenLineJoin.Miter; p.StrokeStartLineCap = p.StrokeEndLineCap = PenLineCap.Flat; }
                c.Children.Add(p);
            }
            return new Viewbox { Width = size, Height = size, Child = c };
        }
    }
}
