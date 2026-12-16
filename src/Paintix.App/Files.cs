using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Paintix.Core;

namespace Paintix
{
    static class Files
    {
        public const string OpenFilter = "Изображения|*.png;*.jpg;*.jpeg;*.jpe;*.jfif;*.bmp;*.dib;*.gif;*.tif;*.tiff;*.ico;*.webp;*.heic;*.heif;*.avif|Все файлы|*.*";
        public const string SaveFilter = "PNG|*.png|JPEG|*.jpg;*.jpeg|BMP|*.bmp";
        const long MaxPixels = 150000000;

        public static bool CanSaveAs(string path) => new[] { ".png", ".jpg", ".jpeg", ".jpe", ".jfif", ".bmp", ".dib" }.Contains(Path.GetExtension(path).ToLowerInvariant());

        /// <summary>Почему файл не прочитался. WebP и HEIC читает Windows, и для них нужно её расширение.</summary>
        public static string WhyUnreadable(string path, Exception e)
        {
            if (!(e is NotSupportedException || e is FormatException)) return e.Message;
            string x = Path.GetExtension(path).ToLowerInvariant(), name = x == ".webp" ? "Расширения для изображений WebP" : x == ".heic" || x == ".heif" ? "Расширения для изображений HEIF" : null;
            return name == null ? "Этот формат не поддерживается или файл повреждён."
                : $"Файл повреждён, или в Windows нет бесплатного дополнения «{name}». Его можно установить из Microsoft Store.";
        }

        public static Raster Load(string path, out double dpi)
        {
            using (var s = new MemoryStream(File.ReadAllBytes(path)))
                try { return Load(s, out dpi); }
                // Так Windows сообщает, например, об оборванном WebP.
                catch (Exception e) when (e is COMException || e is OverflowException) { throw new NotSupportedException(e.Message, e); }
        }

        public static Raster Load(Stream s, out double dpi)
        {
            BitmapDecoder d; long start = s.Position;
            try { d = BitmapDecoder.Create(s, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad); }
            catch (Exception e) when (!(e is OutOfMemoryException))
            { s.Position = start; d = BitmapDecoder.Create(s, BitmapCreateOptions.PreservePixelFormat | BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.OnLoad); }
            BitmapFrame f = d.Frames[0];
            if (d is IconBitmapDecoder) f = d.Frames.OrderByDescending(x => x.PixelWidth * 1000 + x.Format.BitsPerPixel).First();
            CheckSize(f.PixelWidth, f.PixelHeight);
            dpi = f.DpiX > 1 ? f.DpiX : 96;
            return Orient(Painter.ToRaster(f), Orientation(f));
        }

        static void CheckSize(int w, int h)
        {
            if (w > Raster.MaxSide || h > Raster.MaxSide || (long)w * h > MaxPixels)
                throw new InvalidOperationException($"Картинка слишком большая: {w} × {h}. Предел — {Raster.MaxSide} пикселей по стороне и 150 мегапикселей всего.");
        }

        static int Orientation(BitmapFrame f)
        {
            try { var v = (f.Metadata as BitmapMetadata)?.GetQuery("System.Photo.Orientation"); return v == null ? 1 : Convert.ToInt32(v); }
            catch (Exception) { return 1; }   // у многих форматов таких данных просто нет
        }

        static Raster Orient(Raster r, int o)
        {
            switch (o)
            {
                case 2: return r.Flip(true);
                case 3: return r.Rotate(2);
                case 4: return r.Flip(false);
                case 5: return r.Rotate(1).Flip(true);
                case 6: return r.Rotate(1);
                case 7: return r.Rotate(3).Flip(true);
                case 8: return r.Rotate(3);
                default: return r;
            }
        }

        public static void Save(Painter painter, DocState s, string path, double dpi)
        {
            string ext = Path.GetExtension(path).ToLowerInvariant();
            bool alpha = s.Transparent && ext == ".png";
            if (!alpha) s = s with { Transparent = false };
            var r = painter.Flatten(s, s.Canvas);
            BitmapSource b = new FormatConvertedBitmap(Painter.ToBitmap(r, dpi), alpha ? PixelFormats.Bgra32 : PixelFormats.Bgr24, null, 0);
            BitmapEncoder e = ext == ".png" ? new PngBitmapEncoder() : ext == ".bmp" || ext == ".dib" ? (BitmapEncoder)new BmpBitmapEncoder() : new JpegBitmapEncoder { QualityLevel = 95 };
            e.Frames.Add(BitmapFrame.Create(b));
            // Сначала пишем рядом, потом заменяем: сбой не испортит старый файл.
            string tmp = path + ".paintix-tmp";
            try
            {
                using (var f = File.Create(tmp)) e.Save(f);
                if (File.Exists(path)) File.Replace(tmp, path, null); else File.Move(tmp, path);
            }
            finally { if (File.Exists(tmp)) File.Delete(tmp); }
        }
    }

