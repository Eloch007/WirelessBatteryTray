using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace WirelessBatteryTray
{
    internal enum TrayMenuCommand
    {
        OpenPanel,
        Refresh,
        ToggleAutoStart,
        ViewUncoveredLog,
        GenerateErrorReport,
        Exit
    }

    internal sealed class TrayMenuModel
    {
        public List<BatteryDevice> Devices = new List<BatteryDevice>();
        public bool Scanning;
        public bool StartupEnabled;
        public bool HasUnsupportedReport;
        public long LastScanCompletedUtcTicks;
    }

    /// <summary>
    /// A small custom-drawn, per-pixel-alpha popup menu that replaces the native HMENU.
    /// It follows the same frosted-glass language as the battery panel and can show live
    /// device summaries and a real toggle switch for auto-start.
    /// </summary>
    internal sealed class TrayMenuWindow : IDisposable
    {
        private const string WindowClassName = "WirelessBatteryTray.Menu.v2";
        private const float MenuWidth = 372f;
        private const float CornerRadius = 20f;
        private const float SummaryTop = 63f;
        private static readonly TrayMenuCommand[] ItemCommands =
        {
            TrayMenuCommand.OpenPanel,
            TrayMenuCommand.Refresh,
            TrayMenuCommand.ToggleAutoStart,
            TrayMenuCommand.ViewUncoveredLog,
            TrayMenuCommand.GenerateErrorReport,
            TrayMenuCommand.Exit
        };

        private sealed class MenuLayout
        {
            public int VisibleRows;
            public float SummaryHeight;
            public float Shift;
            public float CtaTop;
            public float CtaBottom;
            public RectangleF[] Hits = new RectangleF[6];
            public bool[] Enabled = new bool[6];
            public float Height = 448f;
        }

        private readonly IntPtr _owner;
        private readonly Action<TrayMenuCommand> _onCommand;
        private readonly Win32.WndProcDelegate _wndProcDelegate;
        private readonly IntPtr _hInstance;
        private readonly ushort _classAtom;
        private IntPtr _hwnd;
        private bool _visible;
        private bool _trackingMouse;
        private int _hot = -1;
        private int _winWidth;
        private int _winHeight;
        private int _winLeft;
        private int _winTop;
        private float _scale = 1f;
        private TrayMenuModel _model;
        private MenuLayout _layout;
        private UiTheme _theme;
        private Bitmap _backdropBlur;
        private Bitmap _surface;
        private Graphics _surfaceGraphics;
        private Bitmap _roundedMask;
        private IntPtr _layeredBitmap;
        private bool _layeredErrorLogged;
        private static readonly IntPtr TimerAnim = new IntPtr(1);
        private const int ShowAnimDurationMs = 260;
        private const int HideAnimDurationMs = 180;
        private const int SwitchShowDelayMs = 60;
        private const int SwitchShowDurationMs = 220;
        private const int SwitchHideDurationMs = 160;
        private bool _showAnimating;
        private int _showAnimStart;
        private bool _hideAnimating;
        private int _hideAnimStart;
        private float _showSlideX;
        private float _hideSlideX;
        private TrayMenuCommand? _pendingCommand;
        private bool _fineTimerActive;
        private readonly FrameTicker _frameTicker = new FrameTicker(TimerAnim);

        private string _fontFamily;
        private Font _titleFont;
        private Font _subFont;
        private Font _nameFont;
        private Font _pctFont;
        private Font _ctaFont;
        private Font _itemFont;
        private Font _smallFont;
        private Font _badgeFont;
        private StringFormat _left;
        private StringFormat _center;
        private StringFormat _right;

        public TrayMenuWindow(IntPtr owner, Action<TrayMenuCommand> onCommand)
        {
            _owner = owner;
            _onCommand = onCommand;
            _theme = UiTheme.Current;
            InitFonts();
            _wndProcDelegate = new Win32.WndProcDelegate(WndProc);
            _hInstance = Win32.GetModuleHandleW(null);
            _classAtom = RegisterWindowClass();
            _hwnd = Win32.CreateWindowExW(
                Win32.WS_EX_TOPMOST | Win32.WS_EX_LAYERED | Win32.WS_EX_TOOLWINDOW,
                WindowClassName, "", Win32.WS_POPUP, 0, 0, 1, 1, IntPtr.Zero, IntPtr.Zero, _hInstance, IntPtr.Zero);
            if (_hwnd == IntPtr.Zero)
                throw new InvalidOperationException("无法创建托盘菜单窗口（Win32 错误 " + Marshal.GetLastWin32Error() + "）。");
        }

        public bool IsVisible { get { return _visible; } }

        // Same dimensions the live menu uses in Show(), so the battery panel can pre-capture
        // its glass backdrop while the desktop is still unobstructed.
        internal static Size GetMenuPixelSize(int deviceCount, float scale)
        {
            int rows = Math.Min(2, Math.Max(0, deviceCount));
            float summary = rows > 0 ? 10f + rows * 30f : 42f;
            float height = 448f + (summary - 69f);
            return new Size(
                Math.Max(1, (int)Math.Round(MenuWidth * scale)),
                Math.Max(1, (int)Math.Ceiling(height * scale)));
        }

        private ushort RegisterWindowClass()
        {
            Win32.WNDCLASSEX wc = new Win32.WNDCLASSEX();
            wc.cbSize = (uint)Marshal.SizeOf(typeof(Win32.WNDCLASSEX));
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
                    throw new InvalidOperationException("无法注册托盘菜单窗口类（Win32 错误 " + Marshal.GetLastWin32Error() + "）。");
                return atom;
            }
            finally
            {
                Marshal.FreeHGlobal(className);
            }
        }

        private void InitFonts()
        {
            _fontFamily = PickFontFamily();
            _titleFont = new Font(_fontFamily, 17.5f, FontStyle.Bold, GraphicsUnit.Pixel);
            _subFont = new Font(_fontFamily, 10.8f, FontStyle.Regular, GraphicsUnit.Pixel);
            _nameFont = new Font(_fontFamily, 12.7f, FontStyle.Bold, GraphicsUnit.Pixel);
            _pctFont = new Font(_fontFamily, 14.4f, FontStyle.Bold, GraphicsUnit.Pixel);
            _ctaFont = new Font(_fontFamily, 14f, FontStyle.Bold, GraphicsUnit.Pixel);
            _itemFont = new Font(_fontFamily, 13.2f, FontStyle.Regular, GraphicsUnit.Pixel);
            _smallFont = new Font(_fontFamily, 9.3f, FontStyle.Regular, GraphicsUnit.Pixel);
            _badgeFont = new Font(_fontFamily, 9.1f, FontStyle.Regular, GraphicsUnit.Pixel);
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

        private float DpiScale
        {
            get
            {
                float dpi = 96f;
                try
                {
                    uint v = Win32.GetDpiForWindow(_owner != IntPtr.Zero ? _owner : _hwnd);
                    if (v > 0) dpi = v;
                }
                catch { dpi = 96f; }
                return dpi / 96f;
            }
        }

        // ------------------------------------------------------------------ show / hide / input

        public void Show(TrayMenuModel model, float horizontalSlide = 0f, Bitmap preparedBackdrop = null)
        {
            if (_hwnd == IntPtr.Zero || model == null) return;
            if (_visible || _hideAnimating) HideImmediately();
            _showSlideX = horizontalSlide;
            _hideSlideX = 0f;
            _model = model;
            _theme = UiTheme.Current;
            _scale = DpiScale;
            _layout = BuildLayout();
            _winWidth = Math.Max(1, (int)Math.Round(MenuWidth * _scale));
            _winHeight = Math.Max(1, (int)Math.Ceiling(_layout.Height * _scale));

            Win32.POINT pt;
            Win32.GetCursorPos(out pt);
            IntPtr monitor = Win32.MonitorFromPoint(pt, Win32.MONITOR_DEFAULTTONEAREST);
            Win32.MONITORINFO info = Win32.GetMonitorInfo(monitor);
            int left = info.rcWork.Left, top = info.rcWork.Top, right = info.rcWork.Right, bottom = info.rcWork.Bottom;
            if (right <= left || bottom <= top)
            {
                left = 0; top = 0; right = Win32.GetSystemMetrics(0); bottom = Win32.GetSystemMetrics(1);
            }
            int margin = (int)Math.Round(12f * _scale);
            int x = right - _winWidth - margin;
            int y = bottom - _winHeight - margin;
            x = Math.Min(x, right - _winWidth - margin);
            x = Math.Max(left + margin, x);
            y = Math.Min(y, bottom - _winHeight - margin);
            y = Math.Max(top + margin, y);

            _hot = -1;
            _trackingMouse = false;
            _winLeft = x;
            _winTop = y;
            Win32.SetWindowPos(_hwnd, IntPtr.Zero, x, y, _winWidth, _winHeight,
                Win32.SWP_NOZORDER | Win32.SWP_NOACTIVATE);

            // The owner call lets this process take the foreground from the tray click, so a
            // later click outside the menu reliably produces WM_ACTIVATE / WA_INACTIVE.
            Win32.SetForegroundWindow(_owner);

            // Start the clock before the backdrop capture/blur and first real render. The
            // window is first shown with a fully transparent frame, so the short preparation
            // (tens of ms) is absorbed by the near-invisible start of the smoothstep fade
            // instead of leaving a visible gap after the main panel has gone.
            _showAnimating = true;
            _showAnimStart = Environment.TickCount;
            _visible = true;
            EnsureSurface();
            _surfaceGraphics.Clear(Color.Transparent);
            _surfaceGraphics.Flush();
            DiscardLayeredBitmap();
            PushLayeredSurface();
            Win32.ShowWindow(_hwnd, Win32.SW_SHOW);
            Win32.SetForegroundWindow(_hwnd);
            Win32.BringWindowToTop(_hwnd);
            if (preparedBackdrop != null)
            {
                ReleaseBackdrop();
                _backdropBlur = preparedBackdrop;
                preparedBackdrop = null;
            }
            else
            {
                CaptureBackdrop();
            }
            RedrawLayered();
            UpdateAnimTimer();
        }

        public void Hide()
        {
            BeginHide(null);
        }

        public void HideImmediately()
        {
            _pendingCommand = null;
            FinishHide();
        }

        private void BeginHide(TrayMenuCommand? command)
        {
            if (!_visible)
            {
                if (command.HasValue && _onCommand != null) _onCommand(command.Value);
                return;
            }
            if (_hideAnimating)
            {
                if (command.HasValue) _pendingCommand = command;
                return;
            }
            if (_showAnimating)
            {
                if (command.HasValue) _pendingCommand = command;
                FinishHide();
                return;
            }
            _pendingCommand = command;
            _hot = -1;
            _trackingMouse = false;
            _hideAnimating = true;
            _hideAnimStart = Environment.TickCount;
            UpdateAnimTimer();
            PushLayeredSurface();
        }

        private void FinishHide()
        {
            if (!_visible && !_hideAnimating) return;
            _visible = false;
            _showAnimating = false;
            _hideAnimating = false;
            _hot = -1;
            _trackingMouse = false;
            if (_hwnd != IntPtr.Zero)
            {
                Win32.ShowWindow(_hwnd, Win32.SW_HIDE);
            }
            UpdateAnimTimer();
            _hideSlideX = 0f;
            ReleaseBackdrop();
            ReleaseSurface();
            TrayMenuCommand? pending = _pendingCommand;
            _pendingCommand = null;
            if (pending.HasValue && _onCommand != null) _onCommand(pending.Value);
        }

        private void UpdateAnimTimer()
        {
            if (_hwnd == IntPtr.Zero) return;
            bool animating = _visible && (_showAnimating || _hideAnimating);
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
                Win32.KillTimer(_hwnd, TimerAnim);
                _frameTicker.Start(_hwnd);
            }
            else
            {
                _frameTicker.Stop();
                Win32.KillTimer(_hwnd, TimerAnim);
            }
        }

        private float ShowAnimationProgress()
        {
            if (!_showAnimating) return 1f;
            if (_showAnimStart == 0) return 0f;
            uint elapsed = unchecked((uint)(Environment.TickCount - _showAnimStart));
            if (_showSlideX != 0f)
            {
                if (elapsed <= SwitchShowDelayMs) return 0f;
                elapsed -= SwitchShowDelayMs;
                if (elapsed >= SwitchShowDurationMs) return 1f;
                float switched = elapsed / (float)SwitchShowDurationMs;
                float switchedInv = 1f - switched;
                return 1f - switchedInv * switchedInv * switchedInv;
            }
            if (elapsed >= ShowAnimDurationMs) return 1f;
            float t = elapsed / (float)ShowAnimDurationMs;
            // Ease-out cubic: snappy first frames, soft landing (same 260 ms timeline).
            float inv = 1f - t;
            return 1f - inv * inv * inv;
        }

        private float HideAnimationProgress()
        {
            if (!_hideAnimating) return 0f;
            uint elapsed = unchecked((uint)(Environment.TickCount - _hideAnimStart));
            if (_hideSlideX != 0f)
            {
                if (elapsed >= SwitchHideDurationMs) return 1f;
                float fast = elapsed / (float)SwitchHideDurationMs;
                float fastInv = 1f - fast;
                return 1f - fastInv * fastInv * fastInv;
            }
            if (elapsed >= HideAnimDurationMs) return 1f;
            float t = elapsed / (float)HideAnimDurationMs;
            return t * t;
        }

        private void OnAnimTimer()
        {
            if (!_visible)
            {
                Win32.KillTimer(_hwnd, TimerAnim);
                return;
            }
            if (_hideAnimating)
            {
                if (HideAnimationProgress() >= 1f) { FinishHide(); return; }
                PushLayeredSurface();
                return;
            }
            if (_showAnimating)
            {
                if (ShowAnimationProgress() >= 1f)
                {
                    _showAnimating = false;
                    PushLayeredSurface();
                    UpdateAnimTimer();
                }
                else
                {
                    PushLayeredSurface();
                }
            }
        }

        private MenuLayout BuildLayout()
        {
            MenuLayout l = new MenuLayout();
            l.VisibleRows = Math.Min(2, _model.Devices.Count);
            l.SummaryHeight = l.VisibleRows > 0 ? 10f + l.VisibleRows * 30f : 42f;
            l.Shift = l.SummaryHeight - 69f;
            l.CtaTop = 144f + l.Shift;
            l.CtaBottom = 186f + l.Shift;
            l.Hits[0] = new RectangleF(12f, l.CtaTop, 348f, l.CtaBottom - l.CtaTop);
            l.Hits[1] = new RectangleF(12f, 195f + l.Shift, 348f, 42f);
            l.Hits[2] = new RectangleF(12f, 237f + l.Shift, 348f, 42f);
            l.Hits[3] = new RectangleF(12f, 289f + l.Shift, 348f, 42f);
            l.Hits[4] = new RectangleF(12f, 331f + l.Shift, 348f, 42f);
            l.Hits[5] = new RectangleF(12f, 383f + l.Shift, 348f, 42f);
            l.Enabled[0] = true;
            l.Enabled[1] = !_model.Scanning;
            l.Enabled[2] = true;
            l.Enabled[3] = _model.HasUnsupportedReport;
            l.Enabled[4] = true;
            l.Enabled[5] = true;
            l.Height = 448f + l.Shift;
            return l;
        }

        private int HitIndexAt(float x, float y)
        {
            if (_layout == null) return -1;
            for (int i = 0; i < _layout.Hits.Length; i++)
            {
                if (!_layout.Enabled[i]) continue;
                if (_layout.Hits[i].Contains(x, y)) return i;
            }
            return -1;
        }

        private PointF PointFromLParam(IntPtr lParam)
        {
            long v = lParam.ToInt64();
            int x = (short)(v & 0xffff);
            int y = (short)((v >> 16) & 0xffff);
            return new PointF(x / _scale, y / _scale);
        }

        private void OnMouseMove(IntPtr lParam)
        {
            if (!_visible || _hideAnimating) return;
            if (!_trackingMouse)
            {
                Win32.TRACKMOUSEEVENT t = new Win32.TRACKMOUSEEVENT();
                t.cbSize = (uint)Marshal.SizeOf(typeof(Win32.TRACKMOUSEEVENT));
                t.dwFlags = Win32.TME_LEAVE;
                t.hwndTrack = _hwnd;
                Win32.TrackMouseEvent(ref t);
                _trackingMouse = true;
            }
            PointF p = PointFromLParam(lParam);
            int hit = HitIndexAt(p.X, p.Y);
            if (hit != _hot)
            {
                _hot = hit;
                RedrawLayered();
            }
        }

        private void OnClick(IntPtr lParam)
        {
            if (!_visible || _hideAnimating) return;
            PointF p = PointFromLParam(lParam);
            int hit = HitIndexAt(p.X, p.Y);
            if (hit >= 0) Activate(hit);
        }

        private void MoveHot(int direction)
        {
            if (_layout == null) return;
            int count = ItemCommands.Length;
            for (int step = 1; step <= count; step++)
            {
                int index;
                if (_hot < 0)
                    index = direction > 0 ? step - 1 : count - step;
                else
                    index = ((_hot + direction * step) % count + count) % count;
                if (!_layout.Enabled[index]) continue;
                _hot = index;
                RedrawLayered();
                return;
            }
        }

        private void OnKeyDown(int key)
        {
            if (!_visible || _hideAnimating) return;
            if (key == Win32.VK_ESCAPE)
            {
                Hide();
                return;
            }
            if (key == Win32.VK_DOWN) { MoveHot(1); return; }
            if (key == Win32.VK_UP) { MoveHot(-1); return; }
            if (key == Win32.VK_RETURN || key == Win32.VK_SPACE)
            {
                int index = _hot < 0 ? 0 : _hot;
                if (_layout != null && index >= 0 && index < ItemCommands.Length && _layout.Enabled[index])
                    Activate(index);
            }
        }

        private void Activate(int index)
        {
            if (_layout == null || index < 0 || index >= ItemCommands.Length || !_layout.Enabled[index]) return;
            TrayMenuCommand command = ItemCommands[index];
            if (command == TrayMenuCommand.OpenPanel && _onCommand != null)
            {
                // Crossfade back to the battery panel: start both animations together.
                // ShowPanel calls Hide() again while already hiding, which is a harmless no-op.
                _hideSlideX = 18f;
                BeginHide(null);
                _onCommand(command);
                return;
            }
            _hideSlideX = 0f;
            BeginHide(command);
        }

        private IntPtr WndProc(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam)
        {
            try
            {
                switch (msg)
                {
                    case Win32.WM_ACTIVATE:
                        if ((wParam.ToInt64() & 0xFFFF) == Win32.WA_INACTIVE && _visible) Hide();
                        return IntPtr.Zero;
                    case Win32.WM_CLOSE:
                        Hide();
                        return IntPtr.Zero;
                    case Win32.WM_MOUSEMOVE:
                        OnMouseMove(lParam);
                        return IntPtr.Zero;
                    case Win32.WM_MOUSELEAVE:
                        _trackingMouse = false;
                        if (_hot >= 0) { _hot = -1; RedrawLayered(); }
                        return IntPtr.Zero;
                    case Win32.WM_LBUTTONUP:
                        OnClick(lParam);
                        return IntPtr.Zero;
                    case Win32.WM_KEYDOWN:
                        OnKeyDown((int)wParam.ToInt64());
                        return IntPtr.Zero;
                    case Win32.WM_SETCURSOR:
                        if (_visible && !_hideAnimating && _hot >= 0)
                        {
                            Win32.SetCursor(Win32.LoadCursorW(IntPtr.Zero, new IntPtr(Win32.IDC_HAND)));
                            return new IntPtr(1);
                        }
                        break;
                    case Win32.WM_TIMER:
                        if (wParam.ToInt64() == TimerAnim.ToInt64()) OnAnimTimer();
                        return IntPtr.Zero;
                    case Win32.WM_SETTINGCHANGE:
                        _theme = UiTheme.Current;
                        if (_visible) RedrawLayered();
                        return IntPtr.Zero;
                    case Win32.WM_DPICHANGED:
                        HideImmediately();
                        return IntPtr.Zero;
                    case Win32.WM_DESTROY:
                        Win32.KillTimer(hwnd, TimerAnim);
                        return IntPtr.Zero;
                }
            }
            catch (Exception ex)
            {
                Logger.Error("托盘菜单消息处理异常 (0x" + msg.ToString("X4") + ")。", ex);
            }
            return Win32.DefWindowProcW(hwnd, msg, wParam, lParam);
        }

        // ------------------------------------------------------------------ rendering

        private static Color WithAlpha(Color color, int alpha)
        {
            return Color.FromArgb(Math.Max(0, Math.Min(255, alpha)), color.R, color.G, color.B);
        }

        private void DrawText(Graphics g, string text, Font font, Color color, RectangleF rect, StringFormat format)
        {
            using (SolidBrush brush = new SolidBrush(color))
                g.DrawString(text, font, brush, rect, format);
        }

        private string HeaderSubtitle()
        {
            if (_model.Scanning)
                return _model.LastScanCompletedUtcTicks > 0 ? "正在刷新 2.4G 设备电量…" : "正在读取 2.4G 设备电量…";
            if (_model.Devices.Count == 0) return "等待 2.4G 无线设备";
            int online = 0, sleeping = 0, waiting = 0;
            foreach (BatteryDevice d in _model.Devices)
            {
                if (d.Online) online++;
                else if (d.Percent.HasValue) sleeping++;
                else waiting++;
            }
            string result;
            if (online > 0) result = online + " 台设备在线";
            else if (sleeping > 0) result = sleeping + " 台设备休眠";
            else result = waiting + " 台设备等待唤醒";
            if (_model.LastScanCompletedUtcTicks > 0)
            {
                DateTime local = new DateTime(_model.LastScanCompletedUtcTicks, DateTimeKind.Utc).ToLocalTime();
                result += "  ·  更新于 " + local.ToString("HH:mm");
            }
            return result;
        }

        private void Render(Graphics g)
        {
            float s = _scale;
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

            float height = _layout.Height;
            if (glass)
            {
                // Same glass tint as the battery panel (TrayWindow.Render): the settings
                // view must not turn opaque after the blur, or the two views look mismatched.
                int tintAlpha = _theme.IsDark ? 126 : 58;
                using (SolidBrush tint = new SolidBrush(WithAlpha(_theme.WindowBg, tintAlpha)))
                    g.FillRectangle(tint, 0f, 0f, MenuWidth, height);
            }
            if (glass)
                GraphicsUtil.DrawGlassEdge(g,
                    new RectangleF(0.5f, 0.5f, MenuWidth - 1f, height - 1f), CornerRadius - 0.5f, _theme.IsDark);
            else
                GraphicsUtil.DrawRounded(g, _theme.WindowBorder, 1f,
                    new RectangleF(0.5f, 0.5f, MenuWidth - 1f, height - 1f), CornerRadius - 0.5f);

            DrawHeader(g);
            DrawSummary(g);
            DrawPrimary(g);
            DrawActionRows(g);
            DrawSecondaryRows(g);
        }

        private void DrawHeader(Graphics g)
        {
            VectorIcons.DrawAppGlyph(g, new RectangleF(16f, 14f, 42f, 42f), false);
            DrawText(g, "无线设备电量", _titleFont, _theme.TextPrimary,
                new RectangleF(67f, 11f, MenuWidth - 67f - 14f, 27f), _left);
            Color dot = _model.Scanning ? _theme.Accent : (_model.Devices.Count > 0 ? _theme.Success : _theme.TextMuted);
            using (SolidBrush dotBrush = new SolidBrush(dot))
                g.FillEllipse(dotBrush, 67f, 39.6f, 5.6f, 5.6f);
            DrawText(g, HeaderSubtitle(), _subFont, _theme.TextSecondary,
                new RectangleF(78f, 32f, MenuWidth - 78f - 12f, 20f), _left);
        }

        private void DrawSummary(Graphics g)
        {
            RectangleF card = new RectangleF(14f, SummaryTop, 344f, _layout.SummaryHeight);
            GraphicsUtil.FillRounded(g, WithAlpha(_theme.CardBg, _theme.IsDark ? 100 : 140), card, 14f);
            GraphicsUtil.DrawRounded(g,
                _theme.IsDark ? Color.FromArgb(70, 255, 255, 255) : Color.FromArgb(195, 255, 255, 255),
                1.1f, card, 14f);

            if (_model.Devices.Count == 0)
            {
                string message = _model.Scanning ? "正在读取 2.4G 设备电量…" : "等待 2.4G 无线设备";
                DrawText(g, message, _itemFont, _theme.TextSecondary,
                    new RectangleF(28f, SummaryTop, 316f, _layout.SummaryHeight), _center);
                return;
            }

            int rows = _layout.VisibleRows;
            for (int i = 0; i < rows; i++)
            {
                BatteryDevice d = _model.Devices[i];
                float cy = SummaryTop + 19f + i * 30f;
                bool live = d.Online && d.Percent.HasValue;
                GraphicsUtil.FillRounded(g, _theme.KindTile(d.Kind, live),
                    new RectangleF(15f, cy - 12f, 24f, 24f), 7f);
                VectorIcons.DrawDeviceIcon(g, new RectangleF(19f, cy - 8f, 16f, 16f), d.Kind,
                    _theme.KindColor(d.Kind));
                DrawText(g, string.IsNullOrEmpty(d.Name) ? "无线设备" : d.Name, _nameFont, _theme.TextPrimary,
                    new RectangleF(48f, cy - 12f, 230f, 24f), _left);
                string pct = d.Percent.HasValue ? d.Percent.Value + "%" : "—";
                DrawText(g, pct, _pctFont, _theme.LevelColor(d.Percent, live),
                    new RectangleF(280f, cy - 12f, 68f, 24f), _right);
            }
        }

        private void DrawPrimary(Graphics g)
        {
            RectangleF rect = new RectangleF(16f, _layout.CtaTop, 340f, 42f);
            Color start = GraphicsUtil.Blend(_theme.Accent, Color.White, _theme.IsDark ? 0.06 : 0.22);
            Color end = _theme.Accent;
            if (_hot == 0)
            {
                start = GraphicsUtil.Blend(start, Color.White, 0.10);
                end = GraphicsUtil.Blend(end, Color.White, 0.08);
            }
            using (GraphicsPath path = GraphicsUtil.RoundedRect(rect, 13f))
            using (LinearGradientBrush gradient = new LinearGradientBrush(rect, start, end, 0f))
                g.FillPath(gradient, path);

            using (Pen pen = new Pen(Color.FromArgb(245, 255, 255, 255), 1.6f))
            {
                pen.StartCap = LineCap.Round;
                pen.EndCap = LineCap.Round;
                pen.LineJoin = LineJoin.Round;
                GraphicsUtil.DrawRounded(g, pen.Color, 1.6f,
                    new RectangleF(28f, _layout.CtaTop + 14f, 21f, 13f), 3.5f);
                g.DrawLine(pen, 37f, _layout.CtaTop + 14f, 37f, _layout.CtaTop + 27f);
                g.DrawLine(pen, 37f, _layout.CtaTop + 19.5f, 49f, _layout.CtaTop + 19.5f);
                DrawChevron(g, 331f, _layout.CtaTop + 21f, 4.6f, Color.FromArgb(235, 244, 255), 1.8f);
            }
            DrawText(g, "打开电量面板", _ctaFont, Color.White,
                new RectangleF(59f, _layout.CtaTop, 266f, 42f), _left);
        }

        private void DrawActionRows(Graphics g)
        {
            float ry = 216f + _layout.Shift;
            if (_hot == 1)
                GraphicsUtil.FillRounded(g, _theme.HoverBg, _layout.Hits[1], 12f);
            GraphicsUtil.FillRounded(g, _theme.AccentSoft, new RectangleF(22f, ry - 14f, 28f, 28f), 8f);
            VectorIcons.DrawRefresh(g, 36f, ry, 5.8f, 0f,
                _model.Scanning ? _theme.ButtonDisabledText : _theme.Accent, 1.8f);
            DrawText(g, _model.Scanning ? "正在刷新…" : "立即刷新", _itemFont,
                _model.Scanning ? _theme.TextMuted : _theme.TextPrimary,
                new RectangleF(60f, ry - 14f, 230f, 28f), _left);
            if (!_model.Scanning)
            {
                GraphicsUtil.FillRounded(g, _theme.Track, new RectangleF(319f, ry - 9f, 27f, 18f), 5f);
                GraphicsUtil.DrawRounded(g, _theme.CardBorder, 1f, new RectangleF(319f, ry - 9f, 27f, 18f), 5f);
                DrawText(g, "F5", _smallFont, _theme.TextMuted,
                    new RectangleF(319f, ry - 9f, 27f, 18f), _center);
            }

            ry = 258f + _layout.Shift;
            if (_hot == 2)
                GraphicsUtil.FillRounded(g, _theme.HoverBg, _layout.Hits[2], 12f);
            GraphicsUtil.FillRounded(g, _theme.IconTileNeutral, new RectangleF(22f, ry - 14f, 28f, 28f), 8f);
            DrawPower(g, 36f, ry, _theme.TextSecondary);
            DrawText(g, "开机自动启动", _itemFont, _theme.TextPrimary,
                new RectangleF(60f, ry - 14f, 230f, 28f), _left);
            GraphicsUtil.FillRounded(g, _model.StartupEnabled ? _theme.Accent : _theme.Track,
                new RectangleF(307f, ry - 10f, 40f, 20f), 10f);
            if (_model.StartupEnabled)
                GraphicsUtil.FillRounded(g, WithAlpha(_theme.AccentHover, 110),
                    new RectangleF(307f, ry - 10f, 40f, 20f), 10f);
            float knobX = _model.StartupEnabled ? 327.6f : 308.6f;
            using (SolidBrush knob = new SolidBrush(Color.White))
                g.FillEllipse(knob, knobX, ry - 8.4f, 16.8f, 16.8f);
        }

        private void DrawSecondaryRows(Graphics g)
        {
            using (Pen pen = new Pen(_theme.Divider, 1f))
            {
                g.DrawLine(pen, 20f, 286f + _layout.Shift, 352f, 286f + _layout.Shift);
                g.DrawLine(pen, 20f, 376f + _layout.Shift, 352f, 376f + _layout.Shift);
            }

            float ry = 310f + _layout.Shift;
            bool hasReport = _model.HasUnsupportedReport;
            if (_hot == 3) GraphicsUtil.FillRounded(g, _theme.HoverBg, _layout.Hits[3], 12f);
            GraphicsUtil.FillRounded(g, _theme.IconTileNeutral, new RectangleF(22f, ry - 14f, 28f, 28f), 8f);
            DrawDocument(g, 36f, ry, hasReport ? _theme.TextSecondary : _theme.TextMuted);
            DrawText(g, "未覆盖设备日志", _itemFont, hasReport ? _theme.TextPrimary : _theme.TextMuted,
                new RectangleF(60f, ry - 14f, 230f, 28f), _left);
            if (hasReport)
            {
                DrawChevron(g, 337f, ry, 4.2f, _theme.TextMuted, 1.6f);
            }
            else
            {
                GraphicsUtil.FillRounded(g, _theme.Track, new RectangleF(313f, ry - 9f, 34f, 18f), 8f);
                DrawText(g, "暂无", _badgeFont, _theme.TextMuted,
                    new RectangleF(313f, ry - 9f, 34f, 18f), _center);
            }

            ry = 352f + _layout.Shift;
            if (_hot == 4) GraphicsUtil.FillRounded(g, _theme.HoverBg, _layout.Hits[4], 12f);
            Color reportTint = GraphicsUtil.Blend(_theme.CardBg, _theme.KindColor(DeviceKind.Mouse), 0.13);
            GraphicsUtil.FillRounded(g, reportTint, new RectangleF(22f, ry - 14f, 28f, 28f), 8f);
            DrawReportIcon(g, 36f, ry, _theme.KindColor(DeviceKind.Mouse));
            DrawText(g, "生成错误报告…", _itemFont, _theme.TextPrimary,
                new RectangleF(60f, ry - 14f, 250f, 28f), _left);
            DrawChevron(g, 337f, ry, 4.2f, _theme.TextMuted, 1.6f);

            ry = 404f + _layout.Shift;
            if (_hot == 5) GraphicsUtil.FillRounded(g, _theme.HoverBg, _layout.Hits[5], 12f);
            Color exitTint = GraphicsUtil.Blend(_theme.CardBg, _theme.Danger, 0.12);
            GraphicsUtil.FillRounded(g, exitTint, new RectangleF(22f, ry - 14f, 28f, 28f), 8f);
            DrawExitIcon(g, 36f, ry, _theme.Danger);
            DrawText(g, "退出", _itemFont, _theme.Danger,
                new RectangleF(60f, ry - 14f, 230f, 28f), _left);
        }

        private static Pen RoundPen(Color color, float width)
        {
            Pen pen = new Pen(color, width);
            pen.StartCap = LineCap.Round;
            pen.EndCap = LineCap.Round;
            pen.LineJoin = LineJoin.Round;
            return pen;
        }

        private void DrawChevron(Graphics g, float x, float cy, float halfHeight, Color color, float width)
        {
            using (Pen pen = RoundPen(color, width))
            {
                g.DrawLine(pen, x, cy - halfHeight, x + halfHeight, cy);
                g.DrawLine(pen, x + halfHeight, cy, x, cy + halfHeight);
            }
        }

        private void DrawPower(Graphics g, float cx, float cy, Color color)
        {
            using (Pen pen = RoundPen(color, 1.8f))
            {
                g.DrawArc(pen, new RectangleF(cx - 5.8f, cy - 5.8f, 11.6f, 11.6f), -55f, 290f);
                g.DrawLine(pen, cx, cy - 7f, cx, cy - 0.8f);
            }
        }

        private void DrawDocument(Graphics g, float cx, float cy, Color color)
        {
            using (Pen pen = RoundPen(color, 1.5f))
            {
                GraphicsUtil.DrawRounded(g, color, 1.5f, new RectangleF(cx - 5.5f, cy - 7f, 11f, 14f), 2.2f);
                g.DrawLine(pen, cx - 2.5f, cy - 2.8f, cx + 2.5f, cy - 2.8f);
                g.DrawLine(pen, cx - 2.5f, cy + 0.3f, cx + 2.5f, cy + 0.3f);
                g.DrawLine(pen, cx - 2.5f, cy + 3.3f, cx + 1.2f, cy + 3.3f);
            }
        }

        private void DrawReportIcon(Graphics g, float cx, float cy, Color color)
        {
            using (Pen pen = RoundPen(color, 1.5f))
            {
                GraphicsUtil.DrawRounded(g, color, 1.5f, new RectangleF(cx - 6.3f, cy - 6.5f, 12.6f, 11f), 4.5f);
                g.DrawLine(pen, cx, cy - 3.2f, cx, cy + 0.5f);
                using (SolidBrush dot = new SolidBrush(color))
                    g.FillEllipse(dot, cx - 0.9f, cy + 2.0f, 1.8f, 1.8f);
            }
        }

        private void DrawExitIcon(Graphics g, float cx, float cy, Color color)
        {
            using (Pen pen = RoundPen(color, 1.6f))
            {
                g.DrawArc(pen, new RectangleF(cx - 7f, cy - 6f, 8f, 12f), 90f, 180f);
                g.DrawLine(pen, cx - 2.5f, cy - 6f, cx - 2.5f, cy + 6f);
                g.DrawLine(pen, cx - 0.8f, cy, cx + 6.2f, cy);
                g.DrawLine(pen, cx + 3.4f, cy - 2.7f, cx + 6.2f, cy);
                g.DrawLine(pen, cx + 3.4f, cy + 2.7f, cx + 6.2f, cy);
            }
        }

        // ------------------------------------------------------------------ layered bitmap helpers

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
                    int radius = Math.Max(5, (int)Math.Round(36f * _scale));
                    _backdropBlur = BlurBackdrop(raw, radius);
                }
            }
            catch (Exception ex)
            {
                ReleaseBackdrop();
                Logger.Info("无法捕获托盘菜单背景，使用纯色回退：" + ex.Message);
            }
        }

        private void ReleaseBackdrop()
        {
            Bitmap old = _backdropBlur;
            _backdropBlur = null;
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
                using (GraphicsPath shape = GraphicsUtil.RoundedRect(new RectangleF(0f, 0f, w, h), CornerRadius * _scale))
                using (SolidBrush white = new SolidBrush(Color.White))
                    g.FillPath(white, shape);
            }
            return mask;
        }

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
                Logger.Error("绘制托盘菜单失败。", ex);
            }
        }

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
                if (_layeredBitmap == IntPtr.Zero)
                    _layeredBitmap = _surface.GetHbitmap(Color.FromArgb(0, 0, 0, 0));
                hBitmap = _layeredBitmap;
                oldBitmap = Win32.SelectObject(memoryDc, hBitmap);
                float opacityFactor = 1f;
                float slide = 0f;
                float slideX = 0f;
                if (_hideAnimating)
                {
                    float hiding = HideAnimationProgress();
                    opacityFactor = 1f - hiding;
                    if (_hideSlideX != 0f) slideX = hiding * _hideSlideX * _scale;
                    slide = _hideSlideX != 0f ? 0f : hiding * 5f * _scale;
                }
                else if (_showAnimating)
                {
                    float shown = ShowAnimationProgress();
                    opacityFactor = shown;
                    if (_showSlideX != 0f) slideX = (1f - shown) * _showSlideX * _scale;
                    slide = _showSlideX != 0f ? 0f : (1f - shown) * 7f * _scale;
                }
                byte opacity = (byte)Math.Max(0, Math.Min(255, (int)Math.Round(255f * opacityFactor)));
                int slideY = (int)Math.Round(slide);
                int slideXpx = (int)Math.Round(slideX);
                Win32.POINT destination = new Win32.POINT { X = _winLeft + slideXpx, Y = _winTop + slideY };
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
                    Logger.Info("更新托盘菜单分层窗口失败（Win32 错误 " + Marshal.GetLastWin32Error() + "）。");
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

        public void Dispose()
        {
            try { HideImmediately(); } catch { }
            try { _frameTicker.Dispose(); } catch { }
            if (_hwnd != IntPtr.Zero)
            {
                IntPtr h = _hwnd;
                _hwnd = IntPtr.Zero;
                try { Win32.DestroyWindow(h); } catch { }
            }
            ReleaseBackdrop();
            ReleaseSurface();
            Font[] fonts = { _titleFont, _subFont, _nameFont, _pctFont, _ctaFont, _itemFont, _smallFont, _badgeFont };
            foreach (Font f in fonts) { if (f != null) try { f.Dispose(); } catch { } }
            StringFormat[] formats = { _left, _center, _right };
            foreach (StringFormat f in formats) { if (f != null) try { f.Dispose(); } catch { } }
            if (_classAtom != 0 && _hInstance != IntPtr.Zero)
            {
                try { Win32.UnregisterClassW(WindowClassName, _hInstance); } catch { }
            }
        }
    }
}
