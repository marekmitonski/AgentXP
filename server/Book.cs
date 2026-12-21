// Rozmowy jednego starego komputera. Serwer jest jedynym miejscem, w którym są zapisane,
// a okno klienta i okno serwera dostają te same komunikaty, więc pokazują to samo.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace AgentXP
{
    public class Entry
    {
        public string Kind, Origin = "", Author = "", Time;
        public readonly StringBuilder Text = new StringBuilder();
        public readonly List<string> Images = new List<string>(); // nazwy plików w folderze obrazów wątku

        public Msg ToMsg(string type, string text, bool start)
        {
            return new Msg(type).Set("kind", Kind).Set("origin", Origin).Set("author", Author).Set("time", Time)
                .Set("text", text).Set("start", start ? 1 : 0);
        }
    }

    /// Wiadomość wysłana, gdy agent pracował: Now = agent dostaje ją przy najbliższym kroku, inaczej po zakończeniu.
    public class Queued
    {
        public string Text, Origin;
        public List<string> Files;
        public bool Now;
    }

    public class ChatThread
    {
        public string Id, Title = "", Session = "", Model = "";
        public DateTime Updated = DateTime.Now;
        public bool Busy;
        public readonly List<Entry> Entries = new List<Entry>();
        public AgentRunner Runner;
        public Question Question;       // na co czeka agent
        public int Undo;                // ile zmian może cofnąć stary komputer
        public string ForAgent = "";    // dopisek do następnej wiadomości
        public readonly List<Queued> Queue = new List<Queued>(); // wiadomości dopisane w trakcie pracy agenta
        internal DateTime Saved;
    }

    /// Pytanie agenta z gotowymi odpowiedziami. Odpowiedzieć można z dowolnego okna.
    public class Question
    {
        public readonly string Id = Guid.NewGuid().ToString("N");
        public List<string> Options;
        public string Answer;
        public readonly ManualResetEvent Done = new ManualResetEvent(false);
    }

    public class Book
    {
        const int MaxHistoryImages = 60; // miniatur
        const int MaxHistory = 400000; // znaków wysyłanych do okna; w pliku zostaje całość

        public readonly string Name;
        readonly ServerCore server;
        readonly string dir;
        readonly List<ChatThread> threads = new List<ChatThread>();
        readonly object sync = new object(); // kolejność komunikatów do okien = kolejność zmian
        readonly JavaScriptSerializer js = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
        Action<Msg> viewers = delegate { };
        ClientSession pc;
        string notes = "";
        public string Notes { get { lock (sync) return notes; } }
        string NotesFile { get { return Path.Combine(dir, "instrukcje.txt"); } }

        public static string Root { get { return Path.Combine(Ini.Dir, "rozmowy"); } }
        public ClientSession Pc { get { return pc; } }
        public bool Online { get { return pc != null; } }
        public bool Busy { get { lock (sync) return threads.Any(t => t.Busy); } }

        // Przedrostek omija nazwy zastrzeżone w Windows, np. komputer o nazwie "CON".
        public Book(ServerCore s, string name)
        {
            server = s; Name = name;
            dir = Path.Combine(Root, "PC-" + name);
            Directory.CreateDirectory(dir);
            foreach (var f in Directory.GetFiles(dir, "*.json"))
                try { threads.Add(Load(f)); }
                catch (Exception e) { server.Write(L.F("Nie wczytano rozmowy {0}: {1}", f, e.Message)); }
            if (File.Exists(NotesFile)) notes = File.ReadAllText(NotesFile, Encoding.UTF8);
            string old = server.Settings.TakeOldSession(name); // z wersji 1.0, która miała jedną rozmowę
            if (old != "")
            {
                var t = Create();
                t.Title = L.T("Poprzednia rozmowa");
                t.Session = old;
                Save(t);
            }
        }

        // ---------- zapis ----------

        ChatThread Load(string file)
        {
            var d = (Dictionary<string, object>)js.DeserializeObject(File.ReadAllText(file, Encoding.UTF8));
            var t = new ChatThread { Id = Path.GetFileNameWithoutExtension(file), Title = (string)d["title"], Session = (string)d["session"],
                Model = (string)d["model"], Updated = new DateTime(long.Parse((string)d["updated"])) };
            foreach (Dictionary<string, object> e in (object[])d["entries"])
            {
                var n = new Entry { Kind = (string)e["kind"], Origin = (string)e["origin"], Author = (string)e["author"], Time = (string)e["time"] };
                n.Text.Append((string)e["text"]);
                object im;
                if (e.TryGetValue("images", out im)) n.Images.AddRange(((object[])im).Cast<string>());
                t.Entries.Add(n);
            }
            t.Runner = new AgentRunner(this, t);
            return t;
        }

        string FileOf(ChatThread t) { return Path.Combine(dir, t.Id + ".json"); }

        void Save(ChatThread t)
        {
            t.Saved = DateTime.Now;
            string json = js.Serialize(new Dictionary<string, object> {
                { "title", t.Title }, { "session", t.Session }, { "model", t.Model }, { "updated", t.Updated.Ticks.ToString() },
                { "entries", t.Entries.Select(e => new Dictionary<string, object> { { "kind", e.Kind }, { "origin", e.Origin },
                    { "author", e.Author }, { "time", e.Time }, { "text", e.Text.ToString() }, { "images", e.Images } }).ToArray() } });
            string f = FileOf(t), tmp = f + ".tmp";
            try
            {
                File.WriteAllText(tmp, json, new UTF8Encoding(false));
                if (File.Exists(f)) File.Replace(tmp, f, null); else File.Move(tmp, f);
            }
            catch (Exception e) { server.Write(L.F("Nie zapisano rozmowy: {0}", e.Message)); }
        }

        // ---------- obrazy ----------

        // W folderze roboczym agenta, żeby mógł je też odesłać jako pliki na stary komputer.
        string ImageDir(ChatThread t) { return Path.Combine(Path.Combine(ServerCore.WorkspaceOf(Name), "obrazy"), t.Id); }

        void SaveImages(ChatThread t, Entry e, Msg m)
        {
            for (int i = 0; i < Math.Min(m.Num("imgs"), Pictures.MaxCount); i++)
            {
                byte[] b = m.Bytes("img" + i);
                string kind = Pictures.Kind(b);
                if (kind == "" || b.Length > Pictures.MaxBytes) continue;
                Directory.CreateDirectory(ImageDir(t));
                string name = Guid.NewGuid().ToString("N").Substring(0, 12) + "." + kind;
                File.WriteAllBytes(Path.Combine(ImageDir(t), name), b);
                e.Images.Add(name);
            }
        }

        Msg AddThumbs(ChatThread t, Entry e, Msg m, bool withThumbs)
        {
            m.Set("imgs", e.Images.Count);
            for (int i = 0; i < e.Images.Count; i++)
            {
                m.Set("file" + i, e.Images[i]);
                if (!withThumbs) continue;
                try { m.Set("thumb" + i, Pictures.Thumb(File.ReadAllBytes(Path.Combine(ImageDir(t), e.Images[i])))); }
                catch (Exception) { } // pliku już nie ma: okno pokaże samo "[obraz]"
            }
            return m;
        }

        Msg ImageMsg(ChatThread t, string file)
        {
            var m = new Msg("image").Set("thread", t.Id);
            if (t.Entries.Any(e => e.Images.Contains(file))) // tylko pliki z tego wątku, żadnych innych ścieżek
                try { m.Set("data", File.ReadAllBytes(Path.Combine(ImageDir(t), file))); } catch (IOException) { }
            return m;
        }

        // ---------- okna ----------

        /// Okno od razu dostaje listę wątków i modeli, a potem wszystkie zmiany.
        public void Attach(Action<Msg> viewer)
        {
            lock (sync) { viewer(server.ModelsMsg()); viewer(NotesMsg()); viewer(ListMsg()); viewers += viewer; }
        }

        public void Detach(Action<Msg> viewer) { lock (sync) viewers -= viewer; }
        public void SendModels() { lock (sync) viewers(server.ModelsMsg()); }

        public void Connect(ClientSession s)
        {
            lock (sync)
            {
                pc = s;
                if (threads.Count == 0) Create();
                foreach (var t in threads) t.Undo = 0; // klient sam powie, co może cofnąć
            }
            Attach(s.Post);
        }

        public void Disconnect(ClientSession s)
        {
            List<ChatThread> l;
            lock (sync)
            {
                viewers -= s.Post;
                if (pc == s) pc = null;
                l = threads.Where(t => t.Runner.Pc == s).ToList();
            }
            foreach (var t in l) t.Runner.Stop();
        }

        Msg NotesMsg() { return new Msg("notes").Set("text", notes); }

        static Msg QuestionMsg(ChatThread t)
        {
            var q = t.Question;
            var m = new Msg("question").Set("thread", t.Id).Set("n", q == null ? 0 : q.Options.Count);
            if (q == null) return m;
            m.Set("id", q.Id);
            for (int i = 0; i < q.Options.Count; i++) m.Set("o" + i, q.Options[i]);
            return m;
        }

        Msg ListMsg()
        {
            var m = new Msg("threads").Set("n", threads.Count);
            int i = 0;
            foreach (var t in threads.OrderByDescending(x => x.Updated))
                m.Set((i++).ToString(), new ThreadInfo { Id = t.Id, Title = t.Title, Model = t.Model, Busy = t.Busy, Asks = t.Question != null, Undo = t.Undo,
                    Time = t.Updated.ToString(t.Updated.Date == DateTime.Today ? "HH:mm" : "dd.MM.yyyy") }.Pack().Pack());
            return m;
        }

        Msg HistoryMsg(ChatThread t)
        {
            int from = t.Entries.Count, total = 0;
            while (from > 0 && total < MaxHistory) total += t.Entries[--from].Text.Length;
            var m = new Msg("history").Set("thread", t.Id).Set("cut", from > 0 ? 1 : 0).Set("n", t.Entries.Count - from);
            int images = t.Entries.Skip(from).Sum(e => e.Images.Count);
            for (int i = from; i < t.Entries.Count; i++)
            {
                string s = t.Entries[i].Text.ToString();
                if (s.Length > MaxHistory) s = s.Substring(0, MaxHistory) + "...\n";
                m.Set((i - from).ToString(), AddThumbs(t, t.Entries[i], t.Entries[i].ToMsg("e", s, true), images <= MaxHistoryImages).Pack());
                images -= t.Entries[i].Images.Count; // przy dużej liczbie najstarsze są bez miniatur
            }
            return m;
        }

        // ---------- polecenia z okien ----------

        ChatThread Create()
        {
            var t = new ChatThread { Id = Guid.NewGuid().ToString("N"), Model = server.Settings.Model };
            t.Runner = new AgentRunner(this, t);
            threads.Add(t);
            return t;
        }

        /// origin: z którego komputera przyszło polecenie; reply: odpowiedź tylko do tego okna.
        public void Handle(Msg m, string origin, Action<Msg> reply)
        {
            AgentRunner toStop = null;
            lock (sync)
            {
                if (m.Type == "new")
                {
                    var e = threads.FirstOrDefault(x => x.Entries.Count == 0 && x.Session == "" && x.Title == "");
                    if (e == null) e = Create(); else e.Updated = DateTime.Now;
                    viewers(ListMsg());
                    reply(new Msg("opened").Set("thread", e.Id));
                    return;
                }
                if (m.Type == "notes")
                {
                    string n = m.Str("text");
                    notes = n.Length > ChatPanel.MaxNotes ? n.Substring(0, ChatPanel.MaxNotes) : n;
                    try { File.WriteAllText(NotesFile, notes, Encoding.UTF8); }
                    catch (IOException e) { server.Write(L.F("Nie zapisano instrukcji: {0}", e.Message)); }
                    viewers(NotesMsg());
                    return;
                }
                string id = m.Str("thread");
                var t = threads.FirstOrDefault(x => x.Id == id);
                if (t == null) return; // właśnie usunięty w drugim oknie
                switch (m.Type)
                {
                    case "open": reply(HistoryMsg(t)); reply(QuestionMsg(t)); break;
                    case "answer":
                        if (t.Question == null || t.Question.Id != m.Str("id") || m.Str("text").Trim() == "") break; // ktoś był szybszy
                        var a = new Entry { Kind = "user", Origin = origin, Author = AuthorOf(origin), Time = Now() };
                        a.Text.Append(m.Str("text"));
                        t.Entries.Add(a);
                        Emit(t, a, m.Str("text"), true);
                        t.Question.Answer = m.Str("text");
                        EndQuestion(t);
                        break;
                    case "undo": // cofa stary komputer, bo tam są pliki i tam pada pytanie o zgodę
                        if (t.Busy || pc == null || t.Undo == 0) break;
                        if (origin == ChatPanel.FromServer) Add(t, "info", L.F("Czekam na potwierdzenie cofnięcia na komputerze {0}...", Name) + "\n");
                        pc.Post(new Msg("undo").Set("thread", t.Id));
                        break;
                    case "undoable":
                        if (origin != ChatPanel.FromPc) break;
                        t.Undo = (int)m.Num("n");
                        viewers(ListMsg());
                        break;
                    case "undone":
                        if (origin != ChatPanel.FromPc) break;
                        Add(t, "info", "\n" + L.T("Cofnięto zmiany agenta:") + "\n" + m.Str("text"));
                        t.ForAgent = "[Użytkownik cofnął twoje zmiany z poprzedniej odpowiedzi:\n" + Shorten(m.Str("text"), 3000) + "]\n";
                        Save(t);
                        break;
                    case "image": reply(ImageMsg(t, m.Str("file"))); break;
                    case "chat": Chat(t, m, origin, reply); break;
                    case "stop":
                        toStop = t.Runner;
                        DropQueue(t);
                        break;
                    case "asking":
                        if (t.Busy) Add(t, "info", "  " + L.F("Czekam na zgodę na komputerze {0}...", Name) + "\n");
                        break;
                    case "rename":
                        t.Title = Shorten(m.Str("title"), 100);
                        Save(t);
                        viewers(ListMsg());
                        break;
                    case "model":
                        t.Model = m.Str("model");
                        if (t.Entries.Count > 0) Save(t);
                        server.Settings.Model = t.Model; // następne nowe rozmowy zaczną od tego samego modelu
                        server.Settings.Save();
                        viewers(ListMsg());
                        break;
                    case "delete":
                        if (t.Busy) break;
                        threads.Remove(t);
                        try
                        {
                            File.Delete(FileOf(t));
                            if (Directory.Exists(ImageDir(t))) Directory.Delete(ImageDir(t), true);
                        }
                        catch (IOException e) { server.Write(L.F("Nie usunięto pliku rozmowy: {0}", e.Message)); }
                        if (threads.Count == 0) Create();
                        viewers(ListMsg());
                        break;
                }
            }
            if (toStop != null) toStop.Stop(); // poza blokadą, bo czeka na zamknięcie procesu
        }

        static string AuthorOf(string origin, string name) { return origin == ChatPanel.FromPc ? name : Environment.MachineName; }
        string AuthorOf(string origin) { return AuthorOf(origin, Name); }

        void EndQuestion(ChatThread t)
        {
            var q = t.Question;
            if (q == null) return;
            t.Question = null;
            q.Done.Set();
            viewers(QuestionMsg(t));
            viewers(ListMsg());
        }

        void DropQueue(ChatThread t)
        {
            if (t.Queue.Count == 0) return;
            t.Queue.Clear();
            Add(t, "info", "\n" + L.T("Dopisanych wiadomości nie wysłano, bo praca została przerwana.") + "\n");
        }

        /// Wiadomości dopisane z opcją "teraz": agent dostaje je razem z wynikiem bieżącego narzędzia.
        public string TakeNow(ChatThread t)
        {
            lock (sync)
            {
                var now = t.Queue.Where(x => x.Now).ToList();
                if (now.Count == 0) return null;
                t.Queue.RemoveAll(x => x.Now);
                Add(t, "info", "  " + L.T("(agent dostał dopisaną wiadomość)") + "\n");
                return string.Join("\n\n", now.Select(x => x.Text).ToArray());
            }
        }

        public void CancelQuestion(ChatThread t) { lock (sync) EndQuestion(t); }

        /// Pokazuje pytanie w obu oknach i czeka. Zwraca null, gdy nikt nie odpowiedział.
        public string Ask(ChatThread t, string text, List<string> options)
        {
            var q = new Question { Options = options };
            lock (sync)
            {
                EndQuestion(t); // poprzednie, gdyby agent zadał dwa naraz
                t.Question = q;
                Add(t, "ask", "\n" + text.Trim() + "\n");
                viewers(QuestionMsg(t));
                viewers(ListMsg());
            }
            q.Done.WaitOne(TimeSpan.FromMinutes(40));
            lock (sync) if (t.Question == q) EndQuestion(t);
            return q.Answer;
        }

        static string Shorten(string s, int max)
        {
            s = s.Replace('\r', ' ').Replace('\n', ' ').Trim();
            return s.Length > max ? s.Substring(0, max).TrimEnd() + "..." : s;
        }

        void Chat(ChatThread t, Msg m, string origin, Action<Msg> reply)
        {
            string text = m.Str("text");
            var s = pc;
            if (text.Trim() == "" && m.Num("imgs") == 0) return;
            var e = new Entry { Kind = "user", Origin = origin, Author = AuthorOf(origin), Time = Now() };
            e.Text.Append(text);
            string when = m.Str("when"); // "now" albo "after"; starsze okna go nie wysyłają
            bool queued = t.Busy && (when == "now" || when == "after");
            string why = s == null ? L.T("stary komputer jest rozłączony.") : t.Busy && !queued ? L.T("agent odpowiada już na inną wiadomość w tej rozmowie.") : "";
            if (why == "")
                try { SaveImages(t, e, m); }
                catch (Exception x) { why = L.F("nie udało się zapisać obrazu ({0})", x.Message); }
            if (why != "")
            {
                var no = new Msg("rejected").Set("thread", t.Id).Set("text", text).Set("why", why).Set("imgs", Math.Min(m.Num("imgs"), Pictures.MaxCount));
                for (int i = 0; i < no.Num("imgs"); i++) no.Set("img" + i, m.Bytes("img" + i));
                reply(no);
                return;
            }
            if (queued)
            {
                t.Entries.Add(e);
                viewers(AddThumbs(t, e, e.ToMsg("text", text, true), true).Set("thread", t.Id));
                // obrazów nie da się podać w trakcie pracy, więc wiadomość z obrazami czeka na koniec
                bool now = when == "now" && e.Images.Count == 0;
                t.Queue.Add(new Queued { Text = text, Origin = origin, Now = now, Files = e.Images.Select(f => Path.Combine(ImageDir(t), f)).ToList() });
                Add(t, "info", "  " + (now ? L.T("(agent przeczyta to przy następnym kroku)") : L.T("(czeka na zakończenie bieżącej pracy)")) + "\n");
                Save(t);
                server.Write(Name + " [" + t.Title + "] + " + Shorten(text, 200));
                return;
            }
            t.Updated = DateTime.Now;
            if (t.Title == "") t.Title = text.Trim() == "" ? L.T("Obraz") : Shorten(text, 50);
            t.Entries.Add(e);
            viewers(AddThumbs(t, e, e.ToMsg("text", text, true), true).Set("thread", t.Id));
            var files = e.Images.Select(f => Path.Combine(ImageDir(t), f)).ToList();
            server.Write(Name + " [" + t.Title + "] " + (origin == ChatPanel.FromPc ? L.T("stary komputer") : "Windows 11") + ": " + Shorten(text, 200) + (files.Count == 0 ? "" : " [+" + files.Count + " " + L.T("obraz") + "]"));
            Start(t, s, text, origin, files);
        }

        /// Uruchamia agenta w osobnym wątku. Wołać pod blokadą.
        void Start(ChatThread t, ClientSession s, string text, string origin, List<string> files)
        {
            t.Busy = true;
            string forAgent = t.ForAgent;
            t.ForAgent = "";
            t.Runner.Prepare(s);
            viewers(ListMsg()); // "pracuje" musi dojść przed pierwszym pytaniem o zgodę
            Save(t);
            new Thread(() =>
            {
                try { t.Runner.Run(forAgent + text, origin, files); }
                catch (Exception x) { Append(t, "error", L.F("Błąd serwera: {0}", x.Message) + "\n"); server.Write(L.F("Błąd serwera: {0}", x)); }
                finally
                {
                    lock (sync)
                    {
                        EndQuestion(t);
                        if (t.Queue.Count > 0 && pc != null)
                        {
                            // Dopisane wiadomości, których agent nie dostał w trakcie, idą teraz jako następna wiadomość.
                            var q = t.Queue.ToList();
                            t.Queue.Clear();
                            Add(t, "info", "\n" + L.T("Wysyłam agentowi dopisane wiadomości.") + "\n");
                            viewers(new Msg("done").Set("thread", t.Id));
                            Start(t, pc, string.Join("\n\n", q.Select(x => x.Text).ToArray()), q[q.Count - 1].Origin, q.SelectMany(x => x.Files).ToList());
                        }
                        else
                        {
                            DropQueue(t);
                            t.Busy = false;
                            t.Updated = DateTime.Now;
                            Save(t);
                            viewers(ListMsg());
                            viewers(new Msg("done").Set("thread", t.Id));
                        }
                    }
                }
            }) { IsBackground = true }.Start();
        }

        static string Now() { return DateTime.Now.ToString("dd.MM.yyyy HH:mm"); }

        void Emit(ChatThread t, Entry e, string text, bool start) { viewers(e.ToMsg("text", text, start).Set("thread", t.Id)); }

        // ---------- dla agenta ----------

        public void Append(ChatThread t, string kind, string text, string author = "") { lock (sync) Add(t, kind, text, author); }

        void Add(ChatThread t, string kind, string text, string author = "")
        {
            if (text == "") return;
            var e = t.Entries.Count == 0 ? null : t.Entries[t.Entries.Count - 1];
            bool start = e == null || e.Kind != kind || e.Author != author;
            if (start) t.Entries.Add(e = new Entry { Kind = kind, Author = author, Time = Now() });
            e.Text.Append(text);
            Emit(t, e, text, start);
            if (DateTime.Now - t.Saved > TimeSpan.FromSeconds(10)) Save(t);
        }

        public void SetSession(ChatThread t, string id) { lock (sync) if (t.Session != id) { t.Session = id; Save(t); } }
    }
}
