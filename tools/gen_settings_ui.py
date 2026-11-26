# Generates src/WinIsland.Settings/MainWindow.xaml from a declarative page spec.
# Run: python3 tools/gen_settings_ui.py
import os
from xml.sax.saxutils import escape

def a(s):  # attribute escape
    return escape(s, {'"': "&quot;"})

SECTIONS = [
    ("general", "", "General", [
        ("card", None, [
            ("toggle", "IslandEnabled", "Enable island", "Turn the whole island on or off."),
            ("toggle", "StartWithWindows", "Start with Windows", "Launch the island when you sign in."),
            ("toggle", "ShowTrayIcon", "Tray icon", "Show WinIsland in the notification area."),
            ("toggle", "HideInFullscreen", "Hide in fullscreen", "Get out of the way of games, videos and presentations."),
            ("toggle", "AutoHideWhenIdle", "Hide when idle", "Only appear when something is happening (use the hotkey or tray to open it)."),
        ]),
        ("card", "Auto-hiding taskbar", [
            ("toggle", "AdaptToHiddenTaskbar", "Stand in for the taskbar", "When the taskbar is set to hide automatically, the idle pill shows the time on the left and battery or weather on the right."),
            ("segment", "HiddenTaskbarIdle", "Next to the time", "What the right side of the pill shows.", ["Battery", "Weather"]),
        ]),
        ("card", "Never in the way", [
            ("toggle", "ClickThroughUntilHover", "Hover to interact", "Clicks go straight through the island to whatever is underneath, until you rest the cursor on it."),
            ("slider", "HoverActivateDelayMs", "Hover delay", "How long the cursor rests before the island becomes clickable.", 0, 1000, 20, "{}{0:0} ms"),
        ]),
        ("card", "Placement", [
            ("segment", "IslandStyle", "Style", "Floating pill like iPhone, or a notch fused to the top edge.", ["Island", "Notch"]),
            ("custom", "Monitors", "Display", "Which screen the island lives on."),
            ("slider", "TopOffset", "Top gap", "Distance from the top edge (Island style).", 0, 40, 1, "{}{0:0} px"),
            ("slider", "HorizontalOffset", "Horizontal offset", "Nudge left or right from centre.", -600, 600, 5, "{}{0:0} px"),
            ("slider", "Scale", "Size", "Scale everything up or down.", 0.7, 1.6, 0.05, "{}{0:0.00}x"),
        ]),
        ("card", "Shortcut", [
            ("toggle", "HotkeyEnabled", "Global hotkey", "Press the shortcut anywhere to expand or collapse the island."),
            ("custom", "Hotkey", "Shortcut key", "Ctrl + Alt + this key."),
        ]),
    ]),
    ("appearance", "", "Appearance", [
        ("custom", "Preview", None, None),
        ("card", "Shape", [
            ("slider", "IdleWidth", "Idle width", "Width of the resting pill.", 80, 220, 1, "{}{0:0} px"),
            ("slider", "IdleHeight", "Idle height", "Height of the resting pill.", 26, 48, 1, "{}{0:0} px"),
            ("slider", "CompactWidth", "Live activity width", "Width while showing music, timers and more.", 180, 380, 2, "{}{0:0} px"),
            ("slider", "ExpandedWidth", "Expanded width", "Width when you open the island.", 320, 500, 2, "{}{0:0} px"),
            ("slider", "ExpandedCornerRadius", "Expanded corner radius", "Roundness of the expanded island.", 12, 60, 1, "{}{0:0} px"),
            ("slider", "CornerSmoothing", "Corner smoothing", "Apple-style continuous corners. 0 = ordinary circular corners.", 0, 1, 0.05, "{}{0:P0}"),
        ]),
        ("card", "Typography", [
            ("segment", "FontMode", "Font", "Auto uses Apple's SF Pro when it is installed, otherwise the bundled Inter, which closely matches it.", ["Auto", "SF Pro", "Inter", "Segoe UI"]),
            ("custom", "FontStatus", "In use", None),
        ]),
        ("card", "Colour", [
            ("custom", "Background", "Island colour", "Black blends with real notches and OLED bezels."),
            ("slider", "BackgroundOpacity", "Opacity", "Make the island see-through.", 0.5, 1, 0.01, "{}{0:P0}"),
            ("custom", "Accent", "Accent colour", "Used for Bluetooth, shelf and highlights."),
            ("toggle", "ShowShadow", "Shadow", "Soft shadow under the island. The shadow area is not click-through."),
            ("toggle", "ShowBorder", "Outline", "Hairline border, handy on dark wallpapers."),
        ]),
        ("card", "Idle content", [
            ("segment", "IdleContent", "Show when idle", "What the resting pill displays.", ["None", "Clock", "Battery", "Weather"]),
            ("toggle", "Use24HourClock", "24-hour clock", "Use 24-hour time on the island."),
        ]),
    ]),
    ("animation", "", "Animation", [
        ("card", "Motion", [
            ("segment", "AnimationPreset", "Spring preset", "How the island morphs between shapes.", ["iOS", "Bouncy", "Smooth", "Snappy", "Custom"]),
            ("slider", "SpringStiffness", "Stiffness", "Higher is faster.", 100, 800, 5, "{}{0:0}"),
            ("slider", "SpringDamping", "Damping", "Lower is bouncier.", 8, 60, 1, "{}{0:0}"),
            ("toggle", "BlurTransitions", "Blur while morphing", "Content blurs in and out like iOS."),
            ("buttons", None, [("Play demo", "test:sequence")]),
        ]),
        ("card", "Behaviour", [
            ("toggle", "HoverGrow", "Grow on hover", "The island swells slightly under the mouse."),
            ("toggle", "ExpandOnHover", "Expand on hover", "Open the island by resting the mouse on it."),
            ("slider", "ExpandOnHoverDelayMs", "Hover delay", "How long to hover before it opens.", 100, 1500, 50, "{}{0:0} ms"),
            ("slider", "CollapseDelayMs", "Collapse delay", "Wait before closing after the mouse leaves.", 0, 3000, 50, "{}{0:0} ms"),
            ("slider", "HudDurationMs", "HUD duration", "How long volume/brightness stays visible.", 600, 5000, 100, "{}{0:0} ms"),
            ("slider", "AlertDurationMs", "Alert duration", "How long alerts stay visible.", 1500, 10000, 250, "{}{0:0} ms"),
        ]),
    ]),
    ("activities", "", "Live Activities", [
        ("card", "Now Playing", [
            ("toggle", "MediaEnabled", "Now Playing", "Spotify, browsers, Media Player and anything in the Windows media flyout."),
            ("toggle", "CompactShowTitle", "Show song title", "Scrolling title and artist in the compact island."),
            ("slider", "CompactMediaWidth", "Now Playing width", "Width of the compact island while music plays.", 260, 480, 2, "{}{0:0} px"),
            ("segment", "VisualizerStyle", "Visualizer", "Animated bars next to the album art.", ["Bars", "Off"]),
            ("toggle", "AudioReactiveVisualizer", "React to real audio", "Bars follow your actual sound output level."),
            ("toggle", "AlbumArtTint", "Album colour", "Tint the visualizer with the album art colour."),
            ("toggle", "PopOnTrackChange", "Show new tracks", "Briefly expand when the song changes."),
        ]),
        ("card", "Clock", [
            ("toggle", "TimerEnabled", "Timer", "Countdown live activity (start it from the expanded island)."),
            ("toggle", "TimerSound", "Alarm sound", "Play an alarm when the timer ends."),
            ("toggle", "StopwatchEnabled", "Stopwatch", "Stopwatch live activity with laps."),
        ]),
        ("card", "Battery", [
            ("toggle", "ChargingEnabled", "Charging", "Show charging and unplugged alerts."),
            ("toggle", "LowBatteryAlerts", "Low battery", "Warn when the battery runs low."),
            ("slider", "LowBatteryThreshold", "Low battery level", "Warn at this percentage.", 5, 50, 1, "{}{0:0}%"),
        ]),
        ("card", "More", [
            ("toggle", "ShelfEnabled", "File shelf", "Drop files on the island and drag them out later, like AirDrop."),
            ("toggle", "PrivacyIndicators", "Privacy indicators", "Green dot for camera, orange dot for microphone."),
            ("toggle", "BluetoothEnabled", "Bluetooth", "Headphones and other devices connecting or disconnecting."),
            ("toggle", "NetworkEnabled", "Network", "Wi-Fi and internet connection changes."),
            ("toggle", "NotificationsEnabled", "Notifications (experimental)", "Mirror Windows notifications. Windows will ask for permission; some builds only allow this for packaged apps."),
            ("toggle", "SplitActivities", "Split island", "Show a second activity as a separate bubble."),
        ]),
        ("card", "System", [
            ("toggle", "CallsEnabled", "Calls", "Teams, Zoom, Discord, WhatsApp, Skype, Slack, Meet in Chrome or Edge: duration, live mic waveform and a mute button."),
            ("toggle", "CallAnyMicApp", "Any app using the microphone", "Show the call activity for every app that records audio."),
            ("toggle", "ScreenCaptureIndicator", "Screen recording", "Red recording activity while an app captures your screen."),
            ("toggle", "UnlockAnimation", "Unlock animation", "Face ID scan and tick when you unlock Windows."),
            ("toggle", "BatterySaverAlerts", "Battery Saver", "Shown like Low Power Mode on iPhone."),
            ("toggle", "CapsLockIndicator", "Caps Lock", "Show when Caps Lock turns on or off."),
        ]),
        ("card", "Music colour dance", [
            ("toggle", "MusicGlow", "Colour dance", "The island glows in the album's colours and pulses with the music."),
            ("slider", "GlowIntensity", "Glow strength", "How bright the glow gets on loud parts.", 0.2, 1.5, 0.05, "{}{0:P0}"),
            ("toggle", "BeatBounce", "Beat bounce", "The island gives a small bounce on every beat."),
            ("toggle", "RealSpectrum", "Real frequency visualizer", "Bars show bass, mids and highs of what is actually playing."),
        ]),
        ("card", "Extras", [
            ("toggle", "ClipboardEnabled", "Clipboard history", "Recent copies on their own page. Kept in memory only; password-manager copies are skipped."),
            ("toggle", "ClipboardAlert", "Copied alert", "Briefly show what you copied."),
            ("toggle", "DownloadsEnabled", "Downloads", "Alert when a download finishes, with an Open button."),
            ("toggle", "StatsPage", "System stats", "CPU, memory, battery and network speed page."),
            ("toggle", "QuickActionsEnabled", "Quick actions", "Screenshot, dark mode, mic, lock, displays off and calculator on the Home page."),
            ("toggle", "WeatherEnabled", "Weather", "Current conditions from Open-Meteo on the Home page."),
            ("text", "WeatherCity", "Weather city", "Leave empty to use an approximate location from your IP address."),
            ("segment", "TemperatureUnit", "Temperature unit", "Celsius or Fahrenheit.", ["C", "F"]),
        ]),
        ("card", "Focus", [
            ("toggle", "FocusEnabled", "Focus sessions", "Pomodoro timer: start it from the Home page. Breaks follow automatically."),
            ("slider", "FocusMinutes", "Focus length", "Minutes of focused work.", 5, 90, 5, "{}{0:0} min"),
            ("slider", "BreakMinutes", "Short break", "Minutes between focus sessions.", 1, 30, 1, "{}{0:0} min"),
            ("slider", "LongBreakMinutes", "Long break", "After every fourth session.", 5, 60, 5, "{}{0:0} min"),
        ]),
        ("card", "Calendar", [
            ("text", "CalendarIcsUrl", "Calendar address (iCal)", "Google: calendar settings > Secret address in iCal format. Outlook: Calendar settings > Shared calendars > Publish > ICS. No sign-in needed."),
            ("slider", "MeetingLeadMinutes", "Show meetings", "Minutes before the start.", 1, 30, 1, "{}{0:0} min before"),
        ]),
        ("card", "More", [
            ("toggle", "MixerPage", "Volume mixer", "Separate volume for every app that is playing sound."),
            ("toggle", "CaptionsEnabled", "Live captions", "Shows Windows 11 Live Captions inside the island (start it from Home)."),
            ("toggle", "CameraMirror", "Mirror", "Webcam preview from Home; the camera turns off as soon as you leave the page."),
            ("toggle", "SwipeGestures", "Swipe gestures", "Two-finger swipe left/right over the island: next/previous track, or next/previous page when expanded."),
            ("toggle", "BluetoothBattery", "Device battery", "Battery of headsets and phones when they connect (if the device reports it)."),
            ("custom", "Pinned", "Pinned apps", "App shortcuts on the Home page."),
        ]),
    ]),
    ("controls", "", "Controls & HUD", [
        ("card", "Volume", [
            ("toggle", "VolumeHudEnabled", "Volume HUD", "Show volume changes on the island."),
            ("toggle", "ReplaceVolumeFlyout", "Replace Windows volume flyout", "The island handles the volume keys so the stock Windows popup never shows."),
            ("slider", "VolumeStep", "Volume step", "How much each key press changes volume.", 1, 10, 1, "{}{0:0}%"),
            ("toggle", "ScrollToChangeVolume", "Scroll to change volume", "Use the mouse wheel over the island."),
            ("toggle", "SilentModeIndicator", "Silent mode", "Show mute and unmute like the iPhone ring/silent switch."),
        ]),
        ("card", "Display", [
            ("toggle", "BrightnessHudEnabled", "Brightness HUD", "Show brightness changes (built-in laptop screens)."),
        ]),
    ]),
    ("test", "", "Test & Status", [
        ("custom", "Status", None, None),
        ("card", "Try it", [
            ("buttons", None, [
                ("Expand", "test:expand"), ("Charging", "test:charging"), ("Unplugged", "test:unplug"),
                ("Low battery", "test:lowbattery"), ("Volume HUD", "test:volume"), ("Brightness HUD", "test:brightness"),
                ("Silent mode", "test:silent"), ("10s timer", "test:timer"), ("Stopwatch", "test:stopwatch"),
                ("Notification", "test:notification"), ("Bluetooth", "test:bluetooth"), ("Network", "test:network"),
                ("Camera dot", "test:privacy"), ("Track change", "test:track"), ("Shelf", "test:shelf"),
                ("Call", "test:call"), ("Screen recording", "test:capture"), ("Unlock", "test:unlock"),
                ("Battery Saver", "test:saver"), ("Caps Lock", "test:caps"), ("Copied", "test:clipboard"),
                ("Download", "test:download"), ("Stats page", "test:stats"), ("Weather", "test:weather"),
                ("Focus", "test:focus"), ("Meeting", "test:meeting"), ("Mixer", "test:mixer"), ("Captions", "test:captions"),
                ("Mirror", "test:mirror"), ("Device battery", "test:btbattery"),
            ]),
        ]),
        ("card", "Maintenance", [
            ("buttons", None, [("Reset all settings", "action:reset"), ("Open data folder", "action:folder")]),
        ]),
    ]),
]

