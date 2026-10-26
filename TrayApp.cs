using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;

namespace GdpiTray
{
    /// <summary>Tray icon, settings and engine; the window is created on demand and only hidden on close.</summary>
    internal sealed class TrayApp : ApplicationContext
    {
        public readonly Settings Settings;
        public readonly Engine Engine;
        public readonly Icon WindowIcon;

        readonly SynchronizationContext ui;
        readonly NotifyIcon tray;
        readonly ToolStripMenuItem toggleItem;
        readonly ToolStripMenuItem autoStartItem;
        readonly Icon iconActive, iconStopped, iconError;
        readonly FileSystemWatcher hostsWatcher;
        readonly System.Windows.Forms.Timer hostsDebounce = new System.Windows.Forms.Timer { Interval = 1500 };
        MainForm form;
        LogForm logForm;
        EngineState lastState;

        public TrayApp(Settings settings, bool showWindow)
        {
            Settings = settings;
            ui = SynchronizationContext.Current;
            WindowIcon = LoadWindowIcon();

            int size = SystemInformation.SmallIconSize.Width;
            iconActive = Icons.TileIcon(size, Palette.Active);
            iconStopped = Icons.TileIcon(size, Palette.Stopped);
            iconError = Icons.TileIcon(size, Palette.Error);

            var menu = new ContextMenuStrip { Renderer = MenuColors.Renderer(), Font = Ui.Base, ShowImageMargin = false, ShowCheckMargin = true };
            var showItem = new ToolStripMenuItem("Pencereyi aç", null, (s, e) => ShowWindow()) { Font = Ui.Semibold };
            toggleItem = new ToolStripMenuItem("Durdur", null, (s, e) => ToggleActive());
            autoStartItem = new ToolStripMenuItem("Windows açıldığında başlat", null, (s, e) => SetAutoStart(!Settings.AutoStart));
            menu.Items.AddRange(new ToolStripItem[]
            {
                showItem,
                toggleItem,
                new ToolStripSeparator(),
                autoStartItem,
                new ToolStripSeparator(),
                new ToolStripMenuItem("Çıkış", null, (s, e) => Exit()),
            });

            tray = new NotifyIcon { Icon = iconStopped, Text = "GoodbyeDPI Tray", ContextMenuStrip = menu, Visible = true };
            tray.MouseClick += (s, e) => { if (e.Button == MouseButtons.Left) ShowWindow(); };

            Engine = new Engine();
            Engine.SetTargets(Settings.TargetNames);
            Engine.StateChanged += (s, e) => OnEngineState();

            hostsWatcher = new FileSystemWatcher(AppPaths.EngineDir, "hosts.txt")
            {
                NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.FileName,
            };
            FileSystemEventHandler onHosts = (s, e) => ui.Post(_ => { hostsDebounce.Stop(); hostsDebounce.Start(); }, null);
            hostsWatcher.Changed += onHosts;
            hostsWatcher.Created += onHosts;
            hostsWatcher.Renamed += (s, e) => onHosts(s, e);
            try { hostsWatcher.EnableRaisingEvents = Directory.Exists(AppPaths.EngineDir); } catch (ArgumentException) { }
            hostsDebounce.Tick += (s, e) =>
            {
                hostsDebounce.Stop();
                if (Engine.State != EngineState.Running)
                    return;
                AppLog.Write("hosts.txt değişti, GoodbyeDPI yeniden başlatılıyor.");
                Engine.Restart(Settings.Args);
            };

            UpdateTray();
            if (showWindow)
                ShowWindow();
            if (Settings.Active)
                StartEngine(interactive: showWindow);
        }

        // ---- Window -------------------------------------------------------

        public void ShowWindow()
        {
            if (form == null || form.IsDisposed)
                form = new MainForm(this);
            if (!form.Visible)
                form.Show();
            if (form.WindowState == FormWindowState.Minimized)
                form.WindowState = FormWindowState.Normal;
            form.Activate();
            User32.SetForegroundWindow(form.Handle);
        }

        public void HideWindow()
        {
            form?.Hide();
            if (!Settings.HintShown)
            {
                Settings.HintShown = true;
                Save();
                tray.ShowBalloonTip(4000, "GoodbyeDPI Tray arka planda",
                    "Pencere kapandı ama çalışmaya devam ediyor. Çıkmak için tepsideki simgeye sağ tıklayın.", ToolTipIcon.None);
            }
        }

        public void ShowLog()
        {
            if (logForm == null || logForm.IsDisposed)
                logForm = new LogForm(WindowIcon);
            logForm.Show();
            logForm.Activate();
        }

        public void OpenFolder() => Process.Start("explorer.exe", "\"" + AppPaths.Root.TrimEnd('\\') + "\"");

