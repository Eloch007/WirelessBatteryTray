using System;
using System.Collections.Generic;
using System.Threading;

namespace WirelessBatteryTray
{
    internal struct AulaReadResult
    {
        public bool Answered;
        public int Percent;
        public bool Charging;
    }

    /// <summary>
    /// AULA / MCHOSE / Redragon / Cyberlynx keyboards on the shared "BY" 2.4G receivers
    /// (3554:FA09, 3554:FB40, 41E4:2001/2004, 258A:01BB, 05AC:024F). Vendor collection FF02/FF04
    /// usage 0x0002 carries 20-byte reports: request 13 4A PK 00 ... SS, reply 13 (4A|CC) ...
    /// level at byte 5, charging in the high nibble of byte 6. Facts from Device-Battery-Info,
    /// womier-l65-linux and BatteryHub's aula.rs.
    /// </summary>
    internal static class AulaProtocol
    {
        internal const int ReportLength = 20;
        internal const byte ReportId = 0x13;
        internal const byte CmdBattery = 0x4A;

        private static readonly ushort[] ReceiverVids = { 0x3554, 0x3554, 0x41E4, 0x41E4, 0x258A, 0x05AC };
        private static readonly ushort[] ReceiverPids = { 0xFA09, 0xFB40, 0x2001, 0x2004, 0x01BB, 0x024F };

        internal static bool IsKnownReceiver(ushort vid, ushort pid)
        {
            for (int i = 0; i < ReceiverVids.Length; i++)
                if (ReceiverVids[i] == vid && ReceiverPids[i] == pid) return true;
            return false;
        }

        internal static bool MatchesCollection(HidCollectionInfo c)
        {
            return IsKnownReceiver(c.VendorId, c.ProductId) &&
                   (c.UsagePage == 0xFF02 || c.UsagePage == 0xFF04) && c.Usage == 0x0002 &&
                   c.InputLength == ReportLength && c.OutputLength == ReportLength;
        }

        internal static byte Sum(byte[] report)
        {
            byte sum = 0;
            for (int i = 0; i < ReportLength - 1; i++) sum = (byte)(sum + report[i]);
            return sum;
        }

        internal static byte[] BuildRequest(byte packets)
        {
            byte[] r = new byte[ReportLength];
            r[0] = ReportId;
            r[1] = CmdBattery;
            r[2] = packets;
            r[ReportLength - 1] = Sum(r);
            return r;
        }

        internal static bool TryDecode(byte[] r, out int percent, out bool charging)
        {
            percent = 0;
            charging = false;
            if (r == null || r.Length < ReportLength || r[0] != ReportId) return false;
            if ((r[1] & 0x7F) != CmdBattery) return false;
            bool nonZeroPayload = false;
            for (int i = 4; i < ReportLength - 1; i++)
                if (r[i] != 0) { nonZeroPayload = true; break; }
            if (!nonZeroPayload) return false; // echo of the request
            bool checksumOk = r[ReportLength - 1] == Sum(r);
            bool mchose = r[ReportLength - 1] == 0 && r[2] == 1 && r[3] == 0;
            if (!checksumOk && !mchose) return false;
            int level = r[5];
            if (level < 1 || level > 100) return false;
            percent = level;
            charging = (r[6] >> 4) == 1;
            return true;
        }

        internal static AulaReadResult Read(HidCollectionInfo collection, CancellationToken token)
        {
            AulaReadResult result = new AulaReadResult();
            OverlappedHidDevice device = OverlappedHidDevice.Open(collection.Path);
            if (device == null) return result;
            try
            {
                device.FlushInput();
                int outLen = collection.OutputLength > 0 ? collection.OutputLength : ReportLength;
                int inLen = collection.InputLength > 0 ? collection.InputLength : ReportLength;
                DateTime deadline = DateTime.UtcNow.AddMilliseconds(4000);
                DateTime nextSend = DateTime.MinValue;
                int sent = 0;
                while (DateTime.UtcNow < deadline)
                {
                    token.ThrowIfCancellationRequested();
                    DateTime now = DateTime.UtcNow;
                    if (now >= nextSend)
                    {
                        if (!device.WriteReport(BuildRequest((byte)(sent & 1)), 400)) return result;
                        sent++;
                        nextSend = DateTime.UtcNow.AddMilliseconds(1300);
                    }
                    int wait = (int)Math.Max(1, (nextSend - DateTime.UtcNow).TotalMilliseconds);
                    wait = Math.Min(wait, (int)Math.Max(1, (deadline - DateTime.UtcNow).TotalMilliseconds));
                    byte[] reply = device.ReadReport(inLen, Math.Min(wait, 200));
                    if (reply == null) continue;
                    int percent;
                    bool charging;
                    if (TryDecode(reply, out percent, out charging))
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
                // Receiver without a linked keyboard or a sleeping keyboard: no reply.
            }
            finally
            {
                device.Dispose();
            }
            return result;
        }
    }
}
