using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace GdpiTray
{
    internal static class AppPaths
    {
        public static string Root = AppDomain.CurrentDomain.BaseDirectory;

        public static string EngineDir => Path.Combine(Root, "engine");
        public static string SettingsFile => Path.Combine(Root, "settings.ini");
        public static string LogFile => Path.Combine(Root, "log.txt");
        public static string HostsFile => Path.Combine(EngineDir, "hosts.txt");
    }

    /// <summary>Session log: kept in memory for the log window and mirrored to log.txt.</summary>
    internal static class AppLog
    {
        const int MaxLines = 1000;
        static readonly Queue<string> lines = new Queue<string>();
        static StreamWriter file;

        public static event Action<string> LineAdded;

        public static void Open(string path)
        {
            try
            {
                file = new StreamWriter(path, false, new UTF8Encoding(false)) { AutoFlush = true };
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        public static void Write(string message)
        {
            string line = DateTime.Now.ToString("HH:mm:ss") + "  " + message;
            lock (lines)
            {
                lines.Enqueue(line);
                while (lines.Count > MaxLines)
                    lines.Dequeue();
                try { file?.WriteLine(line); } catch (IOException) { }
            }
            LineAdded?.Invoke(line);
        }

        public static string[] Snapshot()
        {
            lock (lines)
                return lines.ToArray();
        }
    }
}
