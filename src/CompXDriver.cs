using System;
using System.Collections.Generic;
using System.Threading;

namespace WirelessBatteryTray
{
    internal struct CompXReadResult
    {
        public bool Answered;   // receiver returned a valid protocol frame for this mouse
        public bool Linked;     // true when status cmd 03 says a mouse is linked
        public bool HasReading; // valid power reply (cmd 04)
        public int Percent;
        public bool Charging;
    }

    /// <summary>
    /// CompX "report 8" mice (VID 3554, ATK 373B, Pulsar 3710 and relatives): 17-byte vendor
    /// collection, request 08 CC ... SS, reply with echoed command and checksum. Cmd 03 tells
    /// whether a mouse is linked, cmd 04 returns level, charging and battery voltage.
    /// Protocol facts from the Linux hid-pulsar driver and BatteryHub's compx.rs.
    /// </summary>
    internal static class CompXProtocol
    {
        internal const int ReportLength = 17;
        internal const byte ReportId = 0x08;
        internal const byte CmdStatus = 0x03;
        internal const byte CmdPower = 0x04;

        internal static bool IsSupportedProduct(ushort vid, ushort pid)
        {
            return CompXProducts.IsKnown(vid, pid);
        }

        internal static bool MatchesCollection(HidCollectionInfo c)
        {
            return CompXProducts.IsKnown(c.VendorId, c.ProductId) && c.UsagePage >= 0xFF00 &&
                   c.InputLength == ReportLength && c.OutputLength == ReportLength;
        }

        internal static byte Checksum(byte[] report)
        {
            byte sum = 0x55;
            for (int i = 0; i < ReportLength - 1; i++) sum = (byte)(sum - report[i]);
            return sum;
        }

        internal static byte[] BuildRequest(byte command, byte selector)
        {
            byte[] r = new byte[ReportLength];
            r[0] = ReportId;
            r[1] = command;
            r[5] = selector;
            r[ReportLength - 1] = Checksum(r);
            return r;
        }

        private static bool HasValidEnvelope(byte[] r, byte command)
        {
            return r != null && r.Length >= ReportLength && r[0] == ReportId && r[1] == command &&
                   r[ReportLength - 1] == Checksum(r);
        }

        internal static bool TryParseStatus(byte[] r, out bool linked)
        {
            linked = false;
            if (!HasValidEnvelope(r, CmdStatus) || r[6] > 1) return false;
            linked = r[6] == 1;
            return true;
        }

        internal static bool TryParsePower(byte[] r, out int percent, out bool charging)
        {
            percent = 0;
            charging = false;
            if (!HasValidEnvelope(r, CmdPower) || r[6] > 100 || r[7] > 1) return false;
            percent = r[6];
            charging = r[7] == 1;
            return true;
        }

        private static bool BytesEqual(byte[] a, byte[] b)
        {
            if (a == null || b == null || a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++) if (a[i] != b[i]) return false;
            return true;
        }

        private static byte[] Query(OverlappedHidDevice device, int inputLength, byte command, byte selector,
            CancellationToken token)
        {
            device.FlushInput();
            byte[] request = BuildRequest(command, selector);
            if (!device.WriteReport(request, 300)) return null;
            DateTime deadline = DateTime.UtcNow.AddMilliseconds(300);
            while (DateTime.UtcNow < deadline)
            {
                token.ThrowIfCancellationRequested();
                int remaining = (int)Math.Max(1, (deadline - DateTime.UtcNow).TotalMilliseconds);
                byte[] reply = device.ReadReport(inputLength, Math.Min(remaining, 100));
                if (reply == null || reply.Length < ReportLength) continue;
                if (BytesEqual(reply, request)) continue; // request echo
                if (reply[0] == ReportId && reply[1] == command) return reply;
            }
            return null;
        }

        internal static CompXReadResult Read(HidCollectionInfo collection, CancellationToken token)
        {
            CompXReadResult result = new CompXReadResult();
            OverlappedHidDevice device = OverlappedHidDevice.Open(collection.Path);
            if (device == null) return result;
            try
            {
                int length = collection.InputLength > 0 ? collection.InputLength : ReportLength;
                byte[] statusReply = Query(device, length, CmdStatus, 0, token);
                bool linked;
                if (statusReply == null || !TryParseStatus(statusReply, out linked)) return result;
                result.Answered = true;
                result.Linked = linked;
                if (!linked) return result;
                byte[] powerReply = Query(device, length, CmdPower, 0, token);
                int percent;
                bool charging;
                if (powerReply != null && TryParsePower(powerReply, out percent, out charging))
                {
                    result.HasReading = true;
                    result.Percent = percent;
                    result.Charging = charging;
                }
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch
            {
                // A sleeping or unplugged mouse is a normal no-reply case.
            }
            finally
            {
                device.Dispose();
            }
            return result;
        }
    }
}
