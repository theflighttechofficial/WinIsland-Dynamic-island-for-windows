<div align="center">

<img src="assets/island.png" width="96" alt="WinIsland icon" />

# WinIsland

**The iPhone Dynamic Island, rebuilt natively for Windows: live activities, spring animations, zero clutter.**

![Platform](https://img.shields.io/badge/platform-Windows%2010%20%7C%2011-0078D4?logo=windows&logoColor=white)
![.NET](https://img.shields.io/badge/.NET-8.0-512BD4?logo=dotnet&logoColor=white)
![UI](https://img.shields.io/badge/UI-WPF-5C2D91)
![Version](https://img.shields.io/badge/version-1.4-black)

<img src="docs/screenshots/hero.png" width="760" alt="WinIsland showing Now Playing on the Windows desktop" />

[Features](#features) · [Screenshots](#screenshots) · [Install](#install) · [Usage](#usage) · [How it works](#how-it-works) · [Known limits](#known-limits)

</div>

---

## Overview

WinIsland puts a Dynamic Island at the top centre of your screen on Windows 10 (2004+) and Windows 11. It is a black pill, or a notch fused to the top edge, that morphs with spring physics and shows what is happening on your PC: music, timers, calls, alerts, and more.

A companion app, **WinIsland Settings**, customises everything and applies changes instantly.

## Screenshots

<table>
  <tr>
    <td align="center"><img src="docs/screenshots/now-playing.png" alt="Now Playing" /><br /><sub><b>Now Playing</b> with album-art glow</sub></td>
    <td align="center"><img src="docs/screenshots/home.png" alt="Home page" /><br /><sub><b>Home</b>: clock, sliders, quick actions</sub></td>
  </tr>
  <tr>
    <td align="center"><img src="docs/screenshots/split-timer.png" alt="Split island with timer" /><br /><sub><b>Split island</b>: music + timer bubble</sub></td>
    <td align="center"><img src="docs/screenshots/volume-hud.png" alt="Volume HUD" /><br /><sub><b>Volume HUD</b> replaces the Windows flyout</sub></td>
  </tr>
  <tr>
    <td align="center"><img src="docs/screenshots/call.png" alt="Call activity" /><br /><sub><b>Call</b> with live mic waveform</sub></td>
    <td align="center"><img src="docs/screenshots/settings.png" alt="Settings app" /><br /><sub><b>Settings</b> with live preview</sub></td>
  </tr>
</table>

## Features

### iOS look and feel
- Continuous ("squircle") corners on the expanded island. Pills stay perfect stadiums, as on iPhone.
- Damped-spring morphing of width, height and corner radius, with blur, scale and fade content transitions. Presets: iOS, Bouncy, Smooth, Snappy, Custom.
- Digits roll like iOS `numericText`, with tabular figures so nothing jitters.
- Song titles scroll like the iOS lock screen: hold, glide, seamless loop, faded edges.
- **Island** style (floating pill) or **Notch** style (attached to the top edge with concave shoulders).
- Uses SF Pro if it is installed on your PC. Otherwise it uses the bundled **Inter** (SIL OFL), which has very similar shapes and metrics.

### Live activities
| Activity | What it does |
|---|---|
| **Now Playing** | Album art, title, artist, seekable progress, playback controls. Works with anything in the Windows media flyout (Spotify, browsers, Media Player…). |
| **Music colour dance** | The island glows in the album art's colours and pulses with the beat, driven by a real-time FFT of system audio. |
| **Timer / Stopwatch** | Pause, cancel, +1 min, progress ring, alarm. Stopwatch with laps. |
| **Focus sessions** | Pomodoro with an indigo ring, round dots and break alerts. |
| **Calls** | Teams, Zoom, Discord, WhatsApp, Slack or browser calls show duration, a live mic waveform and a mute button. |
| **Screen recording** | Red activity with a breathing dot and a timer. |
| **Next meeting** | Countdown from your iCal feed, then a **Join** button for Meet, Zoom, Teams or Webex. |
| **Live captions** | Windows 11 Live Captions, shown inside the island. |

### Alerts and HUDs
- **Volume HUD** and **Silent mode** alerts. The island takes over the volume keys.
- **Brightness HUD** (built-in laptop screens).
- **Battery**: charging, unplugged, full, low, and Battery Saver.
- **Privacy dots**: green for camera, orange for microphone.
- **Bluetooth** connect/disconnect, with device battery for headsets and phones that report it.
- **Network**, **Caps Lock**, **Downloads** and **Clipboard** alerts.
- **Face ID-style unlock** animation when you sign in to Windows.
- **Notifications** (experimental): mirrors Windows toasts.

### Expanded pages
- **Home**: clock, date, weather, battery, volume and brightness sliders, quick timers, quick actions (screenshot, dark mode, mic mute, lock, displays off, calculator) and pinned apps.
- **File Shelf**: AirDrop-style. Drop files on the island and drag them out later.
- **Clipboard history** (memory only, skips password-manager copies).
- **Volume mixer**: one slider per app.
- **System stats**: CPU, memory, battery and network speed.
- **Up Next**: your upcoming calendar events.
- **Mirror**: webcam preview.

### Stays out of your way
- **Hover to interact** (on by default): clicks pass through the island until you rest the cursor on it.
- Hides automatically during fullscreen apps and games.
- Works with an auto-hiding taskbar. The idle pill can show the time and battery or weather in place of the taskbar.
- Multi-monitor and per-monitor DPI aware.

## Install

### Requirements
- Windows 10 version 2004 or later, or Windows 11
- [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0) (x64) to build

### Build and run
```bat
git clone https://github.com/theflighttechofficial/WinIsland-Dynamic-island-for-windows.git
cd WinIsland-Dynamic-island-for-windows
build.bat
```
The island and the Settings app build into `dist\` and both start.

- `build.bat standalone` builds self-contained exes that run without .NET installed (larger files).
- To launch at sign-in, open **Settings › General** and turn on **Start with Windows**.

### Develop
Open `WinIsland.sln` in Visual Studio 2022 or Rider. Run the `WinIsland` project for the island and `WinIsland.Settings` for the customisation app. Build both into the same folder, as `build.bat` does, so Settings can find and launch the island.

## Usage

| Action | Result |
|---|---|
| Click | Expand (Now Playing, timer, Home, Shelf…) |
| Scroll (collapsed) | Change volume |
| Scroll (expanded) / page dots | Switch pages |
| Two-finger swipe | Skip tracks, or change pages when expanded |
| Right-click | Collapse, Customize, Hide for 1 hour, Quit |
| Drag files onto it | Add to the Shelf |
| Click the side bubble | Bring that activity to the front |
| `Ctrl` + `Alt` + `I` | Expand / collapse from anywhere (configurable) |

## How it works

| Part | Windows API |
|---|---|
| Media | `GlobalSystemMediaTransportControlsSessionManager` (WinRT) |
| Volume, mute, audio level | Core Audio COM (`IAudioEndpointVolume`, `IAudioMeterInformation`) |
| Volume keys | Low-level keyboard hook (`WH_KEYBOARD_LL`) |
| Music glow / spectrum | WASAPI loopback capture + 1024-point FFT on a background thread |
| Brightness | WMI `WmiMonitorBrightness` |
| Battery | `GetSystemPowerStatus` |
| Camera / mic in use | `CapabilityAccessManager\ConsentStore`, the same store the Windows privacy icons use |
| Calls / recording | `CapabilityAccessManager` mic and graphics-capture entries; Core Audio on the communications mic |
| Bluetooth | `DeviceWatcher`, `System.Devices.Aep.IsConnected` |
| Network | `NetworkInformation.NetworkStatusChanged` |
| Notifications | `UserNotificationListener` |
| Unlock | `SystemEvents.SessionSwitch` |
| Clipboard | `AddClipboardFormatListener` |
| Mixer | `IAudioSessionManager2`, `ISimpleAudioVolume` |
| Captions | Windows 11 Live Captions via UI Automation |
| Mirror | `MediaCapture` + `MediaFrameReader` |
| Swipes | `WM_MOUSEHWHEEL` |
| Weather | Open-Meteo forecast and geocoding APIs; ipapi.co for approximate location |
| Calendar | iCal (ICS) feed, parsed locally |
| Window | Transparent, topmost, non-activating tool window; empty areas are click-through |

**Files**
- Settings: `%AppData%\WinIsland\settings.json`. The island watches this file and applies changes live.
- Log: `%AppData%\WinIsland\island.log`
- IPC: Settings sends test commands over the named pipe `WinIsland.CommandPipe`.

## Known limits

- **Notifications**: some Windows builds allow `UserNotificationListener` only for packaged (MSIX) apps. If access is refused, the toggle does nothing and the reason is logged.
- **Brightness** works only on displays that expose WMI brightness, usually built-in laptop panels.
- **Media flyout**: Windows 11 may still show its own media flyout for media keys. You can turn it off in Windows Settings.
- **Fullscreen exclusive games** draw above every window, so the island cannot appear over them.
- **Shadow** pixels are not click-through, so the shadow is off by default.
- **Calls** are detected from microphone use, so a browser recording a voice note also counts. WinIsland cannot end calls.
- **Screen recording** detection uses Windows Graphics Capture entries (Windows 11). Some OBS modes are not detected.
- **Calendar** supports daily and weekly repeats only.
- **Device battery** depends on the device. Many headsets report it; many phones do not.
- **Live captions** read the Live Captions window, which a future Windows update could change.
- **Hover to interact**: a very quick click, before the hover delay, goes to the window underneath. Set the delay to 0 or turn the feature off.
- **Hotkey**: if `Ctrl+Alt+<key>` is taken by another app, registration fails and is logged. Pick another key in Settings.

## Project layout

```
src/WinIsland.Core       shared settings model, JSON store, IPC, startup and monitor helpers
src/WinIsland            the island (WPF, .NET 8, Windows 10 SDK projection)
  Controls/              springs, sliders, visualizer, battery glyph, progress ring
  Services/              media, audio, brightness, battery, privacy, Bluetooth, network, notifications…
  IslandWindow.*.cs      window plumbing, morph engine, activities and alerts
src/WinIsland.Settings   customisation app (WPF)
tools/                   generators for IslandSettings.cs and the Settings UI
```

To add a setting, edit the spec in `tools/gen_settings.py` and `tools/gen_settings_ui.py`, run both with Python 3, then use the new property in the island.

## Credits

- [Inter](https://rsms.me/inter/) by Rasmus Andersson, under the SIL Open Font License (`assets/fonts/OFL-Inter.txt`).
- SF Pro is Apple's font. It is not included; WinIsland only uses it if you have it installed.
- Inspired by Apple's Dynamic Island. WinIsland is not affiliated with Apple.
