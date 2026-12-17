using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace WirelessBatteryTray.Tests
{
    internal static class DriverTests
    {
        private static int _passed;
        private static int _failed;

        private static void Check(bool condition, string name)
        {
            if (condition)
            {
                _passed++;
                Console.WriteLine("  ok   " + name);
            }
            else
            {
                _failed++;
                Console.WriteLine("  FAIL " + name);
            }
        }

        private static void Equal<T>(T expected, T actual, string name)
        {
            bool ok = object.Equals(expected, actual);
            if (!ok) Console.WriteLine("       expected=" + expected + " actual=" + actual);
            Check(ok, name);
        }

        public static int Main()
        {
            try
            {
                return Run();
            }
            catch (Exception ex)
            {
                try
                {
                    File.WriteAllText(Path.Combine(Path.GetTempPath(), "WirelessBatteryTray-drivertest-error.txt"),
                        ex.GetType().FullName + Environment.NewLine + ex.Message + Environment.NewLine + ex.StackTrace);
                }
                catch { }
                try { Console.WriteLine(ex.GetType().FullName + ": " + ex.Message); } catch { }
                return 2;
            }
        }

        private static int Run()
        {
            string testData = Path.Combine(
                Path.GetDirectoryName(typeof(DriverTests).Assembly.Location),
                "_testdata_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(testData);
            Environment.SetEnvironmentVariable("WIRELESS_BATTERY_TRAY_DATA", testData);
            try
            {
                Console.WriteLine("Razer protocol");
                TestRazer();
                Console.WriteLine("Evision protocol");
                TestEvision();
                Console.WriteLine("Logitech helpers and JSON");
                TestLogitechAndJson();
                Console.WriteLine("GameSir protocol");
                TestGameSir();
                Console.WriteLine("CompX mouse and AULA keyboard protocols");
                TestCompXAndAula();
                Console.WriteLine("Unsupported device report");
                TestUnsupportedDeviceReport();
                Console.WriteLine("Settings and cache");
                TestSettingsAndCache();
            }
            finally
            {
                try { Directory.Delete(testData, true); } catch { }
            }
            Console.WriteLine();
            Console.WriteLine("Passed: " + _passed + ", Failed: " + _failed);
            return _failed == 0 ? 0 : 1;
        }

        private static void TestRazer()
        {
            byte[] request = RazerProtocol.BuildCommand(0x1F, 0x07, 0x80, 0x02, null);
            Equal(91, request.Length, "request is 91 bytes including report id");
            Equal((byte)0x00, request[0], "feature report id is 0");
            Equal((byte)0x1F, request[2], "transaction id placed at report byte 1");
            Equal((byte)0x02, request[6], "data size placed at report byte 5");
            Equal((byte)0x07, request[7], "command class placed at report byte 6");
            Equal((byte)0x80, request[8], "command id placed at report byte 7");
            Equal((byte)0x85, request[89], "xor checksum of 02 ^ 07 ^ 80");
            Equal((byte)0x00, request[90], "final reserved byte");

            byte[] args = RazerProtocol.BuildCommand(0x22, 0x07, 0x84, 0x02, new byte[] { 0x03, 0x04 });
            Equal((byte)0x03, args[9], "argument 0 goes to report byte 8");
            Equal((byte)0x04, args[10], "argument 1 goes to report byte 9");

            // Valid successful status with the raw reading seen on a Viper V2 Pro.
            byte[] response = BuildRazerResponse(0x1F, 0x07, 0x80, 0x02, 0x02, 0x01, 0xF8);
            byte status;
            byte[] outArgs;
            Check(RazerProtocol.TryParseResponse(response, 0x1F, 0x07, 0x80, 0x02, out status, out outArgs),
                "accepts a well-formed response");
            Equal((byte)0x02, status, "status 0x02 means success");
            Equal((byte)0xF8, outArgs[1], "raw battery is in argument byte 1");
            Equal(97, RazerProtocol.PercentFromRaw(outArgs[1]), "248/255 rounds to 97%");
            Equal(100, RazerProtocol.PercentFromRaw(255), "full battery is 100%");
            Equal(0, RazerProtocol.PercentFromRaw(0), "empty battery is 0%");

            byte[] broken = (byte[])response.Clone();
            broken[89] ^= 0x01;
            Check(!RazerProtocol.TryParseResponse(broken, 0x1F, 0x07, 0x80, 0x02, out status, out outArgs),
                "rejects a response with a bad checksum");
            Check(!RazerProtocol.TryParseResponse(response, 0x3F, 0x07, 0x80, 0x02, out status, out outArgs),
                "rejects a response for another transaction id");
            Check(!RazerProtocol.TryParseResponse(response, 0x1F, 0x07, 0x84, 0x02, out status, out outArgs),
                "rejects a response for another command");
            Check(!RazerProtocol.TryParseResponse(new byte[20], 0x1F, 0x07, 0x80, 0x02, out status, out outArgs),
                "rejects a short response");

            response = BuildRazerResponse(0x1F, 0x07, 0x80, 0x02, 0x04, 0x00, 0x00);
            Check(RazerProtocol.TryParseResponse(response, 0x1F, 0x07, 0x80, 0x02, out status, out outArgs) && status == 0x04,
                "offline status 0x04 is recognized");

            Equal("Razer Viper V2 Pro", RazerProtocol.CleanName("Razer Viper V2 Pro"), "keeps a plain product name");
            Equal("Razer Viper V2 Pro", RazerProtocol.CleanName("Razer Viper V2 Pro (Wireless) Dongle"),
                "strips receiver suffixes repeatedly");
            Equal("Razer 设备", RazerProtocol.CleanName(""), "falls back for an empty product name");
            Equal(DeviceKind.Mouse, RazerProtocol.ClassifyKind("Razer Viper V2 Pro", 0x00A6), "classifies a Viper as mouse");
            Equal(DeviceKind.Keyboard, RazerProtocol.ClassifyKind("Razer BlackWidow", 0x0292), "keyboard PID is classified as keyboard");
            Equal(DeviceKind.Headset, RazerProtocol.ClassifyKind("Razer BlackShark V2 Pro", 0x0555), "classifies a headset name");
            Check(RazerProtocol.IsKnownReceiver(0x00A6), "00A6 is a known receiver PID");
            Check(!RazerProtocol.IsKnownReceiver(0x00A5), "00A5 (cable) is not a receiver PID");
            Equal((byte)0x1F, RazerProtocol.KeyboardTransactionId(0x0292), "keyboard transaction id map");
        }

        private static byte[] BuildRazerResponse(byte tid, byte cls, byte id, byte size, byte status,
            byte arg0, byte arg1)
        {
            byte[] report = new byte[91];
            report[0] = 0x00;
            report[1] = status;
            report[2] = tid;
            report[6] = size;
            report[7] = cls;
            report[8] = id;
            report[9] = arg0;
            report[10] = arg1;
            byte crc = 0;
            for (int i = 3; i <= 88; i++) crc ^= report[i];
            report[89] = crc;
            return report;
        }

        private static void TestEvision()
        {
            EvisionModelInfo model = EvisionProtocol.ResolveModel("VXE V87 2.4G Dongle");
            Check(model != null, "recognizes the VXE V87 receiver name");
            if (model != null)
            {
                Equal("VXE V87", model.Name, "strips the 2.4G Dongle suffix");
                Check(model.UseVgnVariant, "VXE V87 uses the VGN request byte");
                Equal("evision:vxe-v87", EvisionProtocol.KeyFor(model), "stable key for the VXE V87");
                Equal("evision:vxe-v87", EvisionProtocol.KeyFor(EvisionProtocol.ResolveModel("vxe v87")),
                    "cable and receiver names map to the same key");
            }
            Check(EvisionProtocol.ResolveModel("Some Unrelated Dongle") == null, "unknown product names are ignored");
            Check(EvisionProtocol.ResolveModel("ATK V75X 2.4G Dongle") != null, "recognizes another supported Evision model");

            byte[] request = EvisionProtocol.BuildRequest(0x0102, true, 64);
            Equal(64, request.Length, "VGN request length matches the 64-byte reports");
            Equal((byte)0x04, request[0], "report id 04");
            Equal((byte)0x02, request[1], "sequence low byte");
            Equal((byte)0x01, request[2], "sequence high byte");
            Equal((byte)0x1A, request[3], "battery command 1A");
            Equal((byte)0x06, request[4], "VGN variant byte");
            Equal((byte)0x00, request[5], "trailing bytes stay zero");
            request = EvisionProtocol.BuildRequest(7, false, 32);
            Equal((byte)0x00, request[4], "non-VGN variant byte");

            int percent;
            bool charging;
            Check(EvisionProtocol.TryParseReply(
                new byte[] { 0x04, 0x05, 0x00, 0x1A, 0x06, 0, 0, 0, 93, 0 }, 5, out percent, out charging),
                "parse a valid 93% reply");
            Equal(93, percent, "reply percent is byte 8");
            Check(!charging, "status 0 is on battery");
            Check(EvisionProtocol.TryParseReply(
                new byte[] { 0x04, 0x05, 0x00, 0x1A, 0x06, 0, 0, 0, 93, 2 }, 5, out percent, out charging) && charging,
                "status 1 or 2 means charging");
            Check(!EvisionProtocol.TryParseReply(
                new byte[] { 0x04, 0x05, 0x00, 0x1A, 0x06, 0, 0, 0, 0, 0 }, 5, out percent, out charging),
                "rejects the request echo before a slow answer");
            Check(!EvisionProtocol.TryParseReply(
                new byte[] { 0x04, 0x05, 0x00, 0x1A, 0x06, 0, 0, 0, 101, 0 }, 5, out percent, out charging),
                "rejects a level above 100");
            Check(!EvisionProtocol.TryParseReply(
                new byte[] { 0x04, 0x05, 0x00, 0x1A, 0x06, 0, 0, 0, 93, 3 }, 5, out percent, out charging),
                "rejects an unknown charging state");
            Check(!EvisionProtocol.TryParseReply(
                new byte[] { 0x04, 0x06, 0x00, 0x1A, 0x06, 0, 0, 0, 93, 0 }, 5, out percent, out charging),
                "rejects a reply with another sequence");
            Check(!EvisionProtocol.TryParseReply(
                new byte[] { 0x04, 0x05, 0x00, 0xFF, 0x06, 0, 0, 0, 93, 0 }, 5, out percent, out charging),
                "error status FF is not a battery reply");
            Check(!EvisionProtocol.TryParseReply(
                new byte[] { 0x04, 0x05, 0x00, 0x1A, 0x06, 1, 0, 0, 93, 0 }, 5, out percent, out charging),
                "rejects a non-zero reserved byte");
        }

        private static void TestSettingsAndCache()
        {
            AppSettings settings = new AppSettings();
            settings.ShowTrayNumber = false;
            settings.RefreshSeconds = 120;
            settings.Save();
            AppSettings loaded = AppSettings.Load();
            Check(!loaded.ShowTrayNumber, "ShowTrayNumber round-trips");
            Equal(120, loaded.RefreshSeconds, "RefreshSeconds round-trips");

            List<BatteryDevice> devices = new List<BatteryDevice>();
            devices.Add(new BatteryDevice
            {
                Key = "razer:00A6", Name = "Razer Viper V2 Pro", Kind = DeviceKind.Mouse,
                Transport = "2.4G 接收器", Percent = 97, Online = true, Charging = true,
                StatusLine = "充电中", UpdatedUtcTicks = 123456789
            });
            devices.Add(new BatteryDevice
            {
                Key = "evision:vxe-v87", Name = "VXE V87", Kind = DeviceKind.Keyboard,
                Transport = "2.4G 接收器", Percent = null, Online = false,
                StatusLine = "等待设备唤醒"
            });
            AppSettings.SaveCache(devices);
            List<BatteryDevice> restored = AppSettings.LoadCache();
            Equal(2, restored.Count, "cache restores both devices");
            Equal(97, restored[0].Percent.Value, "cache keeps the last reading");
            Check(!restored[0].Online, "loaded cache is never marked online");
            Check(restored[0].Stale, "loaded reading with a percent is stale");
            Check(!restored[0].Charging, "loaded cache does not claim live charging");
            Equal("上次读数", restored[0].StatusLine, "cached reading is labelled as last value");
            Check(restored[1].Percent == null && !restored[1].Stale, "waiting device keeps its no-value state");
            Equal("等待刷新", restored[1].StatusLine, "waiting state is relabelled for a fresh scan");
        }

        private static void TestLogitechAndJson()
        {
            Equal(100, LogitechProtocol.LiIonPercent(4200), "Li-ion voltage above curve is 100%");
            Equal(90, LogitechProtocol.LiIonPercent(4067), "Li-ion curve point 4067 mV -> 90%");
            Equal(67, LogitechProtocol.LiIonPercent(3900), "Li-ion voltage is interpolated");
            Equal(0, LogitechProtocol.LiIonPercent(3000), "Li-ion voltage below curve is 0%");

            Equal(DeviceKind.Keyboard, LogitechProtocol.KindFromType(0x00), "HID++ type 0 is keyboard");
            Equal(DeviceKind.Mouse, LogitechProtocol.KindFromType(0x03), "HID++ type 3 is mouse");
            Equal(DeviceKind.Headset, LogitechProtocol.KindFromType(0x08), "HID++ type 8 is headset");
            Equal(DeviceKind.Gamepad, LogitechProtocol.KindFromType(0x0B), "HID++ type 0x0B is gamepad");
            Equal(DeviceKind.Other, LogitechProtocol.KindFromType(0xFE), "unknown HID++ type is Other");
            Equal(DeviceKind.Mouse, LogitechProtocol.GuessKind("G502 Gaming Mouse"), "kind guessed from mouse name");
            Equal(DeviceKind.Keyboard, LogitechProtocol.GuessKind("MX Keys Keyboard"), "kind guessed from keyboard name");

            Dictionary<string, object> obj = Json.Parse(
                "{\"s\":\"a\\\"b\\\\c\\n中\",\"b\":true,\"n\":-12,\"d\":1.5}") as Dictionary<string, object>;
            Check(obj != null, "mini JSON parses an object");
            if (obj != null)
            {
                Equal("a\"b\\c\n中", Json.Str(obj, "s", ""), "mini JSON unescapes quotes, slashes and Chinese");
                Check(Json.Bool(obj, "b", false), "mini JSON reads a boolean");
                Equal(-12L, Json.Long(obj, "n", 0), "mini JSON reads an integer");
            }
            Equal("\"x\\\"y\\\\z\\n\"", Json.Quote("x\"y\\z\n"),
                "mini JSON quote escapes quotes, backslashes and newlines");
            Check(Json.Quote("中文\"x").StartsWith("\"") && Json.Quote("中文\"x").EndsWith("\""),
                "mini JSON keeps non-ASCII characters readable");
            Check(Json.Parse(Json.Quote("a\"b\\c\n中")) as string == "a\"b\\c\n中", "quote/parse round-trips");
        }

        private static void TestGameSir()
        {
            Check(GameSirProtocol.IsStatusPad(0x1098), "1098 is a GameSir status-pad PID");
            Check(!GameSirProtocol.IsStatusPad(0x1234), "unrelated PID is not a status pad");
            byte[] report = new byte[65];
            report[0] = 0x00;
            report[1] = 0x01;
            report[3] = 0x7C; report[4] = 0xF3; report[5] = 0xE7; report[6] = 0x66; report[7] = 0x01;
            report[19] = 0x34; // 52%, as returned by the connected Nova 2
            int percent;
            bool charging;
            Check(GameSirProtocol.TryParseStatusReply(report, out percent, out charging), "parses a GameSir 1098 status reply");
            Equal(52, percent, "GameSir status level is byte 19 of the full report");
            Check(!charging, "0x34 is a normal battery level");
            report[19] = 0xFF;
            Check(GameSirProtocol.TryParseStatusReply(report, out percent, out charging), "0xFF is a charging status");
            Equal(-1, percent, "charging reply has no level");
            Check(charging, "0xFF sets the charging flag");
            report[19] = 0x34;
            for (int i = 3; i <= 7; i++) report[i] = 0;
            Check(!GameSirProtocol.TryParseStatusReply(report, out percent, out charging), "all-zero address is rejected");
            report[3] = 0x7C;
            report[1] = 0x02;
            Check(!GameSirProtocol.TryParseStatusReply(report, out percent, out charging), "wrong reply header is rejected");
        }

        private static HidCollectionInfo FakeHid(ushort vid, ushort pid, string product, string manufacturer,
            string instance, ushort usagePage, ushort usage, ushort inLen, ushort outLen, ushort featureLen)
        {
            HidCollectionInfo c = new HidCollectionInfo();
            c.VendorId = vid; c.ProductId = pid; c.Product = product; c.Manufacturer = manufacturer;
            c.InstanceId = instance; c.UsagePage = usagePage; c.Usage = usage;
            c.InputLength = inLen; c.OutputLength = outLen; c.FeatureLength = featureLen;
            return c;
        }

        private static void TestCompXAndAula()
        {
            byte[] request = CompXProtocol.BuildRequest(CompXProtocol.CmdPower, 0);
            Equal(17, request.Length, "CompX request is 17 bytes");
            Equal((byte)0x08, request[0], "CompX report id 08");
            Equal((byte)0x04, request[1], "CompX power command 04");
            Equal((byte)0x49, request[16], "CompX checksum: 0x55 - 08 - 04");
            Check(CompXProducts.IsKnown(0x373B, 0x10C9), "NK mouse NANO PID 10C9 is in the CompX table");
            Check(!CompXProducts.IsKnown(0x3554, 0xFA09), "AULA 3554:FA09 is not treated as a CompX mouse");
            Equal("ATK 无线鼠标", CompXProducts.GetName(0x373B, 0x10C9), "10C9 has a readable display name");
            byte[] reply = new byte[17];
            reply[0] = 0x08; reply[1] = 0x03; reply[6] = 0x01; reply[16] = CompXProtocol.Checksum(reply);
            bool linked;
            Check(CompXProtocol.TryParseStatus(reply, out linked) && linked, "CompX status says mouse linked");
            reply[6] = 0x02;
            Check(!CompXProtocol.TryParseStatus(reply, out linked), "CompX status byte > 1 is rejected");
            reply = new byte[17];
            reply[0] = 0x08; reply[1] = 0x04; reply[6] = 77; reply[7] = 1; reply[8] = 0x0F; reply[9] = 0xA0;
            reply[16] = CompXProtocol.Checksum(reply);
            int percent; bool charging;
            Check(CompXProtocol.TryParsePower(reply, out percent, out charging), "CompX power reply parses");
            Equal(77, percent, "CompX power level is byte 6");
            Check(charging, "CompX byte 7 == 1 means charging");
            reply[16] ^= 1;
            Check(!CompXProtocol.TryParsePower(reply, out percent, out charging), "CompX bad checksum is rejected");

            byte[] aReq = AulaProtocol.BuildRequest(0);
            Equal(20, aReq.Length, "AULA request is 20 bytes");
            Equal((byte)0x13, aReq[0], "AULA report id 13");
            Equal((byte)0x4A, aReq[1], "AULA battery command 4A");
            Check(aReq[19] == AulaProtocol.Sum(aReq), "AULA request checksum is the low byte of the sum");
            Check(AulaProtocol.IsKnownReceiver(0x3554, 0xFA09), "3554:FA09 is a known AULA/MCHOSE receiver");
            byte[] aReply = new byte[20];
            aReply[0] = 0x13; aReply[1] = 0x4A; aReply[5] = 63; aReply[6] = 0x10;
            aReply[19] = AulaProtocol.Sum(aReply);
            bool aCharging;
            Check(AulaProtocol.TryDecode(aReply, out percent, out aCharging), "AULA battery reply parses");
            Equal(63, percent, "AULA level is byte 5");
            Check(aCharging, "AULA byte 6 high nibble 1 means charging");
            aReply[19] ^= 1;
            Check(!AulaProtocol.TryDecode(aReply, out percent, out aCharging), "AULA bad checksum is rejected");
            aReply[19] = AulaProtocol.Sum(aReply);
            aReply[5] = 0; aReply[6] = 0;
            aReply[19] = AulaProtocol.Sum(aReply);
            Check(!AulaProtocol.TryDecode(aReply, out percent, out aCharging), "AULA zero-payload echo is rejected");
            aReply[1] = 0xCA; aReply[2] = 1; aReply[3] = 0; aReply[5] = 80; aReply[6] = 0x01; aReply[19] = 0;
            Check(AulaProtocol.TryDecode(aReply, out percent, out aCharging) && percent == 80 && !aCharging,
                "AULA MCHOSE zero-checksum frame is accepted");
        }

        private static void TestUnsupportedDeviceReport()
        {
            List<HidCollectionInfo> collections = new List<HidCollectionInfo>();
            collections.Add(FakeHid(0x1234, 0x5678, "Super 2.4G Receiver", "Demo",
                "HID\\VID_1234&PID_5678&MI_01\\x", 0xFF02, 0x0001, 64, 64, 0));
            collections.Add(FakeHid(0x1234, 0x5678, "Super 2.4G Receiver", "Demo",
                "HID\\VID_1234&PID_5678&MI_01&COL02\\x", 0x0001, 0x0002, 8, 0, 0));
            collections.Add(FakeHid(0x7999, 0x0002, "XBOX 360 For Windows", "2.4G",
                "HID\\VID_7999&PID_0002&MI_02\\x", 0xFF7A, 0x0001, 65, 65, 0));
            // Known drivers are not reported as uncovered.
            collections.Add(FakeHid(0x046D, 0xC52B, "Logitech USB Receiver", "Logitech",
                "HID\\VID_046D&PID_C52B&MI_02\\x", 0xFF00, 0x0001, 7, 7, 0));
            collections.Add(FakeHid(0x3537, 0x1098, "XBOX 360 For Windows", "2.4G",
                "HID\\VID_3537&PID_1098&MI_02\\x", 0xFF7A, 0x0001, 65, 65, 0));
            // Both receiver families from the user's report are now handled by real drivers.
            collections.Add(FakeHid(0x3554, 0xFA09, "2.4G Wireless Receiver", "CX",
                "HID\\VID_3554&PID_FA09&MI_01&COL01\\x", 0xFF02, 0x0002, 20, 20, 0));
            collections.Add(FakeHid(0x373B, 0x10C9, "NK mouse NANO dongle", "Compx",
                "HID\\VID_373B&PID_10C9&MI_01&COL05\\x", 0xFF02, 0x0002, 17, 17, 0));
            // DJP virtual multitouch hardware (from the report) is not a 2.4G device.
            collections.Add(FakeHid(0x001F, 0xBA1C, "Virtual Multitouch Device", "DJP Inc.",
                "HID\\VMULTIA&COL02\\x", 0xFF00, 0x0001, 65, 65, 0));
            // Built-in HIDI2C touchpads are skipped even though they expose vendor collections.
            collections.Add(FakeHid(0x093A, 0x2008, "HIDI2C Device", "Microsoft",
                "HID\\ASUP1205&COL04\\x", 0xFF00, 0x0001, 0, 0, 257));
            // A plain HID mouse without wireless markers or vendor pages is not a receiver candidate.
            collections.Add(FakeHid(0x9999, 0x0001, "Optical Mouse", "Generic",
                "HID\\VID_9999&PID_0001\\x", 0x0001, 0x0002, 9, 0, 0));

            List<UnsupportedDeviceInfo> candidates = UnsupportedDeviceTracker.FindCandidates(collections);
            Equal(2, candidates.Count, "two uncovered receiver families are found");
            Equal("1234:5678", candidates[0].Key, "generic receiver VID:PID is captured");
            Equal("7999:0002", candidates[1].Key, "vendor-page receiver is captured by PID");
            Equal(2, candidates[0].Collections.Count, "all collections of the uncovered family are kept");
            string text = UnsupportedDeviceTracker.BuildTextReport(candidates);
            Check(text.Contains("0x1234:5678") && text.Contains("Super 2.4G Receiver"),
                "text report contains device id and product name");
            Check(text.Contains("UsagePage=0xFF02 Usage=0x0001 Input=64 Output=64"),
                "text report contains HID collection report lengths");
            Check(text.Contains("InstanceId=HID\\VID_1234&PID_5678&MI_01\\x"),
                "text report contains the device instance for protocol work");
            string json = UnsupportedDeviceTracker.BuildJsonReport(candidates);
            Dictionary<string, object> root =
                Json.Parse(json) as Dictionary<string, object>;
            Check(root != null && Json.Int(root, "schema", 0) == 1, "diagnostic JSON is valid and versioned");
            if (root != null)
            {
                List<object> list = root["candidates"] as List<object>;
                Check(list != null && list.Count == 2, "diagnostic JSON contains both candidates");
            }
            Check(json.Contains("\"usagePage\":\"0xFF02\"") && json.Contains("\"featureLength\":0"),
                "diagnostic JSON contains hex usage page and report lengths");
            Equal(2, UnsupportedDeviceTracker.Update(collections), "Update reports the number of uncovered devices");
            Check(File.Exists(UnsupportedDeviceTracker.TextReportPath), "text diagnostic report is written");
            Check(File.Exists(UnsupportedDeviceTracker.JsonReportPath), "JSON diagnostic report is written");
            Check(File.ReadAllText(UnsupportedDeviceTracker.TextReportPath).Contains("0x7999:0002"),
                "written text report covers the vendor-page receiver");
        }
    }
}
