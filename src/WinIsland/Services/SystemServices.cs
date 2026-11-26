using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Management;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Threading;
using Microsoft.Win32;
using WinIsland.Core;

namespace WinIsland.Services
{
    /// <summary>Battery level and AC state (polled; cheap).</summary>
    public sealed class BatteryService : IDisposable
    {
        private readonly DispatcherTimer _timer;
        private bool _initialized;

        public bool HasBattery { get; private set; }
        public int Percent { get; private set; } = 100;
        public bool Charging { get; private set; }
        /// <summary>Windows Battery Saver (the iPhone's Low Power Mode).</summary>
        public bool Saver { get; private set; }
        public event Action<bool> SaverChanged;

        public event Action PluggedIn;
        public event Action Unplugged;
        public event Action Changed;
        public event Action FullyCharged;
        /// <summary>Raised once each time the level drops to or below the given threshold.</summary>
        public event Action<int> LowBattery;

        public int LowThreshold { get; set; } = 20;
        private bool _lowRaised;
        private bool _fullRaised;

        public BatteryService()
        {
            _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
            _timer.Tick += (s, e) => Poll();
        }

        public void Start()
        {
            Poll();
            _timer.Start();
        }

        public void Poll()
        {
            if (!Native.GetSystemPowerStatus(out var st)) return;
            bool hasBattery = st.BatteryFlag != 128 && st.BatteryFlag != 255;
            int pct = st.BatteryLifePercent <= 100 ? st.BatteryLifePercent : 100;
            bool charging = st.ACLineStatus == 1;
            bool saver = st.SystemStatusFlag == 1;
            if (_initialized && saver != Saver) { Saver = saver; SaverChanged?.Invoke(saver); }
            Saver = saver;

            bool changed = pct != Percent || charging != Charging || hasBattery != HasBattery;
            bool wasCharging = Charging;
            HasBattery = hasBattery;
            Percent = pct;
            Charging = charging;

            if (_initialized && hasBattery)
            {
                if (charging && !wasCharging) { PluggedIn?.Invoke(); _lowRaised = false; }
                if (!charging && wasCharging) { Unplugged?.Invoke(); _fullRaised = false; }

                if (!charging && pct <= LowThreshold && !_lowRaised) { _lowRaised = true; LowBattery?.Invoke(pct); }
                if (pct > LowThreshold + 2) _lowRaised = false;

                if (charging && pct >= 100 && !_fullRaised) { _fullRaised = true; FullyCharged?.Invoke(); }
            }
            else if (!_initialized)
            {
                _fullRaised = charging && pct >= 100;
                _lowRaised = pct <= LowThreshold;
            }

            _initialized = true;
            if (changed) Changed?.Invoke();
        }

        public void Dispose() => _timer.Stop();
    }

    /// <summary>Laptop panel brightness through WMI (external monitors usually do not support this).</summary>
    public sealed class BrightnessService : IDisposable
    {
        private readonly Dispatcher _ui;
        private ManagementEventWatcher _watcher;

        public bool IsSupported { get; private set; }
        public int Brightness { get; private set; } = -1;
        public event Action<int> Changed;

        public BrightnessService(Dispatcher ui) { _ui = ui; }

        public void Start()
        {
            Task.Run(() =>
            {
                try
                {
                    using (var searcher = new ManagementObjectSearcher("root\\WMI", "SELECT CurrentBrightness FROM WmiMonitorBrightness"))
                    {
                        foreach (ManagementObject mo in searcher.Get())
                        {
                            Brightness = Convert.ToInt32(mo["CurrentBrightness"]);
                            IsSupported = true;
                            break;
                        }
                    }

                    if (!IsSupported) return;
                    _watcher = new ManagementEventWatcher(new ManagementScope("root\\WMI"),
                        new EventQuery("SELECT * FROM WmiMonitorBrightnessEvent"));
                    _watcher.EventArrived += (s, e) =>
                    {
                        try
                        {
                            int value = Convert.ToInt32(e.NewEvent["Brightness"]);
                            _ui.InvokeAsync(() =>
                            {
                                if (value == Brightness) return;
                                Brightness = value;
                                Changed?.Invoke(value);
                            });
                        }
                        catch { }
                    };
                    _watcher.Start();
                }
                catch (Exception ex)
                {
                    IsSupported = false;
                    AppPaths.Log("Brightness not supported: " + ex.Message);
                }
            });
        }

