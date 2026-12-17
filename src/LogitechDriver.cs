using System;
using System.Collections.Generic;
using System.Text;
using System.Threading;

namespace WirelessBatteryTray
{
    internal struct HidppReply
    {
        public bool Ok;
        public bool IsError;
        public byte ErrorCode;
        public byte[] Params;
    }

    /// <summary>
    /// Minimal Logitech HID++ transport: short reports (0x10) and long reports (0x11), replies read
    /// from both vendor collections. Battery features are discovered through the root feature, so
    /// no model table is needed. Protocol facts from Solaar and BatteryHub (see LICENSES.md).
    /// </summary>
    internal sealed class HidppDevice : IDisposable
    {
        private static readonly byte[] SwIds = { 0x0D, 0x0E, 0x0C, 0x09 };
        private static int _swTurn;
        private OverlappedHidDevice _short;
        private OverlappedHidDevice _long;
        private int _shortLen = 7;
        private int _longLen = 20;
        private int _turn;

        private HidppDevice() { }

        public static HidppDevice Open(HidCollectionInfo shortCol, HidCollectionInfo longCol)
        {
            HidppDevice h = new HidppDevice();
            if (shortCol != null)
            {
                h._short = OverlappedHidDevice.Open(shortCol.Path);
                if (shortCol.InputLength > 0) h._shortLen = shortCol.InputLength;
            }
            if (longCol != null)
            {
                h._long = OverlappedHidDevice.Open(longCol.Path);
                if (longCol.InputLength > 0) h._longLen = longCol.InputLength;
            }
            if (h._short == null && h._long == null) return null;
            return h;
        }

        public byte NextSwId()
        {
            return SwIds[_turn++ & 3];
        }

        public HidppReply Request(byte deviceIndex, byte b2, byte b3, byte[] args, bool forceShort,
            int timeoutMs, CancellationToken token)
        {
            HidppReply reply = new HidppReply();
            token.ThrowIfCancellationRequested();
            bool useLong = _long != null && !forceShort;
            OverlappedHidDevice writer = useLong ? _long : _short;
            if (writer == null) return reply;
            int length = useLong ? 20 : 7;
            byte[] message = new byte[length];
            message[0] = (byte)(useLong ? 0x11 : 0x10);
            message[1] = deviceIndex;
            message[2] = b2;
            message[3] = b3;
            if (args != null)
            {
                int n = Math.Min(args.Length, length - 4);
                Array.Copy(args, 0, message, 4, n);
            }
            if (!writer.WriteReport(message, 300)) return reply;

            DateTime deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
            while (DateTime.UtcNow < deadline)
            {
                token.ThrowIfCancellationRequested();
                byte[] report = null;
                if (_long != null)
                {
                    report = _long.ReadReport(_longLen, 15);
                    if (report != null && ProcessReport(report, deviceIndex, b2, b3, ref reply)) return reply;
                }
                if (_short != null)
                {
                    report = _short.ReadReport(_shortLen, 15);
                    if (report != null && ProcessReport(report, deviceIndex, b2, b3, ref reply)) return reply;
                }
            }
            return reply;
        }

        private static bool ProcessReport(byte[] report, byte deviceIndex, byte b2, byte b3, ref HidppReply reply)
        {
            if (report == null || report.Length < 7) return false;
            if ((report[0] != 0x10 && report[0] != 0x11) || report[1] != deviceIndex) return false;
            if (report[2] == b2 && report[3] == b3)
            {
                int count = Math.Max(0, Math.Min(report.Length - 4, 16));
                byte[] p = new byte[count];
                Array.Copy(report, 4, p, 0, count);
                reply.Ok = true;
                reply.Params = p;
                return true;
            }
            if ((report[2] == 0xFF || report[2] == 0x8F) && report[3] == b2 && report[4] == b3)
            {
                reply.IsError = true;
                reply.ErrorCode = report[5];
                return true;
            }
            return false;
        }

        public HidppReply Ping(byte deviceIndex, CancellationToken token, int timeoutMs)
        {
            return Request(deviceIndex, 0x00, (byte)(0x10 | NextSwId()), new byte[] { 0, 0, 0x5A },
                false, timeoutMs, token);
        }

        public HidppReply Call(byte deviceIndex, byte featureIndex, byte function, byte[] args, CancellationToken token)
        {
            return Request(deviceIndex, featureIndex, (byte)((function << 4) | NextSwId()), args,
                false, 500, token);
        }

