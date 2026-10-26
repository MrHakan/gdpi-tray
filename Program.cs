using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Security.Principal;
using System.Threading;
using System.Windows.Forms;

namespace GdpiTray
{
    internal static class Program
    {
        const string InstanceMutex = @"Local\GdpiTray.Instance";
        const string ShowEvent = @"Local\GdpiTray.Show";

        [STAThread]
        static void Main(string[] args)
        {
            bool autostart = args.Any(a => string.Equals(a, "--autostart", StringComparison.OrdinalIgnoreCase));
            string exe = Application.ExecutablePath;

            if (args.Any(a => string.Equals(a, "--cleanup", StringComparison.OrdinalIgnoreCase)))
            {
                // Run by the uninstaller (elevated): remove the scheduled tasks.
                if (IsElevated())
                    StartupTasks.RemoveAll();
                return;
            }

            if (!IsElevated())
            {
                // Normal double-click: let the scheduled task start us elevated, no UAC.
                // Only the very first run (or after moving the folder) asks once.
                if (StartupTasks.TryRunLaunchTask(exe))
                    return;
                try
                {
                    Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true, Verb = "runas" });
                }
                catch (Win32Exception)
                {
                    MessageBox.Show("GoodbyeDPI Tray yönetici izniyle çalışmalı. İzni bir kez verdikten sonra bir daha sorulmaz.",
                        "GoodbyeDPI Tray", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
                return;
            }

            AppLog.Open(AppPaths.LogFile);
            try
            {
                StartupTasks.RegisterLaunchTask(exe);
            }
            catch (Exception ex)
            {
                AppLog.Write("Yönetici başlatma görevi kaydedilemedi: " + ex.Message);
            }

            using (var mutex = new Mutex(true, InstanceMutex, out bool first))
            {
                if (!first)
                {
                    if (!autostart && EventWaitHandle.TryOpenExisting(ShowEvent, out EventWaitHandle show))
                        using (show)
                            show.Set();
                    return;
                }

                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
                SynchronizationContext ui = SynchronizationContext.Current;

                Settings settings = Settings.Load(AppPaths.SettingsFile);
                settings.Save(AppPaths.SettingsFile);
                try
                {
                    // Keep the logon task in sync with the setting and the current exe path.
                    StartupTasks.SetAutoStart(settings.AutoStart, exe);
                }
                catch (Exception ex)
                {
                    AppLog.Write("Başlangıç görevi güncellenemedi: " + ex.Message);
                }

                AppLog.Write("GoodbyeDPI Tray açıldı" + (autostart ? " (Windows başlangıcı)." : "."));
                var app = new TrayApp(settings, showWindow: !autostart || !settings.TrayOnly);

                using (var show = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEvent))
                {
                    RegisteredWaitHandle wait = ThreadPool.RegisterWaitForSingleObject(show,
                        (state, timedOut) => ui.Post(_ => app.ShowWindow(), null), null, Timeout.Infinite, false);
                    Application.Run(app);
                    wait.Unregister(null);
                }
                GC.KeepAlive(mutex);
            }
        }

        static bool IsElevated()
        {
            using (WindowsIdentity id = WindowsIdentity.GetCurrent())
                return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
        }
    }
}
