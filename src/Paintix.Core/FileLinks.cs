using System.Collections.Generic;
using System.Linq;

namespace Paintix.Core
{
    /// <summary>Что записать в HKCU\Software\Classes, чтобы Paintix появился в «Открыть с помощью». Здесь только список, запись — в окне.</summary>
    public static class FileLinks
    {
        public const string ProgId = "Paintix.Image", AppKey = @"Applications\Paintix.exe";
        public static readonly string[] Extensions = { ".png", ".jpg", ".jpeg", ".bmp", ".gif", ".webp" };

        /// <summary>Разделы, которые целиком принадлежат Paintix: при снятии связи удаляются полностью.</summary>
        public static readonly string[] OwnKeys = { AppKey, ProgId };

        public static string OpenWithKey(string ext) => ext + @"\OpenWithProgids";
        public static string Command(string exe) => "\"" + exe + "\" \"%1\"";

        /// <summary>Раздел, имя значения ("" — значение по умолчанию) и само значение.</summary>
        public static IEnumerable<(string Key, string Name, string Value)> Entries(string exe)
        {
            string icon = "\"" + exe + "\",0";
            yield return (AppKey, "FriendlyAppName", "Paintix");
            yield return (AppKey + @"\DefaultIcon", "", icon);
            yield return (AppKey + @"\shell\open\command", "", Command(exe));
            foreach (var x in Extensions) yield return (AppKey + @"\SupportedTypes", x, "");
            yield return (ProgId, "", "Изображение");
            yield return (ProgId + @"\DefaultIcon", "", icon);
            yield return (ProgId + @"\shell\open\command", "", Command(exe));
            // У самих расширений добавляется одно значение. Программа по умолчанию от этого не меняется.
            foreach (var x in Extensions) yield return (OpenWithKey(x), ProgId, "");
        }
    }
}
