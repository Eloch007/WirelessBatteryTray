using System;
using System.Collections.Generic;

namespace WirelessBatteryTray
{
    public enum DeviceKind
    {
        Other = 0,
        Mouse = 1,
        Keyboard = 2,
        Headset = 3,
        Gamepad = 4
    }

    /// <summary>A single wireless device as shown in the flyout and stored in the small cache.</summary>
    public sealed class BatteryDevice
    {
        public string Key { get; set; }
        public string Name { get; set; }
        public DeviceKind Kind { get; set; }
        public string Transport { get; set; }
        public int? Percent { get; set; }
        public bool Charging { get; set; }
        public bool Online { get; set; }
        public bool Stale { get; set; }
        public string StatusLine { get; set; }
        public long UpdatedUtcTicks { get; set; }

        public BatteryDevice Clone()
        {
            BatteryDevice copy = new BatteryDevice();
            copy.Key = Key;
            copy.Name = Name;
            copy.Kind = Kind;
            copy.Transport = Transport;
            copy.Percent = Percent;
            copy.Charging = Charging;
            copy.Online = Online;
            copy.Stale = Stale;
            copy.StatusLine = StatusLine;
            copy.UpdatedUtcTicks = UpdatedUtcTicks;
            return copy;
        }
    }

    public sealed class ScanOutcome
    {
        public List<BatteryDevice> Devices { get; set; }
        public DateTime CompletedAtUtc { get; set; }
        public string ErrorMessage { get; set; }

        public ScanOutcome()
        {
            Devices = new List<BatteryDevice>();
            CompletedAtUtc = DateTime.UtcNow;
        }
    }
}
