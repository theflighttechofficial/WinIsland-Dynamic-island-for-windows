# WinIsland — Dynamic Island for Windows

A Dynamic Island for Windows 10 (2004+) and Windows 11. It sits at the top centre of the screen as a black pill (or a notch fused to the top edge), morphs with spring physics like the iPhone, and shows live activities. A separate app, **WinIsland Settings**, customises everything and applies changes instantly.

## Build and run

1. Install the [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0) (x64).
2. Double-click `build.bat`.
   The island and the settings app are built into `dist\` and both start.
   - `build.bat standalone` builds self-contained exes that run without .NET installed (larger files).
3. Optional: in Settings > General, turn on **Start with Windows**.

Open the solution in Visual Studio 2022 or Rider (`WinIsland.sln`) if you want to work on the code. Run the `WinIsland` project for the island and `WinIsland.Settings` for the customisation app. Build both into the same folder (as `build.bat` does) so Settings can find and launch the island.

## Using the island

| Action | What happens |
|---|---|
| Click | Expand (Now Playing, timer, stopwatch, Home controls, Shelf) |
| Scroll (collapsed) | Change volume |
| Scroll (expanded) / page dots | Switch pages |
| Right-click | Collapse, Customize, Hide for 1 hour, Quit |
| Drag files onto it | Add them to the Shelf; drag them out later to any app or folder |
| Click the side bubble | Bring that activity to the front |
| `Ctrl + Alt + I` | Expand / collapse from anywhere (key is configurable) |

## Features

**iOS look and feel**
- Apple-style continuous ("squircle") corners on the expanded island; pills stay perfect stadiums, as on iPhone.
- SF Pro is used automatically when it is installed on your PC. Otherwise WinIsland uses the bundled **Inter** (SIL Open Font License), which was designed with very similar shapes and metrics. SF Pro is Apple's font and is not included.
- Numbers change like iOS `numericText`: only the digits that change roll and cross-fade, with tabular figures so nothing jitters.
- Song titles scroll like the iOS lock screen: hold, constant-speed glide, seamless loop, soft faded edges.
- Expanded pages slide sideways; content dissolves with blur, scale and fade on springs that trail the shape.

**Auto-hiding taskbar**
- The island stays visible when "Automatically hide the taskbar" is on. (Earlier versions mistook maximized windows for fullscreen apps in that mode and hid the island.)
- With the taskbar hidden, the idle pill widens and stands in for the taskbar: the time on the left and battery (or weather) on the right. Turn this off or switch to weather in Settings › General › Auto-hiding taskbar.

**Never in the way**
- **Hover to interact** (on by default): clicks pass straight through the island to whatever is under it, until you rest the cursor on it for a moment (220 ms by default). Then it grows slightly and becomes clickable.

**Shapes and motion**
- Idle pill, compact live activity, split island (second activity as a bubble), HUD, compact and large alerts, expanded pages.
- Damped-spring morphing of width, height and corner radius with slight overshoot, plus blur, scale and fade content transitions. Presets: iOS, Bouncy, Smooth, Snappy, Custom.
- Island style (floating pill) or Notch style (attached to the top edge with concave shoulders).
- Hover grow, optional expand-on-hover, auto collapse.

**Live activities and alerts**
- **Now Playing**: album art, title, artist, source app, seekable progress bar, previous / play-pause / next. Works with anything in the Windows media flyout (Spotify, Chrome, Edge, Firefox, Media Player, and others). Visualizer bars react to the real audio output level and take the album art colour. A new track briefly pops up.
- **Timer** with pause, cancel and +1 minute, a progress ring in the split bubble, and an alarm when it ends. **Stopwatch** with laps.
- **Volume HUD** that replaces the Windows volume flyout: the island takes over the volume keys. **Silent mode** alert on mute and unmute.
- **Brightness HUD** and slider (built-in laptop screens via WMI).
- **Charging**, unplugged, fully charged and low battery alerts with an iOS-style battery icon.
- **Privacy indicators**: green dot while the camera is in use, orange dot for the microphone (hover for the app name).
- **Bluetooth** connect and disconnect alerts (headphones get a headphone icon).
- **Network** connected and offline alerts.
- **File Shelf**, AirDrop-style: drop files on the island, drag them back out, double-click to open.
- **Home page** (click the idle island): clock, date, battery, volume and brightness sliders, quick timers (1, 5, 10 and 25 minutes), stopwatch, settings.
- **Notifications (experimental)**: mirrors Windows toast notifications after you allow access.
- **Calls**: when Teams, Zoom, Discord, WhatsApp, Skype, Slack or a browser call uses the microphone, a green call activity shows the duration and a live microphone waveform. When expanded it has a mute button for the microphone. It always takes the front, as on iPhone.
- **Screen recording**: a red recording activity with a breathing dot and a timer while an app captures the screen. Screenshots that last under a second are ignored.
- **Unlock animation**: a Face ID-style padlock springs open when you unlock Windows.
- **Battery Saver**: shown like Low Power Mode, with a yellow battery.
- **Caps Lock**: on/off alert.
- **Face ID unlock**: when you unlock Windows the island opens into a square, the Face ID face glances left and right while it "scans", then folds away as a tick draws in.
- **Music colour dance**: while a song plays the island glows in the album art's colours. Brightness and spread follow the loudness, the colours rotate faster in energetic parts, every beat gives a kick (and a small bounce of the island), and the high frequencies light a thin rim. Powered by a real-time FFT of the system audio (WASAPI loopback), which also drives the visualizer bars with real bass, mid and treble bands.
- **Clipboard history**: a "Copied" alert with a preview, and a Clipboard page with your recent copies; click one to copy it again. Memory only, never saved; copies that password managers mark as private are skipped.
- **Downloads**: an alert with an Open button when a file finishes downloading into your Downloads folder.
- **System stats page**: CPU, memory, battery rings and live network speed.
- **Weather** on the Home page (and optionally on the idle pill) from Open-Meteo. Set a city in Settings, or leave it empty to use an approximate location from your IP address (ipapi.co).
- **Quick actions** on the Home page: screenshot, dark/light mode, microphone mute, lock, displays off, calculator.
- **Focus sessions** (Pomodoro): start from Home. Indigo ring and countdown in the island, round dots, pause/skip/end, and an alert when it is time for a break or back to focus. Lengths are configurable.
- **Next meeting**: paste your calendar's private iCal address in Settings (Google: calendar settings › *Secret address in iCal format*; Outlook: Calendar › Shared calendars › Publish › ICS). Minutes before a meeting the island shows its title and a countdown; at the start you get an alert with a **Join** button for Meet, Zoom, Teams or Webex links. An *Up Next* page lists the next events. Supports one-off events and daily/weekly repeats.
- **Volume mixer** page: one slider per app that is playing sound.
- **Live captions**: start from Home (CC). Windows 11 Live Captions runs hidden in the background and its text is shown inside the island. Needs Windows 11 22H2 or later.
- **Mirror**: a mirrored webcam preview from Home; the camera switches off as soon as you leave the page.
- **Device battery**: headsets and phones that report their battery over Bluetooth hands-free show it when they connect, AirPods-style. Phones get a phone icon.
- **Pinned apps**: add app shortcuts in Settings; they appear as icons on the Home page.
- **Swipe gestures**: two-finger swipe left/right on the touchpad over the island (or a tilt wheel) skips tracks, or changes pages when expanded.
- Hides automatically while a fullscreen app or game is in front. Multi-monitor and per-monitor DPI aware.

**Settings app**
General, Appearance (live preview, sizes, colours, accent, opacity, shadow, outline, idle content), Animation, Live Activities, Controls & HUD, Test & Status (start, stop or restart the island and trigger every activity to preview it), and Reset.

## How it works

| Part | Windows API |
|---|---|
| Media | `GlobalSystemMediaTransportControlsSessionManager` (WinRT) |
| Volume, mute, audio level | Core Audio COM (`IAudioEndpointVolume`, `IAudioMeterInformation`) |
| Volume keys | Low-level keyboard hook (`WH_KEYBOARD_LL`) |
| Brightness | WMI `WmiMonitorBrightness` |
| Battery | `GetSystemPowerStatus` |
| Camera / mic in use | `CapabilityAccessManager\ConsentStore` registry, the same store the Windows privacy icons use |
| Bluetooth | `DeviceWatcher` on paired devices, `System.Devices.Aep.IsConnected` |
| Network | `NetworkInformation.NetworkStatusChanged` |
| Notifications | `UserNotificationListener` |
| Window | Transparent, topmost, non-activating tool window. Empty areas are click-through. |
| Calls / recording | `CapabilityAccessManager` microphone and graphics-capture entries; mic level and mute via Core Audio on the communications microphone |
| Unlock | `SystemEvents.SessionSwitch` |
| Music glow / spectrum | WASAPI loopback capture + 1024-point FFT on a background thread |
| Clipboard | `AddClipboardFormatListener` |
| Weather | Open-Meteo forecast and geocoding APIs |
| Calendar | iCal (ICS) feed, parsed locally |
| Mixer | Core Audio sessions (`IAudioSessionManager2`, `ISimpleAudioVolume`) |
| Captions | Windows 11 Live Captions read through UI Automation |
| Mirror | `MediaCapture` + `MediaFrameReader` |
| Swipes | `WM_MOUSEHWHEEL` |

Settings live in `%AppData%\WinIsland\settings.json`. The island watches that file and applies changes live. Settings sends test commands over the named pipe `WinIsland.CommandPipe`. A log is written to `%AppData%\WinIsland\island.log`.

## Known limits

- **Notifications**: some Windows builds allow `UserNotificationListener` only for packaged (MSIX) apps. If access is refused, the toggle does nothing and the reason is logged.
- **Brightness** works only on displays that expose WMI brightness, which usually means built-in laptop panels. On other displays the slider is hidden.
- **Media flyout**: the island replaces the volume flyout, but Windows 11 may still show its own media flyout for media keys. You can turn that off in Windows Settings.
- **Fullscreen exclusive games** draw above every window, so the island cannot appear over them.
- **Shadow**: shadow pixels are not click-through. This is why the shadow is off by default.
- **Calls** are detected from microphone use, so a browser recording a voice note also counts as a browser call. WinIsland cannot end calls: Windows has no shared call API for desktop apps.
- **Screen recording** uses the Windows Graphics Capture privacy entries (Windows 11). Tools that capture the screen in other ways, such as some OBS modes, are not detected.
- **Calendar** recurrence support is basic (daily and weekly rules). Monthly repeats and edited single occurrences of a series are not expanded.
- **Device battery** depends on the device: many headsets report it, many phones do not.
- **Live captions** read text from the Live Captions window; a future Windows update could change that window and break it.
- **Hover to interact**: a very quick click on the island, before the hover delay, goes to the window underneath. Set the delay to 0, or turn the feature off, if you prefer.
- **Hotkey**: if `Ctrl+Alt+<key>` is already taken by another app, registration fails and is logged. Pick another key in Settings.

## Project layout

```
src/WinIsland.Core       shared settings model, JSON store, IPC, startup and monitor helpers
src/WinIsland            the island (WPF, .NET 8, Windows 10 SDK projection)
  Controls/              spring, bar slider, visualizer, battery glyph, progress ring
  Services/              media, audio (COM), brightness, battery, privacy, timer, shelf, Bluetooth, network, notifications, fullscreen, keyboard hook
  IslandWindow.*.cs      window plumbing / morph engine / activities and alerts
src/WinIsland.Settings   customisation app (WPF)
tools/                   generators for IslandSettings.cs and the settings UI
```

To add a setting, edit the spec in `tools/gen_settings.py` and `tools/gen_settings_ui.py`, run both with Python 3, and then use the new property in the island.
