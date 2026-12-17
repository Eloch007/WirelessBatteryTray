using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace WirelessBatteryTray
{
    internal static class StartupManager
    {
        private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string ValueName = "WirelessBatteryTray";
        private const string ShortcutName = "WirelessBatteryTray.lnk";

        private static string ShortcutPath
        {
            get
            {
                try
                {
                    string folder = Environment.GetFolderPath(Environment.SpecialFolder.Startup);
                    if (string.IsNullOrEmpty(folder)) return null;
                    return Path.Combine(folder, ShortcutName);
                }
                catch
                {
                    return null;
                }
            }
        }

        public static bool IsEnabled()
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RunKey, false))
                {
                    if (key != null && !string.IsNullOrEmpty(key.GetValue(ValueName) as string)) return true;
                }
            }
            catch { }
            try
            {
                string shortcut = ShortcutPath;
                return !string.IsNullOrEmpty(shortcut) && File.Exists(shortcut);
            }
            catch
            {
                return false;
            }
        }

        public static void Enable()
        {
            string exe = Assembly.GetExecutingAssembly().Location;
            try
            {
                using (RegistryKey key = Registry.CurrentUser.CreateSubKey(RunKey))
                {
                    if (key == null) throw new InvalidOperationException("无法打开当前用户的启动项注册表。");
                    key.SetValue(ValueName, "\"" + exe + "\" --startup", RegistryValueKind.String);
                }
                // Do not leave two startup entries if a previous fallback shortcut exists.
                try
                {
                    string oldShortcut = ShortcutPath;
                    if (!string.IsNullOrEmpty(oldShortcut) && File.Exists(oldShortcut)) File.Delete(oldShortcut);
                }
                catch { }
                return;
            }
            catch (Exception runError)
            {
                // Some environments block the per-user Run key. Fall back to a shortcut in the
                // current user's Startup folder, which is also honoured by Windows.
                try
                {
                    CreateStartupShortcut(exe);
                }
                catch (Exception shortcutError)
                {
                    throw new InvalidOperationException("无法设置开机自动启动（注册表和启动文件夹快捷方式均失败）：" +
                        runError.Message + " / " + shortcutError.Message, new AggregateException(runError, shortcutError));
                }
            }
        }

        private static void CreateStartupShortcut(string exe)
        {
            string shortcutPath = ShortcutPath;
            if (string.IsNullOrEmpty(shortcutPath)) throw new InvalidOperationException("无法找到当前用户的启动文件夹。");
            Directory.CreateDirectory(Path.GetDirectoryName(shortcutPath));
            Type shellType = Type.GetTypeFromProgID("WScript.Shell");
            if (shellType == null) throw new InvalidOperationException("WScript.Shell 不可用。");
            object shell = null;
            object shortcut = null;
            try
            {
                shell = Activator.CreateInstance(shellType);
                shortcut = shellType.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell,
                    new object[] { shortcutPath });
                Type shortcutType = shortcut.GetType();
                shortcutType.InvokeMember("TargetPath", BindingFlags.SetProperty, null, shortcut, new object[] { exe });
                shortcutType.InvokeMember("Arguments", BindingFlags.SetProperty, null, shortcut, new object[] { "--startup" });
                shortcutType.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, shortcut,
                    new object[] { Path.GetDirectoryName(exe) });
                shortcutType.InvokeMember("IconLocation", BindingFlags.SetProperty, null, shortcut,
                    new object[] { exe + ",0" });
                shortcutType.InvokeMember("Description", BindingFlags.SetProperty, null, shortcut,
                    new object[] { "在任务栏通知区域查看无线设备电量" });
                shortcutType.InvokeMember("Save", BindingFlags.InvokeMethod, null, shortcut, null);
            }
            finally
            {
                if (shortcut != null && Marshal.IsComObject(shortcut)) Marshal.FinalReleaseComObject(shortcut);
                if (shell != null && Marshal.IsComObject(shell)) Marshal.FinalReleaseComObject(shell);
            }
            if (!File.Exists(shortcutPath)) throw new IOException("启动文件夹快捷方式保存失败。");
        }

        public static void Disable()
        {
            string error = "";
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RunKey, true))
                {
                    if (key != null) key.DeleteValue(ValueName, false);
                }
            }
            catch (Exception ex) { error = ex.Message; }
            try
            {
                string shortcut = ShortcutPath;
                if (!string.IsNullOrEmpty(shortcut) && File.Exists(shortcut)) File.Delete(shortcut);
            }
            catch (Exception ex) { error = string.IsNullOrEmpty(error) ? ex.Message : error + " / " + ex.Message; }
            if (!string.IsNullOrEmpty(error))
                throw new InvalidOperationException("无法关闭开机自动启动：" + error);
        }
    }
}
