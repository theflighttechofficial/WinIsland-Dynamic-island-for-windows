using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using WinIsland.Core;
using WinIsland.Services;

namespace WinIsland
{
    /// <summary>
    /// The island window. A transparent, click-through (outside the island), topmost, non-activating
    /// tool window that spans the top-centre of the chosen display. This file holds window plumbing,
    /// settings and input; see IslandWindow.Morph.cs (animation/layout) and IslandWindow.Activities.cs.
    /// </summary>
    public partial class IslandWindow : Window
    {
        private const int HotkeyId = 0x5149;
        private const int OrbDebugHotkeyId = 0x514A;
        private Morph.OrbDebugWindow _orbDebug;

        private readonly IslandSettings S;
        private IntPtr _hwnd;
        private HwndSource _source;
        private MonitorDescriptor _monitor;
        private readonly Effect _shadow;

        private FileSystemWatcher _settingsWatcher;
        private readonly DispatcherTimer _settingsDebounce;
        private readonly DispatcherTimer _topmostTimer;
        private readonly DispatcherTimer _collapseTimer;
        private readonly DispatcherTimer _hoverExpandTimer;
        private readonly DispatcherTimer _dropLeaveTimer;
        private CancellationTokenSource _ipcCts;
        private System.Windows.Forms.NotifyIcon _tray;
        private System.Windows.Forms.ToolStripMenuItem _trayPause;

        private bool _hovering;
        private readonly DispatcherTimer _ghostTimer;
        private bool _clickThrough;
        private DateTime? _ghostEnteredUtc;
        private bool _pressed;
        private bool _dragOut;
        private bool _quitting;
        private ContextMenu _menu;
        private DateTime _snoozeUntil = DateTime.MinValue;

        public IslandWindow()
        {
            InitializeComponent();
            S = SettingsStore.Load();
            _shadow = IslandShape.Effect;
            _ghostTimer = new DispatcherTimer(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(35) };
            _ghostTimer.Tick += (s, e) => GhostTick();

            _settingsDebounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(150) };
            _settingsDebounce.Tick += (s, e) => { _settingsDebounce.Stop(); ReloadSettings(); };

            _topmostTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
            _topmostTimer.Tick += (s, e) => KeepOnTop();

            _collapseTimer = new DispatcherTimer();
            _collapseTimer.Tick += (s, e) =>
            {
                _collapseTimer.Stop();
                if (_hovering || (_menu != null && _menu.IsOpen)) return;
                Collapse();
            };

            _hoverExpandTimer = new DispatcherTimer();
            _hoverExpandTimer.Tick += (s, e) =>
            {
                _hoverExpandTimer.Stop();
                if (_hovering && !_expanded) Expand();
            };

            _dropLeaveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(140) };
            _dropLeaveTimer.Tick += (s, e) =>
            {
                _dropLeaveTimer.Stop();
                if (_dropActive) { _dropActive = false; Update(); }
            };

            InitMorph();

            Island.MouseEnter += Island_MouseEnter;
            Island.MouseLeave += Island_MouseLeave;
            Island.MouseLeftButtonUp += Island_MouseLeftButtonUp;
            Island.PreviewMouseLeftButtonDown += Island_PreviewMouseLeftButtonDown;
            Island.MouseRightButtonUp += Island_MouseRightButtonUp;
            Island.MouseWheel += Island_MouseWheel;
            Island.DragEnter += Island_DragOver;
            Island.DragOver += Island_DragOver;
            Island.DragLeave += Island_DragLeave;
            Island.Drop += Island_Drop;
            Bubble.MouseLeftButtonUp += Bubble_MouseLeftButtonUp;
            Bubble.MouseEnter += (s, e) => _collapseTimer.Stop();

