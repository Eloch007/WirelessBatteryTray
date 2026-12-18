using System;
using System.Threading;

namespace WirelessBatteryTray
{
    /// <summary>
    /// Windows' USER timers are clamped to about 15.6 ms even after timeBeginPeriod(1).
    /// This tiny background ticker posts the existing animation timer messages at ~8 ms
    /// so the 180/260 ms animations get roughly double the frames. Animation progress is
    /// still computed from elapsed time, so duration and easing stay unchanged.
    /// </summary>
    internal sealed class FrameTicker : IDisposable
    {
        private const int IntervalMs = 8;
        private readonly AutoResetEvent _signal = new AutoResetEvent(false);
        private readonly Thread _thread;
        private readonly IntPtr _timerId;
        private volatile bool _running;
        private volatile bool _disposed;
        private IntPtr _hwnd;

        public FrameTicker(IntPtr timerId)
        {
            _timerId = timerId;
            _thread = new Thread(Loop);
            _thread.IsBackground = true;
            _thread.Name = "WirelessBatteryTray.AnimationTicker";
            _thread.Start();
        }

        public void Start(IntPtr hwnd)
        {
            _hwnd = hwnd;
            _running = true;
            _signal.Set();
        }

        public void Stop()
        {
            _running = false;
        }

        private void Loop()
        {
            while (!_disposed)
            {
                _signal.WaitOne();
                while (_running && !_disposed)
                {
                    IntPtr hwnd = _hwnd;
                    if (hwnd != IntPtr.Zero &&
                        !Win32.PostMessageW(hwnd, Win32.WM_TIMER, _timerId, IntPtr.Zero))
                        break;
                    Thread.Sleep(IntervalMs);
                }
            }
        }

        public void Dispose()
        {
            _disposed = true;
            _running = false;
            try { _signal.Set(); } catch { }
            try { if (_thread.IsAlive) _thread.Join(500); } catch { }
            try { _signal.Dispose(); } catch { }
        }
    }
}
