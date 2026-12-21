// Lista serwerów widocznych w sieci. Widać je bez kodu, ale połączyć się można dopiero z kodem parowania.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Threading;
using System.Windows.Forms;

namespace AgentXP
{
    class ServerDialog : Form
    {
        public SavedServer Chosen;

        readonly List<SavedServer> saved;
        readonly ListView list = new ListView();
        readonly TextBox code = new TextBox(), address = new TextBox();
        readonly Label info = new Label();
        volatile bool closing;

        public ServerDialog(List<SavedServer> servers, string connectedId, Font font)
        {
            saved = servers;
            Text = L.T("Serwery w sieci");
            Icon = App.Icon(32);
            Font = font;
            ClientSize = new Size(500, 330);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MinimizeBox = MaximizeBox = ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;

            info.SetBounds(12, 10, 476, 18);
            info.Text = L.T("Szukam serwerów...");
            list.SetBounds(12, 30, 476, 168);
            list.View = View.Details;
            list.FullRowSelect = true;
            list.HideSelection = false;
            list.MultiSelect = false;
            list.Columns.Add(L.T("Serwer"), 180);
            list.Columns.Add(L.T("Adres"), 110);
            list.Columns.Add(L.T("Stan"), 160);
            list.SelectedIndexChanged += delegate
            {
                if (list.SelectedItems.Count == 0) return;
                address.Text = "";
                SavedServer s = Saved(((FoundServer)list.SelectedItems[0].Tag).Id);
                code.Text = s == null ? "" : s.Code;
            };
            list.DoubleClick += delegate { if (code.Text == "") code.Focus(); else Accept(); };

            AddLabel(L.T("Nie ma go na liście? Wpisz adres:"), 12, 211);
            address.SetBounds(210, 208, 278, 21);
            address.TextChanged += delegate { if (address.Text != "") list.SelectedItems.Clear(); };
            AddLabel(L.T("Kod parowania z okna serwera:"), 12, 243);
            code.SetBounds(210, 238, 278, 26);
            code.Font = new Font("Courier New", 12f, FontStyle.Bold);
            code.CharacterCasing = CharacterCasing.Upper;

            Button ok = new Button(), no = new Button();
            ok.Text = L.T("Połącz");
            ok.SetBounds(306, 288, 88, 28);
            ok.Click += delegate { Accept(); };
            no.Text = L.T("Anuluj");
            no.SetBounds(400, 288, 88, 28);
            no.DialogResult = DialogResult.Cancel;
            Controls.AddRange(new Control[] { info, list, address, code, ok, no });
            Theme.Apply(this);
            Theme.Primary(ok);
            AcceptButton = ok;
            CancelButton = no;

            Shown += delegate
            {
                Thread t = new Thread(delegate() { Scan(connectedId); });
                t.IsBackground = true;
                t.Start();
            };
            FormClosing += delegate { closing = true; };
        }

        void AddLabel(string t, int x, int y)
        {
            Label l = new Label();
            l.Text = t; l.AutoSize = true; l.Location = new Point(x, y);
            Controls.Add(l);
        }

        SavedServer Saved(string id)
        {
            foreach (SavedServer s in saved) if (s.Id == id) return s;
            return null;
        }

        void Scan(string connectedId)
        {
            while (!closing)
            {
                List<FoundServer> l = null;
                string problem = null;
                try { l = ClientCore.Discover("", 1500); }
                catch (Exception e) { problem = e.Message; }
                try { if (!closing) BeginInvoke(new MethodInvoker(delegate { if (!closing) ShowFound(l, problem, connectedId); })); }
                catch (InvalidOperationException) { return; }
                for (int i = 0; i < 20 && !closing; i++) Thread.Sleep(100);
            }
        }

        void ShowFound(List<FoundServer> l, string problem, string connectedId)
        {
            if (problem != null) { info.Text = L.F("Nie można przeszukać sieci: {0}", problem); return; }
            // Poprawiamy wiersze na miejscu, żeby nie zgubić zaznaczenia i wpisywanego kodu.
            for (int i = list.Items.Count - 1; i >= 0; i--)
            {
                bool alive = false;
                foreach (FoundServer f in l) if (f.Id == ((FoundServer)list.Items[i].Tag).Id) alive = true;
                if (!alive && !list.Items[i].Selected) list.Items.RemoveAt(i);
            }
            foreach (FoundServer f in l)
            {
                ListViewItem it = null;
                foreach (ListViewItem x in list.Items) if (((FoundServer)x.Tag).Id == f.Id) it = x;
                if (it == null) it = list.Items.Add(new ListViewItem(new string[] { "", "", "" }));
                it.Tag = f;
                it.Text = f.Name;
                it.SubItems[1].Text = f.Ep.Address.ToString();
                it.SubItems[2].Text = f.Id == connectedId ? L.T("połączony") : Saved(f.Id) != null ? L.T("kod zapisany") : L.T("potrzebny kod");
            }
            info.Text = list.Items.Count == 0 ? L.T("Nie widać żadnego serwera. Sprawdź, czy działa i czy jest odblokowany w zaporze.")
                : L.T("Wybierz serwer i wpisz jego kod parowania:");
            if (list.Items.Count == 1 && list.SelectedItems.Count == 0 && address.Text == "" && code.Text == "") list.Items[0].Selected = true;
        }

        void Accept()
        {
            SavedServer s = new SavedServer();
            s.Code = code.Text.Trim();
            s.Address = address.Text.Trim().Replace("|", "");
            if (s.Address == "")
            {
                if (list.SelectedItems.Count == 0)
                {
                    MessageBox.Show(this, L.T("Zaznacz serwer na liście albo wpisz jego adres."), "AgentXP");
                    return;
                }
                FoundServer f = (FoundServer)list.SelectedItems[0].Tag;
                s.Id = f.Id; s.Name = f.Name.Replace("|", ""); s.Address = f.Ep.Address.ToString();
            }
            if (Proto.NormalizeCode(s.Code).Length != 12)
            {
                MessageBox.Show(this, L.T("Kod parowania ma 12 znaków, np. ABCD-EFGH-2345.\nZobaczysz go w oknie serwera na Windows 11."), "AgentXP");
                code.Focus();
                return;
            }
            Chosen = s;
            DialogResult = DialogResult.OK;
        }
    }
}