def row_label(title, desc):
    s = '<StackPanel VerticalAlignment="Center" Margin="0,0,16,0">'
    s += f'<TextBlock Style="{{StaticResource RowTitle}}" Text="{a(title)}"/>'
    if desc:
        s += f'<TextBlock Style="{{StaticResource RowDesc}}" Text="{a(desc)}"/>'
    s += '</StackPanel>'
    return s

def gen_row(r):
    kind = r[0]
    if kind == "toggle":
        _, prop, title, desc = r
        return (f'<Grid Style="{{StaticResource Row}}"><Grid.ColumnDefinitions><ColumnDefinition/><ColumnDefinition Width="Auto"/></Grid.ColumnDefinitions>'
                f'{row_label(title, desc)}'
                f'<CheckBox Grid.Column="1" Style="{{StaticResource Switch}}" IsChecked="{{Binding {prop}}}"/></Grid>')
    if kind == "slider":
        _, prop, title, desc, mn, mx, step, fmt = r
        return (f'<Grid Style="{{StaticResource Row}}"><Grid.ColumnDefinitions><ColumnDefinition/><ColumnDefinition Width="230"/><ColumnDefinition Width="64"/></Grid.ColumnDefinitions>'
                f'{row_label(title, desc)}'
                f'<Slider Grid.Column="1" Minimum="{mn}" Maximum="{mx}" TickFrequency="{step}" SmallChange="{step}" LargeChange="{step}" IsSnapToTickEnabled="True" Value="{{Binding {prop}}}"/>'
                f'<TextBlock Grid.Column="2" Style="{{StaticResource ValueText}}" Text="{{Binding {prop}, StringFormat=\'{fmt}\'}}"/></Grid>')
    if kind == "segment":
        _, prop, title, desc, options = r
        buttons = "".join(
            f'<RadioButton Style="{{StaticResource Segment}}" GroupName="g{prop}" Content="{a(o)}" '
            f'IsChecked="{{Binding {prop}, Converter={{StaticResource Eq}}, ConverterParameter={a(o)}}}"/>'
            for o in options)
        return (f'<Grid Style="{{StaticResource Row}}"><Grid.ColumnDefinitions><ColumnDefinition/><ColumnDefinition Width="Auto"/></Grid.ColumnDefinitions>'
                f'{row_label(title, desc)}'
                f'<Border Grid.Column="1" Style="{{StaticResource SegmentHost}}"><StackPanel Orientation="Horizontal">{buttons}</StackPanel></Border></Grid>')
    if kind == "text":
        _, prop, title, desc = r
        return (f'<Grid Style="{{StaticResource Row}}"><Grid.ColumnDefinitions><ColumnDefinition/><ColumnDefinition Width="Auto"/></Grid.ColumnDefinitions>'
                f'{row_label(title, desc)}'
                f'<TextBox Grid.Column="1" Style="{{StaticResource Input}}" Width="200" Text="{{Binding {prop}, UpdateSourceTrigger=LostFocus}}"/></Grid>')
    if kind == "buttons":
        _, _, items = r
        bs = "".join(f'<Button Style="{{StaticResource Secondary}}" Content="{a(t)}" Tag="{a(tag)}" Click="Command_Click" Margin="0,0,8,8"/>' for t, tag in items)
        return f'<WrapPanel Margin="0,10,0,2">{bs}</WrapPanel>'
    if kind == "custom":
        _, name, title, desc = r
        return CUSTOM[name](title, desc)
    raise ValueError(kind)

