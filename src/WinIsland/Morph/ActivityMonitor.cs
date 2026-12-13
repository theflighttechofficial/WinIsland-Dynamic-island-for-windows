using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Threading;
using WinIsland.Core;

namespace WinIsland.Morph
{
    /// <summary>
    /// Watches what the user is doing that the island's existing services do not already report:
    /// the foreground app and its title (WinEvent hooks), time since the last input (GetLastInputInfo)
    /// and whether something is busy (busy cursor or a known build process). All events are raised on
    /// the dispatcher thread that created the monitor. Media, audio, battery, calls and notifications
    /// come from the island's own services; see IslandWindow.Orb.cs.
    /// </summary>
    public sealed class ActivityMonitor : IDisposable
    {
        private const uint EVENT_SYSTEM_FOREGROUND = 0x0003;
        private const uint EVENT_OBJECT_NAMECHANGE = 0x800C;
        private const uint WINEVENT_OUTOFCONTEXT = 0x0000;
        private const uint WINEVENT_SKIPOWNPROCESS = 0x0002;
        private const int OBJID_WINDOW = 0;
        private const int CHILDID_SELF = 0;
        private const int CURSOR_SHOWING = 0x0001;
        private const int IDC_WAIT = 32514, IDC_APPSTARTING = 32650;

        private delegate void WinEventProc(IntPtr hook, uint ev, IntPtr hwnd, int obj, int child, uint thread, uint time);

        [DllImport("user32.dll")]
        private static extern IntPtr SetWinEventHook(uint min, uint max, IntPtr mod, WinEventProc cb, uint pid, uint tid, uint flags);
        [DllImport("user32.dll")]
        private static extern bool UnhookWinEvent(IntPtr hook);
        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetWindowText(IntPtr hwnd, StringBuilder sb, int max);
        [DllImport("user32.dll")]
        private static extern bool GetLastInputInfo(ref LASTINPUTINFO info);
        [DllImport("user32.dll")]
        private static extern bool GetCursorInfo(ref CURSORINFO info);
        [DllImport("user32.dll")]
        private static extern IntPtr LoadCursor(IntPtr instance, IntPtr name);

        [StructLayout(LayoutKind.Sequential)]
        private struct LASTINPUTINFO { public uint cbSize; public uint dwTime; }

        [StructLayout(LayoutKind.Sequential)]
        private struct POINT { public int X, Y; }

        [StructLayout(LayoutKind.Sequential)]
        private struct CURSORINFO { public int cbSize; public int flags; public IntPtr hCursor; public POINT pt; }

        private readonly WinEventProc _proc;           // field reference: the GC must not collect the callback
        private readonly DispatcherTimer _debounce;
        private readonly DispatcherTimer _poll;
        private readonly StringBuilder _title = new(512);
        private readonly IntPtr _waitCursor, _startingCursor;
        private readonly uint _ownPid = (uint)Environment.ProcessId;

        private IntPtr _foregroundHook, _nameHook;
        private uint _nameHookPid;
        private string _lastProcess, _lastTitle;
        private int _pollCount;
        private bool _busyCursor, _busyProcess, _busy;
        private HashSet<string> _loadingProcesses = new(StringComparer.OrdinalIgnoreCase);

        public ActivityMonitor()
        {
            _proc = OnWinEvent;
            _debounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(150) };
            _debounce.Tick += (s, e) => { _debounce.Stop(); ReadForeground(); };
            _poll = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            _poll.Tick += (s, e) => Poll();
            _waitCursor = LoadCursor(IntPtr.Zero, new IntPtr(IDC_WAIT));
            _startingCursor = LoadCursor(IntPtr.Zero, new IntPtr(IDC_APPSTARTING));
        }

        /// <summary>(process name without .exe, lower case; window title). Debounced by 150 ms.</summary>
        public event Action<string, string> ForegroundChanged;

        /// <summary>Seconds since the last keyboard or mouse input, raised every second.</summary>
        public event Action<double> IdleTick;

        /// <summary>True while the system cursor shows "busy" or a loading process runs.</summary>
        public event Action<bool> BusyChanged;

        public string ForegroundProcess => _lastProcess;
        public string ForegroundTitle => _lastTitle;
        public bool Busy => _busy;

        public void SetLoadingProcesses(IEnumerable<string> names)
        {
            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (names != null)
                foreach (var n in names)
                    if (!string.IsNullOrWhiteSpace(n)) set.Add(OrbConfig.Normalize(n));
            _loadingProcesses = set;
            if (set.Count == 0) SetBusyProcess(false);
        }

