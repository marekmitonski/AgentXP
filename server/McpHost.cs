// Narzędzia, przez które agent widzi stary komputer (protokół MCP).
// Claude Code uruchamia ten sam plik exe z parametrem --mcp; tamten proces tylko przekazuje
// linie JSON przez potok nazwany do głównego okna serwera, gdzie działa poniższy kod.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace AgentXP
{
    using Obj = Dictionary<string, object>;

    public static class McpBridge
    {
        public static void Run(string pipe)
        {
            using (var p = new NamedPipeClientStream(".", pipe, PipeDirection.InOut, PipeOptions.Asynchronous))
            {
                p.Connect(10000);
                var stdin = Console.OpenStandardInput();
                var stdout = Console.OpenStandardOutput();
                var a = Task.Factory.StartNew(() => Pump(stdin, p), TaskCreationOptions.LongRunning);
                var b = Task.Factory.StartNew(() => Pump(p, stdout), TaskCreationOptions.LongRunning);
                Task.WaitAny(a, b);
            }
            Environment.Exit(0);
        }

        static void Pump(Stream from, Stream to)
        {
            var b = new byte[65536];
            int n;
            while ((n = from.Read(b, 0, b.Length)) > 0) { to.Write(b, 0, n); to.Flush(); }
        }
    }

    public class McpHost : IDisposable
    {
        const int MaxText = 50000;               // znaków w jednej odpowiedzi narzędzia
        const int MaxEdit = 10 * 1024 * 1024;

        public readonly string PipeName = "AgentXP-" + Guid.NewGuid().ToString("N");
        readonly ClientSession pc;
        readonly AgentRunner agent;
        readonly JavaScriptSerializer js = new JavaScriptSerializer { MaxJsonLength = int.MaxValue, RecursionLimit = 500 };
        NamedPipeServerStream pipe;
        volatile bool disposed;

        public McpHost(ClientSession s, AgentRunner a)
        {
            pc = s; agent = a;
            pipe = NewPipe();
            new Thread(Loop) { IsBackground = true }.Start();
        }

        NamedPipeServerStream NewPipe()
        {
            return new NamedPipeServerStream(PipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
        }

        public void Dispose() { disposed = true; pipe.Dispose(); }

        void Loop()
        {
            while (!disposed)
            {
                try
                {
                    pipe.WaitForConnection();
                    var p = pipe;
                    var r = new StreamReader(p, new UTF8Encoding(false));
                    string line;
                    while ((line = r.ReadLine()) != null)
                    {
                        string l = line;
                        Task.Factory.StartNew(() => HandleLine(p, l), TaskCreationOptions.LongRunning);
                    }
                }
                catch (IOException) { }
                catch (ObjectDisposedException) { }
                catch (InvalidOperationException) { }
                if (disposed) return;
                pipe.Dispose();
                try { pipe = NewPipe(); } catch (IOException) { return; }
                if (disposed) pipe.Dispose();
            }
        }

        void HandleLine(Stream p, string line)
        {
            try
            {
                var q = js.DeserializeObject(line) as Obj;
                object id, pr;
                if (q == null || !q.TryGetValue("id", out id) || !q.ContainsKey("method")) return; // powiadomienia
                q.TryGetValue("params", out pr);
                var args = pr as Obj ?? new Obj();
                var reply = new Obj { { "jsonrpc", "2.0" }, { "id", id } };
                switch ((string)q["method"])
                {
                    case "initialize":
                        reply["result"] = new Obj {
                            { "protocolVersion", args.ContainsKey("protocolVersion") ? args["protocolVersion"] : "2024-11-05" },
                            { "capabilities", new Obj { { "tools", new Obj() } } },
                            { "serverInfo", new Obj { { "name", "AgentXP" }, { "version", "1.0" } } } };
                        break;
                    case "ping": reply["result"] = new Obj(); break;
                    case "tools/list": reply["result"] = new Obj { { "tools", Tools } }; break;
                    case "tools/call":
                        object ta;
                        args.TryGetValue("arguments", out ta);
                        reply["result"] = CallTool((string)args["name"], ta as Obj ?? new Obj());
                        break;
                    default: reply["error"] = new Obj { { "code", -32601 }, { "message", "Method not found" } }; break;
                }
                byte[] b = Encoding.UTF8.GetBytes(js.Serialize(reply) + "\n");
                lock (p) { p.Write(b, 0, b.Length); p.Flush(); }
            }
            catch (IOException) { }
            catch (ObjectDisposedException) { }
            catch (InvalidOperationException) { }
            catch (Exception e) { pc.Server.Write("Błąd MCP: " + e.Message); }
        }

        // ---------- opis narzędzi ----------

        static Obj Tool(string name, string desc, params string[] ps)
        {
            // parametr: "nazwa|typ|opis", gwiazdka na początku = wymagany
            var props = new Obj();
            var req = new List<string>();
            foreach (var p in ps)
            {
                var a = p.TrimStart('*').Split(new[] { '|' }, 3);
                var prop = new Obj { { "type", a[1] }, { "description", a[2] } };
                if (a[1] == "array") prop["items"] = new Obj { { "type", "string" } };
                props[a[0]] = prop;
                if (p[0] == '*') req.Add(a[0]);
            }
            return new Obj { { "name", name }, { "description", desc },
                { "inputSchema", new Obj { { "type", "object" }, { "properties", props }, { "required", req } } } };
        }

        const string P = "*path|string|Full path on the old computer, e.g. C:\\Dane\\a.txt";
        static readonly object[] Tools =
        {
            Tool("pc_info", "Show the old computer's name, Windows version and the folders the user has shared with you."),
            Tool("list_dir", "List one folder on the old computer (date, size, name).", P),
            Tool("read_file", "Read a text file (any encoding; line endings are shown as \\n) or view an image from the old computer. Use copy_to_workspace for PDF, Office and other binary files.",
                P, "offset|integer|First line to return, from 1", "limit|integer|Maximum number of lines"),
            Tool("write_file", "Create or overwrite a text file on the old computer. An existing file keeps its encoding unless you pass one.",
                P, "*content|string|Full new content", "encoding|string|utf-8 (default for new files), utf-8-bom, ansi, oem (for .bat) or utf-16"),
            Tool("edit_file", "Replace exact text in a file on the old computer. Keeps encoding and line endings. old_text must occur exactly once unless replace_all is true.",
                P, "*old_text|string|Text to find", "*new_text|string|Replacement", "replace_all|boolean|Replace every occurrence"),
            Tool("find_files", "Search a folder on the old computer recursively by file name and, optionally, by text inside files (case-insensitive, not regex).",
                P, "name|string|File name pattern such as *.txt", "text|string|Text to look for inside the files"),
            Tool("make_dir", "Create a folder on the old computer.", P),
            Tool("delete_path", "Move a file or folder on the old computer to its Recycle Bin.", P),
            Tool("move_path", "Move or rename a file or folder on the old computer.", P, "*to|string|Full new path"),
            Tool("copy_path", "Copy a file or folder within the old computer.", P, "*to|string|Full path of the copy"),
            Tool("run_command", "Run a cmd.exe command on the OLD computer and return its output. The user is normally asked for consent. Commands must exist on that Windows version.",
                "*command|string|Command line", "cwd|string|Working folder (full path in a shared folder)", "timeout|integer|Seconds, default 120, max 1800"),
            Tool("take_screenshot", "See the whole screen of the OLD computer as a picture (the AgentXP window is hidden for it). Use it when the user talks about something visible: an error message, a window, a program. The user is normally asked for consent."),
            Tool("ask_user", "Ask the user a question and wait for the answer. They see one button per option and can also type their own answer. Use it when you need a decision.",
                "*question|string|The question, in the user's language", "*options|array|2 to 6 short ready answers"),
            Tool("copy_to_workspace", "Copy a file or a whole folder from the old computer into your workspace on the new computer, so the built-in tools can work on it.",
                P, "local|string|Destination relative to the workspace; default is the same name"),
            Tool("copy_from_workspace", "Copy a file or a whole folder from your workspace to the old computer. Overwrites existing files.",
                "*local|string|Source relative to the workspace", P),
        };

        static readonly Dictionary<string, string> Labels = new Dictionary<string, string> {
            { "pc_info", "Sprawdzam komputer" }, { "list_dir", "Przeglądam" }, { "read_file", "Czytam" }, { "write_file", "Zapisuję" },
            { "edit_file", "Zmieniam" }, { "find_files", "Szukam w" }, { "make_dir", "Tworzę folder" }, { "delete_path", "Usuwam" },
            { "move_path", "Przenoszę" }, { "copy_path", "Kopiuję" }, { "run_command", "Uruchamiam" }, { "take_screenshot", "Oglądam ekran" },
            { "copy_to_workspace", "Pobieram na Windows 11" }, { "copy_from_workspace", "Odsyłam z Windows 11" } };

        // ---------- wykonanie ----------

        static string S(Obj a, string k) { object v; return a.TryGetValue(k, out v) && v != null ? v.ToString() : ""; }
        static int I(Obj a, string k, int d) { object v; return a.TryGetValue(k, out v) && v != null ? Convert.ToInt32(v) : d; }
        static Obj Text(string t) { return new Obj { { "type", "text" }, { "text", t } }; }
        static string Cut(string t) { return t.Length <= MaxText ? t : t.Substring(0, MaxText) + "\n... [cut: " + t.Length + " characters in total]"; }

        Obj CallTool(string name, Obj a)
        {
            string path = S(a, "path");
            string shown = name == "run_command" ? S(a, "command") : name == "copy_from_workspace" ? S(a, "local") + " -> " + path
                : S(a, "to") != "" ? path + " -> " + S(a, "to") : path;
            if (name == "ask_user")
                try
                {
                    object o;
                    var options = a.TryGetValue("options", out o) && o is object[]
                        ? ((object[])o).Where(x => x != null).Select(x => x.ToString().Trim()).Where(x => x != "").Distinct().Take(8).ToList() : new List<string>();
                    if (options.Count == 0 || S(a, "question").Trim() == "") throw new IOException("question and options are required.");
                    return new Obj { { "content", new object[] { Text(agent.AskUser(S(a, "question"), options)) } } };
                }
                catch (Exception e) { return new Obj { { "content", new object[] { Text("Error: " + e.Message) } }, { "isError", true } }; }
            string label;
            if (!Labels.TryGetValue(name, out label)) label = name;
            label = L.T(label);
            agent.Say("info", "  " + label + (shown == "" ? "" : ": " + shown) + "\n");
            pc.Server.Write(pc.Name + " " + label + ": " + shown);
            try { return new Obj { { "content", new object[] { Do(name, a, path) } } }; }
            catch (Exception e)
            {
                pc.Server.Write("   " + L.F("nie udało się: {0}", e.Message));
                return new Obj { { "content", new object[] { Text("Error: " + e.Message) } }, { "isError", true } };
            }
        }

        static Msg Op(string op, string path) { return new Msg("req").Set("op", op).Set("path", path); }

        Obj Do(string name, Obj a, string path)
        {
            switch (name)
            {
                case "pc_info":
                    return Text("Name: " + pc.Name + "\nSystem: " + pc.Os + "\nANSI code page: " + pc.Ansi + ", OEM: " + pc.Oem
                        + "\nShared folders (rw = read/write, ro = read only):\n" + (pc.Shares == "" ? "(none - ask the user to add a folder in the AgentXP window)" : pc.Shares));
                case "list_dir": return Text(Cut(agent.Call(Op("list", path)).Str("text")));
                case "find_files": return Text(Cut(agent.Call(Op("find", path).Set("name", S(a, "name")).Set("text", S(a, "text"))).Str("text")));
                case "make_dir": agent.Call(Op("mkdir", path)); return Text("Created.");
                case "delete_path": agent.Call(Op("delete", path)); return Text("Moved to the Recycle Bin.");
                case "move_path": agent.Call(Op("move", path).Set("to", S(a, "to"))); return Text("Moved.");
                case "copy_path": agent.Call(Op("copy", path).Set("to", S(a, "to"))); return Text("Copied.");
                case "read_file": return ReadFile(path, I(a, "offset", 1), I(a, "limit", int.MaxValue));
                case "write_file": return WriteFile(path, S(a, "content"), S(a, "encoding"));
                case "edit_file": return EditFile(path, S(a, "old_text"), S(a, "new_text"), S(a, "replace_all") == "True");
                case "run_command":
                    var r = agent.Call(Op("run", "").Set("command", S(a, "command")).Set("cwd", S(a, "cwd")).Set("timeout", I(a, "timeout", 0)));
                    return Text((r.Num("timedout") == 1 ? "TIMED OUT, process killed" : "Exit code: " + r.Num("exit")) + "\n"
                        + Cut(Encoding.GetEncoding(pc.Oem).GetString(r.Bytes("data")).Replace("\r\n", "\n")));
                case "take_screenshot": return Picture(agent.Call(Op("screen", "")).Bytes("data"));
                case "copy_to_workspace": return Download(path, S(a, "local"));
                case "copy_from_workspace": return Upload(S(a, "local"), path);
                default: throw new IOException("Unknown tool: " + name);
            }
        }

        byte[] Fetch(string path, int max)
        {
            var ms = new MemoryStream();
            long size;
            do
            {
                var r = agent.Call(Op("read", path).Set("offset", ms.Length));
                size = r.Num("size");
                if (size > max) throw new IOException("File is too large for this tool (" + size + " bytes). Use copy_to_workspace.");
                var d = r.Bytes("data");
                if (d.Length == 0) break;
                ms.Write(d, 0, d.Length);
            } while (ms.Length < size);
            return ms.ToArray();
        }

        void Store(string path, Stream data, string note)
        {
            string id = Guid.NewGuid().ToString("N");
            var buf = new byte[Proto.Chunk];
            bool first = true, last;
            do
            {
                int n = 0, got;
                while (n < buf.Length && (got = data.Read(buf, n, buf.Length - n)) > 0) n += got;
                last = data.Position >= data.Length;
                var part = new byte[n];
                Buffer.BlockCopy(buf, 0, part, 0, n);
                agent.Call(Op("put", path).Set("upload", id).Set("first", first ? 1 : 0).Set("last", last ? 1 : 0)
                    .Set("note", first ? note : "").Set("data", part));
                first = false;
            } while (!last);
        }

        static string Preview(string s) { s = s.Trim(); return s.Length > 1500 ? s.Substring(0, 1500) + "\n[...]" : s; }

        Obj ReadFile(string path, int offset, int limit)
        {
            string ext = Path.GetExtension(path).ToLowerInvariant();
            if (new[] { ".png", ".jpg", ".jpeg", ".gif", ".bmp", ".tif", ".tiff" }.Contains(ext)) return Picture(Fetch(path, 50 * 1024 * 1024));
            byte[] b = Fetch(path, MaxEdit);
            if (TextCodec.LooksBinary(b)) throw new IOException("This is a binary file. Use copy_to_workspace and open it with the built-in tools.");
            var enc = TextCodec.Detect(b, pc.Ansi);
            var lines = TextCodec.Decode(b, enc).Replace("\r\n", "\n").Split('\n');
            int start = Math.Max(1, offset) - 1, i = start;
            var sb = new StringBuilder();
            for (; i < lines.Length && i - start < limit; i++)
            {
                if (sb.Length + lines[i].Length > MaxText)
                {
                    if (i == start) { sb.Append(lines[i], 0, MaxText).Append(" [line cut]"); i++; }
                    break;
                }
                if (i > start) sb.Append('\n');
                sb.Append(lines[i]);
            }
            return Text("[" + enc.WebName + (enc.GetPreamble().Length > 0 ? " with BOM" : "") + ", lines " + (start + 1) + "-" + i + " of " + lines.Length + "]\n" + sb);
        }

        static Obj Picture(byte[] b)
        {
            using (var src = Image.FromStream(new MemoryStream(b)))
            {
                double k = Math.Min(1.0, 1568.0 / Math.Max(src.Width, src.Height));
                using (var bmp = new Bitmap(Math.Max(1, (int)(src.Width * k)), Math.Max(1, (int)(src.Height * k))))
                {
                    using (var g = Graphics.FromImage(bmp))
                    {
                        g.Clear(Color.White);
                        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                        g.DrawImage(src, 0, 0, bmp.Width, bmp.Height);
                    }
                    var ms = new MemoryStream();
                    bmp.Save(ms, ImageFormat.Png);
                    string mime = "image/png";
                    if (ms.Length > 1000000) { ms = new MemoryStream(); bmp.Save(ms, ImageFormat.Jpeg); mime = "image/jpeg"; }
                    return new Obj { { "type", "image" }, { "data", Convert.ToBase64String(ms.ToArray()) }, { "mimeType", mime } };
                }
            }
        }

        Encoding Enc(string name)
        {
            switch (name.ToLowerInvariant())
            {
                case "": case "utf-8": case "utf8": return new UTF8Encoding(false);
                case "utf-8-bom": return new UTF8Encoding(true);
                case "ansi": return Encoding.GetEncoding(pc.Ansi);
                case "oem": return Encoding.GetEncoding(pc.Oem);
                case "utf-16": return new UnicodeEncoding(false, true);
                default: throw new IOException("Unknown encoding. Use utf-8, utf-8-bom, ansi, oem or utf-16.");
            }
        }

        Obj WriteFile(string path, string content, string encoding)
        {
            Encoding e = Enc(encoding);
            string nl = "\r\n";
            byte[] old = null;
            try { old = Fetch(path, MaxEdit); } catch (IOException) { } // zwykle: pliku jeszcze nie ma; inne błędy zgłosi zapis
            if (old != null && old.Length > 0 && !TextCodec.LooksBinary(old))
            {
                var oe = TextCodec.Detect(old, pc.Ansi);
                // Czyste ASCII pasuje do każdego kodowania, więc nie narzuca wyboru.
                if (encoding == "" && (old.Any(x => x > 127) || oe.GetPreamble().Length > 0)) e = oe;
                string t = TextCodec.Decode(old, oe);
                if (t.Contains("\n") && !t.Contains("\r\n")) nl = "\n";
            }
            byte[] data = TextCodec.Encode(content.Replace("\r\n", "\n").Replace("\n", nl), e);
            Store(path, new MemoryStream(data), L.T("Nowa treść:") + "\n" + Preview(content));
            return Text("Saved " + data.Length + " bytes as " + e.WebName + ".");
        }

        Obj EditFile(string path, string find, string put, bool every)
        {
            byte[] b = Fetch(path, MaxEdit);
            if (TextCodec.LooksBinary(b)) throw new IOException("This is a binary file.");
            find = find.Replace("\r\n", "\n");
            put = put.Replace("\r\n", "\n");
            if (find == "") throw new IOException("old_text is empty.");
            var e = TextCodec.Detect(b, pc.Ansi);
            string raw = TextCodec.Decode(b, e), t = raw.Replace("\r\n", "\n");
            int n = 0;
            for (int i = t.IndexOf(find, StringComparison.Ordinal); i >= 0; i = t.IndexOf(find, i + find.Length, StringComparison.Ordinal)) n++;
            if (n == 0) throw new IOException("old_text was not found in the file.");
            if (n > 1 && !every) throw new IOException("old_text occurs " + n + " times. Add more context or set replace_all.");
            t = t.Replace(find, put);
            if (raw.Contains("\r\n")) t = t.Replace("\n", "\r\n");
            Store(path, new MemoryStream(TextCodec.Encode(t, e)), L.T("Było:") + "\n" + Preview(find) + "\n\n" + L.T("Będzie:") + "\n" + Preview(put));
            return Text("Replaced " + n + " occurrence(s).");
        }

        // ---------- kopiowanie między komputerami ----------

        string Local(string rel)
        {
            string root = Path.GetFullPath(pc.Workspace).TrimEnd('\\') + "\\";
            string full = Path.GetFullPath(Path.Combine(root, rel));
            if (!full.StartsWith(root, StringComparison.OrdinalIgnoreCase)) throw new IOException("The local path must stay inside the workspace.");
            return full;
        }

        Obj Download(string path, string local)
        {
            if (local == "") local = Path.GetFileName(path.TrimEnd('\\', '/'));
            if (local == "") local = "dysk";
            string dest = Local(local);
            var tree = agent.Call(Op("tree", path));
            if (tree.Num("file") == 1) { DownloadFile(path, dest); return Text("Copied to " + dest); }
            var files = tree.Str("text").Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries);
            Directory.CreateDirectory(dest);
            foreach (var f in files) DownloadFile(path.TrimEnd('\\', '/') + "\\" + f, Local(Path.Combine(dest, f)));
            return Text("Copied " + files.Length + " files to " + dest);
        }

        void DownloadFile(string path, string dest)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(dest));
            using (var f = new FileStream(dest, FileMode.Create, FileAccess.Write))
            {
                long size;
                do
                {
                    var r = agent.Call(Op("read", path).Set("offset", f.Length));
                    size = r.Num("size");
                    var d = r.Bytes("data");
                    if (d.Length == 0) break;
                    f.Write(d, 0, d.Length);
                } while (f.Length < size);
            }
        }

        Obj Upload(string local, string path)
        {
            string src = Local(local);
            string from = L.F("Plik z Windows 11: {0}", local);
            if (File.Exists(src))
            {
                using (var f = File.OpenRead(src)) Store(path, f, from);
                return Text("Copied to " + path);
            }
            if (!Directory.Exists(src)) throw new IOException("No such file or folder in the workspace: " + src);
            var files = Directory.GetFiles(src, "*", SearchOption.AllDirectories);
            if (files.Length == 0) agent.Call(Op("mkdir", path));
            foreach (var f in files)
                using (var s = File.OpenRead(f)) Store(path.TrimEnd('\\', '/') + f.Substring(src.TrimEnd('\\').Length), s, from);
            return Text("Copied " + files.Length + " files to " + path);
        }
    }
}