def custom_row(title, desc, inner):
    return (f'<Grid Style="{{StaticResource Row}}"><Grid.ColumnDefinitions><ColumnDefinition/><ColumnDefinition Width="Auto"/></Grid.ColumnDefinitions>'
            f'{row_label(title, desc)}<ContentControl Grid.Column="1" Focusable="False">{inner}</ContentControl></Grid>')

CUSTOM = {
    "Pinned": lambda t, d: custom_row(t, d,
        '<StackPanel><WrapPanel x:Name="PinnedList" MaxWidth="320" Margin="0,0,0,6"/>'
        '<StackPanel Orientation="Horizontal" HorizontalAlignment="Right">'
        '<Button Style="{StaticResource Secondary}" Content="Add app…" Click="PinnedAdd_Click" Margin="0,0,8,0"/>'
        '<Button Style="{StaticResource Secondary}" Content="Clear" Click="PinnedClear_Click"/></StackPanel></StackPanel>'),
    "FontStatus": lambda t, d: custom_row(t, d, '<TextBlock x:Name="FontStatusText" Style="{StaticResource ValueText}"/>'),
    "Monitors": lambda t, d: custom_row(t, d, '<Border Style="{StaticResource SegmentHost}"><StackPanel x:Name="MonitorPanel" Orientation="Horizontal"/></Border>'),
    "Hotkey": lambda t, d: custom_row(t, d,
        '<StackPanel Orientation="Horizontal"><TextBlock Style="{StaticResource ValueText}" Text="Ctrl + Alt +" Margin="0,0,10,0"/>'
        '<TextBox x:Name="HotkeyBox" Style="{StaticResource Input}" Width="90" Text="{Binding HotkeyKey, UpdateSourceTrigger=PropertyChanged}" '
        'PreviewKeyDown="HotkeyBox_PreviewKeyDown" ToolTip="Click and press a key"/></StackPanel>'),
    "Background": lambda t, d: custom_row(t, d,
        '<StackPanel Orientation="Horizontal"><StackPanel x:Name="BackgroundSwatches" Orientation="Horizontal"/>'
        '<TextBox Style="{StaticResource Input}" Width="90" Margin="8,0,0,0" Text="{Binding BackgroundColor, UpdateSourceTrigger=LostFocus}"/></StackPanel>'),
    "Accent": lambda t, d: custom_row(t, d,
        '<StackPanel Orientation="Horizontal"><StackPanel x:Name="AccentSwatches" Orientation="Horizontal"/>'
        '<TextBox Style="{StaticResource Input}" Width="90" Margin="8,0,0,0" Text="{Binding AccentColor, UpdateSourceTrigger=LostFocus}"/></StackPanel>'),
    "Preview": lambda t, d: (
        '<Border Style="{StaticResource Card}" Padding="0" ClipToBounds="True">'
        '<Grid Height="250">'
        '<Grid.Background><LinearGradientBrush StartPoint="0,0" EndPoint="1,1">'
        '<GradientStop Color="#3A2F6B" Offset="0"/><GradientStop Color="#1B3B5A" Offset="0.55"/><GradientStop Color="#0F2027" Offset="1"/>'
        '</LinearGradientBrush></Grid.Background>'
        '<Viewbox Stretch="Uniform" Margin="20,0,20,0" VerticalAlignment="Top"><Canvas x:Name="PreviewCanvas" Width="760" Height="330">'
        '<Border x:Name="PreviewIdle"/><Border x:Name="PreviewCompact"><Grid>'
        '<Border Width="24" Height="24" CornerRadius="6" HorizontalAlignment="Left" Margin="7,0,0,0"><Border.Background>'
        '<LinearGradientBrush StartPoint="0,0" EndPoint="1,1"><GradientStop Color="#FF2D55" Offset="0"/><GradientStop Color="#FF9F0A" Offset="1"/></LinearGradientBrush>'
        '</Border.Background></Border>'
        '<StackPanel x:Name="PreviewBars" Orientation="Horizontal" HorizontalAlignment="Right" VerticalAlignment="Center" Margin="0,0,12,0"/>'
        '</Grid></Border><Border x:Name="PreviewExpanded"><StackPanel Margin="22,20,22,0">'
        '<StackPanel Orientation="Horizontal"><Border Width="56" Height="56" CornerRadius="13"><Border.Background>'
        '<LinearGradientBrush StartPoint="0,0" EndPoint="1,1"><GradientStop Color="#FF2D55" Offset="0"/><GradientStop Color="#FF9F0A" Offset="1"/></LinearGradientBrush>'
        '</Border.Background></Border><StackPanel Margin="14,0,0,0" VerticalAlignment="Center">'
        '<TextBlock Text="Midnight Drive" Foreground="White" FontSize="15" FontWeight="SemiBold"/>'
        '<TextBlock Text="The Night Shift" Foreground="#8E8E93" FontSize="13"/></StackPanel></StackPanel>'
        '<Border Height="5" CornerRadius="2.5" Background="#40FFFFFF" Margin="0,18,0,0"><Border x:Name="PreviewProgress" HorizontalAlignment="Left" Width="120" CornerRadius="2.5" Background="White"/></Border>'
        '</StackPanel></Border>'
        '<TextBlock x:Name="PreviewLabel1" Text="Idle" Foreground="#AAFFFFFF" FontSize="13"/>'
        '<TextBlock x:Name="PreviewLabel2" Text="Live activity" Foreground="#AAFFFFFF" FontSize="13"/>'
        '<TextBlock x:Name="PreviewLabel3" Text="Expanded" Foreground="#AAFFFFFF" FontSize="13"/>'
        '</Canvas></Viewbox></Grid></Border>'),
    "Status": lambda t, d: (
        '<Border Style="{StaticResource Card}"><Grid><Grid.ColumnDefinitions><ColumnDefinition Width="Auto"/><ColumnDefinition/><ColumnDefinition Width="Auto"/></Grid.ColumnDefinitions>'
        '<Ellipse x:Name="StatusDot" Width="10" Height="10" Fill="#8E8E93" VerticalAlignment="Center" Margin="0,0,12,0"/>'
        '<StackPanel Grid.Column="1" VerticalAlignment="Center"><TextBlock x:Name="StatusText" Style="{StaticResource RowTitle}" Text="Checking…"/>'
        '<TextBlock x:Name="StatusDetail" Style="{StaticResource RowDesc}" Text=""/></StackPanel>'
        '<StackPanel Grid.Column="2" Orientation="Horizontal">'
        '<Button x:Name="StartButton" Style="{StaticResource Primary}" Content="Start island" Tag="action:start" Click="Command_Click" Margin="0,0,8,0"/>'
        '<Button Style="{StaticResource Secondary}" Content="Restart" Tag="action:restart" Click="Command_Click" Margin="0,0,8,0"/>'
        '<Button Style="{StaticResource Secondary}" Content="Quit island" Tag="action:stop" Click="Command_Click"/>'
        '</StackPanel></Grid></Border>'),
}

