using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;

namespace WirelessBatteryTray
{
    internal sealed class UnsupportedDeviceInfo
    {
        public string Key;
        public ushort VendorId;
        public ushort ProductId;
        public string Product = "";
        public string Manufacturer = "";
        public List<HidCollectionInfo> Collections = new List<HidCollectionInfo>();
    }

    /// <summary>
    /// Records HID device families that look like wireless receivers but are not matched by any
    /// battery driver. The report contains only device identifiers and HID collection summaries —
    /// no key presses, mouse movement or payload data — so it is safe to attach to an issue.
    /// </summary>
    internal static class UnsupportedDeviceTracker
    {
        private static readonly string[] CandidateWords =
        {
            "2.4g", "2.4 ghz", "2.4ghz", "wireless", "receiver", "dongle", "gaming", "无线", "接收器"
        };
        private static readonly HashSet<string> LoggedThisRun = new HashSet<string>();

        public static string TextReportPath
        {
            get { return Path.Combine(AppSettings.DataDirectory, "uncovered-devices.txt"); }
        }

        public static string JsonReportPath
        {
            get { return Path.Combine(AppSettings.DataDirectory, "uncovered-devices.json"); }
        }

        private static string DeviceKey(HidCollectionInfo c)
        {
            return c.VendorId.ToString("X4") + ":" + c.ProductId.ToString("X4");
        }

        private static string Hex(ushort value)
        {
            return "0x" + value.ToString("X4");
        }

        private static bool IsCoveredByAKnownDriver(HidCollectionInfo c)
        {
            if (c.VendorId == 0x1532 && c.FeatureLength == 91) return true; // Razer feature report
            if (c.VendorId == 0x320F && c.UsagePage == 0xFF1C && c.Usage == 0x0092 &&
                (c.ProductId == 0x5088 || c.ProductId == 0x5055) &&
                EvisionProtocol.ResolveModel(c.Product) != null) return true;
            if (c.VendorId == 0x3537 && c.UsagePage == 0xFF7A && c.Usage == 0x0001 &&
                GameSirProtocol.IsStatusPad(c.ProductId)) return true;
            if (c.VendorId == 0x046D && c.UsagePage == 0xFF00 &&
                (c.Usage == 0x0001 || c.Usage == 0x0002)) return true;
            if (AulaProtocol.MatchesCollection(c)) return true;
            if (CompXProtocol.MatchesCollection(c)) return true;
            return false;
        }

        internal static bool LooksLikeUnsupportedCandidate(UnsupportedDeviceInfo info)
        {
            if (info == null || info.Collections.Count == 0) return false;
            string product = info.Product ?? "";
            string manufacturer = info.Manufacturer ?? "";
            if (product.IndexOf("HIDI2C", StringComparison.OrdinalIgnoreCase) >= 0) return false;
            // DJP's virtual multitouch devices (001F:BA1C / 00FF:BACC) expose vendor pages too,
            // but they are remote-desktop/tablet virtual hardware, not 2.4G receivers.
            if (product.IndexOf("Virtual Multitouch", StringComparison.OrdinalIgnoreCase) >= 0 ||
                manufacturer.IndexOf("DJP Inc", StringComparison.OrdinalIgnoreCase) >= 0) return false;
            if (product.IndexOf("HID-compliant", StringComparison.OrdinalIgnoreCase) >= 0 &&
                manufacturer.IndexOf("Microsoft", StringComparison.OrdinalIgnoreCase) >= 0 &&
                manufacturer.IndexOf("2.4G", StringComparison.OrdinalIgnoreCase) < 0) return false;

            string searchable = product + " " + manufacturer;
            foreach (HidCollectionInfo c in info.Collections)
            {
                if (c.UsagePage >= 0xFF00) return true; // vendor-defined top-level collection
                searchable += " " + (c.Product ?? "") + " " + (c.Manufacturer ?? "");
            }
            searchable = searchable.ToLowerInvariant();
            foreach (string word in CandidateWords)
            {
                if (searchable.IndexOf(word, StringComparison.Ordinal) >= 0) return true;
            }
            return false;
        }

