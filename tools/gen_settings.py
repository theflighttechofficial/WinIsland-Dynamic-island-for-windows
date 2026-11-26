# Generates src/WinIsland.Core/IslandSettings.cs from a compact spec.
# Run: python3 tools/gen_settings.py
import os

SPEC = """
# General
bool   IslandEnabled          true      Master switch for the island
bool   StartWithWindows       false     Launch the island at sign-in
bool   ShowTrayIcon           true      Show tray icon
int    MonitorIndex           0         0 = primary display, 1.. = other displays
bool   HideInFullscreen       true      Hide while a fullscreen app/game is in front
string IslandStyle            "Island"  Island (floating pill) or Notch (attached to top edge)
double TopOffset              8         Gap from the top edge (Island style)
double HorizontalOffset       0         Horizontal nudge from center
double Scale                  1.0       Global size multiplier
bool   AutoHideWhenIdle       false     Hide completely when nothing is happening
bool   AdaptToHiddenTaskbar   true      When the taskbar auto-hides, the idle pill shows the time plus battery or weather
string HiddenTaskbarIdle      "Battery" Battery or Weather next to the time when the taskbar is hidden
bool   ClickThroughUntilHover true      Clicks pass through the island until the cursor rests on it
int    HoverActivateDelayMs   220       How long the cursor must rest before the island takes clicks
bool   HotkeyEnabled          true      Ctrl+Alt+<key> toggles the expanded island
string HotkeyKey              "I"       Key used with Ctrl+Alt
# Appearance
double IdleWidth              126       Idle pill width
double IdleHeight             37        Idle pill height (iPhone: 37)
double CompactWidth           250       Width while showing a live activity
double ExpandedWidth          390       Width when expanded
double ExpandedCornerRadius   44        Corner radius when expanded
double CornerSmoothing        0.6       Apple continuous-corner smoothing (0 = plain arcs)
string FontMode               "Auto"    Auto, SF Pro, Inter or Segoe UI
string BackgroundColor        "#000000" Island color
double BackgroundOpacity      1.0       Island opacity
string AccentColor            "#0A84FF" Accent color
bool   ShowBorder             false     Thin outline around the island
bool   ShowShadow             false     Soft drop shadow (shadow pixels are not click-through)
string IdleContent            "None"    None, Clock, Battery or Weather
bool   Use24HourClock         false     24-hour clock
# Animation
string AnimationPreset        "iOS"     iOS, Bouncy, Smooth, Snappy, Custom
double SpringStiffness        320       Spring stiffness
double SpringDamping          26        Spring damping
bool   HoverGrow              true      Grow slightly under the mouse
bool   ExpandOnHover          false     Expand when hovering
int    ExpandOnHoverDelayMs   400       Hover time before expanding
int    CollapseDelayMs        700       Delay before collapsing after the mouse leaves
int    HudDurationMs          1600      How long volume/brightness HUD stays
int    AlertDurationMs        3500      How long alerts stay
bool   BlurTransitions        true      Blur content while morphing
# Live activities
bool   MediaEnabled           true      Now Playing activity
string VisualizerStyle        "Bars"    Bars or Off
bool   AudioReactiveVisualizer true     Visualizer follows real audio output level
bool   AlbumArtTint           true      Tint visualizer with album art color
bool   PopOnTrackChange       true      Briefly show the new track
bool   CompactShowTitle       true      Scrolling song title in the compact island
double CompactMediaWidth      340       Compact island width while music plays
bool   TimerEnabled           true      Timer activity
bool   TimerSound             true      Play alarm when timer ends
bool   StopwatchEnabled       true      Stopwatch activity
bool   ChargingEnabled        true      Charging / unplug alerts
bool   LowBatteryAlerts       true      Low battery alert
int    LowBatteryThreshold    20        Low battery percentage
bool   PrivacyIndicators      true      Camera / microphone in-use dots
bool   ShelfEnabled           true      File shelf (drag files onto the island)
bool   BluetoothEnabled       true      Bluetooth connect/disconnect alerts
bool   NetworkEnabled         true      Network connect/disconnect alerts
bool   NotificationsEnabled   false     Mirror Windows notifications (experimental)
bool   SplitActivities        true      Show a second activity as a bubble
bool   CallsEnabled           true      Call live activity (Teams, Zoom, Discord, WhatsApp...)
bool   CallAnyMicApp          false     Treat any app using the microphone as a call
bool   ScreenCaptureIndicator true      Screen recording live activity
bool   UnlockAnimation        true      Face ID style scan and tick when Windows is unlocked
bool   BatterySaverAlerts     true      Battery Saver on/off alerts (Low Power Mode)
bool   CapsLockIndicator      true      Caps Lock on/off alerts
# Music colour dance
bool   MusicGlow              true      Album-coloured glow that dances with the music
double GlowIntensity          0.8       Glow strength
bool   BeatBounce             true      Island bounces on the beat
bool   RealSpectrum           true      Visualizer uses real frequency bands (loopback FFT)
# Extras
bool   ClipboardEnabled       true      Clipboard history page
bool   ClipboardAlert         true      Show a Copied alert
bool   DownloadsEnabled       true      Download finished alerts
bool   StatsPage              true      CPU / memory / network page
bool   QuickActionsEnabled    true      Quick action buttons on the Home page
bool   WeatherEnabled         true      Weather on the Home page (Open-Meteo)
string WeatherCity            ""        City for weather (empty = approximate location from your IP address)
string TemperatureUnit        "C"       C or F
# More
bool   FocusEnabled           true      Focus (Pomodoro) sessions
int    FocusMinutes           25        Focus length
int    BreakMinutes           5         Short break length
int    LongBreakMinutes       15        Long break length (every 4 rounds)
string CalendarIcsUrl         ""        Private iCal (ICS) address of your calendar
int    MeetingLeadMinutes     10        Show the next meeting this many minutes before it starts
bool   MixerPage              true      Per-app volume page
bool   CaptionsEnabled        true      Live captions (mirrors Windows 11 Live Captions)
bool   CameraMirror           true      Mirror (webcam preview) page
bool   SwipeGestures          true      Two-finger swipe over the island changes track or page
bool   BluetoothBattery       true      Show the battery of headsets and phones when they connect
string PinnedApps             ""        Pinned app shortcuts (paths separated by |)
# Controls and HUD
bool   VolumeHudEnabled       true      Volume HUD
bool   ReplaceVolumeFlyout    true      Handle volume keys and hide the Windows flyout
int    VolumeStep             2         Volume key step (percent)
bool   ScrollToChangeVolume   true      Mouse wheel over the island changes volume
bool   SilentModeIndicator    true      Show mute/unmute as Silent mode
bool   BrightnessHudEnabled   true      Brightness HUD (laptop panels)
"""

