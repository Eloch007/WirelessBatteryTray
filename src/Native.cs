using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;

namespace WirelessBatteryTray
{
    internal sealed class HidCollectionInfo
    {
        public string Path { get; set; }
        public string InstanceId { get; set; }
        public string Product { get; set; }
        public string Manufacturer { get; set; }
        public ushort VendorId { get; set; }
        public ushort ProductId { get; set; }
        public ushort VersionNumber { get; set; }
        public ushort UsagePage { get; set; }
        public ushort Usage { get; set; }
        public ushort InputLength { get; set; }
        public ushort OutputLength { get; set; }
        public ushort FeatureLength { get; set; }
    }

    /// <summary>
    /// Thin, self-contained HID access. Everything here is local: SetupAPI enumerates the
    /// top-level collections, then HidD / ReadFile / WriteFile handle each collection.
    /// </summary>
    internal static class HidNative
    {
        internal const uint DIGCF_PRESENT = 0x00000002;
        internal const uint DIGCF_DEVICEINTERFACE = 0x00000010;
        internal const uint FILE_SHARE_READ = 0x00000001;
        internal const uint FILE_SHARE_WRITE = 0x00000002;
        internal const uint OPEN_EXISTING = 3;
        internal const uint GENERIC_READ = 0x80000000;
        internal const uint GENERIC_WRITE = 0x40000000;
        internal const uint FILE_FLAG_OVERLAPPED = 0x40000000;
        internal const int ERROR_NO_MORE_ITEMS = 259;
        internal const int ERROR_IO_PENDING = 997;
        internal const uint WAIT_OBJECT_0 = 0;
        internal const uint WAIT_TIMEOUT = 258;

        [StructLayout(LayoutKind.Sequential)]
        internal struct SP_DEVICE_INTERFACE_DATA
        {
            public uint cbSize;
            public Guid InterfaceClassGuid;
            public uint Flags;
            public IntPtr Reserved;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct SP_DEVINFO_DATA
        {
            public uint cbSize;
            public Guid ClassGuid;
            public uint DevInst;
            public IntPtr Reserved;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct HIDD_ATTRIBUTES
        {
            public uint Size;
            public ushort VendorID;
            public ushort ProductID;
            public ushort VersionNumber;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct HIDP_CAPS
        {
            public ushort Usage;
            public ushort UsagePage;
            public ushort InputReportByteLength;
            public ushort OutputReportByteLength;
            public ushort FeatureReportByteLength;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 17)]
            public ushort[] Reserved;
            public ushort NumberLinkCollectionNodes;
            public ushort NumberInputButtonCaps;
            public ushort NumberInputValueCaps;
            public ushort NumberInputDataIndices;
            public ushort NumberOutputButtonCaps;
            public ushort NumberOutputValueCaps;
            public ushort NumberOutputDataIndices;
            public ushort NumberFeatureButtonCaps;
            public ushort NumberFeatureValueCaps;
            public ushort NumberFeatureDataIndices;
        }

