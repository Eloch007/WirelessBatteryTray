using System;
using System.IO;
using System.Text;

namespace WirelessBatteryTray
{
    internal static class Logger
    {
        private static readonly object Gate = new object();

        public static void Info(string message)
        {
            Write("INFO", message);
        }

        public static void Error(string message, Exception exception)
        {
            string text = message;
            if (exception != null)
            {
                text += Environment.NewLine + exception.ToString();
            }
            Write("ERROR", text);
        }

        private static void Write(string level, string message)
        {
            try
            {
                lock (Gate)
                {
                    string directory = AppSettings.DataDirectory;
                    Directory.CreateDirectory(directory);
                    string path = Path.Combine(directory, "app.log");
                    try
                    {
                        FileInfo info = new FileInfo(path);
                        if (info.Exists && info.Length > 1024 * 1024)
                        {
                            string old = path + ".old";
                            if (File.Exists(old)) File.Delete(old);
                            File.Move(path, old);
                        }
                    }
                    catch { }

                    string line = string.Format("{0:yyyy-MM-dd HH:mm:ss.fff} [{1}] {2}{3}",
                        DateTime.Now, level, message, Environment.NewLine);
                    File.AppendAllText(path, line, new UTF8Encoding(false));
                }
            }
            catch
            {
                // Logging must never be able to take the tray down.
            }
        }
    }
}
