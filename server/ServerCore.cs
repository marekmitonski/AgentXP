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
        public string Code, ClaudePath = "", Model = "";
        public bool AllowExec;
        readonly Dictionary<string, string> sessions = new Dictionary<string, string>();
        readonly object sync = new object();

        public static Settings Load()
        {
            var s = new Settings();
            foreach (var kv in Ini.Load("serwer.ini"))
            {
                if (kv.Key == "kod") s.Code = kv.Value;
                else if (kv.Key == "claude") s.ClaudePath = kv.Value;
                else if (kv.Key == "model") s.Model = kv.Value;
                else if (kv.Key == "programy") s.AllowExec = kv.Value == "1";
                else if (kv.Key.StartsWith("rozmowa.")) s.sessions[kv.Key.Substring(8)] = kv.Value;
            }
            if (Proto.NormalizeCode(s.Code).Length != 12) { s.Code = Proto.NewCode(); s.Save(); }
            return s;
        }

        public void Save()
        {
            lock (sync)
            {
                var l = new List<KeyValuePair<string, string>>();
                Action<string, string> add = (k, v) => l.Add(new KeyValuePair<string, string>(k, v));
                add("kod", Code); add("claude", ClaudePath); add("model", Model); add("programy", AllowExec ? "1" : "0");
                foreach (var kv in sessions) add("rozmowa." + kv.Key, kv.Value);
                Ini.Save("serwer.ini", l);
            }
        }

        public string GetSession(string pc) { lock (sync) { string v; return sessions.TryGetValue(pc, out v) ? v : ""; } }

        public void SetSession(string pc, string id)
        {
            lock (sync)
            {
                if (GetSession(pc) == id) return;
                if (id == "") sessions.Remove(pc); else sessions[pc] = id;
                Save();
            }
        }
    }

    public class ServerCore
    {
        public readonly Settings Settings = Settings.Load();
        public event Action<string> Log = delegate { };
        public event Action ClientsChanged = delegate { };
        readonly List<ClientSession> clients = new List<ClientSession>();
        TcpListener tcp;
        UdpClient udp;
        volatile byte[] psk;

        public List<ClientSession> Clients { get { lock (clients) return clients.ToList(); } }
        public void Write(string s) { Log(s); }

        public static string WorkRoot
        {
            get
            {
                string home = Environment.GetEnvironmentVariable("AGENTXP_HOME");
                return Path.Combine(string.IsNullOrEmpty(home)
                    ? Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments) : home, "AgentXP");
            }
        }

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
            catch (SocketException e) { Log("Automatyczne wyszukiwanie nie działa (" + e.Message + "). Na starym komputerze wpisz adres IP."); }
            Spawn(PingLoop);
            Log("Serwer działa i czeka na połączenie.");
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
            Log("Nowy kod parowania. Stare komputery trzeba sparować ponownie.");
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
            byte[] reply = Encoding.UTF8.GetBytes(Proto.Announce + Proto.Port);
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
                foreach (var c in Clients) c.TrySend(new Msg("ping"));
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
                ch.SetReadTimeout(Proto.ReadTimeoutMs);
                s = new ClientSession(this, ch, hello, ip);
                // Powitanie musi wyjść przed wpisem na listę, żeby nie wyprzedził go ping.
                ch.Send(new Msg("hello").Set("name", Environment.MachineName)
                    .Set("resumed", Settings.GetSession(s.Name) != "" ? 1 : 0));
                List<ClientSession> old;
                lock (clients)
                {
                    old = clients.Where(c => c.Name == s.Name).ToList();
                    foreach (var o in old) clients.Remove(o);
                    clients.Add(s);
                }
                foreach (var o in old) o.Close();
                Log("Połączono: " + s.Name + " (" + s.Os + ", " + ip + ")");
                ClientsChanged();
                s.ReadLoop();
            }
            catch (CryptographicException) { Log("Odrzucono połączenie z " + ip + ": zły kod parowania."); }
            catch (Exception e) { if (s != null) Log("Rozłączono: " + s.Name + " (" + e.Message + ")"); }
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
        class Pending { public readonly ManualResetEvent Done = new ManualResetEvent(false); public volatile Msg Reply; }

        public readonly ServerCore Server;
        public readonly string Name, Ip;
        public string Os, Shares = "";
        public int Ansi, Oem;
        readonly Channel ch;
        readonly ConcurrentDictionary<string, Pending> pending = new ConcurrentDictionary<string, Pending>();
        readonly AgentRunner agent;
        volatile bool closed;
        int nextId, busy;

        public bool Closed { get { return closed; } }

        public ClientSession(ServerCore server, Channel c, Msg hello, string ip)
        {
            Server = server; ch = c; Ip = ip;
            var safe = new string(hello.Str("name").Select(x => char.IsLetterOrDigit(x) || x == '-' || x == '_' ? x : '_').ToArray());
            Name = safe == "" ? "PC" : safe.Length > 40 ? safe.Substring(0, 40) : safe;
            SetInfo(hello);
            Directory.CreateDirectory(Workspace);
            agent = new AgentRunner(this);
        }

        // Przedrostek omija nazwy zastrzeżone w Windows, np. komputer o nazwie "CON".
        public string Workspace { get { return Path.Combine(ServerCore.WorkRoot, "PC-" + Name); } }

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
                    case "chat": StartChat(m.Str("text")); break;
                    case "stop": agent.Stop(); ReleasePending(); break;
                    case "new": if (busy == 0) Server.Settings.SetSession(Name, ""); break;
                }
            }
        }

        void StartChat(string text)
        {
            if (Interlocked.CompareExchange(ref busy, 1, 0) != 0) return;
            Server.Write(Name + " pisze: " + (text.Length > 200 ? text.Substring(0, 200) + "..." : text).Replace("\r\n", " ").Replace('\n', ' '));
            new Thread(() =>
            {
                try { agent.Run(text); }
                catch (Exception e) { Text("error", "Błąd serwera: " + e.Message + "\n"); Server.Write("Błąd: " + e); }
                finally
                {
                    Interlocked.Exchange(ref busy, 0);
                    TrySend(new Msg("done"));
                }
            }) { IsBackground = true }.Start();
        }

        public void Text(string kind, string text) { TrySend(new Msg("text").Set("kind", kind).Set("text", text)); }

        public bool TrySend(Msg m)
        {
            if (closed) return false;
            try { ch.Send(m); return true; }
            catch (Exception) { ch.Close(); return false; }
        }

        /// Wykonuje operację na starym komputerze i czeka na wynik (także na zgodę użytkownika).
        public Msg Call(Msg q)
        {
            string id = Interlocked.Increment(ref nextId).ToString();
            var p = new Pending();
            pending[id] = p;
            Pending gone;
            if (!TrySend(q.Set("id", id)) || closed) { pending.TryRemove(id, out gone); throw new IOException("Stary komputer jest rozłączony."); }
            if (!p.Done.WaitOne(TimeSpan.FromMinutes(40))) { pending.TryRemove(id, out gone); throw new IOException("Stary komputer nie odpowiedział."); }
            if (p.Reply == null) throw new IOException("Przerwano operację.");
            if (p.Reply.Num("ok") != 1) throw new IOException(p.Reply.Str("error"));
            return p.Reply;
        }

        void ReleasePending()
        {
            foreach (var k in pending.Keys) { Pending p; if (pending.TryRemove(k, out p)) p.Done.Set(); }
        }

        public void Close()
        {
            if (closed) return;
            closed = true;
            ch.Close();
            agent.Stop();
            ReleasePending();
        }
    }
}
