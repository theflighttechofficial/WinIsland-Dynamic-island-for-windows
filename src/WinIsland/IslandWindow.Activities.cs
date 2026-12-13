using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Media;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using WinIsland.Core;
using WinIsland.Services;

namespace WinIsland
{
    /// <summary>A transient message shown by the island (charging, Bluetooth, notifications, ...).</summary>
    internal sealed class IslandAlert
    {
        public bool Large;
        public string Glyph;
        public Brush GlyphBrush;
        public Brush IconBackground;
        public ImageSource Image;
        public string Title;
        public string Subtitle;
        public string Accessory;
        public Brush AccessoryBrush;
        public double? Battery;
        public bool BatteryCharging;
        public bool BatterySaver;
        public int DurationMs;
        public bool Sticky;
        public bool Urgent;
        public string Tag;
        /// <summary>Optional custom view key (e.g. "alert.unlock").</summary>
        public string View;
        public string ActionText;
        public Action Action;
        public Action OnDismiss;
    }

    /// <summary>Services, live activities, alerts and the content of every layer.</summary>
    public partial class IslandWindow
    {
        private static readonly Brush OrangeBrush = Frozen(Color.FromRgb(0xFF, 0x9F, 0x0A));
        private static readonly Brush GreenBrush = Frozen(Color.FromRgb(0x30, 0xD1, 0x58));
        private static readonly Brush RedBrush = Frozen(Color.FromRgb(0xFF, 0x45, 0x3A));
        private static readonly Brush DimBrush = Frozen(Color.FromRgb(0x8E, 0x8E, 0x93));
        private static readonly Brush YellowBrush = Frozen(Color.FromRgb(0xFF, 0xD6, 0x0A));
        private static readonly Brush ArtPlaceholder = Frozen(Color.FromRgb(0x2C, 0x2C, 0x2E));

        private static Brush Frozen(Color c)
        {
            var b = new SolidColorBrush(c);
            b.Freeze();
            return b;
        }

        private static Brush Tint(Brush b, byte alpha)
        {
            if (!(b is SolidColorBrush sb)) return b;
            var c = sb.Color;
            c.A = alpha;
            return Frozen(c);
        }

        private MediaService _media;
        private AudioService _audio;
        private BrightnessService _brightness;
        private BatteryService _battery;
        private PrivacyService _privacy;
        private TimerService _timer;
        private StopwatchService _stopwatch;
        private ShelfService _shelf;
        private BluetoothService _bluetooth;
        private NetworkService _network;
        private NotificationService _notifications;
        private FullscreenWatcher _fullscreen;
        private KeyboardHook _keys;
        private SpectrumService _spectrum;
        private ClipboardService _clipboard;
        private DownloadWatcher _downloads;
        private SystemStatsService _stats;
        private WeatherService _weather;
        private FocusService _focus;
        private CalendarService _calendar;
        private AudioMixerService _mixer;
        private CaptionsService _captions;
        private CameraService _camera;
        private int _pinnedCount;
        private bool _notificationsStarted;

        private DispatcherTimer _clockTimer;
        private DispatcherTimer _vizTimer;
        private DispatcherTimer _hudTimer;
        private DispatcherTimer _alertTimer;
        private DispatcherTimer _brightnessApply;
        private int _pendingBrightness = -1;

        private readonly List<IslandAlert> _alertQueue = new List<IslandAlert>();
        private IslandAlert _currentAlert;
        private bool _hudActive;
        private bool _skipNextHud;
        private DateTime _mediaLastPlayingUtc = DateTime.MinValue;
        private string _lastActsSignature = "";
        private DateTime _privacyTestUntil = DateTime.MinValue;
        private SoundPlayer _alarm;
        private DateTime _lastVizTick = DateTime.UtcNow;

        private void InitServices()
        {
            var ui = Dispatcher;

            _media = new MediaService(ui);
            _media.Changed += OnMediaChanged;
            _media.TrackChanged += OnTrackChanged;
            _ = _media.InitAsync();

            _audio = new AudioService(ui);
            _audio.MuteChanged += OnMuteChanged;
            _audio.VolumeChanged += OnVolumeChanged;
            _audio.Init();

            _brightness = new BrightnessService(ui);
            _brightness.Changed += v =>
            {
                if (S.BrightnessHudEnabled) ShowHud("brightness", v / 100.0, false);
                if (!HomeBrightness.IsDragging) HomeBrightness.Value = v / 100.0;
            };
            _brightness.Start();

            _battery = new BatteryService { LowThreshold = S.LowBatteryThreshold };
            _battery.Changed += () => { UpdateIdleUI(); UpdateHomeBattery(); };
            _battery.PluggedIn += () => { if (S.ChargingEnabled) ShowChargingAlert(true); };
            _battery.Unplugged += () => { if (S.ChargingEnabled) ShowChargingAlert(false); };
            _battery.FullyCharged += () =>
            {
                if (!S.ChargingEnabled) return;
                PushAlert(new IslandAlert
                {
                    Glyph = "", GlyphBrush = GreenBrush, Title = "Fully Charged",
                    Accessory = "100%", AccessoryBrush = GreenBrush, Battery = 1, BatteryCharging = true,
                    Tag = "battery",
                });
            };
            _battery.LowBattery += pct =>
            {
                if (!S.LowBatteryAlerts) return;
                PushAlert(new IslandAlert
                {
                    Large = true, Battery = pct / 100.0, IconBackground = Tint(RedBrush, 0x38),
                    Title = "Low Battery", Subtitle = $"{pct}% battery remaining", Tag = "battery",
                    DurationMs = Math.Max(4500, S.AlertDurationMs),
                });
            };
            _battery.Start();

            _privacy = new PrivacyService();
            _privacy.Changed += () => { UpdatePrivacyUI(); EvaluateCallAndCapture(); };

            _timer = new TimerService();
            _timer.Changed += () => { UpdateTimerUI(); Update(); };
            _timer.Tick += UpdateTimerUI;
            _timer.Finished += OnTimerFinished;

            _stopwatch = new StopwatchService();
            _stopwatch.Changed += () => { UpdateStopwatchUI(); Update(); };
            _stopwatch.Tick += UpdateStopwatchUI;

            _shelf = new ShelfService();
            _shelf.Load();
            ShelfList.ItemsSource = _shelf.Items;
            _shelf.Changed += () => { UpdateShelfUI(); Update(); };

            _bluetooth = new BluetoothService(ui);
            _bluetooth.ConnectionChanged += OnBluetooth;
            _bluetooth.Start();

            _network = new NetworkService(ui);
            _network.StatusChanged += OnNetwork;
            _network.Start();

            _notifications = new NotificationService();
            _notifications.Received += OnNotification;

            _fullscreen = new FullscreenWatcher(() => _hwnd);
            _fullscreen.Changed += Update;

            _keys = new KeyboardHook { Handler = OnKey };

            _spectrum = new SpectrumService();
            _clipboard = new ClipboardService();
            _clipboard.Copied += OnCopied;
            ClipList.ItemsSource = _clipboard.Items;
            _downloads = new DownloadWatcher(ui);
            _downloads.Completed += OnDownloadCompleted;
            _stats = new SystemStatsService();
            _weather = new WeatherService();
            _weather.Updated += () => Dispatcher.InvokeAsync(() => { UpdateWeatherUI(); UpdateIdleUI(); });
            InitGlow();

            _focus = new FocusService();
            _focus.Changed += () => { UpdateFocusUI(); Update(); };
            _focus.Tick += UpdateFocusUI;
            _focus.PhaseEnded += OnFocusPhaseEnded;
            _calendar = new CalendarService();
            _calendar.Updated += () => Dispatcher.InvokeAsync(() => { EvaluateMeeting(); UpdateAgendaUI(); });
            _mixer = new AudioMixerService();
            MixerList.ItemsSource = _mixer.Apps;
            _captions = new CaptionsService();
            _captions.Changed += () => { CaptionText.Text = _captions.Text; Update(); };
            _captions.Failed += msg => PushAlert(new IslandAlert { Glyph = "\uE7BA", GlyphBrush = OrangeBrush, Title = "Captions", Accessory = msg, AccessoryBrush = DimBrush, DurationMs = 3500 });
            _camera = new CameraService(ui);
            _camera.FrameSourceChanged += () =>
            {
                CameraHint.Visibility = Visibility.Collapsed;
                CameraView.Background = new ImageBrush(_camera.Frame)
                {
                    Stretch = Stretch.UniformToFill,
                    RelativeTransform = new ScaleTransform(-1, 1, 0.5, 0.5), // mirrored, like a real mirror
                };
            };
            _camera.Failed += msg =>
            {
                PushAlert(new IslandAlert { Glyph = "\uE714", GlyphBrush = OrangeBrush, Title = "Mirror", Accessory = msg, AccessoryBrush = DimBrush, DurationMs = 3500 });
                Collapse();
            };
            _bluetooth.BatteryReported += OnBluetoothBattery;
            _battery.SaverChanged += on =>
            {
                if (S.BatterySaverAlerts) ShowSaverAlert(on);
            };
            Microsoft.Win32.SystemEvents.SessionSwitch += OnSessionSwitch;

            // Interactive bars
            HomeVolume.UserChanged += v => _audio.Volume = (float)v;
            HomeBrightness.UserChanged += v =>
            {
                _pendingBrightness = (int)Math.Round(v * 100);
                if (!_brightnessApply.IsEnabled) _brightnessApply.Start();
            };
            EmProgress.UserCommitted += v =>
            {
                if (_media.Duration > TimeSpan.Zero)
                    _media.Seek(TimeSpan.FromSeconds(v * _media.Duration.TotalSeconds));
            };

            _brightnessApply = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(90) };
            _brightnessApply.Tick += (s, e) =>
            {
                _brightnessApply.Stop();
                if (_pendingBrightness >= 0) _brightness.Set(_pendingBrightness);
                _pendingBrightness = -1;
            };

            _hudTimer = new DispatcherTimer();
            _hudTimer.Tick += (s, e) => { _hudTimer.Stop(); _hudActive = false; Update(); };

            _alertTimer = new DispatcherTimer();
            _alertTimer.Tick += (s, e) =>
            {
                _alertTimer.Stop();
                if (_hovering && _currentAlert != null && !_currentAlert.Sticky)
                {
                    _alertTimer.Interval = TimeSpan.FromMilliseconds(1200); // let the user read it
                    _alertTimer.Start();
                    return;
                }
                DismissAlert();
            };