        public void Set(int percent)
        {
            if (!IsSupported) return;
            percent = Math.Max(0, Math.Min(100, percent));
            Task.Run(() =>
            {
                try
                {
                    using (var searcher = new ManagementObjectSearcher("root\\WMI", "SELECT * FROM WmiMonitorBrightnessMethods"))
                    {
                        foreach (ManagementObject mo in searcher.Get())
                        {
                            mo.InvokeMethod("WmiSetBrightness", new object[] { (uint)1, (byte)percent });
                            break;
                        }
                    }
                }
                catch (Exception ex)
                {
                    AppPaths.Log("Set brightness failed: " + ex.Message);
                }
            });
        }

        public void Dispose()
        {
            try { _watcher?.Stop(); _watcher?.Dispose(); } catch { }
        }
    }

    /// <summary>Camera / microphone in-use detection, read from the same registry store the Windows privacy icons use.</summary>
    public sealed class PrivacyService : IDisposable
    {
        private const string Root = @"Software\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\";
        private readonly DispatcherTimer _timer;

        public bool CameraInUse { get; private set; }
        public bool MicInUse { get; private set; }
        public string CameraApp { get; private set; }
        public string MicApp { get; private set; }
        /// <summary>Screen capture through Windows Graphics Capture (Snipping Tool video, Teams/Zoom share, OBS window capture...).</summary>
        public bool ScreenCaptureInUse { get; private set; }
        public string ScreenCaptureApp { get; private set; }
        public event Action Changed;

