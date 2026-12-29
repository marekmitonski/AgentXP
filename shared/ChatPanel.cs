// Panel rozmów, wspólny dla okna klienta i serwera: lista wątków, wybór modelu i treść rozmowy.
// Sam niczego nie przechowuje. Wysyła komunikaty przez Post i pokazuje to, co przyśle serwer (Receive).
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace AgentXP
{
    public delegate bool MsgSender(Msg m);

    /// Jeden wątek na liście wysyłanej przez serwer.
    public class ThreadInfo
    {
        public string Id, Title, Model, Time;
        public bool Busy, Asks;   // Asks: agent czeka na odpowiedź
        public int Undo;          // ile zmian można cofnąć

        public Msg Pack()
        {
            return new Msg("t").Set("id", Id).Set("title", Title).Set("model", Model).Set("time", Time).Set("busy", Busy ? 1 : 0)
                .Set("asks", Asks ? 1 : 0).Set("undo", Undo);
        }

        public static ThreadInfo Unpack(Msg m)
        {
            ThreadInfo t = new ThreadInfo();
            t.Id = m.Str("id"); t.Title = m.Str("title"); t.Model = m.Str("model"); t.Time = m.Str("time");
            t.Busy = m.Num("busy") == 1;
            t.Asks = m.Num("asks") == 1;
            t.Undo = (int)m.Num("undo");
            return t;
        }
    }

    public class ChatPanel : UserControl
    {
        public const string FromPc = "pc", FromServer = "serwer";

        class ModelItem
        {
            public string Id, Label;
            public override string ToString() { return Label; }
        }

        public delegate Image SnipHandler();
        public SnipHandler TakeSnip;                  // zaznaczanie fragmentu ekranu (tylko klient)
        public MsgSender Post;
        public readonly Panel Extra = new Panel();    // miejsce pod listą wątków na rzeczy danego programu
        public event MethodInvoker AnswerReady;

        readonly string me;                           // z którego komputera pisze to okno
        readonly ListView list = new ListView();
        readonly ComboBox model = new ComboBox();
        readonly RichTextBox chat = new RichTextBox();
        readonly PasteBox input = new PasteBox();
        readonly FlowLayoutPanel strip = new FlowLayoutPanel(); // obrazy czekające na wysłanie
        readonly Button snip = new Button();
        readonly ToolTip tip = new ToolTip();
        readonly Button notes = new Button(), undo = new Button(), more = new Button();
        readonly FlowLayoutPanel answers = new FlowLayoutPanel(); // gotowe odpowiedzi na pytanie agenta
        readonly Label progress = new Label();                    // "Agent pracuje... 0:42 · Czytam: C:\..."
        readonly Timer ticker = new Timer();
        readonly Dictionary<string, DateTime> busySince = new Dictionary<string, DateTime>();
        string activity = "";
        DateTime lastEvent;
        int dots;
        Msg question;                                             // pytanie w bieżącym wątku albo null
        string notesText = "";
        readonly Button fresh = new Button(), rename = new Button(), remove = new Button(), send = new Button(), stop = new Button();
        readonly Font bold;

        readonly List<ThreadInfo> threads = new List<ThreadInfo>();
        readonly List<ModelItem> models = new List<ModelItem>();
        readonly Dictionary<string, bool> unread = new Dictionary<string, bool>();
        readonly Dictionary<string, List<byte[]>> pictures = new Dictionary<string, List<byte[]>>(); // niewysłane, osobno dla wątków
        readonly List<KeyValuePair<int, string>> shown = new List<KeyValuePair<int, string>>();       // miniatury: pozycja w tekście i plik
        readonly Dictionary<string, string> drafts = new Dictionary<string, string>();
        string current = "", lastKind = "", speaker; // speaker: kto ma już nagłówek po ostatniej wiadomości
        bool online, updating, atLineStart = true;
        bool loaded, waiting;                         // treść bieżącego wątku: pokazana / zamówiona

        [DllImport("user32.dll")]
        static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, IntPtr l);

        const AnchorStyles TL = AnchorStyles.Top | AnchorStyles.Left;
        const AnchorStyles TR = AnchorStyles.Top | AnchorStyles.Right;
        const AnchorStyles BL = AnchorStyles.Bottom | AnchorStyles.Left;
        const AnchorStyles BR = AnchorStyles.Bottom | AnchorStyles.Right;

        public string Current { get { return current; } }

        readonly Panel right = new Panel();
        bool canSnip, progressOn, moreOn, answersOn, stripOn; // Visible kłamie, gdy okno jest schowane

        public ChatPanel(string origin, Font font, int extraHeight)
        {
            me = origin;
            Font = font;
            bold = new Font(font, FontStyle.Bold);
            Size = new Size(860, 520);

            Panel left = new Panel();
            left.Size = new Size(260, 520);
            right.Size = new Size(600, 520);
            Extra.Size = new Size(260, extraHeight);

            Label l = new Label();
            l.Text = L.T("Rozmowy:"); l.AutoSize = true; l.Location = new Point(10, 4);
            left.Controls.Add(l);
            int bottom = 520 - extraHeight;
            Place(list, "", 10, 26, 244, bottom - 26 - 34, TL | BR);
            list.View = View.Details;
            list.FullRowSelect = true;
            list.HideSelection = false;
            list.MultiSelect = false;
            list.ShowItemToolTips = true;
            list.HeaderStyle = ColumnHeaderStyle.None;
            list.Columns.Add("Rozmowa", 148);
            list.Columns.Add(L.T("Stan"), 74);
            list.SelectedIndexChanged += delegate
            {
                if (!updating && list.SelectedItems.Count > 0) Open((string)list.SelectedItems[0].Tag);
            };
            list.DoubleClick += delegate { Rename(); };
            Place(fresh, L.T("Nowa"), 10, bottom - 30, 70, 25, BL);
            Place(rename, L.T("Zmień nazwę"), 84, bottom - 30, 104, 25, BL);
            Place(remove, L.T("Usuń"), 192, bottom - 30, 62, 25, BL);
            fresh.Click += delegate { Send(new Msg("new")); input.Focus(); };
            rename.Click += delegate { Rename(); };
            remove.Click += delegate { Remove(); };
            Extra.Location = new Point(0, bottom);
            Extra.Anchor = BL | AnchorStyles.Right;
            left.Controls.AddRange(new Control[] { list, fresh, rename, remove, Extra });

            l = new Label();
            l.Text = "Model:"; l.AutoSize = true; l.Location = new Point(8, 6);
            right.Controls.Add(l);
            Place(model, "", 56, 2, 270, 23, TL | AnchorStyles.Right);
            model.DropDownStyle = ComboBoxStyle.DropDownList;
            model.SelectedIndexChanged += delegate
            {
                ModelItem i = model.SelectedItem as ModelItem;
                if (!updating && i != null && current != "") Send(Cmd("model").Set("model", i.Id));
            };
            Place(notes, L.T("Instrukcje..."), 334, 1, 110, 25, TR);
            tip.SetToolTip(notes, L.T("Stałe wskazówki, które agent zna w każdej rozmowie z tym komputerem"));
            notes.Click += delegate { EditNotes(); };
            Place(undo, L.T("Cofnij zmiany"), 450, 1, 140, 25, TR);
            tip.SetToolTip(undo, L.T("Przywraca pliki sprzed ostatniej odpowiedzi agenta w tej rozmowie"));
            undo.Click += delegate { Send(Cmd("undo")); };
            Place(chat, "", 8, 30, 582, 390, TL | BR);
            chat.ReadOnly = true;
            chat.BackColor = Color.White;
            Theme.Pad(chat, 10, 6);
            chat.Font = new Font(font.FontFamily, 9.75f);
            chat.LinkClicked += delegate(object s, LinkClickedEventArgs e)
            {
                if (e.LinkText.StartsWith("http://") || e.LinkText.StartsWith("https://"))
                    try { System.Diagnostics.Process.Start(e.LinkText); } catch { }
            };
            Place(input, "", 8, 428, 482, 82, BL | AnchorStyles.Right);
            input.Multiline = true;
            input.AcceptsReturn = true;
            input.ScrollBars = ScrollBars.Vertical;
            input.Font = chat.Font;
            input.KeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Enter && !e.Shift) { e.SuppressKeyPress = true; SendChat(); }
                if (e.KeyCode == Keys.A && e.Control && !e.Alt) { e.SuppressKeyPress = true; input.SelectAll(); } // prawy Alt (polskie litery) to dla Windows Ctrl+Alt
            };
            input.Pasting = PastePicture;
            input.DragEnter += delegate(object s, DragEventArgs e)
            {
                if (e.Data.GetDataPresent(DataFormats.FileDrop)) e.Effect = DragDropEffects.Copy;
            };
            input.DragDrop += delegate(object s, DragEventArgs e)
            {
                foreach (string p in (string[])e.Data.GetData(DataFormats.FileDrop))
                    input.SelectedText = "\"" + p + "\" ";
                input.Focus();
            };
            input.AllowDrop = origin == FromPc; // agent widzi pliki starego komputera, więc tylko tam ścieżka ma sens
            chat.MouseDown += delegate(object s, MouseEventArgs e) { if (e.Clicks == 2) OpenPicture(e.Location); };
            Place(strip, "", 8, 428 - StripHeight, 582, StripHeight, BL | AnchorStyles.Right);
            strip.WrapContents = false;
            strip.Visible = false;
            progress.SetBounds(8, 428 - ProgressHeight, 582, ProgressHeight);
            progress.Anchor = BL | AnchorStyles.Right;
            progress.TextAlign = ContentAlignment.MiddleLeft;
            progress.AutoEllipsis = true;
            progress.Visible = false;
            ticker.Interval = 500;
            ticker.Tick += delegate { ShowProgress(); };
            ticker.Start();
            Disposed += delegate { ticker.Dispose(); };
            answers.SetBounds(8, 428 - AnswersHeight, 582, AnswersHeight);
            answers.Anchor = BL | AnchorStyles.Right;
            answers.AutoScroll = true;
            answers.Visible = false;
            canSnip = origin == FromPc;
            Place(snip, L.T("Wycinek"), 498, 460, 92, 24, BR);
            snip.Visible = canSnip;
            tip.SetToolTip(snip, L.T("Zaznacz fragment ekranu i dołącz go do wiadomości"));
            snip.Click += delegate
            {
                if (TakeSnip == null || current == "") return;
                string thread = current;
                using (Image i = TakeSnip()) if (i != null) AddPicture(thread, Pictures.Prepare(i));
                input.Focus();
            };
            Place(send, L.T("Wyślij"), 498, 428, 92, canSnip ? 30 : 48, BR);
            send.Click += delegate { SendChat(); };
            // Gdy agent pracuje: strzałka obok "Dodaj" pozwala wysłać wiadomość dopiero po zakończeniu.
            more.Font = new Font("Marlett", 9f);
            more.Text = "6";
            more.SetBounds(574, 428, 16, send.Height);
            more.Anchor = BR;
            more.Visible = false;
            ContextMenu menu = new ContextMenu();
            menu.MenuItems.Add(L.T("Dodaj do bieżącej pracy"), delegate { SendChat("now"); });
            menu.MenuItems.Add(L.T("Wyślij po zakończeniu pracy"), delegate { SendChat("after"); });
            more.Click += delegate { menu.Show(more, new Point(0, more.Height)); };
            tip.SetToolTip(more, L.T("Kiedy agent ma dostać tę wiadomość"));
            Place(stop, "Stop", 498, canSnip ? 486 : 482, 92, canSnip ? 24 : 28, BR);
            stop.Click += delegate { Send(Cmd("stop")); };
            Theme.Primary(send);
            right.Controls.AddRange(new Control[] { model, notes, undo, chat, progress, strip, answers, input, more, send, snip, stop });
            // Układ prawej strony liczy Arrange, a nie kotwice: przy zminimalizowanym oknie kotwice zapamiętywały
            // złe odległości i po przywróceniu rozmowa zasłaniała pole tekstowe (zgłoszone z Windows 7).
            foreach (Control c in right.Controls) c.Anchor = TL;
            right.Resize += delegate { Arrange(); };

            left.Dock = DockStyle.Left;
            right.Dock = DockStyle.Fill;
            Controls.Add(right);
            Controls.Add(left);
            Theme.Apply(this);
            stop.ForeColor = Theme.Danger;
            progress.ForeColor = Theme.Accent;
            UpdateButtons();
        }

        static void Place(Control c, string text, int x, int y, int w, int h, AnchorStyles a)
        {
            c.Text = text; c.SetBounds(x, y, w, h); c.Anchor = a;
        }

        // ---------- stan ----------

        Msg Cmd(string type) { return new Msg(type).Set("thread", current); }
        bool Send(Msg m) { return Post != null && Post(m); }
        public void FocusInput() { input.Focus(); }

        public ThreadInfo Find(string id)
        {
            foreach (ThreadInfo t in threads) if (t.Id == id) return t;
            return null;
        }

        /// Inny serwer albo inny komputer: zaczynamy od pustego okna.
        public void Reset()
        {
            SaveDraft();
            current = "";
            input.Clear();
            loaded = waiting = false;
            threads.Clear();
            unread.Clear();
            question = null;
            ClearChat();
            ShowStrip();
            ShowThreads();
            UpdateButtons();
        }

        /// Po ponownym połączeniu trzeba pobrać treść rozmowy jeszcze raz.
        public void Reconnected() { loaded = waiting = false; }

        public void SetOnline(bool on)
        {
            online = on;
            UpdateButtons();
        }

        /// Dopisek widoczny tylko w tym oknie.
        public void Notice(string text) { Append("info", text); }

        void UpdateButtons()
        {
            ThreadInfo t = Find(current);
            bool busy = t != null && t.Busy;
            send.Enabled = online && t != null;
            send.Text = question != null ? L.T("Odpowiedz") : busy ? L.T("Dodaj") : L.T("Wyślij");
            bool split = send.Enabled && busy && question == null;
            if (moreOn != split) { moreOn = more.Visible = split; Arrange(); }
            tip.SetToolTip(send, split ? L.T("Agent przeczyta to przy następnym kroku. Strzałka obok: wyślij dopiero po zakończeniu pracy.") : "");
            undo.Enabled = online && t != null && !busy && t.Undo > 0;
            notes.Enabled = online || me == FromServer && threads.Count > 0;
            stop.Enabled = online && busy;
            snip.Enabled = t != null;
            bool can = online || me == FromServer; // rozmowy są na serwerze
            fresh.Enabled = can;
            rename.Enabled = can && t != null;
            remove.Enabled = can && t != null && !busy;
            model.Enabled = can && t != null;
        }

        void SaveDraft()
        {
            if (current == "") return;
            if (input.Text == "") drafts.Remove(current); else drafts[current] = input.Text;
        }

        void Open(string id)
        {
            if (id == current && loaded) return;
            if (id != current)
            {
                SaveDraft();
                string d;
                input.Text = drafts.TryGetValue(id, out d) ? d : "";
                input.SelectionStart = input.TextLength;
                current = id;
                activity = "";
                question = null; // jeśli agent o coś pyta, serwer przyśle to razem z historią
                ClearChat();
            }
            ShowStrip();
            loaded = false; // treść i dalszy ciąg pokażemy, gdy przyjdzie historia
            unread.Remove(id);
            waiting = Send(Cmd("open"));
            ShowThreads();
            UpdateButtons();
        }

        // ---------- komunikaty z serwera ----------

        public void Receive(Msg m)
        {
            string id = m.Str("thread");
            switch (m.Type)
            {
                case "threads":
                    threads.Clear();
                    for (int i = 0; i < m.Num("n"); i++) threads.Add(ThreadInfo.Unpack(Msg.Unpack(m.Bytes(i.ToString()))));
                    foreach (ThreadInfo t in threads)
                        if (!t.Busy) busySince.Remove(t.Id);
                        else if (!busySince.ContainsKey(t.Id)) busySince[t.Id] = DateTime.Now;
                    string want = Find(current) != null ? current : threads.Count > 0 ? threads[0].Id : "";
                    if (want == "" && current != "") { current = ""; ClearChat(); }
                    if (want != "" && (want != current || !loaded && !waiting)) Open(want);
                    else { ShowThreads(); UpdateButtons(); }
                    break;
                case "models":
                    models.Clear();
                    foreach (string line in m.Str("list").Split('\n'))
                    {
                        string[] p = line.Split('\t');
                        if (p.Length != 2) continue;
                        ModelItem mi = new ModelItem();
                        mi.Id = p[0]; mi.Label = p[1];
                        models.Add(mi);
                    }
                    ShowModel();
                    break;
                case "opened": Open(id); break;
                case "history":
                    if (id != current) break;
                    ClearChat();
                    if (m.Num("cut") == 1) Append("info", L.T("(początek rozmowy pominięto)") + "\n");
                    SendMessage(chat.Handle, 0x0B, IntPtr.Zero, IntPtr.Zero); // WM_SETREDRAW
                    for (int i = 0; i < m.Num("n"); i++) Entry(Msg.Unpack(m.Bytes(i.ToString())));
                    SendMessage(chat.Handle, 0x0B, (IntPtr)1, IntPtr.Zero);
                    chat.Invalidate();
                    ScrollDown();
                    loaded = true;
                    waiting = false;
                    break;
                case "text":
                    if (id == current)
                    {
                        if (loaded) { Entry(m); ScrollDown(); }
                        string s = m.Str("text");
                        if (m.Str("kind") == "agent") activity = L.T("pisze odpowiedź");
                        else if (m.Str("kind") == "info" && s.StartsWith("  ") && s.Trim() != "") activity = s.Trim().Split('\n')[0];
                        lastEvent = DateTime.Now;
                    }
                    break;
                case "done":
                    if (id != current) { unread[id] = true; ShowThreads(); }
                    if (AnswerReady != null) AnswerReady();
                    break;
                case "notes": notesText = m.Str("text"); break;
                case "question":
                    if (id == current)
                    {
                        question = m.Num("n") > 0 ? m : null;
                        ShowStrip();
                        ScrollDown();
                        UpdateButtons();
                    }
                    if (m.Num("n") > 0 && AnswerReady != null) AnswerReady();
                    break;
                case "image":
                    if (m.Bytes("data").Length == 0) MessageBox.Show(this, L.T("Tego obrazu nie ma już na serwerze."), "AgentXP");
                    else Pictures.Show(this, m.Bytes("data"));
                    break;
                case "rejected": // w tej samej chwili ktoś napisał z drugiego komputera
                    if (id == current && input.Text == "") input.Text = m.Str("text"); else drafts[id] = m.Str("text");
                    for (int i = 0; i < m.Num("imgs"); i++) AddPicture(id, m.Bytes("img" + i));
                    if (id == current) Append("info", L.F("Nie wysłano: {0}", m.Str("why")) + "\n");
                    break;
            }
        }

        void ShowThreads()
        {
            updating = true;
            list.BeginUpdate();
            while (list.Items.Count > threads.Count) list.Items.RemoveAt(list.Items.Count - 1);
            for (int i = 0; i < threads.Count; i++)
            {
                ThreadInfo t = threads[i];
                if (i == list.Items.Count) list.Items.Add(new ListViewItem(new string[] { "", "" }));
                ListViewItem it = list.Items[i];
                bool news = unread.ContainsKey(t.Id);
                string state = t.Asks ? L.T("pyta") : t.Busy ? L.T("pracuje...") : news ? L.T("odpowiedź") : t.Time;
                string title = t.Title == "" ? L.T("Nowa rozmowa") : t.Title;
                if (it.Text != title) it.Text = it.ToolTipText = title;
                if (it.SubItems[1].Text != state) it.SubItems[1].Text = state;
                Font f = news ? bold : Font;
                if (it.Font != f) it.Font = f;
                it.Tag = t.Id;
                if (it.Selected != (t.Id == current)) it.Selected = t.Id == current;
                if (it.Selected) it.Focused = true;
            }
            list.EndUpdate();
            updating = false;
            ShowModel();
        }

        void ShowModel()
        {
            ThreadInfo t = Find(current);
            string want = t == null ? "" : t.Model;
            updating = true;
            List<ModelItem> l = new List<ModelItem>(models);
            ModelItem sel = null;
            foreach (ModelItem i in l) if (i.Id == want) sel = i;
            if (sel == null)
            {
                sel = new ModelItem();
                sel.Id = want;
                sel.Label = want == "" ? L.T("Domyślny") : want;
                l.Insert(0, sel);
            }
            bool same = model.Items.Count == l.Count;
            for (int i = 0; same && i < l.Count; i++)
                same = ((ModelItem)model.Items[i]).Id == l[i].Id && ((ModelItem)model.Items[i]).Label == l[i].Label;
            if (!same)
            {
                model.Items.Clear();
                foreach (ModelItem i in l) model.Items.Add(i);
            }
            foreach (ModelItem i in model.Items) if (i.Id == want && model.SelectedItem != i) { model.SelectedItem = i; break; }
            updating = false;
        }

        // ---------- działania użytkownika ----------

        void SendChat() { SendChat("now"); }

        void SendChat(string when)
        {
            string t = input.Text.Trim();
            ThreadInfo th = Find(current);
            if (question != null && online) { if (t != "") Answer(t); return; }
            List<byte[]> pics = PicturesOf(current);
            if (t == "" && pics.Count == 0 || th == null || !online) return;
            Msg m = Cmd("chat").Set("text", t.Replace("\r\n", "\n")).Set("imgs", pics.Count);
            if (th.Busy) m.Set("when", when);
            for (int i = 0; i < pics.Count; i++) m.Set("img" + i, pics[i]);
            if (!Send(m)) return;
            if (!th.Busy)
            {
                busySince[current] = DateTime.Now; // zanim serwer potwierdzi, też widać, że coś się dzieje
                activity = L.T("wysłano, czekam na serwer");
                lastEvent = DateTime.Now;
            }
            ShowProgress();
            input.Clear();
            drafts.Remove(current);
            pictures.Remove(current);
            ShowStrip();
        }

        void Answer(string text)
        {
            if (question == null || !Send(Cmd("answer").Set("id", question.Str("id")).Set("text", text.Replace("\r\n", "\n")))) return;
            input.Clear();
            drafts.Remove(current);
        }

        void EditNotes()
        {
            using (Form d = new Form())
            {
                d.Text = L.T("Stałe instrukcje dla agenta");
                d.Icon = App.Icon(32);
                d.Font = Font;
                d.ClientSize = new Size(480, 300);
                d.MinimumSize = new Size(360, 240);
                d.MinimizeBox = d.MaximizeBox = d.ShowInTaskbar = false;
                d.StartPosition = FormStartPosition.CenterParent;
                Label l = new Label();
                Place(l, L.T("Agent zna je w każdej rozmowie z tym komputerem, np. gdzie są faktury i czego nie ruszać:"), 10, 8, 460, 32, TL | AnchorStyles.Right);
                TextBox b = new TextBox();
                b.Multiline = b.AcceptsReturn = true;
                b.ScrollBars = ScrollBars.Vertical;
                b.MaxLength = MaxNotes;
                Place(b, notesText.Replace("\n", "\r\n"), 10, 42, 460, 216, TL | BR);
                b.Select(0, 0);
                Button ok = new Button(), no = new Button();
                Place(ok, L.T("Zapisz"), 284, 266, 90, 26, BR);
                Place(no, L.T("Anuluj"), 380, 266, 90, 26, BR);
                ok.DialogResult = DialogResult.OK;
                no.DialogResult = DialogResult.Cancel;
                d.Controls.AddRange(new Control[] { b, l, ok, no });
                Theme.Apply(d);
                Theme.Primary(ok);
                d.CancelButton = no;
                if (d.ShowDialog(this) == DialogResult.OK) Send(new Msg("notes").Set("text", b.Text.Replace("\r\n", "\n").Trim()));
            }
        }

        // ---------- obrazy ----------

        public const int MaxNotes = 4000;
        const int AnswersHeight = 66, ProgressHeight = 22;

        const int StripHeight = 70;

        List<byte[]> PicturesOf(string thread)
        {
            List<byte[]> l;
            return pictures.TryGetValue(thread, out l) ? l : new List<byte[]>();
        }

        void AddPicture(string thread, byte[] data)
        {
            List<byte[]> l = PicturesOf(thread);
            if (l.Count >= Pictures.MaxCount)
            {
                MessageBox.Show(this, L.F("Najwięcej obrazów w jednej wiadomości: {0}.", Pictures.MaxCount), "AgentXP");
                return;
            }
            l.Add(data);
            pictures[thread] = l;
            if (thread == current) ShowStrip();
        }

        /// Wkleja obraz ze schowka. Zwraca false, gdy ma się wkleić zwykły tekst.
        bool PastePicture()
        {
            if (current == "") return false;
            try
            {
                if (Clipboard.ContainsFileDropList())
                {
                    bool any = false;
                    foreach (string f in Clipboard.GetFileDropList())
                        if (Pictures.IsImageFile(f)) { using (Image i = Image.FromFile(f)) AddPicture(current, Pictures.Prepare(i)); any = true; }
                        else if (me == FromPc) { input.SelectedText = "\"" + f + "\" "; any = true; }
                    return any;
                }
                if (Clipboard.ContainsText()) return false; // Word i Excel dają tekst razem z jego obrazkiem
                using (Image i = Clipboard.GetImage())
                {
                    if (i == null) return false;
                    AddPicture(current, Pictures.Prepare(i));
                    return true;
                }
            }
            catch (Exception e) // schowek zajęty, uszkodzony plik, za mało pamięci
            {
                MessageBox.Show(this, L.F("Nie udało się wkleić obrazu: {0}", e.Message), "AgentXP");
                return true;
            }
        }

        /// Ctrl+V działa też wtedy, gdy kliknięto w treść rozmowy.
        protected override bool ProcessCmdKey(ref Message msg, Keys key)
        {
            if (key == (Keys.Control | Keys.V) && chat.Focused) { input.Focus(); input.Paste(); return true; }
            return base.ProcessCmdKey(ref msg, key);
        }

        void ShowStrip()
        {
            List<byte[]> l = PicturesOf(current);
            strip.SuspendLayout();
            while (strip.Controls.Count > 0) strip.Controls[0].Dispose();
            foreach (byte[] item in l)
            {
                byte[] data = item;
                Panel p = new Panel();
                p.Size = new Size(106, 62);
                PictureBox b = new PictureBox();
                b.SetBounds(0, 0, 80, 60);
                b.BorderStyle = BorderStyle.FixedSingle;
                b.SizeMode = PictureBoxSizeMode.Zoom;
                b.Cursor = Cursors.Hand;
                b.Image = Pictures.Load(Pictures.Thumb(data));
                b.Disposed += delegate { b.Image.Dispose(); };
                b.Click += delegate { Pictures.Show(this, data); };
                Button x = new Button();
                x.Text = "X";
                x.SetBounds(81, 0, 24, 24);
                tip.SetToolTip(b, L.T("Kliknij, żeby powiększyć"));
                tip.SetToolTip(x, L.T("Usuń obraz"));
                // BeginInvoke, bo przycisk nie może zniszczyć sam siebie w trakcie kliknięcia
                x.Click += delegate { l.Remove(data); input.Focus(); BeginInvoke(new MethodInvoker(ShowStrip)); };
                p.Controls.Add(b);
                p.Controls.Add(x);
                strip.Controls.Add(p);
            }
            strip.ResumeLayout();

            answers.SuspendLayout();
            while (answers.Controls.Count > 0) answers.Controls[0].Dispose();
            for (int i = 0; question != null && i < question.Num("n"); i++)
            {
                string text = question.Str("o" + i);
                Button b = new Button();
                b.AutoSize = true;
                b.Text = (text.Length > 70 ? text.Substring(0, 70) + "..." : text).Replace("&", "&&");
                tip.SetToolTip(b, text);
                b.Click += delegate { BeginInvoke(new MethodInvoker(delegate { Answer(text); })); };
                Theme.Plain(b);
                b.FlatAppearance.BorderColor = Theme.Accent;
                b.ForeColor = Theme.Accent;
                answers.Controls.Add(b);
            }
            answers.ResumeLayout();

            Relayout();
        }

        /// Pasek pracy agenta nad polem tekstowym: widać, że coś się dzieje, od kiedy i co.
        void ShowProgress()
        {
            ThreadInfo t = Find(current);
            DateTime since;
            bool on = t != null && busySince.TryGetValue(current, out since);
            if (on)
            {
                since = busySince[current];
                TimeSpan d = DateTime.Now - since;
                dots = (dots + 1) % 4;
                string text = t.Asks ? L.T("Agent czeka na Twoją odpowiedź")
                    : L.T("Agent pracuje") + new string('.', dots) + new string(' ', 3 - dots);
                text += "   " + (int)d.TotalMinutes + ":" + d.Seconds.ToString("00");
                if (activity != "") text += "   ·   " + activity;
                if (!t.Asks && (DateTime.Now - lastEvent).TotalSeconds > 45) text += "   (" + L.T("dłuższe zadania mogą potrwać kilka minut") + ")";
                progress.Text = text;
            }
            else activity = "";
            if (progressOn == on) return;
            progressOn = progress.Visible = on;
            Relayout();
        }

        void Relayout()
        {
            answersOn = answers.Visible = question != null;
            stripOn = strip.Visible = PicturesOf(current).Count > 0;
            Arrange();
        }

        /// Rozkłada prawą stronę według jej rozmiaru (projekt: 600 x 520).
        void Arrange()
        {
            int w = right.ClientSize.Width, h = right.ClientSize.Height;
            if (w < 300 || h < 250) return; // okno zminimalizowane albo za małe: zostaje poprzedni układ
            int dx = w - 600, dy = h - 520, full = 582 + dx;
            model.Width = 270 + dx;
            notes.Left = 334 + dx;
            undo.Left = 450 + dx;
            input.SetBounds(8, 428 + dy, 482 + dx, 82);
            int sendHeight = canSnip ? 30 : 48;
            send.SetBounds(498 + dx, 428 + dy, moreOn ? 74 : 92, sendHeight); // zwężony kończy się tuż przed strzałką
            more.SetBounds(574 + dx, 428 + dy, 16, sendHeight);
            snip.SetBounds(498 + dx, 460 + dy, 92, 24);
            stop.SetBounds(498 + dx, (canSnip ? 486 : 482) + dy, 92, canSnip ? 24 : 28);
            // Od dołu: pole tekstowe, odpowiedzi, obrazy, praca agenta; reszta miejsca dla rozmowy.
            int y = input.Top - 8;
            if (answersOn) { y -= AnswersHeight; answers.SetBounds(8, y, full, AnswersHeight); }
            if (stripOn) { y -= StripHeight; strip.SetBounds(8, y, full, StripHeight); }
            if (progressOn) { y -= ProgressHeight; progress.SetBounds(8, y, full, ProgressHeight); }
            Rectangle c = new Rectangle(8, 30, full, Math.Max(20, y - 30));
            if (chat.Bounds == c) return;
            chat.Bounds = c;
            ScrollDown();
        }

        /// Podwójne kliknięcie miniatury w rozmowie pobiera z serwera pełny obraz.
        void OpenPicture(Point p)
        {
            int at = chat.GetCharIndexFromPosition(p);
            foreach (KeyValuePair<int, string> k in shown)
                if (at == k.Key || at == k.Key + 1) { Send(Cmd("image").Set("file", k.Value)); return; }
        }

        void AppendPicture(Msg m, int n)
        {
            byte[] thumb = m.Bytes("thumb" + n);
            if (thumb.Length == 0) { Append("info", "[" + L.T("obraz") + "]\n"); return; }
            try
            {
                string rtf;
                using (Image i = Pictures.Load(thumb)) rtf = Pictures.Rtf(i);
                int at = chat.TextLength;
                chat.SelectionStart = at;
                chat.SelectionLength = 0;
                chat.SelectedRtf = rtf;
                shown.Add(new KeyValuePair<int, string>(at, m.Str("file" + n)));
                lastKind = "obraz";
                atLineStart = chat.Text.EndsWith("\n");
                if (!atLineStart) Append("obraz", "\n");
            }
            catch (Exception) { Append("info", "[" + L.T("obraz") + "]\n"); } // brak podglądu nie może zatrzymać rozmowy
        }

        void Remove()
        {
            ThreadInfo t = Find(current);
            if (t == null || MessageBox.Show(this, L.F("Usunąć rozmowę \"{0}\"?\nZniknie na obu komputerach.", t.Title == "" ? L.T("Nowa rozmowa") : t.Title),
                "AgentXP", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            Send(new Msg("delete").Set("thread", t.Id));
        }

        void Rename()
        {
            ThreadInfo t = Find(current);
            if (t == null) return;
            using (Form d = new Form())
            {
                d.Text = L.T("Nazwa rozmowy");
                d.Icon = App.Icon(32);
                d.Font = Font;
                d.ClientSize = new Size(360, 76);
                d.FormBorderStyle = FormBorderStyle.FixedDialog;
                d.MinimizeBox = d.MaximizeBox = d.ShowInTaskbar = false;
                d.StartPosition = FormStartPosition.CenterParent;
                TextBox b = new TextBox();
                b.MaxLength = 100;
                Place(b, t.Title, 10, 10, 340, 23, TL);
                Button ok = new Button(), no = new Button();
                Place(ok, "OK", 190, 42, 76, 26, TL);
                Place(no, L.T("Anuluj"), 274, 42, 76, 26, TL);
                ok.DialogResult = DialogResult.OK;
                no.DialogResult = DialogResult.Cancel;
                d.Controls.AddRange(new Control[] { b, ok, no });
                Theme.Apply(d);
                Theme.Primary(ok);
                d.AcceptButton = ok;
                d.CancelButton = no;
                if (d.ShowDialog(this) == DialogResult.OK && b.Text.Trim() != "")
                    Send(new Msg("rename").Set("thread", t.Id).Set("title", b.Text.Trim()));
            }
        }

        // ---------- treść ----------

        void ClearChat()
        {
            chat.Clear();
            lastKind = "";
            speaker = null;
            shown.Clear();
            atLineStart = true;
        }

        /// Wpis z historii albo jego dalszy ciąg (start = 0).
        void Entry(Msg m)
        {
            string kind = m.Str("kind"), text = m.Str("text"), author = m.Str("author");
            if (m.Num("start") == 1 && kind == "user")
            {
                string origin = m.Str("origin");
                string who = origin == me ? L.F("Ty (ten komputer, {0})", author) : origin == FromServer ? author + " (Windows 11)" : L.F("{0} (stary komputer)", author);
                string k = origin == FromServer ? "user-serwer" : "user-pc";
                Append(k, (chat.TextLength == 0 ? "" : "\n") + who + ", " + m.Str("time") + "\n", true);
                for (int i = 0; i < m.Num("imgs"); i++) AppendPicture(m, i);
                if (text != "") Append(k, text + "\n");
                Append(k, "\n");
                speaker = null;
                return;
            }
            if (kind == "agent" && author != speaker)
            {
                speaker = author;
                Append("naglowek", "Claude" + (author == "" ? "" : " (" + author + ")") + "\n", true);
            }
            Append(kind, text);
        }

        void Append(string kind, string text) { Append(kind, text, false); }

        void Append(string kind, string text, bool strong)
        {
            if (text == "") return;
            if (kind != lastKind && !atLineStart) text = "\n" + text.TrimStart('\n');
            lastKind = kind;
            if (chat.TextLength > 2000000) { chat.Clear(); shown.Clear(); } // stary komputer, mało pamięci
            chat.SelectionStart = chat.TextLength;
            chat.SelectionLength = 0;
            chat.SelectionColor = kind == "user-pc" ? Color.FromArgb(30, 58, 138) : kind == "user-serwer" ? Color.FromArgb(20, 83, 45)
                : kind == "error" ? Theme.Danger : kind == "ask" ? Color.FromArgb(109, 40, 217) : kind == "agent" ? Theme.Text
                : kind == "naglowek" ? Color.FromArgb(55, 65, 81) : Theme.Muted;
            chat.SelectionBackColor = kind == "user-pc" ? Color.FromArgb(234, 241, 254) : kind == "user-serwer" ? Color.FromArgb(232, 245, 236) : Color.White;
            using (Font f = new Font(chat.Font, strong ? FontStyle.Bold : FontStyle.Regular)) chat.SelectionFont = f;
            chat.AppendText(text);
            atLineStart = text.EndsWith("\n");
        }

        void ScrollDown() { SendMessage(chat.Handle, 0x115, (IntPtr)7, IntPtr.Zero); } // WM_VSCROLL, SB_BOTTOM
    }
}
