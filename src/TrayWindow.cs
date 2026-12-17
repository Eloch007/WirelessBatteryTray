using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace WirelessBatteryTray
{
    /// <summary>
    /// The whole UI in one lightweight Win32 window: notification-area icon, native popup menu,
    /// custom-drawn battery panel, timers and the background scan coordinator. No WinForms.
    /// </summary>
    internal sealed class TrayWindow : IDisposable
    {
        private const string WindowClassName = "WirelessBatteryTray.Window.v2";
        private const int TrayIconID = 1;
        private const uint CallbackMessage = Win32.WM_APP + 1;
        private const uint ScanDoneMessage = Win32.WM_APP + 2;
        private static readonly IntPtr TimerScan = new IntPtr(1);
        private static readonly IntPtr TimerDebounce = new IntPtr(2);
        private static readonly IntPtr TimerAnim = new IntPtr(3);

        private const float LogicalWidth = 396f;
        private const float Pad = 20f;
        private const float ListTop = 80f;
        private const float RowHeight = 78f;
        private const float RowGap = 10f;
        private const float EmptyHeight = 230f;
        private const float FooterGap = 16f;
        private const float FooterButtonHeight = 32f;
        private const float BottomPad = 18f;
        private const int MaxVisibleRows = 4;
        private const float CornerRadius = 16f;

        private enum HotPart { None, Close, Refresh }

        private struct LogicalLayout
        {
            public RectangleF CloseRect;
            public RectangleF RefreshRect;
            public float FooterTop;
            public float ViewportHeight;
            public float ContentHeight;
            public float MaxScroll;
            public bool Overflow;
            public int VisibleRows;
        }

        private readonly object _pendingLock = new object();
        private readonly AppSettings _settings;
        private readonly BatteryScanner _scanner;
        private readonly CancellationTokenSource _lifetimeCts;
        private readonly List<BatteryDevice> _devices;
        private Font _titleFont;
        private Font _headerSubFont;
        private Font _nameFont;
        private Font _statusFont;
        private Font _percentFont;
        private Font _percentFullFont;
        private Font _percentEmptyFont;
        private Font _footerFont;
        private Font _refreshFont;
        private Font _emptyTitleFont;
        private Font _emptyBodyFont;
        private Font _emptyHintFont;
        private StringFormat _left;
        private StringFormat _center;
        private StringFormat _right;
        private readonly Win32.WndProcDelegate _wndProcDelegate;
        private readonly IntPtr _hInstance;
        private readonly ushort _classAtom;
        private readonly uint _taskbarCreatedMessage;
        private readonly int _scanIntervalMs;

        private IntPtr _hwnd;
        private Icon _trayIcon;
        private bool _trayAdded;
        private UiTheme _theme;
        private HotPart _hot;
        private float _scroll;
        private float _spin;
        private bool _isVisible;
        private bool _scanning;
        private bool _scanQueued;
        private bool _exiting;
        private bool _lastScanManual;
        private bool _trackingMouse;
        private bool _usingCustomRegion;
        private bool _initialized;
        private int _winWidth;
        private int _winHeight;
        private int _lastAutoHideTick;
        private int _lastMenuTick;
        private int _lastScanAttemptTick;
        private long _lastScanCompletedUtcTicks;
        private string _errorText = "";
        private string _lastLoggedSummary = "";
        private ScanOutcome _pendingOutcome;
        private Exception _pendingError;

        public TrayWindow(string[] args)
        {
            _settings = AppSettings.Load();
            _lifetimeCts = new CancellationTokenSource();
            _scanner = new BatteryScanner(AppSettings.LoadCache());
            _devices = _scanner.GetCachedSnapshot();
            _theme = UiTheme.Current;
            InitFonts();
            _wndProcDelegate = new Win32.WndProcDelegate(WndProc);
            _hInstance = Win32.GetModuleHandleW(null);
            _classAtom = RegisterWindowClass();
            _taskbarCreatedMessage = RegisterWindowMessageW("TaskbarCreated");
            _scanIntervalMs = Math.Max(15, _settings.RefreshSeconds) * 1000;

            _hwnd = Win32.CreateWindowExW(Win32.WS_EX_TOPMOST, WindowClassName, "无线设备电量",
                Win32.WS_POPUP, 0, 0, 10, 10, IntPtr.Zero, IntPtr.Zero, _hInstance, IntPtr.Zero);
            if (_hwnd == IntPtr.Zero)
                throw new InvalidOperationException("无法创建托盘窗口（Win32 错误 " + Marshal.GetLastWin32Error() + "）。");

            _theme = UiTheme.Current;
            UpdateBoundsForContent(false);
            ApplyWindowShape();
            UpdateTrayVisual(true);
            Win32.SetTimer(_hwnd, TimerScan, (uint)_scanIntervalMs, IntPtr.Zero);
            Logger.Info("启动：数据目录=" + AppSettings.DataDirectory + "，设备缓存 " +
                _devices.Count + " 项，刷新间隔 " + _settings.RefreshSeconds + " 秒。");
            if (!_settings.ShownTrayTip)
            {
                _settings.ShownTrayTip = true;
                _settings.Save();
                ShowBalloonTip("无线设备电量",
                    "如果任务栏上没有出现电量图标，请点开右下角的 ^，把「无线设备电量」拖到任务栏；" +
                    "也可以在 设置 → 个性化 → 任务栏 → 其他系统托盘图标 中打开。");
            }
            _initialized = true;
            BeginScan(false);
            foreach (string arg in args)
            {
                if (string.Equals(arg, "--show", StringComparison.OrdinalIgnoreCase)) { ShowPanel(true); break; }
            }
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern uint RegisterWindowMessageW(string messageName);

        private ushort RegisterWindowClass()
        {
            Win32.WNDCLASSEX wc = new Win32.WNDCLASSEX();
            wc.cbSize = (uint)Marshal.SizeOf(typeof(Win32.WNDCLASSEX));
            wc.style = Win32.CS_HREDRAW | Win32.CS_VREDRAW | Win32.CS_DROPSHADOW;
            wc.lpfnWndProc = Marshal.GetFunctionPointerForDelegate(_wndProcDelegate);
            wc.hInstance = _hInstance;
            wc.hCursor = Win32.LoadCursorW(IntPtr.Zero, new IntPtr(Win32.IDC_ARROW));
            IntPtr className = Marshal.StringToHGlobalUni(WindowClassName);
            try
            {
                wc.lpszClassName = className;
                ushort atom = Win32.RegisterClassExW(ref wc);
                if (atom == 0 && Marshal.GetLastWin32Error() != 1410) // ERROR_CLASS_ALREADY_EXISTS
                    throw new InvalidOperationException("无法注册窗口类（Win32 错误 " + Marshal.GetLastWin32Error() + "）。");
                return atom;
            }
            finally
            {
                Marshal.FreeHGlobal(className);
            }
        }

        private float DpiScale
        {
            get
            {
                float dpi = 96f;
                if (_hwnd != IntPtr.Zero)
                {
                    try { uint v = Win32.GetDpiForWindow(_hwnd); if (v > 0) dpi = v; }
                    catch { dpi = 96f; }
                }
                return dpi / 96f;
            }
        }

        private void InitFonts()
        {
            string family = PickFontFamily();
            _titleFont = new Font(family, 18f, FontStyle.Bold, GraphicsUnit.Pixel);
            _headerSubFont = new Font(family, 12f, FontStyle.Regular, GraphicsUnit.Pixel);
            _nameFont = new Font(family, 14.5f, FontStyle.Bold, GraphicsUnit.Pixel);
            _statusFont = new Font(family, 11.5f, FontStyle.Regular, GraphicsUnit.Pixel);
            _percentFont = new Font(family, 27f, FontStyle.Bold, GraphicsUnit.Pixel);
            _percentFullFont = new Font(family, 23.5f, FontStyle.Bold, GraphicsUnit.Pixel);
            _percentEmptyFont = new Font(family, 24f, FontStyle.Regular, GraphicsUnit.Pixel);
            _footerFont = new Font(family, 11.5f, FontStyle.Regular, GraphicsUnit.Pixel);
            _refreshFont = new Font(family, 12.5f, FontStyle.Bold, GraphicsUnit.Pixel);
            _emptyTitleFont = new Font(family, 17f, FontStyle.Bold, GraphicsUnit.Pixel);
            _emptyBodyFont = new Font(family, 12f, FontStyle.Regular, GraphicsUnit.Pixel);
            _emptyHintFont = new Font(family, 11f, FontStyle.Regular, GraphicsUnit.Pixel);
            _left = MakeFormat(StringAlignment.Near);
            _center = MakeFormat(StringAlignment.Center);
            _right = MakeFormat(StringAlignment.Far);
        }

        private static StringFormat MakeFormat(StringAlignment alignment)
        {
            StringFormat f = new StringFormat(StringFormatFlags.NoWrap);
            f.Alignment = alignment;
            f.LineAlignment = StringAlignment.Center;
            f.Trimming = StringTrimming.EllipsisCharacter;
            return f;
        }

        private static string PickFontFamily()
        {
            string[] candidates = { "Microsoft YaHei UI", "Microsoft YaHei", "Segoe UI" };
            foreach (string candidate in candidates)
            {
                try
                {
                    using (Font f = new Font(candidate, 12f, FontStyle.Regular, GraphicsUnit.Pixel))
                    {
                        if (string.Equals(f.Name, candidate, StringComparison.OrdinalIgnoreCase)) return candidate;
                    }
                }
                catch { }
            }
            return "Segoe UI";
        }

        // ------------------------------------------------------------------ messages

        private IntPtr WndProc(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam)
        {
            try
            {
                if (msg == Program.ShowPanelMessage && Program.ShowPanelMessage != 0)
                {
                    ShowPanel(true);
                    return IntPtr.Zero;
                }
                if (msg == _taskbarCreatedMessage && _taskbarCreatedMessage != 0)
                {
                    _trayAdded = false;
                    UpdateTrayVisual(false);
                    return IntPtr.Zero;
                }
                if (msg == CallbackMessage)
                {
                    HandleTrayMessage(lParam.ToInt64());
                    return IntPtr.Zero;
                }
                if (msg == ScanDoneMessage)
                {
                    FinishScan();
                    return IntPtr.Zero;
                }

                switch (msg)
                {
                    case Win32.WM_PAINT:
                        Paint(hwnd);
                        return IntPtr.Zero;
                    case Win32.WM_ERASEBKGND:
                        return new IntPtr(1);
                    case Win32.WM_CLOSE:
                        HidePanel();
                        return IntPtr.Zero;
                    case Win32.WM_DESTROY:
                        Win32.KillTimer(hwnd, TimerScan);
                        Win32.KillTimer(hwnd, TimerDebounce);
                        Win32.KillTimer(hwnd, TimerAnim);
                        Win32.PostQuitMessage(0);
                        return IntPtr.Zero;
                    case Win32.WM_ACTIVATE:
                        if ((wParam.ToInt64() & 0xFFFF) == Win32.WA_INACTIVE && _isVisible)
                        {
                            HidePanel();
                            _lastAutoHideTick = Environment.TickCount;
                        }
                        return IntPtr.Zero;
                    case Win32.WM_MOUSEMOVE:
                        OnMouseMove(lParam);
                        return IntPtr.Zero;
                    case Win32.WM_MOUSELEAVE:
                        _trackingMouse = false;
                        if (_hot != HotPart.None) { _hot = HotPart.None; Invalidate(); }
                        return IntPtr.Zero;
                    case Win32.WM_LBUTTONUP:
                        OnMouseClick(lParam);
                        return IntPtr.Zero;
                    case Win32.WM_MOUSEWHEEL:
                        OnMouseWheel(wParam);
                        return IntPtr.Zero;
                    case Win32.WM_KEYDOWN:
                        int vk = (int)wParam.ToInt64();
                        if (vk == Win32.VK_ESCAPE) HidePanel();
                        else if (vk == Win32.VK_F5 && !_scanning) BeginScan(true);
                        return IntPtr.Zero;
                    case Win32.WM_TIMER:
                        OnTimer((int)wParam.ToInt64());
                        return IntPtr.Zero;
                    case Win32.WM_SETCURSOR:
                        if (_hot == HotPart.Close || (_hot == HotPart.Refresh && !_scanning))
                        {
                            Win32.SetCursor(Win32.LoadCursorW(IntPtr.Zero, new IntPtr(Win32.IDC_HAND)));
                            return new IntPtr(1);
                        }
                        return Win32.DefWindowProcW(hwnd, msg, wParam, lParam);
                    case Win32.WM_DPICHANGED:
                        UpdateBoundsForContent(true);
                        Invalidate();
                        return IntPtr.Zero;
                    case Win32.WM_SETTINGCHANGE:
                        _theme = UiTheme.Current;
                        ApplyWindowShape();
                        if (_isVisible) Invalidate();
                        return IntPtr.Zero;
                    case Win32.WM_DEVICECHANGE:
                        uint evt = (uint)wParam.ToInt64();
                        if (!_scanning && (evt == Win32.DBT_DEVICEARRIVAL || evt == Win32.DBT_DEVICEREMOVECOMPLETE ||
                                           evt == Win32.DBT_DEVNODES_CHANGED))
                            Win32.SetTimer(hwnd, TimerDebounce, 900, IntPtr.Zero);
                        return new IntPtr(1);
                    case Win32.WM_POWERBROADCAST:
                        uint power = (uint)wParam.ToInt64();
                        if (power == Win32.PBT_APMRESUMEAUTOMATIC || power == Win32.PBT_APMRESUMESUSPEND)
                            BeginScan(false);
                        return new IntPtr(1);
                }
            }
            catch (Exception ex)
            {
                Logger.Error("界面消息处理异常 (0x" + msg.ToString("X4") + ")。", ex);
            }
            return Win32.DefWindowProcW(hwnd, msg, wParam, lParam);
        }

        private void Paint(IntPtr hwnd)
        {
            Win32.PAINTSTRUCT ps = new Win32.PAINTSTRUCT();
            ps.rgbReserved = new byte[32];
            IntPtr hdc = Win32.BeginPaint(hwnd, out ps);
            if (hdc != IntPtr.Zero)
            {
                try
                {
                    using (Graphics g = Graphics.FromHdc(hdc))
                    {
                        Render(g);
                    }
                }
                finally
                {
                    Win32.EndPaint(hwnd, ref ps);
                }
            }
        }

        private void OnTimer(int id)
        {
            if (id == TimerScan.ToInt32())
            {
                if (!_exiting && !_scanning) BeginScan(false);
            }
            else if (id == TimerDebounce.ToInt32())
            {
                Win32.KillTimer(_hwnd, TimerDebounce);
                if (!_exiting && !_scanning) BeginScan(false);
            }
            else if (id == TimerAnim.ToInt32())
            {
                if (_isVisible && _scanning)
                {
                    _spin = (_spin + 15f) % 360f;
                    Invalidate();
                }
                else
                {
                    Win32.KillTimer(_hwnd, TimerAnim);
                }
            }
        }

        private void UpdateAnimTimer()
        {
            if (_hwnd == IntPtr.Zero) return;
            if (_isVisible && _scanning) Win32.SetTimer(_hwnd, TimerAnim, 33, IntPtr.Zero);
            else { Win32.KillTimer(_hwnd, TimerAnim); _spin = 0f; }
        }

        private void Invalidate()
        {
            if (_hwnd != IntPtr.Zero) Win32.InvalidateRect(_hwnd, IntPtr.Zero, false);
        }

        // ------------------------------------------------------------------ tray icon + menu

        private void HandleTrayMessage(long lParam)
        {
            uint mouseMessage = (uint)(lParam & 0xFFFF);
            if (mouseMessage == Win32.WM_LBUTTONUP)
            {
                if (_isVisible) { HidePanel(); _lastAutoHideTick = Environment.TickCount; return; }
                if ((uint)(Environment.TickCount - _lastAutoHideTick) < 350) return;
                ShowPanel(false);
            }
            else if (mouseMessage == Win32.WM_RBUTTONUP || mouseMessage == Win32.WM_CONTEXTMENU)
            {
                if ((uint)(Environment.TickCount - _lastMenuTick) < 120) return;
                _lastMenuTick = Environment.TickCount;
                ShowTrayMenu();
            }
        }

        private void ShowTrayMenu()
        {
            bool wasVisible = _isVisible;
            if (wasVisible) HidePanel();
            Win32.POINT pt;
            Win32.GetCursorPos(out pt);
            IntPtr menu = Win32.CreatePopupMenu();
            if (menu == IntPtr.Zero) return;
            try
            {
                Win32.AppendMenuW(menu, Win32.MF_STRING, 1, wasVisible ? "关闭电量面板" : "打开电量面板");
                Win32.AppendMenuW(menu, Win32.MF_SEPARATOR, 0, null);
                Win32.AppendMenuW(menu, Win32.MF_STRING | (_scanning ? Win32.MF_GRAYED : 0), 2,
                    _scanning ? "正在刷新…" : "立即刷新");
                Win32.AppendMenuW(menu, Win32.MF_STRING | (StartupManager.IsEnabled() ? Win32.MF_CHECKED : 0), 3,
                    "开机自动启动");
                Win32.AppendMenuW(menu, Win32.MF_STRING | (_settings.ShowTrayNumber ? Win32.MF_CHECKED : 0), 4,
                    "在图标中显示电量数字");
                bool reportExists = File.Exists(UnsupportedDeviceTracker.TextReportPath);
                Win32.AppendMenuW(menu, Win32.MF_STRING | (reportExists ? 0 : Win32.MF_GRAYED), 5,
                    reportExists ? "查看未覆盖设备日志" : "未覆盖设备日志（暂无）");
                Win32.AppendMenuW(menu, Win32.MF_SEPARATOR, 0, null);
                Win32.AppendMenuW(menu, Win32.MF_STRING, 6, "退出");
                Win32.SetMenuDefaultItem(menu, 1, 0);
                Win32.SetForegroundWindow(_hwnd);
                int cmd = Win32.TrackPopupMenuEx(menu, Win32.TPM_RETURNCMD | Win32.TPM_RIGHTBUTTON |
                    Win32.TPM_NONOTIFY, pt.X, pt.Y, _hwnd, IntPtr.Zero);
                Win32.PostMessageW(_hwnd, Win32.WM_NULL, IntPtr.Zero, IntPtr.Zero);
                if (cmd == 1) { if (!wasVisible) ShowPanel(true); }
                else if (cmd == 2) BeginScan(true);
                else if (cmd == 3) ToggleAutoStart();
                else if (cmd == 4) ToggleTrayNumbers();
                else if (cmd == 5) OpenUnsupportedReport();
                else if (cmd == 6) ExitApplication();
            }
            finally
            {
                Win32.DestroyMenu(menu);
            }
        }

        private void ToggleAutoStart()
        {
            try
            {
                if (StartupManager.IsEnabled()) StartupManager.Disable();
                else StartupManager.Enable();
            }
            catch (Exception ex)
            {
                Logger.Error("修改开机自动启动设置失败。", ex);
                MessageBoxW(_hwnd, "无法修改开机自动启动设置。\n\n" + ex.Message, "无线设备电量",
                    0x00000030); // MB_OK | MB_ICONWARNING
            }
        }

        private void OpenUnsupportedReport()
        {
            string path = UnsupportedDeviceTracker.TextReportPath;
            if (!File.Exists(path)) return;
            try
            {
                Process.Start(new ProcessStartInfo { FileName = path, UseShellExecute = true });
            }
            catch (Exception ex)
            {
                Logger.Error("无法打开未覆盖设备诊断报告。", ex);
                MessageBoxW(_hwnd, "无法打开诊断报告：\n" + path + "\n\n" + ex.Message,
                    "无线设备电量", 0x30);
            }
        }

        private void ToggleTrayNumbers()
        {
            _settings.ShowTrayNumber = !_settings.ShowTrayNumber;
            _settings.Save();
            UpdateTrayVisual(false);
        }

        private void UpdateTrayVisual(bool allowAdd)
        {
            if (_hwnd == IntPtr.Zero) return;
            int? chosen;
            bool live;
            bool charging;
            ChooseTrayBattery(out chosen, out live, out charging);
            Icon newIcon = TrayIconFactory.Create(chosen, live, charging, _settings.ShowTrayNumber);
            string tip = BuildTooltip(chosen);

            if (_trayAdded && _trayIcon != null)
            {
                Win32.NOTIFYICONDATA data = Win32.NewNotifyIconData();
                data.hWnd = _hwnd; data.uID = TrayIconID;
                data.uFlags = Win32.NIF_ICON | Win32.NIF_TIP;
                data.hIcon = newIcon.Handle;
                data.szTip = Trim125(tip);
                bool ok = Win32.Shell_NotifyIconW(Win32.NIM_MODIFY, ref data);
                if (!ok && allowAdd)
                {
                    data.uFlags = Win32.NIF_MESSAGE | Win32.NIF_ICON | Win32.NIF_TIP;
                    data.uCallbackMessage = CallbackMessage;
                    ok = Win32.Shell_NotifyIconW(Win32.NIM_ADD, ref data);
                    _trayAdded = ok;
                }
                if (ok)
                {
                    Icon old = _trayIcon; _trayIcon = newIcon; old.Dispose();
                }
                else
                {
                    newIcon.Dispose();
                }
            }
            else
            {
                Icon old = _trayIcon; _trayIcon = newIcon; if (old != null) old.Dispose();
                Win32.NOTIFYICONDATA data = Win32.NewNotifyIconData();
                data.hWnd = _hwnd; data.uID = TrayIconID;
                data.uFlags = Win32.NIF_MESSAGE | Win32.NIF_ICON | Win32.NIF_TIP;
                data.uCallbackMessage = CallbackMessage;
                data.hIcon = newIcon.Handle;
                data.szTip = Trim125(tip);
                _trayAdded = Win32.Shell_NotifyIconW(Win32.NIM_ADD, ref data);
                if (!_trayAdded) Logger.Info("托盘图标暂时无法加入资源管理器（可能正在重启）：" + Marshal.GetLastWin32Error());
            }
        }

        private void ShowBalloonTip(string title, string text)
        {
            if (_hwnd == IntPtr.Zero || !_trayAdded) return;
            Win32.NOTIFYICONDATA data = Win32.NewNotifyIconData();
            data.hWnd = _hwnd; data.uID = TrayIconID;
            data.uFlags = Win32.NIF_INFO;
            data.szInfoTitle = title.Length > 60 ? title.Substring(0, 60) : title;
            data.szInfo = text.Length > 250 ? text.Substring(0, 250) : text;
            data.dwInfoFlags = Win32.NIIF_INFO;
            data.uVersion = 8000;
            Win32.Shell_NotifyIconW(Win32.NIM_MODIFY, ref data);
        }

        private void RemoveTrayIcon()
        {
            if (!_trayAdded || _hwnd == IntPtr.Zero) return;
            Win32.NOTIFYICONDATA data = Win32.NewNotifyIconData();
            data.hWnd = _hwnd; data.uID = TrayIconID;
            Win32.Shell_NotifyIconW(Win32.NIM_DELETE, ref data);
            _trayAdded = false;
        }

        private static string Trim125(string text)
        {
            if (text == null) return "";
            return text.Length <= 125 ? text : text.Substring(0, 124) + "…";
        }

        private void ChooseTrayBattery(out int? chosen, out bool live, out bool charging)
        {
            chosen = null; live = false; charging = false;
            BatteryDevice lowestLive = null;
            foreach (BatteryDevice d in _devices)
            {
                if (!d.Online || !d.Percent.HasValue) continue;
                if (lowestLive == null || d.Percent.Value < lowestLive.Percent.Value) lowestLive = d;
            }
            if (lowestLive != null)
            {
                chosen = lowestLive.Percent; live = true; charging = lowestLive.Charging;
                return;
            }
            BatteryDevice lowestCached = null;
            foreach (BatteryDevice d in _devices)
            {
                if (!d.Percent.HasValue) continue;
                if (lowestCached == null || d.Percent.Value < lowestCached.Percent.Value) lowestCached = d;
            }
            if (lowestCached != null) chosen = lowestCached.Percent;
        }

        private string BuildTooltip(int? chosen)
        {
            const string prefix = "无线设备电量 · ";
            if (_devices.Count == 0)
            {
                if (_scanning) return "无线设备电量 · 正在读取 2.4G 设备…";
                return "无线设备电量 · 未发现受支持的 2.4G 设备";
            }
            int liveCount = 0, staleCount = 0;
            List<string> parts = new List<string>();
            BatteryDevice staleOne = null;
            foreach (BatteryDevice d in _devices)
            {
                if (d.Online && d.Percent.HasValue)
                {
                    liveCount++;
                    parts.Add(d.Name + " " + d.Percent.Value + "%" + (d.Charging ? " 充电中" : ""));
                }
                else if (d.Percent.HasValue)
                {
                    staleCount++;
                    if (staleOne == null) staleOne = d;
                }
            }
            if (liveCount > 0)
            {
                string full = prefix + string.Join(" · ", parts.ToArray());
                if (staleCount > 0) full += "；" + staleCount + " 台休眠";
                if (full.Length <= 63) return full;
                string compact = prefix + liveCount + " 台在线 · 最低 " + (chosen.HasValue ? chosen.Value + "%" : "--");
                if (staleCount > 0) compact += " · " + staleCount + " 台休眠";
                return TrimTooltip(compact);
            }
            if (staleCount > 0)
            {
                if (staleCount == 1 && staleOne != null)
                    return TrimTooltip(prefix + staleOne.Name + " 离线 · 上次 " + staleOne.Percent.Value + "%");
                return TrimTooltip(prefix + staleCount + " 台休眠 · 上次 " + (chosen.HasValue ? chosen.Value + "%" : "--"));
            }
            return TrimTooltip(prefix + _devices[0].Name + " " + (_devices[0].StatusLine ?? "等待响应"));
        }

        private static string TrimTooltip(string text)
        {
            if (text.Length <= 63) return text;
            return text.Substring(0, 62) + "…";
        }

        // ------------------------------------------------------------------ show / hide / layout

        private void ShowPanel(bool force)
        {
            if (!force && (uint)(Environment.TickCount - _lastAutoHideTick) < 350) return;
            _theme = UiTheme.Current;
            ApplyWindowShape();
            Win32.POINT pt;
            Win32.GetCursorPos(out pt);
            IntPtr monitor = Win32.MonitorFromPoint(pt, Win32.MONITOR_DEFAULTTONEAREST);
            float s = DpiScale;
            LogicalLayout layout = GetLayout();
            _winWidth = (int)Math.Round(LogicalWidth * s);
            _winHeight = (int)Math.Round((layout.FooterTop + FooterButtonHeight + BottomPad) * s);
            PositionForMonitor(monitor, _winWidth, _winHeight);
            _isVisible = true;
            _hot = HotPart.None;
            _trackingMouse = false;
            _scroll = ClampScroll(_scroll);
            Win32.ShowWindow(_hwnd, Win32.SW_SHOW);
            Win32.SetForegroundWindow(_hwnd);
            Win32.BringWindowToTop(_hwnd);
            ApplyWindowShape();
            UpdateAnimTimer();
            Invalidate();
            if (!_scanning && unchecked((uint)(Environment.TickCount - _lastScanAttemptTick)) > 8000)
                BeginScan(false);
        }

        private void HidePanel()
        {
            if (!_isVisible) return;
            _isVisible = false;
            _hot = HotPart.None;
            Win32.ShowWindow(_hwnd, Win32.SW_HIDE);
            UpdateAnimTimer();
        }

        private void PositionForMonitor(IntPtr monitor, int width, int height)
        {
            Win32.MONITORINFO info = Win32.GetMonitorInfo(monitor);
            if (info.rcWork.Right <= info.rcWork.Left) return;
            int margin = (int)Math.Round(12f * DpiScale);
            bool taskbarTop = info.rcWork.Top > info.rcMonitor.Top;
            bool taskbarLeft = info.rcWork.Left > info.rcMonitor.Left;
            int x, y;
            if (taskbarTop) { x = info.rcWork.Right - width - margin; y = info.rcWork.Top + margin; }
            else if (taskbarLeft) { x = info.rcWork.Left + margin; y = info.rcWork.Bottom - height - margin; }
            else { x = info.rcWork.Right - width - margin; y = info.rcWork.Bottom - height - margin; }
            x = Math.Max(info.rcWork.Left + 4, Math.Min(x, info.rcWork.Right - width - 4));
            y = Math.Max(info.rcWork.Top + 4, Math.Min(y, info.rcWork.Bottom - height - 4));
            Win32.SetWindowPos(_hwnd, IntPtr.Zero, x, y, width, height, Win32.SWP_NOZORDER | Win32.SWP_NOACTIVATE);
        }

        private void UpdateBoundsForContent(bool keepAnchored)
        {
            if (_hwnd == IntPtr.Zero) return;
            float s = DpiScale;
            LogicalLayout layout = GetLayout();
            int w = (int)Math.Round(LogicalWidth * s);
            int h = (int)Math.Round((layout.FooterTop + FooterButtonHeight + BottomPad) * s);
            if (w == _winWidth && h == _winHeight) return;
            _winWidth = w; _winHeight = h;
            if (_isVisible && keepAnchored)
            {
                PositionForMonitor(Win32.MonitorFromWindow(_hwnd, Win32.MONITOR_DEFAULTTONEAREST), w, h);
            }
            else
            {
                Win32.SetWindowPos(_hwnd, IntPtr.Zero, 0, 0, w, h, Win32.SWP_NOZORDER | Win32.SWP_NOACTIVATE);
            }
            ApplyWindowShape();
        }

        private void ApplyWindowShape()
        {
            if (_hwnd == IntPtr.Zero) return;
            int preference = Win32.DWMWCP_ROUND;
            int hr = 1;
            try { hr = Win32.DwmSetWindowAttribute(_hwnd, Win32.DWM_WINDOW_CORNER_PREFERENCE, ref preference, 4); }
            catch { hr = 1; }
            if (hr == 0)
            {
                _usingCustomRegion = false;
                int color = _theme.WindowBorder.R | (_theme.WindowBorder.G << 8) | (_theme.WindowBorder.B << 16);
                try { Win32.DwmSetWindowAttribute(_hwnd, Win32.DWM_BORDER_COLOR, ref color, 4); } catch { }
                return;
            }
            _usingCustomRegion = true;
            int w = Math.Max(1, _winWidth), h = Math.Max(1, _winHeight);
            int r = (int)Math.Round(CornerRadius * 2f * DpiScale);
            IntPtr region = Win32.CreateRoundRectRgn(0, 0, w + 1, h + 1, r, r);
            if (region != IntPtr.Zero && Win32.SetWindowRgn(_hwnd, region, true) == 0)
            {
                // On failure the region is not owned by the window; nothing critical depends on it.
            }
        }

        // ------------------------------------------------------------------ mouse

        private static Point PointFromLParam(IntPtr lParam)
        {
            long v = lParam.ToInt64();
            return new Point((short)(v & 0xFFFF), (short)((v >> 16) & 0xFFFF));
        }

        private void OnMouseMove(IntPtr lParam)
        {
            if (!_trackingMouse)
            {
                Win32.TRACKMOUSEEVENT t = new Win32.TRACKMOUSEEVENT();
                t.cbSize = (uint)Marshal.SizeOf(typeof(Win32.TRACKMOUSEEVENT));
                t.dwFlags = Win32.TME_LEAVE;
                t.hwndTrack = _hwnd;
                Win32.TrackMouseEvent(ref t);
                _trackingMouse = true;
            }
            Point p = PointFromLParam(lParam);
            HotPart next = HitTest(p.X, p.Y);
            if (next != _hot) { _hot = next; Invalidate(); }
        }

        private void OnMouseClick(IntPtr lParam)
        {
            Point p = PointFromLParam(lParam);
            HotPart part = HitTest(p.X, p.Y);
            _hot = part;
            if (part == HotPart.Close) { HidePanel(); return; }
            if (part == HotPart.Refresh && !_scanning) BeginScan(true);
        }

        private void OnMouseWheel(IntPtr wParam)
        {
            int delta = (short)((wParam.ToInt64() >> 16) & 0xFFFF);
            LogicalLayout layout = GetLayout();
            if (!layout.Overflow) return;
            _scroll = ClampScroll(_scroll - (delta / 120f) * 44f);
            Invalidate();
        }

        private HotPart HitTest(int clientX, int clientY)
        {
            float s = DpiScale;
            PointF p = new PointF(clientX / s, clientY / s);
            LogicalLayout layout = GetLayout();
            if (layout.CloseRect.Contains(p)) return HotPart.Close;
            if (!_scanning && layout.RefreshRect.Contains(p)) return HotPart.Refresh;
            return HotPart.None;
        }

        // ------------------------------------------------------------------ scanning

        private void BeginScan(bool manualRefresh)
        {
            if (_exiting) return;
            if (_scanning) { if (manualRefresh) _scanQueued = true; return; }
            _scanning = true;
            _lastScanManual = manualRefresh;
            _lastScanAttemptTick = Environment.TickCount;
            _hot = HotPart.None;
            UpdateAnimTimer();
            UpdateTrayVisual(false);
            Invalidate();
            ThreadPool.QueueUserWorkItem(delegate
            {
                ScanOutcome outcome = null;
                Exception error = null;
                try { outcome = _scanner.Scan(manualRefresh, _lifetimeCts.Token); }
                catch (OperationCanceledException) { }
                catch (Exception ex) { error = ex; }
                lock (_pendingLock) { _pendingOutcome = outcome; _pendingError = error; }
                if (Win32.IsWindow(_hwnd)) Win32.PostMessageW(_hwnd, ScanDoneMessage, IntPtr.Zero, IntPtr.Zero);
            });
        }

        private void FinishScan()
        {
            ScanOutcome outcome;
            Exception error;
            lock (_pendingLock) { outcome = _pendingOutcome; error = _pendingError; _pendingOutcome = null; _pendingError = null; }
            if (_exiting) return;
            _scanning = false;
            UpdateAnimTimer();
            if (error != null)
            {
                Logger.Error("刷新设备电量失败。", error);
                _errorText = "刷新失败，请点击“立即刷新”重试。";
            }
            else if (outcome != null)
            {
                if (!string.IsNullOrEmpty(outcome.ErrorMessage) && outcome.Devices.Count == 0 && _devices.Count > 0)
                {
                    _errorText = outcome.ErrorMessage;
                }
                else
                {
                    _devices.Clear();
                    _devices.AddRange(outcome.Devices);
                    _lastScanCompletedUtcTicks = outcome.CompletedAtUtc.Ticks;
                    _errorText = outcome.ErrorMessage ?? "";
                    _scroll = ClampScroll(_scroll);
                    AppSettings.SaveCache(_devices);
                }
                string summary = BuildLogSummary(outcome);
                if (_lastScanManual || summary != _lastLoggedSummary || !string.IsNullOrEmpty(outcome.ErrorMessage))
                {
                    Logger.Info("扫描完成（" + (_lastScanManual ? "手动" : "自动") + "）：" + summary +
                        (string.IsNullOrEmpty(outcome.ErrorMessage) ? "" : "；错误：" + outcome.ErrorMessage));
                    _lastLoggedSummary = summary;
                }
            }
            UpdateBoundsForContent(_isVisible);
            UpdateTrayVisual(false);
            if (_isVisible) Invalidate();
            if (_scanQueued)
            {
                _scanQueued = false;
                BeginScan(false);
            }
        }

        private static string BuildLogSummary(ScanOutcome outcome)
        {
            if (outcome.Devices.Count == 0) return "未发现受支持的 2.4G 设备";
            List<string> parts = new List<string>();
            foreach (BatteryDevice d in outcome.Devices)
            {
                string percent = d.Percent.HasValue ? d.Percent.Value + "%" : "--";
                string state = d.Online ? (d.Charging ? "充电中" : "在线") : (d.Stale ? "休眠/上次" : "等待");
                parts.Add(d.Name + " " + percent + " (" + state + ")");
            }
            return string.Join("; ", parts.ToArray());
        }

        private void ExitApplication()
        {
            if (_exiting) return;
            _exiting = true;
            Win32.KillTimer(_hwnd, TimerScan);
            Win32.KillTimer(_hwnd, TimerDebounce);
            Win32.KillTimer(_hwnd, TimerAnim);
            try { _lifetimeCts.Cancel(); } catch { }
            RemoveTrayIcon();
            Logger.Info("已退出。");
            IntPtr h = _hwnd;
            _hwnd = IntPtr.Zero;
            _isVisible = false;
            if (h != IntPtr.Zero) Win32.DestroyWindow(h);
        }

        public void Dispose()
        {
            try { if (!_exiting && _hwnd != IntPtr.Zero) { RemoveTrayIcon(); Win32.DestroyWindow(_hwnd); } } catch { }
            _hwnd = IntPtr.Zero;
            try { if (_trayIcon != null) { _trayIcon.Dispose(); _trayIcon = null; } } catch { }
            try { _lifetimeCts.Dispose(); } catch { }
            DisposeFonts();
            if (_classAtom != 0) { try { Win32.UnregisterClassW(WindowClassName, _hInstance); } catch { } }
        }

        private void DisposeFonts()
        {
            Font[] fonts = { _titleFont, _headerSubFont, _nameFont, _statusFont, _percentFont, _percentFullFont, _percentEmptyFont,
                _footerFont, _refreshFont, _emptyTitleFont, _emptyBodyFont, _emptyHintFont };
            foreach (Font f in fonts) { if (f != null) try { f.Dispose(); } catch { } }
            StringFormat[] formats = { _left, _center, _right };
            foreach (StringFormat f in formats) { if (f != null) try { f.Dispose(); } catch { } }
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int MessageBoxW(IntPtr hWnd, string text, string caption, uint type);

        // ------------------------------------------------------------------ render

        private LogicalLayout GetLayout()
        {
            LogicalLayout l = new LogicalLayout();
            l.CloseRect = new RectangleF(LogicalWidth - Pad - 28f, 15f, 28f, 28f);
            float listHeight;
            if (_devices.Count == 0)
            {
                listHeight = EmptyHeight;
                l.ViewportHeight = EmptyHeight;
                l.VisibleRows = 0;
            }
            else
            {
                l.VisibleRows = Math.Min(_devices.Count, MaxVisibleRows);
                l.ViewportHeight = l.VisibleRows * RowHeight + (l.VisibleRows - 1) * RowGap;
                l.ContentHeight = _devices.Count * RowHeight + (_devices.Count - 1) * RowGap;
                l.Overflow = l.ContentHeight > l.ViewportHeight + 0.1f;
                l.MaxScroll = Math.Max(0f, l.ContentHeight - l.ViewportHeight);
                listHeight = l.ViewportHeight;
            }
            if (!l.Overflow) l.MaxScroll = 0f;
            l.FooterTop = ListTop + listHeight + FooterGap;
            l.RefreshRect = new RectangleF(LogicalWidth - Pad - 104f, l.FooterTop, 104f, FooterButtonHeight);
            return l;
        }

        private float ClampScroll(float scroll)
        {
            LogicalLayout layout = GetLayout();
            if (scroll < 0f) return 0f;
            if (scroll > layout.MaxScroll) return layout.MaxScroll;
            return scroll;
        }

        private void Render(Graphics g)
        {
            float s = DpiScale;
            g.Clear(_theme.WindowBg);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            g.ScaleTransform(s, s);
            LogicalLayout layout = GetLayout();
            float logicalHeight = layout.FooterTop + FooterButtonHeight + BottomPad;
            GraphicsUtil.DrawRounded(g, _theme.WindowBorder, 1f,
                new RectangleF(0.5f, 0.5f, LogicalWidth - 1f, logicalHeight - 1f), CornerRadius - 0.5f);
            DrawHeader(g, layout);
            if (_devices.Count == 0) DrawEmptyState(g, layout);
            else DrawDeviceList(g, layout);
            DrawFooter(g, layout);
        }

        private string HeaderSubtitle()
        {
            if (_scanning) return _lastScanCompletedUtcTicks > 0 ? "正在刷新 2.4G 设备电量…" : "正在读取 2.4G 设备电量…";
            if (_devices.Count == 0) return "等待 2.4G 无线设备";
            int online = 0, sleeping = 0, waiting = 0;
            foreach (BatteryDevice d in _devices)
            {
                if (d.Online) online++;
                else if (d.Percent.HasValue) sleeping++;
                else waiting++;
            }
            if (online == 0)
            {
                if (sleeping > 0 && waiting > 0) return sleeping + " 台休眠 · " + waiting + " 台等待唤醒";
                if (sleeping > 0) return sleeping + " 台设备休眠";
                return waiting + " 台设备等待唤醒";
            }
            string result = online + " 台设备在线";
            if (sleeping > 0) result += " · " + sleeping + " 台休眠";
            if (waiting > 0) result += " · " + waiting + " 台等待";
            return result;
        }

        private void DrawHeader(Graphics g, LogicalLayout layout)
        {
            VectorIcons.DrawAppGlyph(g, new RectangleF(Pad, 17f, 38f, 38f), false);
            DrawText(g, "无线设备电量", _titleFont, _theme.TextPrimary,
                new RectangleF(70f, 12f, LogicalWidth - 70f - 62f, 28f), _left);
            DrawText(g, HeaderSubtitle(), _headerSubFont, _theme.TextSecondary,
                new RectangleF(70f, 39f, LogicalWidth - 70f - 62f, 19f), _left);
            if (_hot == HotPart.Close) GraphicsUtil.FillRounded(g, _theme.HoverBg, layout.CloseRect, 9f);
            VectorIcons.DrawClose(g, layout.CloseRect,
                _hot == HotPart.Close ? _theme.TextPrimary : _theme.TextSecondary, 1.8f);
        }

        private void DrawDeviceList(Graphics g, LogicalLayout layout)
        {
            GraphicsState state = g.Save();
            try
            {
                g.SetClip(new RectangleF(0f, ListTop, LogicalWidth, layout.ViewportHeight), CombineMode.Replace);
                float step = RowHeight + RowGap;
                for (int i = 0; i < _devices.Count; i++)
                {
                    float y = ListTop + i * step - _scroll;
                    if (y + RowHeight < ListTop - 1f || y > ListTop + layout.ViewportHeight + 1f) continue;
                    DrawDeviceCard(g, _devices[i], y, layout);
                }
            }
            finally { g.Restore(state); }
            if (layout.Overflow)
            {
                float trackX = LogicalWidth - Pad - 2f;
                RectangleF track = new RectangleF(trackX, ListTop, 4f, layout.ViewportHeight);
                GraphicsUtil.FillRounded(g, _theme.Track, track, 2f);
                float thumbHeight = Math.Max(24f, layout.ViewportHeight * layout.ViewportHeight / Math.Max(1f, layout.ContentHeight));
                float travel = Math.Max(1f, layout.ViewportHeight - thumbHeight);
                float thumbY = ListTop + travel * (_scroll / Math.Max(0.01f, layout.MaxScroll));
                Color thumb = GraphicsUtil.Blend(_theme.Track, _theme.TextMuted, 0.72);
                GraphicsUtil.FillRounded(g, thumb, new RectangleF(trackX, thumbY, 4f, thumbHeight), 2f);
            }
        }

        private void DrawDeviceCard(Graphics g, BatteryDevice d, float y, LogicalLayout layout)
        {
            float rightLimit = LogicalWidth - Pad - (layout.Overflow ? 8f : 0f);
            RectangleF card = new RectangleF(Pad, y, rightLimit - Pad, RowHeight);
            GraphicsUtil.FillRounded(g, _theme.CardBg, card, 14f);
            GraphicsUtil.DrawRounded(g, _theme.CardBorder, 1f,
                new RectangleF(card.X + 0.5f, card.Y + 0.5f, card.Width - 1f, card.Height - 1f), 13.5f);

            bool hasPercent = d.Percent.HasValue;
            bool live = d.Online && hasPercent;
            Color levelColor = live && d.Charging ? _theme.Accent : _theme.LevelColor(d.Percent, live);
            Color kindColor = d.Online ? _theme.KindColor(d.Kind) : _theme.TextMuted;
            Color tileBg = _theme.KindTile(d.Kind, d.Online);
            RectangleF tile = new RectangleF(card.X + 13f, card.Y + 17f, 44f, 44f);
            GraphicsUtil.FillRounded(g, tileBg, tile, 12f);
            VectorIcons.DrawDeviceIcon(g, new RectangleF(tile.X + 10f, tile.Y + 10f, 24f, 24f), d.Kind, kindColor);

            float textX = tile.Right + 14f;
            float rightAreaWidth = 82f;
            float rightEdge = card.Right - 14f;
            float nameWidth = Math.Max(30f, rightEdge - rightAreaWidth - 10f - textX);
            DrawText(g, d.Name, _nameFont, _theme.TextPrimary,
                new RectangleF(textX, card.Y + 11f, nameWidth, 25f), _left);
            using (SolidBrush dot = new SolidBrush(d.Online ? (d.Charging ? _theme.Accent : _theme.Success) : _theme.TextMuted))
            {
                g.FillEllipse(dot, textX, card.Y + 44.5f, 6f, 6f);
            }
            DrawText(g, BuildSubtitle(d), _statusFont, _theme.TextSecondary,
                new RectangleF(textX + 12f, card.Y + 38f, Math.Max(20f, nameWidth - 12f), 19f), _left);
            RectangleF percentRect = new RectangleF(rightEdge - rightAreaWidth, card.Y + 8f, rightAreaWidth, 36f);
            if (hasPercent)
                DrawText(g, d.Percent.Value + "%", d.Percent.Value >= 100 ? _percentFullFont : _percentFont,
                    levelColor, percentRect, _right);
            else DrawText(g, "—", _percentEmptyFont, _theme.TextMuted, percentRect, _right);
            RectangleF bar = new RectangleF(rightEdge - rightAreaWidth, card.Y + 52f, rightAreaWidth, 6f);
            GraphicsUtil.FillRounded(g, _theme.Track, bar, 3f);
            if (hasPercent)
            {
                float fraction = Math.Max(0f, Math.Min(1f, d.Percent.Value / 100f));
                if (fraction > 0f)
                {
                    float width = Math.Max(bar.Height, bar.Width * fraction);
                    GraphicsUtil.FillRounded(g, levelColor, new RectangleF(bar.X, bar.Y, Math.Min(bar.Width, width), bar.Height), 3f);
                }
            }
        }

        private static string ShortTransport(BatteryDevice d)
        {
            string t = d.Transport ?? "";
            if (t.IndexOf("2.4G", StringComparison.OrdinalIgnoreCase) >= 0) return "2.4G";
            if (t.IndexOf("Logitech", StringComparison.OrdinalIgnoreCase) >= 0) return "Logi";
            if (t.IndexOf("USB", StringComparison.OrdinalIgnoreCase) >= 0) return "USB";
            if (t.IndexOf("Razer", StringComparison.OrdinalIgnoreCase) >= 0) return "Razer";
            return t;
        }

        private static string BuildSubtitle(BatteryDevice d)
        {
            string tag = ShortTransport(d);
            string status = (d.StatusLine ?? "").Trim();
            if (tag.Length > 0 && status.Length > 0) return tag + " · " + status;
            return tag.Length > 0 ? tag : status;
        }

        private void DrawEmptyState(Graphics g, LogicalLayout layout)
        {
            float cx = LogicalWidth / 2f, top = ListTop;
            using (SolidBrush soft = new SolidBrush(_theme.AccentSoft))
                g.FillEllipse(soft, new RectangleF(cx - 34f, top + 22f, 68f, 68f));
            VectorIcons.DrawAppGlyph(g, new RectangleF(cx - 19f, top + 37f, 38f, 38f), false);
            string title, line1, line2;
            string hint = "已支持 Razer、Logitech、VXE / VGN / ATK 等 2.4G 设备";
            if (_scanning && _lastScanCompletedUtcTicks == 0)
            {
                title = "正在查找 2.4G 设备";
                line1 = "正在读取无线接收器和设备电量，请稍候。";
                line2 = "";
            }
            else if (!string.IsNullOrEmpty(_errorText))
            {
                title = "刷新遇到问题";
                line1 = Truncate(_errorText, 34);
                line2 = "请点击右下角“立即刷新”重试。";
            }
            else
            {
                title = "没有发现可读取的设备";
                line1 = "请确认 2.4G USB 接收器已插入，";
                line2 = "并且无线鼠标或键盘已开启。";
            }
            DrawText(g, title, _emptyTitleFont, _theme.TextPrimary, new RectangleF(20f, top + 101f, LogicalWidth - 40f, 26f), _center);
            DrawText(g, line1, _emptyBodyFont, _theme.TextSecondary, new RectangleF(20f, top + 131f, LogicalWidth - 40f, 20f), _center);
            DrawText(g, line2, _emptyBodyFont, _theme.TextSecondary, new RectangleF(20f, top + 151f, LogicalWidth - 40f, 20f), _center);
            DrawText(g, hint, _emptyHintFont, _theme.TextMuted, new RectangleF(10f, top + 186f, LogicalWidth - 20f, 20f), _center);
        }

        private static string Truncate(string text, int maxLength)
        {
            if (string.IsNullOrEmpty(text)) return "";
            text = text.Replace("\r", " ").Replace("\n", " ").Trim();
            if (text.Length <= maxLength) return text;
            return text.Substring(0, Math.Max(0, maxLength - 1)) + "…";
        }

        private void DrawFooter(Graphics g, LogicalLayout layout)
        {
            using (Pen divider = new Pen(_theme.Divider, 1f))
                g.DrawLine(divider, Pad, layout.FooterTop - 10f, LogicalWidth - Pad, layout.FooterTop - 10f);
            string footerText;
            if (_scanning) footerText = "正在刷新…";
            else if (!string.IsNullOrEmpty(_errorText)) footerText = "上次刷新遇到问题";
            else if (_lastScanCompletedUtcTicks > 0)
            {
                DateTime local = new DateTime(_lastScanCompletedUtcTicks, DateTimeKind.Utc).ToLocalTime();
                footerText = "更新于 " + local.ToString("HH:mm");
            }
            else footerText = "准备就绪";
            DrawText(g, footerText, _footerFont, _theme.TextSecondary,
                new RectangleF(Pad, layout.FooterTop, LogicalWidth - Pad * 2f - 112f, FooterButtonHeight), _left);
            RectangleF button = layout.RefreshRect;
            Color bg = _scanning ? _theme.ButtonDisabledBg : (_hot == HotPart.Refresh ? _theme.AccentHover : _theme.Accent);
            GraphicsUtil.FillRounded(g, bg, button, FooterButtonHeight / 2f);
            Color fg = _scanning ? _theme.ButtonDisabledText : Color.White;
            VectorIcons.DrawRefresh(g, button.X + 21f, button.Y + button.Height / 2f, 6f, _scanning ? _spin : 0f, fg, 1.75f);
            DrawText(g, _scanning ? "刷新中" : "立即刷新", _refreshFont, fg,
                new RectangleF(button.X + 34f, button.Y, button.Width - 42f, button.Height), _left);
        }

        private static void DrawText(Graphics g, string text, Font font, Color color, RectangleF rect, StringFormat format)
        {
            if (string.IsNullOrEmpty(text)) return;
            using (SolidBrush brush = new SolidBrush(color)) g.DrawString(text, font, brush, rect, format);
        }
    }
}