        internal static List<UnsupportedDeviceInfo> FindCandidates(List<HidCollectionInfo> collections)
        {
            List<UnsupportedDeviceInfo> result = new List<UnsupportedDeviceInfo>();
            if (collections == null) return result;

            HashSet<string> covered = new HashSet<string>();
            foreach (HidCollectionInfo c in collections)
            {
                if (IsCoveredByAKnownDriver(c)) covered.Add(DeviceKey(c));
            }

            Dictionary<string, UnsupportedDeviceInfo> groups = new Dictionary<string, UnsupportedDeviceInfo>();
            foreach (HidCollectionInfo c in collections)
            {
                if (c.VendorId == 0 || c.ProductId == 0) continue;
                string key = DeviceKey(c);
                if (covered.Contains(key)) continue;
                UnsupportedDeviceInfo info;
                if (!groups.TryGetValue(key, out info))
                {
                    info = new UnsupportedDeviceInfo();
                    info.Key = key;
                    info.VendorId = c.VendorId;
                    info.ProductId = c.ProductId;
                    groups[key] = info;
                }
                info.Collections.Add(c);
                if (string.IsNullOrEmpty(info.Product) && !string.IsNullOrEmpty(c.Product)) info.Product = c.Product;
                if (string.IsNullOrEmpty(info.Manufacturer) && !string.IsNullOrEmpty(c.Manufacturer))
                    info.Manufacturer = c.Manufacturer;
            }

            foreach (UnsupportedDeviceInfo info in groups.Values)
            {
                if (LooksLikeUnsupportedCandidate(info)) result.Add(info);
            }
            result.Sort(delegate(UnsupportedDeviceInfo a, UnsupportedDeviceInfo b)
            {
                return string.CompareOrdinal(a.Key, b.Key);
            });
            return result;
        }

