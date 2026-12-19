// Dziennik zmian agenta i cofanie ostatniej odpowiedzi.
// Cofane jest tylko to, czego nikt później nie ruszył. Skutków uruchomionych poleceń nie da się cofnąć.
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace AgentXP
{
    public class Change
    {
        public string Kind;             // "mkdir", "created", "changed", "moved", "deleted"
        public string Path;             // gdzie jest wynik zmiany
        public string Other = "";       // kopia poprzedniej wersji albo (przy "moved") poprzednie miejsce
        public string Stamp = "";       // stan zaraz po zmianie
    }

    public class Journal
    {
        public readonly List<Change> Changes = new List<Change>();
        public bool RanCommands;

        public void Add(string kind, string path, string other)
        {
            Change c = new Change();
            c.Kind = kind; c.Path = path; c.Other = other ?? "";
            if (kind == "created" || kind == "changed") c.Stamp = StampOf(path);
            lock (Changes) Changes.Add(c);
        }

        /// Rozmiar i czas zmiany; dla folderu łącznie ze wszystkim w środku.
        public static string StampOf(string path)
        {
            if (File.Exists(path))
            {
                FileInfo f = new FileInfo(path);
                return f.Length + "/" + f.LastWriteTimeUtc.Ticks;
            }
            if (!Directory.Exists(path)) return "brak";
            long n = 0, size = 0, last = 0;
            foreach (string s in Directory.GetFiles(path, "*", SearchOption.AllDirectories))
            {
                FileInfo f = new FileInfo(s);
                n++; size += f.Length; last = Math.Max(last, f.LastWriteTimeUtc.Ticks);
            }
            return n + "/" + size + "/" + last;
        }

        public string Describe(int max)
        {
            StringBuilder sb = new StringBuilder();
            int n = 0;
            lock (Changes)
                for (int i = Changes.Count - 1; i >= 0; i--)
                {
                    Change c = Changes[i];
                    if (++n > max) { sb.Append("...\n"); break; }
                    sb.Append("- ").Append(
                        c.Kind == "mkdir" ? L.F("usunąć pusty folder {0}", c.Path)
                        : c.Kind == "created" ? L.F("usunąć utworzone {0}", c.Path)
                        : c.Kind == "moved" ? L.F("przenieść z powrotem {0}", c.Other)
                        : L.F("przywrócić {0}", c.Path)).Append('\n');
                }
            return sb.ToString();
        }
    }

    public partial class FileOps
    {
        const long MaxBackup = 50L * 1024 * 1024;
        readonly Dictionary<string, List<Journal>> history = new Dictionary<string, List<Journal>>(); // wątek -> odpowiedzi po kolei

        void Remember(string thread, Journal j)
        {
            lock (history)
            {
                List<Journal> l;
                if (!history.TryGetValue(thread, out l)) history[thread] = l = new List<Journal>();
                l.RemoveAll(delegate(Journal x) { return x.Changes.Count == 0; });
                l.Add(j);
                if (l.Count > 20) l.RemoveAt(0);
            }
        }

        /// Ostatnia odpowiedź, która coś zmieniła, albo null.
        public Journal LastChanges(string thread)
        {
            lock (history)
            {
                List<Journal> l;
                if (history.TryGetValue(thread, out l))
                    for (int i = l.Count - 1; i >= 0; i--) if (l[i].Changes.Count > 0) return l[i];
                return null;
            }
        }

        /// Tworzy brakujące foldery i zapisuje każdy z nich w dzienniku.
        void MakeDirs(string dir)
        {
            List<string> missing = new List<string>();
            for (string d = dir; d != null && !Directory.Exists(d); d = Path.GetDirectoryName(d)) missing.Add(d);
            Directory.CreateDirectory(dir);
            for (int i = missing.Count - 1; i >= 0; i--) turn.Journal.Add("mkdir", missing[i], "");
        }

        static string BackupPath(string p)
        {
            string dir = Path.Combine(Path.Combine(Ini.Dir, "kopie"), DateTime.Now.ToString("yyyy-MM-dd"));
            Directory.CreateDirectory(dir);
            string name = Path.Combine(dir, DateTime.Now.ToString("HHmmss-fff") + " ");
            while (File.Exists(name + Path.GetFileName(p)) || Directory.Exists(name + Path.GetFileName(p))) name += "_";
            return name + Path.GetFileName(p);
        }

        /// Kopia pliku lub folderu przed zmianą. "" = za duże na kopię.
        string Backup(string p)
        {
            long size = 0;
            if (File.Exists(p)) size = new FileInfo(p).Length;
            else if (!Walk(p, delegate(FileInfo f) { size += f.Length; return size <= MaxBackup; })) return "";
            if (size > MaxBackup) return "";
            string b = BackupPath(p);
            if (File.Exists(p)) File.Copy(p, b); else CopyDir(p, b);
            return b;
        }

        /// Cofa od końca. Zwraca opis dla użytkownika i agenta.
        public string Undo(string thread, Journal j)
        {
            lock (history)
            {
                List<Journal> l;
                if (!history.TryGetValue(thread, out l) || !l.Remove(j)) return "";
            }
            turn = new Turn(thread); // poza odpowiedzią agenta, więc nic tego nie przerwie
            StringBuilder sb = new StringBuilder();
            for (int i = j.Changes.Count - 1; i >= 0; i--)
            {
                Change c = j.Changes[i];
                string line;
                try { line = UndoOne(c); }
                catch (Exception e) { line = L.F("Nie udało się cofnąć: {0} ({1})", c.Path, e.Message); }
                if (line != "") sb.Append("  ").Append(line).Append('\n');
            }
            return sb.ToString();
        }

        string UndoOne(Change c)
        {
            string p = Resolve(c.Path, true); // folder mógł w międzyczasie przestać być udostępniony
            switch (c.Kind)
            {
                case "mkdir":
                    if (!Directory.Exists(p) || Directory.GetFileSystemEntries(p).Length > 0) return "";
                    Directory.Delete(p);
                    return L.F("Usunięto pusty folder: {0}", p);
                case "created":
                    if (!File.Exists(p) && !Directory.Exists(p)) return "";
                    if (Journal.StampOf(p) != c.Stamp) return L.F("Pominięto, bo zmieniło się później: {0}", p);
                    Recycle(p);
                    return L.F("Usunięto do Kosza: {0}", p);
                case "changed":
                    if (c.Other == "") return L.F("Nie ma kopii, bo plik był za duży: {0}", p);
                    if (Journal.StampOf(p) != c.Stamp) return L.F("Pominięto, bo zmieniło się później: {0}", p);
                    File.Copy(c.Other, p, true); // zachowuje czas zmiany, więc wcześniejsze wpisy dalej pasują
                    return L.F("Przywrócono: {0}", p);
                case "moved":
                    string back = Resolve(c.Other, true);
                    bool dir = Directory.Exists(p);
                    if (!dir && !File.Exists(p) || File.Exists(back) || Directory.Exists(back) && !string.Equals(p, back, StringComparison.OrdinalIgnoreCase))
                        return L.F("Pominięto, bo zmieniło się później: {0}", p);
                    if (dir) Directory.Move(p, back); else File.Move(p, back);
                    return L.F("Przeniesiono z powrotem: {0}", back);
                case "deleted":
                    if (c.Other == "") return L.F("Za duże na kopię, poszukaj w Koszu: {0}", p);
                    if (File.Exists(p) || Directory.Exists(p)) return L.F("Pominięto, bo zmieniło się później: {0}", p);
                    Directory.CreateDirectory(Path.GetDirectoryName(p));
                    if (Directory.Exists(c.Other)) CopyDir(c.Other, p); else File.Copy(c.Other, p);
                    return L.F("Przywrócono: {0}", p);
            }
            return "";
        }
    }
}
