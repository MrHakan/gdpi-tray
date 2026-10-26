using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace GdpiTray
{
    internal sealed class AppEntry
    {
        public string Name;   // executable file name, the match key ("Discord.exe")
        public string Path;   // last known full path, only used for the icon

        public AppEntry(string name, string path)
        {
            Name = name;
            Path = path;
        }
    }

    /// <summary>settings.ini next to the executable; plain key=value lines.</summary>
    internal sealed class Settings
    {
        // Same as 2_any_country.cmd, with hosts.txt resolved from the engine folder.
        public const string DefaultArgs = "--blacklist hosts.txt -5";

        public bool AutoStart;
        public bool TrayOnly = true;
        public bool Active = true;
        public bool HintShown;
        public string Args = DefaultArgs;
        public readonly List<AppEntry> Apps = new List<AppEntry>();

        public IEnumerable<string> TargetNames => Apps.Select(a => a.Name);

        public bool HasApp(string name) => Apps.Any(a => string.Equals(a.Name, name, StringComparison.OrdinalIgnoreCase));

        public static Settings Load(string file)
        {
            var s = new Settings();
            if (!File.Exists(file))
            {
                s.Apps.Add(new AppEntry("Discord.exe", FindDiscord()));
                return s;
            }

            foreach (string raw in File.ReadAllLines(file, Encoding.UTF8))
            {
                string line = raw.Trim();
                int eq = line.IndexOf('=');
                if (line.Length == 0 || line[0] == '#' || eq < 1)
                    continue;
                string key = line.Substring(0, eq).Trim().ToLowerInvariant();
                string value = line.Substring(eq + 1).Trim();
                switch (key)
                {
                    case "autostart": s.AutoStart = value == "1"; break;
                    case "trayonly": s.TrayOnly = value == "1"; break;
                    case "active": s.Active = value == "1"; break;
                    case "hintshown": s.HintShown = value == "1"; break;
                    case "args": s.Args = value; break;
                    case "app":
                        string[] parts = value.Split(new[] { '|' }, 2);
                        if (parts[0].Length > 0 && !s.HasApp(parts[0]))
                            s.Apps.Add(new AppEntry(parts[0], parts.Length > 1 && parts[1].Length > 0 ? parts[1] : null));
                        break;
                }
            }
            return s;
        }

        public void Save(string file)
        {
            var sb = new StringBuilder();
            sb.AppendLine("# GoodbyeDPI Tray");
            sb.AppendLine("autostart=" + (AutoStart ? "1" : "0"));
            sb.AppendLine("trayonly=" + (TrayOnly ? "1" : "0"));
            sb.AppendLine("active=" + (Active ? "1" : "0"));
            sb.AppendLine("hintshown=" + (HintShown ? "1" : "0"));
            sb.AppendLine("args=" + Args);
            foreach (AppEntry app in Apps)
                sb.AppendLine("app=" + app.Name + "|" + app.Path);
            try
            {
                File.WriteAllText(file, sb.ToString(), new UTF8Encoding(false));
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                AppLog.Write("Ayarlar kaydedilemedi: " + ex.Message);
            }
        }

        static string FindDiscord()
        {
            try
            {
                string root = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Discord");
                if (!Directory.Exists(root))
                    return null;
                return Directory.GetDirectories(root, "app-*")
                    .OrderByDescending(d => d, StringComparer.OrdinalIgnoreCase)
                    .Select(d => System.IO.Path.Combine(d, "Discord.exe"))
                    .FirstOrDefault(File.Exists);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                return null;
            }
        }
    }
}