props = []
for line in SPEC.strip().splitlines():
    line = line.strip()
    if not line or line.startswith("#"):
        continue
    parts = line.split(None, 3)
    t, name, default = parts[0], parts[1], parts[2]
    desc = parts[3] if len(parts) > 3 else ""
    props.append((t, name, default, desc))

def field(n):
    return "_" + n[0].lower() + n[1:]

out = []
out.append("// <auto-generated> by tools/gen_settings.py. Edit the spec there, not here. </auto-generated>")
out.append("using System.ComponentModel;")
out.append("using System.Runtime.CompilerServices;")
out.append("")
out.append("namespace WinIsland.Core")
out.append("{")
out.append("    /// <summary>All user-customisable options. Shared by the island and the settings app.</summary>")
out.append("    public sealed class IslandSettings : INotifyPropertyChanged")
out.append("    {")
out.append("        public event PropertyChangedEventHandler PropertyChanged;")
out.append("")
out.append("        private bool Set<T>(ref T field, T value, [CallerMemberName] string name = null)")
out.append("        {")
out.append("            if (System.Collections.Generic.EqualityComparer<T>.Default.Equals(field, value)) return false;")
out.append("            field = value;")
out.append("            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));")
out.append("            return true;")
out.append("        }")
out.append("")
for t, n, d, desc in props:
    out.append(f"        private {t} {field(n)} = {d};")
    out.append(f"        /// <summary>{desc}</summary>")
    out.append(f"        public {t} {n} {{ get => {field(n)}; set => Set(ref {field(n)}, value); }}")
    out.append("")
out.append("        /// <summary>Copies every value from another instance (raises change notifications).</summary>")
out.append("        public void CopyFrom(IslandSettings o)")
out.append("        {")
out.append("            if (o == null) return;")
for t, n, d, desc in props:
    out.append(f"            {n} = o.{n};")
out.append("        }")
out.append("    }")
out.append("}")

path = os.path.join(os.path.dirname(__file__), "..", "src", "WinIsland.Core", "IslandSettings.cs")
with open(path, "w", newline="\r\n") as f:
    f.write("\n".join(out) + "\n")
print(f"wrote {len(props)} properties")
