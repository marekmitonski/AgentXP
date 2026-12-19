// Wspólny kod klienta i serwera. Musi się kompilować pod .NET 2.0 (Windows XP),
// więc: bez LINQ, bez async i bez metod dodanych dopiero w dodatkach SP1/SP2.
using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;

namespace AgentXP
{
    public static class Proto
    {
        public const int Port = 47800;             // TCP (praca) i UDP (wyszukiwanie)
        public const int Version = 3;              // klient i serwer muszą mieć tę samą
        public const string Discover = "AGENTXP-DISCOVER1";
        public const string Announce = "AGENTXP-SERVER1|"; // port|id|nazwa
        public const int Chunk = 1024 * 1024;      // porcja przy przesyłaniu plików
        public const int MaxFrame = 16 * 1024 * 1024;
        public const int MaxFirstFrame = 64 * 1024; // zanim druga strona udowodni, że zna kod
        public const int PingMs = 20000;
        public const int ReadTimeoutMs = 70000;

        static readonly byte[] Magic = Encoding.ASCII.GetBytes("AXP1");
        const string Alphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789"; // 32 znaki, bez I O 0 1

        public static string NewCode()
        {
            byte[] r = RandomBytes(12);
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < 12; i++)
            {
                if (i > 0 && i % 4 == 0) sb.Append('-');
                sb.Append(Alphabet[r[i] & 31]);
            }
            return sb.ToString();
        }

        public static string NormalizeCode(string code)
        {
            StringBuilder sb = new StringBuilder();
            foreach (char c in (code ?? "").ToUpperInvariant())
                if (Alphabet.IndexOf(c) >= 0) sb.Append(c);
            return sb.ToString();
        }

        public static byte[] KeyFromCode(string code)
        {
            byte[] salt = Encoding.ASCII.GetBytes("AgentXP-pairing-v1");
            return new Rfc2898DeriveBytes(NormalizeCode(code), salt, 20000).GetBytes(32);
        }

        public static byte[] RandomBytes(int n)
        {
            byte[] b = new byte[n];
            new RNGCryptoServiceProvider().GetBytes(b);
            return b;
        }

        public static byte[] ReadExact(Stream s, int n)
        {
            byte[] b = new byte[n];
            int got = 0;
            while (got < n)
            {
                int r = s.Read(b, got, n - got);
                if (r <= 0) throw new EndOfStreamException("Połączenie zostało zamknięte.");
                got += r;
            }
            return b;
        }

        /// Wymiana losowych liczb i wyprowadzenie kluczy sesji. Samo uwierzytelnienie następuje
        /// przy pierwszej ramce: bez poprawnego kodu nie da się policzyć jej podpisu.
        public static Channel Handshake(TcpClient tcp, byte[] psk, bool isServer)
        {
            tcp.NoDelay = true;
            tcp.SendTimeout = 60000;
            tcp.ReceiveTimeout = 15000;
            NetworkStream s = tcp.GetStream();
            byte[] mine = RandomBytes(16);
            s.Write(Magic, 0, 4);
            s.Write(mine, 0, 16);
            byte[] m = ReadExact(s, 4);
            for (int i = 0; i < 4; i++)
                if (m[i] != Magic[i]) throw new IOException("Po drugiej stronie nie ma programu AgentXP.");
            byte[] theirs = ReadExact(s, 16);
            byte[] cn = isServer ? theirs : mine, sn = isServer ? mine : theirs;
            byte[] c2sE = Derive(psk, "c2s-enc", cn, sn), c2sM = Derive(psk, "c2s-mac", cn, sn);
            byte[] s2cE = Derive(psk, "s2c-enc", cn, sn), s2cM = Derive(psk, "s2c-mac", cn, sn);
            return isServer ? new Channel(tcp, s2cE, s2cM, c2sE, c2sM) : new Channel(tcp, c2sE, c2sM, s2cE, s2cM);
        }