            _clockTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            _clockTimer.Tick += (s, e) => OnClockTick();
            _clockTimer.Start();

            _vizTimer = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(33) };
            _vizTimer.Tick += (s, e) => OnVisualizerTick();

            InitOrb();
        }

        private void DisposeServices()
        {
            _clockTimer?.Stop();
            _vizTimer?.Stop();
            DisposeOrb();
            _spectrum?.Stop();
            _downloads?.Dispose();
            _captions?.Stop();
            _ = _camera?.StopAsync();
            Microsoft.Win32.SystemEvents.SessionSwitch -= OnSessionSwitch;
            StopAlarm();
            _keys?.Dispose();
            _media?.Dispose();
            _audio?.Dispose();
            _brightness?.Dispose();
            _battery?.Dispose();
            _privacy?.Dispose();
            _bluetooth?.Dispose();
            _network?.Dispose();
            _notifications?.Dispose();
            _fullscreen?.Dispose();
        }

        #region Activities

        private bool MediaActive =>
            _media != null && _media.HasSession &&
            (_media.IsPlaying || DateTime.UtcNow - _mediaLastPlayingUtc < TimeSpan.FromMinutes(3));

        /// <summary>Active live activities, most recent first (the first one owns the island).</summary>
        private List<string> ActiveActivities()
        {
            var active = new List<string>();
            if (S.CaptionsEnabled && _captions.Running) active.Add("captions");
            if (_callActive) active.Add("call");
            if (_meetingActive) active.Add("meeting");
            if (S.FocusEnabled && _focus.IsActive) active.Add("focus");
            if (_captureActive) active.Add("capture");
            if (S.TimerEnabled && _timer.State != TimerState.Idle) active.Add("timer");
            if (S.MediaEnabled && MediaActive) active.Add("media");
            if (S.StopwatchEnabled && _stopwatch.IsActive) active.Add("stopwatch");
            if (S.ShelfEnabled && _shelf.Items.Count > 0) active.Add("shelf");

            _order.RemoveAll(k => !active.Contains(k));
            foreach (var k in active)
            {
                if (_order.Contains(k)) continue;
                if (k == "shelf") _order.Add(k);
                else _order.Insert(0, k);
            }
            // A call always owns the island, like on iPhone; live captions sit on top while running.
            if (_order.Remove("call")) _order.Insert(0, "call");
            if (_order.Remove("captions")) _order.Insert(0, "captions");
            return _order.ToList();
        }

        private int _ticks;

        private void OnClockTick()
        {
            _ticks++;
            if (_ticks % 3 == 0) CheckTaskbarAutoHide();
            if (S.StatsPage) _stats.Sample();
            if (_currentKey == "expanded.stats") UpdateStatsUI();
            if (S.WeatherEnabled && _ticks % 60 == 0) _ = _weather.RefreshAsync(S.WeatherCity, S.TemperatureUnit);
            if (_ticks % 60 == 1) _ = _calendar.RefreshAsync(S.CalendarIcsUrl);
            EvaluateMeeting();
            EvaluateCallAndCapture();
            if (_callActive) UpdateCallUI();
            if (_captureActive) UpdateCaptureUI();
            if (_media.IsPlaying) _mediaLastPlayingUtc = DateTime.UtcNow;
            UpdateIdleUI();
            if (_currentKey == "expanded.home") UpdateHomeClock();
            if (_privacyTestUntil != DateTime.MinValue && DateTime.UtcNow > _privacyTestUntil)
            {
                _privacyTestUntil = DateTime.MinValue;
                UpdatePrivacyUI();
            }
            if (_snoozeUntil != DateTime.MinValue && DateTime.UtcNow >= _snoozeUntil)
            {
                _snoozeUntil = DateTime.MinValue;
                Update();
            }
            if (_brightness.IsSupported != _homeHasBrightness)
            {
                BuildViews();
                UpdateHomeUI();
                Update();
            }

            var sig = string.Join(",", ActiveActivities());
            if (sig != _lastActsSignature)
            {
                _lastActsSignature = sig;
                Update();
            }
        }

        #endregion

        #region Media

        private void OnMediaChanged()
        {
            if (_media.IsPlaying) _mediaLastPlayingUtc = DateTime.UtcNow;
            UpdateMediaUI();
            if (_bubbleKey == "media") UpdateBubbleUI();
            UpdateGlowPalette();
            Update();
        }

        private void OnTrackChanged()
        {
            if (!S.MediaEnabled || !S.PopOnTrackChange || _expanded || !_media.IsPlaying) return;
            PushAlert(new IslandAlert
            {
                Large = true,
                Image = _media.Art,
                Glyph = "",
                Title = _media.Title,
                Subtitle = string.IsNullOrWhiteSpace(_media.Artist) ? _media.SourceApp : _media.Artist,
                DurationMs = 2600,
                Tag = "track",
            });
        }

        private static void SetArt(Border target, TextBlock placeholderGlyph, ImageSource art)
        {
            if (art != null)
            {
                target.Background = new ImageBrush(art) { Stretch = Stretch.UniformToFill };
                if (placeholderGlyph != null) placeholderGlyph.Visibility = Visibility.Collapsed;
            }
            else
            {
                target.Background = ArtPlaceholder;
                if (placeholderGlyph != null) placeholderGlyph.Visibility = Visibility.Visible;
            }
        }

        private void UpdateMediaUI()
        {
            if (_media == null) return;
            SetArt(CmArt, CmArtGlyph, _media.Art);
            SetArt(EmArt, EmArtGlyph, _media.Art);
            EmMarquee.Set(string.IsNullOrWhiteSpace(_media.Title) ? "Not Playing" : _media.Title, null);
            EmArtist.Text = _media.Artist ?? "";
            EmSource.Text = _media.SourceApp ?? "";
            EmPlay.Content = _media.IsPlaying ? "" : "";

            Brush viz = Brushes.White;
            if (S.AlbumArtTint && _media.ArtColor.HasValue) viz = Frozen(_media.ArtColor.Value);
            CmViz.Brush = viz;
            EmViz.Brush = viz;
            var vis = S.VisualizerStyle == "Off" ? Visibility.Collapsed : Visibility.Visible;
            CmViz.Visibility = vis;
            EmViz.Visibility = vis;
            CmViz.InvalidateVisual();
            EmViz.InvalidateVisual();
            bool showTitle = S.CompactShowTitle && !string.IsNullOrWhiteSpace(_media.Title);
            CmMarquee.Visibility = showTitle ? Visibility.Visible : Visibility.Collapsed;
            if (showTitle) CmMarquee.Set(_media.Title, _media.Artist);
            UpdateMediaProgress();
        }



        private void UpdateMediaProgress()
        {
            var dur = _media.Duration;
            bool hasTimeline = dur > TimeSpan.FromSeconds(1);
            EmProgress.Visibility = EmElapsed.Visibility = EmRemaining.Visibility = hasTimeline ? Visibility.Visible : Visibility.Hidden;
            if (!hasTimeline) return;
            var pos = _media.Position;
            if (!EmProgress.IsDragging) EmProgress.Value = pos.TotalSeconds / dur.TotalSeconds;
            var shown = EmProgress.IsDragging ? TimeSpan.FromSeconds(EmProgress.Value * dur.TotalSeconds) : pos;
            EmElapsed.Text = Controls.Fmt.Clock(shown);
            EmRemaining.Text = "-" + Controls.Fmt.Clock(dur - shown);
            EmProgress.IsInteractive = _media.CanSeek;
        }

        private void UpdateVisualizerTimer()
        {
            bool needed = _media != null && (_currentKey == "compact.media" || _currentKey == "expanded.media"
                                             || _currentKey == "compact.call" || _currentKey == "expanded.call");
            if (needed && !_vizTimer.IsEnabled) { _lastVizTick = DateTime.UtcNow; _vizTimer.Start(); }
            else if (!needed && _vizTimer.IsEnabled) _vizTimer.Stop();
            if (!needed) HideGlow();
        }

        private void OnVisualizerTick()
        {
            var now = DateTime.UtcNow;
            double dt = Math.Min(0.1, (now - _lastVizTick).TotalSeconds);
            _lastVizTick = now;
            if (_currentKey == "compact.call" || _currentKey == "expanded.call")
            {
                double mic = _audio.CaptureMuted ? 0 : _audio.CapturePeak;
                (_currentKey == "compact.call" ? CcViz : EcViz).Push(mic, !_audio.CaptureMuted, dt);
                return;
            }
            bool playing = _media.IsPlaying;
            bool spectrum = S.RealSpectrum && _spectrum.HasSignal;
            if (spectrum) _spectrum.CopyBands(_bandBuffer);
            if (S.VisualizerStyle != "Off")
            {
                var viz = _currentKey == "compact.media" ? CmViz : EmViz;
                if (spectrum) viz.PushBands(_bandBuffer, playing, dt);
                else viz.Push(S.AudioReactiveVisualizer ? _audio.Peak : -1, playing, dt);
            }
            if (_currentKey == "expanded.media") UpdateMediaProgress();
            UpdateGlow(dt, playing);
        }

        private void MediaPlay_Click(object sender, RoutedEventArgs e) => _media.PlayPause();
        private void MediaNext_Click(object sender, RoutedEventArgs e) => _media.Next();
        private void MediaPrev_Click(object sender, RoutedEventArgs e) => _media.Previous();

        #endregion

        #region Volume, brightness, silent mode

        private bool OnKey(int vk, bool down)
        {
            if (vk == Native.VK_CAPITAL)
            {
                // the toggle state flips after the hook returns; read it right after
                if (!down && S.CapsLockIndicator) Dispatcher.BeginInvoke(new Action(ShowCapsAlert), DispatcherPriority.Background);
                return false;
            }
            return OnVolumeKey(vk, down);
        }

        private bool OnVolumeKey(int vk, bool down)
        {
            // While hidden (fullscreen game, paused) let Windows show its own flyout.
            if (!S.ReplaceVolumeFlyout || !S.VolumeHudEnabled || !_audio.IsAvailable || _isHidden) return false;
            if (vk != Native.VK_VOLUME_UP && vk != Native.VK_VOLUME_DOWN && vk != Native.VK_VOLUME_MUTE) return false;
            if (down)
            {
                float step = Math.Max(1, S.VolumeStep) / 100f;
                if (vk == Native.VK_VOLUME_UP) _audio.Volume = _audio.Volume + step;
                else if (vk == Native.VK_VOLUME_DOWN) _audio.Volume = _audio.Volume - step;
                else _audio.Muted = !_audio.Muted;
            }
            return true; // swallow: the Windows flyout never appears
        }

        private void OnMuteChanged(bool muted)
        {
            if (!S.SilentModeIndicator) return;
            _skipNextHud = true;
            PushAlert(new IslandAlert
            {
                Glyph = muted ? "" : "",
                GlyphBrush = muted ? RedBrush : Brushes.White,
                Title = "Silent Mode",
                Accessory = muted ? "On" : "Off",
                AccessoryBrush = muted ? RedBrush : DimBrush,
                DurationMs = 1600,
                Tag = "silent",
            });
        }

        private void OnVolumeChanged(float volume, bool muted)
        {
            if (!HomeVolume.IsDragging) HomeVolume.Value = muted ? 0 : volume;
            HomeMute.Content = VolumeGlyph(volume, muted);
            if (_skipNextHud) { _skipNextHud = false; return; }
            if (S.VolumeHudEnabled) ShowHud("volume", volume, muted);
        }

        private static string VolumeGlyph(double v, bool muted)
        {
            if (muted) return "";
            if (v < 0.01) return "";
            if (v < 0.34) return "";
            if (v < 0.67) return "";
            return "";
        }

        private void ShowHud(string kind, double value, bool muted)
        {
            if (_expanded || _isHidden && !S.IslandEnabled) return;
            if (_currentAlert != null && !_currentAlert.Sticky) DismissAlert(false);
            value = Math.Max(0, Math.Min(1, value));
            HudIcon.Text = kind == "brightness" ? "" : VolumeGlyph(value, muted);
            // the bar glides to its new value on a spring instead of jumping
            if (!_hudActive) _hudValue.Snap(muted ? 0 : value);
            else _hudValue.SetTarget(muted ? 0 : value);
            HudBar.Fill = Brushes.White;
            HudText.Brush = muted ? RedBrush : Brushes.White;
            HudText.SetText(muted ? "Off" : Math.Round(value * 100).ToString(CultureInfo.InvariantCulture));
            _hudActive = true;
            _hudTimer.Stop();
            _hudTimer.Interval = TimeSpan.FromMilliseconds(Math.Max(400, S.HudDurationMs));
            _hudTimer.Start();
            Update();
        }

        private void HomeMute_Click(object sender, RoutedEventArgs e) => _audio.Muted = !_audio.Muted;

        #endregion

        #region Battery

        private void ShowChargingAlert(bool charging)
        {
            int pct = _battery.Percent;
            PushAlert(new IslandAlert
            {
                Glyph = charging ? "" : null,
                GlyphBrush = GreenBrush,
                Title = charging ? "Charging" : "On Battery",
                Accessory = $"{pct}%",
                AccessoryBrush = charging ? GreenBrush : (pct <= S.LowBatteryThreshold ? RedBrush : Brushes.White),
                Battery = pct / 100.0,
                BatteryCharging = charging,
                DurationMs = 2600,
                Tag = "battery",
            });
        }

        private void UpdateHomeBattery()
        {
            if (_battery == null) return;
            HomeBatteryPanel.Visibility = _battery.HasBattery ? Visibility.Visible : Visibility.Collapsed;
            HomeBatteryText.Text = $"{_battery.Percent}%";
            HomeBattery.Level = _battery.Percent / 100.0;
            HomeBattery.Charging = _battery.Charging;
            HomeBattery.Saver = _battery.Saver;
        }

        #endregion

        #region Timer & stopwatch

        private void UpdateTimerUI()
        {
            if (_timer == null) return;
            var text = Controls.Fmt.Clock(_timer.Remaining);
            CtText.SetText(text);
            EtText.SetText(text);
            EtToggle.Content = _timer.State == TimerState.Running ? "" : "";
            if (_bubbleKey == "timer") BubbleRing.Progress = _timer.Progress;
        }

        private void OnTimerFinished()
        {
            UpdateTimerUI();
            if (S.TimerSound) StartAlarm();
            var total = _timer.Total;
            PushAlert(new IslandAlert
            {
                Large = true,
                Glyph = "",
                GlyphBrush = OrangeBrush,
                IconBackground = Tint(OrangeBrush, 0x40),
                Title = "Timer Done",
                Subtitle = (total.TotalMinutes >= 1 ? $"{(int)total.TotalMinutes} min" : $"{(int)total.TotalSeconds} sec") + " timer",
                ActionText = "Stop",
                Sticky = true,
                Urgent = true,
                OnDismiss = StopAlarm,
                Tag = "timer",
            });
        }

        private void StartAlarm()
        {
            try
            {
                var wav = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Media", "Alarm01.wav");
                if (File.Exists(wav))
                {
                    _alarm = new SoundPlayer(wav);
                    _alarm.PlayLooping();
                }
                else
                {
                    SystemSounds.Exclamation.Play();
                }
                var stopLater = new DispatcherTimer { Interval = TimeSpan.FromSeconds(45) };
                stopLater.Tick += (s, e) => { stopLater.Stop(); StopAlarm(); if (_currentAlert?.Tag == "timer") DismissAlert(); };
                stopLater.Start();
            }
            catch { }
        }

        private void StopAlarm()
        {
            try { _alarm?.Stop(); _alarm?.Dispose(); } catch { }
            _alarm = null;
        }

        private void TimerToggle_Click(object sender, RoutedEventArgs e) => _timer.Toggle();
        private void TimerCancel_Click(object sender, RoutedEventArgs e) => _timer.Cancel();
        private void TimerAdd_Click(object sender, RoutedEventArgs e) => _timer.AddMinute();

        private void TimerPreset_Click(object sender, RoutedEventArgs e)
        {
            if (!(sender is FrameworkElement fe) || !int.TryParse(fe.Tag as string, out int minutes)) return;
            if (!S.TimerEnabled) return;
            _timer.Start(TimeSpan.FromMinutes(minutes));
            _order.Remove("timer");
            _order.Insert(0, "timer");
            Expand("timer");
        }

        private void UpdateStopwatchUI()
        {
            if (_stopwatch == null) return;
            CsText.SetText(Controls.Fmt.Clock(_stopwatch.Elapsed));
            EsText.SetText(Controls.Fmt.Clock(_stopwatch.Elapsed, true));
            EsToggle.Content = _stopwatch.IsRunning ? "" : "";
            EsLap.Content = _stopwatch.IsRunning || _stopwatch.Elapsed == TimeSpan.Zero ? "" : "";
            EsLap.ToolTip = _stopwatch.IsRunning ? "Lap" : "Reset";
            EsLapText.Text = _stopwatch.Laps.Count > 0
                ? $"Lap {_stopwatch.Laps.Count}  {Controls.Fmt.Clock(_stopwatch.Laps[0], true)}"
                : "Stopwatch";
        }

        private void StopwatchToggle_Click(object sender, RoutedEventArgs e) => _stopwatch.StartOrPause();
        private void StopwatchLap_Click(object sender, RoutedEventArgs e) => _stopwatch.LapOrReset();

        private void HomeStopwatch_Click(object sender, RoutedEventArgs e)
        {
            if (!S.StopwatchEnabled) return;
            if (!_stopwatch.IsRunning) _stopwatch.StartOrPause();
            _order.Remove("stopwatch");
            _order.Insert(0, "stopwatch");
            Expand("stopwatch");
        }

        private void HomeSettings_Click(object sender, RoutedEventArgs e) => OpenSettingsApp();

        #endregion

        #region Shelf

        private Point _shelfDragStart;
        private ShelfItem _shelfDragItem;

        private void UpdateShelfUI()
        {
            if (_shelf == null) return;
            int n = _shelf.Items.Count;
            CshText.Text = n == 1 ? "1 file" : $"{n} files";
            ShelfCount.Text = n == 0 ? "" : n == 1 ? "1 item" : $"{n} items";
            ShelfEmpty.Visibility = n == 0 ? Visibility.Visible : Visibility.Collapsed;
            ShelfClear.Visibility = n == 0 ? Visibility.Collapsed : Visibility.Visible;
        }

        private void ShelfItem_MouseDown(object sender, MouseButtonEventArgs e)
        {
            _shelfDragStart = e.GetPosition(this);
            _shelfDragItem = (sender as FrameworkElement)?.DataContext as ShelfItem;
            if (e.ClickCount == 2 && _shelfDragItem != null)
            {
                try { Process.Start(new ProcessStartInfo(_shelfDragItem.Path) { UseShellExecute = true }); } catch { }
                _shelfDragItem = null;
                e.Handled = true;
            }
        }

        private void ShelfItem_MouseMove(object sender, MouseEventArgs e)
        {
            if (e.LeftButton != MouseButtonState.Pressed || _shelfDragItem == null) return;
            var p = e.GetPosition(this);
            if (Math.Abs(p.X - _shelfDragStart.X) < SystemParameters.MinimumHorizontalDragDistance &&
                Math.Abs(p.Y - _shelfDragStart.Y) < SystemParameters.MinimumVerticalDragDistance) return;

            var item = _shelfDragItem;
            _shelfDragItem = null;
            var data = new DataObject(DataFormats.FileDrop, new[] { item.Path });
            _dragOut = true;
            try
            {
                DragDrop.DoDragDrop((DependencyObject)sender, data, DragDropEffects.Copy | DragDropEffects.Move | DragDropEffects.Link);
            }
            catch (Exception ex)
            {
                AppPaths.Log("Drag out failed: " + ex.Message);
            }
            finally
            {
                _dragOut = false;
            }
        }

        private void ShelfRemove_Click(object sender, RoutedEventArgs e)
        {
            if ((sender as FrameworkElement)?.DataContext is ShelfItem item) _shelf.Remove(item);
            e.Handled = true;
        }

        private void ShelfClear_Click(object sender, RoutedEventArgs e) => _shelf.Clear();

        #endregion

        #region Connectivity & notifications

        private static bool LooksLikeAudioDevice(string name)
        {
            var n = name.ToLowerInvariant();
            return new[] { "airpods", "buds", "head", "ear", "wh-", "wf-", "jbl", "bose", "beats", "sony", "speaker", "audio", "soundcore", "nothing ear" }
                .Any(n.Contains);
        }

        private static bool LooksLikePhone(string name)
        {
            var n = name.ToLowerInvariant();
            return new[] { "iphone", "galaxy s", "galaxy a", "galaxy z", "pixel", "oneplus", "redmi", "xiaomi", "phone", "moto", "nothing phone", "vivo", "oppo", "realme" }
                .Any(n.Contains);
        }

        private void OnBluetooth(string name, bool connected)
        {
            if (!S.BluetoothEnabled) return;
            PushAlert(new IslandAlert
            {
                Glyph = LooksLikePhone(name) ? "" : LooksLikeAudioDevice(name) ? "" : "",
                GlyphBrush = _accent,
                Title = name,
                Accessory = connected ? "Connected" : "Disconnected",
                AccessoryBrush = connected ? GreenBrush : DimBrush,
                Tag = "bt:" + name,
            });
            if (connected && S.BluetoothBattery) _bluetooth.QueryBattery(name);
        }

        /// <summary>AirPods-style: the device's battery appears once it reports it.</summary>
        private void OnBluetoothBattery(string name, int percent)
        {
            if (!S.BluetoothEnabled || !S.BluetoothBattery) return;
            PushAlert(new IslandAlert
            {
                Glyph = LooksLikePhone(name) ? "" : LooksLikeAudioDevice(name) ? "" : "",
                GlyphBrush = _accent,
                Title = name,
                Accessory = percent + "%",
                AccessoryBrush = percent <= 20 ? RedBrush : GreenBrush,
                Battery = percent / 100.0,
                DurationMs = 3000,
                Tag = "bt:" + name,
            });
        }

        private void OnNetwork(bool online, string name, bool wifi)
        {
            if (!S.NetworkEnabled) return;
            PushAlert(new IslandAlert
            {
                Glyph = wifi || !online ? "" : "",
                GlyphBrush = online ? _accent : RedBrush,
                Title = online ? (string.IsNullOrWhiteSpace(name) ? "Network" : name) : "No Internet",
                Accessory = online ? "Connected" : "Offline",
                AccessoryBrush = online ? GreenBrush : RedBrush,
                Tag = "net",
            });
        }

        private void OnNotification(string app, string title, string body)
        {
            if (!S.NotificationsEnabled) return;
            PushAlert(new IslandAlert
            {
                Large = true,
                Glyph = "",
                GlyphBrush = Brushes.White,
                IconBackground = Tint(_accent, 0x70),
                Title = string.IsNullOrWhiteSpace(title) ? app : title,
                Subtitle = string.IsNullOrWhiteSpace(body) ? app : $"{app} · {body}",
                DurationMs = Math.Max(4000, S.AlertDurationMs),
            });
        }

        #endregion

        #region Privacy indicator

        private void UpdatePrivacyUI()
        {
            if (_privacy == null) return;
            bool test = _privacyTestUntil > DateTime.UtcNow;
            bool cam = test || (S.PrivacyIndicators && _privacy.CameraInUse);
            bool mic = S.PrivacyIndicators && _privacy.MicInUse;
            bool show = cam || mic;

            PrivacyDot.Fill = cam ? GreenBrush : OrangeBrush;
            PrivacyDot.ToolTip = cam
                ? $"Camera in use{(string.IsNullOrEmpty(_privacy.CameraApp) ? "" : " by " + _privacy.CameraApp)}"
                : mic ? $"Microphone in use{(string.IsNullOrEmpty(_privacy.MicApp) ? "" : " by " + _privacy.MicApp)}" : null;

            if (show)
            {
                PrivacyDot.Visibility = Visibility.Visible;
                PrivacyDot.BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(250)));
            }
            else if (PrivacyDot.Visibility == Visibility.Visible)
            {
                var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(250));
                fade.Completed += (s, e) =>
                {
                    if (!(_privacyTestUntil > DateTime.UtcNow || _privacy.CameraInUse || _privacy.MicInUse) || !S.PrivacyIndicators)
                        PrivacyDot.Visibility = Visibility.Collapsed;
                };
                PrivacyDot.BeginAnimation(OpacityProperty, fade);
            }
            StartLoop(); // re-place the dot
        }

        #endregion

        #region Idle, home and bubble content

        private bool _idleDual;

        /// <summary>
        /// When the taskbar auto-hides, its clock and battery disappear, so the idle pill takes over:
        /// time on the left, battery (or weather) on the right.
        /// </summary>
        private void CheckTaskbarAutoHide()
        {
            bool dual = S.AdaptToHiddenTaskbar && Native.IsTaskbarAutoHide();
            if (dual == _idleDual) return;
            _idleDual = dual;
            BuildViews();
            UpdateIdleUI();
            _currentKey = null;
            Update();
        }

        private void UpdateIdleUI()
        {
            if (_battery == null) return;
            IdleDual.Visibility = _idleDual ? Visibility.Visible : Visibility.Collapsed;
            if (_idleDual)
            {
                IdleText.Visibility = Visibility.Collapsed;
                IdleBattery.Visibility = Visibility.Collapsed;
                IdleDualTime.Text = DateTime.Now.ToString(S.Use24HourClock ? "HH:mm" : "h:mm", CultureInfo.CurrentCulture);
                bool weather = S.HiddenTaskbarIdle == "Weather" && _weather != null && _weather.HasData;
                if (weather || !_battery.HasBattery)
                {
                    IdleDualBattery.Visibility = Visibility.Collapsed;
                    IdleDualText.Text = _weather != null && _weather.HasData
                        ? _weather.Describe().symbol + " " + Math.Round(_weather.Temperature).ToString(CultureInfo.InvariantCulture) + "°"
                        : "";
                }
                else
                {
                    IdleDualBattery.Visibility = Visibility.Visible;
                    IdleDualText.Text = _battery.Percent + "%";
                    IdleDualBattery.Level = _battery.Percent / 100.0;
                    IdleDualBattery.Charging = _battery.Charging;
                    IdleDualBattery.Saver = _battery.Saver;
                    IdleDualBattery.LowThreshold = S.LowBatteryThreshold;
                }
                return;
            }
            switch (S.IdleContent)
            {
                case "Clock":
                    IdleText.Visibility = Visibility.Visible;
                    IdleBattery.Visibility = Visibility.Collapsed;
                    IdleText.Text = DateTime.Now.ToString(S.Use24HourClock ? "HH:mm" : "h:mm", CultureInfo.CurrentCulture);
                    break;
                case "Weather":
                    IdleBattery.Visibility = Visibility.Collapsed;
                    IdleText.Visibility = _weather != null && _weather.HasData ? Visibility.Visible : Visibility.Collapsed;
                    if (_weather != null && _weather.HasData)
                        IdleText.Text = _weather.Describe().symbol + " " + Math.Round(_weather.Temperature).ToString(CultureInfo.InvariantCulture) + "°";
                    break;
                case "Battery":
                    IdleText.Visibility = Visibility.Collapsed;
                    IdleBattery.Visibility = _battery.HasBattery ? Visibility.Visible : Visibility.Collapsed;
                    IdleBatteryText.Text = $"{_battery.Percent}%";
                    IdleBatteryGlyph.Level = _battery.Percent / 100.0;
                    IdleBatteryGlyph.Charging = _battery.Charging;
                    IdleBatteryGlyph.Saver = _battery.Saver;
                    break;
                default:
                    IdleText.Visibility = Visibility.Collapsed;
                    IdleBattery.Visibility = Visibility.Collapsed;
                    break;
            }
        }

        private void UpdateHomeClock()
        {
            HomeClock.Text = DateTime.Now.ToString(S.Use24HourClock ? "HH:mm" : "h:mm", CultureInfo.CurrentCulture);
            HomeDate.Text = DateTime.Now.ToString("dddd, d MMMM", CultureInfo.CurrentCulture);
        }

        private void UpdateHomeUI()
        {
            if (_audio == null) return;
            UpdateHomeClock();
            UpdateHomeBattery();
            UpdateQuickRow();
            UpdateWeatherUI();
            ChipFocus.Visibility = S.FocusEnabled ? Visibility.Visible : Visibility.Collapsed;
            ChipMirror.Visibility = S.CameraMirror ? Visibility.Visible : Visibility.Collapsed;
            ChipCaptions.Visibility = S.CaptionsEnabled ? Visibility.Visible : Visibility.Collapsed;
            ChipCaptions.Background = _captions != null && _captions.Running ? Tint(Brushes.White, 0x66) : Tint(Brushes.White, 0x22);
            float vol = _audio.Volume;
            bool muted = _audio.Muted;
            if (!HomeVolume.IsDragging) HomeVolume.Value = muted ? 0 : vol;
            HomeMute.Content = VolumeGlyph(vol, muted);
            HomeBrightnessRow.Visibility = _brightness.IsSupported ? Visibility.Visible : Visibility.Collapsed;
            if (_brightness.IsSupported && _brightness.Brightness >= 0 && !HomeBrightness.IsDragging)
                HomeBrightness.Value = _brightness.Brightness / 100.0;
        }

        private void UpdateBubbleUI()
        {
            BubbleArt.Visibility = Visibility.Collapsed;
            BubbleRing.Visibility = Visibility.Collapsed;
            BubbleGlyph.Visibility = Visibility.Visible;
            BubbleGlyph.FontSize = 13;
            switch (_bubbleKey)
            {
                case "media":
                    if (_media.Art != null)
                    {
                        BubbleArt.Background = new ImageBrush(_media.Art) { Stretch = Stretch.UniformToFill };
                        BubbleArt.Visibility = Visibility.Visible;
                        BubbleGlyph.Visibility = Visibility.Collapsed;
                    }
                    else
                    {
                        BubbleGlyph.Text = "";
                        BubbleGlyph.Foreground = Brushes.White;
                    }
                    break;
                case "timer":
                    BubbleRing.Visibility = Visibility.Visible;
                    BubbleRing.Brush = OrangeBrush;
                    BubbleRing.Progress = _timer.Progress;
                    BubbleGlyph.Text = "";
                    BubbleGlyph.FontSize = 10;
                    BubbleGlyph.Foreground = OrangeBrush;
                    break;
                case "stopwatch":
                    BubbleGlyph.Text = "";
                    BubbleGlyph.Foreground = OrangeBrush;
                    break;
                case "shelf":
                    BubbleGlyph.Text = "\uE8B7";
                    BubbleGlyph.Foreground = _accent;
                    break;
                case "call":
                    BubbleGlyph.Text = "\uE717";
                    BubbleGlyph.Foreground = GreenBrush;
                    break;
                case "capture":
                    BubbleGlyph.Text = "\uE7C8";
                    BubbleGlyph.Foreground = RedBrush;
                    break;
            }
        }

        #endregion

        #region Alerts

        private void PushAlert(IslandAlert alert)
        {
            if (!S.IslandEnabled) return;
            if (alert.DurationMs <= 0) alert.DurationMs = S.AlertDurationMs;

            // Same-tag alerts replace each other (e.g. rapid track changes, plug/unplug).
            if (alert.Tag != null)
            {
                _alertQueue.RemoveAll(a => a.Tag == alert.Tag);
                if (_currentAlert != null && _currentAlert.Tag == alert.Tag)
                {
                    _currentAlert = alert;
                    RenderAlert(alert);
                    RestartAlertTimer(alert);
                    Nudge();
                    _currentKey = null;
                    Update();
                    return;
                }
            }

            if (alert.Urgent)
            {
                _expanded = false;
                if (_currentAlert != null) DismissAlert(false);
                _alertQueue.Insert(0, alert);
            }
            else
            {
                _alertQueue.Add(alert);
                while (_alertQueue.Count > 5) _alertQueue.RemoveAt(0);
            }
            Update();
        }

        private void PumpAlerts()
        {
            if (_currentAlert != null || _expanded || _dropActive || _alertQueue.Count == 0) return;
            _currentAlert = _alertQueue[0];
            _alertQueue.RemoveAt(0);
            _hudActive = false;
            RenderAlert(_currentAlert);
            RestartAlertTimer(_currentAlert);
            Nudge();
        }

        /// <summary>Small elastic kick so a new alert "lands" on the island.</summary>
        private void Nudge()
        {
            _w.Velocity += 140;
            _h.Velocity += 50;
            _w.AtRest = false;
            _h.AtRest = false;
            StartLoop();
        }

        private void RestartAlertTimer(IslandAlert alert)
        {
            _alertTimer.Stop();
            if (alert.Sticky) return;
            _alertTimer.Interval = TimeSpan.FromMilliseconds(Math.Max(800, alert.DurationMs));
            _alertTimer.Start();
        }

        private void DismissAlert(bool update = true)
        {
            _alertTimer.Stop();
            var a = _currentAlert;
            _currentAlert = null;
            a?.OnDismiss?.Invoke();
            if (update) Update();
        }

        private void AlAction_Click(object sender, RoutedEventArgs e)
        {
            var a = _currentAlert;
            a?.Action?.Invoke();
            DismissAlert();
            e.Handled = true;
        }

        private void RenderAlert(IslandAlert a)
        {
            if (a.View == "alert.unlock")
            {
                PlayUnlockAnimation();
                return;
            }
            if (a.Large)
            {
                AlTitle.Text = a.Title ?? "";
                AlSubtitle.Text = a.Subtitle ?? "";
                AlSubtitle.Visibility = string.IsNullOrEmpty(a.Subtitle) ? Visibility.Collapsed : Visibility.Visible;
                AlIconBg.Fill = a.IconBackground ?? Tint(Brushes.White, 0x2A);

                AlImage.Visibility = a.Image != null ? Visibility.Visible : Visibility.Collapsed;
                if (a.Image != null) AlImage.Background = new ImageBrush(a.Image) { Stretch = Stretch.UniformToFill };
                AlIconBg.Visibility = a.Image != null ? Visibility.Collapsed : Visibility.Visible;

                AlBattery.Visibility = a.Battery.HasValue && a.Image == null ? Visibility.Visible : Visibility.Collapsed;
                if (a.Battery.HasValue) { AlBattery.Level = a.Battery.Value; AlBattery.Charging = a.BatteryCharging; AlBattery.Saver = a.BatterySaver; }

                bool glyph = a.Image == null && !a.Battery.HasValue && !string.IsNullOrEmpty(a.Glyph);
                AlGlyph.Visibility = glyph ? Visibility.Visible : Visibility.Collapsed;
                AlGlyph.Text = a.Glyph ?? "";
                AlGlyph.Foreground = a.GlyphBrush ?? Brushes.White;

                AlAction.Visibility = string.IsNullOrEmpty(a.ActionText) ? Visibility.Collapsed : Visibility.Visible;
                AlAction.Content = a.ActionText;
            }
            else
            {
                AcTitle.Text = a.Title ?? "";
                AcGlyph.Visibility = string.IsNullOrEmpty(a.Glyph) || a.Image != null ? Visibility.Collapsed : Visibility.Visible;
                AcGlyph.Text = a.Glyph ?? "";
                AcGlyph.Foreground = a.GlyphBrush ?? Brushes.White;
                AcImage.Visibility = a.Image != null ? Visibility.Visible : Visibility.Collapsed;
                if (a.Image != null) AcImage.Background = new ImageBrush(a.Image) { Stretch = Stretch.UniformToFill };
                AcAccessory.Text = a.Accessory ?? "";
                AcAccessory.Foreground = a.AccessoryBrush ?? Brushes.White;
                AcBattery.Visibility = a.Battery.HasValue ? Visibility.Visible : Visibility.Collapsed;
                if (a.Battery.HasValue) { AcBattery.Level = a.Battery.Value; AcBattery.Charging = a.BatteryCharging; AcBattery.Saver = a.BatterySaver; }
            }
        }

        #endregion

        #region Music colour dance

        private readonly double[] _bandBuffer = new double[SpectrumService.BandCount];
        private ScaleTransform _glowScale;
        private RotateTransform _glowRotate;
        private RotateTransform _rimRotate;
        private BlurEffect _glowBlur;
        private double _glowLevel, _glowKick, _glowAngle;
        private int _lastBeat;
        private bool _glowOn;

        private void InitGlow()
        {
            _glowScale = new ScaleTransform(1, 1);
            IslandGlow.RenderTransform = _glowScale;
            _glowBlur = (BlurEffect)IslandGlow.Effect;
            _glowRotate = new RotateTransform(0, 0.5, 0.5);
            _rimRotate = new RotateTransform(0, 0.5, 0.5);
        }

        /// <summary>Builds the rotating gradient from the album's palette (or the accent colour).</summary>
        private void UpdateGlowPalette()
        {
            if (_glowRotate == null) return;
            Color[] pal = _media?.ArtPalette;
            if (pal == null || pal.Length == 0)
            {
                var a = _accent is SolidColorBrush sb ? sb.Color : Color.FromRgb(0x0A, 0x84, 0xFF);
                pal = new[] { a, Color.FromRgb(0xBF, 0x5A, 0xF2), Color.FromRgb(0xFF, 0x37, 0x5F) };
            }
            IslandGlow.Fill = MakeGradient(pal, _glowRotate);
            IslandRim.Stroke = MakeGradient(pal, _rimRotate);
        }

        private static Brush MakeGradient(Color[] pal, RotateTransform rotate)
        {
            var b = new LinearGradientBrush { StartPoint = new Point(0, 0.5), EndPoint = new Point(1, 0.5), RelativeTransform = rotate };
            b.GradientStops.Add(new GradientStop(pal[0], 0));
            b.GradientStops.Add(new GradientStop(pal[1 % pal.Length], 0.34));
            b.GradientStops.Add(new GradientStop(pal[2 % pal.Length], 0.67));
            b.GradientStops.Add(new GradientStop(pal[0], 1));
            return b;
        }

        private void ShowGlow()
        {
            if (_glowOn) return;
            _glowOn = true;
            IslandGlow.BeginAnimation(OpacityProperty, null);
            IslandRim.BeginAnimation(OpacityProperty, null);
            IslandGlow.Data = IslandShape.Data;
            IslandRim.Data = IslandShape.Data;
            _glowScale.CenterX = Island.Width / 2;
            _glowScale.CenterY = Island.Height / 2;
            IslandGlow.Visibility = Visibility.Visible;
            IslandRim.Visibility = Visibility.Visible;
        }

        private void HideGlow()
        {
            if (!_glowOn) return;
            _glowOn = false;
            _glowLevel = _glowKick = 0;
            var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(380));
            fade.Completed += (s, e) =>
            {
                if (_glowOn) return;
                IslandGlow.Visibility = Visibility.Collapsed;
                IslandRim.Visibility = Visibility.Collapsed;
            };
            IslandGlow.BeginAnimation(OpacityProperty, fade);
            IslandRim.BeginAnimation(OpacityProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(300)));
        }

        /// <summary>
        /// The island "dances": glow brightness and spread follow loudness, the colours rotate faster on
        /// energetic parts, every beat gives a kick (and a tiny bounce of the island), highs light the rim.
        /// </summary>
        private void UpdateGlow(double dt, bool playing)
        {
            bool media = _currentKey == "compact.media" || _currentKey == "expanded.media";
            if (!S.MusicGlow || !playing || !media || _isHidden)
            {
                HideGlow();
                return;
            }
            ShowGlow();

            double energy;
            double highs = 0;
            if (_spectrum.HasSignal)
            {
                energy = _spectrum.Energy;
                highs = (_bandBuffer[2] + _bandBuffer[3] + _bandBuffer[4]) / 3;
                int beat = _spectrum.BeatCounter;
                if (beat != _lastBeat)
                {
                    _lastBeat = beat;
                    _glowKick = 1;
                    if (S.BeatBounce && _currentKey == "compact.media" && !_hovering)
                    {
                        _w.Velocity += 55;
                        _h.Velocity += 26;
                        _w.AtRest = _h.AtRest = false;
                        StartLoop();
                    }
                }
            }
            else
            {
                energy = Math.Max(0, _audio.Peak);
                highs = energy * 0.6;
            }

            _glowLevel += (energy - _glowLevel) * Math.Min(1, (energy > _glowLevel ? 16 : 4) * dt);
            _glowKick = Math.Max(0, _glowKick - dt * 3.2);
            _glowAngle = (_glowAngle + dt * (24 + 190 * _glowLevel + 120 * _glowKick)) % 360;
            _glowRotate.Angle = _glowAngle;
            _rimRotate.Angle = -_glowAngle * 1.3;

            double k = Math.Max(0.1, S.GlowIntensity);
            IslandGlow.Opacity = Math.Min(1, (0.16 + 0.7 * _glowLevel + 0.35 * _glowKick) * k);
            _glowBlur.Radius = 10 + 18 * _glowLevel + 10 * _glowKick;
            double spread = 3 + 9 * _glowLevel + 8 * _glowKick;
            double w = Math.Max(1, Island.Width), h = Math.Max(1, Island.Height);
            _glowScale.ScaleX = 1 + 2 * spread / w;
            _glowScale.ScaleY = 1 + 2 * spread / h;
            IslandRim.Opacity = Math.Min(1, (0.12 + 0.75 * highs + 0.25 * _glowKick) * k);
        }

        #endregion

        #region Clipboard, downloads, stats, weather, quick actions

        private void OnClipboardUpdate()
        {
            if (S.ClipboardEnabled) _clipboard.OnClipboardUpdate();
        }

        private void OnCopied(ClipItem item)
        {
            if (!S.ClipboardAlert) return;
            PushAlert(new IslandAlert
            {
                Glyph = item.Glyph,
                Image = item.Kind == "image" ? item.Image : null,
                Title = "Copied",
                Accessory = item.Preview.Length > 28 ? item.Preview.Substring(0, 28) + "…" : item.Preview,
                AccessoryBrush = DimBrush,
                DurationMs = 1500,
                Tag = "clip",
            });
        }

        private void ClipItem_Click(object sender, MouseButtonEventArgs e)
        {
            if ((sender as FrameworkElement)?.DataContext is ClipItem item)
            {
                _clipboard.CopyBack(item);
                Nudge();
            }
            e.Handled = true;
        }

        private void ClipClear_Click(object sender, RoutedEventArgs e)
        {
            _clipboard.Clear();
            _pageIndex = 0;
            Update();
        }

        private void OnDownloadCompleted(string path)
        {
            if (!S.DownloadsEnabled) return;
            var name = Path.GetFileName(path);
            PushAlert(new IslandAlert
            {
                Large = true,
                Image = IconHelper.ForPath(path),
                Glyph = "",
                IconBackground = Tint(GreenBrush, 0x38),
                GlyphBrush = GreenBrush,
                Title = "Download complete",
                Subtitle = name,
                ActionText = "Open",
                Action = () =>
                {
                    try { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }); } catch { }
                },
                DurationMs = 5000,
            });
        }

        private void UpdateStatsUI()
        {
            StatCpuRing.Brush = _stats.Cpu > 0.85 ? RedBrush : GreenBrush;
            StatCpuRing.Progress = _stats.Cpu;
            StatCpu.Text = Math.Round(_stats.Cpu * 100).ToString(CultureInfo.InvariantCulture) + "%";
            StatRamRing.Brush = _stats.Memory > 0.85 ? RedBrush : OrangeBrush;
            StatRamRing.Progress = _stats.Memory;
            StatRam.Text = Math.Round(_stats.Memory * 100).ToString(CultureInfo.InvariantCulture) + "%";
            StatRamSub.Text = _stats.MemoryTotalGb > 0
                ? _stats.MemoryUsedGb.ToString("0.0", CultureInfo.InvariantCulture) + " / " + Math.Round(_stats.MemoryTotalGb).ToString(CultureInfo.InvariantCulture) + " GB"
                : "Memory";
            StatBatRing.Brush = _battery.Charging ? GreenBrush : _battery.Saver ? YellowBrush : _battery.Percent <= S.LowBatteryThreshold ? RedBrush : Brushes.White;
            StatBatRing.Progress = _battery.HasBattery ? _battery.Percent / 100.0 : 1;
            StatBat.Text = _battery.HasBattery ? _battery.Percent + "%" : "AC";
            StatDown.Text = SystemStatsService.Rate(_stats.DownBytesPerSec);
            StatUp.Text = SystemStatsService.Rate(_stats.UpBytesPerSec);
        }

        private void UpdateWeatherUI()
        {
            if (_weather == null) return;
            bool show = S.WeatherEnabled && _weather.HasData;
            HomeWeather.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            HomeWeatherSub.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            if (!show) return;
            var d = _weather.Describe();
            HomeWeatherIcon.Text = d.symbol;
            HomeWeatherText.Text = Math.Round(_weather.Temperature).ToString(CultureInfo.InvariantCulture) + "°" + _weather.Unit;
            HomeWeatherSub.Text = string.Format(CultureInfo.InvariantCulture, "{0} · H {1:0}° L {2:0}°", d.text, _weather.High, _weather.Low);
            HomeWeather.ToolTip = _weather.Place;
        }

        private void Quick_Click(object sender, RoutedEventArgs e)
        {
            switch ((sender as FrameworkElement)?.Tag as string)
            {
                case "snip":
                    Collapse();
                    // let the island fold away so it is not in the screenshot
                    var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(350) };
                    t.Tick += (s, a) => { t.Stop(); QuickActions.Screenshot(); };
                    t.Start();
                    break;
                case "dark":
                    bool dark = QuickActions.ToggleDarkMode();
                    QuickDark.Content = dark ? "" : "";
                    PushAlert(new IslandAlert { Glyph = dark ? "" : "", Title = dark ? "Dark Mode" : "Light Mode", Accessory = "On", AccessoryBrush = GreenBrush, DurationMs = 1400, Tag = "theme" });
                    break;
                case "mic":
                    if (_audio.CaptureAvailable) _audio.CaptureMuted = !_audio.CaptureMuted;
                    UpdateQuickRow();
                    break;
                case "lock":
                    Collapse();
                    QuickActions.Lock();
                    break;
                case "display":
                    Collapse();
                    QuickActions.DisplayOff(_hwnd);
                    break;
                case "calc":
                    try { Process.Start(new ProcessStartInfo("calc.exe") { UseShellExecute = true }); } catch { }
                    Collapse();
                    break;
            }
        }

        private void UpdateQuickRow()
        {
            if (_audio == null) return;
            QuickDark.Content = QuickActions.IsDarkMode() ? "" : "";
            bool muted = _audio.CaptureMuted;
            QuickMic.Content = muted ? "" : "";
            QuickMic.Background = muted ? Tint(RedBrush, 0xCC) : Tint(Brushes.White, 0x2A);
        }

        #endregion

        #region Focus, calendar, mixer, captions, mirror, pinned apps, gestures

        private bool _meetingActive;
        private CalendarEvent _nextMeeting;
        private readonly HashSet<string> _meetingStartAnnounced = new HashSet<string>();
        private CalendarEvent _testMeeting;

        private static readonly Brush IndigoBrush = Frozen(Color.FromRgb(0x7D, 0x7A, 0xFF));

        private void HomeFocus_Click(object sender, RoutedEventArgs e)
        {
            if (!S.FocusEnabled) return;
            ApplyFocusSettings();
            if (!_focus.IsActive) _focus.StartFocus();
            _order.Remove("focus");
            _order.Insert(0, "focus");
            Expand("focus");
        }

        private void ApplyFocusSettings()
        {
            _focus.FocusMinutes = S.FocusMinutes;
            _focus.BreakMinutes = S.BreakMinutes;
            _focus.LongBreakMinutes = S.LongBreakMinutes;
        }

        private void FocusPause_Click(object sender, RoutedEventArgs e) => _focus.TogglePause();
        private void FocusSkip_Click(object sender, RoutedEventArgs e) => _focus.Advance(false);
        private void FocusStop_Click(object sender, RoutedEventArgs e) { _focus.Stop(); Collapse(); }

        private void UpdateFocusUI()
        {
            if (_focus == null) return;
            var text = Controls.Fmt.Clock(_focus.Remaining);
            bool brk = _focus.Phase == FocusPhase.ShortBreak || _focus.Phase == FocusPhase.LongBreak;
            var brush = brk ? GreenBrush : IndigoBrush;
            CfText.Brush = brush;
            CfText.SetText(text);
            CfLabel.Text = _focus.Paused ? "Paused" : FocusService.Label(_focus.Phase);
            CfLabel.Foreground = brush;
            CfRing.Brush = brush;
            CfRing.Progress = _focus.Progress;
            EfRing.Brush = brush;
            EfRing.Progress = _focus.Progress;
            EfLabel.Text = (_focus.Paused ? "Paused · " : "") + FocusService.Label(_focus.Phase);
            EfLabel.Foreground = brush;
            EfText.SetText(text);
            EfPause.Content = _focus.Paused ? "" : "";

            int done = _focus.CompletedRounds % 4;
            if (EfRounds.Children.Count != 4)
            {
                EfRounds.Children.Clear();
                for (int i = 0; i < 4; i++)
                    EfRounds.Children.Add(new System.Windows.Shapes.Ellipse { Width = 6, Height = 6, Margin = new Thickness(0, 0, 5, 0) });
            }
            for (int i = 0; i < 4; i++)
                ((System.Windows.Shapes.Ellipse)EfRounds.Children[i]).Fill = i < done ? IndigoBrush : Tint(Brushes.White, 0x40);
        }

        private void OnFocusPhaseEnded(FocusPhase ended, FocusPhase next)
        {
            if (S.TimerSound) SystemSounds.Asterisk.Play();
            bool toBreak = next != FocusPhase.Focus;
            PushAlert(new IslandAlert
            {
                Large = true,
                Glyph = toBreak ? "\uE706" : "\uE708",
                GlyphBrush = toBreak ? GreenBrush : IndigoBrush,
                IconBackground = Tint(toBreak ? GreenBrush : IndigoBrush, 0x38),
                Title = toBreak ? "Time for a break" : "Back to focus",
                Subtitle = toBreak ? $"{(next == FocusPhase.LongBreak ? S.LongBreakMinutes : S.BreakMinutes)} min {(next == FocusPhase.LongBreak ? "long break" : "break")} · round {_focus.CompletedRounds} done"
                                   : $"{S.FocusMinutes} min focus",
                DurationMs = 5000,
                Urgent = true,
                Tag = "focus",
            });
        }

        private void EvaluateMeeting()
        {
            if (_calendar == null) return;
            var now = DateTime.Now;
            var lead = TimeSpan.FromMinutes(Math.Max(1, S.MeetingLeadMinutes));
            var candidates = _calendar.Upcoming(now, lead).ToList();
            if (_testMeeting != null && _testMeeting.End > now) candidates.Insert(0, _testMeeting);
            // ongoing meetings stay for their first 5 minutes, upcoming ones from the lead time
            var next = candidates.FirstOrDefault(e => e.Start > now || now - e.Start < TimeSpan.FromMinutes(5));
            bool active = next != null;
            _nextMeeting = next;

            if (next != null && next.Start <= now && _meetingStartAnnounced.Add(next.Title + next.Start.Ticks))
            {
                var ev = next;
                PushAlert(new IslandAlert
                {
                    Large = true,
                    Glyph = "",
                    GlyphBrush = RedBrush,
                    IconBackground = Tint(RedBrush, 0x38),
                    Title = ev.Title,
                    Subtitle = "Starting now" + (string.IsNullOrWhiteSpace(ev.Location) ? "" : " · " + ev.Location),
                    ActionText = ev.JoinUrl != null ? "Join" : null,
                    Action = () => OpenUrl(ev.JoinUrl),
                    DurationMs = 8000,
                    Urgent = true,
                    Tag = "meeting",
                });
            }

            if (active != _meetingActive)
            {
                _meetingActive = active;
                Update();
            }
            if (active) UpdateMeetingUI();
        }

        private void UpdateMeetingUI()
        {
            var ev = _nextMeeting;
            if (ev == null) return;
            CmtTitle.Set(ev.Title, null);
            var until = ev.Start - DateTime.Now;
            CmtWhen.Text = until.TotalSeconds <= 0 ? "Now" : until.TotalMinutes < 1 ? "<1m" : $"in {(int)Math.Ceiling(until.TotalMinutes)}m";
        }

        private void UpdateAgendaUI()
        {
            if (_calendar == null) return;
            var items = _calendar.Upcoming(DateTime.Now, TimeSpan.FromHours(12)).Take(3).ToList();
            if (_testMeeting != null && _testMeeting.End > DateTime.Now) items.Insert(0, _testMeeting);
            AgendaList.ItemsSource = items.Take(3).ToList();
            AgendaEmpty.Visibility = items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        private void Join_Click(object sender, RoutedEventArgs e)
        {
            OpenUrl((sender as FrameworkElement)?.Tag as string);
            Collapse();
        }

        private static void OpenUrl(string url)
        {
            if (string.IsNullOrWhiteSpace(url)) return;
            try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); } catch { }
        }

        private void RefreshMixer()
        {
            _mixer.Refresh();
            MixerEmpty.Visibility = _mixer.Apps.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        private void MixerSlider_Loaded(object sender, RoutedEventArgs e)
        {
            if (!(sender is Controls.BarSlider bar) || bar.Tag != null) return;
            bar.Tag = true; // hook once
            bar.UserChanged += v => { if (bar.DataContext is MixerApp app) _mixer.SetLevel(app, v); };
        }

        private void HomeCaptions_Click(object sender, RoutedEventArgs e)
        {
            if (!S.CaptionsEnabled) return;
            if (_captions.Running) _captions.Stop();
            else
            {
                CaptionText.Text = "Listening…";
                _captions.Start();
            }
            Collapse();
        }

        private async void HomeMirror_Click(object sender, RoutedEventArgs e)
        {
            if (!S.CameraMirror) return;
            CameraHint.Visibility = Visibility.Visible;
            CameraHint.Text = "Starting camera…";
            CameraView.Background = Frozen(Color.FromRgb(0x1C, 0x1C, 0x1E));
            var start = _camera.StartAsync();
            Expand("camera");
            await start;
        }

        private async System.Threading.Tasks.Task StopMirrorAsync()
        {
            await _camera.StopAsync();
            CameraView.Background = Frozen(Color.FromRgb(0x1C, 0x1C, 0x1E));
        }

        /// <summary>Pinned app shortcuts on the Home page.</summary>
        private void BuildPinnedApps()
        {
            PinnedRow.Children.Clear();
            var paths = (S.PinnedApps ?? "").Split(new[] { '|' }, StringSplitOptions.RemoveEmptyEntries).Take(8).ToList();
            foreach (var path in paths)
            {
                var icon = IconHelper.ForPath(path);
                var b = new Button
                {
                    Style = (Style)FindResource("IconButton"),
                    Width = 38,
                    Height = 38,
                    Margin = new Thickness(0, 0, 6, 0),
                    ToolTip = System.IO.Path.GetFileNameWithoutExtension(path),
                    Tag = path,
                    Content = icon != null ? (object)new Image { Source = icon, Width = 26, Height = 26 } : System.IO.Path.GetFileNameWithoutExtension(path).Substring(0, 1),
                };
                b.Click += (s, e) =>
                {
                    try { Process.Start(new ProcessStartInfo((string)((FrameworkElement)s).Tag) { UseShellExecute = true }); }
                    catch (Exception ex) { AppPaths.Log("Launch failed: " + ex.Message); }
                    Collapse();
                };
                PinnedRow.Children.Add(b);
            }
            _pinnedCount = paths.Count;
            PinnedRow.Visibility = paths.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        private int _swipeAccum;
        private DateTime _swipeLast;
        private DateTime _swipeCooldown;

        /// <summary>Horizontal wheel / two-finger swipe over the island.</summary>
        private void OnHorizontalWheel(int delta)
        {
            if (!S.SwipeGestures) return;
            var now = DateTime.UtcNow;
            if ((now - _swipeLast).TotalMilliseconds > 350) _swipeAccum = 0;
            _swipeLast = now;
            if (now < _swipeCooldown) return;
            _swipeAccum += delta;
            if (Math.Abs(_swipeAccum) < 240) return;
            int dir = _swipeAccum > 0 ? 1 : -1;
            _swipeAccum = 0;
            _swipeCooldown = now.AddMilliseconds(450);

            if (_expanded && _pages.Count > 1)
            {
                _pageIndex = (_pageIndex + dir + _pages.Count) % _pages.Count;
                Update();
                return;
            }
            if (MediaActive)
            {
                if (dir > 0) _media.Next(); else _media.Previous();
                // the island follows your fingers a little, then springs back
                _shift.Velocity += dir * 420;
                _shift.AtRest = false;
                StartLoop();
                PushAlert(new IslandAlert
                {
                    Glyph = dir > 0 ? "" : "",
                    Title = dir > 0 ? "Next Track" : "Previous Track",
                    Accessory = "",
                    DurationMs = 900,
                    Tag = "swipe",
                });
            }
        }

        #endregion

        #region Calls, screen recording, unlock, Battery Saver, Caps Lock

        private static readonly string[] CallApps =
        {
            "teams", "zoom", "discord", "whatsapp", "skype", "slack", "webex", "telegram", "signal",
            "facetime", "meet", "chrome", "msedge", "firefox", "brave", "opera", "phone", "yourphone", "googlemeet",
        };

        private bool _callActive;
        private DateTime _callStartUtc;
        private string _callApp;
        private DateTime _callTestUntil = DateTime.MinValue;
        private bool _captureActive;
        private DateTime _captureSinceUtc = DateTime.MinValue;
        private DateTime _captureStartUtc;
        private DateTime _captureTestUntil = DateTime.MinValue;

        private static string PrettyCallApp(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return "Call";
            var n = raw.ToLowerInvariant();
            if (n.Contains("teams")) return "Microsoft Teams";
            if (n.Contains("zoom")) return "Zoom";
            if (n.Contains("discord")) return "Discord";
            if (n.Contains("whatsapp")) return "WhatsApp";
            if (n.Contains("skype")) return "Skype";
            if (n.Contains("slack")) return "Slack";
            if (n.Contains("chrome") || n.Contains("msedge") || n.Contains("firefox") || n.Contains("brave") || n.Contains("opera"))
                return "Browser call";
            return raw;
        }

        /// <summary>Starts or ends the call / screen-recording activities from the privacy state.</summary>
        private void EvaluateCallAndCapture()
        {
            if (_privacy == null) return;
            bool test = DateTime.UtcNow < _callTestUntil;
            string micApp = _privacy.MicApp ?? "";
            bool isCall = test || (S.CallsEnabled && _privacy.MicInUse &&
                          (S.CallAnyMicApp || CallApps.Any(k => micApp.ToLowerInvariant().Contains(k))));
            if (isCall != _callActive)
            {
                _callActive = isCall;
                if (isCall)
                {
                    _callStartUtc = DateTime.UtcNow;
                    _callApp = test ? "FaceTime" : PrettyCallApp(micApp);
                    _order.Remove("call");
                    if (_expanded) _expanded = false;
                }
                UpdateCallUI();
                Update();
            }

            // Ignore one-frame captures (screenshots); a recording must last a moment.
            bool rawCapture = DateTime.UtcNow < _captureTestUntil || (S.ScreenCaptureIndicator && _privacy.ScreenCaptureInUse);
            if (rawCapture && _captureSinceUtc == DateTime.MinValue) _captureSinceUtc = DateTime.UtcNow;
            if (!rawCapture) _captureSinceUtc = DateTime.MinValue;
            bool capture = rawCapture && (DateTime.UtcNow - _captureSinceUtc).TotalSeconds >= 1.2;
            if (capture != _captureActive)
            {
                _captureActive = capture;
                if (capture) _captureStartUtc = _captureSinceUtc;
                UpdateCaptureUI();
                Update();
            }
        }

        private void UpdateCallUI()
        {
            var t = Controls.Fmt.Clock(DateTime.UtcNow - _callStartUtc);
            CcText.SetText(t);
            EcText.SetText(t);
            EcApp.Text = _callApp ?? "Call";
            EcInitial.Text = string.IsNullOrEmpty(_callApp) ? "?" : _callApp.Substring(0, 1).ToUpperInvariant();
            CcViz.Brush = GreenBrush;
            EcViz.Brush = GreenBrush;
            bool muted = _audio != null && _audio.CaptureMuted;
            EcMute.Content = muted ? "" : "";
            EcMute.Background = muted ? Brushes.White : Tint(Brushes.White, 0x2A);
            EcMute.Foreground = muted ? Brushes.Black : Brushes.White;
        }

        private void CallMute_Click(object sender, RoutedEventArgs e)
        {
            if (_audio.CaptureAvailable) _audio.CaptureMuted = !_audio.CaptureMuted;
            UpdateCallUI();
        }

        private void UpdateCaptureUI()
        {
            CapText.SetText(Controls.Fmt.Clock(DateTime.UtcNow - _captureStartUtc));
            var app = DateTime.UtcNow < _captureTestUntil ? "Screen" : _privacy?.ScreenCaptureApp;
            CapApp.Text = string.IsNullOrWhiteSpace(app) ? "Recording" : app;
            if (CapDot.Tag == null)
            {
                // the slow "breathing" record dot from iOS
                CapDot.Tag = true;
                CapDot.BeginAnimation(OpacityProperty, new DoubleAnimation(1, 0.35, TimeSpan.FromMilliseconds(900))
                {
                    AutoReverse = true,
                    RepeatBehavior = RepeatBehavior.Forever,
                    EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut },
                });
            }
        }

        private void OnSessionSwitch(object sender, Microsoft.Win32.SessionSwitchEventArgs e)
        {
            if (e.Reason == Microsoft.Win32.SessionSwitchReason.SessionUnlock)
                Dispatcher.InvokeAsync(() => { if (S.UnlockAnimation) ShowUnlock(); });
        }

        private void ShowUnlock()
        {
            PushAlert(new IslandAlert
            {
                View = "alert.unlock",
                Title = "Unlocked",
                DurationMs = 1900,
                Urgent = true,
                Tag = "unlock",
            });
        }

        /// <summary>
        /// Face ID: the face glyph "looks around" while it scans, then the features fold away and a tick draws in.
        /// </summary>
        private void PlayUnlockAnimation()
        {
            var faceScale = (ScaleTransform)FaceId.RenderTransform;
            var bracketScale = (ScaleTransform)FaceBrackets.RenderTransform;
            var featureGroup = (TransformGroup)FaceFeatures.RenderTransform;
            var featureScale = (ScaleTransform)featureGroup.Children[0];
            var featureShift = (TranslateTransform)featureGroup.Children[1];

            // reset
            foreach (var st in new[] { faceScale, bracketScale, featureScale })
            {
                st.BeginAnimation(ScaleTransform.ScaleXProperty, null);
                st.BeginAnimation(ScaleTransform.ScaleYProperty, null);
                st.ScaleX = st.ScaleY = 1;
            }
            featureShift.BeginAnimation(TranslateTransform.XProperty, null);
            featureShift.X = 0;
            FaceFeatures.BeginAnimation(OpacityProperty, null);
            FaceFeatures.Opacity = 1;
            FaceCheck.BeginAnimation(System.Windows.Shapes.Shape.StrokeDashOffsetProperty, null);
            FaceCheck.StrokeDashOffset = 12;

            var spring = new Controls.SpringEase { DampingRatio = 0.62, Omega = 12 };
            var soft = new Controls.SpringEase { DampingRatio = 0.85, Omega = 11 };

            // glyph pops in with the island
            var pop = new DoubleAnimation(0.55, 1, TimeSpan.FromMilliseconds(560)) { EasingFunction = spring };
            faceScale.BeginAnimation(ScaleTransform.ScaleXProperty, pop);
            faceScale.BeginAnimation(ScaleTransform.ScaleYProperty, pop);

            // scanning: the face turns left and right, the frame breathes
            var look = new DoubleAnimationUsingKeyFrames();
            var ease = new KeySpline(0.45, 0, 0.55, 1);
            look.KeyFrames.Add(new SplineDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(80)), ease));
            look.KeyFrames.Add(new SplineDoubleKeyFrame(-4, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(260)), ease));
            look.KeyFrames.Add(new SplineDoubleKeyFrame(4, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(520)), ease));
            look.KeyFrames.Add(new SplineDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(700)), ease));
            featureShift.BeginAnimation(TranslateTransform.XProperty, look);

            var breathe = new DoubleAnimationUsingKeyFrames();
            breathe.KeyFrames.Add(new SplineDoubleKeyFrame(0.92, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(330)), ease));
            breathe.KeyFrames.Add(new SplineDoubleKeyFrame(1.0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(680)), ease));
            breathe.KeyFrames.Add(new SplineDoubleKeyFrame(1.08, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(820)), ease));
            breathe.KeyFrames.Add(new EasingDoubleKeyFrame(1.0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(1250)), soft));
            bracketScale.BeginAnimation(ScaleTransform.ScaleXProperty, breathe);
            bracketScale.BeginAnimation(ScaleTransform.ScaleYProperty, breathe);

            // success: features fold away, tick draws in
            var success = TimeSpan.FromMilliseconds(720);
            FaceFeatures.BeginAnimation(OpacityProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(130)) { BeginTime = success });
            var fold = new DoubleAnimation(0.6, TimeSpan.FromMilliseconds(160)) { BeginTime = success };
            featureScale.BeginAnimation(ScaleTransform.ScaleXProperty, fold);
            featureScale.BeginAnimation(ScaleTransform.ScaleYProperty, fold);
            FaceCheck.BeginAnimation(System.Windows.Shapes.Shape.StrokeDashOffsetProperty,
                new DoubleAnimation(12, 0, TimeSpan.FromMilliseconds(340))
                {
                    BeginTime = success + TimeSpan.FromMilliseconds(70),
                    EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
                });
        }

        private void ShowSaverAlert(bool on)
        {
            PushAlert(new IslandAlert
            {
                Title = "Battery Saver",
                Accessory = on ? "On" : "Off",
                AccessoryBrush = on ? YellowBrush : DimBrush,
                Battery = _battery.Percent / 100.0,
                BatterySaver = on,
                DurationMs = 2200,
                Tag = "saver",
            });
        }

        private void ShowCapsAlert()
        {
            bool on = (Native.GetKeyState(Native.VK_CAPITAL) & 1) != 0;
            ShowCapsAlert(on);
        }

        private void ShowCapsAlert(bool on)
        {
            PushAlert(new IslandAlert
            {
                Glyph = "",
                GlyphBrush = on ? GreenBrush : Brushes.White,
                Title = "Caps Lock",
                Accessory = on ? "On" : "Off",
                AccessoryBrush = on ? GreenBrush : DimBrush,
                DurationMs = 1400,
                Tag = "caps",
            });
        }

        #endregion

        #region Test commands (from the settings app)

        private void RunTest(string name)
        {
            switch (name)
            {
                case "charging":
                    ShowChargingAlert(true);
                    break;
                case "unplug":
                    ShowChargingAlert(false);
                    break;
                case "lowbattery":
                    PushAlert(new IslandAlert
                    {
                        Large = true, Battery = 0.12, IconBackground = Tint(RedBrush, 0x38),
                        Title = "Low Battery", Subtitle = "12% battery remaining", Tag = "battery", DurationMs = 4000,
                    });
                    break;
                case "volume":
                    ShowHud("volume", _audio.IsAvailable ? _audio.Volume : 0.6, false);
                    break;
                case "brightness":
                    ShowHud("brightness", _brightness.IsSupported && _brightness.Brightness >= 0 ? _brightness.Brightness / 100.0 : 0.7, false);
                    break;
                case "silent":
                    _skipNextHud = false;
                    PushAlert(new IslandAlert
                    {
                        Glyph = "", GlyphBrush = RedBrush, Title = "Silent Mode", Accessory = "On",
                        AccessoryBrush = RedBrush, DurationMs = 1600, Tag = "silent",
                    });
                    break;
                case "timer":
                    _timer.Start(TimeSpan.FromSeconds(10));
                    break;
                case "stopwatch":
                    if (!_stopwatch.IsRunning) _stopwatch.StartOrPause();
                    break;
                case "notification":
                    OnNotificationTest();
                    break;
                case "bluetooth":
                    if (S.BluetoothEnabled) OnBluetooth("AirPods Pro", true);
                    break;
                case "network":
                    if (S.NetworkEnabled) OnNetwork(true, "Home Wi-Fi", true);
                    break;
                case "privacy":
                    _privacyTestUntil = DateTime.UtcNow.AddSeconds(6);
                    UpdatePrivacyUI();
                    break;
                case "track":
                    PushAlert(new IslandAlert
                    {
                        Large = true, Image = _media.Art, Glyph = "",
                        Title = _media.HasSession ? _media.Title : "Now Playing",
                        Subtitle = _media.HasSession ? _media.Artist : "Play something in Spotify or a browser",
                        DurationMs = 2600, Tag = "track",
                    });
                    break;
                case "expand":
                    Expand();
                    break;
                case "shelf":
                    Expand("shelf");
                    break;
                case "call":
                    _callTestUntil = DateTime.UtcNow.AddSeconds(25);
                    EvaluateCallAndCapture();
                    break;
                case "capture":
                    _captureTestUntil = DateTime.UtcNow.AddSeconds(12);
                    _captureSinceUtc = DateTime.UtcNow.AddSeconds(-2);
                    EvaluateCallAndCapture();
                    break;
                case "unlock":
                    ShowUnlock();
                    break;
                case "saver":
                    ShowSaverAlert(true);
                    break;
                case "caps":
                    ShowCapsAlert(true);
                    break;
                case "clipboard":
                    PushAlert(new IslandAlert
                    {
                        Glyph = "\uE8C8", Title = "Copied", Accessory = "Hello from WinIsland", AccessoryBrush = DimBrush,
                        DurationMs = 1600, Tag = "clip",
                    });
                    break;
                case "download":
                    OnDownloadCompleted(Path.Combine(_downloads.Folder ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "example.pdf"));
                    break;
                case "stats":
                    if (S.StatsPage) Expand("stats");
                    break;
                case "weather":
                    _ = _weather.RefreshAsync(S.WeatherCity, S.TemperatureUnit, true);
                    Expand("home");
                    break;
                case "focus":
                    HomeFocus_Click(null, null);
                    break;
                case "meeting":
                    _testMeeting = new CalendarEvent
                    {
                        Title = "Design review", Start = DateTime.Now.AddMinutes(3), End = DateTime.Now.AddMinutes(33),
                        Location = "Google Meet", JoinUrl = "https://meet.google.com/",
                    };
                    EvaluateMeeting();
                    break;
                case "mixer":
                    if (S.MixerPage) Expand("mixer");
                    break;
                case "captions":
                    HomeCaptions_Click(null, null);
                    break;
                case "mirror":
                    HomeMirror_Click(null, null);
                    break;
                case "btbattery":
                    OnBluetoothBattery("AirPods Pro", 82);
                    break;
            }
        }

        private void OnNotificationTest()
        {
            PushAlert(new IslandAlert
            {
                Large = true, Glyph = "", IconBackground = Tint(_accent, 0x70),
                Title = "WinIsland", Subtitle = "This is how notifications look on the island.",
                DurationMs = Math.Max(3500, S.AlertDurationMs),
            });
        }

        #endregion
    }
}
