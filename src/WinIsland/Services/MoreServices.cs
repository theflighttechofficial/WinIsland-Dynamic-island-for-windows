using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Threading;
using WinIsland.Core;

namespace WinIsland.Services
{
    #region Focus (Pomodoro)

    public enum FocusPhase { Idle, Focus, ShortBreak, LongBreak }

    /// <summary>Pomodoro focus sessions: focus, short breaks, and a long break every few rounds.</summary>
    public sealed class FocusService
    {
        private readonly DispatcherTimer _tick;
        private DateTime _endUtc;
        private TimeSpan _remainingWhenPaused;

        public FocusPhase Phase { get; private set; }
        public bool Paused { get; private set; }
        public int CompletedRounds { get; private set; }
        public TimeSpan Total { get; private set; }
        public int FocusMinutes { get; set; } = 25;
        public int BreakMinutes { get; set; } = 5;
        public int LongBreakMinutes { get; set; } = 15;
        public int RoundsBeforeLongBreak { get; set; } = 4;

        public event Action Changed;
        public event Action Tick;
        /// <summary>(phase that just ended, phase that starts next)</summary>
        public event Action<FocusPhase, FocusPhase> PhaseEnded;

        public bool IsActive => Phase != FocusPhase.Idle;
        public TimeSpan Remaining => Phase == FocusPhase.Idle ? TimeSpan.Zero
            : Paused ? _remainingWhenPaused
            : (_endUtc > DateTime.UtcNow ? _endUtc - DateTime.UtcNow : TimeSpan.Zero);
        public double Progress => Total.TotalSeconds <= 0 ? 0 : 1 - Remaining.TotalSeconds / Total.TotalSeconds;

        public FocusService()
        {
            _tick = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
            _tick.Tick += (s, e) =>
            {
                if (Phase == FocusPhase.Idle || Paused) return;
                if (DateTime.UtcNow >= _endUtc) Advance(true);
                else Tick?.Invoke();
            };
        }

        public void StartFocus() => Begin(FocusPhase.Focus);

        private void Begin(FocusPhase phase)
        {
            Phase = phase;
            Paused = false;
            int minutes = phase == FocusPhase.Focus ? FocusMinutes : phase == FocusPhase.LongBreak ? LongBreakMinutes : BreakMinutes;
            Total = TimeSpan.FromMinutes(Math.Max(1, minutes));
            _endUtc = DateTime.UtcNow + Total;
            _tick.Start();
            Changed?.Invoke();
        }

        private FocusPhase NextPhase()
        {
            if (Phase != FocusPhase.Focus) return FocusPhase.Focus;
            return (CompletedRounds + 1) % Math.Max(1, RoundsBeforeLongBreak) == 0 ? FocusPhase.LongBreak : FocusPhase.ShortBreak;
        }

        /// <summary>Moves to the next phase (finished = true when the time ran out).</summary>
        public void Advance(bool finished)
        {
            if (Phase == FocusPhase.Idle) return;
            var ended = Phase;
            var next = NextPhase();
            if (ended == FocusPhase.Focus && finished) CompletedRounds++;
            Begin(next);
            if (finished) PhaseEnded?.Invoke(ended, next);
        }

        public void TogglePause()
        {
            if (Phase == FocusPhase.Idle) return;
            if (Paused)
            {
                _endUtc = DateTime.UtcNow + _remainingWhenPaused;
                Paused = false;
            }
            else
            {
                _remainingWhenPaused = Remaining;
                Paused = true;
            }
            Changed?.Invoke();
        }

        public void Stop()
        {
            Phase = FocusPhase.Idle;
            Paused = false;
            CompletedRounds = 0;
            _tick.Stop();
            Changed?.Invoke();
        }

        public static string Label(FocusPhase p) =>
            p == FocusPhase.Focus ? "Focus" : p == FocusPhase.LongBreak ? "Long Break" : p == FocusPhase.ShortBreak ? "Break" : "";
    }

    #endregion

    #region Calendar (ICS feed)

    public sealed class CalendarEvent
    {
        public string Title { get; set; }
        public DateTime Start { get; set; }   // local time
        public DateTime End { get; set; }
        public string Location { get; set; }
        public string JoinUrl { get; set; }
        public string TimeText => Start.ToString("t", CultureInfo.CurrentCulture) + " – " + End.ToString("t", CultureInfo.CurrentCulture);
    }

