using System;

namespace Paintix.Core
{
    /// <summary>Куда поставить окно при запуске и какого размера сделать чистый лист. Всё в пикселях экрана.</summary>
    public static class Placement
    {
        const double Grab = 120, Title = 40;      // столько заголовка должно быть видно, чтобы окно можно было схватить мышью

        /// <summary>
        /// Сохранённое место окна с поправкой на монитор, где оно лежит (area — его рабочая область).
        /// null — окно там не видно, пусть встанет по центру.
        /// </summary>
        public static Rc? Window(Rc saved, Rc area, double minW, double minH)
        {
            if (saved.IsEmpty || area.IsEmpty) return null;
            // У окна Windows 11 есть невидимая рамка, поэтому прижатое к краю окно чуть больше своей половины экрана.
            double w = Math.Max(Math.Min(saved.W, area.W + 32), minW), h = Math.Max(Math.Min(saved.H, area.H + 32), minH);
            var seen = new Rc(saved.X, saved.Y, w, Title).Intersect(area);
            return seen.W < Grab || seen.H < Title / 2 ? (Rc?)null : new Rc(saved.X, saved.Y, w, h);
        }

        /// <summary>Лист, который при 100% почти заполняет видимую область и оставляет по краям тёмный зазор.</summary>
        public static Pt Sheet(double viewW, double viewH, double gap)
        {
            double w = Math.Floor(viewW - 2 * gap), h = Math.Floor(viewH - 2 * gap);
            return w < 100 || h < 100 ? new Pt(1280, 720) : new Pt(Math.Min(w, Raster.MaxSide), Math.Min(h, Raster.MaxSide));
        }
    }
}
