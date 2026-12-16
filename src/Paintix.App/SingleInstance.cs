using System;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace Paintix
{
    /// <summary>
    /// Одно окно на все запуски: следующий запуск передаёт свои файлы открытому окну и завершается.
    /// Не вышло передать — запуск открывает собственное окно. Разные версии друг другу файлы не передают.
    /// </summary>
    sealed class SingleInstance : IDisposable
    {
        [DllImport("user32.dll")] static extern bool AllowSetForegroundWindow(int process);
        readonly string name; Mutex mutex;

        public SingleInstance(string version)
        {
            using (var p = Process.GetCurrentProcess()) name = "Paintix-" + version + "-" + p.SessionId;
        }

        /// <summary>true — файлы принял другой экземпляр, этот можно завершать.</summary>
        public bool HandOver(string[] files)
        {
            bool first;
            try { mutex = new Mutex(false, @"Local\" + name, out first); }
            catch (UnauthorizedAccessException) { first = false; }        // открытое окно запущено от администратора
            if (first) return false;
            if (Send(files)) return true;
            mutex?.Dispose(); mutex = null; return false;
        }

        bool Send(string[] files)
        {
            try
            {
                using (var pipe = new NamedPipeClientStream(".", name, PipeDirection.InOut))
                {
                    pipe.Connect(5000);
                    AllowSetForegroundWindow(-1);                          // иначе окно только мигнёт на панели задач
                    var w = new BinaryWriter(pipe, Encoding.UTF8); w.Write(files.Length); foreach (var f in files) w.Write(f); w.Flush();
                    return pipe.ReadByte() == 1;
                }
            }
            catch (Exception e) when (e is IOException || e is TimeoutException || e is UnauthorizedAccessException) { return false; }
        }

        /// <summary>receive вызывается в фоновом потоке; false означает, что окно уже закрывается.</summary>
        public void Listen(Func<string[], bool> receive)
        {
            new Thread(() =>
            {
                while (true)
                    try
                    {
                        using (var pipe = new NamedPipeServerStream(name, PipeDirection.InOut, NamedPipeServerStream.MaxAllowedServerInstances))
                        {
                            pipe.WaitForConnection();
                            var r = new BinaryReader(pipe, Encoding.UTF8); var files = new string[Math.Min(r.ReadInt32(), 1000)];
                            for (int i = 0; i < files.Length; i++) files[i] = r.ReadString();
                            pipe.WriteByte((byte)(receive(files) ? 1 : 0)); pipe.WaitForPipeDrain();
                        }
                    }
                    catch (IOException) { Thread.Sleep(100); }             // отправитель пропал, ждём следующего
                    catch (UnauthorizedAccessException) { return; }        // имя занято чужим окном, работаем без приёма
            }) { IsBackground = true, Name = "Файлы от других запусков" }.Start();
        }

        public void Dispose() => mutex?.Dispose();
    }
}
