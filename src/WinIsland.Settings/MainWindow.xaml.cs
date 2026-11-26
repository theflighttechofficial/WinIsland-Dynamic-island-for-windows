using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using WinIsland.Core;

namespace WinIsland.Settings
{
    public partial class MainWindow : Window
    {
        private static readonly string[] AccentPalette =
            { "#0A84FF", "#30D158", "#FF9F0A", "#FF453A", "#BF5AF2", "#FF375F", "#64D2FF", "#FFD60A" };

        private static readonly string[] BackgroundPalette =
            { "#000000", "#1C1C1E", "#2C2C2E", "#0B1A2E", "#1E0B2E" };

        private readonly IslandSettings _s;
        private readonly DispatcherTimer _saveTimer;
        private readonly DispatcherTimer _statusTimer;
        private bool _applyingPreset;

        private static string IslandExe => Path.Combine(AppContext.BaseDirectory, "WinIsland.exe");

        public MainWindow()
        {
            InitializeComponent();

            _s = SettingsStore.Load();
            _s.StartWithWindows = StartupManager.IsEnabled();
            DataContext = _s;

            _saveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
            _saveTimer.Tick += (s, e) => Save();

            _statusTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.5) };
            _statusTimer.Tick += (s, e) => RefreshStatus();
            _statusTimer.Start();

            BuildMonitorPicker();
            BuildSwatches(AccentSwatches, AccentPalette, nameof(IslandSettings.AccentColor));
            BuildSwatches(BackgroundSwatches, BackgroundPalette, nameof(IslandSettings.BackgroundColor));
            BuildPreviewBars();
            ApplyAccentResource();
            ApplyFont();
            BuildPinned();
            UpdatePreview();
            RefreshStatus();

