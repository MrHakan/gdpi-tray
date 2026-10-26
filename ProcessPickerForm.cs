using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using static GdpiTray.Ui;

namespace GdpiTray
{
    /// <summary>Pick running applications, or browse for an .exe.</summary>
    internal sealed class ProcessPickerForm : Form
    {
        sealed class Candidate
        {
            public string Name, Path;
        }

        readonly HashSet<string> existing;
        readonly List<Candidate> all;
        readonly TextBox search;
        readonly ListView list;
        readonly ImageList images;
        readonly Button ok;

        public readonly List<AppEntry> Result = new List<AppEntry>();

        public ProcessPickerForm(IEnumerable<string> existingNames, Icon icon)
        {
            existing = new HashSet<string>(existingNames, StringComparer.OrdinalIgnoreCase);
            all = FindCandidates();

            base.Text = "Uygulama ekle";
            Font = Base;
            Icon = icon;
            AutoScaleMode = AutoScaleMode.None;
            BackColor = Color.White;
            ClientSize = new Size(S(520), S(500));
            MinimumSize = SizeFromClientSize(new Size(S(400), S(360)));
            MinimizeBox = false;
            MaximizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;

            var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, Padding = new Padding(S(20), S(16), S(20), S(16)) };
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

            root.Controls.Add(Caption("Çalışan uygulamalardan seçin. Listede yoksa .exe dosyasını gösterebilirsiniz.", null, Palette.Muted));

            search = new TextBox { Dock = DockStyle.Fill, Margin = new Padding(0, S(10), 0, 0) };
            SetCue(search, "Ara");
            search.TextChanged += (s, e) => Populate();
            search.KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Down && list.Items.Count > 0)
                {
                    list.Focus();
                    list.Items[0].Selected = true;
                    e.Handled = true;
                }
            };
            root.Controls.Add(search);

            images = new ImageList { ColorDepth = ColorDepth.Depth32Bit, ImageSize = SystemInformation.SmallIconSize };
            list = new ListView
            {
                View = View.Details,
                FullRowSelect = true,
                HideSelection = false,
                HeaderStyle = ColumnHeaderStyle.Nonclickable,
                BorderStyle = BorderStyle.FixedSingle,
                SmallImageList = images,
                Dock = DockStyle.Fill,
                Margin = new Padding(0, S(8), 0, 0),
            };
            list.Columns.Add("Uygulama", S(170));
            list.Columns.Add("Konum", S(300));
            list.Resize += (s, e) =>
            {
                int w = list.ClientSize.Width - list.Columns[0].Width;
                if (w > S(80))
                    list.Columns[1].Width = w;
            };
            list.SelectedIndexChanged += (s, e) => ok.Enabled = list.SelectedItems.Count > 0;
            list.ItemActivate += (s, e) => Accept();
            root.Controls.Add(list);

            var buttons = new TableLayoutPanel { ColumnCount = 4, AutoSize = true, Dock = DockStyle.Fill, Margin = new Padding(0, S(14), 0, 0) };
            buttons.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            buttons.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            buttons.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            buttons.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            var browse = MakeButton("Gözat…");
            browse.Click += (s, e) => Browse();
            ok = MakeButton("Ekle");
            ok.Enabled = false;
            ok.Click += (s, e) => Accept();
            var cancel = MakeButton("Vazgeç");
            cancel.Margin = Padding.Empty;
            cancel.DialogResult = DialogResult.Cancel;
            buttons.Controls.Add(browse, 0, 0);
            buttons.Controls.Add(ok, 2, 0);
            buttons.Controls.Add(cancel, 3, 0);
            root.Controls.Add(buttons);

            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            Controls.Add(root);

            AcceptButton = ok;
            CancelButton = cancel;
            Populate();
        }

        void Populate()
        {
            string q = search.Text.Trim();
            list.BeginUpdate();
            list.Items.Clear();
            foreach (Candidate c in all)
            {
                if (q.Length > 0 && c.Name.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0 && c.Path.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0)
                    continue;
                if (!images.Images.ContainsKey(c.Path))
                    images.Images.Add(c.Path, ShellIcons.Get(c.Path) ?? ShellIcons.GenericExe() ?? new Bitmap(1, 1));
                var item = new ListViewItem(c.Name) { Tag = c, ImageKey = c.Path, UseItemStyleForSubItems = false };
                item.SubItems.Add(c.Path, Palette.Muted, Color.Empty, Font);
                list.Items.Add(item);
            }
            list.EndUpdate();
            ok.Enabled = list.SelectedItems.Count > 0;
        }

        void Accept()
        {
            foreach (ListViewItem item in list.SelectedItems)
            {
                var c = (Candidate)item.Tag;
                Result.Add(new AppEntry(c.Name, c.Path));
            }
            if (Result.Count == 0)
                return;
            DialogResult = DialogResult.OK;
        }

        void Browse()
        {
            using (var dlg = new OpenFileDialog
            {
                Title = "Uygulama seçin",
                Filter = "Uygulamalar (*.exe)|*.exe",
                CheckFileExists = true,
            })
            {
                if (dlg.ShowDialog(this) != DialogResult.OK)
                    return;
                Result.Add(new AppEntry(Path.GetFileName(dlg.FileName), dlg.FileName));
                DialogResult = DialogResult.OK;
            }
        }

        List<Candidate> FindCandidates()
        {
            string windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows).TrimEnd('\\') + "\\";
            int self = Process.GetCurrentProcess().Id;
            var byName = new Dictionary<string, Candidate>(StringComparer.OrdinalIgnoreCase);
            foreach (Process p in Process.GetProcesses())
            {
                using (p)
                {
                    if (p.Id == self || p.Id <= 4)
                        continue;
                    string path = Kernel32.GetProcessPath(p.Id);
                    if (path == null || path.StartsWith(windows, StringComparison.OrdinalIgnoreCase))
                        continue;
                    string name = Path.GetFileName(path);
                    if (existing.Contains(name) || name.Equals("goodbyedpi.exe", StringComparison.OrdinalIgnoreCase) || byName.ContainsKey(name))
                        continue;
                    byName[name] = new Candidate { Name = name, Path = path };
                }
            }
            return byName.Values.OrderBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        }
    }
}
