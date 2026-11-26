using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;
using WinIsland.Core;

namespace WinIsland.Services
{
    public sealed class ClipItem
    {
        public string Kind { get; set; }          // text, image, files
        public string Text { get; set; }
        public string[] Files { get; set; }
        public BitmapSource Image { get; set; }
        public string Preview { get; set; }
        public string Glyph => Kind == "image" ? "" : Kind == "files" ? "" : "";
        public DateTime Time { get; set; } = DateTime.Now;
    }

    /// <summary>
    /// Clipboard history kept in memory only (never written to disk). Content that password managers mark
    /// as private ("ExcludeClipboardContentFromMonitorProcessing") is ignored.
    /// </summary>
    public sealed class ClipboardService
    {
        public ObservableCollection<ClipItem> Items { get; } = new ObservableCollection<ClipItem>();
        public int Capacity { get; set; } = 12;
        private DateTime _ignoreUntil = DateTime.MinValue;

        /// <summary>Raised with the new item after a copy.</summary>
        public event Action<ClipItem> Copied;

        public void OnClipboardUpdate()
        {
            if (DateTime.UtcNow < _ignoreUntil) return;
            ClipItem item = null;
            for (int attempt = 0; attempt < 3 && item == null; attempt++)
            {
                try
                {
                    var data = Clipboard.GetDataObject();
                    if (data == null) return;
                    var formats = data.GetFormats();
                    if (formats.Contains("ExcludeClipboardContentFromMonitorProcessing") ||
                        formats.Contains("Clipboard Viewer Ignore")) return;
                    if (formats.Contains("CanIncludeInClipboardHistory") && data.GetData("CanIncludeInClipboardHistory") is MemoryStream ms
                        && ms.Length >= 4 && BitConverter.ToInt32(ms.ToArray(), 0) == 0) return;

                    if (Clipboard.ContainsFileDropList())
                    {
                        var files = Clipboard.GetFileDropList().Cast<string>().ToArray();
                        if (files.Length == 0) return;
                        item = new ClipItem
                        {
                            Kind = "files",
                            Files = files,
                            Preview = files.Length == 1 ? Path.GetFileName(files[0]) : $"{files.Length} files",
                        };
                    }
                    else if (Clipboard.ContainsImage())
                    {
                        var img = Clipboard.GetImage();
                        if (img == null) return;
                        var thumb = new TransformedBitmap(img, new ScaleTransform(
                            Math.Min(1, 160.0 / Math.Max(1, img.PixelWidth)), Math.Min(1, 160.0 / Math.Max(1, img.PixelWidth))));
                        thumb.Freeze();
                        item = new ClipItem { Kind = "image", Image = img, Preview = $"Image {img.PixelWidth}×{img.PixelHeight}" };
                        item.Image = thumb;
                        item.Text = null;
                        _lastFullImage = img;
                    }
                    else if (Clipboard.ContainsText())
                    {
                        var text = Clipboard.GetText();
                        if (string.IsNullOrWhiteSpace(text)) return;
                        var oneLine = string.Join(" ", text.Split(new[] { '\r', '\n', '\t' }, StringSplitOptions.RemoveEmptyEntries)).Trim();
                        item = new ClipItem { Kind = "text", Text = text, Preview = oneLine.Length > 120 ? oneLine.Substring(0, 120) + "…" : oneLine };
                    }
                    else
                    {
                        return;
                    }
                }
                catch (COMException)
                {
                    System.Threading.Thread.Sleep(40); // clipboard busy
                }
                catch (Exception ex)
                {
                    AppPaths.Log("Clipboard read failed: " + ex.Message);
                    return;
                }
            }
            if (item == null) return;

            var dup = Items.FirstOrDefault(i => i.Kind == item.Kind && i.Preview == item.Preview && i.Text == item.Text);
            if (dup != null) Items.Remove(dup);
            Items.Insert(0, item);
            while (Items.Count > Capacity) Items.RemoveAt(Items.Count - 1);
            Copied?.Invoke(item);
        }

        private BitmapSource _lastFullImage;

        public void CopyBack(ClipItem item)
        {
            try
            {
                _ignoreUntil = DateTime.UtcNow.AddMilliseconds(600);
                if (item.Kind == "text") Clipboard.SetText(item.Text);
                else if (item.Kind == "files")
                {
                    var list = new System.Collections.Specialized.StringCollection();
                    list.AddRange(item.Files);
                    Clipboard.SetFileDropList(list);
                }
                else if (item.Kind == "image") Clipboard.SetImage(Items.IndexOf(item) == 0 && _lastFullImage != null ? _lastFullImage : item.Image);
                Items.Remove(item);
                Items.Insert(0, item);
            }
            catch (Exception ex)
            {
                AppPaths.Log("Clipboard write failed: " + ex.Message);
            }
        }

