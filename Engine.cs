using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;

namespace GdpiTray
{
    internal enum EngineState { Stopped, Running, Error }

    /// <summary>Owns the gate and the goodbyedpi.exe child process. Call from the UI thread.</summary>
    internal sealed class Engine
    {
        static bool dllLoaded;

        readonly SynchronizationContext ui;
        readonly IntPtr job;
        IEnumerable<string> targets = Array.Empty<string>();
        Gate gate;
        Process proc;
        string lastOutput;

        public Engine()
        {
            ui = SynchronizationContext.Current ?? new SynchronizationContext();
            job = CreateKillOnCloseJob();
        }

        public EngineState State { get; private set; }
        public string ErrorText { get; private set; }
        public event EventHandler StateChanged;

        public string GoodbyeDpiExe => Path.Combine(AppPaths.EngineDir, "goodbyedpi.exe");

        public void SetTargets(IEnumerable<string> names)
        {
            targets = names.ToArray();
            gate?.SetTargets(targets);
        }

        public int ConnectionCount(string name) => gate?.ConnectionCount(name) ?? 0;

        /// <summary>goodbyedpi.exe processes this app did not start (a .cmd window or the service).</summary>
        public Process[] FindForeignInstances()
        {
            int own = proc?.Id ?? -1;
            return Process.GetProcessesByName("goodbyedpi").Where(p => p.Id != own).ToArray();
        }

        public void Start(string args)
        {
            if (State == EngineState.Running)
                return;

            foreach (string f in new[] { "goodbyedpi.exe", "WinDivert.dll", "WinDivert64.sys" })
            {
                if (!File.Exists(Path.Combine(AppPaths.EngineDir, f)))
                {
                    Fail(f + " bulunamadı (" + AppPaths.EngineDir + ").");
                    return;
                }
            }
            if (!dllLoaded)
            {
                // P/Invoke binds to the already-loaded module, so the DLL can live in engine\.
                dllLoaded = Kernel32.LoadLibrary(Path.Combine(AppPaths.EngineDir, "WinDivert.dll")) != IntPtr.Zero;
            }

            var g = new Gate(Gate.BuildFilter(args), targets);
            g.Faulted += msg => ui.Post(_ => { if (gate == g) Fail("Paket filtresi durdu: " + msg); }, null);
            try
            {
                g.Start();
            }
            catch (Win32Exception ex)
            {
                Fail(DescribeWinDivertError(ex.NativeErrorCode));
                return;
            }
            catch (DllNotFoundException)
            {
                Fail("WinDivert.dll yüklenemedi.");
                return;
            }
            gate = g;

            lastOutput = null;
            var p = new Process
            {
                StartInfo = new ProcessStartInfo(GoodbyeDpiExe, args)
                {
                    WorkingDirectory = AppPaths.EngineDir,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                },
                EnableRaisingEvents = true,
            };
            p.OutputDataReceived += OnOutput;
            p.ErrorDataReceived += OnOutput;
            p.Exited += OnExited;
            try
            {
                p.Start();
            }
            catch (Win32Exception ex)
            {
                StopGate();
                Fail("goodbyedpi.exe başlatılamadı: " + ex.Message);
                return;
            }
            if (job != IntPtr.Zero)
                Kernel32.AssignProcessToJobObject(job, p.Handle);
            p.BeginOutputReadLine();
            p.BeginErrorReadLine();
            proc = p;

            AppLog.Write("Başlatıldı: goodbyedpi.exe " + args + " (PID " + p.Id + ")");
            AppLog.Write("Uygulamalar: " + (targets.Any() ? string.Join(", ", targets) : "(liste boş)"));
            ErrorText = null;
            SetState(EngineState.Running);
        }

        public void Stop()
        {
            bool wasRunning = proc != null || gate != null;
            StopProcess();
            StopGate();
            if (wasRunning)
                AppLog.Write("Durduruldu.");
            ErrorText = null;
            SetState(EngineState.Stopped);
        }

        public void Restart(string args)
        {
            StopProcess();
            StopGate();
            State = EngineState.Stopped;
            Start(args);
        }

        void StopProcess()
        {
            Process p = proc;
            proc = null;
            if (p == null)
                return;
            try
            {
                if (!p.HasExited)
                {
                    p.Kill();
                    p.WaitForExit(3000);
                }
            }
            catch (Exception ex) when (ex is Win32Exception || ex is InvalidOperationException) { }
            p.Dispose();
        }

        void StopGate()
        {
            Gate g = gate;
            gate = null;
            if (g == null)
                return;
            g.Stop();
            AppLog.Write($"Filtre: {g.PacketsToEngine} paket goodbyedpi'a, {g.PacketsDirect} paket doğrudan gönderildi.");
        }

        void OnOutput(object sender, DataReceivedEventArgs e)
        {
            if (string.IsNullOrWhiteSpace(e.Data))
                return;
            lastOutput = e.Data.Trim();
            AppLog.Write("goodbyedpi: " + lastOutput);
        }

        void OnExited(object sender, EventArgs e)
        {
            var p = (Process)sender;
            int code = -1;
            try
            {
                p.WaitForExit(); // flushes the redirected output
                code = p.ExitCode;
            }
            catch (Exception ex) when (ex is InvalidOperationException || ex is ObjectDisposedException) { }

            ui.Post(_ =>
            {
                if (proc != p)
                    return; // stopped on purpose
                proc = null;
                p.Dispose();
                StopGate();
                Fail("goodbyedpi.exe kapandı (kod " + code + ")" + (lastOutput != null ? ": " + lastOutput : "."));
            }, null);
        }

        void Fail(string message)
        {
            ErrorText = message;
            AppLog.Write("Hata: " + message);
            SetState(EngineState.Error);
        }

        void SetState(EngineState s)
        {
            State = s;
            StateChanged?.Invoke(this, EventArgs.Empty);
        }

        static string DescribeWinDivertError(int code)
        {
            switch (code)
            {
                case 2: return "WinDivert sürücüsü bulunamadı (WinDivert64.sys eksik).";
                case 5: return "Yönetici yetkisi yok.";
                case 87: return "WinDivert filtresi geçersiz.";
                case 577: return "WinDivert sürücüsünün imzası doğrulanamadı.";
                case 654: return "Farklı sürümde bir WinDivert sürücüsü yüklü. Bilgisayarı yeniden başlatın.";
                case 1060:
                case 1275: return "WinDivert sürücüsü engellendi (antivirüs veya Windows güvenliği).";
                case 1753: return "Temel Filtreleme Altyapısı (BFE) hizmeti çalışmıyor.";
                default: return "WinDivert açılamadı: " + new Win32Exception(code).Message + " (" + code + ")";
            }
        }

        static IntPtr CreateKillOnCloseJob()
        {
            // If this app dies, Windows kills goodbyedpi with it, so the bypass
            // never keeps running for every app without the gate in front of it.
            IntPtr h = Kernel32.CreateJobObject(IntPtr.Zero, null);
            if (h == IntPtr.Zero)
                return IntPtr.Zero;
            var info = new Kernel32.JOBOBJECT_EXTENDED_LIMIT_INFORMATION();
            info.BasicLimitInformation.LimitFlags = Kernel32.JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE;
            if (!Kernel32.SetInformationJobObject(h, Kernel32.JobObjectExtendedLimitInformation, ref info, Marshal.SizeOf(info)))
            {
                Kernel32.CloseHandle(h);
                return IntPtr.Zero;
            }
            return h;
        }
    }
}
