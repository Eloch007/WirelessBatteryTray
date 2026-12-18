using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace WirelessBatteryTray
{
    /// <summary>
    /// The whole UI in one lightweight Win32 window: notification-area icon, native popup menu,
    /// custom-drawn battery panel, timers and the background scan coordinator. No WinForms.
    /// </summary>
    internal sealed class TrayWindow : IDisposable
    {
        private const string WindowClassName = "WirelessBatteryTray.Window.v2";
        private const int FirstTrayIconId = 1;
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
        private const float CornerRadius = 27.5f;

        private enum HotPart { None, Close, Refresh, Settings }

        private struct LogicalLayout
        {
            public RectangleF CloseRect;
            public RectangleF RefreshRect;
            public RectangleF SettingsRect;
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
        private Font _gearFont;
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
        private readonly TrayMenuWindow _trayMenu;

        private IntPtr _hwnd;
        private readonly Dictionary<int, Icon> _trayIcons = new Dictionary<int, Icon>();
        private readonly HashSet<int> _pendingTrayPromotions = new HashSet<int>();
        private UiTheme _theme;
        private HotPart _hot;
        private float _scroll;
        private float _spin;
        private bool _showAnimating;
        private int _showAnimStart;
        private const int ShowAnimDurationMs = 260;
        private bool _hideAnimating;
        private int _hideAnimStart;
        private const int HideAnimDurationMs = 180;
        private const int SwitchShowDelayMs = 60;
        private const int SwitchShowDurationMs = 220;
        private const int SwitchHideDurationMs = 160;
        private float _showSlideX;
        private float _hideSlideX;
        private bool _fineTimerActive;
        private readonly FrameTicker _frameTicker = new FrameTicker(TimerAnim);
        private bool _isVisible;
        private bool _scanning;
        private bool _scanQueued;
        private bool _exiting;
        private bool _lastScanManual;
        private bool _trackingMouse;
        private Bitmap _backdropBlur;
        private Bitmap _settingsBackdropForSwitch;
        private Bitmap _panelBackdropForReturn;
        private Bitmap _surface;
        private Graphics _surfaceGraphics;
        private Bitmap _roundedMask;
        private IntPtr _layeredBitmap;
        private bool _layeredErrorLogged;
        private int _winWidth;
        private int _winHeight;
        private int _panelLeft;
        private int _panelTop;
        private int _lastAutoHideTick;
        private int _lastMenuTick;
        private int _lastScanAttemptTick;
        private int _lastErrorReportTick;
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

            _hwnd = Win32.CreateWindowExW(Win32.WS_EX_TOPMOST | Win32.WS_EX_LAYERED, WindowClassName, "无线设备电量",
                Win32.WS_POPUP, 0, 0, 10, 10, IntPtr.Zero, IntPtr.Zero, _hInstance, IntPtr.Zero);
            if (_hwnd == IntPtr.Zero)
                throw new InvalidOperationException("无法创建托盘窗口（Win32 错误 " + Marshal.GetLastWin32Error() + "）。");
            _trayMenu = new TrayMenuWindow(_hwnd, HandleTrayMenuCommand);

            _theme = UiTheme.Current;
            UpdateBoundsForContent(false);
            ApplyWindowShape();
            UpdateTrayVisual();
            Win32.SetTimer(_hwnd, TimerScan, (uint)_scanIntervalMs, IntPtr.Zero);
            Logger.Info("启动：数据目录=" + AppSettings.DataDirectory + "，设备缓存 " +
                _devices.Count + " 项，刷新间隔 " + _settings.RefreshSeconds + " 秒。");
            if (!_settings.ShownTrayTip)
            {
                _settings.ShownTrayTip = true;
                _settings.Save();
                ShowBalloonTip("无线设备电量",
                    "每台受支持的设备会在任务栏显示独立图标。如果看不到某个设备图标，请点开右下角的 ^，" +
                    "在 设置 → 个性化 → 任务栏 → 其他系统托盘图标 中启用对应图标。");
            }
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
            // No CS_DROPSHADOW: on a per-pixel-alpha layered window the legacy class shadow
            // is drawn as an extra rectangular outline outside the rounded glass surface.
            wc.style = Win32.CS_HREDRAW | Win32.CS_VREDRAW;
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
            try { _gearFont = new Font("Segoe UI Symbol", 20f, FontStyle.Regular, GraphicsUnit.Pixel); }
            catch { _gearFont = null; }
            _emptyTitleFont = new Font(family, 17f, FontStyle.Bold, GraphicsUnit.Pixel);
            _emptyBodyFont = new Font(family, 12f, FontStyle.Regular, GraphicsUnit.Pixel);
            _emptyHintFont = new Font(family, 11f, FontStyle.Regular, GraphicsUnit.Pixel);
            _left = MakeFormat(StringAlignment.Near);
            _center = MakeFormat(StringAlignment.Center);
            _right = MakeFormat(StringAlignment.Far);
        }

        private void EnsureFonts()
        {
            if (_titleFont == null) InitFonts();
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
                    UpdateTrayVisual();
                    return IntPtr.Zero;
                }
                if (msg == CallbackMessage)
                {
                    HandleTrayMessage(wParam.ToInt64(), lParam.ToInt64());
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
                        if (_hot == HotPart.Close || _hot == HotPart.Settings ||
                            (_hot == HotPart.Refresh && !_scanning))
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
                if (unchecked((uint)(Environment.TickCount - _lastErrorReportTick)) > 60000)
                {
                    _lastErrorReportTick = Environment.TickCount;
                    ErrorReport.Write("ui-message", ex, "Message: 0x" + msg.ToString("X4"));
                }
            }
            return Win32.DefWindowProcW(hwnd, msg, wParam, lParam);
        }

        private void Paint(IntPtr hwnd)
        {
            Win32.PAINTSTRUCT ps = new Win32.PAINTSTRUCT();
            ps.rgbReserved = new byte[32];
            IntPtr hdc = Win32.BeginPaint(hwnd, out ps);
            // The window is layered; RedrawLayered pushes the whole antialiased surface with
            // UpdateLayeredWindow. WM_PAINT only needs to validate the invalid area.
            if (hdc != IntPtr.Zero) Win32.EndPaint(hwnd, ref ps);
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
                if (_isVisible && _hideAnimating)
                {
                    if (HideAnimationProgress() >= 1f) { FinishHide(); return; }
                    PushLayeredSurface();
                }
                else if (_isVisible && (_scanning || _showAnimating))
                {
                    bool wasAnimating = _showAnimating;
                    if (_scanning) _spin = (_spin + 15f) % 360f;
                    if (_showAnimating && ShowAnimationProgress() >= 1f) _showAnimating = false;
                    if (_showAnimating || !_scanning)
                    {
                        // The surface itself has not changed: just re-submit it with the next
                        // opacity/slide values instead of re-rendering the whole panel at 30fps.
                        PushLayeredSurface();
                    }
                    else
                    {
                        Invalidate();
                    }
                    if (!_showAnimating && !_scanning) Win32.KillTimer(_hwnd, TimerAnim);
                    if (wasAnimating && !_showAnimating)
                    {
                        UpdateAnimTimer(); // return to the 33 ms spinner cadence (or stop it)
                        TrimMemory();
                    }
                }
                else
                {
                    _showAnimating = false;
                    Win32.KillTimer(_hwnd, TimerAnim);
                }
            }
        }

        private void UpdateAnimTimer()
        {
            if (_hwnd == IntPtr.Zero) return;
            bool animating = _isVisible && (_hideAnimating || _showAnimating);
            if (animating && !_fineTimerActive)
            {
                try { Win32.timeBeginPeriod(1); } catch { }
                _fineTimerActive = true;
            }
            else if (!animating && _fineTimerActive)
            {
                try { Win32.timeEndPeriod(1); } catch { }
                _fineTimerActive = false;
            }
            if (animating)
            {
                // USER timers remain capped around 15.6 ms even after timeBeginPeriod(1);
                // let the frame ticker post the same WM_TIMER messages at ~8 ms instead.
                Win32.KillTimer(_hwnd, TimerAnim);
                _frameTicker.Start(_hwnd);
            }
            else
            {
                _frameTicker.Stop();
                if (_isVisible && _scanning) Win32.SetTimer(_hwnd, TimerAnim, 33u, IntPtr.Zero);
                else { Win32.KillTimer(_hwnd, TimerAnim); _spin = 0f; }
            }
        }

        private float ShowAnimationProgress()
        {
            if (!_showAnimating) return 1f;
            if (_showAnimStart == 0) return 0f;
            uint elapsed = unchecked((uint)(Environment.TickCount - _showAnimStart));
            if (_showSlideX != 0f)
            {
                // Hand-off on a view switch: let the outgoing view clear first. The
                // incoming view starts after a short stagger and still finishes by ~280 ms.
                if (elapsed <= SwitchShowDelayMs) return 0f;
                elapsed -= SwitchShowDelayMs;
                if (elapsed >= SwitchShowDurationMs) return 1f;
                float switched = elapsed / (float)SwitchShowDurationMs;
                float switchedInv = 1f - switched;
                return 1f - switchedInv * switchedInv * switchedInv;
            }
            if (elapsed >= ShowAnimDurationMs) return 1f;
            float t = elapsed / (float)ShowAnimDurationMs;
            // Ease-out cubic: reacts immediately on the first frame, then settles softly.
            // Snappier than smoothstep while keeping the same 260 ms duration.
            float inv = 1f - t;
            return 1f - inv * inv * inv;
        }

        private float HideAnimationProgress()
        {
            if (!_hideAnimating) return 0f;
            uint elapsed = unchecked((uint)(Environment.TickCount - _hideAnimStart));
            if (_hideSlideX != 0f)
            {
                // Switch-out is a fast ease-out so the old text is mostly gone by the time
                // the incoming view starts; a normal close keeps its slower ease-in.
                if (elapsed >= SwitchHideDurationMs) return 1f;
                float fast = elapsed / (float)SwitchHideDurationMs;
                float fastInv = 1f - fast;
                return 1f - fastInv * fastInv * fastInv;
            }
            if (elapsed >= HideAnimDurationMs) return 1f;
            float t = elapsed / (float)HideAnimDurationMs;
            // Ease-in for dismissal: starts gently and accelerates into the fade-out.
            return t * t;
        }

        private void Invalidate()
        {
            if (_hwnd != IntPtr.Zero && _isVisible && !_hideAnimating) RedrawLayered();
        }

        // ------------------------------------------------------------------ tray icon + menu

        private void HandleTrayMessage(long trayIconId, long lParam)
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
            if (_exiting) return;
            if (_isVisible) HidePanel(false); // do not leave a fading panel behind the menu
            _hideSlideX = 0f;
            _trayMenu.Show(BuildTrayMenuModel());
        }

        private TrayMenuModel BuildTrayMenuModel()
        {
            TrayMenuModel model = new TrayMenuModel();
            foreach (BatteryDevice device in _devices) model.Devices.Add(device.Clone());
            model.Scanning = _scanning;
            model.StartupEnabled = StartupManager.IsEnabled();
            model.HasUnsupportedReport = File.Exists(UnsupportedDeviceTracker.TextReportPath);
            model.LastScanCompletedUtcTicks = _lastScanCompletedUtcTicks;
            return model;
        }

        private void OpenSettingsFromPanel()
        {
            if (!_isVisible) return;
            // Start the settings entrance while the battery panel is still fading out. The
            // screen capture used for the glass backdrop was taken before the panel appeared,
            // so both views crossfade over the same clean desktop backdrop.
            Bitmap settingsBackdrop = null;
            if (_settingsBackdropForSwitch != null)
            {
                try { settingsBackdrop = (Bitmap)_settingsBackdropForSwitch.Clone(); } catch { }
            }
            ReleasePanelReturnBackdrop();
            if (_backdropBlur != null)
            {
                try { _panelBackdropForReturn = (Bitmap)_backdropBlur.Clone(); } catch { }
            }
            _hideSlideX = -18f;
            _trayMenu.Show(BuildTrayMenuModel(), 22f, settingsBackdrop);
            if (_isVisible && !_hideAnimating) HidePanel();
            _lastAutoHideTick = Environment.TickCount;
        }

        private void HandleTrayMenuCommand(TrayMenuCommand command)
        {
            if (command == TrayMenuCommand.OpenPanel)
            {
                Bitmap prepared = _panelBackdropForReturn;
                _panelBackdropForReturn = null;
                ShowPanel(true, -22f, prepared);
            }
            else if (command == TrayMenuCommand.Refresh) BeginScan(true);
            else if (command == TrayMenuCommand.ToggleAutoStart) ToggleAutoStart();
            else if (command == TrayMenuCommand.ViewUncoveredLog) OpenUnsupportedReport();
            else if (command == TrayMenuCommand.GenerateErrorReport) ExportErrorReport();
            else if (command == TrayMenuCommand.Exit) ExitApplication();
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

        private void ExportErrorReport()
        {
            System.Text.StringBuilder details = new System.Text.StringBuilder();
            details.AppendLine("panel visible: " + _isVisible);
            details.AppendLine("scanning: " + _scanning);
            details.AppendLine("devices: " + _devices.Count);
            foreach (BatteryDevice d in _devices)
            {
                details.AppendLine("- " + d.Name + " | " + d.Kind + " | online=" + d.Online +
                    " | percent=" + (d.Percent.HasValue ? d.Percent.Value.ToString() : "--") +
                    " | charging=" + d.Charging + " | " + (d.StatusLine ?? ""));
            }
            if (!string.IsNullOrEmpty(_lastLoggedSummary)) details.AppendLine("last scan: " + _lastLoggedSummary);
            string path = ErrorReport.Write("manual", null, details.ToString());
            if (path == null)
            {
                MessageBoxW(_hwnd, "无法生成错误报告。请检查数据目录是否可写：\n" + AppSettings.DataDirectory,
                    "生成错误报告", 0x30);
                return;
            }
            MessageBoxW(_hwnd, "错误报告已生成：\n\n" + path + "\n\n已将报告所在位置在资源管理器中打开。",
                "生成错误报告", 0x40);
            try
            {
                Process.Start(new ProcessStartInfo("explorer.exe", "/select,\"" + path + "\"") { UseShellExecute = true });
            }
            catch (Exception ex) { Logger.Error("无法打开错误报告位置。", ex); }
        }

        private void UpdateTrayVisual()
        {
            if (_hwnd == IntPtr.Zero) return;
            int desired;
            if (_devices.Count == 0)
            {
                desired = 1;
                UpdateTrayIcon(FirstTrayIconId, TrayIconFactory.CreateFallback(),
                    _scanning ? "无线设备电量 · 正在读取 2.4G 设备…" : "无线设备电量 · 未发现受支持的 2.4G 设备");
            }
            else
            {
                // One ring icon per device. Its outer ring shows the battery level and its
                // centre contains the device glyph; the exact value is in the tooltip/panel.
                desired = _devices.Count;
                for (int i = 0; i < _devices.Count; i++)
                {
                    BatteryDevice d = _devices[i];
                    bool live = d.Online && d.Percent.HasValue;
                    UpdateTrayIcon(FirstTrayIconId + i,
                        TrayIconFactory.Create(d.Kind, d.Percent, live, d.Charging, _theme.IsDark),
                        BuildDeviceTooltip(d));
                }
            }
            RemoveTrayIconsAbove(desired);
            PromotePendingTrayIcons();
        }

        private void UpdateTrayIcon(int id, Icon newIcon, string tip)
        {
            bool existed = _trayIcons.ContainsKey(id);
            Win32.NOTIFYICONDATA data = Win32.NewNotifyIconData();
            data.hWnd = _hwnd; data.uID = (uint)id;
            data.uFlags = Win32.NIF_ICON | Win32.NIF_TIP;
            data.hIcon = newIcon.Handle;
            data.szTip = Trim125(tip);
            bool ok = false;
            if (existed)
            {
                ok = Win32.Shell_NotifyIconW(Win32.NIM_MODIFY, ref data);
            }
            if (!ok)
            {
                // Also covers Explorer restarts: modify fails for icons the new shell doesn't know.
                data.uFlags = Win32.NIF_MESSAGE | Win32.NIF_ICON | Win32.NIF_TIP;
                data.uCallbackMessage = CallbackMessage;
                ok = Win32.Shell_NotifyIconW(Win32.NIM_ADD, ref data);
            }
            if (ok)
            {
                Icon old;
                if (_trayIcons.TryGetValue(id, out old) && old != null) old.Dispose();
                _trayIcons[id] = newIcon;
                if (!existed) _pendingTrayPromotions.Add(id);
            }
            else
            {
                newIcon.Dispose();
                if (!existed)
                    Logger.Info("托盘图标暂时无法加入资源管理器（可能正在重启）：" + Marshal.GetLastWin32Error());
            }
        }

        private void RemoveTrayIconsAbove(int count)
        {
            List<int> extra = new List<int>();
            foreach (int id in _trayIcons.Keys) if (id > count) extra.Add(id);
            foreach (int id in extra)
            {
                Win32.NOTIFYICONDATA data = Win32.NewNotifyIconData();
                data.hWnd = _hwnd; data.uID = (uint)id;
                Win32.Shell_NotifyIconW(Win32.NIM_DELETE, ref data);
                Icon icon;
                if (_trayIcons.TryGetValue(id, out icon) && icon != null)
                {
                    try { icon.Dispose(); } catch { }
                }
                _trayIcons.Remove(id);
                _pendingTrayPromotions.Remove(id);
            }
        }

        // Windows 11 puts newly added tray icons in the overflow flyout by default. The Shell
        // records the user's choice for each UID in NotifyIconSettings; mark a device icon as
        // promoted once, when it is first created, so per-device icons appear directly on the
        // taskbar. An explicit IsPromoted=0 (the user disabled it) is left untouched.
        private void PromotePendingTrayIcons()
        {
            if (_pendingTrayPromotions.Count == 0) return;
            try
            {
                string exePath = Path.GetFullPath(Assembly.GetExecutingAssembly().Location);
                using (RegistryKey settings = Registry.CurrentUser.OpenSubKey(
                    @"Control Panel\NotifyIconSettings", true))
                {
                    if (settings == null) return;
                    foreach (string subName in settings.GetSubKeyNames())
                    {
                        using (RegistryKey sub = settings.OpenSubKey(subName, true))
                        {
                            if (sub == null) continue;
                            string registeredPath = sub.GetValue("ExecutablePath") as string;
                            if (string.IsNullOrEmpty(registeredPath)) continue;
                            try
                            {
                                if (!string.Equals(Path.GetFullPath(registeredPath), exePath,
                                        StringComparison.OrdinalIgnoreCase)) continue;
                            }
                            catch { continue; }
                            int uid;
                            try { uid = Convert.ToInt32(sub.GetValue("UID")); }
                            catch { continue; }
                            if (!_pendingTrayPromotions.Contains(uid)) continue;
                            try
                            {
                                object promoted = sub.GetValue("IsPromoted");
                                if (promoted == null)
                                    sub.SetValue("IsPromoted", 1, RegistryValueKind.DWord);
                            }
                            catch { }
                            _pendingTrayPromotions.Remove(uid);
                        }
                    }
                }
            }
            catch { }
        }

        private void ShowBalloonTip(string title, string text)
        {
            if (_hwnd == IntPtr.Zero || _trayIcons.Count == 0) return;
            int firstId = FirstTrayIconId;
            if (!_trayIcons.ContainsKey(firstId))
            {
                foreach (int id in _trayIcons.Keys) { firstId = id; break; }
            }
            Win32.NOTIFYICONDATA data = Win32.NewNotifyIconData();
            data.hWnd = _hwnd; data.uID = (uint)firstId;
            data.uFlags = Win32.NIF_INFO;
            data.szInfoTitle = title.Length > 60 ? title.Substring(0, 60) : title;
            data.szInfo = text.Length > 250 ? text.Substring(0, 250) : text;
            data.dwInfoFlags = Win32.NIIF_INFO;
            data.uVersion = 8000;
            Win32.Shell_NotifyIconW(Win32.NIM_MODIFY, ref data);
        }

        private void RemoveTrayIcon()
        {
            foreach (int id in new List<int>(_trayIcons.Keys))
            {
                if (_hwnd != IntPtr.Zero)
                {
                    Win32.NOTIFYICONDATA data = Win32.NewNotifyIconData();
                    data.hWnd = _hwnd; data.uID = (uint)id;
                    Win32.Shell_NotifyIconW(Win32.NIM_DELETE, ref data);
                }
                Icon icon;
                if (_trayIcons.TryGetValue(id, out icon) && icon != null)
                {
                    try { icon.Dispose(); } catch { }
                }
            }
            _trayIcons.Clear();
            _pendingTrayPromotions.Clear();
        }

        private static string Trim125(string text)
        {
            if (text == null) return "";
            return text.Length <= 125 ? text : text.Substring(0, 124) + "…";
        }

        private static string BuildDeviceTooltip(BatteryDevice d)
        {
            string text = string.IsNullOrWhiteSpace(d.Name) ? "无线设备" : d.Name.Trim();
            if (d.Percent.HasValue) text += " · " + d.Percent.Value + "%";
            if (d.Charging) text += " · 充电中";
            else if (d.Online) text += " · 已连接";
            else if (d.Percent.HasValue) text += " · 上次读数";
            else if (!string.IsNullOrWhiteSpace(d.StatusLine)) text += " · " + d.StatusLine.Trim();
            return Trim125(text);
        }

        // ------------------------------------------------------------------ show / hide / layout

        private void ShowPanel(bool force, float horizontalSlide = 0f, Bitmap preparedBackdrop = null)
        {
            if (!force && (uint)(Environment.TickCount - _lastAutoHideTick) < 350) return;
            // The single-instance launcher broadcasts ShowPanel four times. Once the panel is
            // already visible, extra copies must not restart the entrance animation.
            if (_isVisible) return;
            if (_trayMenu.IsVisible) _trayMenu.Hide();
            _showSlideX = horizontalSlide;
            _hideSlideX = 0f;
            _theme = UiTheme.Current;
            EnsureFonts();
            ApplyWindowShape();
            Win32.POINT pt;
            Win32.GetCursorPos(out pt);
            IntPtr monitor = Win32.MonitorFromPoint(pt, Win32.MONITOR_DEFAULTTONEAREST);
            float s = DpiScale;
            LogicalLayout layout = GetLayout();
            _winWidth = (int)Math.Round(LogicalWidth * s);
            _winHeight = (int)Math.Round((layout.FooterTop + FooterButtonHeight + BottomPad) * s);
            PositionForMonitor(monitor, _winWidth, _winHeight);
            // Capture what is actually behind the hidden panel just before it appears. This
            // gives the frosted-glass backdrop its live desktop/window colour on every show.
            if (!_isVisible)
            {
                if (preparedBackdrop != null)
                {
                    ReleaseBackdrop();
                    _backdropBlur = preparedBackdrop;
                    preparedBackdrop = null;
                }
                else
                {
                    if (preparedBackdrop != null) preparedBackdrop.Dispose();
                    ReleasePanelReturnBackdrop();
                    CaptureBackdrop();
                    CaptureSettingsBackdropForSwitch();
                }
                _showAnimating = true;
                _showAnimStart = 0; // start the clock only once the window is visible
            }
            _isVisible = true;
            _hot = HotPart.None;
            _trackingMouse = false;
            _scroll = ClampScroll(_scroll);
            RedrawLayered();
            Win32.ShowWindow(_hwnd, Win32.SW_SHOW);
            Win32.SetForegroundWindow(_hwnd);
            Win32.BringWindowToTop(_hwnd);
            ApplyWindowShape();
            if (_showAnimating)
            {
                // The surface was rendered while hidden at progress 0. Count real time only
                // after the window is on screen, so the first frame never jumps ahead.
                _showAnimStart = Environment.TickCount;
                PushLayeredSurface();
            }
            UpdateAnimTimer();
            if (!_scanning && unchecked((uint)(Environment.TickCount - _lastScanAttemptTick)) > 8000)
                BeginScan(false);
        }

        private void HidePanel()
        {
            HidePanel(true);
        }

        private void HidePanel(bool animate)
        {
            if (!_isVisible) return;
            if (_hideAnimating)
            {
                if (animate) return;
                FinishHide();
                return;
            }
            _hot = HotPart.None;
            // A normal close fades out and slides a few pixels down. If the user closes during
            // the entrance animation, or there is no rendered surface yet, finish immediately.
            if (animate && _surface != null && !_showAnimating)
            {
                _hideAnimating = true;
                _hideAnimStart = Environment.TickCount;
                UpdateAnimTimer();
                PushLayeredSurface();
                return;
            }
            FinishHide();
        }

        private void FinishHide()
        {
            if (!_isVisible && !_hideAnimating) return;
            _isVisible = false;
            _showAnimating = false;
            _hideAnimating = false;
            _hot = HotPart.None;
            Win32.ShowWindow(_hwnd, Win32.SW_HIDE);
            ReleaseRenderResources();
            UpdateAnimTimer();
            _hideSlideX = 0f;
            // During a crossfade the settings view is still animating; do not run a forced
            // GC there or the tail of its entrance loses frames.
            if (!_trayMenu.IsVisible)
            {
                ReleaseSettingsBackdropForSwitch();
                ReleasePanelReturnBackdrop();
                TrimMemory();
            }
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
            _panelLeft = x;
            _panelTop = y;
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
            // We shape the window from the antialiased alpha surface (UpdateLayeredWindow),
            // not from a binary window region, so let DWM keep the outer bounds square.
            int preference = Win32.DWMWCP_DONOTROUND;
            try { Win32.DwmSetWindowAttribute(_hwnd, Win32.DWM_WINDOW_CORNER_PREFERENCE, ref preference, 4); }
            catch { }
        }

        // ------------------------------------------------------------------ mouse

        private static Point PointFromLParam(IntPtr lParam)
        {
            long v = lParam.ToInt64();
            return new Point((short)(v & 0xFFFF), (short)((v >> 16) & 0xFFFF));
        }

        private void OnMouseMove(IntPtr lParam)
        {
            if (_hideAnimating) return;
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
            if (_hideAnimating) return;
            Point p = PointFromLParam(lParam);
            HotPart part = HitTest(p.X, p.Y);
            _hot = part;
            if (part == HotPart.Close) { HidePanel(); return; }
            if (part == HotPart.Settings) { OpenSettingsFromPanel(); return; }
            if (part == HotPart.Refresh && !_scanning) BeginScan(true);
        }

        private void OnMouseWheel(IntPtr wParam)
        {
            if (_hideAnimating) return;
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
            if (layout.SettingsRect.Contains(p)) return HotPart.Settings;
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
            UpdateTrayVisual();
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
            UpdateTrayVisual();
            if (_isVisible) Invalidate();
            if (_scanQueued)
            {
                _scanQueued = false;
                BeginScan(false);
            }
            else if (!_isVisible)
            {
                // A background scan allocates fresh device/display lists. When the panel is
                // hidden, trim them again so idle memory stays low after the scan completes.
                TrimMemory();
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
            try { _trayMenu.Dispose(); } catch { }
            try { _frameTicker.Dispose(); } catch { }
            if (_fineTimerActive)
            {
                try { Win32.timeEndPeriod(1); } catch { }
                _fineTimerActive = false;
            }
            try { if (!_exiting && _hwnd != IntPtr.Zero) { RemoveTrayIcon(); Win32.DestroyWindow(_hwnd); } } catch { }
            _hwnd = IntPtr.Zero;
            try
            {
                foreach (Icon icon in _trayIcons.Values) { if (icon != null) icon.Dispose(); }
                _trayIcons.Clear();
            }
            catch { }
            try { _lifetimeCts.Dispose(); } catch { }
            ReleaseRenderResources();
            ReleaseSettingsBackdropForSwitch();
            ReleasePanelReturnBackdrop();
            DisposeFonts();
            if (_classAtom != 0) { try { Win32.UnregisterClassW(WindowClassName, _hInstance); } catch { } }
        }

        private void DisposeFonts()
        {
            Font[] fonts = { _titleFont, _headerSubFont, _nameFont, _statusFont, _percentFont, _percentFullFont, _percentEmptyFont,
                _footerFont, _refreshFont, _gearFont, _emptyTitleFont, _emptyBodyFont, _emptyHintFont };
            foreach (Font f in fonts) { if (f != null) try { f.Dispose(); } catch { } }
            StringFormat[] formats = { _left, _center, _right };
            foreach (StringFormat f in formats) { if (f != null) try { f.Dispose(); } catch { } }
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int MessageBoxW(IntPtr hWnd, string text, string caption, uint type);

        /// <summary>
        /// Snapshot the screen behind the (still hidden) panel and blur it. Keeping the blurred
        /// snapshot as an opaque client-side layer works on plain GDI windows and older Windows
        /// versions as well, unlike layered-window-only acrylic APIs.
        /// </summary>
        private void CaptureBackdrop()
        {
            ReleaseBackdrop();
            try
            {
                Win32.RECT rect;
                if (!Win32.GetWindowRect(_hwnd, out rect)) return;
                int w = rect.Right - rect.Left;
                int h = rect.Bottom - rect.Top;
                if (w < 16 || h < 16) return;
                using (Bitmap raw = new Bitmap(w, h, PixelFormat.Format32bppArgb))
                {
                    using (Graphics g = Graphics.FromImage(raw))
                        g.CopyFromScreen(rect.Left, rect.Top, 0, 0, new Size(w, h));
                    int radius = Math.Max(6, (int)Math.Round(36f * DpiScale));
                    _backdropBlur = BlurBackdrop(raw, radius);
                }
            }
            catch (Exception ex)
            {
                ReleaseBackdrop();
                Logger.Info("无法捕获面板背景，使用纯色回退：" + ex.Message);
            }
        }

        private void ReleaseBackdrop()
        {
            Bitmap old = _backdropBlur;
            _backdropBlur = null;
            if (old != null) { try { old.Dispose(); } catch { } }
        }

        /// <summary>
        /// Pre-capture the settings view's glass backdrop while the panel is still hidden.
        /// Capturing later (after the panel becomes visible) would include the panel itself
        /// in Graphics.CopyFromScreen and leave a ghost of the previous view after a switch.
        /// </summary>
        private void CaptureSettingsBackdropForSwitch()
        {
            ReleaseSettingsBackdropForSwitch();
            try
            {
                Size size = TrayMenuWindow.GetMenuPixelSize(_devices.Count, DpiScale);
                int x = _panelLeft + _winWidth - size.Width;
                int y = _panelTop + _winHeight - size.Height;
                using (Bitmap raw = new Bitmap(size.Width, size.Height, PixelFormat.Format32bppArgb))
                {
                    using (Graphics g = Graphics.FromImage(raw))
                        g.CopyFromScreen(x, y, 0, 0, size);
                    int radius = Math.Max(6, (int)Math.Round(36f * DpiScale));
                    _settingsBackdropForSwitch = BlurBackdrop(raw, radius);
                }
            }
            catch (Exception ex)
            {
                ReleaseSettingsBackdropForSwitch();
                Logger.Info("无法预捕获设置界面背景，使用现场捕获回退：" + ex.Message);
            }
        }

        private void ReleaseSettingsBackdropForSwitch()
        {
            Bitmap old = _settingsBackdropForSwitch;
            _settingsBackdropForSwitch = null;
            if (old != null) { try { old.Dispose(); } catch { } }
        }

        private void ReleasePanelReturnBackdrop()
        {
            Bitmap old = _panelBackdropForReturn;
            _panelBackdropForReturn = null;
            if (old != null) { try { old.Dispose(); } catch { } }
        }

        private static Bitmap BlurBackdrop(Bitmap source, int radius)
        {
            int w = source.Width, h = source.Height, count = w * h;
            Rectangle all = new Rectangle(0, 0, w, h);
            int[] pixels = new int[count];
            BitmapData data = source.LockBits(all, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try { Marshal.Copy(data.Scan0, pixels, 0, count); }
            finally { source.UnlockBits(data); }

            int[] temp = new int[count];
            for (int pass = 0; pass < 5; pass++)
            {
                BlurHorizontal(pixels, temp, w, h, radius);
                BlurVertical(temp, pixels, w, h, radius);
            }

            Bitmap blurred = new Bitmap(w, h, PixelFormat.Format32bppArgb);
            BitmapData outData = blurred.LockBits(all, ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
            try { Marshal.Copy(pixels, 0, outData.Scan0, count); }
            finally { blurred.UnlockBits(outData); }
            return blurred;
        }

        // Three separable box-blur passes give a fast, smooth approximation of a Gaussian blur.
        private static void BlurHorizontal(int[] src, int[] dst, int w, int h, int r)
        {
            int window = r * 2 + 1;
            Parallel.For(0, h, y =>
            {
                int row = y * w, sa = 0, sr = 0, sg = 0, sb = 0;
                for (int k = -r; k <= r; k++)
                {
                    int p = src[row + Math.Max(0, Math.Min(w - 1, k))];
                    sa += (p >> 24) & 255; sr += (p >> 16) & 255;
                    sg += (p >> 8) & 255; sb += p & 255;
                }
                for (int x = 0; x < w; x++)
                {
                    dst[row + x] = ((sa / window) << 24) | ((sr / window) << 16) |
                        ((sg / window) << 8) | (sb / window);
                    int outgoing = src[row + Math.Max(0, x - r)];
                    int incoming = src[row + Math.Min(w - 1, x + r + 1)];
                    sa += ((incoming >> 24) & 255) - ((outgoing >> 24) & 255);
                    sr += ((incoming >> 16) & 255) - ((outgoing >> 16) & 255);
                    sg += ((incoming >> 8) & 255) - ((outgoing >> 8) & 255);
                    sb += (incoming & 255) - (outgoing & 255);
                }
            });
        }

        private static void BlurVertical(int[] src, int[] dst, int w, int h, int r)
        {
            int window = r * 2 + 1;
            Parallel.For(0, w, x =>
            {
                int sa = 0, sr = 0, sg = 0, sb = 0;
                for (int k = -r; k <= r; k++)
                {
                    int p = src[Math.Max(0, Math.Min(h - 1, k)) * w + x];
                    sa += (p >> 24) & 255; sr += (p >> 16) & 255;
                    sg += (p >> 8) & 255; sb += p & 255;
                }
                for (int y = 0; y < h; y++)
                {
                    int index = y * w + x;
                    dst[index] = ((sa / window) << 24) | ((sr / window) << 16) |
                        ((sg / window) << 8) | (sb / window);
                    int outgoing = src[Math.Max(0, y - r) * w + x];
                    int incoming = src[Math.Min(h - 1, y + r + 1) * w + x];
                    sa += ((incoming >> 24) & 255) - ((outgoing >> 24) & 255);
                    sr += ((incoming >> 16) & 255) - ((outgoing >> 16) & 255);
                    sg += ((incoming >> 8) & 255) - ((outgoing >> 8) & 255);
                    sb += (incoming & 255) - (outgoing & 255);
                }
            });
        }

        private void EnsureSurface()
        {
            if (_surface != null && _surfaceGraphics != null && _roundedMask != null &&
                _surface.Width == _winWidth && _surface.Height == _winHeight) return;
            ReleaseSurface();
            _surface = new Bitmap(_winWidth, _winHeight, PixelFormat.Format32bppPArgb);
            _surfaceGraphics = Graphics.FromImage(_surface);
            _roundedMask = BuildRoundedMask(_winWidth, _winHeight);
        }

        private Bitmap BuildRoundedMask(int w, int h)
        {
            Bitmap mask = new Bitmap(w, h, PixelFormat.Format32bppArgb);
            using (Graphics g = Graphics.FromImage(mask))
            {
                g.Clear(Color.Transparent);
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                using (GraphicsPath shape = GraphicsUtil.RoundedRect(new RectangleF(0f, 0f, w, h), CornerRadius * DpiScale))
                using (SolidBrush white = new SolidBrush(Color.White))
                    g.FillPath(white, shape);
            }
            return mask;
        }

        /// <summary>
        /// Reuse one off-screen surface (and its Graphics/mask) instead of allocating bitmaps on
        /// every hover/refresh repaint; all are disposed when the panel hides.
        /// </summary>
        private void RedrawLayered()
        {
            if (_hwnd == IntPtr.Zero || _winWidth < 1 || _winHeight < 1) return;
            try
            {
                EnsureSurface();
                Render(_surfaceGraphics);
                _surfaceGraphics.Flush();
                ApplyRoundedMask();
                DiscardLayeredBitmap();
                PushLayeredSurface();
            }
            catch (Exception ex)
            {
                Logger.Error("绘制面板失败。", ex);
            }
        }

        /// <summary>Multiply the surface alpha by an antialiased rounded-rectangle mask.</summary>
        private void ApplyRoundedMask()
        {
            if (_surface == null || _roundedMask == null) return;
            Rectangle all = new Rectangle(0, 0, _surface.Width, _surface.Height);
            BitmapData pixels = _surface.LockBits(all, ImageLockMode.ReadWrite, PixelFormat.Format32bppPArgb);
            BitmapData mask = _roundedMask.LockBits(all, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try
            {
                for (int y = 0; y < all.Height; y++)
                {
                    IntPtr pRow = IntPtr.Add(pixels.Scan0, y * pixels.Stride);
                    IntPtr mRow = IntPtr.Add(mask.Scan0, y * mask.Stride);
                    for (int x = 0; x < all.Width; x++)
                    {
                        int a = (Marshal.ReadInt32(mRow, x * 4) >> 24) & 255;
                        if (a == 255) continue;
                        if (a == 0) { Marshal.WriteInt32(pRow, x * 4, 0); continue; }
                        int p = Marshal.ReadInt32(pRow, x * 4);
                        int b = ((p & 255) * a) / 255;
                        int g = (((p >> 8) & 255) * a) / 255;
                        int r = (((p >> 16) & 255) * a) / 255;
                        Marshal.WriteInt32(pRow, x * 4, (a << 24) | (r << 16) | (g << 8) | b);
                    }
                }
            }
            finally
            {
                _surface.UnlockBits(pixels);
                _roundedMask.UnlockBits(mask);
            }
        }

        private void PushLayeredSurface()
        {
            if (_surface == null || _surfaceGraphics == null) return;
            IntPtr screen = Win32.GetDC(IntPtr.Zero);
            if (screen == IntPtr.Zero) return;
            IntPtr memoryDc = Win32.CreateCompatibleDC(screen);
            IntPtr hBitmap = IntPtr.Zero;
            IntPtr oldBitmap = IntPtr.Zero;
            try
            {
                // Reuse one HBITMAP across the animation frames; only a real content repaint
                // (RedrawLayered) creates a fresh one.
                if (_layeredBitmap == IntPtr.Zero)
                    _layeredBitmap = _surface.GetHbitmap(Color.FromArgb(0, 0, 0, 0));
                hBitmap = _layeredBitmap;
                oldBitmap = Win32.SelectObject(memoryDc, hBitmap);
                float opacityFactor;
                float slide;
                float slideX = 0f;
                if (_hideAnimating)
                {
                    float hiding = HideAnimationProgress();
                    opacityFactor = 1f - hiding;
                    if (_hideSlideX != 0f) slideX = hiding * _hideSlideX * DpiScale;
                    slide = _hideSlideX != 0f ? 0f : hiding * 5f * DpiScale;
                }
                else
                {
                    float shown = ShowAnimationProgress();
                    opacityFactor = shown;
                    if (_showSlideX != 0f) slideX = (1f - shown) * _showSlideX * DpiScale;
                    slide = _showSlideX != 0f ? 0f : (1f - shown) * 7f * DpiScale;
                }
                byte opacity = (byte)Math.Max(0, Math.Min(255, (int)Math.Round(255f * opacityFactor)));
                int slideY = (int)Math.Round(slide);
                // Always anchor to the stored final position. UpdateLayeredWindow's pptDst
                // really moves the window; deriving each frame from GetWindowRect would
                // accumulate the downward slide and leave the panel over the taskbar.
                int slideXpx = (int)Math.Round(slideX);
                Win32.POINT destination = new Win32.POINT { X = _panelLeft + slideXpx, Y = _panelTop + slideY };
                Win32.POINT sourcePoint = new Win32.POINT();
                Win32.SIZE size = new Win32.SIZE { cx = _surface.Width, cy = _surface.Height };
                Win32.BLENDFUNCTION blend = new Win32.BLENDFUNCTION
                {
                    BlendOp = Win32.AC_SRC_OVER, BlendFlags = 0,
                    SourceConstantAlpha = opacity, AlphaFormat = Win32.AC_SRC_ALPHA
                };
                bool ok = Win32.UpdateLayeredWindow(_hwnd, screen, ref destination, ref size,
                    memoryDc, ref sourcePoint, 0, ref blend, Win32.ULW_ALPHA);
                if (!ok && !_layeredErrorLogged)
                {
                    _layeredErrorLogged = true;
                    Logger.Info("更新分层窗口失败（Win32 错误 " + Marshal.GetLastWin32Error() + "）。");
                }
            }
            finally
            {
                if (oldBitmap != IntPtr.Zero) Win32.SelectObject(memoryDc, oldBitmap);
                if (memoryDc != IntPtr.Zero) Win32.DeleteDC(memoryDc);
                Win32.ReleaseDC(IntPtr.Zero, screen);
            }
        }

        private void DiscardLayeredBitmap()
        {
            IntPtr old = _layeredBitmap;
            _layeredBitmap = IntPtr.Zero;
            if (old != IntPtr.Zero) { try { Win32.DeleteObject(old); } catch { } }
        }

        private void ReleaseSurface()
        {
            DiscardLayeredBitmap();
            Graphics graphics = _surfaceGraphics;
            _surfaceGraphics = null;
            if (graphics != null) { try { graphics.Dispose(); } catch { } }
            Bitmap surface = _surface;
            _surface = null;
            if (surface != null) { try { surface.Dispose(); } catch { } }
            Bitmap mask = _roundedMask;
            _roundedMask = null;
            if (mask != null) { try { mask.Dispose(); } catch { } }
        }

        private void ReleaseRenderResources()
        {
            ReleaseBackdrop();
            ReleaseSurface();
        }

        private static void TrimMemory()
        {
            try
            {
                System.Runtime.GCSettings.LargeObjectHeapCompactionMode =
                    System.Runtime.GCLargeObjectHeapCompactionMode.CompactOnce;
                GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, true, true);
                GC.WaitForPendingFinalizers();
                GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, true, true);
            }
            catch { }
            try
            {
                Win32.SetProcessWorkingSetSize(Win32.GetCurrentProcess(), new IntPtr(-1), new IntPtr(-1));
            }
            catch { }
        }

        // ------------------------------------------------------------------ render

        private LogicalLayout GetLayout()
        {
            LogicalLayout l = new LogicalLayout();
            l.CloseRect = new RectangleF(LogicalWidth - Pad - 28f, 15f, 28f, 28f);
            l.SettingsRect = new RectangleF(LogicalWidth - Pad - 28f - 8f - 28f, 15f, 28f, 28f);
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
            g.ResetTransform();
            g.ResetClip();
            g.CompositingMode = CompositingMode.SourceOver;
            bool glass = _backdropBlur != null;
            if (glass)
            {
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.DrawImage(_backdropBlur, new Rectangle(0, 0, Math.Max(1, _winWidth), Math.Max(1, _winHeight)),
                    0, 0, _backdropBlur.Width, _backdropBlur.Height, GraphicsUnit.Pixel);
            }
            else
            {
                g.Clear(_theme.WindowBg);
            }
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            g.ScaleTransform(s, s);
            LogicalLayout layout = GetLayout();
            float logicalHeight = layout.FooterTop + FooterButtonHeight + BottomPad;
            if (glass)
            {
                // Let the blurred wallpaper show through a milky, mostly transparent tint.
                int tintAlpha = _theme.IsDark ? 126 : 58;
                using (SolidBrush tint = new SolidBrush(Color.FromArgb(tintAlpha,
                    _theme.WindowBg.R, _theme.WindowBg.G, _theme.WindowBg.B)))
                    g.FillRectangle(tint, 0f, 0f, LogicalWidth, logicalHeight);
                GraphicsUtil.DrawGlassEdge(g,
                    new RectangleF(0.5f, 0.5f, LogicalWidth - 1f, logicalHeight - 1f), CornerRadius - 0.5f, _theme.IsDark);
            }
            else
            {
                GraphicsUtil.DrawRounded(g, _theme.WindowBorder, 1f,
                    new RectangleF(0.5f, 0.5f, LogicalWidth - 1f, logicalHeight - 1f), CornerRadius - 0.5f);
            }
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
            float headerRight = layout.SettingsRect.X - 8f;
            DrawText(g, "无线设备电量", _titleFont, _theme.TextPrimary,
                new RectangleF(70f, 12f, headerRight - 70f, 28f), _left);
            DrawText(g, HeaderSubtitle(), _headerSubFont, _theme.TextSecondary,
                new RectangleF(70f, 39f, headerRight - 70f, 19f), _left);
            if (_hot == HotPart.Settings) GraphicsUtil.FillRounded(g, _theme.HoverBg, layout.SettingsRect, 9f);
            Color gearColor = _hot == HotPart.Settings ? _theme.TextPrimary : _theme.TextSecondary;
            if (_gearFont != null)
                DrawText(g, "⚙", _gearFont, gearColor, layout.SettingsRect, _center);
            else
                VectorIcons.DrawGear(g, layout.SettingsRect, gearColor, 1.8f);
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
            Color cardFill = _backdropBlur == null ? _theme.CardBg : Color.FromArgb(204, _theme.CardBg);
            GraphicsUtil.FillRounded(g, cardFill, card, 14f);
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