        public void Start()
        {
            if (_foregroundHook == IntPtr.Zero)
                _foregroundHook = SetWinEventHook(EVENT_SYSTEM_FOREGROUND, EVENT_SYSTEM_FOREGROUND, IntPtr.Zero, _proc,
                    0, 0, WINEVENT_OUTOFCONTEXT | WINEVENT_SKIPOWNPROCESS);
            if (_foregroundHook == IntPtr.Zero) AppPaths.Log("Orb: SetWinEventHook(foreground) failed.");
            _poll.Start();
            ReadForeground();
            Poll();
        }

        private void OnWinEvent(IntPtr hook, uint ev, IntPtr hwnd, int obj, int child, uint thread, uint time)
        {
            // WINEVENT_OUTOFCONTEXT: this runs on the thread that set the hook (the UI thread).
            if (obj != OBJID_WINDOW || child != CHILDID_SELF || hwnd == IntPtr.Zero) return;
            if (ev == EVENT_OBJECT_NAMECHANGE && hwnd != GetForegroundWindow()) return;
            _debounce.Stop();
            _debounce.Start();
        }

        private void ReadForeground()
        {
            var hwnd = GetForegroundWindow();
            if (hwnd == IntPtr.Zero) return;
            GetWindowThreadProcessId(hwnd, out var pid);
            if (pid == 0 || pid == _ownPid) return;      // our own windows (debug panel) do not change context

            // Title changes (browser tabs) are only interesting for the foreground app, so the name-change
            // hook follows the foreground process instead of listening to every window in the system.
            if (pid != _nameHookPid)
            {
                if (_nameHook != IntPtr.Zero) UnhookWinEvent(_nameHook);
                _nameHook = SetWinEventHook(EVENT_OBJECT_NAMECHANGE, EVENT_OBJECT_NAMECHANGE, IntPtr.Zero, _proc,
                    pid, 0, WINEVENT_OUTOFCONTEXT);
                _nameHookPid = pid;
            }

            _title.Clear();
            GetWindowText(hwnd, _title, _title.Capacity);
            string title = _title.ToString();
            string process = "";
            try
            {
                using var p = System.Diagnostics.Process.GetProcessById((int)pid);
                process = OrbConfig.Normalize(p.ProcessName);
            }
            catch { /* process ended or access denied */ }

            if (process == _lastProcess && title == _lastTitle) return;
            _lastProcess = process;
            _lastTitle = title;
            ForegroundChanged?.Invoke(process, title);
        }

        private void Poll()
        {
            var info = new LASTINPUTINFO { cbSize = (uint)Marshal.SizeOf<LASTINPUTINFO>() };
            if (GetLastInputInfo(ref info))
            {
                uint idleMs = unchecked((uint)Environment.TickCount - info.dwTime);
                IdleTick?.Invoke(idleMs / 1000.0);
            }

            var ci = new CURSORINFO { cbSize = Marshal.SizeOf<CURSORINFO>() };
            bool cursorBusy = GetCursorInfo(ref ci) && (ci.flags & CURSOR_SHOWING) != 0 &&
                              (ci.hCursor == _waitCursor || ci.hCursor == _startingCursor);
            if (cursorBusy != _busyCursor) { _busyCursor = cursorBusy; RaiseBusy(); }

            // the process list is comparatively expensive: every 3 s is plenty for builds
            if (_loadingProcesses.Count > 0 && ++_pollCount % 3 == 0) SetBusyProcess(AnyLoadingProcess());
        }

        private bool AnyLoadingProcess()
        {
            System.Diagnostics.Process[] all = null;
            try
            {
                all = System.Diagnostics.Process.GetProcesses();
                foreach (var p in all)
                    if (_loadingProcesses.Contains(p.ProcessName)) return true;
                return false;
            }
            catch { return false; }
            finally
            {
                if (all != null) foreach (var p in all) p.Dispose();
            }
        }

        private void SetBusyProcess(bool on)
        {
            if (on == _busyProcess) return;
            _busyProcess = on;
            RaiseBusy();
        }

        private void RaiseBusy()
        {
            bool busy = _busyCursor || _busyProcess;
            if (busy == _busy) return;
            _busy = busy;
            BusyChanged?.Invoke(busy);
        }

        public void Dispose()
        {
            _debounce.Stop();
            _poll.Stop();
            if (_foregroundHook != IntPtr.Zero) { UnhookWinEvent(_foregroundHook); _foregroundHook = IntPtr.Zero; }
            if (_nameHook != IntPtr.Zero) { UnhookWinEvent(_nameHook); _nameHook = IntPtr.Zero; }
            _nameHookPid = 0;
        }
    }
}