    /// <summary>
    /// Reads a calendar from its private iCal address (Google Calendar: Settings › your calendar › "Secret address in iCal
    /// format"; Outlook: Settings › Calendar › Shared calendars › Publish › ICS). No sign-in needed.
    /// Supports one-off events and simple DAILY / WEEKLY recurrences.
    /// </summary>
    public sealed class CalendarService
    {
        private static readonly HttpClient Http = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        private static readonly Regex JoinLink = new Regex(@"https://[^\s""<>\\]*(meet\.google\.com|zoom\.us|teams\.microsoft\.com|teams\.live\.com|webex\.com|whereby\.com)[^\s""<>\\]*",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private DateTime _lastFetch = DateTime.MinValue;
        private string _lastUrl;
        private List<CalendarEvent> _all = new List<CalendarEvent>();

        public IReadOnlyList<CalendarEvent> Events => _all;
        public event Action Updated;

        public IEnumerable<CalendarEvent> Upcoming(DateTime now, TimeSpan window) =>
            _all.Where(e => e.End > now && e.Start < now + window).OrderBy(e => e.Start);

        public async Task RefreshAsync(string url, bool force = false)
        {
            if (string.IsNullOrWhiteSpace(url)) { _all = new List<CalendarEvent>(); return; }
            url = url.Trim();
            if (url.StartsWith("webcal://", StringComparison.OrdinalIgnoreCase)) url = "https://" + url.Substring(9);
            if (!force && url == _lastUrl && DateTime.UtcNow - _lastFetch < TimeSpan.FromMinutes(10)) return;
            _lastUrl = url;
            _lastFetch = DateTime.UtcNow;
            try
            {
                var ics = await Http.GetStringAsync(url);
                _all = Parse(ics, DateTime.Now.Date.AddDays(-1), DateTime.Now.Date.AddDays(3));
                Updated?.Invoke();
            }
            catch (Exception ex)
            {
                AppPaths.Log("Calendar fetch failed: " + ex.Message);
            }
        }

        private static List<string> Unfold(string ics)
        {
            var lines = new List<string>();
            foreach (var raw in ics.Replace("\r\n", "\n").Split('\n'))
            {
                if ((raw.StartsWith(" ") || raw.StartsWith("\t")) && lines.Count > 0) lines[lines.Count - 1] += raw.Substring(1);
                else lines.Add(raw);
            }
            return lines;
        }

        private static string Unescape(string v) =>
            v.Replace("\\n", " ").Replace("\\N", " ").Replace("\\,", ",").Replace("\\;", ";").Replace("\\\\", "\\").Trim();

        private static DateTime? ParseDate(string name, string value, out bool allDay)
        {
            allDay = name.Contains("VALUE=DATE") && !name.Contains("VALUE=DATE-TIME") || value.Length == 8;
            try
            {
                if (allDay) return DateTime.ParseExact(value.Substring(0, 8), "yyyyMMdd", CultureInfo.InvariantCulture);
                bool utc = value.EndsWith("Z");
                var dt = DateTime.ParseExact(value.TrimEnd('Z').Substring(0, 15), "yyyyMMdd'T'HHmmss", CultureInfo.InvariantCulture);
                if (utc) return DateTime.SpecifyKind(dt, DateTimeKind.Utc).ToLocalTime();
                var m = Regex.Match(name, "TZID=([^;:]+)");
                if (m.Success)
                {
                    var tz = FindZone(m.Groups[1].Value.Trim('"'));
                    if (tz != null) return TimeZoneInfo.ConvertTime(dt, tz, TimeZoneInfo.Local);
                }
                return dt; // floating time = local
            }
            catch
            {
                return null;
            }
        }

        private static TimeZoneInfo FindZone(string id)
        {
            try { return TimeZoneInfo.FindSystemTimeZoneById(id); } catch { }
            try
            {
                if (TimeZoneInfo.TryConvertIanaIdToWindowsId(id, out var win)) return TimeZoneInfo.FindSystemTimeZoneById(win);
            }
            catch { }
            return null;
        }

        private static List<CalendarEvent> Parse(string ics, DateTime from, DateTime to)
        {
            var result = new List<CalendarEvent>();
            Dictionary<string, (string name, string value)> ev = null;
            foreach (var line in Unfold(ics))
            {
                if (line == "BEGIN:VEVENT") { ev = new Dictionary<string, (string, string)>(); continue; }
                if (line == "END:VEVENT" && ev != null)
                {
                    Expand(ev, from, to, result);
                    ev = null;
                    continue;
                }
                if (ev == null) continue;
                int colon = line.IndexOf(':');
                if (colon <= 0) continue;
                var name = line.Substring(0, colon);
                var key = name.Split(';')[0].ToUpperInvariant();
                if (!ev.ContainsKey(key)) ev[key] = (name, line.Substring(colon + 1));
            }
            return result.OrderBy(e => e.Start).ToList();
        }

        private static void Expand(Dictionary<string, (string name, string value)> ev, DateTime from, DateTime to, List<CalendarEvent> result)
        {
            if (!ev.TryGetValue("DTSTART", out var ds)) return;
            if (ev.TryGetValue("STATUS", out var status) && status.value.Equals("CANCELLED", StringComparison.OrdinalIgnoreCase)) return;
            var start = ParseDate(ds.name, ds.value, out bool allDay);
            if (start == null || allDay) return; // all-day events are not meetings
            DateTime end = start.Value.AddHours(1);
            if (ev.TryGetValue("DTEND", out var de) && ParseDate(de.name, de.value, out _) is DateTime e) end = e;
            var duration = end - start.Value;

            string title = ev.TryGetValue("SUMMARY", out var su) ? Unescape(su.value) : "Event";
            string location = ev.TryGetValue("LOCATION", out var lo) ? Unescape(lo.value) : null;
            string text = string.Join(" ", new[] { "LOCATION", "DESCRIPTION", "URL", "X-GOOGLE-CONFERENCE" }
                .Where(ev.ContainsKey).Select(k => ev[k].value.Replace("\\n", " ")));
            var join = JoinLink.Match(text);

            var occurrences = new List<DateTime> { start.Value };
            if (ev.TryGetValue("RRULE", out var rr))
            {
                var parts = rr.value.Split(';').Select(p => p.Split('=')).Where(p => p.Length == 2)
                    .ToDictionary(p => p[0].ToUpperInvariant(), p => p[1]);
                string freq = parts.TryGetValue("FREQ", out var f) ? f : "";
                int interval = parts.TryGetValue("INTERVAL", out var iv) && int.TryParse(iv, out var ivn) ? Math.Max(1, ivn) : 1;
                int count = parts.TryGetValue("COUNT", out var c) && int.TryParse(c, out var cn) ? cn : int.MaxValue;
                DateTime until = DateTime.MaxValue;
                if (parts.TryGetValue("UNTIL", out var u)) until = ParseDate("UNTIL", u, out _) ?? DateTime.MaxValue;
                var byDay = parts.TryGetValue("BYDAY", out var bd)
                    ? bd.Split(',').Select(d => d.Length >= 2 ? d.Substring(d.Length - 2) : d).ToList() : null;

                occurrences.Clear();
                int made = 0;
                if (freq == "DAILY")
                {
                    for (var d = start.Value; d <= until && d < to && made < count; d = d.AddDays(interval)) { occurrences.Add(d); made++; }
                }
                else if (freq == "WEEKLY")
                {
                    string[] codes = { "SU", "MO", "TU", "WE", "TH", "FR", "SA" };
                    var days = byDay ?? new List<string> { codes[(int)start.Value.DayOfWeek] };
                    var weekStart = start.Value.Date.AddDays(-(int)start.Value.DayOfWeek);
                    for (var w = weekStart; w < to && made < count; w = w.AddDays(7 * interval))
                    {
                        for (int i = 0; i < 7 && made < count; i++)
                        {
                            var d = w.AddDays(i).Add(start.Value.TimeOfDay);
                            if (d < start.Value || d > until || !days.Contains(codes[i])) continue;
                            occurrences.Add(d);
                            made++;
                        }
                    }
                }
                else
                {
                    occurrences.Add(start.Value);
                }
            }

            foreach (var o in occurrences)
            {
                if (o + duration < from || o > to) continue;
                result.Add(new CalendarEvent { Title = title, Start = o, End = o + duration, Location = location, JoinUrl = join.Success ? join.Value : null });
            }
        }
    }

