using System;
using System.Collections.Generic;
using System.Threading;

namespace WirelessBatteryTray
{
    internal enum RazerReadStatus
    {
        Ok,
        Offline,
        Unsupported,
        NoReply
    }

    internal sealed class RazerReadResult
    {
        public RazerReadStatus Status;
        public int Percent;
        public bool Charging;
    }

    internal sealed class RazerCommandResult
    {
        public RazerReadStatus Status;
        public byte[] Args;
    }

    /// <summary>
    /// Razer wireless mice and receivers: a 90-byte HID feature report (report id 0).
    /// Battery = class 0x07 / id 0x80, charging = class 0x07 / id 0x84.
    /// Protocol facts from OpenRazer and BatteryHub (GPL-3.0); see LICENSES.md.
    /// </summary>
    internal static class RazerProtocol
    {
        private static readonly HashSet<ushort> ReceiverPids = new HashSet<ushort>
        {
            0x00A6, 0x00C1, 0x00B7, 0x00BF, 0x00AB, 0x00CD,
            0x0088, 0x00B0, 0x0090, 0x00A8, 0x006F, 0x00D1
        };

        private static readonly byte[] DefaultTransactionIds = { 0x1F, 0x3F, 0xFF, 0x08, 0x9F };

        internal static bool IsKnownReceiver(ushort productId)
        {
            return ReceiverPids.Contains(productId);
        }

        internal static byte KeyboardTransactionId(ushort productId)
        {
            switch (productId)
            {
                case 0x025C:
                case 0x0271:
                case 0x0290:
                case 0x0296:
                case 0x02BA:
                case 0x02C9:
                case 0x02D2:
                case 0x02D5:
                    return 0x9F;
                case 0x0258:
                case 0x0292:
                case 0x0298:
                case 0x02B9:
                case 0x02CD:
                case 0x02D4:
                case 0x02D7:
                    return 0x1F;
                case 0x025A:
                    return 0x3F;
                default:
                    return 0;
            }
        }

        internal static byte[] BuildCommand(byte transactionId, byte commandClass, byte commandId, byte dataSize, byte[] args)
        {
            // Index 0 is the HID report id. Everything after it is Razer's 90-byte report.
            byte[] report = new byte[91];
            report[0] = 0x00;
            report[2] = transactionId; // report byte 1
            report[6] = dataSize;      // report byte 5
            report[7] = commandClass;  // report byte 6
            report[8] = commandId;     // report byte 7
            if (args != null)
            {
                int count = Math.Min(80, args.Length);
                Array.Copy(args, 0, report, 9, count);
            }
            byte crc = 0;
            for (int i = 3; i <= 88; i++) crc ^= report[i];
            report[89] = crc; // report byte 88
            return report;
        }

        internal static bool TryParseResponse(byte[] report, byte transactionId, byte commandClass,
            byte commandId, byte dataSize, out byte status, out byte[] args)
        {
            status = 0;
            args = null;
            if (report == null || report.Length < 91) return false;
            if (report[2] != transactionId || report[3] != 0 || report[4] != 0 || report[5] != 0 ||
                report[6] != dataSize || report[7] != commandClass || report[8] != commandId)
            {
                return false;
            }
            byte crc = 0;
            for (int i = 3; i <= 88; i++) crc ^= report[i];
            if (report[89] != crc) return false;
            status = report[1];
            args = new byte[80];
            Array.Copy(report, 9, args, 0, 80);
            return true;
        }

        internal static RazerCommandResult Command(FeatureHidDevice device, byte transactionId,
            byte commandClass, byte commandId, byte dataSize, CancellationToken token)
        {
            RazerCommandResult result = new RazerCommandResult();
            result.Status = RazerReadStatus.NoReply;
            result.Args = new byte[0];
            byte[] request = BuildCommand(transactionId, commandClass, commandId, dataSize, null);
            bool send = true;
            for (int attempt = 0; attempt < 10; attempt++)
            {
                token.ThrowIfCancellationRequested();
                if (send && !device.SetFeature(request))
                {
                    return result;
                }
                Thread.Sleep(attempt == 0 ? 25 : 40);
                byte[] response = new byte[91];
                response[0] = 0x00;
                if (!device.GetFeature(response)) continue;

                byte status;
                byte[] args;
                if (!TryParseResponse(response, transactionId, commandClass, commandId, dataSize, out status, out args))
                {
                    continue;
                }
                if (status == 0x01) // busy: do not send again, just ask for the answer
                {
                    send = false;
                    continue;
                }
                if (status == 0x02)
                {
                    result.Status = RazerReadStatus.Ok;
                    result.Args = args;
                    return result;
                }
                if (status == 0x04)
                {
                    result.Status = RazerReadStatus.Offline;
                    return result;
                }
                if (status == 0x03 || status == 0x05)
                {
                    result.Status = RazerReadStatus.Unsupported;
                    return result;
                }
            }
            return result;
        }