        public byte FeatureIndex(byte deviceIndex, ushort featureId, CancellationToken token)
        {
            byte[] args = { (byte)(featureId >> 8), (byte)(featureId & 0xFF) };
            HidppReply r = Call(deviceIndex, 0x00, 0x00, args, token);
            if (!r.Ok || r.Params == null || r.Params.Length == 0) return 0;
            return r.Params[0];
        }

        public void Dispose()
        {
            if (_short != null) { _short.Dispose(); _short = null; }
            if (_long != null) { _long.Dispose(); _long = null; }
        }
    }

    internal sealed class LogitechReading
    {
        public bool Found;
        public int Percent;
        public bool Charging;
        public string Name;
        public DeviceKind Kind;
    }

    internal static class LogitechProtocol
    {
        internal static readonly int[] LiIonMillivolts =
        {
            4186, 4067, 3989, 3922, 3859, 3811, 3778, 3751, 3717, 3671, 3646, 3579, 3500
        };
        internal static readonly int[] LiIonPercents =
        {
            100, 90, 80, 70, 60, 50, 40, 30, 20, 10, 5, 2, 0
        };

        internal static int LiIonPercent(int millivolts)
        {
            if (millivolts >= LiIonMillivolts[0]) return 100;
            int last = LiIonMillivolts.Length - 1;
            if (millivolts <= LiIonMillivolts[last]) return 0;
            for (int i = 0; i < last; i++)
            {
                int hi = LiIonMillivolts[i];
                int lo = LiIonMillivolts[i + 1];
                if (millivolts <= hi && millivolts >= lo)
                {
                    double t = (millivolts - lo) / (double)(hi - lo);
                    double p = LiIonPercents[i + 1] + (LiIonPercents[i] - LiIonPercents[i + 1]) * t;
                    return Math.Max(0, Math.Min(100, (int)Math.Round(p)));
                }
            }
            return 0;
        }

        internal static DeviceKind KindFromType(byte type)
        {
            switch (type)
            {
                case 0x00:
                case 0x02:
                    return DeviceKind.Keyboard;
                case 0x03:
                case 0x04:
                case 0x05:
                    return DeviceKind.Mouse;
                case 0x08:
                    return DeviceKind.Headset;
                case 0x0B:
                case 0x0C:
                    return DeviceKind.Gamepad;
                default:
                    return DeviceKind.Other;
            }
        }

        internal static DeviceKind GuessKind(string name)
        {
            string lower = (name ?? "").ToLowerInvariant();
            if (lower.Contains("keyboard")) return DeviceKind.Keyboard;
            if (lower.Contains("mouse")) return DeviceKind.Mouse;
            if (lower.Contains("headset") || lower.Contains("headphone")) return DeviceKind.Headset;
            if (lower.Contains("gamepad") || lower.Contains("controller")) return DeviceKind.Gamepad;
            return DeviceKind.Other;
        }

        private static string ReadName(HidppDevice h, byte idx, byte feature, CancellationToken token)
        {
            if (feature == 0) return "";
            HidppReply lenReply = h.Call(idx, feature, 0, null, token);
            if (!lenReply.Ok || lenReply.Params == null || lenReply.Params.Length == 0) return "";
            int length = Math.Min(64, (int)lenReply.Params[0]);
            if (length <= 0) return "";
            StringBuilder sb = new StringBuilder(length);
            for (int offset = 0; offset < length; offset += 16)
            {
                HidppReply chunk = h.Call(idx, feature, 1, new byte[] { (byte)offset }, token);
                if (!chunk.Ok || chunk.Params == null || chunk.Params.Length == 0) break;
                bool ended = false;
                for (int i = 0; i < chunk.Params.Length && sb.Length < length; i++)
                {
                    byte b = chunk.Params[i];
                    if (b == 0) { ended = true; break; }
                    if (b >= 32 && b < 127) sb.Append((char)b);
                }
                if (ended) break;
            }
            return sb.ToString().Trim();
        }

