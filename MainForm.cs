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
    internal sealed class MainForm : Form
    {
        readonly TrayApp app;
        readonly StatusDot dot = new StatusDot();
        readonly Label title = Caption("", Ui.Title);
        readonly Label subtitle;
        readonly Button toggle = MakeButton("Durdur");
        readonly ListView list;
        readonly ImageList images;
        readonly Label emptyHint;
        readonly Button addButton = MakeButton("Ekle…");
        readonly Button removeButton = MakeButton("Kaldır");
        readonly CheckBox autoStart;
        readonly CheckBox trayOnly;
        readonly TextBox argsBox;
        readonly ToolTip tips = new ToolTip();
        readonly Timer timer = new Timer { Interval = 1000 };
        bool syncing;
        int ticks;

        public MainForm(TrayApp app)
        {
            this.app = app;
            base.Text = "GoodbyeDPI Tray";
            Font = Base;
            AutoScaleMode = AutoScaleMode.None;
            BackColor = Color.White;
            ClientSize = new Size(S(480), S(565));
            MinimumSize = SizeFromClientSize(new Size(S(420), S(520)));
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            Icon = app.WindowIcon;
            ShowInTaskbar = !app.Settings.TrayOnly;

            // Header: status and the on/off button.
            var header = new Panel { Dock = DockStyle.Top, Height = S(80), Width = ClientSize.Width, BackColor = Palette.Surface };
            Rule(header, top: false);
            title.Location = new Point(S(42), S(17));
            dot.Size = new Size(S(11), S(11));
            dot.Location = new Point(S(22), title.Top + (title.PreferredHeight - dot.Height) / 2 + 1);
            subtitle = new Label
            {
                AutoSize = false,
                AutoEllipsis = true,
                ForeColor = Palette.Muted,
                Location = new Point(S(43), S(46)),
                Size = new Size(header.Width - S(43) - S(140), S(20)),
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
            };
            toggle.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            toggle.MinimumSize = new Size(S(100), S(32));
            toggle.Margin = Padding.Empty;
            toggle.Location = new Point(header.Width - S(20) - toggle.MinimumSize.Width, (header.Height - S(32)) / 2);
            toggle.Click += (s, e) => app.ToggleActive();
            header.Controls.AddRange(new Control[] { dot, title, subtitle, toggle });

            // Body.
            var body = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                Padding = new Padding(S(20), S(16), S(20), S(14)),
            };
            body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

            body.Controls.Add(Caption("Uygulamalar", Semibold));
            body.Controls.Add(Caption("GoodbyeDPI yalnızca bu uygulamaların bağlantılarına uygulanır.", null, Palette.Muted, new Padding(0, S(2), 0, 0)));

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
                Margin = new Padding(0, S(10), 0, 0),
            };
            list.Columns.Add("Uygulama", S(240));
            list.Columns.Add("Durum", S(84));
            list.Columns.Add("Bağlantı", S(72), HorizontalAlignment.Right);
            list.Resize += (s, e) => FitColumns();
            list.SelectedIndexChanged += (s, e) => removeButton.Enabled = list.SelectedItems.Count > 0;
            list.KeyDown += (s, e) => { if (e.KeyCode == Keys.Delete) RemoveSelected(); };
            list.ContextMenuStrip = BuildListMenu();
            tips.SetToolTip(list, "Bağlantı: bu oturumda goodbyedpi'dan geçirilen bağlantı sayısı");
            emptyHint = Caption("Liste boş. Ekle… ile bir uygulama seçin.", null, Palette.Muted);
            emptyHint.BackColor = Color.White;
            list.Controls.Add(emptyHint);
            list.Resize += (s, e) => CenterEmptyHint();
            body.Controls.Add(list);

            var listButtons = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, S(10), 0, 0) };
            addButton.Click += (s, e) => AddApps();
            removeButton.Click += (s, e) => RemoveSelected();
            removeButton.Enabled = false;
            listButtons.Controls.AddRange(new Control[] { addButton, removeButton });
            body.Controls.Add(listButtons);

            body.Controls.Add(Caption("Ayarlar", Semibold, null, new Padding(0, S(20), 0, 0)));
            autoStart = new CheckBox { Text = "Windows açıldığında başlat", AutoSize = true, Margin = new Padding(0, S(8), 0, 0) };
            autoStart.CheckedChanged += (s, e) => { if (!syncing) app.SetAutoStart(autoStart.Checked); };
            body.Controls.Add(autoStart);
            trayOnly = new CheckBox { Text = "Yalnızca sistem tepsisinde göster", AutoSize = true, Margin = new Padding(0, S(6), 0, 0) };
            trayOnly.CheckedChanged += (s, e) => { if (!syncing) app.SetTrayOnly(trayOnly.Checked); };
            body.Controls.Add(trayOnly);
            body.Controls.Add(Caption("Görev çubuğunda görünmez, Windows açılışında pencere açılmaz.", null, Palette.Muted, new Padding(S(18), S(1), 0, 0)));

            body.Controls.Add(Caption("GoodbyeDPI parametreleri", null, null, new Padding(0, S(14), 0, 0)));
            var argsRow = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, Dock = DockStyle.Fill, Margin = new Padding(0, S(6), 0, 0) };
            argsRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            argsRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            argsBox = new TextBox { Dock = DockStyle.Fill, Font = Mono, Margin = new Padding(0, S(2), S(8), 0) };
            argsBox.KeyDown += (s, e) =>
            {
                if (e.KeyCode != Keys.Enter)
                    return;
                e.SuppressKeyPress = true;
                ApplyArgs();
            };
            argsBox.Leave += (s, e) => ApplyArgs();
            var hostsButton = MakeButton("Alan adları…", 104);
            hostsButton.Margin = Padding.Empty;
            hostsButton.Click += (s, e) => app.OpenHosts();
            tips.SetToolTip(hostsButton, "hosts.txt (--blacklist listesi). Kaydedince GoodbyeDPI yeniden başlar.");
            argsRow.Controls.Add(argsBox, 0, 0);
            argsRow.Controls.Add(hostsButton, 1, 0);
            body.Controls.Add(argsRow);
            body.Controls.Add(Caption("Enter ile uygulanır. Varsayılan: " + Settings.DefaultArgs, null, Palette.Muted, new Padding(0, S(4), 0, 0)));

            for (int i = 0; i < body.Controls.Count; i++)
                body.RowStyles.Add(body.Controls[i] == list ? new RowStyle(SizeType.Percent, 100) : new RowStyle(SizeType.AutoSize));

            // Footer.
            var footer = new Panel { Dock = DockStyle.Bottom, Height = S(38), Width = ClientSize.Width, BackColor = Palette.Surface };
            Rule(footer, top: true);
            var logLink = Link("Kayıtlar", () => app.ShowLog());
            var folderLink = Link("Klasörü aç", () => app.OpenFolder());
            logLink.Location = new Point(S(20), (footer.Height - logLink.PreferredHeight) / 2);
            folderLink.Location = new Point(logLink.Left + logLink.PreferredWidth + S(14), logLink.Top);
            var version = Caption("GoodbyeDPI 0.2.3rc3", null, Palette.Muted);
            version.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            version.Location = new Point(footer.Width - S(20) - version.PreferredWidth, logLink.Top);
            footer.Controls.AddRange(new Control[] { logLink, folderLink, version });

            Controls.Add(body);
            Controls.Add(header);
            Controls.Add(footer);

            timer.Tick += (s, e) => RefreshRuntime();
            VisibleChanged += (s, e) =>
            {
                timer.Enabled = Visible;
                if (Visible)
                    RefreshRuntime();
            };

            RefreshSettings();
            RefreshApps();
            RefreshState();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                app.HideWindow();
                return;
            }
            base.OnFormClosing(e);
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if (WindowState == FormWindowState.Minimized && app.Settings.TrayOnly)
            {
                app.HideWindow();
                WindowState = FormWindowState.Normal;
            }
        }

        public void RefreshState()
        {
            Engine engine = app.Engine;
            switch (engine.State)
            {
                case EngineState.Running:
                    dot.Color = Palette.Active;
                    title.Text = "Etkin";
                    subtitle.Text = AppsSummary();
                    toggle.Text = "Durdur";
                    break;
                case EngineState.Error:
                    dot.Color = Palette.Error;
                    title.Text = "Hata";
                    subtitle.Text = engine.ErrorText;
                    toggle.Text = "Tekrar dene";
                    break;
                default:
                    dot.Color = Palette.Stopped;
                    title.Text = "Kapalı";
                    subtitle.Text = "GoodbyeDPI çalışmıyor, bağlantılar olduğu gibi geçiyor.";
                    toggle.Text = "Başlat";
                    break;
            }
            tips.SetToolTip(subtitle, subtitle.Text);
            RefreshRuntime();
        }

        string AppsSummary()
        {
            List<string> names = app.Settings.Apps.Select(a => a.Name).ToList();
            if (names.Count == 0)
                return "Listede uygulama yok, hiçbir bağlantı işlenmiyor.";
            return "Uygulanıyor: " + string.Join(", ", names);
        }

        public void RefreshSettings()
        {
            syncing = true;
            autoStart.Checked = app.Settings.AutoStart;
            trayOnly.Checked = app.Settings.TrayOnly;
            argsBox.Text = app.Settings.Args;
            ShowInTaskbar = !app.Settings.TrayOnly;
            syncing = false;
        }

        public void RefreshApps()
        {
            var selected = new HashSet<string>(list.SelectedItems.Cast<ListViewItem>().Select(i => ((AppEntry)i.Tag).Name));
            list.BeginUpdate();
            list.Items.Clear();
            images.Images.Clear();
            foreach (AppEntry entry in app.Settings.Apps)
            {
                var item = new ListViewItem(entry.Name) { Tag = entry, UseItemStyleForSubItems = false, ImageKey = entry.Name };
                item.SubItems.Add("");
                item.SubItems.Add("");
                images.Images.Add(entry.Name, AppIcon(entry));
                list.Items.Add(item).Selected = selected.Contains(entry.Name);
            }
            list.EndUpdate();
            emptyHint.Visible = list.Items.Count == 0;
            removeButton.Enabled = list.SelectedItems.Count > 0;
            FitColumns();
            CenterEmptyHint();
            RefreshRuntime();
        }

        void RefreshRuntime()
        {
            if (!Visible || list.Items.Count == 0)
                return;

            // Process list every 2 s is enough for the "Durum" column.
            if (ticks++ % 2 == 0)
            {
                var running = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                foreach (Process p in Process.GetProcesses())
                {
                    running[p.ProcessName + ".exe"] = p.Id;
                    p.Dispose();
                }
                foreach (ListViewItem item in list.Items)
                {
                    var entry = (AppEntry)item.Tag;
                    bool on = running.TryGetValue(entry.Name, out int pid);
                    SetSub(item, 1, on ? "Çalışıyor" : "Kapalı", on ? Palette.Text : Palette.Muted);
                    if (on && (entry.Path == null || !File.Exists(entry.Path)))
                        app.LearnPath(entry, Kernel32.GetProcessPath(pid));
                }
            }

            bool engineOn = app.Engine.State == EngineState.Running;
            foreach (ListViewItem item in list.Items)
            {
                var entry = (AppEntry)item.Tag;
                SetSub(item, 2, engineOn ? app.Engine.ConnectionCount(entry.Name).ToString() : "–", Palette.Text);
            }
        }

        static void SetSub(ListViewItem item, int index, string text, Color color)
        {
            ListViewItem.ListViewSubItem sub = item.SubItems[index];
            if (sub.Text != text)
                sub.Text = text;
            if (sub.ForeColor != color)
                sub.ForeColor = color;
        }

        static Image AppIcon(AppEntry entry)
        {
            Bitmap bmp = entry.Path != null && File.Exists(entry.Path) ? ShellIcons.Get(entry.Path) : null;
            return bmp ?? ShellIcons.GenericExe() ?? new Bitmap(1, 1);
        }

        void FitColumns()
        {
            int rest = list.Columns[1].Width + list.Columns[2].Width;
            int w = list.ClientSize.Width - rest;
            if (w > S(80))
                list.Columns[0].Width = w;
        }

        void CenterEmptyHint()
        {
            emptyHint.Location = new Point(
                Math.Max(0, (list.ClientSize.Width - emptyHint.PreferredWidth) / 2),
                Math.Max(S(28), (list.ClientSize.Height - emptyHint.PreferredHeight) / 2));
        }

        void ApplyArgs()
        {
            string value = argsBox.Text.Trim();
            if (value.Length == 0)
                argsBox.Text = value = Settings.DefaultArgs;
            app.SetArgs(value);
        }

        void AddApps()
        {
            using (var picker = new ProcessPickerForm(app.Settings.TargetNames, app.WindowIcon))
            {
                if (picker.ShowDialog(this) == DialogResult.OK)
                    app.AddApps(picker.Result);
            }
        }

        void RemoveSelected()
        {
            var names = list.SelectedItems.Cast<ListViewItem>().Select(i => ((AppEntry)i.Tag).Name).ToList();
            if (names.Count > 0)
                app.RemoveApps(names);
        }

        ContextMenuStrip BuildListMenu()
        {
            var menu = new ContextMenuStrip { Renderer = MenuColors.Renderer(), Font = Base };
            var reveal = new ToolStripMenuItem("Dosya konumunu aç", null, (s, e) =>
            {
                var entry = list.SelectedItems.Count > 0 ? (AppEntry)list.SelectedItems[0].Tag : null;
                if (entry?.Path != null && File.Exists(entry.Path))
                    Process.Start("explorer.exe", "/select,\"" + entry.Path + "\"");
            });
            var remove = new ToolStripMenuItem("Kaldır", null, (s, e) => RemoveSelected()) { ShortcutKeyDisplayString = "Del" };
            menu.Items.AddRange(new ToolStripItem[] { reveal, new ToolStripSeparator(), remove });
            menu.Opening += (s, e) =>
            {
                e.Cancel = list.SelectedItems.Count == 0;
                var entry = list.SelectedItems.Count > 0 ? (AppEntry)list.SelectedItems[0].Tag : null;
                reveal.Enabled = entry?.Path != null && File.Exists(entry.Path);
            };
            return menu;
        }

        static LinkLabel Link(string text, Action onClick)
        {
            var link = new LinkLabel
            {
                Text = text,
                AutoSize = true,
                LinkColor = Palette.Link,
                ActiveLinkColor = Palette.Link,
                VisitedLinkColor = Palette.Link,
                LinkBehavior = LinkBehavior.HoverUnderline,
            };
            link.LinkClicked += (s, e) => onClick();
            return link;
        }
    }
}
