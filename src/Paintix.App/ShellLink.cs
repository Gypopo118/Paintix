using System;
using System.Linq;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using Paintix.Core;

namespace Paintix
{
    /// <summary>Связь с картинками в Windows. Пишет только в раздел текущего пользователя, права администратора не нужны.</summary>
    static class ShellLink
    {
        public const string Classes = @"Software\Classes";
        [DllImport("shell32.dll")] static extern void SHChangeNotify(int e, uint flags, IntPtr a, IntPtr b);

        public static void Add(string exe, string root = Classes)
        {
            foreach (var e in FileLinks.Entries(exe))
                using (var k = Registry.CurrentUser.CreateSubKey(root + "\\" + e.Key)) k.SetValue(e.Name, e.Value);
            Tell(root);
        }

        public static void Remove(string root = Classes)
        {
            foreach (var own in FileLinks.OwnKeys) Registry.CurrentUser.DeleteSubKeyTree(root + "\\" + own, false);
            foreach (var x in FileLinks.Extensions)
            {
                string key = root + "\\" + FileLinks.OpenWithKey(x);
                using (var k = Registry.CurrentUser.OpenSubKey(key, true)) k?.DeleteValue(FileLinks.ProgId, false);
                DropEmpty(key); DropEmpty(root + "\\" + x);
            }
            Tell(root);
        }

        /// <summary>Путь к программе, записанный в связи, или null.</summary>
        public static string Current(string root = Classes)
        {
            using (var k = Registry.CurrentUser.OpenSubKey(root + "\\" + FileLinks.ProgId + @"\shell\open\command"))
                return (k?.GetValue("") as string)?.Split('"').ElementAtOrDefault(1);
        }

        // Чужие записи не трогаем: раздел удаляется, только если в нём ничего не осталось.
        static void DropEmpty(string key)
        {
            bool empty;
            using (var k = Registry.CurrentUser.OpenSubKey(key)) empty = k != null && k.ValueCount == 0 && k.SubKeyCount == 0;
            if (empty) Registry.CurrentUser.DeleteSubKey(key, false);
        }

        static void Tell(string root) { if (root == Classes) SHChangeNotify(0x08000000, 0, IntPtr.Zero, IntPtr.Zero); }   // чтобы Проводник увидел сразу
    }
}
