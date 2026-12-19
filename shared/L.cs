// Języki. W kodzie są polskie napisy, a tłumaczenia w jezyki.txt (wbudowany w program).
// Format pliku: polski napis, a pod nim po tabulatorze: angielski, niemiecki, hiszpański, francuski, portugalski.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;

namespace AgentXP
{
    public static class L
    {
        public static readonly string[] Codes = { "pl", "en", "de", "es", "fr", "pt" };
        public static readonly string[] Names = { "Polski", "English", "Deutsch", "Español", "Français", "Português" };
        static readonly string[] English = { "Polish", "English", "German", "Spanish", "French", "Portuguese" };

        static int lang;
        static Dictionary<string, string[]> table;

        public static int Current { get { return lang; } }
        /// Nazwa języka dla agenta.
        public static string EnglishName { get { return English[lang]; } }

        /// Pusty kod = język systemu, a gdy go nie znamy, angielski.
        public static void Init(string code)
        {
            if (string.IsNullOrEmpty(code)) code = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
            lang = Array.IndexOf(Codes, code);
            if (lang < 0) lang = 1;
        }

        public static string T(string pl)
        {
            if (lang == 0) return pl;
            if (table == null) table = Load();
            string[] t;
            return table.TryGetValue(pl, out t) && t[lang - 1] != null ? t[lang - 1] : pl;
        }

        public static string F(string pl, params object[] args) { return string.Format(T(pl), args); }

        public static Dictionary<string, string[]> Load()
        {
            Dictionary<string, string[]> r = new Dictionary<string, string[]>();
            string[] cur = null;
            int n = 0;
            using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream("jezyki.txt"))
            using (StreamReader f = new StreamReader(s, Encoding.UTF8))
            {
                string line;
                while ((line = f.ReadLine()) != null)
                {
                    if (line == "") continue;
                    string v = line.Replace("\\n", "\n");
                    if (line[0] != '\t') { r[v] = cur = new string[Codes.Length - 1]; n = 0; }
                    else if (cur != null && n < cur.Length) cur[n++] = v.Substring(1);
                }
            }
            return r;
        }
    }
}
