using System;
using System.Collections.Generic;
using System.Threading;

namespace WirelessBatteryTray
{
    internal struct GameSirBattery
    {
        public bool Answered;
        public int Percent; // -1 while charging without a level, per protocol
        public bool Charging;
    }

    /// <summary>
    /// GameSir 2.4G gamepads that answer the FF7A:0001 status request. For example the Nova 2
    /// (PID 1098): 65-byte unnumbered reports, request 00 01 01 ..., reply 00 01 ... with the
    /// level at byte 19 (0xFF while charging). Protocol facts from BatteryHub / BrimDeck.
    /// </summary>
    internal static class GameSirProtocol
    {
        private static readonly HashSet<ushort> StatusPads = new HashSet<ushort>
        {
            0x1098, 0x10BD, 0x100F, 0x1040, 0x1141, 0x105A, 0x10BE
        };

        internal static bool IsStatusPad(ushort productId)
        {
            return StatusPads.Contains(productId);
        }

        /// <summary>
        /// Parses the full HID input report (report-id byte included). Also accepts the report
        /// after the report-id byte has been stripped, as some callers receive it.
        /// </summary>
        internal static bool TryParseStatusReply(byte[] report, out int percent, out bool charging)
        {
            percent = -1;
            charging = false;
            if (report == null || report.Length < 19) return false;
            int offset = 0;
            if (report.Length >= 20 && report[0] == 0x00) offset = 1;
            if (report.Length - offset < 19) return false;
            if (report[offset] != 0x01) return false;
            bool hasAddress = false;
            for (int i = offset + 2; i <= offset + 6; i++)
            {
                if (report[i] != 0) { hasAddress = true; break; }
            }
            if (!hasAddress) return false; // pad not linked / zeroed status frame
            byte level = report[offset + 18];
            if (level == 0xFF) { percent = -1; charging = true; return true; }
            if (level >= 1 && level <= 100) { percent = level; charging = false; return true; }
            return false;
        }

        internal static GameSirBattery Read(HidCollectionInfo collection, CancellationToken token)
        {
            GameSirBattery result = new GameSirBattery();
            OverlappedHidDevice device = OverlappedHidDevice.Open(collection.Path);
            if (device == null) return result;
            try
            {
                device.FlushInput();
                int outLen = collection.OutputLength > 0 ? collection.OutputLength : 65;
                byte[] request = new byte[outLen];
                request[0] = 0x00;
                request[1] = 0x01;
                request[2] = 0x01;
                if (!device.WriteReport(request, 400)) return result;
                int inLen = collection.InputLength > 0 ? collection.InputLength : 65;
                DateTime deadline = DateTime.UtcNow.AddMilliseconds(650);
                while (DateTime.UtcNow < deadline)
                {
                    token.ThrowIfCancellationRequested();
                    int remaining = (int)Math.Max(1, (deadline - DateTime.UtcNow).TotalMilliseconds);
                    byte[] report = device.ReadReport(inLen, Math.Min(remaining, 200));
                    if (report == null) continue;
                    int percent;
                    bool charging;
                    if (TryParseStatusReply(report, out percent, out charging))
                    {
                        result.Answered = true;
                        result.Percent = percent;
                        result.Charging = charging;
                        return result;
                    }
                }
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch
            {
                // No reply while the pad sleeps is normal.
            }
            finally
            {
                device.Dispose();
            }
            return result;
        }
    }
}