        public PrivacyService()
        {
            _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1500) };
            _timer.Tick += (s, e) => Poll();
        }

        public void Start() { Poll(); _timer.Start(); }

        public void Stop()
        {
            _timer.Stop();
            if (CameraInUse || MicInUse || ScreenCaptureInUse)
            {
                CameraInUse = MicInUse = ScreenCaptureInUse = false;
                Changed?.Invoke();
            }
        }

        private void Poll()
        {
            var cam = Check("webcam");
            var mic = Check("microphone");
            var cap = Check("graphicsCaptureProgrammatic");
            if (!cap.inUse) cap = Check("graphicsCaptureWithoutBorder");
            bool changed = cam.inUse != CameraInUse || mic.inUse != MicInUse || cap.inUse != ScreenCaptureInUse
                           || mic.app != MicApp || cap.app != ScreenCaptureApp;
            CameraInUse = cam.inUse; CameraApp = cam.app;
            MicInUse = mic.inUse; MicApp = mic.app;
            ScreenCaptureInUse = cap.inUse; ScreenCaptureApp = cap.app;
            if (changed) Changed?.Invoke();
        }

        private static (bool inUse, string app) Check(string capability)
        {
            try
            {
                using (var root = Registry.CurrentUser.OpenSubKey(Root + capability))
                {
                    if (root == null) return (false, null);
                    foreach (var name in root.GetSubKeyNames())
                    {
                        if (name == "NonPackaged")
                        {
                            using (var np = root.OpenSubKey(name))
                            {
                                if (np == null) continue;
                                foreach (var exe in np.GetSubKeyNames())
                                    if (InUse(np, exe)) return (true, PrettyExe(exe));
                            }
                        }
                        else if (InUse(root, name))
                        {
                            int us = name.IndexOf('_');
                            var pkg = us > 0 ? name.Substring(0, us) : name;
                            int dot = pkg.LastIndexOf('.');
                            return (true, dot >= 0 ? pkg.Substring(dot + 1) : pkg);
                        }
                    }
                }
            }
            catch { }
            return (false, null);
        }

        private static bool InUse(RegistryKey parent, string sub)
        {
            using (var k = parent.OpenSubKey(sub))
            {
                if (k == null) return false;
                var start = k.GetValue("LastUsedTimeStart");
                var stop = k.GetValue("LastUsedTimeStop");
                return start is long s && s > 0 && stop is long e && e == 0;
            }
        }

        private static string PrettyExe(string key)
        {
            var path = key.Replace('#', '\\');
            var name = Path.GetFileNameWithoutExtension(path);
            return string.IsNullOrEmpty(name) ? "An app" : char.ToUpperInvariant(name[0]) + name.Substring(1);
        }

        public void Dispose() => _timer.Stop();
    }

    public enum TimerState { Idle, Running, Paused }

    /// <summary>Countdown timer activity.</summary>
    public sealed class TimerService
    {
        private readonly DispatcherTimer _tick;
        private DateTime _endUtc;
        private TimeSpan _remainingWhenPaused;

        public TimerState State { get; private set; }
        public TimeSpan Total { get; private set; }
        public event Action Changed;
        public event Action Tick;
        public event Action Finished;

        public TimeSpan Remaining =>
            State == TimerState.Running ? (_endUtc - DateTime.UtcNow < TimeSpan.Zero ? TimeSpan.Zero : _endUtc - DateTime.UtcNow)
            : State == TimerState.Paused ? _remainingWhenPaused : TimeSpan.Zero;

        public double Progress => Total.TotalSeconds <= 0 ? 0 : Remaining.TotalSeconds / Total.TotalSeconds;

        public TimerService()
        {
            _tick = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
            _tick.Tick += (s, e) =>
            {
                if (State != TimerState.Running) return;
                if (DateTime.UtcNow >= _endUtc)
                {
                    State = TimerState.Idle;
                    _tick.Stop();
                    Changed?.Invoke();
                    Finished?.Invoke();
                    return;
                }
                Tick?.Invoke();
            };
        }

        public void Start(TimeSpan duration)
        {
            Total = duration;
            _endUtc = DateTime.UtcNow + duration;
            State = TimerState.Running;
            _tick.Start();
            Changed?.Invoke();
        }

        public void Pause()
        {
            if (State != TimerState.Running) return;
            _remainingWhenPaused = Remaining;
            State = TimerState.Paused;
            Changed?.Invoke();
        }

        public void Resume()
        {
            if (State != TimerState.Paused) return;
            _endUtc = DateTime.UtcNow + _remainingWhenPaused;
            State = TimerState.Running;
            _tick.Start();
            Changed?.Invoke();
        }

        public void Toggle()
        {
            if (State == TimerState.Running) Pause();
            else if (State == TimerState.Paused) Resume();
        }

        public void AddMinute()
        {
            if (State == TimerState.Running) _endUtc = _endUtc.AddMinutes(1);
            else if (State == TimerState.Paused) _remainingWhenPaused += TimeSpan.FromMinutes(1);
            else return;
            Total += TimeSpan.FromMinutes(1);
            Changed?.Invoke();
        }

        public void Cancel()
        {
            State = TimerState.Idle;
            _tick.Stop();
            Changed?.Invoke();
        }
    }

    /// <summary>Stopwatch activity with laps.</summary>
    public sealed class StopwatchService
    {
        private readonly System.Diagnostics.Stopwatch _sw = new System.Diagnostics.Stopwatch();
        private readonly DispatcherTimer _tick;
        public List<TimeSpan> Laps { get; } = new List<TimeSpan>();
        public bool IsRunning => _sw.IsRunning;
        public TimeSpan Elapsed => _sw.Elapsed;
        public bool IsActive => _sw.IsRunning || _sw.Elapsed > TimeSpan.Zero;
        public event Action Changed;
        public event Action Tick;

        public StopwatchService()
        {
            _tick = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
            _tick.Tick += (s, e) => Tick?.Invoke();
        }

        public void StartOrPause()
        {
            if (_sw.IsRunning) { _sw.Stop(); _tick.Stop(); }
            else { _sw.Start(); _tick.Start(); }
            Changed?.Invoke();
        }

        public void LapOrReset()
        {
            if (_sw.IsRunning) Laps.Insert(0, _sw.Elapsed);
            else { _sw.Reset(); Laps.Clear(); }
            Changed?.Invoke();
        }

        public void Reset()
        {
            _sw.Reset();
            _tick.Stop();
            Laps.Clear();
            Changed?.Invoke();
        }
    }

    public sealed class ShelfItem
    {
        public string Path { get; set; }
        public string Name => System.IO.Path.GetFileName(Path.TrimEnd('\\'));
        public System.Windows.Media.ImageSource Icon { get; set; }
    }

    /// <summary>"AirDrop-like" shelf: drop files on the island, drag them out later. Stores references, not copies.</summary>
    public sealed class ShelfService
    {
        public System.Collections.ObjectModel.ObservableCollection<ShelfItem> Items { get; } =
            new System.Collections.ObjectModel.ObservableCollection<ShelfItem>();

        public event Action Changed;

        public void Load()
        {
            try
            {
                if (!File.Exists(AppPaths.ShelfFile)) return;
                var paths = System.Text.Json.JsonSerializer.Deserialize<List<string>>(File.ReadAllText(AppPaths.ShelfFile));
                if (paths == null) return;
                foreach (var p in paths.Where(p => File.Exists(p) || Directory.Exists(p)))
                    Items.Add(new ShelfItem { Path = p, Icon = IconHelper.ForPath(p) });
            }
            catch (Exception ex)
            {
                AppPaths.Log("Shelf load failed: " + ex.Message);
            }
        }

        public int Add(IEnumerable<string> paths)
        {
            int added = 0;
            foreach (var p in paths)
            {
                if (Items.Any(i => string.Equals(i.Path, p, StringComparison.OrdinalIgnoreCase))) continue;
                Items.Add(new ShelfItem { Path = p, Icon = IconHelper.ForPath(p) });
                added++;
            }
            Save();
            Changed?.Invoke();
            return added;
        }

        public void Remove(ShelfItem item)
        {
            Items.Remove(item);
            Save();
            Changed?.Invoke();
        }

        public void Clear()
        {
            Items.Clear();
            Save();
            Changed?.Invoke();
        }

        private void Save()
        {
            try
            {
                File.WriteAllText(AppPaths.ShelfFile, System.Text.Json.JsonSerializer.Serialize(Items.Select(i => i.Path).ToList()));
            }
            catch { }
        }
    }

    internal static class IconHelper
    {
        public static System.Windows.Media.ImageSource ForPath(string path)
        {
            try
            {
                var info = new Native.SHFILEINFO();
                var r = Native.SHGetFileInfo(path, 0, ref info, (uint)Marshal.SizeOf<Native.SHFILEINFO>(), Native.SHGFI_ICON | Native.SHGFI_LARGEICON);
                if (r == IntPtr.Zero || info.hIcon == IntPtr.Zero) return null;
                var src = System.Windows.Interop.Imaging.CreateBitmapSourceFromHIcon(info.hIcon,
                    System.Windows.Int32Rect.Empty, System.Windows.Media.Imaging.BitmapSizeOptions.FromEmptyOptions());
                Native.DestroyIcon(info.hIcon);
                src.Freeze();
                return src;
            }
            catch
            {
                return null;
            }
        }
    }

    /// <summary>Bluetooth connect / disconnect of paired devices (Classic and LE).</summary>
    public sealed class BluetoothService : IDisposable
    {
        private const string IsConnectedProp = "System.Devices.Aep.IsConnected";
        private readonly Dispatcher _ui;
        private readonly List<Windows.Devices.Enumeration.DeviceWatcher> _watchers = new List<Windows.Devices.Enumeration.DeviceWatcher>();
        private readonly Dictionary<string, (string name, bool connected)> _devices = new Dictionary<string, (string, bool)>();
        private readonly HashSet<Windows.Devices.Enumeration.DeviceWatcher> _completed = new HashSet<Windows.Devices.Enumeration.DeviceWatcher>();

        /// <summary>(device name, connected)</summary>
        public event Action<string, bool> ConnectionChanged;
        /// <summary>(device name, battery percent) when a connected device reports its battery (hands-free profile).</summary>
        public event Action<string, int> BatteryReported;

        private const string BatteryProp = "{104EA319-6EE2-4701-BD47-8DDBF425BBE5} 2";

        /// <summary>Best effort: headsets and phones that support the hands-free profile publish their battery level.</summary>
        public async void QueryBattery(string name)
        {
            try
            {
                for (int attempt = 0; attempt < 3; attempt++)
                {
                    await System.Threading.Tasks.Task.Delay(1500);
                    var devices = await Windows.Devices.Enumeration.DeviceInformation.FindAllAsync(
                        "System.Devices.DeviceInstanceId:~<\"BTH\"", new[] { BatteryProp },
                        Windows.Devices.Enumeration.DeviceInformationKind.Device);
                    foreach (var d in devices)
                    {
                        if (!d.Properties.TryGetValue(BatteryProp, out var v) || v == null) continue;
                        if (string.IsNullOrEmpty(d.Name) || !(name.IndexOf(d.Name, StringComparison.OrdinalIgnoreCase) >= 0 ||
                                                              d.Name.IndexOf(name, StringComparison.OrdinalIgnoreCase) >= 0)) continue;
                        int pct = Convert.ToInt32(v);
                        if (pct <= 0 || pct > 100) continue;
                        _ = _ui.InvokeAsync(() => BatteryReported?.Invoke(name, pct));
                        return;
                    }
                }
            }
            catch (Exception ex)
            {
                AppPaths.Log("Bluetooth battery query failed: " + ex.Message);
            }
        }

        public BluetoothService(Dispatcher ui) { _ui = ui; }

        public void Start()
        {
            try
            {
                var props = new[] { IsConnectedProp };
                Add(Windows.Devices.Enumeration.DeviceInformation.CreateWatcher(
                    Windows.Devices.Bluetooth.BluetoothDevice.GetDeviceSelectorFromPairingState(true), props,
                    Windows.Devices.Enumeration.DeviceInformationKind.AssociationEndpoint));
                Add(Windows.Devices.Enumeration.DeviceInformation.CreateWatcher(
                    Windows.Devices.Bluetooth.BluetoothLEDevice.GetDeviceSelectorFromPairingState(true), props,
                    Windows.Devices.Enumeration.DeviceInformationKind.AssociationEndpoint));
            }
            catch (Exception ex)
            {
                AppPaths.Log("Bluetooth watcher failed: " + ex.Message);
            }
        }

        private void Add(Windows.Devices.Enumeration.DeviceWatcher w)
        {
            w.Added += (s, info) =>
            {
                bool connected = info.Properties.TryGetValue(IsConnectedProp, out var v) && v is bool b && b;
                _ui.InvokeAsync(() => { _devices[info.Id] = (info.Name, connected); });
            };
            w.Updated += (s, upd) =>
            {
                if (!upd.Properties.TryGetValue(IsConnectedProp, out var v) || !(v is bool connected)) return;
                _ui.InvokeAsync(() =>
                {
                    if (!_devices.TryGetValue(upd.Id, out var known)) return;
                    if (known.connected == connected) return;
                    _devices[upd.Id] = (known.name, connected);
                    if (_completed.Contains(s) && !string.IsNullOrWhiteSpace(known.name))
                        ConnectionChanged?.Invoke(known.name, connected);
                });
            };
            w.Removed += (s, upd) => _ui.InvokeAsync(() => _devices.Remove(upd.Id));
            w.EnumerationCompleted += (s, o) => _ui.InvokeAsync(() => _completed.Add(s));
            _watchers.Add(w);
            w.Start();
        }

        public void Dispose()
        {
            foreach (var w in _watchers)
            {
                try { w.Stop(); } catch { }
            }
            _watchers.Clear();
        }
    }

    /// <summary>Network connectivity changes.</summary>
    public sealed class NetworkService : IDisposable
    {
        private readonly Dispatcher _ui;
        private readonly DispatcherTimer _debounce;
        private bool? _lastOnline;
        private string _lastName;

        /// <summary>(online, network name, isWifi)</summary>
        public event Action<bool, string, bool> StatusChanged;

        public NetworkService(Dispatcher ui)
        {
            _ui = ui;
            _debounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1500) };
            _debounce.Tick += (s, e) => { _debounce.Stop(); Evaluate(true); };
        }

        public void Start()
        {
            Evaluate(false);
            Windows.Networking.Connectivity.NetworkInformation.NetworkStatusChanged += OnStatusChanged;
        }

        private void OnStatusChanged(object sender)
        {
            _ui.InvokeAsync(() => { _debounce.Stop(); _debounce.Start(); });
        }

        private void Evaluate(bool raise)
        {
            try
            {
                var profile = Windows.Networking.Connectivity.NetworkInformation.GetInternetConnectionProfile();
                bool online = profile != null && profile.GetNetworkConnectivityLevel() ==
                              Windows.Networking.Connectivity.NetworkConnectivityLevel.InternetAccess;
                string name = profile?.ProfileName ?? "";
                bool wifi = profile?.IsWlanConnectionProfile ?? false;
                if (raise && (_lastOnline != online || (online && name != _lastName)))
                    StatusChanged?.Invoke(online, name, wifi);
                _lastOnline = online;
                _lastName = name;
            }
            catch (Exception ex)
            {
                AppPaths.Log("Network status failed: " + ex.Message);
            }
        }

        public void Dispose()
        {
            Windows.Networking.Connectivity.NetworkInformation.NetworkStatusChanged -= OnStatusChanged;
            _debounce.Stop();
        }
    }

    /// <summary>
    /// Mirrors Windows toast notifications. Requires the user to allow notification access
    /// (Settings &gt; Privacy &gt; Notifications). Some Windows builds only allow this for packaged apps,
    /// in which case the service reports itself unavailable.
    /// </summary>
    public sealed class NotificationService : IDisposable
    {
        private readonly DispatcherTimer _poll;
        private readonly HashSet<uint> _seen = new HashSet<uint>();
        private Windows.UI.Notifications.Management.UserNotificationListener _listener;
        private bool _primed;
        private bool _busy;

        public bool IsAvailable { get; private set; }
        /// <summary>(app name, title, body)</summary>
        public event Action<string, string, string> Received;

        public NotificationService()
        {
            _poll = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
            _poll.Tick += async (s, e) => await PollAsync();
        }

        public async Task<bool> StartAsync()
        {
            try
            {
                _listener = Windows.UI.Notifications.Management.UserNotificationListener.Current;
                var access = await _listener.RequestAccessAsync();
                IsAvailable = access == Windows.UI.Notifications.Management.UserNotificationListenerAccessStatus.Allowed;
                if (!IsAvailable)
                {
                    AppPaths.Log("Notification access: " + access);
                    return false;
                }
                await PollAsync();
                _poll.Start();
                return true;
            }
            catch (Exception ex)
            {
                IsAvailable = false;
                AppPaths.Log("Notification listener unavailable: " + ex.Message);
                return false;
            }
        }

        public void Stop() => _poll.Stop();

        private async Task PollAsync()
        {
            if (_listener == null || _busy) return;
            _busy = true;
            try
            {
                var list = await _listener.GetNotificationsAsync(Windows.UI.Notifications.NotificationKinds.Toast);
                foreach (var n in list)
                {
                    if (!_seen.Add(n.Id) || !_primed) continue;
                    string app = n.AppInfo?.DisplayInfo?.DisplayName ?? "Notification";
                    string title = "", body = "";
                    var binding = n.Notification?.Visual?.GetBinding(Windows.UI.Notifications.KnownNotificationBindings.ToastGeneric);
                    if (binding != null)
                    {
                        var texts = binding.GetTextElements().Select(t => t.Text).Where(t => !string.IsNullOrWhiteSpace(t)).ToList();
                        if (texts.Count > 0) title = texts[0];
                        if (texts.Count > 1) body = string.Join(" ", texts.Skip(1));
                    }
                    Received?.Invoke(app, title, body);
                }
                _primed = true;
            }
            catch (Exception ex)
            {
                AppPaths.Log("Notification poll failed: " + ex.Message);
            }
            finally
            {
                _busy = false;
            }
        }

        public void Dispose() => _poll.Stop();
    }

    /// <summary>Detects fullscreen apps on the island's monitor.</summary>
    public sealed class FullscreenWatcher : IDisposable
    {
        private readonly DispatcherTimer _timer;
        private readonly Func<IntPtr> _ownHandle;
        public bool IsFullscreen { get; private set; }
        public IntPtr MonitorHandle { get; set; }
        public event Action Changed;

        public FullscreenWatcher(Func<IntPtr> ownHandle)
        {
            _ownHandle = ownHandle;
            _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(800) };
            _timer.Tick += (s, e) => Check();
        }

        public void Start() => _timer.Start();

        public void Stop()
        {
            _timer.Stop();
            if (IsFullscreen) { IsFullscreen = false; Changed?.Invoke(); }
        }

        private void Check()
        {
            bool fs = false;
            try
            {
                var hwnd = Native.GetForegroundWindow();
                if (hwnd != IntPtr.Zero && hwnd != _ownHandle() && hwnd != Native.GetShellWindow() && hwnd != Native.GetDesktopWindow())
                {
                    var sb = new StringBuilder(64);
                    Native.GetClassName(hwnd, sb, sb.Capacity);
                    var cls = sb.ToString();
                    if (cls != "Progman" && cls != "WorkerW" && cls != "Shell_TrayWnd" && cls != "Windows.UI.Core.CoreWindow"
                        && Native.GetWindowRect(hwnd, out var rect))
                    {
                        var mon = Native.MonitorFromWindow(hwnd, 2);
                        if (MonitorHandle == IntPtr.Zero || mon == MonitorHandle)
                        {
                            var m = MonitorHelper.GetMonitors().FirstOrDefault(x => x.Handle == mon);
                            if (m != null)
                            {
                                bool covers = rect.Left <= m.Bounds.Left && rect.Top <= m.Bounds.Top &&
                                              rect.Right >= m.Bounds.Right && rect.Bottom >= m.Bounds.Bottom;
                                // With an auto-hiding taskbar, a normal maximized window also covers the whole screen.
                                // Real fullscreen (games, F11, videos) has no title bar and is not "maximized".
                                long style = Native.GetWindowLongPtr(hwnd, Native.GWL_STYLE).ToInt64();
                                bool hasCaption = (style & Native.WS_CAPTION) == Native.WS_CAPTION;
                                fs = covers && !(hasCaption && Native.IsZoomed(hwnd));
                            }
                        }
                    }
                }
            }
            catch { }

            if (fs != IsFullscreen)
            {
                IsFullscreen = fs;
                Changed?.Invoke();
            }
        }

        public void Dispose() => _timer.Stop();
    }

    /// <summary>Low-level keyboard hook used to take over the volume keys (hides the Windows volume flyout).</summary>
    public sealed class KeyboardHook : IDisposable
    {
        private Native.LowLevelKeyboardProc _proc;
        private IntPtr _hook = IntPtr.Zero;

        /// <summary>(virtual key, isKeyDown) → return true to swallow the key.</summary>
        public Func<int, bool, bool> Handler { get; set; }

        public bool IsInstalled => _hook != IntPtr.Zero;

        public void Install()
        {
            if (_hook != IntPtr.Zero) return;
            _proc = Callback;
            _hook = Native.SetWindowsHookEx(Native.WH_KEYBOARD_LL, _proc, Native.GetModuleHandle(null), 0);
            if (_hook == IntPtr.Zero) AppPaths.Log("Keyboard hook failed: " + Marshal.GetLastWin32Error());
        }

        public void Uninstall()
        {
            if (_hook == IntPtr.Zero) return;
            Native.UnhookWindowsHookEx(_hook);
            _hook = IntPtr.Zero;
        }

        private IntPtr Callback(int nCode, IntPtr wParam, IntPtr lParam)
        {
            if (nCode >= 0 && Handler != null)
            {
                int msg = wParam.ToInt32();
                var kb = Marshal.PtrToStructure<Native.KBDLLHOOKSTRUCT>(lParam);
                bool down = msg == Native.WM_KEYDOWN || msg == Native.WM_SYSKEYDOWN;
                bool up = msg == Native.WM_KEYUP || msg == Native.WM_SYSKEYUP;
                if ((down || up) && Handler(kb.vkCode, down))
                    return new IntPtr(1);
            }
            return Native.CallNextHookEx(_hook, nCode, wParam, lParam);
        }

        public void Dispose() => Uninstall();
    }
}