def gen_section(key, title, blocks, visible):
    out = [f'<StackPanel x:Name="Page_{key}" Visibility="{"Visible" if visible else "Collapsed"}">']
    out.append(f'<TextBlock Style="{{StaticResource PageTitle}}" Text="{a(title)}"/>')
    for b in blocks:
        if b[0] == "card":
            _, header, rows = b
            if header:
                out.append(f'<TextBlock Style="{{StaticResource CardHeader}}" Text="{a(header)}"/>')
            out.append('<Border Style="{StaticResource Card}"><StackPanel>')
            for i, r in enumerate(rows):
                if i > 0:
                    out.append('<Rectangle Style="{StaticResource Divider}"/>')
                out.append(gen_row(r))
            out.append('</StackPanel></Border>')
        else:
            out.append(gen_row(b))
    out.append('</StackPanel>')
    return "\n".join(out)

nav = []
pages = []
for i, (key, icon, title, blocks) in enumerate(SECTIONS):
    nav.append(
        f'<RadioButton Style="{{StaticResource NavItem}}" GroupName="nav" Tag="{key}" IsChecked="{"True" if i == 0 else "False"}" Checked="Nav_Checked">'
        f'<StackPanel Orientation="Horizontal"><TextBlock FontFamily="{{StaticResource IconFont}}" Text="{icon}" FontSize="15" Width="22" VerticalAlignment="Center"/>'
        f'<TextBlock Text="{a(title)}" Margin="10,0,0,0" VerticalAlignment="Center"/></StackPanel></RadioButton>')
    pages.append(gen_section(key, title, blocks, i == 0))

