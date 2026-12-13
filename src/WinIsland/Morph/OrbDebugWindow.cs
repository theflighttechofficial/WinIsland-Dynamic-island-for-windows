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
    /// Hidden test panel (Ctrl+Alt+O): an orb preview at a chosen pixel size driven by its own
    /// OrbStateMachine, one toggle per state, look and palette overrides, a Level slider, a fake beat,
    /// a Showcase toggle and "Drive island orb", so every morph can be checked by hand.
    /// </summary>
    public sealed class OrbDebugWindow : Window
    {
        private static readonly TimeSpan NotificationTtl = TimeSpan.FromSeconds(2.5);
        private const string FromState = "(from state)";
        private const string OwnPalette = "(look's own)";

        private readonly IOrbRenderer _orb;
        private readonly Border _stage;
        private readonly OrbStateMachine _machine = new();
        private readonly Dictionary<OrbState, ToggleButton> _toggles = new();
        private readonly TextBlock _status, _live;
        private readonly DispatcherTimer _timer;
        private readonly Slider _level;
        private readonly CheckBox _autoLevel, _showcase, _drive;
        private readonly ComboBox _looks, _palettes, _shapes, _sizes, _icons;
        private readonly Func<string> _liveStatus;
        private double _autoPhase, _showcaseStart;
        private bool _syncing;

        /// <summary>(drive island orb?, state, shape, look, level). Raised on every change while driving, and once when it stops.</summary>
        public event Action<bool, OrbState, OrbShape, OrbLook, double> Drive;

        public OrbDebugWindow(Func<string> liveStatus = null)
        {
            _liveStatus = liveStatus;
            Title = "WinIsland · Orb debug";
            Width = 700;
            Height = 700;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Background = new SolidColorBrush(Color.FromRgb(0x12, 0x12, 0x14));
            Foreground = Brushes.White;
            FontFamily = new FontFamily("Segoe UI");

            var root = new Grid { Margin = new Thickness(16) };
            root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(230) });

            // left: the orb on an island-black card, plus status
            var left = new Grid();
            left.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            left.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            left.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            _stage = new Border { Background = Brushes.Black, CornerRadius = new CornerRadius(22), Margin = new Thickness(0, 0, 16, 8) };
            _orb = (IOrbRenderer)OrbView.TryCreate(out var err) ?? new MorphOrb();
            _orb.Element.HorizontalAlignment = HorizontalAlignment.Center;
            _orb.Element.VerticalAlignment = VerticalAlignment.Center;
            _stage.Child = _orb.Element;
            left.Children.Add(_stage);
            _status = Mono(Color.FromRgb(0x8E, 0x8E, 0x93));
            _status.Margin = new Thickness(2, 0, 16, 0);
            Grid.SetRow(_status, 1);
            left.Children.Add(_status);
            _live = Mono(Color.FromRgb(0x30, 0xD1, 0x58));
            _live.Margin = new Thickness(2, 8, 16, 0);
            Grid.SetRow(_live, 2);
            left.Children.Add(_live);
            if (err != null) _live.Text = "shader unavailable, path orb: " + err;
            root.Children.Add(left);

            // right: controls
            var panel = new StackPanel();
            Grid.SetColumn(panel, 1);
            panel.Children.Add(Header("States (high wins)"));
            var states = (OrbState[])Enum.GetValues(typeof(OrbState));
            Array.Reverse(states);
            var grid = new UniformGrid { Columns = 2, Margin = new Thickness(0, 0, 0, 4) };
            foreach (var s in states)
            {
                var state = s;
                var t = new ToggleButton
                {
                    Content = state == OrbState.Notification ? "Notification (2.5 s)" : state.ToString(),
                    Margin = new Thickness(0, 0, 4, 4),
                    Padding = new Thickness(6, 3, 6, 3),
                };
                // Checked/Unchecked (not Click) so keyboard and UI Automation toggles work too
                t.Checked += (o, e) => { if (!_syncing) _machine.Set(state, state == OrbState.Notification ? NotificationTtl : null); };
                t.Unchecked += (o, e) => { if (!_syncing) _machine.Clear(state); };
                _toggles[state] = t;
                grid.Children.Add(t);
            }
            panel.Children.Add(grid);
            var clear = new Button { Content = "Clear all", Margin = new Thickness(0, 0, 4, 10), Padding = new Thickness(8, 3, 8, 3) };
            clear.Click += (o, e) => _machine.ClearAll();
            panel.Children.Add(clear);

            panel.Children.Add(Header("Look"));
            _looks = Combo(FromState, Looks.All, l => l.Name);
            panel.Children.Add(_looks);
            panel.Children.Add(Header("Icon"));
            _icons = Combo("(cycle the look's playlist)", OrbIcons.All, OrbIcons.Name);
            panel.Children.Add(_icons);
            panel.Children.Add(Header("Palette"));
            _palettes = Combo(OwnPalette, Palettes.All, p => p.Name);
            panel.Children.Add(_palettes);
            panel.Children.Add(Header("AppContext shape (path orb)"));
            _shapes = Combo(null, ShapeLibrary.All, s => s.Name);
            _shapes.SelectedItem = ShapeLibrary.Squircle.Name;
            _machine.AppShape = ShapeLibrary.Squircle;
            _shapes.SelectionChanged += (o, e) => _machine.AppShape = ShapeLibrary.ByName(_shapes.SelectedItem as string);
            panel.Children.Add(_shapes);
            panel.Children.Add(Header("Preview size (physical px)"));
            _sizes = Combo(null, new[] { 26, 40, 64, 96, 200 }, n => n.ToString());
            _sizes.SelectedItem = "96";
            _sizes.SelectionChanged += (o, e) => ApplyPreviewSize();
            panel.Children.Add(_sizes);

            panel.Children.Add(Header("Level"));
            _level = new Slider { Minimum = 0, Maximum = 1, Value = 0.3, SmallChange = 0.05, LargeChange = 0.2 };
            panel.Children.Add(_level);
            _autoLevel = Check("Fake beat (drives Level)");
            panel.Children.Add(_autoLevel);
            _showcase = Check("Showcase (cycle every 8 s)");
            panel.Children.Add(_showcase);
            _drive = Check("Drive island orb");
            panel.Children.Add(_drive);
            root.Children.Add(panel);
            Content = root;

            _level.ValueChanged += (o, e) => { _orb.Level = _level.Value; Push(); };
            _showcase.Checked += (o, e) => { _showcaseStart = Environment.TickCount64 / 1000.0; Push(); };
            _showcase.Unchecked += (o, e) => Push();
            _drive.Checked += (o, e) => Push();
            _drive.Unchecked += (o, e) => Drive?.Invoke(false, _machine.Current, _machine.CurrentShape, CurrentLook(), 0);
            _looks.SelectionChanged += (o, e) => Push();
            _palettes.SelectionChanged += (o, e) => Push();
            _icons.SelectionChanged += (o, e) => Push();
            _orb.Level = _level.Value;
            _machine.Changed += (state, shape) =>
            {
                _syncing = true;
                foreach (var kv in _toggles) kv.Value.IsChecked = _machine.IsActive(kv.Key);
                _syncing = false;
                Push();
            };
            Loaded += (o, e) => ApplyPreviewSize();
            _machine.Evaluate();

            // every 8th tick (264 ms): expire transient states, advance the showcase. 33 ms only for the fake beat.
            _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(33) };
            int ticks = 0;
            _timer.Tick += (o, e) =>
            {
                if (++ticks % 8 == 0) { _machine.Evaluate(); if (_showcase.IsChecked == true) Push(); }
                if (_autoLevel.IsChecked == true)
                {
                    _autoPhase += 0.033;
                    double beat = Math.Pow(Math.Max(0, Math.Sin(_autoPhase * Math.PI * 2 * 2.0)), 8); // 120 bpm kick
                    _level.Value = Math.Clamp(0.15 + 0.8 * beat, 0, 1);
                }
                if (ticks % 4 == 0) UpdateStatus();
            };
            _timer.Start();
            Closed += (o, e) => { _timer.Stop(); _orb.Active = false; };
        }

        private OrbLook CurrentLook()
        {
            OrbLook look;
            if (_showcase.IsChecked == true)
                look = Looks.ShowcaseAt(Environment.TickCount64 / 1000.0 - _showcaseStart, 8);
            else
                look = Looks.ByName(_looks.SelectedItem as string) ?? Looks.ForState(_machine.Current, null);
            look = look.WithPalette(Palettes.ByName(_palettes.SelectedItem as string));
            var pin = OrbIcons.Parse(_icons.SelectedItem as string);
            return pin is OrbIcon i ? look.Pinned(i) : look;
        }

        private void Push()
        {
            if (_drive == null) return;   // still building the window
            var look = CurrentLook();
            _orb.Show(_machine.CurrentShape, look);
            _orb.LowPower = _machine.Current == OrbState.Sleep;
            if (_drive.IsChecked == true)
                Drive?.Invoke(true, _machine.Current, _machine.CurrentShape, look, _level.Value);
        }

        private void ApplyPreviewSize()
        {
            if (!int.TryParse(_sizes.SelectedItem as string, out int px)) px = 96;
            double dpi = VisualTreeHelper.GetDpi(this).DpiScaleX;
            _orb.Element.Width = _orb.Element.Height = px / dpi;
        }

        private void UpdateStatus()
        {
            string look = _orb is OrbView v
                ? $"{v.Anim.Target.Name}\nshape {OrbIcons.Name(v.Anim.From)}{(v.Anim.Morphing ? " -> " + OrbIcons.Name(v.Anim.To) + $" {v.Anim.Mix:0.00}" : "")}"
                : "(path orb)";
            _status.Text = $"state {_machine.Current}   look {look}\n" +
                           $"level {_level.Value:0.00}   {_orb.MeasuredFps:0} fps   {(_orb is OrbView ? "shader" : "path")}";
            if (_liveStatus != null) _live.Text = _liveStatus();
        }

        private static TextBlock Mono(Color c) => new()
        {
            Foreground = new SolidColorBrush(c),
            FontFamily = new FontFamily("Consolas"),
            FontSize = 12,
        };

        private static CheckBox Check(string text) =>
            new() { Content = text, Foreground = Brushes.White, Margin = new Thickness(0, 6, 0, 0) };

        private static ComboBox Combo<T>(string first, IEnumerable<T> items, Func<T, string> name)
        {
            var c = new ComboBox { Margin = new Thickness(0, 0, 0, 8) };
            if (first != null) c.Items.Add(first);
            foreach (var i in items) c.Items.Add(name(i));
            c.SelectedIndex = 0;
            return c;
        }

        private static TextBlock Header(string text) => new()
        {
            Text = text,
            FontWeight = FontWeights.SemiBold,
            FontSize = 12,
            Foreground = new SolidColorBrush(Color.FromRgb(0x8E, 0x8E, 0x93)),
            Margin = new Thickness(0, 0, 0, 4),
        };
    }
}
