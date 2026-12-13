using System;
using System.Diagnostics;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;

namespace WinIsland.Morph
{
    /// <summary>
    /// Frame pacing shared by the orb renderers: compositor-driven frames capped at <see cref="MaxFps"/>,
    /// a plain timer at <see cref="LowPowerFps"/> in low-power mode, and nothing at all while the element
    /// is hidden, unloaded or <see cref="Active"/> is false. Calls <c>tick(dt)</c> once per drawn frame.
    /// </summary>
    public sealed class OrbFrameClock
    {
        private readonly FrameworkElement _owner;
        private readonly Action<double> _tick;
        private readonly DispatcherTimer _slowTimer;
        private readonly Stopwatch _clock = Stopwatch.StartNew();

        private bool _hooked, _active = true, _lowPower;
        private int _maxFps = 60;
        private double _lastTick = -1, _lastStep = -1;
        private int _frames;
        private double _fpsWindowStart = -1;

        public OrbFrameClock(FrameworkElement owner, Action<double> tick)
        {
            _owner = owner;
            _tick = tick;
            _slowTimer = new DispatcherTimer(DispatcherPriority.Render);
            _slowTimer.Tick += (s, e) => Step(_clock.Elapsed.TotalSeconds);
            owner.IsVisibleChanged += (s, e) => Update();
            owner.Loaded += (s, e) => Update();
            owner.Unloaded += (s, e) => Unhook();
        }

        /// <summary>Frames per second actually drawn over the last second.</summary>
        public double MeasuredFps { get; private set; }

        public bool Active
        {
            get => _active;
            set { if (_active == value) return; _active = value; Update(); }
        }

        public int MaxFps
        {
            get => _maxFps;
            set { int v = Math.Clamp(value, 5, 240); if (v == _maxFps) return; _maxFps = v; }
        }

        public int LowPowerFps { get; set; } = 15;

        public bool LowPower
        {
            get => _lowPower;
            set { if (_lowPower == value) return; _lowPower = value; Unhook(); Update(); }
        }

        private void Update()
        {
            // the compositor clock and the stopwatch have different origins: restart timing on any switch
            _lastStep = -1;
            _fpsWindowStart = -1;
            bool want = _active && _owner.IsVisible && _owner.IsLoaded;
            if (!want) { Unhook(); return; }
            if (_lowPower)
            {
                if (_hooked) { CompositionTarget.Rendering -= OnRendering; _hooked = false; }
                _slowTimer.Interval = TimeSpan.FromSeconds(1.0 / Math.Max(1, LowPowerFps));
                if (!_slowTimer.IsEnabled) _slowTimer.Start();
            }
            else
            {
                _slowTimer.Stop();
                if (!_hooked) { _lastTick = -1; CompositionTarget.Rendering += OnRendering; _hooked = true; }
            }
        }

        private void Unhook()
        {
            if (_hooked) { CompositionTarget.Rendering -= OnRendering; _hooked = false; }
            _slowTimer.Stop();
            MeasuredFps = 0;
        }

        private void OnRendering(object sender, EventArgs e)
        {
            double now = e is RenderingEventArgs re ? re.RenderingTime.TotalSeconds : _clock.Elapsed.TotalSeconds;
            if (now == _lastTick) return;                 // WPF can fire twice per frame
            _lastTick = now;
            if (_lastStep >= 0 && now - _lastStep < 0.95 / _maxFps) return;   // frame cap, 5% slack for jitter
            Step(now);
        }

        private void Step(double now)
        {
            double dt = _lastStep < 0 ? 0 : now - _lastStep;
            _lastStep = now;
            if (_fpsWindowStart < 0) { _fpsWindowStart = now; _frames = 0; }
            if (_owner.ActualWidth <= 0 || _owner.ActualHeight <= 0) return;

            _tick(dt);

            _frames++;
            if (now - _fpsWindowStart >= 1.0)
            {
                MeasuredFps = _frames / (now - _fpsWindowStart);
                _frames = 0;
                _fpsWindowStart = now;
            }
        }
    }

    /// <summary>What the island needs from an orb renderer (shader orb or the path fallback).</summary>
    public interface IOrbRenderer
    {
        FrameworkElement Element { get; }
        bool Active { get; set; }
        int MaxFps { get; set; }
        int LowPowerFps { get; set; }
        bool LowPower { get; set; }
        /// <summary>Raw 0..1 level; the renderer smooths it.</summary>
        double Level { get; set; }
        double MeasuredFps { get; }
        /// <summary>Box size relative to the island's orb slot (the shader orb needs room for its glow).</summary>
        double SizeFactor { get; }
        void Show(OrbShape shape, OrbLook look);
    }
}