        public void OpenHosts()
        {
            try
            {
                if (!File.Exists(AppPaths.HostsFile))
                    File.WriteAllText(AppPaths.HostsFile, "");
                Process.Start("notepad.exe", "\"" + AppPaths.HostsFile + "\"");
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is System.ComponentModel.Win32Exception)
            {
                MessageBox.Show(form, "hosts.txt açılamadı: " + ex.Message, "GoodbyeDPI Tray", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        // ---- Engine -------------------------------------------------------

        public void ToggleActive()
        {
            if (Engine.State == EngineState.Running)
            {
                Engine.Stop();
                Settings.Active = false;
                Save();
            }
            else
            {
                StartEngine(interactive: true);
            }
        }

        void StartEngine(bool interactive)
        {
            Process[] others = Engine.FindForeignInstances();
            if (others.Length > 0)
            {
                string pids = string.Join(", ", others.Select(p => p.Id));
                bool kill = interactive && MessageBox.Show(form,
                    "Başka bir goodbyedpi.exe çalışıyor (PID " + pids + "), muhtemelen 2_any_country.cmd ile açılmış.\n\n" +
                    "O kopya tüm uygulamalara uygulanır ve bununla çakışır. Kapatılsın mı?",
                    "GoodbyeDPI Tray", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.Yes;
                foreach (Process p in others)
                {
                    if (kill)
                    {
                        try { p.Kill(); p.WaitForExit(2000); } catch (Exception) { }
                    }
                    p.Dispose();
                }
                AppLog.Write(kill
                    ? "Diğer goodbyedpi.exe kapatıldı (PID " + pids + ")."
                    : "Uyarı: başka bir goodbyedpi.exe çalışıyor (PID " + pids + "); o kopya tüm uygulamalara uygulanır.");
            }

            Engine.Start(Settings.Args);
            if (!Settings.Active)
            {
                Settings.Active = true;
                Save();
            }
        }

        void OnEngineState()
        {
            UpdateTray();
            form?.RefreshState();
            if (Engine.State == EngineState.Error && lastState != EngineState.Error && (form == null || !form.Visible))
                tray.ShowBalloonTip(5000, "GoodbyeDPI çalışmıyor", Engine.ErrorText, ToolTipIcon.Warning);
            lastState = Engine.State;
        }

        void UpdateTray()
        {
            string state;
            switch (Engine?.State ?? EngineState.Stopped)
            {
                case EngineState.Running:
                    tray.Icon = iconActive;
                    state = "Etkin";
                    break;
                case EngineState.Error:
                    tray.Icon = iconError;
                    state = "Hata";
                    break;
                default:
                    tray.Icon = iconStopped;
                    state = "Kapalı";
                    break;
            }
            string text = "GoodbyeDPI Tray: " + state;
            tray.Text = text.Length > 63 ? text.Substring(0, 63) : text;
            toggleItem.Text = Engine?.State == EngineState.Running ? "Durdur" : "Başlat";
            autoStartItem.Checked = Settings.AutoStart;
        }

        // ---- Settings -----------------------------------------------------

        public void AddApps(IEnumerable<AppEntry> entries)
        {
            bool changed = false;
            foreach (AppEntry e in entries)
            {
                if (Settings.HasApp(e.Name))
                    continue;
                Settings.Apps.Add(e);
                AppLog.Write("Eklendi: " + e.Name);
                changed = true;
            }
            if (changed)
                AppsChanged();
        }

        public void RemoveApps(IEnumerable<string> names)
        {
            var set = new HashSet<string>(names, StringComparer.OrdinalIgnoreCase);
            if (Settings.Apps.RemoveAll(a => set.Contains(a.Name)) == 0)
                return;
            AppLog.Write("Çıkarıldı: " + string.Join(", ", set));
            AppsChanged();
        }

        /// <summary>Remembers where an app lives once it is seen running (only used for its icon).</summary>
        public void LearnPath(AppEntry entry, string path)
        {
            if (path == null || string.Equals(entry.Path, path, StringComparison.OrdinalIgnoreCase))
                return;
            entry.Path = path;
            Save();
            form?.RefreshApps();
        }

        void AppsChanged()
        {
            Save();
            Engine.SetTargets(Settings.TargetNames);
            form?.RefreshApps();
            form?.RefreshState();
        }

        public void SetAutoStart(bool enabled)
        {
            try
            {
                StartupTasks.SetAutoStart(enabled, Application.ExecutablePath);
                Settings.AutoStart = enabled;
                Save();
                AppLog.Write(enabled ? "Windows ile başlatma açıldı." : "Windows ile başlatma kapatıldı.");
            }
            catch (Exception ex)
            {
                AppLog.Write("Başlangıç görevi ayarlanamadı: " + ex.Message);
                MessageBox.Show(form, "Başlangıç görevi ayarlanamadı:\n" + ex.Message, "GoodbyeDPI Tray", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            UpdateTray();
            form?.RefreshSettings();
        }

        public void SetTrayOnly(bool enabled)
        {
            Settings.TrayOnly = enabled;
            Save();
            form?.RefreshSettings();
        }

        public void SetArgs(string args)
        {
            if (args == Settings.Args)
                return;
            Settings.Args = args;
            Save();
            AppLog.Write("Parametreler: " + args);
            if (Engine.State == EngineState.Running)
                Engine.Restart(args);
        }

        void Save() => Settings.Save(AppPaths.SettingsFile);

        void Exit()
        {
            Engine.Stop();
            hostsWatcher.Dispose();
            tray.Visible = false;
            tray.Dispose();
            logForm?.Close();
            form?.Dispose();
            ExitThread();
        }

        static Icon LoadWindowIcon()
        {
            using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream("app.ico"))
            {
                if (s != null)
                    return new Icon(s);
            }
            return Icons.TileIcon(32, Palette.Brand);
        }
    }
}