            SourceInitialized += OnSourceInitialized;
            Loaded += OnLoaded;
            DpiChanged += (s, e) => Dispatcher.BeginInvoke(new Action(Reposition), DispatcherPriority.Background);
            Microsoft.Win32.SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
        }

        #region Window plumbing

        private void OnSourceInitialized(object sender, EventArgs e)
        {
            _hwnd = new WindowInteropHelper(this).Handle;
            Native.MakeToolWindow(_hwnd);
            _source = HwndSource.FromHwnd(_hwnd);
            _source?.AddHook(WndProc);
            Native.AddClipboardFormatListener(_hwnd);
            // hidden orb debug panel: Ctrl+Alt+O (fixed key, not in Settings)
            if (!Native.RegisterHotKey(_hwnd, OrbDebugHotkeyId, Native.MOD_CONTROL | Native.MOD_ALT | Native.MOD_NOREPEAT, 'O'))
                AppPaths.Log("Hotkey Ctrl+Alt+O (orb debug) is already used by another app.");
        }

        private void ShowOrbDebug()
        {
            if (_orbDebug == null)
            {
                _orbDebug = new Morph.OrbDebugWindow(OrbLiveStatus);
                _orbDebug.Drive += OnOrbDebugDrive;
                _orbDebug.Closed += (s, e) => { _orbDebug = null; OnOrbDebugDrive(false, default, null, null, 0); };
                _orbDebug.Show();
            }
            _orbDebug.Activate();
        }

        private void OnLoaded(object sender, RoutedEventArgs e)
        {
            InitServices();
            ApplySettings();
            SnapToCurrentView();
            StartSettingsWatcher();
            StartIpc();
            CreateTray();
            _topmostTimer.Start();
            _ghostTimer.Start();
        }

        private void OnDisplaySettingsChanged(object sender, EventArgs e)
            => Dispatcher.BeginInvoke(new Action(Reposition), DispatcherPriority.Background);

        private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {

            if (msg == Native.WM_CLIPBOARDUPDATE)
            {
                // read it outside the window procedure; the copying app may still hold the clipboard
                Dispatcher.BeginInvoke(new Action(OnClipboardUpdate), DispatcherPriority.Background);
                return IntPtr.Zero;
            }
            if (msg == 0x020E /* WM_MOUSEHWHEEL: two-finger horizontal swipe / tilt wheel */)
            {
                OnHorizontalWheel((short)((wParam.ToInt64() >> 16) & 0xFFFF));
                handled = true;
                return IntPtr.Zero;
            }
            if (msg == Native.WM_MOUSEACTIVATE)
            {
                handled = true;
                return new IntPtr(Native.MA_NOACTIVATE);
            }
            if (msg == Native.WM_HOTKEY && wParam.ToInt32() == HotkeyId)
            {
                if (_expanded) Collapse(); else Expand();
                handled = true;
            }
            if (msg == Native.WM_HOTKEY && wParam.ToInt32() == OrbDebugHotkeyId)
            {
                ShowOrbDebug();
                handled = true;
            }
            return IntPtr.Zero;
        }

        private void KeepOnTop()
        {
            if (_hwnd == IntPtr.Zero) return;
            Native.SetWindowPos(_hwnd, Native.HWND_TOPMOST, 0, 0, 0, 0,
                Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
        }

        /// <summary>Places the window at the top-centre of the selected display (physical pixels).</summary>
        private void Reposition()
        {
            _monitor = MonitorHelper.Get(S.MonitorIndex);
            if (_hwnd == IntPtr.Zero || _monitor == null) return;
            if (_fullscreen != null) _fullscreen.MonitorHandle = _monitor.Handle;

            double dpi = Native.GetDpiForWindow(_hwnd) / 96.0;
            if (dpi <= 0) dpi = 1;
            int pw = (int)Math.Round(Width * dpi);
            int ph = (int)Math.Round(Height * dpi);
            int x = _monitor.Bounds.Left + (_monitor.Bounds.Width - pw) / 2 + (int)Math.Round(S.HorizontalOffset * dpi);
            int y = _monitor.Bounds.Top;
            Native.SetWindowPos(_hwnd, Native.HWND_TOPMOST, x, y, pw, ph, Native.SWP_NOACTIVATE);

            // Moving onto a display with a different DPI changes the scale: place it once more.
            double newDpi = Native.GetDpiForWindow(_hwnd) / 96.0;
            if (newDpi > 0 && Math.Abs(newDpi - dpi) > 0.01)
            {
                pw = (int)Math.Round(Width * newDpi);
                ph = (int)Math.Round(Height * newDpi);
                x = _monitor.Bounds.Left + (_monitor.Bounds.Width - pw) / 2 + (int)Math.Round(S.HorizontalOffset * newDpi);
                Native.SetWindowPos(_hwnd, Native.HWND_TOPMOST, x, y, pw, ph, Native.SWP_NOACTIVATE);
            }
        }

        #endregion

        #region Hover to interact

        private void SetClickThrough(bool on)
        {
            if (_hwnd == IntPtr.Zero || on == _clickThrough) return;
            _clickThrough = on;
            long ex = Native.GetWindowLongPtr(_hwnd, Native.GWL_EXSTYLE).ToInt64();
            ex = on ? ex | Native.WS_EX_TRANSPARENT : ex & ~(long)Native.WS_EX_TRANSPARENT;
            Native.SetWindowLongPtr(_hwnd, Native.GWL_EXSTYLE, new IntPtr(ex));
        }

        /// <summary>
        /// "Never in the way": while click-through, clicks reach whatever is under the island.
        /// Resting the cursor on it for a moment makes it interactive (and it grows to say so).
        /// </summary>
        private void GhostTick()
        {
            if (_hwnd == IntPtr.Zero || _isHidden) return;
            if (!S.ClickThroughUntilHover || _expanded || _dropActive || (_menu != null && _menu.IsOpen))
            {
                SetClickThrough(false);
                _ghostEnteredUtc = null;
                return;
            }

            if (!Native.GetCursorPos(out var pt)) return;
            bool inside = ScreenRectOf(Island, 3).Contains(pt.X, pt.Y) ||
                          (Bubble.Visibility == Visibility.Visible && ScreenRectOf(Bubble, 3).Contains(pt.X, pt.Y));

            if (inside)
            {
                if (_ghostEnteredUtc == null) _ghostEnteredUtc = DateTime.UtcNow;
                if (_clickThrough && (DateTime.UtcNow - _ghostEnteredUtc.Value).TotalMilliseconds >= S.HoverActivateDelayMs)
                {
                    SetClickThrough(false);
                    if (!_hovering)
                    {
                        _hovering = true;
                        Island_MouseEnter(Island, null);
                    }
                }
            }
            else
            {
                _ghostEnteredUtc = null;
                if (!_clickThrough)
                {
                    SetClickThrough(true);
                    if (_hovering)
                    {
                        _hovering = false;
                        _pressed = false;
                        Update();
                    }
                }
            }
        }

        private Rect ScreenRectOf(FrameworkElement el, double inflate)
        {
            try
            {
                if (!el.IsVisible || el.ActualWidth <= 0) return Rect.Empty;
                var a = el.PointToScreen(new Point(0, 0));
                var b = el.PointToScreen(new Point(el.ActualWidth, el.ActualHeight));
                var r = new Rect(a, b);
                r.Inflate(inflate, inflate);
                return r;
            }
            catch
            {
                return Rect.Empty;
            }
        }

        #endregion

        #region Settings

        private void StartSettingsWatcher()
        {
            try
            {
                _settingsWatcher = new FileSystemWatcher(AppPaths.DataDir)
                {
                    Filter = "settings.json*",
                    NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.Size,
                    EnableRaisingEvents = true,
                };
                FileSystemEventHandler changed = (s, e) => Dispatcher.InvokeAsync(RestartSettingsDebounce);
                _settingsWatcher.Changed += changed;
                _settingsWatcher.Created += changed;
                _settingsWatcher.Renamed += (s, e) => Dispatcher.InvokeAsync(RestartSettingsDebounce);
            }
            catch (Exception ex)
            {
                AppPaths.Log("Settings watcher failed: " + ex.Message);
            }
        }

        private void RestartSettingsDebounce()
        {
            _settingsDebounce.Stop();
            _settingsDebounce.Start();
        }

        private void ReloadSettings()
        {
            S.CopyFrom(SettingsStore.Load());
            ApplySettings();
        }

        private static Color ParseColor(string hex, Color fallback)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(hex)) return fallback;
                var c = ColorConverter.ConvertFromString(hex.Trim());
                return c is Color color ? color : fallback;
            }
            catch
            {
                return fallback;
            }
        }

        private Brush _accent = Brushes.DodgerBlue;

        /// <summary>Pushes every setting into the UI, springs and services. Safe to call repeatedly.</summary>
        private void ApplySettings()
        {
            // Springs
            if (AnimationPresets.TryGet(S.AnimationPreset, out var k, out var d))
            {
                S.SpringStiffness = k;
                S.SpringDamping = d;
            }
            foreach (var sp in AllSprings)
            {
                sp.Stiffness = Math.Max(40, S.SpringStiffness);
                sp.Damping = Math.Max(2, S.SpringDamping);
            }

            // Colours
            var bg = ParseColor(S.BackgroundColor, Colors.Black);
            bg.A = (byte)Math.Round(255 * Math.Max(0.2, Math.Min(1, S.BackgroundOpacity)));
            var bgBrush = new SolidColorBrush(bg);
            bgBrush.Freeze();
            IslandShape.Fill = bgBrush;
            Bubble.Background = bgBrush;
            EarLeft.Fill = bgBrush;
            EarRight.Fill = bgBrush;

            var accent = new SolidColorBrush(ParseColor(S.AccentColor, Color.FromRgb(0x0A, 0x84, 0xFF)));
            accent.Freeze();
            _accent = accent;
            CshIcon.Foreground = accent;
            DropGlyph.Foreground = accent;

            _notch = S.IslandStyle == "Notch";
            _top = _notch ? 0 : Math.Max(0, S.TopOffset);
            IslandShape.Effect = S.ShowShadow ? _shadow : null;
            var outline = new SolidColorBrush(Color.FromArgb(0x38, 0xFF, 0xFF, 0xFF));
            outline.Freeze();
            IslandShape.Stroke = S.ShowBorder ? outline : null;
            IslandShape.StrokeThickness = S.ShowBorder ? 1 : 0;
            Bubble.BorderThickness = new Thickness(S.ShowBorder ? 1 : 0);
            Bubble.BorderBrush = outline;

            // iOS typography: SF Pro when installed, otherwise the bundled Inter.
            FontFamily = IslandFonts.Resolve(S.FontMode);
            EarLeft.Visibility = EarRight.Visibility = _notch ? Visibility.Visible : Visibility.Collapsed;

            // Window / stage size
            double scale = Math.Max(0.5, Math.Min(2.5, S.Scale));
            _stageW = Math.Max(S.ExpandedWidth, S.CompactWidth + 80) + 2 * (S.IdleHeight + BubbleGap + 30) + 80;
            _stageH = 300 + _top + 40;
            Stage.Width = _stageW;
            Stage.Height = _stageH;
            Stage.RenderTransform = new ScaleTransform(scale, scale);
            Width = _stageW * scale;
            Height = _stageH * scale;
            BuildPinnedApps();
            _idleDual = S.AdaptToHiddenTaskbar && Native.IsTaskbarAutoHide();
            BuildViews();
            Reposition();

            // Services
            _battery.LowThreshold = S.LowBatteryThreshold;
            IdleBatteryGlyph.LowThreshold = HomeBattery.LowThreshold = AcBattery.LowThreshold = AlBattery.LowThreshold = S.LowBatteryThreshold;

            bool needKeys = S.IslandEnabled && ((S.ReplaceVolumeFlyout && S.VolumeHudEnabled) || S.CapsLockIndicator);
            if (needKeys) _keys.Install(); else _keys.Uninstall();
            if (S.PrivacyIndicators || S.CallsEnabled || S.ScreenCaptureIndicator) _privacy.Start(); else _privacy.Stop();
            if (!S.ClickThroughUntilHover) SetClickThrough(false);
            if (S.MediaEnabled && (S.MusicGlow || S.RealSpectrum)) _spectrum.Start(); else _spectrum.Stop();
            if (S.DownloadsEnabled) _downloads.Start(); else _downloads.Stop();
            QuickRow.Visibility = S.QuickActionsEnabled ? Visibility.Visible : Visibility.Collapsed;
            if (S.WeatherEnabled) _ = _weather.RefreshAsync(S.WeatherCity, S.TemperatureUnit);
            UpdateWeatherUI();
            UpdateGlowPalette();
            ApplyFocusSettings();
            if (!S.FocusEnabled && _focus.IsActive) _focus.Stop();
            if (!S.CaptionsEnabled && _captions.Running) _captions.Stop();
            if (!S.CameraMirror && _camera.Running) _ = StopMirrorAsync();
            _ = _calendar.RefreshAsync(S.CalendarIcsUrl);
            if (S.HideInFullscreen) _fullscreen.Start(); else _fullscreen.Stop();
            if (S.NotificationsEnabled && !_notificationsStarted)
            {
                _notificationsStarted = true;
                _ = _notifications.StartAsync();
            }
            else if (!S.NotificationsEnabled && _notificationsStarted)
            {
                _notificationsStarted = false;
                _notifications.Stop();
            }

            RegisterHotkey();
            if (_tray != null)
            {
                _tray.Visible = S.ShowTrayIcon;
                _trayPause.Checked = !S.IslandEnabled;
            }

            UpdateIdleUI();
            UpdateMediaUI();
            UpdatePrivacyUI();
            UpdateShelfUI();
            UpdateHomeUI();
            _currentKey = null; // force content refresh
            Update();
        }

        private void RegisterHotkey()
        {
            if (_hwnd == IntPtr.Zero) return;
            Native.UnregisterHotKey(_hwnd, HotkeyId);
            if (!S.HotkeyEnabled || string.IsNullOrWhiteSpace(S.HotkeyKey)) return;

            uint vk = 0;
            var keyText = S.HotkeyKey.Trim();
            if (keyText.Length == 1 && char.IsLetterOrDigit(keyText[0]))
                vk = char.ToUpperInvariant(keyText[0]);
            else if (Enum.TryParse(keyText, true, out Key key))
                vk = (uint)KeyInterop.VirtualKeyFromKey(key);

            if (vk == 0) return;
            if (!Native.RegisterHotKey(_hwnd, HotkeyId, Native.MOD_CONTROL | Native.MOD_ALT | Native.MOD_NOREPEAT, vk))
                AppPaths.Log("Hotkey Ctrl+Alt+" + keyText + " is already used by another app.");
        }

        #endregion

        #region IPC, tray, commands

        private void StartIpc()
        {
            _ipcCts = new CancellationTokenSource();
            _ = IslandIpc.RunServerAsync(cmd => Dispatcher.InvokeAsync(() => HandleCommand(cmd)), _ipcCts.Token);
        }

        private void HandleCommand(string cmd)
        {
            switch (cmd.ToLowerInvariant())
            {
                case "expand": Expand(); return;
                case "collapse": Collapse(); return;
                case "toggle": if (_expanded) Collapse(); else Expand(); return;
                case "reload": ReloadSettings(); return;
                case "quit": Quit(); return;
                case "show-settings": OpenSettingsApp(); return;
                case "orb-debug": ShowOrbDebug(); return;
            }
            if (cmd.StartsWith("test:", StringComparison.OrdinalIgnoreCase))
                RunTest(cmd.Substring(5).ToLowerInvariant());
        }

        private void CreateTray()
        {
            try
            {
                System.Drawing.Icon icon = null;
                using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("WinIsland.island.ico"))
                {
                    if (stream != null) icon = new System.Drawing.Icon(stream);
                }

                var menu = new System.Windows.Forms.ContextMenuStrip();
                menu.Items.Add("Customize…", null, (s, e) => Dispatcher.InvokeAsync(OpenSettingsApp));
                menu.Items.Add("Expand island", null, (s, e) => Dispatcher.InvokeAsync(() => Expand()));
                _trayPause = new System.Windows.Forms.ToolStripMenuItem("Pause island") { CheckOnClick = true, Checked = !S.IslandEnabled };
                _trayPause.Click += (s, e) => Dispatcher.InvokeAsync(() =>
                {
                    S.IslandEnabled = !_trayPause.Checked;
                    SettingsStore.Save(S);
                    ApplySettings();
                });
                menu.Items.Add(_trayPause);
                menu.Items.Add(new System.Windows.Forms.ToolStripSeparator());
                menu.Items.Add("Quit WinIsland", null, (s, e) => Dispatcher.InvokeAsync(Quit));

                _tray = new System.Windows.Forms.NotifyIcon
                {
                    Text = "WinIsland",
                    Icon = icon ?? System.Drawing.SystemIcons.Application,
                    ContextMenuStrip = menu,
                    Visible = S.ShowTrayIcon,
                };
                _tray.DoubleClick += (s, e) => Dispatcher.InvokeAsync(OpenSettingsApp);
            }
            catch (Exception ex)
            {
                AppPaths.Log("Tray icon failed: " + ex.Message);
            }
        }

        private void OpenSettingsApp()
        {
            try
            {
                var path = Path.Combine(AppContext.BaseDirectory, "WinIsland.Settings.exe");
                if (File.Exists(path))
                {
                    Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
                    Collapse();
                }
                else
                {
                    PushAlert(new IslandAlert
                    {
                        Glyph = "",
                        Title = "Settings app missing",
                        Accessory = "",
                        DurationMs = 2500,
                    });
                }
            }
            catch (Exception ex)
            {
                AppPaths.Log("Open settings failed: " + ex.Message);
            }
        }

        private void Quit()
        {
            if (_quitting) return;
            _quitting = true;
            try
            {
                _ipcCts?.Cancel();
                _settingsWatcher?.Dispose();
                Microsoft.Win32.SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
                if (_hwnd != IntPtr.Zero)
                {
                    Native.UnregisterHotKey(_hwnd, HotkeyId);
                    Native.UnregisterHotKey(_hwnd, OrbDebugHotkeyId);
                    Native.RemoveClipboardFormatListener(_hwnd);
                }
                DisposeServices();
                _ghostTimer.Stop();
                if (_tray != null)
                {
                    _tray.Visible = false;
                    _tray.Dispose();
                }
            }
            catch (Exception ex)
            {
                AppPaths.Log("Shutdown error: " + ex.Message);
            }
            Application.Current.Shutdown();
        }

        #endregion

        #region Mouse, wheel, drag & drop

        private void Island_MouseEnter(object sender, MouseEventArgs e)
        {
            _hovering = true;
            _collapseTimer.Stop();
            if (S.ExpandOnHover && !_expanded && !_isHidden)
            {
                _hoverExpandTimer.Interval = TimeSpan.FromMilliseconds(Math.Max(50, S.ExpandOnHoverDelayMs));
                _hoverExpandTimer.Start();
            }
            Update();
        }

        private void Island_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (_expanded || _currentAlert != null) return;
            _pressed = true;
            Update();
        }

        private void Island_MouseLeave(object sender, MouseEventArgs e)
        {
            _hovering = false;
            _pressed = false;
            _hoverExpandTimer.Stop();
            if (_expanded)
            {
                _collapseTimer.Interval = TimeSpan.FromMilliseconds(Math.Max(1, S.CollapseDelayMs));
                _collapseTimer.Start();
            }
            Update();
        }

        private void Island_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            bool wasPressed = _pressed;
            _pressed = false;
            if (_currentAlert != null)
            {
                DismissAlert();
                return;
            }
            if (!_expanded)
            {
                Expand();
                e.Handled = true;
            }
            else if (wasPressed)
            {
                Update();
            }
        }

        private void Bubble_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            if (_bubbleKey == null) return;
            var key = _bubbleKey;
            _order.Remove(key);
            _order.Insert(0, key);
            Expand(key);
            e.Handled = true;
        }

        private void Island_MouseRightButtonUp(object sender, MouseButtonEventArgs e)
        {
            var menu = new ContextMenu();
            menu.Items.Add(MakeMenuItem(_expanded ? "Collapse" : "Expand", () => { if (_expanded) Collapse(); else Expand(); }));
            menu.Items.Add(MakeMenuItem("Customize…", OpenSettingsApp));
            menu.Items.Add(MakeMenuItem("Hide for 1 hour", () =>
            {
                _snoozeUntil = DateTime.UtcNow.AddHours(1);
                Collapse();
                Update();
            }));
            menu.Items.Add(new Separator());
            menu.Items.Add(MakeMenuItem("Quit WinIsland", Quit));
            menu.Closed += (s, a) =>
            {
                if (!_hovering && _expanded)
                {
                    _collapseTimer.Interval = TimeSpan.FromMilliseconds(Math.Max(1, S.CollapseDelayMs));
                    _collapseTimer.Start();
                }
            };
            _menu = menu;
            menu.PlacementTarget = Island;
            menu.IsOpen = true;
            e.Handled = true;
        }

        private static MenuItem MakeMenuItem(string header, Action action)
        {
            var item = new MenuItem { Header = header };
            item.Click += (s, e) => action();
            return item;
        }

        private void Island_MouseWheel(object sender, MouseWheelEventArgs e)
        {
            if (_expanded)
            {
                if (_pages.Count > 1)
                {
                    _pageIndex = (_pageIndex + (e.Delta < 0 ? 1 : -1) + _pages.Count) % _pages.Count;
                    Update();
                }
                e.Handled = true;
                return;
            }
            if (S.ScrollToChangeVolume && _audio.IsAvailable)
            {
                float step = Math.Max(1, S.VolumeStep) / 100f;
                _audio.Volume = _audio.Volume + (e.Delta > 0 ? step : -step);
                e.Handled = true;
            }
        }

        private void Island_DragOver(object sender, DragEventArgs e)
        {
            if (S.ShelfEnabled && !_dragOut && e.Data.GetDataPresent(DataFormats.FileDrop))
            {
                e.Effects = DragDropEffects.Copy;
                _dropLeaveTimer.Stop();
                if (!_dropActive)
                {
                    _dropActive = true;
                    Update();
                }
            }
            else
            {
                e.Effects = DragDropEffects.None;
            }
            e.Handled = true;
        }

        private void Island_DragLeave(object sender, DragEventArgs e)
        {
            _dropLeaveTimer.Stop();
            _dropLeaveTimer.Start();
        }

        private void Island_Drop(object sender, DragEventArgs e)
        {
            _dropLeaveTimer.Stop();
            _dropActive = false;
            if (S.ShelfEnabled && !_dragOut && e.Data.GetData(DataFormats.FileDrop) is string[] files && files.Length > 0)
            {
                int added = _shelf.Add(files);
                PushAlert(new IslandAlert
                {
                    Glyph = "",
                    GlyphBrush = _accent,
                    Title = added == 0 ? "Already on Shelf" : added == 1 ? "Added to Shelf" : $"{added} items added",
                    Accessory = $"{_shelf.Items.Count}",
                    DurationMs = 1800,
                });
            }
            Update();
            e.Handled = true;
        }

        #endregion
    }
}
