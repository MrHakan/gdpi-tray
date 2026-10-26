using System;
using System.IO;
using System.Linq;
using System.Security;
using System.Security.Principal;
using System.Xml.Linq;

namespace GdpiTray
{
    /// <summary>
    /// Two scheduled tasks under \GoodbyeDPI Tray, both "run with highest privileges":
    ///  - Launch: no trigger. An unelevated start of the exe runs this task, which
    ///            starts the app elevated without a UAC prompt.
    ///  - Logon:  runs at sign-in with --autostart (the "start with Windows" option).
    /// Registering needs elevation once; running a task does not.
    /// </summary>
    internal static class StartupTasks
    {
        const string FolderPath = @"\GoodbyeDPI Tray";
        const string LaunchTask = "Launch";
        const string LogonTask = "Logon";
        const int CreateOrUpdate = 6;
        const int LogonInteractiveToken = 3;
        static readonly XNamespace Ns = "http://schemas.microsoft.com/windows/2004/02/mit/task";

        /// <summary>Runs the Launch task if it points at this executable. Works unelevated.</summary>
        public static bool TryRunLaunchTask(string exePath)
        {
            try
            {
                dynamic task = Connect().GetFolder(FolderPath).GetTask(LaunchTask);
                string command = XDocument.Parse((string)task.Xml).Descendants(Ns + "Command").FirstOrDefault()?.Value;
                if (command == null || !SamePath(command, exePath))
                    return false;
                task.Run(null);
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }

        public static void RegisterLaunchTask(string exePath) => Register(LaunchTask, exePath, "", logon: false);

        public static void SetAutoStart(bool enabled, string exePath)
        {
            if (enabled)
            {
                Register(LogonTask, exePath, "--autostart", logon: true);
                return;
            }
            try
            {
                GetFolder(Connect()).DeleteTask(LogonTask, 0);
            }
            catch (Exception) { } // not registered
        }

        /// <summary>Deletes both tasks and their folder (used by the uninstaller).</summary>
        public static void RemoveAll()
        {
            dynamic service = Connect();
            try
            {
                dynamic folder = service.GetFolder(FolderPath);
                foreach (string name in new[] { LaunchTask, LogonTask })
                {
                    try { folder.DeleteTask(name, 0); } catch (Exception) { }
                }
                service.GetFolder(@"\").DeleteFolder(FolderPath.TrimStart('\\'), 0);
            }
            catch (Exception) { } // nothing registered
        }

        static void Register(string name, string exePath, string args, bool logon)
        {
            string sid = WindowsIdentity.GetCurrent().User.Value;
            string xml = BuildXml(sid, exePath, args, logon);
            dynamic folder = GetFolder(Connect());
            try
            {
                // Explicitly let this user read and run the task from an unelevated process.
                string sddl = "D:(A;;FA;;;BA)(A;;FA;;;SY)(A;;FRFX;;;" + sid + ")";
                folder.RegisterTask(name, xml, CreateOrUpdate, null, null, LogonInteractiveToken, sddl);
            }
            catch (Exception)
            {
                folder.RegisterTask(name, xml, CreateOrUpdate, null, null, LogonInteractiveToken, null);
            }
        }

        static dynamic Connect()
        {
            dynamic service = Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service"));
            service.Connect();
            return service;
        }

        static dynamic GetFolder(dynamic service)
        {
            try
            {
                return service.GetFolder(FolderPath);
            }
            catch (Exception)
            {
                return service.GetFolder(@"\").CreateFolder(FolderPath.TrimStart('\\'), null);
            }
        }

        static bool SamePath(string a, string b)
        {
            try
            {
                return string.Equals(Path.GetFullPath(a.Trim('"')), Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase);
            }
            catch (Exception)
            {
                return false;
            }
        }

        static string BuildXml(string sid, string exePath, string args, bool logon)
        {
            string e(string s) => SecurityElement.Escape(s);
            string trigger = logon
                ? "<Triggers><LogonTrigger><Enabled>true</Enabled><UserId>" + e(sid) + "</UserId></LogonTrigger></Triggers>"
                : "";
            // Priority 4 = normal; the scheduler default (7) would run the packet gate below normal.
            return
$@"<?xml version=""1.0"" encoding=""UTF-16""?>
<Task version=""1.2"" xmlns=""http://schemas.microsoft.com/windows/2004/02/mit/task"">
  <RegistrationInfo>
    <Author>GoodbyeDPI Tray</Author>
    <Description>{(logon ? "GoodbyeDPI Tray'i oturum açılınca başlatır." : "GoodbyeDPI Tray'i UAC sormadan yönetici olarak açar.")}</Description>
  </RegistrationInfo>
  {trigger}
  <Principals>
    <Principal id=""Author"">
      <UserId>{e(sid)}</UserId>
      <LogonType>InteractiveToken</LogonType>
      <RunLevel>HighestAvailable</RunLevel>
    </Principal>
  </Principals>
  <Settings>
    <MultipleInstancesPolicy>{(logon ? "IgnoreNew" : "Parallel")}</MultipleInstancesPolicy>
    <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
    <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
    <AllowHardTerminate>true</AllowHardTerminate>
    <StartWhenAvailable>false</StartWhenAvailable>
    <RunOnlyIfNetworkAvailable>false</RunOnlyIfNetworkAvailable>
    <IdleSettings>
      <StopOnIdleEnd>false</StopOnIdleEnd>
      <RestartOnIdle>false</RestartOnIdle>
    </IdleSettings>
    <AllowStartOnDemand>true</AllowStartOnDemand>
    <Enabled>true</Enabled>
    <Hidden>false</Hidden>
    <RunOnlyIfIdle>false</RunOnlyIfIdle>
    <WakeToRun>false</WakeToRun>
    <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>
    <Priority>4</Priority>
  </Settings>
  <Actions Context=""Author"">
    <Exec>
      <Command>{e(exePath)}</Command>
      {(args.Length > 0 ? "<Arguments>" + e(args) + "</Arguments>" : "")}
      <WorkingDirectory>{e(Path.GetDirectoryName(exePath))}</WorkingDirectory>
    </Exec>
  </Actions>
</Task>";
        }
    }
}
