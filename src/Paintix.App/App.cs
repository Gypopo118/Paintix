using System;
using System.Windows;
using System.Windows.Media.Imaging;

namespace Paintix
{
    sealed class App : Application
    {
        [STAThread]
        static void Main(string[] args)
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
            var main = new MainWindow();
            app.MainWindow = main;
            main.Icon = BitmapFrame.Create(new Uri("pack://application:,,,/Paintix;component/paintix.ico"));
            if (args.Length > 0) main.Loaded += (s, e) => main.OpenFile(args[0]);
            app.Run(main);
        }
    }
}