about = '''<StackPanel x:Name="Page_about" Visibility="Collapsed">
<TextBlock Style="{StaticResource PageTitle}" Text="About"/>
<Border Style="{StaticResource Card}"><StackPanel Margin="0,6">
<TextBlock Text="WinIsland" FontSize="22" FontWeight="SemiBold" Foreground="White"/>
<TextBlock Style="{StaticResource RowDesc}" Text="A Dynamic Island for Windows 10 and 11. Version 1.0" Margin="0,4,0,14"/>
<TextBlock Style="{StaticResource RowDesc}" TextWrapping="Wrap" Text="Click the island to expand it. Scroll on it to change volume, or to switch pages when expanded. Right-click for options. Drag files onto it to keep them on the shelf. Ctrl+Alt+I toggles it from anywhere."/>
<TextBlock Style="{StaticResource RowDesc}" TextWrapping="Wrap" Margin="0,12,0,0" Text="Settings are stored in %AppData%\\WinIsland\\settings.json and apply instantly."/>
</StackPanel></Border></StackPanel>'''
nav.append('<RadioButton Style="{StaticResource NavItem}" GroupName="nav" Tag="about" Checked="Nav_Checked"><StackPanel Orientation="Horizontal">'
           '<TextBlock FontFamily="{StaticResource IconFont}" Text="" FontSize="15" Width="22" VerticalAlignment="Center"/>'
           '<TextBlock Text="About" Margin="10,0,0,0" VerticalAlignment="Center"/></StackPanel></RadioButton>')