    static class ClipStore
    {
        const string Token = "Paintix.Object";
        static string lastToken; static DocObject lastObject;

        static T Retry<T>(Func<T> f)
        {
            // Буфер обмена может быть на мгновение занят другой программой.
            for (int i = 0; ; i++)
                try { return f(); }
                catch (COMException) when (i < 8) { Thread.Sleep(40); }
        }

        public static void Copy(Raster r, DocObject o)
        {
            var data = new DataObject();
            var b = Painter.ToBitmap(r);
            var png = new MemoryStream(); var e = new PngBitmapEncoder(); e.Frames.Add(BitmapFrame.Create(b)); e.Save(png);
            data.SetData("PNG", png, false);
            var flat = new DrawingVisual();
            using (var dc = flat.RenderOpen()) { var all = new Rect(0, 0, r.Width, r.Height); dc.DrawRectangle(Brushes.White, null, all); dc.DrawImage(b, all); }
            var t = new RenderTargetBitmap(r.Width, r.Height, 96, 96, PixelFormats.Pbgra32); t.Render(flat);
            data.SetImage(new FormatConvertedBitmap(t, PixelFormats.Bgr24, null, 0));
            if (o is TextObject text) data.SetText(text.Text);
            lastToken = o == null ? null : Guid.NewGuid().ToString(); lastObject = o;
            if (o != null) data.SetData(Token, lastToken);
            Retry(() => { Clipboard.SetDataObject(data, true); return 0; });
        }

        public static bool CanPaste()
        {
            try { return Clipboard.ContainsImage() || Clipboard.ContainsText() || Clipboard.ContainsFileDropList() || Clipboard.ContainsData("PNG"); }
            catch (COMException) { return true; }
        }

        public static void Paste(Editor ed)
        {
            var d = Retry(() => Clipboard.GetDataObject());
            if (d == null) return;
            if (lastObject != null && d.GetDataPresent(Token) && d.GetData(Token) as string == lastToken)
            {
                var o = lastObject; var b = o.Bounds;
                if (ed.State.Objects.Any(x => x.Bounds.X == b.X && x.Bounds.Y == b.Y)) o = o.Offset(16, 16);
                lastObject = o; ed.PasteObject(o); return;
            }
            if (d.GetDataPresent("PNG", false) && d.GetData("PNG", false) is Stream png && png.Length > 0)
            {
                png.Position = 0; ed.PasteImage(Files.Load(png, out _)); return;
            }
            if (d.GetDataPresent(DataFormats.FileDrop) && d.GetData(DataFormats.FileDrop) is string[] files && files.Length > 0 && !d.GetDataPresent(DataFormats.Text))
            { ed.PasteImage(Files.Load(files[0], out _)); return; }
            if (Clipboard.ContainsImage())
            {
                var img = Retry(() => Clipboard.GetImage());
                // Снимки экрана приходят с мусором вместо прозрачности, поэтому её отбрасываем.
                if (img != null) { ed.PasteImage(Painter.ToRaster(new FormatConvertedBitmap(img, PixelFormats.Bgr32, null, 0))); return; }
            }
            if (Clipboard.ContainsText()) { var t = Clipboard.GetText().Replace("\r\n", "\n").TrimEnd('\n'); if (t.Trim().Length > 0) ed.PasteText(t); }
        }
    }

    /// <summary>Настройки вида между запусками.</summary>
    static class Settings
    {
        static readonly string FilePath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Paintix", "settings.txt");
        static readonly Dictionary<string, string> map = Read();

