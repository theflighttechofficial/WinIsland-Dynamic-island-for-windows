using System;
using System.Runtime.InteropServices;
using WinIsland.Core;

namespace WinIsland.Services
{
    /// <summary>
    /// Registers the island as a Windows "app bar" along the top edge of its display, so the work area
    /// shrinks and maximized windows start below it (like the macOS menu bar under a notch).
    /// Also receives the shell's fullscreen-app notifications.
    /// </summary>
    public sealed class AppBarService : IDisposable
    {
        private const uint ABM_NEW = 0x0;
        private const uint ABM_REMOVE = 0x1;
        private const uint ABM_QUERYPOS = 0x2;
        private const uint ABM_SETPOS = 0x3;
        private const uint ABM_ACTIVATE = 0x6;
        private const uint ABM_WINDOWPOSCHANGED = 0x9;
        private const uint ABE_TOP = 1;
        private const int ABN_POSCHANGED = 1;
        private const int ABN_FULLSCREENAPP = 2;

        [StructLayout(LayoutKind.Sequential)]
        private struct APPBARDATA
        {
            public int cbSize;
            public IntPtr hWnd;
            public uint uCallbackMessage;
            public uint uEdge;
            public PixelRect rc;
            public IntPtr lParam;
        }

        [DllImport("shell32.dll")]
        private static extern UIntPtr SHAppBarMessage(uint msg, ref APPBARDATA data);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern uint RegisterWindowMessage(string name);

        private IntPtr _hwnd;
        private readonly uint _callback;
        private bool _registered;
        private PixelRect _monitor;
        private int _height;

        public bool IsReserved => _registered;
        /// <summary>Raised when a fullscreen app opens (true) or closes (false) on the island's display.</summary>
        public event Action<bool> FullscreenChanged;

        public AppBarService()
        {
            _callback = RegisterWindowMessage("WinIsland.AppBarMessage");
        }

        public void Reserve(IntPtr hwnd, PixelRect monitorBounds, int heightPx)
        {
            if (hwnd == IntPtr.Zero || heightPx <= 0) return;
            _hwnd = hwnd;
            _monitor = monitorBounds;
            _height = heightPx;
            try
            {
                if (!_registered)
                {
                    var data = New();
                    data.uCallbackMessage = _callback;
                    _registered = SHAppBarMessage(ABM_NEW, ref data) != UIntPtr.Zero;
                    if (!_registered) return;
                }
                ApplyPosition();
            }
            catch (Exception ex)
            {
                AppPaths.Log("App bar reservation failed: " + ex.Message);
            }
        }

        private void ApplyPosition()
        {
            var data = New();
            data.uEdge = ABE_TOP;
            data.rc = new PixelRect { Left = _monitor.Left, Top = _monitor.Top, Right = _monitor.Right, Bottom = _monitor.Top + _height };
            SHAppBarMessage(ABM_QUERYPOS, ref data);
            // QUERYPOS may push us below a top taskbar; keep our requested thickness.
            data.rc.Bottom = data.rc.Top + _height;
            SHAppBarMessage(ABM_SETPOS, ref data);
        }

        public void Remove()
        {
            if (!_registered) return;
            try
            {
                var data = New();
                SHAppBarMessage(ABM_REMOVE, ref data);
            }
            catch { }
            _registered = false;
        }

        /// <summary>Call from the window procedure. Returns true when the message was ours.</summary>
        public bool HandleMessage(int msg, IntPtr wParam, IntPtr lParam)
        {
            if (!_registered) return false;
            if (msg == (int)_callback)
            {
                switch (wParam.ToInt32())
                {
                    case ABN_POSCHANGED:
                        ApplyPosition();
                        break;
                    case ABN_FULLSCREENAPP:
                        FullscreenChanged?.Invoke(lParam != IntPtr.Zero);
                        break;
                }
                return true;
            }
            if (msg == 0x0006 /* WM_ACTIVATE */)
            {
                var data = New();
                SHAppBarMessage(ABM_ACTIVATE, ref data);
            }
            else if (msg == 0x0047 /* WM_WINDOWPOSCHANGED */)
            {
                var data = New();
                SHAppBarMessage(ABM_WINDOWPOSCHANGED, ref data);
            }
            return false;
        }

        private APPBARDATA New() => new APPBARDATA { cbSize = Marshal.SizeOf<APPBARDATA>(), hWnd = _hwnd };

        public void Dispose() => Remove();
    }
}