        internal static string BuildTextReport(List<UnsupportedDeviceInfo> candidates)
        {
            Version version = Assembly.GetExecutingAssembly().GetName().Version;
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("无线设备电量 - 未覆盖设备诊断报告");
            sb.AppendLine("========================================");
            sb.AppendLine("生成时间: " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss zzz"));
            sb.AppendLine("程序版本: " + (version == null ? "未知" : version.ToString()));
            sb.AppendLine("系统版本: " + Environment.OSVersion.VersionString);
            sb.AppendLine("候选设备数: " + candidates.Count);
            sb.AppendLine();
            sb.AppendLine("说明:");
            sb.AppendLine("以下设备具有厂商自定义 HID 集合或无线接收器特征，但不属于当前已实现的电量协议。");
            sb.AppendLine("内置的 HIDI2C 触摸板、虚拟多点触控设备以及已由已知驱动处理的设备已被过滤。");
            sb.AppendLine("报告只包含设备标识和 HID 顶层集合摘要，不包含按键、鼠标移动或报告内容。");
            sb.AppendLine("请把 uncovered-devices.txt 和 uncovered-devices.json 一并提供给开发者，");
            sb.AppendLine("以便为该型号添加电量协议。");
            sb.AppendLine();
            for (int i = 0; i < candidates.Count; i++)
            {
                UnsupportedDeviceInfo d = candidates[i];
                sb.AppendLine("=== 未覆盖设备 " + (i + 1) + " ===");
                sb.AppendLine("设备 ID: " + Hex(d.VendorId) + ":" + Hex(d.ProductId).Substring(2));
                sb.AppendLine("产品字符串: " + (string.IsNullOrEmpty(d.Product) ? "(空)" : d.Product));
                sb.AppendLine("厂商字符串: " + (string.IsNullOrEmpty(d.Manufacturer) ? "(空)" : d.Manufacturer));
                sb.AppendLine("顶层 HID 集合数: " + d.Collections.Count);
                foreach (HidCollectionInfo c in d.Collections)
                {
                    sb.AppendLine(string.Format(
                        "  - UsagePage={0} Usage={1} Input={2} Output={3} Feature={4} Version={5}",
                        Hex(c.UsagePage), Hex(c.Usage), c.InputLength, c.OutputLength, c.FeatureLength,
                        Hex(c.VersionNumber)));
                    sb.AppendLine("    InstanceId=" + (c.InstanceId ?? ""));
                }
                sb.AppendLine();
            }
            return sb.ToString();
        }

        internal static string BuildJsonReport(List<UnsupportedDeviceInfo> candidates)
        {
            Version version = Assembly.GetExecutingAssembly().GetName().Version;
            StringBuilder sb = new StringBuilder();
            sb.Append("{\"schema\":1");
            sb.Append(",\"generatedAtLocal\":").Append(Json.Quote(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss zzz")));
            sb.Append(",\"generatedAtUtc\":").Append(Json.Quote(DateTime.UtcNow.ToString("o")));
            sb.Append(",\"appVersion\":").Append(Json.Quote(version == null ? "" : version.ToString()));
            sb.Append(",\"osVersion\":").Append(Json.Quote(Environment.OSVersion.VersionString));
            sb.Append(",\"candidates\":[");
            for (int i = 0; i < candidates.Count; i++)
            {
                UnsupportedDeviceInfo d = candidates[i];
                if (i > 0) sb.Append(',');
                sb.Append("{\"vendorId\":").Append(Json.Quote(Hex(d.VendorId)));
                sb.Append(",\"productId\":").Append(Json.Quote(Hex(d.ProductId)));
                sb.Append(",\"product\":").Append(Json.Quote(d.Product ?? ""));
                sb.Append(",\"manufacturer\":").Append(Json.Quote(d.Manufacturer ?? ""));
                sb.Append(",\"collections\":[");
                for (int j = 0; j < d.Collections.Count; j++)
                {
                    HidCollectionInfo c = d.Collections[j];
                    if (j > 0) sb.Append(',');
                    sb.Append("{\"usagePage\":").Append(Json.Quote(Hex(c.UsagePage)));
                    sb.Append(",\"usage\":").Append(Json.Quote(Hex(c.Usage)));
                    sb.Append(",\"inputLength\":").Append(c.InputLength);
                    sb.Append(",\"outputLength\":").Append(c.OutputLength);
                    sb.Append(",\"featureLength\":").Append(c.FeatureLength);
                    sb.Append(",\"versionNumber\":").Append(Json.Quote(Hex(c.VersionNumber)));
                    sb.Append(",\"instanceId\":").Append(Json.Quote(c.InstanceId ?? ""));
                    sb.Append('}');
                }
                sb.Append("]}");
            }
            sb.Append("]}");
            return sb.ToString();
        }

        /// <summary>Scans collections, writes both report files if needed, and logs only new devices.</summary>
        public static int Update(List<HidCollectionInfo> collections)
        {
            try
            {
                List<UnsupportedDeviceInfo> candidates = FindCandidates(collections);
                if (candidates.Count == 0) return 0;
                WriteAtomic(TextReportPath, BuildTextReport(candidates));
                WriteAtomic(JsonReportPath, BuildJsonReport(candidates));
                foreach (UnsupportedDeviceInfo c in candidates)
                {
                    if (LoggedThisRun.Add(c.Key))
                    {
                        Logger.Info("发现未覆盖设备候选：" + c.Key + " \"" + c.Product + "\"；诊断报告：" +
                            TextReportPath + " / " + JsonReportPath);
                    }
                }
                return candidates.Count;
            }
            catch (Exception ex)
            {
                Logger.Error("生成未覆盖设备诊断报告失败。", ex);
                return 0;
            }
        }

        private static void WriteAtomic(string path, string content)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string temp = path + ".tmp";
            File.WriteAllText(temp, content, new UTF8Encoding(false));
            if (File.Exists(path))
            {
                try { File.Replace(temp, path, null); }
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
    }
}