        public void Clear() => Items.Clear();
    }

    /// <summary>Announces finished downloads in the user's Downloads folder.</summary>
    public sealed class DownloadWatcher : IDisposable
    {
        private static readonly string[] TempExtensions = { ".crdownload", ".part", ".partial", ".tmp", ".download", ".opdownload", ".!ut", ".aria2" };
        private readonly Dispatcher _ui;
        private FileSystemWatcher _watcher;
        private readonly Dictionary<string, DateTime> _pending = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> _announced = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly DispatcherTimer _check;

        public event Action<string> Completed;
        public string Folder { get; private set; }

        [DllImport("shell32.dll")]
        private static extern int SHGetKnownFolderPath([MarshalAs(UnmanagedType.LPStruct)] Guid id, uint flags, IntPtr token, out IntPtr path);

        public DownloadWatcher(Dispatcher ui)
        {
            _ui = ui;
            _check = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(700) };
            _check.Tick += (s, e) => CheckPending();
        }

        private static string DownloadsPath()
        {
            try
            {
                if (SHGetKnownFolderPath(new Guid("374DE290-123F-4565-9164-39C4925E467B"), 0, IntPtr.Zero, out var p) == 0)
                {
                    var path = Marshal.PtrToStringUni(p);
                    Marshal.FreeCoTaskMem(p);
                    return path;
                }
            }
            catch { }
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
        }

        public void Start()
        {
            if (_watcher != null) return;
            try
            {
                Folder = DownloadsPath();
                if (!Directory.Exists(Folder)) return;
                _watcher = new FileSystemWatcher(Folder)
                {
                    NotifyFilter = NotifyFilters.FileName | NotifyFilters.Size | NotifyFilters.LastWrite,
                    IncludeSubdirectories = false,
                    EnableRaisingEvents = true,
                };
                _watcher.Created += (s, e) => Queue(e.FullPath);
                _watcher.Renamed += (s, e) => Queue(e.FullPath);
                _watcher.Changed += (s, e) => Queue(e.FullPath);
                _check.Start();
            }
            catch (Exception ex)
            {
                AppPaths.Log("Download watcher failed: " + ex.Message);
            }
        }

        public void Stop()
        {
            _check.Stop();
            _watcher?.Dispose();
            _watcher = null;
        }

