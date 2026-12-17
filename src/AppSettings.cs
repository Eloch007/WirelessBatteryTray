using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;

namespace WirelessBatteryTray
{
    public sealed class AppSettings
    {
        private static string _resolvedDataDirectory;

        public bool ShowTrayNumber { get; set; }
        public int RefreshSeconds { get; set; }
        public bool ShownTrayTip { get; set; }

        public AppSettings()
        {
            ShowTrayNumber = true;
            RefreshSeconds = 60;
            ShownTrayTip = false;
        }

        public static string DataDirectory
        {
            get
            {
                if (_resolvedDataDirectory == null) _resolvedDataDirectory = ResolveDataDirectory();
                return _resolvedDataDirectory;
            }
        }

        private static string ResolveDataDirectory()
        {
            // Development / portable override. Normal installations always use LocalAppData.
            string overrideDirectory = Environment.GetEnvironmentVariable("WIRELESS_BATTERY_TRAY_DATA");
            if (!string.IsNullOrWhiteSpace(overrideDirectory)) return overrideDirectory;

            string primary = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "WirelessBatteryTray");
            if (IsDirectoryWritable(primary)) return primary;

            // Restricted or portable setups sometimes cannot write LocalAppData. Keep the
            // badge working by falling back to the application folder, then to TEMP.
            try
            {
                string besideExe = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "data");
                if (IsDirectoryWritable(besideExe)) return besideExe;
            }
            catch { }
            try
            {
                string temp = Path.Combine(Path.GetTempPath(), "WirelessBatteryTray");
                if (IsDirectoryWritable(temp)) return temp;
            }
            catch { }
            return primary;
        }

        private static bool IsDirectoryWritable(string directory)
        {
            try
            {
                Directory.CreateDirectory(directory);
                string probe = Path.Combine(directory, ".write-test-" + Guid.NewGuid().ToString("N"));
                File.WriteAllText(probe, "ok");
                File.Delete(probe);
                return true;
            }
            catch
            {
                return false;
            }
        }

        private static string SettingsPath
        {
            get { return Path.Combine(DataDirectory, "settings.json"); }
        }

        private static string CachePath
        {
            get { return Path.Combine(DataDirectory, "cache.json"); }
        }

        public static AppSettings Load()
        {
            try
            {
                if (File.Exists(SettingsPath))
                {
                    Dictionary<string, object> obj = Json.Parse(File.ReadAllText(SettingsPath, Encoding.UTF8))
                        as Dictionary<string, object>;
                    if (obj != null)
                    {
                        AppSettings loaded = new AppSettings();
                        loaded.ShowTrayNumber = Json.Bool(obj, "ShowTrayNumber", true);
                        loaded.RefreshSeconds = Json.Int(obj, "RefreshSeconds", 60);
                        loaded.ShownTrayTip = Json.Bool(obj, "ShownTrayTip", false);
                        if (loaded.RefreshSeconds < 30) loaded.RefreshSeconds = 30;
                        if (loaded.RefreshSeconds > 600) loaded.RefreshSeconds = 600;
                        return loaded;
                    }
                }
            }
            catch (Exception ex)
            {
                Logger.Error("读取设置失败，将使用默认设置。", ex);
            }
            return new AppSettings();
        }

        public void Save()
        {
            try
            {
                StringBuilder sb = new StringBuilder();
                sb.Append("{\"ShowTrayNumber\":").Append(ShowTrayNumber ? "true" : "false");
                sb.Append(",\"RefreshSeconds\":").Append(RefreshSeconds);
                sb.Append(",\"ShownTrayTip\":").Append(ShownTrayTip ? "true" : "false").Append('}');
                WriteAtomic(SettingsPath, sb.ToString());
            }
            catch (Exception ex)
            {
                Logger.Error("保存设置失败。", ex);
            }
        }

        private static int ReadPercent(Dictionary<string, object> obj)
        {
            object value;
            if (!obj.TryGetValue("Percent", out value) || value == null) return -1;
            long l;
            if (value is long) l = (long)value;
            else if (value is double) l = (long)Math.Round((double)value);
            else return -1;
            return l >= 0 && l <= 100 ? (int)l : -1;
        }

        /// <summary>Reads the last shown readings. They are always marked stale by the caller.</summary>
        public static List<BatteryDevice> LoadCache()
        {
            List<BatteryDevice> result = new List<BatteryDevice>();
            try
            {
                if (!File.Exists(CachePath)) return result;
                List<object> list = Json.Parse(File.ReadAllText(CachePath, Encoding.UTF8)) as List<object>;
                if (list == null) return result;
                foreach (object item in list)
                {
                    Dictionary<string, object> obj = item as Dictionary<string, object>;
                    if (obj == null) continue;
                    BatteryDevice d = new BatteryDevice();
                    d.Key = Json.Str(obj, "Key", "");
                    if (string.IsNullOrEmpty(d.Key)) continue;
                    d.Name = Json.Str(obj, "Name", "2.4G 设备");
                    if (string.IsNullOrEmpty(d.Name)) d.Name = "2.4G 设备";
                    int kindValue = Json.Int(obj, "Kind", 0);
                    d.Kind = Enum.IsDefined(typeof(DeviceKind), kindValue) ? (DeviceKind)kindValue : DeviceKind.Other;
                    d.Transport = Json.Str(obj, "Transport", "");
                    int percent = ReadPercent(obj);
                    d.Percent = percent >= 0 ? (int?)percent : null;
                    d.UpdatedUtcTicks = Json.Long(obj, "UpdatedUtcTicks", 0);
                    d.Online = false;
                    d.Charging = false;
                    d.Stale = d.Percent.HasValue;
                    d.StatusLine = d.Percent.HasValue ? "上次读数" : "等待刷新";
                    result.Add(d);
                }
            }
            catch (Exception ex)
            {
                Logger.Error("读取电量缓存失败。", ex);
            }
            return result;
        }

        public static void SaveCache(List<BatteryDevice> devices)
        {
            try
            {
                StringBuilder sb = new StringBuilder();
                sb.Append('[');
                bool first = true;
                if (devices != null)
                {
                    foreach (BatteryDevice source in devices)
                    {
                        if (source == null) continue;
                        BatteryDevice d = source.Clone();
                        d.Online = false;
                        d.Charging = false;
                        if (!first) sb.Append(',');
                        first = false;
                        sb.Append("{\"Key\":").Append(Json.Quote(d.Key));
                        sb.Append(",\"Name\":").Append(Json.Quote(d.Name));
                        sb.Append(",\"Kind\":").Append((int)d.Kind);
                        sb.Append(",\"Transport\":").Append(Json.Quote(d.Transport));
                        sb.Append(",\"Percent\":").Append(d.Percent.HasValue ? d.Percent.Value.ToString() : "null");
                        sb.Append(",\"Charging\":false");
                        sb.Append(",\"Online\":false");
                        sb.Append(",\"Stale\":").Append(d.Stale ? "true" : "false");
                        sb.Append(",\"StatusLine\":").Append(Json.Quote(d.StatusLine));
                        sb.Append(",\"UpdatedUtcTicks\":").Append(d.UpdatedUtcTicks);
                        sb.Append('}');
                    }
                }
                sb.Append(']');
                WriteAtomic(CachePath, sb.ToString());
            }
            catch (Exception ex)
            {
                Logger.Error("保存电量缓存失败。", ex);
            }
        }

        private static void WriteAtomic(string path, string content)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string temp = path + ".tmp";
            File.WriteAllText(temp, content, new UTF8Encoding(false));
            try
            {
                if (File.Exists(path))
                {
                    try
                    {
                        File.Replace(temp, path, null);
                    }
                    catch
                    {
                        File.Delete(path);
                        File.Move(temp, path);
                    }
                }
                else
                {
                    File.Move(temp, path);
                }
            }
            finally
            {
                try { if (File.Exists(temp)) File.Delete(temp); } catch { }
            }
        }
    }
}
