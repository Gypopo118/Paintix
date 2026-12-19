using System;

namespace Paintix.Core
{
    /// <summary>Подписи слоёв в панели «Слои».</summary>
    public static class Layers
    {
        public const string Background = "Фон";

        public static string Name(DocObject o)
        {
            switch (o)
            {
                case ImageObject m when m.Merged: return "Склеенные слои";
                case ImageObject m when m.Ink: return "Карандаш";
                case ImageObject _: return "Картинка";
                case TextObject t: return Quote(t.Text);
                case BoxObject b: return b.Kind == BoxKind.Ellipse ? "Овал" : b.Kind == BoxKind.RoundRect ? "Скруглённый прямоугольник" : "Прямоугольник";
                case LineObject l: return l.Arrow ? "Стрелка" : "Линия";
                default: return "Слой";
            }
        }

        /// <summary>Первая строка текста в кавычках, длинная обрезается.</summary>
        static string Quote(string text)
        {
            var s = (text ?? "").Trim();
            int nl = s.IndexOfAny(new[] { '\r', '\n' });
            bool cut = nl >= 0;
            if (cut) s = s.Substring(0, nl).TrimEnd();
            const int Max = 22;
            if (s.Length > Max) { s = s.Substring(0, Max).TrimEnd(); cut = true; }
            if (s.Length == 0) return "Текст";
            return "«" + s + (cut ? "…" : "") + "»";
        }

        /// <summary>Вторая строка подписи: размер в пикселях.</summary>
        public static string Size(DocObject o)
        {
            var b = o.Bounds.RoundOut();
            return b.IsEmpty ? "пусто" : $"{b.W:0} × {b.H:0}";
        }
    }
}