        static Dictionary<string, string> Read()
        {
            var m = new Dictionary<string, string>();
            try { if (File.Exists(FilePath)) foreach (var l in File.ReadAllLines(FilePath)) { int i = l.IndexOf('='); if (i > 0) m[l.Substring(0, i)] = l.Substring(i + 1); } }
            catch (IOException) { } catch (UnauthorizedAccessException) { }
            return m;
        }
        public static bool Bool(string k, bool def) => map.TryGetValue(k, out var v) ? v == "1" : def;
        public static int Int(string k, int def) => map.TryGetValue(k, out var v) && int.TryParse(v, out var i) ? i : def;
        public static void Set(string k, bool v) => map[k] = v ? "1" : "0";
        public static void Set(string k, int v) => map[k] = v.ToString();
        public static void Save()
        {
            try { Directory.CreateDirectory(Path.GetDirectoryName(FilePath)); File.WriteAllLines(FilePath, map.Select(p => p.Key + "=" + p.Value)); }
            catch (IOException) { } catch (UnauthorizedAccessException) { }   // без настроек можно работать
        }
    }

    /// <summary>Окно открывается там же и в том же виде, в каком его закрыли.</summary>
    static class WindowMemory
    {
        [StructLayout(LayoutKind.Sequential)] struct Box { public int L, T, R, B; public Rc Rc => new Rc(L, T, R - L, B - T); }
        [StructLayout(LayoutKind.Sequential)] struct Spot { public int Size, Flags, Show, MinX, MinY, MaxX, MaxY; public Box Normal; }
        [StructLayout(LayoutKind.Sequential)] struct Monitor { public int Size; public Box All, Work; public int Flags; }
        [DllImport("user32.dll")] static extern bool GetWindowPlacement(IntPtr w, ref Spot p);
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr w, out Box b);
        [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr w, IntPtr after, int x, int y, int cx, int cy, uint flags);
        [DllImport("user32.dll")] static extern IntPtr MonitorFromRect(ref Box b, uint flags);
        [DllImport("user32.dll")] static extern bool GetMonitorInfo(IntPtr m, ref Monitor i);

        static IntPtr Handle(Window w) => new System.Windows.Interop.WindowInteropHelper(w).Handle;

        public static void Keep(Window w)
        {
            var p = new Spot { Size = Marshal.SizeOf(typeof(Spot)) }; var h = Handle(w);
            if (h == IntPtr.Zero || !GetWindowPlacement(h, ref p)) return;
            // У окна на половине экрана обычное место другое, поэтому берём то, что видно на самом деле.
            var b = p.Normal; if (w.WindowState == WindowState.Normal && GetWindowRect(h, out var now)) b = now;
            bool max = w.WindowState == WindowState.Maximized || w.WindowState == WindowState.Minimized && (p.Flags & 2) != 0;
            Settings.Set("winX", b.L); Settings.Set("winY", b.T); Settings.Set("winW", b.R - b.L); Settings.Set("winH", b.B - b.T); Settings.Set("winMax", max);
        }

        /// <summary>Вызывать до показа окна.</summary>
        public static void Restore(Window w)
        {
            int x = Settings.Int("winX", 0), y = Settings.Int("winY", 0), cx = Settings.Int("winW", 0), cy = Settings.Int("winH", 0);
            bool max = Settings.Bool("winMax", false); if (cx <= 0 || cy <= 0) return;
            w.SourceInitialized += (s, e) =>
            {
                var b = new Box { L = x, T = y, R = x + cx, B = y + cy }; var i = new Monitor { Size = Marshal.SizeOf(typeof(Monitor)) };
                var m = MonitorFromRect(ref b, 0);
                var at = m != IntPtr.Zero && GetMonitorInfo(m, ref i) ? Placement.Window(b.Rc, i.Work.Rc, 400, 300) : null;
                // Второй раз — на случай монитора с другим масштабом: после переезда Windows меняет размер окна сама.
                if (at is Rc r) for (int n = 0; n < 2; n++) SetWindowPos(Handle(w), IntPtr.Zero, (int)r.X, (int)r.Y, (int)r.W, (int)r.H, 0x0014);
                if (max) w.WindowState = WindowState.Maximized;
            };
        }
    }

    static class Native
    {
        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr w, int attr, ref int v, int size);
        /// <summary>Тёмный заголовок окна (Windows 11).</summary>
        public static void DarkTitle(Window w)
        {
            w.SourceInitialized += (s, e) =>
            {
                var h = new System.Windows.Interop.WindowInteropHelper(w).Handle;
                int on = 1, caption = 0x00312D2A, text = 0x00ECE9E7;    // BBGGRR
                DwmSetWindowAttribute(h, 20, ref on, 4); DwmSetWindowAttribute(h, 35, ref caption, 4); DwmSetWindowAttribute(h, 36, ref text, 4);
            };
        }
    }
}