        internal static RazerReadResult Read(HidCollectionInfo collection, CancellationToken token)
        {
            RazerReadResult result = new RazerReadResult();
            result.Status = RazerReadStatus.NoReply;
            FeatureHidDevice device = FeatureHidDevice.Open(collection.Path);
            if (device == null) return result;
            try
            {
                byte keyboardTid = KeyboardTransactionId(collection.ProductId);
                byte[] transactionIds = keyboardTid != 0 ? new byte[] { keyboardTid } : DefaultTransactionIds;
                bool sawOffline = false;
                bool sawUnsupported = false;
                foreach (byte tid in transactionIds)
                {
                    RazerCommandResult battery = Command(device, tid, 0x07, 0x80, 0x02, token);
                    if (battery.Status == RazerReadStatus.Ok)
                    {
                        int raw = battery.Args.Length > 1 ? battery.Args[1] : 0;
                        result.Status = RazerReadStatus.Ok;
                        result.Percent = PercentFromRaw(raw);
                        RazerCommandResult charging = Command(device, tid, 0x07, 0x84, 0x02, token);
                        result.Charging = charging.Status == RazerReadStatus.Ok &&
                                          charging.Args.Length > 1 && charging.Args[1] == 1;
                        return result;
                    }
                    if (battery.Status == RazerReadStatus.Offline) sawOffline = true;
                    if (battery.Status == RazerReadStatus.Unsupported) sawUnsupported = true;
                    token.ThrowIfCancellationRequested();
                }
                if (sawOffline) result.Status = RazerReadStatus.Offline;
                else if (sawUnsupported) result.Status = RazerReadStatus.Unsupported;
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch
            {
                result.Status = RazerReadStatus.NoReply;
            }
            finally
            {
                device.Dispose();
            }
            return result;
        }

        internal static int PercentFromRaw(int raw)
        {
            return Math.Max(0, Math.Min(100, (raw * 100 + 127) / 255));
        }

        internal static string CleanName(string product)
        {
            string name = (product ?? "").Trim();
            string[] suffixes =
            {
                " HyperSpeed Dongle", " Wireless Receiver", " Receiver",
                " Dongle", " (Wired)", " (Wireless)"
            };
            bool removed = true;
            while (removed)
            {
                removed = false;
                foreach (string suffix in suffixes)
                {
                    if (name.Length > suffix.Length && name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
                    {
                        name = name.Substring(0, name.Length - suffix.Length).TrimEnd();
                        removed = true;
                        break;
                    }
                }
            }
            return string.IsNullOrEmpty(name) ? "Razer 设备" : name;
        }

        internal static DeviceKind ClassifyKind(string name, ushort productId)
        {
            if (KeyboardTransactionId(productId) != 0) return DeviceKind.Keyboard;
            string lower = (name ?? "").ToLowerInvariant();
            if (lower.Contains("keyboard") || lower.Contains("blackwidow") || lower.Contains("huntsman") ||
                lower.Contains("ornata") || lower.Contains("deathstalker")) return DeviceKind.Keyboard;
            if (lower.Contains("headset") || lower.Contains("kraken") || lower.Contains("blackshark") ||
                lower.Contains("barracuda") || lower.Contains("nari")) return DeviceKind.Headset;
            if (lower.Contains("mouse") || lower.Contains("viper") || lower.Contains("deathadder") ||
                lower.Contains("basilisk") || lower.Contains("cobra") || lower.Contains("naga") ||
                lower.Contains("lancehead") || lower.Contains("pro click")) return DeviceKind.Mouse;
            return DeviceKind.Mouse;
        }
    }

    internal sealed class EvisionModelInfo
    {
        public string Name;
        public bool UseVgnVariant;

        public EvisionModelInfo(string name, bool useVgnVariant)
        {
            Name = name;
            UseVgnVariant = useVgnVariant;
        }
    }

    internal sealed class EvisionReply
    {
        public bool Answered;
        public int Percent;
        public bool Charging;
    }

    /// <summary>
    /// Evision 2.4 GHz keyboards (VXE V87, VGN, ATK and relatives), protocol 04 SL SH 1A VV.
    /// Protocol facts from BatteryHub and HaloBattery; see LICENSES.md.
    /// </summary>
    internal static class EvisionProtocol
    {
        internal const ushort ReceiverPid = 0x5088;
        internal const ushort CablePid = 0x5055;
        private const string DongleSuffix = " 2.4G Dongle";

        private static readonly EvisionModelInfo[] Models =
        {
            new EvisionModelInfo("ATK V75X", false),
            new EvisionModelInfo("VXE V75X", false),
            new EvisionModelInfo("VGN S99", true),
            new EvisionModelInfo("VGN V98pro V2", true),
            new EvisionModelInfo("VGN V98 PRO", true),
            new EvisionModelInfo("VGN V98pro", true),
            new EvisionModelInfo("VGN N75 PRO", true),
            new EvisionModelInfo("VGN VXE75 V2", true),
            new EvisionModelInfo("VGN VXE75", true),
            new EvisionModelInfo("VXE V87 RGB", true),
            new EvisionModelInfo("VXE V87", true)
        };

        internal static EvisionModelInfo ResolveModel(string product)
        {
            string name = (product ?? "").Trim();
            if (name.EndsWith(DongleSuffix, StringComparison.OrdinalIgnoreCase))
            {
                name = name.Substring(0, name.Length - DongleSuffix.Length).Trim();
            }
            foreach (EvisionModelInfo model in Models)
            {
                if (string.Equals(model.Name, name, StringComparison.OrdinalIgnoreCase)) return model;
            }
            return null;
        }

        internal static string KeyFor(EvisionModelInfo model)
        {
            return "evision:" + model.Name.ToLowerInvariant().Replace(' ', '-');
        }

        internal static byte[] BuildRequest(ushort sequence, bool useVgnVariant, int reportLength)
        {
            byte[] request = new byte[reportLength];
            request[0] = 0x04;
            request[1] = (byte)(sequence & 0xFF);
            request[2] = (byte)(sequence >> 8);
            request[3] = 0x1A;
            request[4] = (byte)(useVgnVariant ? 0x06 : 0x00);
            return request;
        }

        /// <summary>Returns true only for a well-formed battery reply with a plausible value.</summary>
        internal static bool TryParseReply(byte[] report, ushort sequence, out int percent, out bool charging)
        {
            percent = 0;
            charging = false;
            if (report == null || report.Length < 10) return false;
            if (report[0] != 0x04 || report[1] != (byte)(sequence & 0xFF) || report[2] != (byte)(sequence >> 8) ||
                report[3] != 0x1A || report[5] != 0 || report[6] != 0) return false;
            if (report[8] == 0 && report[9] == 0) return false; // request echoed before a slow answer
            if (report[8] > 100 || report[9] > 2) return false;
            percent = report[8];
            charging = report[9] != 0;
            return true;
        }

        internal static EvisionReply Read(HidCollectionInfo collection, ushort sequence, bool useVgnVariant,
            CancellationToken token)
        {
            EvisionReply reply = new EvisionReply();
            OverlappedHidDevice device = OverlappedHidDevice.Open(collection.Path);
            if (device == null) return reply;
            try
            {
                device.FlushInput();
                int outLength = collection.OutputLength > 0 ? collection.OutputLength : 32;
                byte[] request = BuildRequest(sequence, useVgnVariant, outLength);
                if (!device.WriteReport(request, 1000)) return reply;

                int inLength = collection.InputLength > 0 ? collection.InputLength : 64;
                DateTime deadline = DateTime.UtcNow.AddMilliseconds(2500);
                while (DateTime.UtcNow < deadline)
                {
                    token.ThrowIfCancellationRequested();
                    int remaining = (int)Math.Max(1, (deadline - DateTime.UtcNow).TotalMilliseconds);
                    byte[] report = device.ReadReport(inLength, Math.Min(remaining, 400));
                    if (report == null) continue;
                    if (report.Length < 10 || report[0] != 0x04 ||
                        report[1] != (byte)(sequence & 0xFF) || report[2] != (byte)(sequence >> 8)) continue;
                    if (report[3] == 0xFF) return reply; // receiver answered: keyboard is asleep or off
                    int percent;
                    bool charging;
                    if (TryParseReply(report, sequence, out percent, out charging))
                    {
                        reply.Answered = true;
                        reply.Percent = percent;
                        reply.Charging = charging;
                        return reply;
                    }
                }
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch
            {
                // No reply (or a transient I/O error) is normal when a mouse/keyboard sleeps.
            }
            finally
            {
                device.Dispose();
            }
            return reply;
        }
    }

    internal sealed class BatteryScanner
    {
        private readonly object _gate = new object();
        private readonly Dictionary<string, BatteryDevice> _lastKnown = new Dictionary<string, BatteryDevice>();
        private readonly Dictionary<string, DateTime> _lastEvisionAskUtc = new Dictionary<string, DateTime>();
        private readonly Dictionary<string, bool> _lastEvisionAnswered = new Dictionary<string, bool>();
        private readonly Dictionary<string, DateTime> _lastAulaAskUtc = new Dictionary<string, DateTime>();
        private readonly Dictionary<string, bool> _lastAulaAnswered = new Dictionary<string, bool>();
        private ushort _evisionSequence;

        public BatteryScanner(List<BatteryDevice> cachedDevices)
        {
            if (cachedDevices != null)
            {
                foreach (BatteryDevice d in cachedDevices)
                {
                    if (d == null || string.IsNullOrEmpty(d.Key)) continue;
                    _lastKnown[d.Key] = d.Clone();
                }
            }
        }

        public List<BatteryDevice> GetCachedSnapshot()
        {
            lock (_gate)
            {
                List<BatteryDevice> list = new List<BatteryDevice>();
                foreach (BatteryDevice d in _lastKnown.Values) list.Add(d.Clone());
                SortDevices(list);
                return list;
            }
        }

        public ScanOutcome Scan(bool manualRefresh, CancellationToken token)
        {
            lock (_gate)
            {
                token.ThrowIfCancellationRequested();
                ScanOutcome outcome = new ScanOutcome();
                DateTime now = DateTime.UtcNow;
                List<HidCollectionInfo> collections;
                try
                {
                    collections = HidNative.Enumerate();
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    outcome.ErrorMessage = "无法读取 HID 设备：" + ex.Message;
                    outcome.CompletedAtUtc = now;
                    Logger.Error("扫描 HID 设备失败。", ex);
                    return outcome;
                }

                Dictionary<string, BatteryDevice> found = new Dictionary<string, BatteryDevice>();
                List<string> errors = new List<string>();

                try
                {
                    ScanRazer(collections, token, now, found);
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    errors.Add("Razer: " + ex.Message);
                    Logger.Error("读取 Razer 设备时出错。", ex);
                }

                try
                {
                    ScanEvision(collections, manualRefresh, token, now, found);
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    errors.Add("VXE/VGN: " + ex.Message);
                    Logger.Error("读取 Evision 键盘时出错。", ex);
                }

                try
                {
                    ScanLogitech(collections, token, now, found);
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    errors.Add("Logitech: " + ex.Message);
                    Logger.Error("读取 Logitech 设备时出错。", ex);
                }

                try
                {
                    ScanGameSir(collections, token, now, found);
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    errors.Add("GameSir: " + ex.Message);
                    Logger.Error("读取 GameSir 手柄时出错。", ex);
                }

                try
                {
                    ScanCompX(collections, token, now, found);
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    errors.Add("CompX: " + ex.Message);
                    Logger.Error("读取 CompX 鼠标时出错。", ex);
                }

                try
                {
                    ScanAula(collections, manualRefresh, token, now, found);
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    errors.Add("AULA: " + ex.Message);
                    Logger.Error("读取 AULA/MCHOSE 键盘时出错。", ex);
                }

                try
                {
                    UnsupportedDeviceTracker.Update(collections);
                }
                catch (Exception ex)
                {
                    Logger.Error("未覆盖设备诊断步骤失败。", ex);
                }

                _lastKnown.Clear();
                foreach (KeyValuePair<string, BatteryDevice> pair in found)
                {
                    _lastKnown[pair.Key] = pair.Value.Clone();
                }

                outcome.Devices = new List<BatteryDevice>(found.Values);
                SortDevices(outcome.Devices);
                outcome.CompletedAtUtc = DateTime.UtcNow;
                if (errors.Count > 0) outcome.ErrorMessage = string.Join("；", errors.ToArray());
                return outcome;
            }
        }

        private void ScanRazer(List<HidCollectionInfo> collections, CancellationToken token,
            DateTime now, Dictionary<string, BatteryDevice> found)
        {
            // Razer's 90-byte report lives on a 91-byte feature collection. There may be
            // several collections per PID, but only one has that shape.
            Dictionary<ushort, HidCollectionInfo> candidates = new Dictionary<ushort, HidCollectionInfo>();
            foreach (HidCollectionInfo collection in collections)
            {
                if (collection.VendorId != 0x1532 || collection.FeatureLength != 91) continue;
                HidCollectionInfo existing;
                if (!candidates.TryGetValue(collection.ProductId, out existing) ||
                    (string.IsNullOrEmpty(existing.Product) && !string.IsNullOrEmpty(collection.Product)))
                {
                    candidates[collection.ProductId] = collection;
                }
            }

            foreach (KeyValuePair<ushort, HidCollectionInfo> pair in candidates)
            {
                token.ThrowIfCancellationRequested();
                HidCollectionInfo collection = pair.Value;
                ushort pid = pair.Key;
                string key = "razer:" + pid.ToString("X4");
                BatteryDevice previous = null;
                _lastKnown.TryGetValue(key, out previous);

                RazerReadResult reading;
                try
                {
                    reading = RazerProtocol.Read(collection, token);
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    Logger.Error("Razer 电量读取异常（PID " + pid.ToString("X4") + "）。", ex);
                    reading = new RazerReadResult();
                    reading.Status = RazerReadStatus.NoReply;
                }

                string name = RazerProtocol.CleanName(collection.Product);
                DeviceKind kind = RazerProtocol.ClassifyKind(name, pid);
                string transport = RazerProtocol.IsKnownReceiver(pid) ? "2.4G 接收器" : "Razer 连接";

                if (reading.Status == RazerReadStatus.Ok)
                {
                    BatteryDevice device = new BatteryDevice();
                    device.Key = key;
                    device.Name = name;
                    device.Kind = kind;
                    device.Transport = transport;
                    device.Percent = reading.Percent;
                    device.Charging = reading.Charging;
                    device.Online = true;
                    device.Stale = false;
                    device.UpdatedUtcTicks = now.Ticks;
                    device.StatusLine = reading.Charging ? "充电中" : "已连接";
                    found[key] = device;
                }
                else if (reading.Status == RazerReadStatus.Offline)
                {
                    found[key] = BuildInactive(key, name, kind, transport, previous, "当前未连接或已休眠", now);
                }
                else if (previous != null)
                {
                    // A silent receiver may simply be asleep. Keep the last reading, but
                    // do not present it as live. Unknown unsupported receivers are not shown.
                    found[key] = BuildInactive(key, name, kind, transport, previous, "等待设备响应", now);
                }
            }
        }

        private void ScanEvision(List<HidCollectionInfo> collections, bool manualRefresh,
            CancellationToken token, DateTime now, Dictionary<string, BatteryDevice> found)
        {
            // One logical keyboard may be present through both its receiver and a USB cable.
            Dictionary<string, List<HidCollectionInfo>> candidates = new Dictionary<string, List<HidCollectionInfo>>();
            Dictionary<string, EvisionModelInfo> models = new Dictionary<string, EvisionModelInfo>();
            foreach (HidCollectionInfo collection in collections)
            {
                if (collection.VendorId != 0x320F) continue;
                if (collection.ProductId != EvisionProtocol.ReceiverPid && collection.ProductId != EvisionProtocol.CablePid) continue;
                if (collection.UsagePage != 0xFF1C || collection.Usage != 0x0092) continue;
                if (collection.InputLength < 10 || collection.OutputLength < 10) continue;
                EvisionModelInfo model = EvisionProtocol.ResolveModel(collection.Product);
                if (model == null) continue;
                string key = EvisionProtocol.KeyFor(model);
                List<HidCollectionInfo> list;
                if (!candidates.TryGetValue(key, out list))
                {
                    list = new List<HidCollectionInfo>();
                    candidates[key] = list;
                    models[key] = model;
                }
                list.Add(collection);
            }

            foreach (KeyValuePair<string, List<HidCollectionInfo>> pair in candidates)
            {
                token.ThrowIfCancellationRequested();
                string key = pair.Key;
                HidCollectionInfo collection = ChooseEvisionCollection(pair.Value);
                EvisionModelInfo model = models[key];
                bool viaCable = collection.ProductId == EvisionProtocol.CablePid;
                string transport = viaCable ? "USB 连接" : "2.4G 接收器";
                BatteryDevice previous = null;
                _lastKnown.TryGetValue(key, out previous);

                DateTime lastAsk;
                bool wasAnswered;
                bool askedBefore = _lastEvisionAskUtc.TryGetValue(key, out lastAsk);
                _lastEvisionAnswered.TryGetValue(key, out wasAnswered);
                bool shouldAsk;
                if (!askedBefore || previous == null || previous.Transport != transport)
                {
                    shouldAsk = true;
                }
                else
                {
                    TimeSpan elapsed = now - lastAsk;
                    if (manualRefresh)
                    {
                        shouldAsk = elapsed.TotalSeconds >= 15;
                    }
                    else if (wasAnswered)
                    {
                        bool charging = previous.Charging;
                        shouldAsk = elapsed >= (charging ? TimeSpan.FromMinutes(2) : TimeSpan.FromMinutes(10));
                    }
                    else
                    {
                        shouldAsk = elapsed >= TimeSpan.FromMinutes(2);
                    }
                }

                if (!shouldAsk && previous != null)
                {
                    found[key] = previous.Clone();
                    continue;
                }

                _evisionSequence = (ushort)(_evisionSequence % 0xFFFF + 1);
                EvisionReply reply = EvisionProtocol.Read(collection, _evisionSequence, model.UseVgnVariant, token);
                _lastEvisionAskUtc[key] = now;
                _lastEvisionAnswered[key] = reply.Answered;

                if (reply.Answered)
                {
                    BatteryDevice device = new BatteryDevice();
                    device.Key = key;
                    device.Name = model.Name;
                    device.Kind = DeviceKind.Keyboard;
                    device.Transport = transport;
                    device.Percent = reply.Percent;
                    device.Charging = reply.Charging;
                    device.Online = true;
                    device.Stale = false;
                    device.UpdatedUtcTicks = now.Ticks;
                    device.StatusLine = reply.Charging ? "充电中" : "已连接";
                    found[key] = device;
                }
                else if (previous != null && previous.Percent.HasValue)
                {
                    found[key] = BuildInactive(key, model.Name, DeviceKind.Keyboard, transport, previous,
                        "已休眠，显示上次读数", now);
                }
                else
                {
                    BatteryDevice device = new BatteryDevice();
                    device.Key = key;
                    device.Name = model.Name;
                    device.Kind = DeviceKind.Keyboard;
                    device.Transport = transport;
                    device.Percent = null;
                    device.Charging = false;
                    device.Online = false;
                    device.Stale = false;
                    device.UpdatedUtcTicks = 0;
                    device.StatusLine = "等待设备唤醒";
                    found[key] = device;
                }
            }
        }

        private static HidCollectionInfo ChooseEvisionCollection(List<HidCollectionInfo> candidates)
        {
            foreach (HidCollectionInfo candidate in candidates)
            {
                if (candidate.ProductId == EvisionProtocol.CablePid) return candidate;
            }
            return candidates[0];
        }

        private sealed class LogitechGroup
        {
            public HidCollectionInfo ShortCol;
            public HidCollectionInfo LongCol;
            public string Label;
            public ushort ProductId;
        }

        private void ScanCompX(List<HidCollectionInfo> collections, CancellationToken token,
            DateTime now, Dictionary<string, BatteryDevice> found)
        {
            Dictionary<string, HidCollectionInfo> candidates = new Dictionary<string, HidCollectionInfo>();
            foreach (HidCollectionInfo collection in collections)
            {
                if (!CompXProtocol.MatchesCollection(collection)) continue;
                string key = "compx:" + collection.VendorId.ToString("X4") + ":" + collection.ProductId.ToString("X4");
                if (!candidates.ContainsKey(key)) candidates[key] = collection;
            }
            foreach (KeyValuePair<string, HidCollectionInfo> pair in candidates)
            {
                token.ThrowIfCancellationRequested();
                string key = pair.Key;
                HidCollectionInfo collection = pair.Value;
                BatteryDevice previous = null;
                _lastKnown.TryGetValue(key, out previous);
                CompXReadResult reading = CompXProtocol.Read(collection, token);
                string name = CompXProducts.GetName(collection.VendorId, collection.ProductId);
                string transport = "2.4G 接收器";
                if (reading.HasReading)
                {
                    BatteryDevice device = new BatteryDevice();
                    device.Key = key;
                    device.Name = name;
                    device.Kind = DeviceKind.Mouse;
                    device.Transport = transport;
                    device.Percent = reading.Percent;
                    device.Charging = reading.Charging;
                    device.Online = true;
                    device.Stale = false;
                    device.UpdatedUtcTicks = now.Ticks;
                    device.StatusLine = reading.Charging ? "充电中" : "已连接";
                    found[key] = device;
                }
                else if (reading.Answered && !reading.Linked)
                {
                    found[key] = BuildInactive(key, name, DeviceKind.Mouse, transport, previous,
                        "未连接或已休眠", now);
                }
                else if (previous != null)
                {
                    found[key] = BuildInactive(key, name, DeviceKind.Mouse, transport, previous,
                        reading.Answered ? "未报告电量" : "等待设备响应", now);
                }
            }
        }

        private void ScanAula(List<HidCollectionInfo> collections, bool manualRefresh, CancellationToken token,
            DateTime now, Dictionary<string, BatteryDevice> found)
        {
            Dictionary<string, HidCollectionInfo> candidates = new Dictionary<string, HidCollectionInfo>();
            foreach (HidCollectionInfo collection in collections)
            {
                if (!AulaProtocol.MatchesCollection(collection)) continue;
                string key = "aula:" + collection.VendorId.ToString("X4") + ":" + collection.ProductId.ToString("X4");
                if (!candidates.ContainsKey(key)) candidates[key] = collection;
            }
            foreach (KeyValuePair<string, HidCollectionInfo> pair in candidates)
            {
                token.ThrowIfCancellationRequested();
                string key = pair.Key;
                HidCollectionInfo collection = pair.Value;
                BatteryDevice previous = null;
                _lastKnown.TryGetValue(key, out previous);
                DateTime lastAsk;
                bool wasAnswered;
                bool askedBefore = _lastAulaAskUtc.TryGetValue(key, out lastAsk);
                _lastAulaAnswered.TryGetValue(key, out wasAnswered);
                bool shouldAsk;
                if (!askedBefore || previous == null)
                {
                    shouldAsk = true;
                }
                else
                {
                    TimeSpan elapsed = now - lastAsk;
                    if (manualRefresh) shouldAsk = elapsed.TotalSeconds >= 15;
                    else shouldAsk = elapsed >= (wasAnswered ? TimeSpan.FromMinutes(5) : TimeSpan.FromMinutes(2));
                }
                if (!shouldAsk && previous != null)
                {
                    found[key] = previous.Clone();
                    continue;
                }

                AulaReadResult reading = AulaProtocol.Read(collection, token);
                _lastAulaAskUtc[key] = now;
                _lastAulaAnswered[key] = reading.Answered;
                string name = "2.4G 无线键盘";
                string transport = "2.4G 接收器";
                if (reading.Answered)
                {
                    BatteryDevice device = new BatteryDevice();
                    device.Key = key;
                    device.Name = name;
                    device.Kind = DeviceKind.Keyboard;
                    device.Transport = transport;
                    device.Percent = reading.Percent;
                    device.Charging = reading.Charging;
                    device.Online = true;
                    device.Stale = false;
                    device.UpdatedUtcTicks = now.Ticks;
                    device.StatusLine = reading.Charging ? "充电中" : "已连接";
                    found[key] = device;
                }
                else if (previous != null)
                {
                    found[key] = BuildInactive(key, name, DeviceKind.Keyboard, transport, previous,
                        previous.Percent.HasValue ? "已休眠，显示上次读数" : "等待设备响应", now);
                }
                else
                {
                    BatteryDevice device = new BatteryDevice();
                    device.Key = key;
                    device.Name = name;
                    device.Kind = DeviceKind.Keyboard;
                    device.Transport = transport;
                    device.Percent = null;
                    device.Charging = false;
                    device.Online = false;
                    device.Stale = false;
                    device.UpdatedUtcTicks = 0;
                    device.StatusLine = "等待设备响应";
                    found[key] = device;
                }
            }
        }

        private static string MiLabel(HidCollectionInfo collection)
        {
            string s = collection.InstanceId ?? collection.Path ?? "";
            int p = s.IndexOf("&MI_", StringComparison.OrdinalIgnoreCase);
            if (p < 0) p = s.IndexOf("&mi_", StringComparison.OrdinalIgnoreCase);
            if (p >= 0 && p + 5 < s.Length)
            {
                int n = p + 4;
                int end = n;
                while (end < s.Length && Uri.IsHexDigit(s[end])) end++;
                if (end > n) return "MI_" + s.Substring(n, end - n).ToUpperInvariant();
            }
            return "X";
        }

        private void ScanGameSir(List<HidCollectionInfo> collections, CancellationToken token,
            DateTime now, Dictionary<string, BatteryDevice> found)
        {
            HashSet<ushort> seen = new HashSet<ushort>();
            foreach (HidCollectionInfo collection in collections)
            {
                token.ThrowIfCancellationRequested();
                if (collection.VendorId != 0x3537 || !GameSirProtocol.IsStatusPad(collection.ProductId)) continue;
                if (collection.UsagePage != 0xFF7A || collection.Usage != 0x0001) continue;
                if (collection.InputLength < 64 || collection.OutputLength < 64) continue;
                if (!seen.Add(collection.ProductId)) continue;

                string key = "gamesir:" + collection.ProductId.ToString("X4");
                BatteryDevice previous = null;
                _lastKnown.TryGetValue(key, out previous);
                GameSirBattery reading = GameSirProtocol.Read(collection, token);
                string name = "GameSir 无线手柄";
                string transport = "2.4G 接收器";
                if (reading.Answered)
                {
                    BatteryDevice device = new BatteryDevice();
                    device.Key = key;
                    device.Name = name;
                    device.Kind = DeviceKind.Gamepad;
                    device.Transport = transport;
                    device.Percent = reading.Percent >= 0 ? (int?)reading.Percent : null;
                    device.Charging = reading.Charging;
                    device.Online = true;
                    device.Stale = false;
                    device.UpdatedUtcTicks = now.Ticks;
                    device.StatusLine = reading.Charging ? "充电中" : "已连接";
                    found[key] = device;
                }
                else if (previous != null)
                {
                    found[key] = BuildInactive(key, name, DeviceKind.Gamepad, transport, previous, "等待设备响应", now);
                }
            }
        }

        /// <summary>
        /// Logitech HID++ devices: Unifying / Bolt / LIGHTSPEED receivers and directly connected
        /// HID++ mice/keyboards. Feature discovery means no per-model table is needed.
        /// </summary>
        private void ScanLogitech(List<HidCollectionInfo> collections, CancellationToken token,
            DateTime now, Dictionary<string, BatteryDevice> found)
        {
            Dictionary<string, LogitechGroup> groups = new Dictionary<string, LogitechGroup>();
            foreach (HidCollectionInfo collection in collections)
            {
                if (collection.VendorId != 0x046D || collection.UsagePage != 0xFF00) continue;
                if (collection.Usage != 0x01 && collection.Usage != 0x02) continue;
                string label = MiLabel(collection);
                string groupKey = collection.ProductId.ToString("X4") + ":" + label;
                LogitechGroup group;
                if (!groups.TryGetValue(groupKey, out group))
                {
                    group = new LogitechGroup();
                    group.Label = label;
                    group.ProductId = collection.ProductId;
                    groups[groupKey] = group;
                }
                if (collection.Usage == 0x01 && group.ShortCol == null) group.ShortCol = collection;
                if (collection.Usage == 0x02 && group.LongCol == null) group.LongCol = collection;
            }

            foreach (LogitechGroup group in groups.Values)
            {
                token.ThrowIfCancellationRequested();
                HidppDevice h = HidppDevice.Open(group.ShortCol, group.LongCol);
                if (h == null) continue;
                try
                {
                    List<byte> candidates = new List<byte>();
                    for (byte idx = 1; idx <= 6; idx++)
                    {
                        token.ThrowIfCancellationRequested();
                        HidppReply ping = h.Ping(idx, token, 350);
                        if (ping.Ok && ping.Params != null && ping.Params.Length >= 3 && ping.Params[0] >= 2)
                            candidates.Add(idx);
                        else if (ping.IsError && ping.ErrorCode == 0x01)
                            candidates.Add(idx); // HID++ 1.0 device
                    }
                    if (candidates.Count == 0)
                    {
                        HidppReply ping = h.Ping(0xFF, token, 350);
                        if (ping.Ok && ping.Params != null && ping.Params.Length >= 3 && ping.Params[0] >= 2)
                            candidates.Add(0xFF);
                        else if (ping.IsError && ping.ErrorCode == 0x01)
                            candidates.Add(0xFF);
                    }

                    string product = "";
                    if (group.LongCol != null) product = group.LongCol.Product ?? "";
                    if (product.Length == 0 && group.ShortCol != null) product = group.ShortCol.Product ?? "";

                    foreach (byte idx in candidates)
                    {
                        token.ThrowIfCancellationRequested();
                        LogitechReading reading = LogitechProtocol.ReadDevice(h, idx, group.ProductId, product, token);
                        string key = "logi:" + group.ProductId.ToString("X4") + ":" + group.Label + ":" + idx.ToString("X2");
                        BatteryDevice previous = null;
                        _lastKnown.TryGetValue(key, out previous);
                        string transport = idx == 0xFF ? "Logitech 直连" : "Logitech 接收器";
                        string name = string.IsNullOrEmpty(reading.Name)
                            ? (previous != null ? previous.Name : "Logitech 无线设备") : reading.Name;
                        DeviceKind kind = reading.Kind == DeviceKind.Other && previous != null
                            ? previous.Kind : reading.Kind;

                        if (reading.Found)
                        {
                            BatteryDevice device = new BatteryDevice();
                            device.Key = key;
                            device.Name = name;
                            device.Kind = kind;
                            device.Transport = transport;
                            device.Percent = reading.Percent;
                            device.Charging = reading.Charging;
                            device.Online = true;
                            device.Stale = false;
                            device.UpdatedUtcTicks = now.Ticks;
                            device.StatusLine = reading.Charging ? "充电中" : "已连接";
                            found[key] = device;
                        }
                        else if (previous != null)
                        {
                            found[key] = BuildInactive(key, name, kind, transport, previous, "等待设备响应", now);
                        }
                    }
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    Logger.Error("Logitech HID++ 读取异常（PID " + group.ProductId.ToString("X4") + "）。", ex);
                }
                finally
                {
                    h.Dispose();
                }
            }
        }

        private static BatteryDevice BuildInactive(string key, string name, DeviceKind kind,
            string transport, BatteryDevice previous, string reason, DateTime now)
        {
            BatteryDevice device = new BatteryDevice();
            device.Key = key;
            device.Name = name;
            device.Kind = kind;
            device.Transport = transport;
            device.Charging = false;
            device.Online = false;
            if (previous != null && previous.Percent.HasValue)
            {
                device.Percent = previous.Percent;
                device.Stale = true;
                device.UpdatedUtcTicks = previous.UpdatedUtcTicks;
            }
            else
            {
                device.Percent = null;
                device.Stale = false;
                device.UpdatedUtcTicks = 0;
            }
            device.StatusLine = reason;
            return device;
        }

        private static void SortDevices(List<BatteryDevice> devices)
        {
            devices.Sort(delegate(BatteryDevice a, BatteryDevice b)
            {
                int ga = GroupForSort(a);
                int gb = GroupForSort(b);
                if (ga != gb) return ga.CompareTo(gb);
                int byName = string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase);
                if (byName != 0) return byName;
                return string.Compare(a.Key, b.Key, StringComparison.Ordinal);
            });
        }

        private static int GroupForSort(BatteryDevice d)
        {
            if (d.Online && d.Percent.HasValue) return 0;
            if (d.Percent.HasValue) return 1;
            if (!d.Online) return 2;
            return 3;
        }
    }
}
