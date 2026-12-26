// UI texts. English is written directly in the code: L.T("Save").
// To add a language: copy Lang.de.cs, translate the right-hand texts, rename the table,
// and add the language's code, name and table to the three lists below.

using System;
using System.Collections.Generic;
using System.Globalization;

namespace VrcResizer
{
    static partial class L
    {
        public static readonly string[] Codes = { "en", "de", "es", "it", "ja" };
        public static readonly string[] Names = { "English", "Deutsch", "Español", "Italiano", "日本語" };
        internal static readonly Dictionary<string, string>[] Tables; // same order, null = English

        // Active language
        public static string Code { get; private set; }
        static Dictionary<string, string> table;

        static L()
        {
            // Not a field initializer: their order across the Lang.*.cs files is undefined
            Tables = new[] { null, German, Spanish, Italian, Japanese };
            Set("auto");
        }

        public static bool IsKnown(string code) { return Array.IndexOf(Codes, code.ToLowerInvariant()) >= 0; }

        // "auto" follows the Windows language; languages without a translation get English
        public static void Set(string code)
        {
            if (!IsKnown(code)) code = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
            Code = IsKnown(code) ? code.ToLowerInvariant() : "en";
            table = Tables[Array.IndexOf(Codes, Code)];
        }

        // Segoe UI has no Japanese characters; the substitute Windows picks may show Chinese forms
        public static string FontName { get { return Code == "ja" ? "Yu Gothic UI" : "Segoe UI"; } }

        // Text in the active language; {0}, {1} ... are replaced by args
        public static string T(string english, params object[] args)
        {
            string text;
            if (table == null || !table.TryGetValue(english, out text)) text = english;
            return args.Length == 0 ? text : string.Format(text, args);
        }
    }
}
