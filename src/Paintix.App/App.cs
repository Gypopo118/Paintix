using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Media.Imaging;

namespace Paintix
{
    sealed class App : Application
    {
        public static readonly string Version = typeof(App).Assembly.GetName().Version.ToString(3);
        public static string ExePath => typeof(App).Assembly.Location;

        [STAThread]
        static void Main(string[] args)
        {
            var files = args.Select(Full).ToArray();
            using (var single = new SingleInstance(Version)) if (!single.HandOver(files)) Run(files, single);
        }

        // Путь может быть относительным, а у открытого окна своя текущая папка.
        static string Full(string f) { try { return Path.GetFullPath(f); } catch (Exception e) when (e is ArgumentException || e is NotSupportedException || e is PathTooLongException) { return f; } }

        static void Run(string[] files, SingleInstance single)
        {
            var app = new App { ShutdownMode = ShutdownMode.OnMainWindowClose };
            app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/Paintix;component/Theme.xaml") });
            app.DispatcherUnhandledException += (s, e) =>
            {
                e.Handled = true;
                var w = app.MainWindow as MainWindow;
                string text = e.Exception is OutOfMemoryException ? "Не хватило памяти для этой операции." : e.Exception.Message;
                if (w != null && w.IsLoaded) Dialogs.Error(w, "Операция не выполнена", text + "\n\nДокумент открыт, его можно сохранить.");
                else { MessageBox.Show(e.Exception.ToString(), "Paintix"); app.Shutdown(1); }
            };
            var main = new MainWindow(files);
            app.MainWindow = main;
            main.Icon = BitmapFrame.Create(new Uri("pack://application:,,,/Paintix;component/paintix.ico"));
            single.Listen(main.Receive);
            app.Run(main);
        }
    }
}