        static byte[] Derive(byte[] psk, string label, byte[] cn, byte[] sn)
        {
            List<byte> d = new List<byte>(Encoding.ASCII.GetBytes(label));
            d.AddRange(cn);
            d.AddRange(sn);
            return new HMACSHA256(psk).ComputeHash(d.ToArray());
        }
    }

    /// Komunikat: typ + nazwane pola.
    public class Msg
    {
        public readonly string Type;
        readonly Dictionary<string, byte[]> f = new Dictionary<string, byte[]>();

        public Msg(string type) { Type = type; }
        public Msg Set(string k, byte[] v) { f[k] = v; return this; }
        public Msg Set(string k, string v) { f[k] = Encoding.UTF8.GetBytes(v ?? ""); return this; }
        public Msg Set(string k, long v) { return Set(k, v.ToString(System.Globalization.CultureInfo.InvariantCulture)); }
        public byte[] Bytes(string k) { byte[] b; return f.TryGetValue(k, out b) ? b : new byte[0]; }
        public string Str(string k) { return Encoding.UTF8.GetString(Bytes(k)); }
        public long Num(string k)
        {
            long v;
            return long.TryParse(Str(k), System.Globalization.NumberStyles.AllowLeadingSign,
                System.Globalization.CultureInfo.InvariantCulture, out v) ? v : 0;
        }

        public byte[] Pack()
        {
            MemoryStream ms = new MemoryStream();
            BinaryWriter w = new BinaryWriter(ms, Encoding.UTF8);
            w.Write(Type);
            w.Write(f.Count);
            foreach (KeyValuePair<string, byte[]> kv in f)
            {
                w.Write(kv.Key);
                w.Write(kv.Value.Length);
                w.Write(kv.Value);
            }
            w.Flush();
            return ms.ToArray();
        }

        public static Msg Unpack(byte[] data)
        {
            BinaryReader r = new BinaryReader(new MemoryStream(data), Encoding.UTF8);
            Msg m = new Msg(r.ReadString());
            int n = r.ReadInt32();
            for (int i = 0; i < n; i++)
            {
                string k = r.ReadString();
                int len = r.ReadInt32();
                if (len < 0 || len > data.Length) throw new IOException("Uszkodzony komunikat.");
                m.f[k] = r.ReadBytes(len);
            }
            return m;
        }
    }

    /// Szyfrowany kanał: AES-256-CBC + HMAC-SHA256 (podpis obejmuje numer kolejny ramki).
    public class Channel
    {
        readonly TcpClient tcp;
        readonly NetworkStream s;
        readonly byte[] encOut, encIn;
        readonly HMACSHA256 macOut, macIn;
        readonly object sendLock = new object();
        long seqOut, seqIn;

        internal Channel(TcpClient t, byte[] eo, byte[] mo, byte[] ei, byte[] mi)
        {
            tcp = t;
            s = t.GetStream();
            encOut = eo; encIn = ei;
            macOut = new HMACSHA256(mo);
            macIn = new HMACSHA256(mi);
        }

        static byte[] Crypt(byte[] key, byte[] iv, byte[] data, int off, int len, bool encrypt)
        {
            RijndaelManaged aes = new RijndaelManaged();
            aes.KeySize = 256;
            aes.BlockSize = 128;
            aes.Mode = CipherMode.CBC;
            aes.Padding = PaddingMode.PKCS7;
            using (ICryptoTransform t = encrypt ? aes.CreateEncryptor(key, iv) : aes.CreateDecryptor(key, iv))
                return t.TransformFinalBlock(data, off, len);
        }

        static byte[] Mac(HMACSHA256 h, long seq, byte[] iv, byte[] body, int off, int len)
        {
            byte[] sb = BitConverter.GetBytes(seq);
            h.Initialize();
            h.TransformBlock(sb, 0, 8, sb, 0);
            h.TransformBlock(iv, 0, 16, iv, 0);
            h.TransformFinalBlock(body, off, len);
            return h.Hash;
        }

        // Ramka: długość(4) | IV(16) | szyfrogram | podpis(32)
        public void Send(Msg m)
        {
            byte[] plain = m.Pack();
            lock (sendLock)
            {
                byte[] iv = Proto.RandomBytes(16);
                byte[] ct = Crypt(encOut, iv, plain, 0, plain.Length, true);
                byte[] mac = Mac(macOut, seqOut++, iv, ct, 0, ct.Length);
                byte[] frame = new byte[4 + 16 + ct.Length + 32];
                BitConverter.GetBytes(16 + ct.Length + 32).CopyTo(frame, 0);
                iv.CopyTo(frame, 4);
                ct.CopyTo(frame, 20);
                mac.CopyTo(frame, 20 + ct.Length);
                s.Write(frame, 0, frame.Length);
            }
        }

        /// Wywoływać tylko z jednego wątku.
        public Msg Receive()
        {
            int len = BitConverter.ToInt32(Proto.ReadExact(s, 4), 0);
            if (len < 64 || len > (seqIn == 0 ? Proto.MaxFirstFrame : Proto.MaxFrame))
                throw new IOException("Nieprawidłowa ramka.");
            byte[] b = Proto.ReadExact(s, len);
            byte[] iv = new byte[16];
            Array.Copy(b, iv, 16);
            int ctLen = len - 48;
            byte[] mac = Mac(macIn, seqIn, iv, b, 16, ctLen);
            int diff = 0;
            for (int i = 0; i < 32; i++) diff |= mac[i] ^ b[16 + ctLen + i];
            if (diff != 0) throw new CryptographicException("Zły kod parowania.");
            seqIn++;
            return Msg.Unpack(Crypt(encIn, iv, b, 16, ctLen, false));
        }

        public void SetReadTimeout(int ms) { tcp.ReceiveTimeout = ms; }
        public void Close() { try { tcp.Close(); } catch { } }
    }

    /// Rozpoznawanie kodowania: BOM, potem ścisłe UTF-8, na końcu strona kodowa starego systemu.
    public static class TextCodec
    {
        public static bool LooksBinary(byte[] b)
        {
            if (b.Length >= 2 && ((b[0] == 0xFF && b[1] == 0xFE) || (b[0] == 0xFE && b[1] == 0xFF))) return false;
            int n = Math.Min(b.Length, 8192);
            for (int i = 0; i < n; i++) if (b[i] == 0) return true;
            return false;
        }

        public static Encoding Detect(byte[] b, int ansiCodePage)
        {
            if (b.Length >= 3 && b[0] == 0xEF && b[1] == 0xBB && b[2] == 0xBF) return new UTF8Encoding(true);
            if (b.Length >= 2 && b[0] == 0xFF && b[1] == 0xFE) return new UnicodeEncoding(false, true);
            if (b.Length >= 2 && b[0] == 0xFE && b[1] == 0xFF) return new UnicodeEncoding(true, true);
            try { new UTF8Encoding(false, true).GetString(b); return new UTF8Encoding(false); }
            catch (ArgumentException) { return Encoding.GetEncoding(ansiCodePage); }
        }

        public static string Decode(byte[] b, Encoding e)
        {
            int skip = e.GetPreamble().Length;
            if (skip > b.Length) skip = 0;
            return e.GetString(b, skip, b.Length - skip);
        }

        /// Rzuca wyjątek zamiast po cichu zamieniać znaki na "?".
        public static byte[] Encode(string text, Encoding e)
        {
            byte[] pre = e.GetPreamble();
            byte[] body;
            try
            {
                body = Encoding.GetEncoding(e.CodePage, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback).GetBytes(text);
            }
            catch (EncoderFallbackException)
            {
                throw new IOException("Tekst zawiera znaki, których nie ma w kodowaniu " + e.WebName + ".");
            }
            byte[] r = new byte[pre.Length + body.Length];
            pre.CopyTo(r, 0);
            body.CopyTo(r, pre.Length);
            return r;
        }
    }

    /// Prosty plik ustawień klucz=wartość; klucz może się powtarzać.
    public static class Ini
    {
        public static string Dir
        {
            get
            {
                string d = Environment.GetEnvironmentVariable("AGENTXP_HOME");
                if (string.IsNullOrEmpty(d))
                    d = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "AgentXP");
                Directory.CreateDirectory(d);
                return d;
            }
        }

        public static List<KeyValuePair<string, string>> Load(string name)
        {
            List<KeyValuePair<string, string>> r = new List<KeyValuePair<string, string>>();
            string p = Path.Combine(Dir, name);
            if (!File.Exists(p)) return r;
            foreach (string line in File.ReadAllLines(p, Encoding.UTF8))
            {
                int i = line.IndexOf('=');
                if (i > 0) r.Add(new KeyValuePair<string, string>(line.Substring(0, i), line.Substring(i + 1)));
            }
            return r;
        }

        public static void Save(string name, List<KeyValuePair<string, string>> items)
        {
            StringBuilder sb = new StringBuilder();
            foreach (KeyValuePair<string, string> kv in items)
                sb.Append(kv.Key).Append('=').Append(kv.Value).Append("\r\n");
            File.WriteAllText(Path.Combine(Dir, name), sb.ToString(), Encoding.UTF8);
        }
    }
}