    #endregion

    #region Per-app volume (Core Audio sessions)

    [ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IAudioSessionManager2
    {
        [PreserveSig] int GetAudioSessionControl(IntPtr sessionGuid, int flags, out IntPtr control);
        [PreserveSig] int GetSimpleAudioVolume(IntPtr sessionGuid, int flags, out IntPtr volume);
        [PreserveSig] int GetSessionEnumerator(out IAudioSessionEnumerator enumerator);
        [PreserveSig] int RegisterSessionNotification(IntPtr notification);
        [PreserveSig] int UnregisterSessionNotification(IntPtr notification);
        [PreserveSig] int RegisterDuckNotification([MarshalAs(UnmanagedType.LPWStr)] string sessionId, IntPtr notification);
        [PreserveSig] int UnregisterDuckNotification(IntPtr notification);
    }

    [ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IAudioSessionEnumerator
    {
        [PreserveSig] int GetCount(out int count);
        [PreserveSig] int GetSession(int index, out IAudioSessionControl2 session);
    }

    [ComImport, Guid("bfb7ff88-7239-4fc9-8fa2-07c950be9c6d"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IAudioSessionControl2
    {
        // IAudioSessionControl
        [PreserveSig] int GetState(out int state);
        [PreserveSig] int GetDisplayName([MarshalAs(UnmanagedType.LPWStr)] out string name);
        [PreserveSig] int SetDisplayName([MarshalAs(UnmanagedType.LPWStr)] string name, ref Guid context);
        [PreserveSig] int GetIconPath([MarshalAs(UnmanagedType.LPWStr)] out string path);
        [PreserveSig] int SetIconPath([MarshalAs(UnmanagedType.LPWStr)] string path, ref Guid context);
        [PreserveSig] int GetGroupingParam(out Guid grouping);
        [PreserveSig] int SetGroupingParam(ref Guid grouping, ref Guid context);
        [PreserveSig] int RegisterAudioSessionNotification(IntPtr client);
        [PreserveSig] int UnregisterAudioSessionNotification(IntPtr client);
        // IAudioSessionControl2
        [PreserveSig] int GetSessionIdentifier([MarshalAs(UnmanagedType.LPWStr)] out string id);
        [PreserveSig] int GetSessionInstanceIdentifier([MarshalAs(UnmanagedType.LPWStr)] out string id);
        [PreserveSig] int GetProcessId(out uint pid);
        [PreserveSig] int IsSystemSoundsSession();
        [PreserveSig] int SetDuckingPreference([MarshalAs(UnmanagedType.Bool)] bool optOut);
    }

    [ComImport, Guid("87CE5498-68D6-44E5-9215-6DA47EF883D8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface ISimpleAudioVolume
    {
        [PreserveSig] int SetMasterVolume(float level, ref Guid context);
        [PreserveSig] int GetMasterVolume(out float level);
        [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, ref Guid context);
        [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
    }

    public sealed class MixerApp
    {
        internal ISimpleAudioVolume Volume;
        public uint ProcessId { get; set; }
        public string Name { get; set; }
        public ImageSource Icon { get; set; }
        public double Level { get; set; }
        public bool Muted { get; set; }
    }

    /// <summary>Lists apps that are playing sound and changes their individual volume.</summary>
    public sealed class AudioMixerService
    {
        private static readonly Guid IID_IAudioSessionManager2 = new Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F");
        private Guid _context = Guid.NewGuid();

        public ObservableCollection<MixerApp> Apps { get; } = new ObservableCollection<MixerApp>();

        public void Refresh()
        {
            foreach (var old in Apps)
                if (old.Volume != null) Marshal.ReleaseComObject(old.Volume);
            Apps.Clear();
            IMMDeviceEnumerator enumerator = null;
            IMMDevice device = null;
            try
            {
                enumerator = (IMMDeviceEnumerator)new MMDeviceEnumeratorComObject();
                if (enumerator.GetDefaultAudioEndpoint(0, 1, out device) != 0 || device == null) return;
                var iid = IID_IAudioSessionManager2;
                if (device.Activate(ref iid, 0x17, IntPtr.Zero, out var obj) != 0) return;
                var manager = (IAudioSessionManager2)obj;
                if (manager.GetSessionEnumerator(out var sessions) != 0 || sessions == null) return;
                sessions.GetCount(out int count);
                var seen = new HashSet<string>();
                for (int i = 0; i < count; i++)
                {
                    if (sessions.GetSession(i, out var control) != 0 || control == null) continue;
                    control.GetState(out int state);
                    if (state == 2 /* expired */ || control.IsSystemSoundsSession() == 0) { Marshal.ReleaseComObject(control); continue; }
                    control.GetProcessId(out uint pid);
                    string name = null, exe = null;
                    try
                    {
                        var p = Process.GetProcessById((int)pid);
                        name = p.MainWindowTitle;
                        try { exe = p.MainModule?.FileName; } catch { }
                        var desc = exe != null ? FileVersionInfo.GetVersionInfo(exe).FileDescription : null;
                        name = !string.IsNullOrWhiteSpace(desc) ? desc : p.ProcessName;
                    }
                    catch
                    {
                        control.GetDisplayName(out name);
                    }
                    if (string.IsNullOrWhiteSpace(name) || !seen.Add(name)) { Marshal.ReleaseComObject(control); continue; }

                    var vol = control as ISimpleAudioVolume;
                    if (vol == null) { Marshal.ReleaseComObject(control); continue; }
                    vol.GetMasterVolume(out float level);
                    vol.GetMute(out bool muted);
                    Apps.Add(new MixerApp
                    {
                        Volume = vol,
                        ProcessId = pid,
                        Name = name,
                        Icon = exe != null ? IconHelper.ForPath(exe) : null,
                        Level = level,
                        Muted = muted,
                    });
                }
                Marshal.ReleaseComObject(sessions);
                Marshal.ReleaseComObject(manager);
            }
            catch (Exception ex)
            {
                AppPaths.Log("Mixer refresh failed: " + ex.Message);
            }
            finally
            {
                if (device != null) Marshal.ReleaseComObject(device);
                if (enumerator != null) Marshal.ReleaseComObject(enumerator);
            }
        }

        public void SetLevel(MixerApp app, double level)
        {
            try
            {
                app.Level = Math.Max(0, Math.Min(1, level));
                app.Volume?.SetMasterVolume((float)app.Level, ref _context);
                if (app.Muted && app.Level > 0) { app.Volume?.SetMute(false, ref _context); app.Muted = false; }
            }
            catch { }
        }
    }

    #endregion

    #region Live captions (mirrors Windows 11 Live Captions)

    /// <summary>
    /// Starts Windows 11 Live Captions, hides its window and mirrors the caption text into the island
    /// using UI Automation. Requires Windows 11 22H2 or later.
    /// </summary>
    public sealed class CaptionsService
    {
        [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
        [DllImport("user32.dll")] private static extern IntPtr FindWindow(string cls, string title);
        [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr h, int cmd);
        [DllImport("user32.dll")] private static extern int GetWindowLong(IntPtr h, int index);
        [DllImport("user32.dll")] private static extern int SetWindowLong(IntPtr h, int index, int value);

        private readonly DispatcherTimer _poll;
        private System.Windows.Automation.AutomationElement _text;
        private IntPtr _window;
        private int _attempts;

        public bool Running { get; private set; }
        public string Text { get; private set; } = "";
        public event Action Changed;
        public event Action<string> Failed;

        public CaptionsService()
        {
            _poll = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
            _poll.Tick += (s, e) => Poll();
        }

        public static bool IsAvailable =>
            File.Exists(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "LiveCaptions.exe"));

        public void Start()
        {
            if (Running) return;
            if (!IsAvailable) { Failed?.Invoke("Live Captions needs Windows 11 22H2 or later"); return; }
            try
            {
                if (Process.GetProcessesByName("LiveCaptions").Length == 0)
                    Process.Start(new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "LiveCaptions.exe")) { UseShellExecute = true });
                Running = true;
                _attempts = 0;
                _text = null;
                Text = "Listening…";
                _poll.Start();
                Changed?.Invoke();
            }
            catch (Exception ex)
            {
                Failed?.Invoke(ex.Message);
            }
        }

        public void Stop()
        {
            if (!Running) return;
            Running = false;
            _poll.Stop();
            _text = null;
            try
            {
                foreach (var p in Process.GetProcessesByName("LiveCaptions")) { p.CloseMainWindow(); p.Dispose(); }
            }
            catch { }
            Changed?.Invoke();
        }

        private void Poll()
        {
            try
            {
                if (_text == null)
                {
                    _window = FindWindow("LiveCaptionsDesktopWindow", null);
                    if (_window == IntPtr.Zero)
                    {
                        if (++_attempts > 60) { Stop(); Failed?.Invoke("Live Captions did not start"); }
                        return;
                    }
                    // keep Live Captions running but out of sight: off-screen and out of the taskbar / Alt+Tab
                    SetWindowLong(_window, -20, GetWindowLong(_window, -20) | 0x80 /* WS_EX_TOOLWINDOW */);
                    SetWindowPos(_window, IntPtr.Zero, -32000, -32000, 0, 0, 0x0001 | 0x0004 | 0x0010);
                    var root = System.Windows.Automation.AutomationElement.FromHandle(_window);
                    _text = root?.FindFirst(System.Windows.Automation.TreeScope.Descendants,
                        new System.Windows.Automation.PropertyCondition(System.Windows.Automation.AutomationElement.AutomationIdProperty, "CaptionsTextBlock"));
                    if (_text == null) return;
                }

                var name = _text.Current.Name ?? "";
                name = name.Replace("\r", " ").Replace("\n", " ").Trim();
                if (name.Length == 0 || name == Text) return;
                Text = name.Length > 400 ? name.Substring(name.Length - 400) : name;
                Changed?.Invoke();
            }
            catch (System.Windows.Automation.ElementNotAvailableException)
            {
                _text = null;
            }
            catch (Exception ex)
            {
                AppPaths.Log("Captions poll failed: " + ex.Message);
                _text = null;
            }
        }
    }

    #endregion
}
