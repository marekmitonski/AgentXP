// Serwer: przyjmuje połączenia starych komputerów i prowadzi z nimi rozmowy.
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace AgentXP
{
    public class Settings
    {
        public string Id, Code, ClaudePath = "", Model = "", Language = "";
        public bool AllowExec, Autostart, AutostartKnown;
        readonly Dictionary<string, string> oldSessions = // z wersji 1.0
            new Dictionary<string, string>();
        readonly object sync = new object();

        public static Settings Load()
        {
            var s = new Settings();
            foreach (var kv in Ini.Load("serwer.ini"))
            {
                if (kv.Key == "id") s.Id = kv.Value;
                else if (kv.Key == "kod") s.Code = kv.Value;
                else if (kv.Key == "claude") s.ClaudePath = kv.Value;
                else if (kv.Key == "model") s.Model = kv.Value;
                else if (kv.Key == "jezyk") s.Language = kv.Value;
                else if (kv.Key == "autostart") { s.Autostart = kv.Value == "1"; s.AutostartKnown = true; }
                else if (kv.Key == "programy") s.AllowExec = kv.Value == "1";
                else if (kv.Key.StartsWith("rozmowa.")) s.oldSessions[kv.Key.Substring(8)] = kv.Value;
            }
            if (Proto.NormalizeCode(s.Code).Length != 12 || string.IsNullOrEmpty(s.Id))
            {
                if (Proto.NormalizeCode(s.Code).Length != 12) s.Code = Proto.NewCode();
                s.Id = Guid.NewGuid().ToString("N"); // po nim klient poznaje serwer, gdy zmieni się adres
                s.Save();
            }
            return s;
        }

        public void Save()
        {
            lock (sync)
            {
                var l = new List<KeyValuePair<string, string>>();
                Action<string, string> add = (k, v) => l.Add(new KeyValuePair<string, string>(k, v));
                add("id", Id); add("kod", Code); add("claude", ClaudePath); add("model", Model); add("jezyk", Language); add("programy", AllowExec ? "1" : "0"); add("autostart", Autostart ? "1" : "0");
                foreach (var kv in oldSessions) add("rozmowa." + kv.Key, kv.Value);
                Ini.Save("serwer.ini", l);
            }
        }

        public string TakeOldSession(string pc)
        {
            lock (sync)
            {
                string v;
                if (!oldSessions.TryGetValue(pc, out v)) return "";
                oldSessions.Remove(pc);
                return v;
            }
        }
    }

    public class ServerCore
    {
        public readonly Settings Settings = Settings.Load();
        public event Action<string> Log = delegate { };
        public event Action ClientsChanged = delegate { };
        public event Action BooksChanged = delegate { };
        readonly Dictionary<string, Book> books = new Dictionary<string, Book>(StringComparer.OrdinalIgnoreCase);
        volatile List<AgentModel> models = new List<AgentModel> {
            new AgentModel { Id = "", Name = L.T("Domyślny konta") } }; // do czasu pobrania listy z Claude
        readonly List<ClientSession> clients = new List<ClientSession>();
        TcpListener tcp;
        UdpClient udp;
        volatile byte[] psk;

        public List<ClientSession> Clients { get { lock (clients) return clients.ToList(); } }
        public void Write(string s) { Log(s); }

        public readonly Updater Updater;

        public static string SavedLanguage()
        {
            foreach (var kv in Ini.Load("serwer.ini")) if (kv.Key == "jezyk") return kv.Value;
            return "";
        }

        public ServerCore()
        {
            Updater = new Updater(Write);
            if (!Directory.Exists(Book.Root)) return;
            foreach (var d in Directory.GetDirectories(Book.Root, "PC-*")) BookOf(Path.GetFileName(d).Substring(3));
        }

        public List<Book> Books { get { lock (books) return books.Values.OrderBy(b => b.Name).ToList(); } }

        Book BookOf(string pc)
        {
            lock (books)
            {
                Book b;
                if (!books.TryGetValue(pc, out b)) books[pc] = b = new Book(this, pc);
                return b;
            }
        }

        public Msg ModelsMsg()
        {
            return new Msg("models").Set("list", string.Join("\n", models.Select(m => m.Id + "\t" + m.Name)));
        }

        public void SetModels(List<AgentModel> l)
        {
            if (l.Count == 0) return;
            models = l;
            foreach (var b in Books) b.SendModels();
        }

        public static string WorkRoot
        {
            get
            {
                string home = Environment.GetEnvironmentVariable("AGENTXP_HOME");
                return Path.Combine(string.IsNullOrEmpty(home)
                    ? Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments) : home, "AgentXP");
            }
        }

        public static string WorkspaceOf(string pc) { return Path.Combine(WorkRoot, "PC-" + pc); }

        public void Start()
        {
            psk = Proto.KeyFromCode(Settings.Code);
            tcp = new TcpListener(IPAddress.Any, Proto.Port);
            tcp.ExclusiveAddressUse = true;
            tcp.Start();
            Spawn(AcceptLoop);
            try
            {
                udp = new UdpClient(new IPEndPoint(IPAddress.Any, Proto.Port));
                Spawn(DiscoveryLoop);
            }
            catch (SocketException e) { Log(L.F("Automatyczne wyszukiwanie nie działa ({0}). Na starym komputerze wpisz adres IP.", e.Message)); }
            Spawn(PingLoop);
            Log(L.T("Serwer działa i czeka na połączenie."));
        }

        public void Stop()
        {
            if (tcp != null) tcp.Stop();
            if (udp != null) udp.Close();
            foreach (var c in Clients) c.Close();
        }

        public void ChangeCode()
        {
            Settings.Code = Proto.NewCode();
            Settings.Save();
            psk = Proto.KeyFromCode(Settings.Code);
            foreach (var c in Clients) c.Close();
            Log(L.T("Nowy kod parowania. Stare komputery trzeba sparować ponownie."));
        }

        static void Spawn(ThreadStart a) { new Thread(a) { IsBackground = true }.Start(); }

        void AcceptLoop()
        {
            while (true)
            {
                TcpClient c;
                try { c = tcp.AcceptTcpClient(); }
                catch (SocketException) { return; }
                catch (ObjectDisposedException) { return; }
                catch (InvalidOperationException) { return; }
                Spawn(() => Serve(c));
            }
        }

        void DiscoveryLoop()
        {
            // Tylko nazwa i adres. Bez kodu parowania serwer nic więcej nie powie.
            byte[] reply = Encoding.UTF8.GetBytes(Proto.Announce + Proto.Port + "|" + Settings.Id + "|" + Environment.MachineName);
            while (true)
            {
                try
                {
                    var from = new IPEndPoint(IPAddress.Any, 0);
                    byte[] d = udp.Receive(ref from);
                    if (Encoding.ASCII.GetString(d) == Proto.Discover) udp.Send(reply, reply.Length, from);
                }
                catch (ObjectDisposedException) { return; }
                catch (SocketException e)
                {
                    if (e.SocketErrorCode == SocketError.Interrupted) return;
                    Thread.Sleep(100); // np. ICMP "port unreachable" po poprzedniej odpowiedzi
                }
            }
        }

        void PingLoop()
        {
            while (true)
            {
                Thread.Sleep(Proto.PingMs);
                foreach (var c in Clients) c.Post(new Msg("ping"));
            }
        }

        void Serve(TcpClient t)
        {
            string ip = "?";
            ClientSession s = null;
            try
            {
                ip = ((IPEndPoint)t.Client.RemoteEndPoint).Address.ToString();
                var ch = Proto.Handshake(t, psk, true);
                var hello = ch.Receive();
                if (hello.Type != "hello") return;
                byte[] newer = App.Newer(App.Version, hello.Str("app")) ? Updater.ClientExe() : null;
                var update = newer == null ? null : new Msg("update").Set("version", App.Version).Set("data", newer);
                if (hello.Num("proto") != Proto.Version)
                {
                    // Początek rozmowy (hello, update) musi zostać taki sam we wszystkich wersjach, inaczej klient się nie zaktualizuje.
                    Log(L.F("Na komputerze {0} ({1}) jest inna wersja programu.", hello.Str("name"), ip) + " "
                        + (update == null ? L.T("Skopiuj tam aktualny AgentXP-Klient.exe.") : L.T("Wysyłam mu nową.")));
                    ch.Send(new Msg("hello").Set("proto", Proto.Version).Set("app", App.Version).Set("name", Environment.MachineName));
                    if (update != null) { ch.Send(update); ch.Receive(); } // czekamy, aż klient odbierze i się rozłączy
                    return;
                }
                ch.SetReadTimeout(Proto.ReadTimeoutMs);
                s = new ClientSession(this, ch, hello, ip);
                // Powitanie musi wyjść przed wpisem na listę, żeby nie wyprzedził go ping.
                s.Post(new Msg("hello").Set("proto", Proto.Version).Set("app", App.Version).Set("id", Settings.Id).Set("name", Environment.MachineName));
                List<ClientSession> old;
                lock (clients)
                {
                    old = clients.Where(c => c.Name == s.Name).ToList();
                    foreach (var o in old) clients.Remove(o);
                    clients.Add(s);
                }
                foreach (var o in old) o.Close();
                Log(L.F("Połączono: {0}", s.Name + " (" + s.Os + ", " + ip + ")"));
                s.Book = BookOf(s.Name);
                s.Book.Connect(s);
                if (update != null) s.Post(update);
                ClientsChanged();
                BooksChanged();
                s.ReadLoop();
            }
            catch (CryptographicException) { Log(L.F("Odrzucono połączenie z {0}: zły kod parowania.", ip)); }
            catch (Exception e) { if (s != null) Log(L.F("Rozłączono: {0}", s.Name + " (" + e.Message + ")")); }
            finally
            {
                if (s != null)
                {
                    s.Close();
                    lock (clients) clients.Remove(s);
                    ClientsChanged();
                }
                t.Close();
            }
        }
    }

    /// Jeden podłączony stary komputer.
    public class ClientSession
    {
        class Pending { public string Thread; public readonly ManualResetEvent Done = new ManualResetEvent(false); public volatile Msg Reply; }

        public readonly ServerCore Server;
        public readonly string Name, Ip;
        public string Os, Shares = "";
        public int Ansi, Oem;
        readonly Channel ch;
        readonly ConcurrentDictionary<string, Pending> pending = new ConcurrentDictionary<string, Pending>();
        readonly BlockingCollection<Msg> outbox = new BlockingCollection<Msg>();
        public Book Book;
        public volatile Action<Msg> Frame; // otwarte okno podglądu ekranu
        volatile bool closed;
        int nextId;

        public bool Closed { get { return closed; } }

        public ClientSession(ServerCore server, Channel c, Msg hello, string ip)
        {
            Server = server; ch = c; Ip = ip;
            var safe = new string(hello.Str("name").Select(x => char.IsLetterOrDigit(x) || x == '-' || x == '_' ? x : '_').ToArray());
            Name = safe == "" ? "PC" : safe.Length > 40 ? safe.Substring(0, 40) : safe;
            SetInfo(hello);
            Directory.CreateDirectory(Workspace);
            new Thread(SendLoop) { IsBackground = true }.Start();
        }

        public string Workspace { get { return ServerCore.WorkspaceOf(Name); } }

        void SetInfo(Msg m)
        {
            Os = m.Str("os"); Shares = m.Str("shares");
            Ansi = ValidCodePage((int)m.Num("ansi"), 1250);
            Oem = ValidCodePage((int)m.Num("oem"), 852);
        }

        static int ValidCodePage(int cp, int fallback)
        {
            try { Encoding.GetEncoding(cp); return cp == 0 ? fallback : cp; }
            catch (ArgumentException) { return fallback; }
            catch (NotSupportedException) { return fallback; }
        }

        public void ReadLoop()
        {
            while (true)
            {
                var m = ch.Receive();
                switch (m.Type)
                {
                    case "res":
                        Pending p;
                        if (pending.TryRemove(m.Str("id"), out p)) { p.Reply = m; p.Done.Set(); }
                        break;
                    case "info": SetInfo(m); break;
                    case "pong": break;
                    case "explain": Explain(m); break;
                    case "frame": { var f = Frame; if (f != null) f(m); break; }
                    default: Book.Handle(m, ChatPanel.FromPc, Post); break;
                }
            }
        }

        void Explain(Msg m)
        {
            new Thread(() =>
            {
                string r = "";
                try
                {
                    string exe = Claude.Find(Server.Settings.ClaudePath);
                    if (exe != null) r = Claude.Explain(exe, Os, m.Str("text"), m.Str("lang"));
                }
                catch (Exception e) { Server.Write(e.Message); }
                Post(new Msg("explained").Set("id", m.Str("id")).Set("text", r));
            }) { IsBackground = true }.Start();
        }

        /// Wysyła w tle, w kolejności wywołań. Nie czeka na sieć, więc można wołać pod blokadą.
        public void Post(Msg m)
        {
            if (closed) return;
            try { outbox.Add(m); } catch (InvalidOperationException) { }
        }

        void SendLoop()
        {
            try { foreach (var m in outbox.GetConsumingEnumerable()) ch.Send(m); }
            catch (Exception) { ch.Close(); } // ReadLoop zauważy to i posprząta
        }

        /// Wykonuje operację na starym komputerze i czeka na wynik (także na zgodę użytkownika).
        public Msg Call(string thread, Msg q)
        {
            string id = Interlocked.Increment(ref nextId).ToString();
            var p = new Pending { Thread = thread };
            pending[id] = p;
            Pending gone;
            Post(q.Set("id", id).Set("thread", thread));
            if (closed) { pending.TryRemove(id, out gone); throw new IOException("Stary komputer jest rozłączony."); }
            if (!p.Done.WaitOne(TimeSpan.FromMinutes(40))) { pending.TryRemove(id, out gone); throw new IOException("Stary komputer nie odpowiedział."); }
            if (p.Reply == null) throw new IOException("Przerwano operację.");
            if (p.Reply.Num("ok") != 1) throw new IOException(p.Reply.Str("error"));
            return p.Reply;
        }

        /// Przerywa operacje jednego wątku rozmowy (null = wszystkich).
        void ReleasePending(string thread)
        {
            foreach (var kv in pending)
            {
                Pending p;
                if ((thread == null || kv.Value.Thread == thread) && pending.TryRemove(kv.Key, out p)) p.Done.Set();
            }
        }

        public void Cancel(string thread)
        {
            Post(new Msg("cancel").Set("thread", thread));
            ReleasePending(thread);
        }

        public void Close()
        {
            if (closed) return;
            closed = true;
            outbox.CompleteAdding();
            ch.Close();
            ReleasePending(null);
            if (Book != null) Book.Disconnect(this);
        }
    }
}