pages.append(about)

xaml = f'''<!-- <auto-generated> by tools/gen_settings_ui.py. Edit the spec there, not here. </auto-generated> -->
<Window x:Class="WinIsland.Settings.MainWindow"
        xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
        xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
        Title="WinIsland Settings" Width="1040" Height="720" MinWidth="860" MinHeight="560"
        WindowStartupLocation="CenterScreen" Background="#161618" Foreground="White"
        FontFamily="Segoe UI Variable Text, Segoe UI" FontSize="13"
        TextOptions.TextFormattingMode="Display">
    <WindowChrome.WindowChrome>
        <WindowChrome CaptionHeight="44" ResizeBorderThickness="6" GlassFrameThickness="0" CornerRadius="0" UseAeroCaptionButtons="False"/>
    </WindowChrome.WindowChrome>
    <Grid x:Name="RootGrid">
        <Grid.ColumnDefinitions>
            <ColumnDefinition Width="236"/>
            <ColumnDefinition/>
        </Grid.ColumnDefinitions>

        <!-- Sidebar -->
        <Border Background="#101012">
            <DockPanel Margin="14,0,14,16">
                <StackPanel DockPanel.Dock="Top" Orientation="Horizontal" Margin="6,16,0,22">
                    <Border Width="34" Height="16" CornerRadius="8" Background="Black" BorderBrush="#33FFFFFF" BorderThickness="1" VerticalAlignment="Center"/>
                    <TextBlock Text="WinIsland" FontSize="16" FontWeight="SemiBold" Margin="10,0,0,0" VerticalAlignment="Center"/>
                </StackPanel>
                <TextBlock DockPanel.Dock="Bottom" x:Name="SavedText" Foreground="#8E8E93" FontSize="11.5" Margin="8,0,0,0" Text="Changes apply instantly"/>
                <StackPanel>
                    {"".join(nav)}
                </StackPanel>
            </DockPanel>
        </Border>

        <!-- Caption buttons -->
        <StackPanel Grid.Column="1" Orientation="Horizontal" HorizontalAlignment="Right" VerticalAlignment="Top" Panel.ZIndex="10"
                    WindowChrome.IsHitTestVisibleInChrome="True">
            <Button Style="{{StaticResource Caption}}" Content="&#xE921;" Click="Minimize_Click"/>
            <Button Style="{{StaticResource Caption}}" Content="&#xE922;" Click="Maximize_Click"/>
            <Button Style="{{StaticResource CaptionClose}}" Content="&#xE8BB;" Click="Close_Click"/>
        </StackPanel>

        <ScrollViewer Grid.Column="1" x:Name="PageScroller" VerticalScrollBarVisibility="Auto" Margin="0,44,0,0" Focusable="False">
            <Grid Margin="40,0,40,40" MaxWidth="820" HorizontalAlignment="Stretch">
                {"".join(pages)}
            </Grid>
        </ScrollViewer>
    </Grid>
</Window>
'''

path = os.path.join(os.path.dirname(__file__), "..", "src", "WinIsland.Settings", "MainWindow.xaml")
with open(path, "w", encoding="utf-8", newline="\r\n") as f:
    f.write(xaml)
print("wrote", path)