        private void Queue(string path)
        {
            var name = Path.GetFileName(path);
            var ext = Path.GetExtension(path).ToLowerInvariant();
            if (string.IsNullOrEmpty(name) || name.StartsWith("~$") || name.StartsWith(".") ||
                name.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase) || TempExtensions.Contains(ext)) return;
            _ui.InvokeAsync(() => { if (!_announced.Contains(path)) _pending[path] = DateTime.UtcNow; });
        }

        private void CheckPending()
        {
            foreach (var kv in _pending.ToList())
            {
                if ((DateTime.UtcNow - kv.Value).TotalMilliseconds < 1500) continue; // must be quiet for a moment
                _pending.Remove(kv.Key);
                try
                {
                    if (!File.Exists(kv.Key)) continue;
                    using (File.Open(kv.Key, FileMode.Open, FileAccess.Read, FileShare.Read)) { } // still being written?
                }
                catch (IOException)
                {
                    _pending[kv.Key] = DateTime.UtcNow;
                    continue;
                }
                catch { continue; }
                _announced.Add(kv.Key);
                Completed?.Invoke(kv.Key);
            }
        }

        public void Dispose() => Stop();
    }

    /// <summary>CPU, memory and network throughput, sampled once a second.</summary>
    public sealed class SystemStatsService
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct FILETIME { public uint Low, High; public ulong Value => ((ulong)High << 32) | Low; }

        [StructLayout(LayoutKind.Sequential)]
        private struct MEMORYSTATUSEX
        {
            public uint dwLength, dwMemoryLoad;
            public ulong ullTotalPhys, ullAvailPhys, ullTotalPageFile, ullAvailPageFile, ullTotalVirtual, ullAvailVirtual, ullAvailExtendedVirtual;
        }

        [DllImport("kernel32.dll")] private static extern bool GetSystemTimes(out FILETIME idle, out FILETIME kernel, out FILETIME user);
        [DllImport("kernel32.dll")] private static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX status);

        private ulong _idle, _kernel, _user;
        private long _rx, _tx;
        private DateTime _netStamp;

        public double Cpu { get; private set; }
        public double Memory { get; private set; }
        public double MemoryUsedGb { get; private set; }
        public double MemoryTotalGb { get; private set; }
        public double DownBytesPerSec { get; private set; }
        public double UpBytesPerSec { get; private set; }

        public void Sample()
        {
            try
            {
                if (GetSystemTimes(out var idle, out var kernel, out var user))
                {
                    ulong di = idle.Value - _idle, dk = kernel.Value - _kernel, du = user.Value - _user;
                    if (_kernel != 0 && dk + du > 0) Cpu = Math.Max(0, Math.Min(1, 1.0 - (double)di / (dk + du)));
                    _idle = idle.Value; _kernel = kernel.Value; _user = user.Value;
                }

                var mem = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
                if (GlobalMemoryStatusEx(ref mem))
                {
                    Memory = mem.dwMemoryLoad / 100.0;
                    MemoryTotalGb = mem.ullTotalPhys / 1073741824.0;
                    MemoryUsedGb = (mem.ullTotalPhys - mem.ullAvailPhys) / 1073741824.0;
                }

                long rx = 0, tx = 0;
                foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (nic.OperationalStatus != OperationalStatus.Up || nic.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                    var st = nic.GetIPv4Statistics();
                    rx += st.BytesReceived;
                    tx += st.BytesSent;
                }
                var now = DateTime.UtcNow;
                if (_netStamp != default)
                {
                    double secs = Math.Max(0.2, (now - _netStamp).TotalSeconds);
                    DownBytesPerSec = Math.Max(0, (rx - _rx) / secs);
                    UpBytesPerSec = Math.Max(0, (tx - _tx) / secs);
                }
                _rx = rx; _tx = tx; _netStamp = now;
            }
            catch (Exception ex)
            {
                AppPaths.Log("Stats sample failed: " + ex.Message);
            }
        }

        public static string Rate(double bytesPerSec)
        {
            if (bytesPerSec >= 1024 * 1024) return (bytesPerSec / 1048576).ToString("0.0", CultureInfo.InvariantCulture) + " MB/s";
            if (bytesPerSec >= 1024) return (bytesPerSec / 1024).ToString("0", CultureInfo.InvariantCulture) + " KB/s";
            return bytesPerSec.ToString("0", CultureInfo.InvariantCulture) + " B/s";
        }
    }

    /// <summary>Current weather from Open-Meteo (free, no API key). Location: the configured city, else IP-based.</summary>
    public sealed class WeatherService
    {
        private static readonly HttpClient Http = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
        private DateTime _lastFetch = DateTime.MinValue;
        private string _lastKey;

        public bool HasData { get; private set; }
        public double Temperature { get; private set; }
        public double High { get; private set; }
        public double Low { get; private set; }
        public int Code { get; private set; }
        public bool IsDay { get; private set; } = true;
        public string Place { get; private set; }
        public string Unit { get; private set; } = "C";
        public event Action Updated;

        static WeatherService()
        {
            Http.DefaultRequestHeaders.UserAgent.ParseAdd("WinIsland/1.3");
        }

        public async Task RefreshAsync(string city, string unit, bool force = false)
        {
            string key = (city ?? "") + "|" + unit;
            if (!force && key == _lastKey && DateTime.UtcNow - _lastFetch < TimeSpan.FromMinutes(20)) return;
            _lastKey = key;
            _lastFetch = DateTime.UtcNow;
            try
            {
                double lat, lon;
                string place;
                if (!string.IsNullOrWhiteSpace(city))
                {
                    var geo = await Http.GetStringAsync("https://geocoding-api.open-meteo.com/v1/search?count=1&name=" + Uri.EscapeDataString(city.Trim()));
                    using (var doc = JsonDocument.Parse(geo))
                    {
                        if (!doc.RootElement.TryGetProperty("results", out var results) || results.GetArrayLength() == 0) return;
                        var r = results[0];
                        lat = r.GetProperty("latitude").GetDouble();
                        lon = r.GetProperty("longitude").GetDouble();
                        place = r.GetProperty("name").GetString();
                    }
                }
                else
                {
                    var ip = await Http.GetStringAsync("https://ipapi.co/json/");
                    using (var doc = JsonDocument.Parse(ip))
                    {
                        lat = doc.RootElement.GetProperty("latitude").GetDouble();
                        lon = doc.RootElement.GetProperty("longitude").GetDouble();
                        place = doc.RootElement.TryGetProperty("city", out var c) ? c.GetString() : "";
                    }
                }

                string u = unit == "F" ? "&temperature_unit=fahrenheit" : "";
                var url = string.Format(CultureInfo.InvariantCulture,
                    "https://api.open-meteo.com/v1/forecast?latitude={0}&longitude={1}&current=temperature_2m,weather_code,is_day&daily=temperature_2m_max,temperature_2m_min&forecast_days=1&timezone=auto{2}",
                    lat, lon, u);
                var json = await Http.GetStringAsync(url);
                using (var doc = JsonDocument.Parse(json))
                {
                    var cur = doc.RootElement.GetProperty("current");
                    Temperature = cur.GetProperty("temperature_2m").GetDouble();
                    Code = cur.GetProperty("weather_code").GetInt32();
                    IsDay = cur.GetProperty("is_day").GetInt32() == 1;
                    var daily = doc.RootElement.GetProperty("daily");
                    High = daily.GetProperty("temperature_2m_max")[0].GetDouble();
                    Low = daily.GetProperty("temperature_2m_min")[0].GetDouble();
                }
                Place = place;
                Unit = unit == "F" ? "F" : "C";
                HasData = true;
                Updated?.Invoke();
            }
            catch (Exception ex)
            {
                AppPaths.Log("Weather failed: " + ex.Message);
            }
        }

        /// <summary>Symbol (Segoe UI Symbol) and short description for a WMO weather code.</summary>
        public (string symbol, string text) Describe()
        {
            int c = Code;
            if (c == 0) return (IsDay ? "☀" : "☾", IsDay ? "Sunny" : "Clear");
            if (c <= 2) return ("⛅", "Partly Cloudy");
            if (c == 3) return ("☁", "Cloudy");
            if (c == 45 || c == 48) return ("☁", "Fog");
            if (c >= 51 && c <= 67) return ("☂", c >= 61 ? "Rain" : "Drizzle");
            if (c >= 71 && c <= 77) return ("❄", "Snow");
            if (c >= 80 && c <= 82) return ("☂", "Showers");
            if (c >= 85 && c <= 86) return ("❄", "Snow Showers");
            if (c >= 95) return ("⛈", "Thunderstorm");
            return ("☁", "Cloudy");
        }
    }

    /// <summary>One-tap system actions for the Home page.</summary>
    public static class QuickActions
    {
        [DllImport("user32.dll")] private static extern bool LockWorkStation();
        [DllImport("user32.dll")] private static extern IntPtr PostMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr SendMessageTimeout(IntPtr hWnd, int msg, IntPtr wParam, string lParam, int flags, int timeout, out IntPtr result);

        private const string ThemeKey = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";

        public static void Screenshot()
        {
            try { Process.Start(new ProcessStartInfo("ms-screenclip:") { UseShellExecute = true }); } catch { }
        }

        public static void Lock()
        {
            try { LockWorkStation(); } catch { }
        }

        public static void DisplayOff(IntPtr hwnd)
        {
            // SC_MONITORPOWER: 2 = off. Any input wakes the screens.
            try { PostMessage(hwnd, 0x0112 /* WM_SYSCOMMAND */, new IntPtr(0xF170), new IntPtr(2)); } catch { }
        }

        public static bool IsDarkMode()
        {
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(ThemeKey))
                    return k?.GetValue("AppsUseLightTheme") is int v && v == 0;
            }
            catch { return false; }
        }

        /// <summary>Toggles Windows light/dark mode for apps and the system. Returns the new state (true = dark).</summary>
        public static bool ToggleDarkMode()
        {
            bool dark = !IsDarkMode();
            try
            {
                using (var k = Registry.CurrentUser.CreateSubKey(ThemeKey))
                {
                    k.SetValue("AppsUseLightTheme", dark ? 0 : 1, RegistryValueKind.DWord);
                    k.SetValue("SystemUsesLightTheme", dark ? 0 : 1, RegistryValueKind.DWord);
                }
                SendMessageTimeout(new IntPtr(0xFFFF), 0x001A /* WM_SETTINGCHANGE */, IntPtr.Zero, "ImmersiveColorSet", 0x0002, 1000, out _);
            }
            catch (Exception ex)
            {
                AppPaths.Log("Dark mode toggle failed: " + ex.Message);
            }
            return dark;
        }
    }
}
