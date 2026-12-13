using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;

namespace WinIsland.Morph
{
    /// <summary>
    /// Hidden test panel (Ctrl+Alt+O): a large orb driven by its own OrbStateMachine, one toggle per state,
    /// a Level slider and a shape override list, so every morph can be checked by hand.
    /// </summary>
    public sealed class OrbDebugWindow : Window
    {
        private static readonly TimeSpan NotificationTtl = TimeSpan.FromSeconds(2.5);

        private readonly MorphOrb _orb;
        private readonly OrbStateMachine _machine = new();
        private readonly Dictionary<OrbState, ToggleButton> _toggles = new();
        private readonly TextBlock _status;
        private readonly DispatcherTimer _timer;
        private readonly Slider _level;
        private readonly CheckBox _autoLevel;
        private double _autoPhase;
        private bool _syncing;
        private readonly CheckBox _drive;
        private readonly TextBlock _live;
        private readonly Func<string> _liveStatus;

        /// <summary>(drive island orb?, state, shape, level). Raised on every change while driving, and once when it stops.</summary>
        public event Action<bool, OrbState, OrbShape, double> Drive;

        public OrbDebugWindow(Func<string> liveStatus = null)
        {
            _liveStatus = liveStatus;
            Title = "WinIsland · Orb debug";
            Width = 640;
            Height = 560;
            ResizeMode = ResizeMode.CanResize;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Background = new SolidColorBrush(Color.FromRgb(0x12, 0x12, 0x14));
            Foreground = Brushes.White;
            FontFamily = new FontFamily("Segoe UI");
            ShowInTaskbar = true;

            var root = new Grid { Margin = new Thickness(16) };
            root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(220) });

            // left: the orb on an island-black card, plus status
            var left = new Grid();
            left.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            left.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            left.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var card = new Border
            {
                Background = Brushes.Black,
                CornerRadius = new CornerRadius(22),
                Margin = new Thickness(0, 0, 16, 8),
            };
            _orb = new MorphOrb { Margin = new Thickness(24) };
            card.Child = _orb;
            left.Children.Add(card);
            _status = new TextBlock
            {
                Foreground = new SolidColorBrush(Color.FromRgb(0x8E, 0x8E, 0x93)),
                FontFamily = new FontFamily("Consolas"),
                FontSize = 12,
                Margin = new Thickness(2, 0, 16, 0),
            };
            Grid.SetRow(_status, 1);
            left.Children.Add(_status);
            _live = new TextBlock
            {
                Foreground = new SolidColorBrush(Color.FromRgb(0x30, 0xD1, 0x58)),
                FontFamily = new FontFamily("Consolas"),
                FontSize = 12,
                Margin = new Thickness(2, 8, 16, 0),
                TextWrapping = TextWrapping.NoWrap,
            };
            Grid.SetRow(_live, 2);
            left.Children.Add(_live);
            root.Children.Add(left);

            // right: controls
            var panel = new StackPanel();
            Grid.SetColumn(panel, 1);
            panel.Children.Add(Header("States (high wins)"));
            var states = (OrbState[])Enum.GetValues(typeof(OrbState));
            Array.Reverse(states);
            foreach (var s in states)
            {
                var state = s;
                var t = new ToggleButton
                {
                    Content = state == OrbState.Notification ? "Notification (2.5 s)" : state.ToString(),
                    Margin = new Thickness(0, 0, 0, 4),
                    Padding = new Thickness(8, 4, 8, 4),
                    HorizontalContentAlignment = HorizontalAlignment.Left,
                };
                // Checked/Unchecked (not Click) so keyboard and UI Automation toggles work too
                t.Checked += (o, e) => { if (!_syncing) _machine.Set(state, state == OrbState.Notification ? NotificationTtl : null); };
                t.Unchecked += (o, e) => { if (!_syncing) _machine.Clear(state); };
                _toggles[state] = t;
                panel.Children.Add(t);
            }

            var clear = new Button { Content = "Clear all", Margin = new Thickness(0, 4, 0, 10), Padding = new Thickness(8, 4, 8, 4) };
            clear.Click += (o, e) => _machine.ClearAll();
            panel.Children.Add(clear);

            panel.Children.Add(Header("AppContext shape"));
            var shapes = new ComboBox { Margin = new Thickness(0, 0, 0, 10) };
            foreach (var shape in ShapeLibrary.All) shapes.Items.Add(shape.Name);
            shapes.SelectedItem = ShapeLibrary.Squircle.Name;
            _machine.AppShape = ShapeLibrary.Squircle;
            shapes.SelectionChanged += (o, e) => _machine.AppShape = ShapeLibrary.ByName(shapes.SelectedItem as string);
            panel.Children.Add(shapes);

            panel.Children.Add(Header("Level"));
            _level = new Slider { Minimum = 0, Maximum = 1, Value = 0.3, SmallChange = 0.05, LargeChange = 0.2 };
            _level.ValueChanged += (o, e) => { _orb.Level = _level.Value; RaiseDrive(); };
            panel.Children.Add(_level);
            _autoLevel = new CheckBox { Content = "Fake beat (drives Level)", Foreground = Brushes.White, Margin = new Thickness(0, 6, 0, 0) };
            panel.Children.Add(_autoLevel);
            _drive = new CheckBox { Content = "Drive island orb", Foreground = Brushes.White, Margin = new Thickness(0, 10, 0, 0) };
            _drive.Checked += (o, e) => RaiseDrive();
            _drive.Unchecked += (o, e) => Drive?.Invoke(false, _machine.Current, _machine.CurrentShape, 0);
            panel.Children.Add(_drive);
            root.Children.Add(panel);

            Content = root;

            _orb.Level = _level.Value;
            _machine.Changed += (state, shape) =>
            {
                _orb.SetShape(shape);
                _orb.LowPower = state == OrbState.Sleep;
                _syncing = true;
                foreach (var kv in _toggles) kv.Value.IsChecked = _machine.IsActive(kv.Key);
                _syncing = false;
                RaiseDrive();
            };
            _machine.Evaluate();

            // 250 ms: expire transient states. 33 ms is only for the fake beat and the status line.
            _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(33) };
            int ticks = 0;
            _timer.Tick += (o, e) =>
            {
                if (++ticks % 8 == 0) _machine.Evaluate();
                if (_autoLevel.IsChecked == true)
                {
                    _autoPhase += 0.033;
                    double beat = Math.Pow(Math.Max(0, Math.Sin(_autoPhase * Math.PI * 2 * 2.0)), 8); // 120 bpm kick
                    _level.Value = Math.Clamp(0.15 + 0.8 * beat, 0, 1);
                }
                if (ticks % 4 == 0 && _liveStatus != null) _live.Text = _liveStatus();
                if (ticks % 4 == 0)
                    _status.Text = $"state {_machine.Current}   shape {_machine.CurrentShape.Name}\n" +
                                   $"level {_orb.Engine.Level:0.00}  err {_orb.Engine.MaxError():0.000}  {_orb.MeasuredFps:0} fps";
            };
            _timer.Start();
            Closed += (o, e) => { _timer.Stop(); _orb.Active = false; };
        }

        private void RaiseDrive()
        {
            if (_drive != null && _drive.IsChecked == true)
                Drive?.Invoke(true, _machine.Current, _machine.CurrentShape, _level.Value);
        }

        private static TextBlock Header(string text) => new()
        {
            Text = text,
            FontWeight = FontWeights.SemiBold,
            FontSize = 12,
            Foreground = new SolidColorBrush(Color.FromRgb(0x8E, 0x8E, 0x93)),
            Margin = new Thickness(0, 0, 0, 6),
        };
    }
}
