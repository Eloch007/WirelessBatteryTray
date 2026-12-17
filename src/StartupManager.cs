using System;
using System.IO;
using System.Reflection;
using Microsoft.Win32;

namespace WirelessBatteryTray
{
    internal static class StartupManager
    {
        private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string ValueName = "WirelessBatteryTray";

        public static bool IsEnabled()
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RunKey, false))
                {
                    if (key == null) return false;
                    return !string.IsNullOrEmpty(key.GetValue(ValueName) as string);
                }
            }
            catch
            {
                return false;
            }
        }

        public static void Enable()
        {
            string exe = Assembly.GetExecutingAssembly().Location;
            using (RegistryKey key = Registry.CurrentUser.CreateSubKey(RunKey))
            {
                if (key == null) throw new InvalidOperationException("无法打开当前用户的启动项注册表。");
                key.SetValue(ValueName, "\"" + exe + "\" --startup", RegistryValueKind.String);
            }
        }

        public static void Disable()
        {
            using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RunKey, true))
            {
                if (key != null) key.DeleteValue(ValueName, false);
            }
        }
    }
}