        [DllImport("hid.dll")]
        internal static extern void HidD_GetHidGuid(out Guid hidGuid);
        [DllImport("hid.dll", SetLastError = true)]
        internal static extern bool HidD_GetAttributes(IntPtr device, out HIDD_ATTRIBUTES attributes);
        [DllImport("hid.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        internal static extern bool HidD_GetProductString(IntPtr device, StringBuilder buffer, uint bufferLength);
        [DllImport("hid.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        internal static extern bool HidD_GetManufacturerString(IntPtr device, StringBuilder buffer, uint bufferLength);
        [DllImport("hid.dll", SetLastError = true)]
        internal static extern bool HidD_GetPreparsedData(IntPtr device, out IntPtr preparsedData);
        [DllImport("hid.dll", SetLastError = true)]
        internal static extern bool HidD_FreePreparsedData(IntPtr preparsedData);
        [DllImport("hid.dll", SetLastError = true)]
        internal static extern bool HidD_FlushQueue(IntPtr device);
        [DllImport("hid.dll", SetLastError = true)]
        internal static extern bool HidD_GetFeature(IntPtr device, byte[] buffer, int length);
        [DllImport("hid.dll", SetLastError = true)]
        internal static extern bool HidD_SetFeature(IntPtr device, byte[] buffer, int length);
        [DllImport("hid.dll")]
        internal static extern int HidP_GetCaps(IntPtr preparsedData, ref HIDP_CAPS caps);

        [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        internal static extern IntPtr SetupDiGetClassDevs(ref Guid classGuid, IntPtr enumerator, IntPtr hwndParent, uint flags);
        [DllImport("setupapi.dll", SetLastError = true)]
        internal static extern bool SetupDiEnumDeviceInterfaces(
            IntPtr deviceInfoSet, IntPtr deviceInfoData, ref Guid interfaceClassGuid,
            uint memberIndex, ref SP_DEVICE_INTERFACE_DATA deviceInterfaceData);
        [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        internal static extern bool SetupDiGetDeviceInterfaceDetail(
            IntPtr deviceInfoSet, ref SP_DEVICE_INTERFACE_DATA deviceInterfaceData,
            IntPtr deviceInterfaceDetailData, uint deviceInterfaceDetailDataSize,
            out uint requiredSize, ref SP_DEVINFO_DATA deviceInfoData);
        [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        internal static extern bool SetupDiGetDeviceInstanceId(
            IntPtr deviceInfoSet, ref SP_DEVINFO_DATA deviceInfoData,
            StringBuilder deviceInstanceId, uint deviceInstanceIdSize, out uint requiredSize);
        [DllImport("setupapi.dll")]
        internal static extern bool SetupDiDestroyDeviceInfoList(IntPtr deviceInfoSet);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        internal static extern IntPtr CreateFile(
            string fileName, uint desiredAccess, uint shareMode, IntPtr securityAttributes,
            uint creationDisposition, uint flagsAndAttributes, IntPtr templateFile);
        [DllImport("kernel32.dll", SetLastError = true)]
        internal static extern bool CloseHandle(IntPtr handle);
        [DllImport("kernel32.dll", SetLastError = true)]
        internal static extern bool ReadFile(
            IntPtr file, byte[] buffer, uint numberOfBytesToRead, out uint numberOfBytesRead, IntPtr overlapped);
        [DllImport("kernel32.dll", SetLastError = true)]
        internal static extern bool WriteFile(
            IntPtr file, byte[] buffer, uint numberOfBytesToWrite, out uint numberOfBytesWritten, IntPtr overlapped);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        internal static extern IntPtr CreateEvent(IntPtr eventAttributes, bool manualReset, bool initialState, string name);
        [DllImport("kernel32.dll", SetLastError = true)]
        internal static extern uint WaitForSingleObject(IntPtr handle, uint milliseconds);
        [DllImport("kernel32.dll", SetLastError = true)]
        internal static extern bool GetOverlappedResult(
            IntPtr file, IntPtr overlapped, out uint numberOfBytesTransferred, bool wait);
        [DllImport("kernel32.dll", SetLastError = true)]
        internal static extern bool CancelIoEx(IntPtr file, IntPtr overlapped);

        internal static bool IsInvalidHandle(IntPtr handle)
        {
            return handle == IntPtr.Zero || handle == new IntPtr(-1);
        }

        internal static IntPtr OpenInformationHandle(string path)
        {
            // Zero desired access is deliberate: Windows lets us read the descriptor and
            // strings of keyboards and mice that it will not let a normal application read.
            IntPtr handle = CreateFile(path, 0, FILE_SHARE_READ | FILE_SHARE_WRITE,
                IntPtr.Zero, OPEN_EXISTING, FILE_FLAG_OVERLAPPED, IntPtr.Zero);
            if (!IsInvalidHandle(handle)) return handle;
            handle = CreateFile(path, 0, FILE_SHARE_READ | FILE_SHARE_WRITE,
                IntPtr.Zero, OPEN_EXISTING, 0, IntPtr.Zero);
            return handle;
        }

        internal static List<HidCollectionInfo> Enumerate()
        {
            List<HidCollectionInfo> result = new List<HidCollectionInfo>();
            Guid hidGuid;
            HidD_GetHidGuid(out hidGuid);
            IntPtr set = SetupDiGetClassDevs(ref hidGuid, IntPtr.Zero, IntPtr.Zero,
                DIGCF_PRESENT | DIGCF_DEVICEINTERFACE);
            if (IsInvalidHandle(set))
            {
                throw new Win32Exception(Marshal.GetLastWin32Error(), "无法枚举 HID 设备。");
            }

            try
            {
                uint index = 0;
                while (true)
                {
                    SP_DEVICE_INTERFACE_DATA iface = new SP_DEVICE_INTERFACE_DATA();
                    iface.cbSize = (uint)Marshal.SizeOf(typeof(SP_DEVICE_INTERFACE_DATA));
                    if (!SetupDiEnumDeviceInterfaces(set, IntPtr.Zero, ref hidGuid, index, ref iface))
                    {
                        int err = Marshal.GetLastWin32Error();
                        if (err != ERROR_NO_MORE_ITEMS)
                        {
                            Logger.Error("枚举 HID 接口时 SetupAPI 返回错误 " + err + "。", null);
                        }
                        break;
                    }
                    index++;

                    uint required;
                    SP_DEVINFO_DATA dummy = new SP_DEVINFO_DATA();
                    dummy.cbSize = (uint)Marshal.SizeOf(typeof(SP_DEVINFO_DATA));
                    SetupDiGetDeviceInterfaceDetail(set, ref iface, IntPtr.Zero, 0, out required, ref dummy);
                    if (required == 0 || required > 65536) continue;

                    IntPtr detail = Marshal.AllocHGlobal((int)required);
                    try
                    {
                        // SP_DEVICE_INTERFACE_DETAIL_DATA::cbSize is 8 on x64 and 6 on x86.
                        Marshal.WriteInt32(detail, IntPtr.Size == 8 ? 8 : 6);
                        SP_DEVINFO_DATA devInfo = new SP_DEVINFO_DATA();
                        devInfo.cbSize = (uint)Marshal.SizeOf(typeof(SP_DEVINFO_DATA));
                        if (!SetupDiGetDeviceInterfaceDetail(set, ref iface, detail, required, out required, ref devInfo))
                        {
                            continue;
                        }
                        string path = Marshal.PtrToStringUni(IntPtr.Add(detail, 4));
                        if (string.IsNullOrEmpty(path)) continue;

                        string instanceId = "";
                        StringBuilder idBuffer = new StringBuilder(512);
                        uint idRequired;
                        if (SetupDiGetDeviceInstanceId(set, ref devInfo, idBuffer, (uint)idBuffer.Capacity, out idRequired))
                        {
                            instanceId = idBuffer.ToString();
                        }

                        HidCollectionInfo info = ReadCollection(path, instanceId);
                        if (info != null) result.Add(info);
                    }
                    finally
                    {
                        Marshal.FreeHGlobal(detail);
                    }
                }
            }
            finally
            {
                SetupDiDestroyDeviceInfoList(set);
            }
            return result;
        }

        private static HidCollectionInfo ReadCollection(string path, string instanceId)
        {
            IntPtr handle = OpenInformationHandle(path);
            if (IsInvalidHandle(handle)) return null;
            try
            {
                HIDD_ATTRIBUTES attributes = new HIDD_ATTRIBUTES();
                attributes.Size = (uint)Marshal.SizeOf(typeof(HIDD_ATTRIBUTES));
                if (!HidD_GetAttributes(handle, out attributes)) return null;

                IntPtr preparsed;
                if (!HidD_GetPreparsedData(handle, out preparsed)) return null;
                HIDP_CAPS caps = new HIDP_CAPS();
                caps.Reserved = new ushort[17];
                int status = HidP_GetCaps(preparsed, ref caps);
                HidD_FreePreparsedData(preparsed);
                if (status != 0x00110000) return null; // HIDP_STATUS_SUCCESS

                HidCollectionInfo info = new HidCollectionInfo();
                info.Path = path;
                info.InstanceId = instanceId ?? "";
                info.VendorId = attributes.VendorID;
                info.ProductId = attributes.ProductID;
                info.VersionNumber = attributes.VersionNumber;
                info.UsagePage = caps.UsagePage;
                info.Usage = caps.Usage;
                info.InputLength = caps.InputReportByteLength;
                info.OutputLength = caps.OutputReportByteLength;
                info.FeatureLength = caps.FeatureReportByteLength;

                StringBuilder text = new StringBuilder(256);
                if (HidD_GetProductString(handle, text, (uint)(text.Capacity * 2)))
                {
                    info.Product = text.ToString().Trim();
                }
                text.Length = 0;
                if (HidD_GetManufacturerString(handle, text, (uint)(text.Capacity * 2)))
                {
                    info.Manufacturer = text.ToString().Trim();
                }
                return info;
            }
            catch
            {
                return null;
            }
            finally
            {
                CloseHandle(handle);
            }
        }
    }

    /// <summary>A synchronous handle used for HID feature reports (Razer speaks this way).</summary>
    internal sealed class FeatureHidDevice : IDisposable
    {
        private IntPtr _handle;

        private FeatureHidDevice(IntPtr handle)
        {
            _handle = handle;
        }

        public static FeatureHidDevice Open(string path)
        {
            // Zero access works for feature reports even on a mouse collection Windows
            // keeps to itself. If a collection refuses that, fall back to regular access.
            IntPtr handle = HidNative.CreateFile(path, 0,
                HidNative.FILE_SHARE_READ | HidNative.FILE_SHARE_WRITE, IntPtr.Zero,
                HidNative.OPEN_EXISTING, HidNative.FILE_FLAG_OVERLAPPED, IntPtr.Zero);
            if (HidNative.IsInvalidHandle(handle))
            {
                handle = HidNative.CreateFile(path, 0,
                    HidNative.FILE_SHARE_READ | HidNative.FILE_SHARE_WRITE, IntPtr.Zero,
                    HidNative.OPEN_EXISTING, 0, IntPtr.Zero);
            }
            if (HidNative.IsInvalidHandle(handle))
            {
                handle = HidNative.CreateFile(path,
                    HidNative.GENERIC_READ | HidNative.GENERIC_WRITE,
                    HidNative.FILE_SHARE_READ | HidNative.FILE_SHARE_WRITE, IntPtr.Zero,
                    HidNative.OPEN_EXISTING, HidNative.FILE_FLAG_OVERLAPPED, IntPtr.Zero);
            }
            if (HidNative.IsInvalidHandle(handle)) return null;
            return new FeatureHidDevice(handle);
        }

        public bool GetFeature(byte[] buffer)
        {
            return HidNative.HidD_GetFeature(_handle, buffer, buffer.Length);
        }

        public bool SetFeature(byte[] buffer)
        {
            return HidNative.HidD_SetFeature(_handle, buffer, buffer.Length);
        }

        public void Dispose()
        {
            if (_handle != IntPtr.Zero)
            {
                HidNative.CloseHandle(_handle);
                _handle = IntPtr.Zero;
            }
        }
    }

    /// <summary>A HID handle using overlapped I/O so interrupt-report reads can time out cleanly.</summary>
    internal sealed class OverlappedHidDevice : IDisposable
    {
        private const int OVERLAPPED_BUFFER_SIZE = 32;
        private readonly IntPtr _handle;

        private OverlappedHidDevice(IntPtr handle)
        {
            _handle = handle;
        }

        public static OverlappedHidDevice Open(string path)
        {
            IntPtr handle = HidNative.CreateFile(path,
                HidNative.GENERIC_READ | HidNative.GENERIC_WRITE,
                HidNative.FILE_SHARE_READ | HidNative.FILE_SHARE_WRITE, IntPtr.Zero,
                HidNative.OPEN_EXISTING, HidNative.FILE_FLAG_OVERLAPPED, IntPtr.Zero);
            if (HidNative.IsInvalidHandle(handle)) return null;
            return new OverlappedHidDevice(handle);
        }

        public void FlushInput()
        {
            try { HidNative.HidD_FlushQueue(_handle); } catch { }
        }

        public bool WriteReport(byte[] buffer, int timeoutMs)
        {
            bool timedOut;
            Transfer(true, buffer, null, timeoutMs, out timedOut);
            return !timedOut;
        }

        /// <summary>Returns report bytes, or null when no report arrived before the timeout.</summary>
        public byte[] ReadReport(int bufferLength, int timeoutMs)
        {
            byte[] destination = new byte[bufferLength];
            bool timedOut;
            return Transfer(false, destination, destination, timeoutMs, out timedOut);
        }

        private byte[] Transfer(bool write, byte[] source, byte[] readDestination, int timeoutMs, out bool timedOut)
        {
            timedOut = false;
            IntPtr ev = HidNative.CreateEvent(IntPtr.Zero, true, false, null);
            if (ev == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error(), "创建 HID 等待事件失败。");
            IntPtr ov = Marshal.AllocHGlobal(OVERLAPPED_BUFFER_SIZE);
            try
            {
                for (int i = 0; i < OVERLAPPED_BUFFER_SIZE; i++) Marshal.WriteByte(ov, i, 0);
                // OVERLAPPED::hEvent is at offset 24 on x64 and 16 on x86.
                Marshal.WriteIntPtr(ov, IntPtr.Size == 8 ? 24 : 16, ev);
                uint transferredNow;
                bool started = write
                    ? HidNative.WriteFile(_handle, source, (uint)source.Length, out transferredNow, ov)
                    : HidNative.ReadFile(_handle, readDestination, (uint)readDestination.Length, out transferredNow, ov);
                if (!started)
                {
                    int err = Marshal.GetLastWin32Error();
                    if (err != HidNative.ERROR_IO_PENDING)
                        throw new Win32Exception(err, "HID I/O 无法开始。");
                    uint wait = HidNative.WaitForSingleObject(ev, (uint)Math.Max(1, timeoutMs));
                    if (wait == HidNative.WAIT_TIMEOUT)
                    {
                        try { HidNative.CancelIoEx(_handle, ov); } catch { }
                        uint aborted;
                        try { HidNative.GetOverlappedResult(_handle, ov, out aborted, true); } catch { }
                        timedOut = true;
                        return null;
                    }
                    if (wait != HidNative.WAIT_OBJECT_0)
                        throw new Win32Exception(Marshal.GetLastWin32Error(), "等待 HID I/O 失败。");
                }

                uint transferred;
                if (!HidNative.GetOverlappedResult(_handle, ov, out transferred, true))
                    throw new Win32Exception(Marshal.GetLastWin32Error(), "读取 HID I/O 结果失败。");
                if (write) return new byte[0];
                if (transferred == 0) return new byte[0];
                byte[] result = new byte[transferred];
                Array.Copy(readDestination, result, (int)transferred);
                return result;
            }
            finally
            {
                Marshal.FreeHGlobal(ov);
                HidNative.CloseHandle(ev);
            }
        }

        public void Dispose()
        {
            if (_handle != IntPtr.Zero) HidNative.CloseHandle(_handle);
        }
    }
}
