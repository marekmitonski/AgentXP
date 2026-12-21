// Operacje, które agent może wykonać na starym komputerze.
// Każda ścieżka jest sprawdzana TUTAJ, po stronie klienta: serwer nie może ominąć listy folderów.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace AgentXP
{
    public class Share
    {
        public string Path;
        public bool Write;
        public Share(string p, bool w) { Path = p; Write = w; }
    }

    public delegate bool ApproveHandler(Turn turn, string kind, string text);

    /// Operacje jednego wątku rozmowy do końca bieżącej odpowiedzi. "Stop" w jednym wątku nie rusza pozostałych.
    public class Turn
    {
        public readonly string Thread;
        public volatile bool Cancelled, WritesAllowed, ScreenAllowed, ControlAllowed;
        internal readonly List<Process> Running = new List<Process>();
        internal readonly Journal Journal = new Journal(); // do cofania
        internal readonly Dictionary<string, string> Uploads = new Dictionary<string, string>();
        public Turn(string thread) { Thread = thread; }
    }

    public delegate Msg ScreenHandler();
    public delegate Msg SteerHandler(string thread, Msg q);

    public class OpError : Exception { public OpError(string m) : base(m) { } }

    public partial class FileOps
    {
        public const int AskAll = 0, AskDangerous = 1, AskNever = 2;

        public ApproveHandler Approve;          // pokazuje okno z pytaniem
        public ScreenHandler TakeScreen;        // zrzut dla agenta
        public SteerHandler Steer;              // mysz i klawiatura, zwraca zrzut po ruchu
        public volatile int Mode = AskDangerous;

        List<Share> shares = new List<Share>();
        readonly object sync = new object();
        readonly Dictionary<string, Turn> turns = new Dictionary<string, Turn>();
        [ThreadStatic] static Turn turn;        // do której odpowiedzi należy operacja z tego wątku systemowego

        [DllImport("kernel32.dll", CharSet = CharSet.Auto)]
        static extern int GetLongPathName(string s, StringBuilder l, int n);
        [DllImport("kernel32.dll")]
        static extern int GetOEMCP();
        [DllImport("kernel32.dll")]
        static extern int GetACP();

        public static int Ansi { get { return GetACP(); } }
        public static int Oem { get { return GetOEMCP(); } }

        public List<Share> Shares
        {
            get { lock (sync) return new List<Share>(shares); }
            set { lock (sync) shares = new List<Share>(value); }
        }

        /// Kończy odpowiedź w danym wątku rozmowy: przerywa polecenia, sprząta niedokończone pliki i cofa zgodę na zapisy.
        public void EndTurn(string thread)
        {
            Turn t;
            lock (turns)
            {
                if (!turns.TryGetValue(thread, out t)) return;
                turns.Remove(thread);
                t.Cancelled = true;
            }
            Remember(thread, t.Journal);
            List<Process> l;
            lock (t.Running) l = new List<Process>(t.Running);
            foreach (Process p in l) OldWindows.KillTree(p);
            lock (t.Uploads)
            {
                foreach (string f in t.Uploads.Values) try { File.Delete(f); } catch { }
                t.Uploads.Clear();
            }
        }

        public void CancelAll()
        {
            List<string> l;
            lock (turns) l = new List<string>(turns.Keys);
            foreach (string t in l) EndTurn(t);
        }

        public Msg Execute(Msg q)
        {
            string id = q.Str("thread");
            lock (turns) if (!turns.TryGetValue(id, out turn)) turns[id] = turn = new Turn(id);
            Msg r = new Msg("res").Set("id", q.Str("id"));
            try
            {
                Dispatch(q, r);
                r.Set("ok", 1);
            }
            catch (Exception e)
            {
                r.Set("ok", 0).Set("error", e.Message);
            }
            return r;
        }

        void Dispatch(Msg q, Msg r)
        {
            switch (q.Str("op"))
            {
                case "list": List(q, r); break;
                case "tree": Tree(q, r); break;
                case "read": Read(q, r); break;
                case "put": Put(q, r); break;
                case "mkdir": { string p = Resolve(q.Str("path"), true); AskWrite(L.T("Utworzyć folder?") + "\r\n\r\n" + p); MakeDirs(p); break; }
                case "delete": Delete(q); break;
                case "move": MoveOrCopy(q, true); break;
                case "copy": MoveOrCopy(q, false); break;
                case "find": Find(q, r); break;
                case "run": Run(q, r); break;
                case "screen":
                    if (TakeScreen == null) throw new OpError("Zrzut ekranu jest niedostępny.");
                    if (Mode != AskNever && !turn.ScreenAllowed && !turn.ControlAllowed)
                        Ask("screen", L.T("Pokazać agentowi zrzut ekranu?") + "\r\n\r\n" + L.T("Do Claude trafi wszystko, co jest teraz na ekranie, także spoza udostępnionych folderów."));
                    Shot(TakeScreen(), r);
                    break;
                case "input":
                    if (Steer == null) throw new OpError("Sterowanie jest niedostępne.");
                    if (Mode != AskNever && !turn.ControlAllowed)
                        Ask("control", L.T("Pozwolić agentowi sterować myszą i klawiaturą tego komputera do końca tej odpowiedzi?") + "\r\n\r\n"
                            + L.T("Agent może wtedy zrobić to samo co Ty, także poza udostępnionymi folderami. Na górze ekranu będzie czerwony pasek z przyciskiem do zatrzymania."));
                    turn.ControlAllowed = true;
                    CheckCancelled();
                    Msg shot = Steer(turn.Thread, q);
                    if (shot != null) Shot(shot, r);
                    break;
                default: throw new OpError("Nieznana operacja: " + q.Str("op"));
            }
        }

        static void Shot(Msg from, Msg to)
        {
            to.Set("data", from.Bytes("data")).Set("sx", from.Num("sx")).Set("sy", from.Num("sy")).Set("sw", from.Num("sw")).Set("sh", from.Num("sh"));
        }

        // ---------- zgody ----------

        void Ask(string kind, string text)
        {
            CheckCancelled();
            if (Approve == null || !Approve(turn, kind, text))
                throw new OpError("Użytkownik nie wyraził zgody na tę operację. Nie próbuj jej wykonać inną drogą.");
            CheckCancelled();
        }

        void CheckCancelled() { if (turn.Cancelled) throw new OpError("Przerwano przez użytkownika."); }

        void AskWrite(string text)
        {
            CheckCancelled();
            if (Mode == AskAll && !turn.WritesAllowed) Ask("write", text);
        }

        // ---------- ścieżki ----------

        static string Slash(string p) { return p.EndsWith("\\") ? p : p + "\\"; }

        static bool Inside(string path, string root)
        {
            return Slash(path).StartsWith(Slash(root), StringComparison.OrdinalIgnoreCase);
        }

        /// Pełna ścieżka z rozwiniętymi nazwami krótkimi (PROGRA~1), także gdy końcówka jeszcze nie istnieje.
        public static string Canonical(string path)
        {
            string full = Path.GetFullPath(path);
            if (full.Length > 3) full = full.TrimEnd('\\');
            string head = full, tail = "";
            while (!File.Exists(head) && !Directory.Exists(head))
            {
                string up = Path.GetDirectoryName(head);
                if (string.IsNullOrEmpty(up)) return full;
                tail = "\\" + Path.GetFileName(head) + tail;
                head = up;
            }
            StringBuilder sb = new StringBuilder(1024);
            int n = GetLongPathName(head, sb, sb.Capacity);
            if (n > 0 && n < sb.Capacity) head = sb.ToString();
            return tail == "" ? head : head.TrimEnd('\\') + tail;
        }

        string Resolve(string path, bool write)
        {
            if (string.IsNullOrEmpty(path)) throw new OpError("Nie podano ścieżki.");
            path = path.Replace('/', '\\');
            if (path.StartsWith("\\\\?\\") || path.StartsWith("\\\\.\\") || !Path.IsPathRooted(path)
                || path.IndexOf(':', Math.Min(2, path.Length)) >= 0)
                throw new OpError("Podaj pełną ścieżkę, np. C:\\Dane\\plik.txt");
            string full = Canonical(path);
            if (Inside(full, Canonical(Ini.Dir))) throw new OpError("Folder ustawień AgentXP jest niedostępny.");

            Share best = null;
            foreach (Share s in Shares)
                if (Inside(full, s.Path) && (best == null || s.Path.Length > best.Path.Length)) best = s;
            if (best == null) throw new OpError("Ten folder nie jest udostępniony agentowi: " + full);
            if (write && !best.Write) throw new OpError("Folder jest udostępniony tylko do odczytu: " + best.Path);

            // Dowiązania mogłyby wyprowadzić poza udostępniony folder.
            for (string p = full; p != null && p.Length > best.Path.Length; p = Path.GetDirectoryName(p))
                if ((File.Exists(p) || Directory.Exists(p)) && (File.GetAttributes(p) & FileAttributes.ReparsePoint) != 0)
                    throw new OpError("Ścieżka prowadzi przez dowiązanie (link), co jest zablokowane: " + p);
            return full;
        }

        bool IsShareRoot(string full)
        {
            foreach (Share s in Shares) if (Inside(s.Path, full)) return true;
            return false;
        }

        // ---------- odczyt ----------

        static string Stamp(DateTime d) { return d.ToString("yyyy-MM-dd HH:mm"); }

        void List(Msg q, Msg r)
        {
            string p = Resolve(q.Str("path"), false);
            if (!Directory.Exists(p)) throw new OpError("Nie ma takiego folderu: " + p);
            StringBuilder sb = new StringBuilder();
            int n = 0;
            foreach (FileSystemInfo i in new DirectoryInfo(p).GetFileSystemInfos())
            {
                if (++n > 2000) { sb.Append("... (pokazano pierwsze 2000 pozycji)\n"); break; }
                FileInfo fi = i as FileInfo;
                sb.Append(Stamp(i.LastWriteTime)).Append('\t')
                  .Append(fi == null ? "<DIR>" : fi.Length.ToString()).Append('\t').Append(i.Name).Append('\n');
            }
            r.Set("text", sb.Length == 0 ? "(folder jest pusty)" : sb.ToString());
        }

        /// Płaska lista plików: ścieżka względna\n... Dla pojedynczego pliku pole "file"=1.
        void Tree(Msg q, Msg r)
        {
            string root = Resolve(q.Str("path"), false);
            if (File.Exists(root)) { r.Set("file", 1); return; }
            if (!Directory.Exists(root)) throw new OpError("Nie ma takiego pliku ani folderu: " + root);
            StringBuilder sb = new StringBuilder();
            int n = 0;
            Walk(root, delegate(FileInfo f)
            {
                if (++n > 5000) throw new OpError("Folder ma ponad 5000 plików. Skopiuj mniejszą część.");
                sb.Append(f.FullName.Substring(Slash(root).Length)).Append('\n');
                return true;
            });
            r.Set("text", sb.ToString());
        }

        void Read(Msg q, Msg r)
        {
            string p = Resolve(q.Str("path"), false);
            if (Directory.Exists(p)) throw new OpError("To jest folder, nie plik: " + p);
            if (!File.Exists(p)) throw new OpError("Nie ma takiego pliku: " + p);
            using (FileStream f = new FileStream(p, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                long off = q.Num("offset");
                r.Set("size", f.Length);
                int want = (int)Math.Max(0, Math.Min(Proto.Chunk, f.Length - off));
                f.Position = off;
                r.Set("data", Proto.ReadExact(f, want));
            }
        }

        delegate bool FileVisitor(FileInfo f); // false = przerwij

        bool Walk(string dir, FileVisitor visit)
        {
            CheckCancelled();
            FileSystemInfo[] items;
            try { items = new DirectoryInfo(dir).GetFileSystemInfos(); }
            catch (UnauthorizedAccessException) { return true; }
            catch (IOException) { return true; }
            foreach (FileSystemInfo i in items)
            {
                if ((i.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                FileInfo f = i as FileInfo;
                if (f != null) { if (!visit(f)) return false; }
                else
                {
                    string full;
                    try { full = i.FullName; } catch (PathTooLongException) { continue; }
                    if (Inside(full, Canonical(Ini.Dir))) continue;
                    if (!Walk(full, visit)) return false;
                }
            }
            return true;
        }

        static bool Wild(string name, string pat)
        {
            int n = 0, p = 0, star = -1, mark = 0;
            while (n < name.Length)
            {
                if (p < pat.Length && pat[p] == '*') { star = p++; mark = n; }
                else if (p < pat.Length && (pat[p] == '?' || char.ToUpperInvariant(pat[p]) == char.ToUpperInvariant(name[n]))) { n++; p++; }
                else if (star >= 0) { p = star + 1; n = ++mark; }
                else return false;
            }
            while (p < pat.Length && pat[p] == '*') p++;
            return p == pat.Length;
        }

        void Find(Msg q, Msg r)
        {
            string root = Resolve(q.Str("path"), false);
            if (!Directory.Exists(root)) throw new OpError("Nie ma takiego folderu: " + root);
            string pat = q.Str("name"), text = q.Str("text");
            if (pat == "") pat = "*";
            StringBuilder sb = new StringBuilder();
            int hits = 0, skipped = 0;
            bool complete = Walk(root, delegate(FileInfo f)
            {
                if (!Wild(f.Name, pat)) return true;
                if (text == "")
                {
                    sb.Append(Stamp(f.LastWriteTime)).Append('\t').Append(f.Length).Append('\t').Append(f.FullName).Append('\n');
                    return ++hits < 500;
                }
                if (f.Length > 5 * 1024 * 1024) { skipped++; return true; }
                byte[] b;
                try
                {
                    using (FileStream s = new FileStream(f.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                        b = Proto.ReadExact(s, (int)s.Length);
                }
                catch (IOException) { skipped++; return true; }
                catch (UnauthorizedAccessException) { skipped++; return true; }
                if (TextCodec.LooksBinary(b)) { skipped++; return true; }
                string all = TextCodec.Decode(b, TextCodec.Detect(b, Ansi));
                if (all.IndexOf(text, StringComparison.OrdinalIgnoreCase) < 0) return true;
                string[] lines = all.Split('\n');
                for (int i = 0; i < lines.Length; i++)
                {
                    if (lines[i].IndexOf(text, StringComparison.OrdinalIgnoreCase) < 0) continue;
                    string l = lines[i].Trim();
                    sb.Append(f.FullName).Append(':').Append(i + 1).Append(": ").Append(l.Length > 300 ? l.Substring(0, 300) + "..." : l).Append('\n');
                    if (++hits >= 300) return false;
                }
                return true;
            });
            if (hits == 0) sb.Append("Nic nie znaleziono.\n");
            if (!complete) sb.Append("... (za dużo wyników, zawęź wyszukiwanie)\n");
            if (skipped > 0) sb.Append("Pominięto plików (binarne, zajęte lub ponad 5 MB): ").Append(skipped).Append('\n');
            r.Set("text", sb.ToString());
        }

        // ---------- zmiany ----------

        /// Zapis porcjami do pliku tymczasowego; oryginał jest podmieniany dopiero na końcu.
        void Put(Msg q, Msg r)
        {
            string p = Resolve(q.Str("path"), true);
            string id = q.Str("upload"), tmp;
            if (q.Num("first") == 1)
            {
                if (Directory.Exists(p)) throw new OpError("Pod tą ścieżką jest folder: " + p);
                AskWrite((File.Exists(p) ? L.T("Zmienić istniejący plik?") : L.T("Utworzyć nowy plik?")) + "\r\n\r\n" + p
                    + (q.Str("note") == "" ? "" : "\r\n\r\n" + q.Str("note")));
                MakeDirs(Path.GetDirectoryName(p));
                tmp = p + "." + Guid.NewGuid().ToString("N").Substring(0, 8) + ".axp~";
                lock (turn.Uploads) turn.Uploads[id] = tmp;
            }
            else lock (turn.Uploads) if (!turn.Uploads.TryGetValue(id, out tmp)) throw new OpError("Przerwane przesyłanie pliku.");

            try
            {
                CheckCancelled();
                using (FileStream f = new FileStream(tmp, FileMode.Append, FileAccess.Write))
                {
                    byte[] d = q.Bytes("data");
                    f.Write(d, 0, d.Length);
                }
                if (q.Num("last") != 1) return;
                if (File.Exists(p))
                {
                    if ((File.GetAttributes(p) & FileAttributes.ReadOnly) != 0)
                        throw new OpError("Plik ma atrybut 'tylko do odczytu': " + p);
                    string copy = Backup(p);
                    OldWindows.ReplaceFile(tmp, p);
                    turn.Journal.Add("changed", p, copy);
                }
                else { File.Move(tmp, p); turn.Journal.Add("created", p, ""); }
                lock (turn.Uploads) turn.Uploads.Remove(id);
            }
            catch
            {
                lock (turn.Uploads) turn.Uploads.Remove(id);
                try { File.Delete(tmp); } catch { }
                throw;
            }
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
        struct SHFILEOPSTRUCT
        {
            public IntPtr hwnd;
            public uint wFunc;
            public IntPtr pFrom;
            public IntPtr pTo;
            public ushort fFlags;
            public int fAnyOperationsAborted;
            public IntPtr hNameMappings;
            public IntPtr lpszProgressTitle;
        }
        // W 32 bitach shellapi.h pakuje tę strukturę co 1 bajt, w 64 bitach nie.
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto, Pack = 1)]
        struct SHFILEOPSTRUCT32
        {
            public IntPtr hwnd;
            public uint wFunc;
            public IntPtr pFrom;
            public IntPtr pTo;
            public ushort fFlags;
            public int fAnyOperationsAborted;
            public IntPtr hNameMappings;
            public IntPtr lpszProgressTitle;
        }
        [DllImport("shell32.dll", CharSet = CharSet.Auto, EntryPoint = "SHFileOperation")]
        static extern int SHFileOperation64(ref SHFILEOPSTRUCT op);
        [DllImport("shell32.dll", CharSet = CharSet.Auto, EntryPoint = "SHFileOperation")]
        static extern int SHFileOperation32(ref SHFILEOPSTRUCT32 op);

        static void Recycle(string path)
        {
            const ushort flags = 0x40 | 0x10 | 0x4 | 0x400; // ALLOWUNDO, NOCONFIRMATION, SILENT, NOERRORUI
            IntPtr from = Marshal.StringToHGlobalAuto(path + "\0"); // lista kończy się podwójnym zerem
            try
            {
                int rc, aborted;
                if (IntPtr.Size == 8)
                {
                    SHFILEOPSTRUCT o = new SHFILEOPSTRUCT();
                    o.wFunc = 3; o.pFrom = from; o.fFlags = flags;
                    rc = SHFileOperation64(ref o); aborted = o.fAnyOperationsAborted;
                }
                else
                {
                    SHFILEOPSTRUCT32 o = new SHFILEOPSTRUCT32();
                    o.wFunc = 3; o.pFrom = from; o.fFlags = flags;
                    rc = SHFileOperation32(ref o); aborted = o.fAnyOperationsAborted;
                }
                if (rc != 0 || aborted != 0) throw new OpError("Nie udało się usunąć (kod " + rc + "): " + path);
            }
            finally { Marshal.FreeHGlobal(from); }
        }

        void Delete(Msg q)
        {
            string p = Resolve(q.Str("path"), true);
            bool dir = Directory.Exists(p);
            if (!dir && !File.Exists(p)) throw new OpError("Nie ma takiego pliku ani folderu: " + p);
            if (IsShareRoot(p)) throw new OpError("Nie można usunąć całego udostępnionego folderu.");
            if (Mode != AskNever)
                Ask("delete", (dir ? L.T("Przenieść do Kosza CAŁY FOLDER?") : L.T("Przenieść plik do Kosza?")) + "\r\n\r\n" + p);
            string copy = Backup(p);
            Recycle(p);
            turn.Journal.Add("deleted", p, copy);
        }

        void MoveOrCopy(Msg q, bool move)
        {
            string a = Resolve(q.Str("path"), move), b = Resolve(q.Str("to"), true);
            bool dir = Directory.Exists(a);
            if (!dir && !File.Exists(a)) throw new OpError("Nie ma takiego pliku ani folderu: " + a);
            if (move && IsShareRoot(a)) throw new OpError("Nie można przenieść całego udostępnionego folderu.");
            bool sameName = string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
            if ((File.Exists(b) || Directory.Exists(b)) && !sameName) throw new OpError("Cel już istnieje: " + b);
            if (dir && !sameName && Inside(b, a)) throw new OpError("Cel leży wewnątrz źródła.");
            AskWrite((move ? L.T("Przenieść / zmienić nazwę?") : L.T("Skopiować?")) + "\r\n\r\n" + a + "\r\n-> " + b);
            MakeDirs(Path.GetDirectoryName(b));
            if (!dir)
            {
                if (move) File.Move(a, b); else File.Copy(a, b);
                turn.Journal.Add(move ? "moved" : "created", b, move ? a : "");
                return;
            }
            if (move && string.Equals(Path.GetPathRoot(a), Path.GetPathRoot(b), StringComparison.OrdinalIgnoreCase))
            {
                Directory.Move(a, b);
                turn.Journal.Add("moved", b, a);
                return;
            }
            if (move) throw new OpError("Folderu nie można przenieść na inny dysk. Skopiuj go, a potem usuń oryginał.");
            CopyDir(a, b);
            turn.Journal.Add("created", b, "");
        }

        void CopyDir(string a, string b)
        {
            CheckCancelled();
            Directory.CreateDirectory(b);
            foreach (FileSystemInfo i in new DirectoryInfo(a).GetFileSystemInfos())
            {
                if ((i.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                if (i is FileInfo) File.Copy(i.FullName, Path.Combine(b, i.Name));
                else CopyDir(i.FullName, Path.Combine(b, i.Name));
            }
        }

        // ---------- polecenia ----------

        void Run(Msg q, Msg r)
        {
            string cmd = q.Str("command"), cwd = q.Str("cwd");
            if (cmd == "") throw new OpError("Puste polecenie.");
            List<Share> sh = Shares;
            if (cwd == "" && sh.Count == 0) throw new OpError("Użytkownik nie udostępnił żadnego folderu.");
            cwd = Resolve(cwd == "" ? sh[0].Path : cwd, false);
            if (!Directory.Exists(cwd)) throw new OpError("Nie ma takiego folderu: " + cwd);
            // Polecenie może sięgnąć poza udostępnione foldery, dlatego domyślnie zawsze pytamy.
            if (Mode != AskNever) Ask("run", L.T("Uruchomić polecenie na tym komputerze?") + "\r\n\r\n" + cmd + "\r\n\r\n" + L.F("w folderze: {0}", cwd));

            int timeout = (int)Math.Max(1, Math.Min(1800, q.Num("timeout") == 0 ? 120 : q.Num("timeout")));
            turn.Journal.RanCommands = true;
            string bat = null, result = null;
            ProcessStartInfo si = OldWindows.Is9x ? OldWindows.Command9x(cmd, cwd, out bat, out result)
                : new ProcessStartInfo("cmd.exe", "/d /s /c \"" + cmd + "\"");
            si.WorkingDirectory = cwd;
            si.UseShellExecute = false;
            si.CreateNoWindow = true;
            si.RedirectStandardOutput = si.RedirectStandardError = si.RedirectStandardInput = true;
            MemoryStream output = new MemoryStream();
            using (Process p = Process.Start(si))
            {
                lock (turn.Running) turn.Running.Add(p);
                try
                {
                    p.StandardInput.Close();
                    Thread t1 = Pump(p.StandardOutput.BaseStream, output), t2 = Pump(p.StandardError.BaseStream, output);
                    if (turn.Cancelled) OldWindows.KillTree(p);
                    bool done = p.WaitForExit(timeout * 1000);
                    if (!done) { OldWindows.KillTree(p); p.WaitForExit(5000); }
                    // Program uruchomiony przez "start" trzyma otwarte wyjście, więc nie czekamy bez końca.
                    t1.Join(2000); t2.Join(500);
                    CheckCancelled();
                    r.Set("timedout", done ? 0 : 1);
                    r.Set("exit", done ? p.ExitCode : -1);
                }
                finally { lock (turn.Running) turn.Running.Remove(p); }
            }
            if (bat != null)
            {
                try { if (File.Exists(result)) { byte[] b = File.ReadAllBytes(result); lock (output) output.Write(b, 0, Math.Min(b.Length, 200000)); } }
                catch (IOException) { } // program nadal pisze do pliku
                for (int i = 0; i < 20; i++) // zamykany właśnie program może jeszcze chwilę trzymać plik
                    try { File.Delete(bat); File.Delete(result); break; }
                    catch (IOException) { Thread.Sleep(100); }
                    catch (UnauthorizedAccessException) { Thread.Sleep(100); }
            }
            lock (output) r.Set("data", output.ToArray());
        }

        static Thread Pump(Stream s, MemoryStream output)
        {
            Thread t = new Thread(delegate()
            {
                byte[] b = new byte[8192];
                try
                {
                    int n;
                    while ((n = s.Read(b, 0, b.Length)) > 0)
                        lock (output) if (output.Length < 200000) output.Write(b, 0, n);
                }
                catch { }
            });
            t.IsBackground = true;
            t.Start();
            return t;
        }
    }
}
