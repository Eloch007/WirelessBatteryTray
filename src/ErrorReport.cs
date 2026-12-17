using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Text;

namespace WirelessBatteryTray
{
    /// <summary>
    /// Builds a small, human-readable diagnostic bundle. Installer failures use the matching
    /// PowerShell helper; this file covers runtime errors and the tray menu's report action.
    /// Reporting must never throw into the application's normal error handling.
    /// </summary>
    internal static class ErrorReport
    {
        public static string Write(string context, Exception exception, string details)
        {
            try
            {
                string directory = Path.Combine(AppSettings.DataDirectory, "reports");
                Directory.CreateDirectory(directory);
                string safe = (context ?? "error").Replace(" ", "-");
                string path = Path.Combine(directory, "WBT-report-" + safe + "-" +
                    DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".txt");

                StringBuilder sb = new StringBuilder();
                sb.AppendLine("WirelessBatteryTray error report");
                sb.AppendLine("time: " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss zzz"));
                sb.AppendLine("context: " + context);
                Version version = Assembly.GetExecutingAssembly().GetName().Version;
                sb.AppendLine("app version: " + (version == null ? "" : version.ToString()));
                sb.AppendLine("OS: " + Environment.OSVersion.VersionString);
                sb.AppendLine("runtime: .NET " + Environment.Version);
                sb.AppendLine("data directory: " + AppSettings.DataDirectory);
                sb.AppendLine("command line: " + Environment.CommandLine);
                try
                {
                    Process p = Process.GetCurrentProcess();
                    sb.AppendLine("working set MB: " + Math.Round(p.WorkingSet64 / 1048576.0, 2));
                    sb.AppendLine("private MB: " + Math.Round(p.PrivateMemorySize64 / 1048576.0, 2));
                }
                catch { }
                if (!string.IsNullOrWhiteSpace(details))
                {
                    sb.AppendLine();
                    sb.AppendLine("--- details ---");
                    sb.AppendLine(details);
                }
                if (exception != null)
                {
                    sb.AppendLine();
                    sb.AppendLine("--- exception ---");
                    sb.AppendLine(exception.ToString());
                }
                try
                {
                    string log = Path.Combine(AppSettings.DataDirectory, "app.log");
                    if (File.Exists(log))
                    {
                        string[] lines = File.ReadAllLines(log);
                        int start = Math.Max(0, lines.Length - 120);
                        sb.AppendLine();
                        sb.AppendLine("--- app.log (last " + (lines.Length - start) + " lines) ---");
                        for (int i = start; i < lines.Length; i++) sb.AppendLine(lines[i]);
                    }
                }
                catch { }
                File.WriteAllText(path, sb.ToString(), new UTF8Encoding(true));
                return path;
            }
            catch
            {
                return null;
            }
        }
    }
}