            _s.PropertyChanged += OnSettingChanged;
            Closing += (s, e) => { if (_saveTimer.IsEnabled) Save(); };
            StateChanged += (s, e) =>
                RootGrid.Margin = WindowState == WindowState.Maximized ? new Thickness(7) : new Thickness(0);
        }

        #region Settings changes

        private void OnSettingChanged(object sender, PropertyChangedEventArgs e)
        {
            switch (e.PropertyName)
            {
                case nameof(IslandSettings.AnimationPreset):
                    if (AnimationPresets.TryGet(_s.AnimationPreset, out var k, out var d))
                    {
                        _applyingPreset = true;
                        _s.SpringStiffness = k;
                        _s.SpringDamping = d;
                        _applyingPreset = false;
                    }
                    break;
                case nameof(IslandSettings.SpringStiffness):
                case nameof(IslandSettings.SpringDamping):
                    if (!_applyingPreset && _s.AnimationPreset != "Custom") _s.AnimationPreset = "Custom";
                    break;
                case nameof(IslandSettings.StartWithWindows):
                    StartupManager.SetEnabled(_s.StartWithWindows, IslandExe);
                    break;
                case nameof(IslandSettings.AccentColor):
                    ApplyAccentResource();
                    SyncSwatches(AccentSwatches, _s.AccentColor);
                    break;
                case nameof(IslandSettings.PinnedApps):
                    BuildPinned();
                    break;
                case nameof(IslandSettings.FontMode):
                    ApplyFont();
                    break;
                case nameof(IslandSettings.BackgroundColor):
                    SyncSwatches(BackgroundSwatches, _s.BackgroundColor);
                    break;
                case nameof(IslandSettings.ReplaceVolumeFlyout):
                    if (_s.ReplaceVolumeFlyout && !_s.VolumeHudEnabled) _s.VolumeHudEnabled = true;
                    break;
                case nameof(IslandSettings.VolumeHudEnabled):
                    if (!_s.VolumeHudEnabled && _s.ReplaceVolumeFlyout) _s.ReplaceVolumeFlyout = false;
                    break;
            }

            UpdatePreview();
            _saveTimer.Stop();
            _saveTimer.Start();
            SavedText.Text = "Saving…";
        }

        private void Save()
        {
            _saveTimer.Stop();
            SettingsStore.Save(_s);
            SavedText.Text = IslandIpc.IsIslandRunning() ? "Saved · applied to the island" : "Saved · island is not running";
        }

        private static Color ParseColor(string hex, Color fallback)
        {
            try
            {
                var c = ColorConverter.ConvertFromString(hex?.Trim() ?? "");
                return c is Color color ? color : fallback;
            }
            catch
            {
                return fallback;
            }
        }

        private void BuildPinned()
        {
            PinnedList.Children.Clear();
            var paths = (_s.PinnedApps ?? "").Split(new[] { '|' }, StringSplitOptions.RemoveEmptyEntries);
            if (paths.Length == 0)
            {
                PinnedList.Children.Add(new TextBlock { Text = "None yet", Foreground = (Brush)FindResource("DimBrush"), Margin = new Thickness(0, 0, 0, 2) });
                return;
            }
            foreach (var path in paths)
            {
                var name = Path.GetFileNameWithoutExtension(path);
                var remove = new Button { Content = "\uE711", FontFamily = (FontFamily)FindResource("IconFont"), FontSize = 9, Padding = new Thickness(6, 3, 6, 3),
                    Style = (Style)FindResource("Secondary"), Margin = new Thickness(6, 0, 0, 0), Tag = path, ToolTip = "Remove" };
                remove.Click += (s, e) =>
                {
                    var keep = paths.Where(p => !string.Equals(p, (string)((FrameworkElement)s).Tag, StringComparison.OrdinalIgnoreCase));
                    _s.PinnedApps = string.Join("|", keep);
                };
                var chip = new Border
                {
                    Background = new SolidColorBrush(Color.FromRgb(0x2C, 0x2C, 0x2F)),
                    CornerRadius = new CornerRadius(8),
                    Padding = new Thickness(10, 3, 3, 3),
                    Margin = new Thickness(0, 0, 6, 6),
                    ToolTip = path,
                    Child = new StackPanel
                    {
                        Orientation = Orientation.Horizontal,
                        Children = { new TextBlock { Text = name, VerticalAlignment = VerticalAlignment.Center, Foreground = Brushes.White }, remove },
                    },
                };
                PinnedList.Children.Add(chip);
            }
        }

        private void PinnedAdd_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new Microsoft.Win32.OpenFileDialog
            {
                Title = "Pin an app to the island",
                Filter = "Apps and shortcuts|*.exe;*.lnk;*.url;*.appref-ms|All files|*.*",
                InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu),
                Multiselect = true,
            };
            if (dlg.ShowDialog(this) != true) return;
            var list = (_s.PinnedApps ?? "").Split(new[] { '|' }, StringSplitOptions.RemoveEmptyEntries).ToList();
            foreach (var f in dlg.FileNames)
                if (!list.Contains(f, StringComparer.OrdinalIgnoreCase)) list.Add(f);
            _s.PinnedApps = string.Join("|", list.Take(8));
        }

        private void PinnedClear_Click(object sender, RoutedEventArgs e) => _s.PinnedApps = "";

        private void ApplyFont()
        {
            FontFamily = IslandFonts.Resolve(_s.FontMode);
            FontStatusText.Text = IslandFonts.Describe(_s.FontMode);
        }

        private void ApplyAccentResource()
        {
            var brush = new SolidColorBrush(ParseColor(_s.AccentColor, Color.FromRgb(0x0A, 0x84, 0xFF)));
            brush.Freeze();
            Application.Current.Resources["AccentBrush"] = brush;
        }

        #endregion

        #region Pickers

        private void BuildMonitorPicker()
        {
            MonitorPanel.Children.Clear();
            var monitors = MonitorHelper.GetMonitors();
            if (monitors.Count == 0)
            {
                MonitorPanel.Children.Add(new TextBlock { Text = "Primary", Foreground = Brushes.White, Margin = new Thickness(12, 5, 12, 5) });
                return;
            }
            if (_s.MonitorIndex >= monitors.Count) _s.MonitorIndex = 0;

            for (int i = 0; i < monitors.Count; i++)
            {
                int index = i;
                var m = monitors[i];
                var rb = new RadioButton
                {
                    Style = (Style)FindResource("Segment"),
                    GroupName = "monitors",
                    Content = m.IsPrimary ? "Primary" : $"Display {i + 1}",
                    ToolTip = $"{m.DeviceName}  {m.Bounds.Width}×{m.Bounds.Height}",
                    IsChecked = i == _s.MonitorIndex,
                };
                rb.Checked += (s, e) => _s.MonitorIndex = index;
                MonitorPanel.Children.Add(rb);
            }
        }

        private void BuildSwatches(Panel host, string[] palette, string property)
        {
            host.Children.Clear();
            foreach (var hex in palette)
            {
                var rb = new RadioButton
                {
                    Style = (Style)FindResource("Swatch"),
                    GroupName = "sw_" + property,
                    Tag = hex,
                    Background = new SolidColorBrush(ParseColor(hex, Colors.Black)),
                    ToolTip = hex,
                };
                rb.Checked += (s, e) =>
                {
                    var value = (string)((FrameworkElement)s).Tag;
                    if (property == nameof(IslandSettings.AccentColor)) _s.AccentColor = value;
                    else _s.BackgroundColor = value;
                };
                host.Children.Add(rb);
            }
            SyncSwatches(host, property == nameof(IslandSettings.AccentColor) ? _s.AccentColor : _s.BackgroundColor);
        }

        private static void SyncSwatches(Panel host, string value)
        {
            foreach (var child in host.Children)
            {
                if (child is RadioButton rb)
                {
                    bool match = string.Equals((string)rb.Tag, value?.Trim(), StringComparison.OrdinalIgnoreCase);
                    if (rb.IsChecked != match) rb.IsChecked = match;
                }
            }
        }

        private void HotkeyBox_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            var key = e.Key == Key.System ? e.SystemKey : e.Key;
            if (key == Key.Tab) return;
            if (key == Key.LeftCtrl || key == Key.RightCtrl || key == Key.LeftAlt || key == Key.RightAlt ||
                key == Key.LeftShift || key == Key.RightShift || key == Key.LWin || key == Key.RWin)
            {
                e.Handled = true;
                return;
            }

            string text;
            if (key >= Key.A && key <= Key.Z) text = key.ToString();
            else if (key >= Key.D0 && key <= Key.D9) text = ((int)(key - Key.D0)).ToString();
            else text = key.ToString();

            _s.HotkeyKey = text;
            e.Handled = true;
        }

        #endregion

        #region Preview

        private void BuildPreviewBars()
        {
            double[] heights = { 6, 12, 16, 10, 7 };
            foreach (var h in heights)
            {
                PreviewBars.Children.Add(new Border
                {
                    Width = 3,
                    Height = h,
                    CornerRadius = new CornerRadius(1.5),
                    Background = new SolidColorBrush(Color.FromRgb(0xFF, 0x6B, 0x3D)),
                    Margin = new Thickness(1, 0, 1, 0),
                    VerticalAlignment = VerticalAlignment.Center,
                });
            }
        }

        private void UpdatePreview()
        {
            var bg = ParseColor(_s.BackgroundColor, Colors.Black);
            bg.A = (byte)Math.Round(255 * Math.Max(0.2, Math.Min(1, _s.BackgroundOpacity)));
            var bgBrush = new SolidColorBrush(bg);
            bool notch = _s.IslandStyle == "Notch";
            double top = notch ? 0 : Math.Max(0, _s.TopOffset);
            double ih = Math.Max(24, _s.IdleHeight);
            double iw = Math.Max(ih, _s.IdleWidth);
            double cw = Math.Max(_s.CompactWidth, iw + 40);
            double ew = Math.Max(300, _s.ExpandedWidth);
            double er = Math.Min(_s.ExpandedCornerRadius, 76);
            var border = _s.ShowBorder ? new SolidColorBrush(Color.FromArgb(0x38, 0xFF, 0xFF, 0xFF)) : null;

            void Shape(Border b, double w, double h, double r, double x)
            {
                b.Width = w;
                b.Height = h;
                b.Background = bgBrush;
                b.BorderBrush = border;
                b.BorderThickness = new Thickness(border != null ? 1 : 0);
                b.CornerRadius = notch ? new CornerRadius(0, 0, r, r) : new CornerRadius(r);
                b.Effect = _s.ShowShadow ? new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 18, ShadowDepth = 3, Direction = 270, Opacity = 0.5 } : null;
                Canvas.SetLeft(b, x - w / 2);
                Canvas.SetTop(b, top);
            }

            // three states side by side: idle, compact, expanded (scaled to fit by the Viewbox)
            double col1 = 120, col2 = 330, col3 = 590;
            double canvasW = Math.Max(760, col3 + ew / 2 + 20);
            PreviewCanvas.Width = canvasW;
            Shape(PreviewIdle, iw, ih, ih / 2, col1);
            Shape(PreviewCompact, cw, ih, ih / 2, col2);
            Shape(PreviewExpanded, ew, 150, er, col3);

            Canvas.SetLeft(PreviewLabel1, col1 - 12);
            Canvas.SetLeft(PreviewLabel2, col2 - 38);
            Canvas.SetLeft(PreviewLabel3, col3 - 30);
            foreach (var label in new[] { PreviewLabel1, PreviewLabel2, PreviewLabel3 })
                Canvas.SetTop(label, top + 170);

            PreviewProgress.Background = Brushes.White;
            foreach (var child in PreviewBars.Children)
            {
                if (child is Border bar)
                    bar.Background = _s.AlbumArtTint ? new SolidColorBrush(Color.FromRgb(0xFF, 0x6B, 0x3D)) : Brushes.White;
            }
            PreviewBars.Visibility = _s.VisualizerStyle == "Off" ? Visibility.Collapsed : Visibility.Visible;
        }

        #endregion

        #region Commands & status

        private void RefreshStatus()
        {
            bool running = IslandIpc.IsIslandRunning();
            StatusDot.Fill = running ? new SolidColorBrush(Color.FromRgb(0x30, 0xD1, 0x58)) : new SolidColorBrush(Color.FromRgb(0x8E, 0x8E, 0x93));
            StatusText.Text = running ? "Island is running" : "Island is not running";
            StatusDetail.Text = File.Exists(IslandExe) ? IslandExe : "WinIsland.exe was not found next to this app.";
            StartButton.IsEnabled = !running && File.Exists(IslandExe);
        }

        private void StartIsland()
        {
            try
            {
                if (File.Exists(IslandExe))
                    Process.Start(new ProcessStartInfo(IslandExe) { UseShellExecute = true });
                else
                    MessageBox.Show(this, "WinIsland.exe was not found next to the settings app.", "WinIsland", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, "WinIsland", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private async void Command_Click(object sender, RoutedEventArgs e)
        {
            var tag = (sender as FrameworkElement)?.Tag as string;
            if (string.IsNullOrEmpty(tag)) return;

            if (tag.StartsWith("test:"))
            {
                if (_saveTimer.IsEnabled) Save();
                if (!IslandIpc.IsIslandRunning())
                {
                    StartIsland();
                    await Task.Delay(1500);
                }
                if (tag == "test:sequence") await PlayDemoAsync();
                else IslandIpc.Send(tag);
                return;
            }

            switch (tag)
            {
                case "action:start":
                    StartIsland();
                    break;
                case "action:stop":
                    IslandIpc.Send("quit");
                    break;
                case "action:restart":
                    IslandIpc.Send("quit");
                    await Task.Delay(900);
                    StartIsland();
                    break;
                case "action:reset":
                    if (MessageBox.Show(this, "Reset every setting to its default?", "WinIsland", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
                    {
                        _s.CopyFrom(new IslandSettings());
                        _s.StartWithWindows = StartupManager.IsEnabled();
                        BuildMonitorPicker();
                    }
                    break;
                case "action:folder":
                    Process.Start(new ProcessStartInfo(AppPaths.DataDir) { UseShellExecute = true });
                    break;
            }
            await Task.Delay(400);
            RefreshStatus();
        }

        private static async Task PlayDemoAsync()
        {
            string[] steps = { "test:charging", "test:volume", "test:track", "test:bluetooth", "test:expand" };
            foreach (var step in steps)
            {
                IslandIpc.Send(step);
                await Task.Delay(2400);
            }
        }

        #endregion

        #region Navigation & chrome

        private void Nav_Checked(object sender, RoutedEventArgs e)
        {
            if (!IsInitialized) return;
            var key = (sender as FrameworkElement)?.Tag as string;
            foreach (var name in new[] { "general", "appearance", "animation", "activities", "controls", "test", "about" })
            {
                if (FindName("Page_" + name) is FrameworkElement page)
                    page.Visibility = name == key ? Visibility.Visible : Visibility.Collapsed;
            }
            PageScroller?.ScrollToTop();
            if (key == "test") RefreshStatus();
        }

        private void Minimize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

        private void Maximize_Click(object sender, RoutedEventArgs e)
            => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

        private void Close_Click(object sender, RoutedEventArgs e) => Close();

        #endregion
    }
}