        internal static LogitechReading ReadDevice(HidppDevice h, byte idx, ushort pid, string product,
            CancellationToken token)
        {
            LogitechReading reading = new LogitechReading();
            reading.Kind = DeviceKind.Other;
            HidppReply ping = h.Ping(idx, token, 450);
            bool hidpp20 = ping.Ok && ping.Params != null && ping.Params.Length >= 3 && ping.Params[0] >= 2;

            if (hidpp20)
            {
                byte nameFeature = h.FeatureIndex(idx, 0x0005, token);
                string name = ReadName(h, idx, nameFeature, token);
                byte typeCode = 0xFF;
                if (nameFeature != 0)
                {
                    HidppReply typeReply = h.Call(idx, nameFeature, 2, null, token);
                    if (typeReply.Ok && typeReply.Params != null && typeReply.Params.Length > 0)
                        typeCode = typeReply.Params[0];
                }
                reading.Kind = KindFromType(typeCode);
                if (reading.Kind == DeviceKind.Other) reading.Kind = GuessKind(name);
                if (name.Length > 0)
                {
                    if (name.StartsWith("Logitech", StringComparison.OrdinalIgnoreCase) ||
                        name.StartsWith("G ", StringComparison.OrdinalIgnoreCase) ||
                        name.StartsWith("MX", StringComparison.OrdinalIgnoreCase))
                        reading.Name = name;
                    else
                        reading.Name = "Logitech " + name;
                }

                // UnifiedBattery (0x1004) is the current feature. Older devices use BatteryStatus
                // (0x1000) or BatteryVoltage (0x1001); try them in that order.
                byte f = h.FeatureIndex(idx, 0x1004, token);
                if (f != 0)
                {
                    HidppReply r = h.Call(idx, f, 1, null, token);
                    if (r.Ok && r.Params != null && r.Params.Length >= 3)
                    {
                        int soc = r.Params[0];
                        int level = r.Params[1];
                        int status = r.Params[2];
                        if (soc > 0 && soc <= 100) reading.Percent = soc;
                        else if ((level & 8) != 0) reading.Percent = 100;
                        else if ((level & 4) != 0) reading.Percent = 60;
                        else if ((level & 2) != 0) reading.Percent = 20;
                        else if (level != 0) reading.Percent = 5;
                        reading.Charging = status == 1 || status == 2 || status == 4;
                        if (reading.Percent >= 0) reading.Found = true;
                    }
                }
                if (!reading.Found)
                {
                    f = h.FeatureIndex(idx, 0x1000, token);
                    if (f != 0)
                    {
                        HidppReply r = h.Call(idx, f, 0, null, token);
                        if (r.Ok && r.Params != null && r.Params.Length >= 3)
                        {
                            int pct = r.Params[0];
                            int status = r.Params[2];
                            reading.Charging = status >= 1 && status <= 4;
                            if (pct <= 100) reading.Percent = pct;
                            if (reading.Percent == 0 && status == 3) reading.Percent = 100;
                            if (reading.Percent > 0) reading.Found = true;
                        }
                    }
                }
                if (!reading.Found)
                {
                    f = h.FeatureIndex(idx, 0x1001, token);
                    if (f != 0)
                    {
                        HidppReply r = h.Call(idx, f, 0, null, token);
                        if (r.Ok && r.Params != null && r.Params.Length >= 3)
                        {
                            int millivolts = (r.Params[0] << 8) | r.Params[1];
                            reading.Charging = (r.Params[2] & 0x80) != 0;
                            if (millivolts != 0)
                            {
                                reading.Percent = LiIonPercent(millivolts);
                                reading.Found = true;
                            }
                        }
                    }
                }
            }
            else if (ping.IsError && ping.ErrorCode == 0x01)
            {
                // HID++ 1.0: register 0x0D is the exact battery percentage.
                HidppReply r = h.Request(idx, 0x81, 0x0D, null, true, 500, token);
                if (r.Ok && r.Params != null && r.Params.Length >= 3 && r.Params[0] > 0 && r.Params[0] <= 100)
                {
                    reading.Percent = r.Params[0];
                    reading.Charging = r.Params[2] >= 0x21 && r.Params[2] <= 0x26;
                    reading.Found = true;
                }
                if (!reading.Found)
                {
                    r = h.Request(idx, 0x81, 0x07, null, true, 500, token);
                    if (r.Ok && r.Params != null && r.Params.Length >= 2 && r.Params[0] > 0)
                    {
                        int[] coarse = { 0, 5, 10, 20, 35, 50, 75, 100 };
                        int level = Math.Min(7, (int)r.Params[0]);
                        reading.Percent = coarse[level];
                        reading.Charging = r.Params[1] >= 0x21 && r.Params[1] <= 0x26;
                        reading.Found = true;
                    }
                }
            }

            if (string.IsNullOrEmpty(reading.Name))
            {
                if (idx == 0xFF && !string.IsNullOrEmpty(product)) reading.Name = product;
                else reading.Name = "Logitech 无线设备";
            }
            if (reading.Kind == DeviceKind.Other) reading.Kind = GuessKind(reading.Name);
            return reading;
        }
    }
}
