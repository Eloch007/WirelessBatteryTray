using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;

namespace WirelessBatteryTray
{
    internal static class Program
    {
        internal static uint ShowPanelMessage;

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern uint RegisterWindowMessageW(string messageName);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern bool PostMessageW(IntPtr hWnd, uint message, IntPtr wParam, IntPtr lParam);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int MessageBoxW(IntPtr hWnd, string text, string caption, uint type);

        [STAThread]
        private static void Main(string[] args)
        {
            ShowPanelMessage = RegisterWindowMessageW("WirelessBatteryTray.ShowPanel.v2");

            bool createdNew;
            Mutex mutex = null;
            try
            {
                mutex = new Mutex(true, @"Local\WirelessBatteryTray.SingleInstance", out createdNew);
            }
            catch (AbandonedMutexException)
            {
                createdNew = true;
            }

            if (!createdNew)
            {
                // A second launch asks the already-running tray window to show its panel. Repeat a
                // few times so it also works while the first instance is still creating its window.
                for (int i = 0; i < 4 && ShowPanelMessage != 0; i++)
                {
                    PostMessageW(new IntPtr(0xFFFF), ShowPanelMessage, IntPtr.Zero, IntPtr.Zero);
                    Thread.Sleep(120);
                }
                if (mutex != null) mutex.Dispose();
                return;
            }

            TrayWindow window = null;
            try
            {
                Version version = Assembly.GetExecutingAssembly().GetName().Version;
                Logger.Info("无线设备电量 " + (version == null ? "" : version.ToString()) +
                    " 启动，系统 " + Environment.OSVersion.VersionString);
                window = new TrayWindow(args);
                Win32.MSG msg;
                while (true)
                {
                    int result = Win32.GetMessageW(out msg, IntPtr.Zero, 0, 0);
                    if (result <= 0) break;
                    Win32.TranslateMessage(ref msg);
                    Win32.DispatchMessageW(ref msg);
                }
            }
            catch (Exception ex)
            {
                Logger.Error("未处理的启动错误。", ex);
                string reportPath = ErrorReport.Write("startup", ex, "Unhandled exception in the tray message loop.");
                try
                {
                    MessageBoxW(IntPtr.Zero, "无线设备电量启动失败：\n\n" + ex.Message +
                        "\n\n日志：" + Path.Combine(AppSettings.DataDirectory, "app.log") +
                        (reportPath == null ? "" : "\n\n错误报告：" + reportPath),
                        "无线设备电量", 0x10);
                }
                catch { }
            }
            finally
            {
                if (window != null) { try { window.Dispose(); } catch { } }
                if (mutex != null) { try { mutex.ReleaseMutex(); } catch { } mutex.Dispose(); }
            }
        }
    }
}
