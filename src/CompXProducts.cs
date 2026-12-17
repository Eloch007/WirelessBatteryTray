using System.Collections.Generic;

namespace WirelessBatteryTray
{
    /// <summary>Product IDs handled by the CompX report-8 protocol (facts from BatteryHub).</summary>
    internal static class CompXProducts
    {
        private static readonly Dictionary<int, string> Names = Build();
        private static Dictionary<int, string> Build()
        {
            Dictionary<int, string> d = new Dictionary<int, string>();
            d[(0x3554 << 16) | 0xFB0A] = "Dark Project Novus";
            d[(0x3554 << 16) | 0xF553] = "Wireless mouse";
            d[(0x3554 << 16) | 0xF5BC] = "Dark Project ME5 Pro";
            d[(0x3554 << 16) | 0xF54F] = "Wireless mouse";
            d[(0x3554 << 16) | 0xF54D] = "Wireless mouse";
            d[(0x3554 << 16) | 0xF508] = "Pulsar mouse";
            d[(0x3554 << 16) | 0xF509] = "Pulsar mouse";
            d[(0x3554 << 16) | 0xF507] = "Pulsar mouse";
            d[(0x3554 << 16) | 0xF57C] = "Kysona M600";
            d[(0x3554 << 16) | 0xF5D5] = "Wireless mouse";
            d[(0x3554 << 16) | 0xF57D] = "Kysona M600";
            d[(0x373B << 16) | 0x1085] = "VXE R1 SE+";
            d[(0x3554 << 16) | 0xF58F] = "VXE R1 SE+";
            d[(0x3554 << 16) | 0xF58A] = "VXE Dragonfly R1";
            d[(0x3554 << 16) | 0xF58C] = "VXE Dragonfly R1";
            d[(0x3554 << 16) | 0xF510] = "LAMZU mouse";
            d[(0x3554 << 16) | 0xF50F] = "LAMZU mouse";
            d[(0x3554 << 16) | 0xF527] = "Zaopin mouse";
            d[(0x3554 << 16) | 0xF524] = "Zaopin mouse";
            d[(0x3554 << 16) | 0xF526] = "Zaopin mouse";
            d[(0x373B << 16) | 0x10C9] = "ATK mouse";
            d[(0x373B << 16) | 0x1278] = "ATK mouse";
            d[(0x373B << 16) | 0x1279] = "ATK A9 Air+";
            d[(0x3710 << 16) | 0x5406] = "Pulsar TenZ";
            d[(0x3710 << 16) | 0x5501] = "Pulsar wireless mouse";
            d[(0x3710 << 16) | 0x3415] = "Pulsar TenZ";
            d[(0x3554 << 16) | 0xFB44] = "Attack Shark R11 Ultra";
            d[(0x3554 << 16) | 0xFB43] = "Attack Shark R11 Ultra";
            d[(0x3554 << 16) | 0xF505] = "VGN Dragonfly";
            d[(0x3554 << 16) | 0xF506] = "VGN Dragonfly";
            d[(0x3770 << 16) | 0x0200] = "Hitscan Hyperlight";
            d[(0x3770 << 16) | 0x0300] = "Hitscan Hyperlight";
            d[(0x3770 << 16) | 0x0100] = "Hitscan Hyperlight";
            d[(0x3554 << 16) | 0xF517] = "Wireless mouse";
            d[(0x3554 << 16) | 0xF58E] = "VXE R1 SE+";
            d[(0x3554 << 16) | 0xF54B] = "GravaStar Mercury X";
            d[(0x373B << 16) | 0x1286] = "ATK X1 Ultimate";
            d[(0x373B << 16) | 0x104D] = "VXE MAD R";
            d[(0x373B << 16) | 0x1040] = "VXE MAD R";
            d[(0x373B << 16) | 0x103F] = "VXE MAD R";
            d[(0x3554 << 16) | 0xF53E] = "Dark Project Nexus";
            d[(0x3554 << 16) | 0xF539] = "ARDOR GAMING Alpha";
            d[(0x3554 << 16) | 0xF567] = "AJAZZ AJ199 4K";
            d[(0x3554 << 16) | 0xFB16] = "Lofree Hypace";
            d[(0x3554 << 16) | 0xFB14] = "Lofree Hypace";
            d[(0x3554 << 16) | 0xF55D] = "Redragon mouse";
            d[(0x3554 << 16) | 0xFB3F] = "IO Aurora Pro";
            d[(0x3554 << 16) | 0xFB50] = "VGN DragonFly F1 SE";
            d[(0x3554 << 16) | 0xFB5C] = "Kreo Anzu";
            d[(0x3554 << 16) | 0xF503] = "VGN / ATK Dragonfly F1";
            d[(0x3554 << 16) | 0xF5E4] = "Monka mouse";
            d[(0x379A << 16) | 0x3328] = "HATOR Quasar 3 PRO";
            d[(0x3554 << 16) | 0xFB40] = "IO Aurora Pro";
            d[(0x3554 << 16) | 0xFB2A] = "Akko mouse";
            d[(0x379A << 16) | 0x0CEC] = "HATOR Quasar 3 Ultra";
            d[(0x379A << 16) | 0x3319] = "HATOR Quasar 3 Ultima";
            d[(0x373B << 16) | 0x11F4] = "ATK Dragonfly A9 NB Ultra";
            d[(0x373B << 16) | 0x101A] = "ATK mouse";
            d[(0x3554 << 16) | 0xFB23] = "DELUX mouse";
            d[(0x379A << 16) | 0x3901] = "HATOR Pulsar 3 Ultra";
            d[(0x379A << 16) | 0x3904] = "HATOR Pulsar 3 PRO";
            d[(0x379A << 16) | 0x0CF0] = "HATOR Quasar 3WL";
            d[(0x260D << 16) | 0x1156] = "DAREU CM610 MAX";
            d[(0x260D << 16) | 0x1115] = "DAREU A950 PRO";
            d[(0x260D << 16) | 0x1261] = "DAREU AE6 V2";
            d[(0x3554 << 16) | 0xF5AC] = "MpandaMouse 4K";
            d[(0x3554 << 16) | 0xF53C] = "Wireless mouse";
            d[(0x3554 << 16) | 0xF514] = "AJAZZ AJ179 V2";
            d[(0x260D << 16) | 0x1114] = "Zenith Pro";
            d[(0x260D << 16) | 0x1143] = "Zenith Pro";
            d[(0x3299 << 16) | 0x00A7] = "ENDORFY LIV Plus Wireless";
            d[(0x1B1C << 16) | 0x2B2A] = "Corsair Sabre V2 Pro";
            d[(0x1B1C << 16) | 0x2B34] = "Corsair Sabre V2 Pro MG";
            d[(0x373B << 16) | 0x1272] = "ATK mouse";
            d[(0x260D << 16) | 0x1196] = "DAREU A950 Wing";
            d[(0x260D << 16) | 0x1154] = "DAREU A950 Wing";
            d[(0x046A << 16) | 0x0330] = "CHERRY XTRFY mouse";
            d[(0x3554 << 16) | 0xF50B] = "VGN mouse";
            d[(0x3554 << 16) | 0xFB3E] = "VGN Y2 Ultra";
            d[(0x3554 << 16) | 0xFB49] = "VGN mouse";
            d[(0x3554 << 16) | 0xFB4A] = "VGN UFO Pro";
            d[(0x3554 << 16) | 0xFB4B] = "VGN UFO Ultra";
            d[(0x3554 << 16) | 0xFB52] = "VGN Y2 Master";
            d[(0x3554 << 16) | 0xFB54] = "VGN Y2 Pro Max";
            d[(0x3554 << 16) | 0xFB56] = "VGN F2 Master";
            d[(0x3554 << 16) | 0xFB58] = "VGN mouse";
            d[(0x391D << 16) | 0x102D] = "VGN Dragonfly F2 MasterGT";
            d[(0x391D << 16) | 0x1039] = "VGN Dragonfly 3 MINI SE+";
            d[(0x391D << 16) | 0x1A05] = "VGN mouse";
            d[(0x391D << 16) | 0x1A1A] = "VGN Dragonfly 3 MasterGT";
            d[(0x391D << 16) | 0x1A2F] = "VGN Dragonfly Y2 V2 MasterGT";
            d[(0x391D << 16) | 0x1A30] = "VGN Dragonfly F2 Turbo";
            d[(0x391D << 16) | 0x1A31] = "VGN Dragonfly F2 Turbo+";
            d[(0x391D << 16) | 0x1A32] = "VGN Dragonfly F1 V2 SE+";
            d[(0x3662 << 16) | 0x2012] = "PWNage Symm 3";
            d[(0x3710 << 16) | 0x5504] = "Pulsar wireless mouse";
            d[(0x3738 << 16) | 0x00B0] = "ENDORFY LIV Wireless";
            d[(0x379A << 16) | 0x3308] = "HATOR Quasar 3UL";
            d[(0x3554 << 16) | 0xF520] = "Teevo Terra Pro";
            d[(0x3554 << 16) | 0xF548] = "GravaStar Mercury M1 Pro";
            d[(0x379A << 16) | 0x3608] = "Stellar wireless mouse";
            return d;
        }
        internal static bool IsKnown(ushort vid, ushort pid) { return Names.ContainsKey((vid << 16) | pid); }
        internal static string GetName(ushort vid, ushort pid)
        {
            string name;
            if (vid == 0x373B && pid == 0x10C9) return "ATK 无线鼠标";
            return Names.TryGetValue((vid << 16) | pid, out name) ? name : "CompX 无线鼠标";
        }
    }
}
