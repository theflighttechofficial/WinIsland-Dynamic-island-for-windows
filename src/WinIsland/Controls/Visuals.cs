using System;
using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace WinIsland.Controls
{
    /// <summary>iOS-style fat bar used for sliders, HUD and media progress. Value is 0..1.</summary>
    public sealed class BarSlider : FrameworkElement
    {
        public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(
            nameof(Value), typeof(double), typeof(BarSlider),
            new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));

        public static readonly DependencyProperty FillProperty = DependencyProperty.Register(
            nameof(Fill), typeof(Brush), typeof(BarSlider),
            new FrameworkPropertyMetadata(Brushes.White, FrameworkPropertyMetadataOptions.AffectsRender));

        public static readonly DependencyProperty TrackProperty = DependencyProperty.Register(
            nameof(Track), typeof(Brush), typeof(BarSlider),
            new FrameworkPropertyMetadata(DefaultTrack, FrameworkPropertyMetadataOptions.AffectsRender));

        private static Brush DefaultTrack
        {
            get
            {
                var b = new SolidColorBrush(Color.FromArgb(0x40, 0xFF, 0xFF, 0xFF));
                b.Freeze();
                return b;
            }
        }

        public static readonly DependencyProperty IsInteractiveProperty = DependencyProperty.Register(
            nameof(IsInteractive), typeof(bool), typeof(BarSlider), new PropertyMetadata(false));

        public double Value { get => (double)GetValue(ValueProperty); set => SetValue(ValueProperty, Math.Max(0, Math.Min(1, value))); }
        public Brush Fill { get => (Brush)GetValue(FillProperty); set => SetValue(FillProperty, value); }
        public Brush Track { get => (Brush)GetValue(TrackProperty); set => SetValue(TrackProperty, value); }
        public bool IsInteractive { get => (bool)GetValue(IsInteractiveProperty); set => SetValue(IsInteractiveProperty, value); }

        /// <summary>Raised while the user drags (value 0..1).</summary>
        public event Action<double> UserChanged;
        /// <summary>Raised when the user releases the bar.</summary>
        public event Action<double> UserCommitted;

        public bool IsDragging { get; private set; }

        public BarSlider()
        {
            Cursor = Cursors.Hand;
            SnapsToDevicePixels = true;
        }

        protected override void OnRender(DrawingContext dc)
        {
            double w = ActualWidth, h = ActualHeight;
            if (w <= 0 || h <= 0) return;
            // draw hit area so the whole control receives the mouse
            dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, w, h));
            double barH = IsMouseOver && IsInteractive ? Math.Min(h, 8) : Math.Min(h, 6);
            double y = (h - barH) / 2;
            double r = barH / 2;
            dc.DrawRoundedRectangle(Track, null, new Rect(0, y, w, barH), r, r);
            double fw = Math.Max(0, Math.Min(w, w * Value));
            if (fw > 0.5)
            {
                dc.PushClip(new RectangleGeometry(new Rect(0, y, fw, barH)));
                dc.DrawRoundedRectangle(Fill, null, new Rect(0, y, w, barH), r, r);
                dc.Pop();
            }
        }

        protected override void OnMouseEnter(MouseEventArgs e) { base.OnMouseEnter(e); InvalidateVisual(); }
        protected override void OnMouseLeave(MouseEventArgs e) { base.OnMouseLeave(e); InvalidateVisual(); }

        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            base.OnMouseLeftButtonDown(e);
            if (!IsInteractive) return;
            IsDragging = true;
            CaptureMouse();
            UpdateFromMouse(e.GetPosition(this));
            e.Handled = true;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (IsDragging) UpdateFromMouse(e.GetPosition(this));
        }

        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
        {
            base.OnMouseLeftButtonUp(e);
            if (!IsDragging) return;
            IsDragging = false;
            ReleaseMouseCapture();
            UserCommitted?.Invoke(Value);
            e.Handled = true;
        }

        protected override void OnMouseWheel(MouseWheelEventArgs e)
        {
            base.OnMouseWheel(e);
            if (!IsInteractive) return;
            Value += e.Delta > 0 ? 0.05 : -0.05;
            UserChanged?.Invoke(Value);
            UserCommitted?.Invoke(Value);
            e.Handled = true;
        }

        private void UpdateFromMouse(Point p)
        {
            if (ActualWidth <= 0) return;
            Value = p.X / ActualWidth;
            UserChanged?.Invoke(Value);
        }
    }

    /// <summary>Music visualizer bars, like the waveform in the iOS Now Playing activity.</summary>
    public sealed class Visualizer : FrameworkElement
    {
        private readonly double[] _levels;
        private readonly double[] _targets;
        private readonly Random _random = new Random();
        private double _phase;

        public Brush Brush { get; set; } = Brushes.White;
        public int Bars => _levels.Length;

        public Visualizer() : this(5) { }

        public Visualizer(int bars)
        {
            _levels = new double[bars];
            _targets = new double[bars];
            IsHitTestVisible = false;
        }

        /// <summary>Feeds the next frame. peak is 0..1 (or negative for synthetic animation).</summary>
        public void Push(double peak, bool playing, double dt)
        {
            _phase += dt * 7;
            for (int i = 0; i < _levels.Length; i++)
            {
                double target;
                if (!playing)
                {
                    target = 0.12;
                }
                else if (peak >= 0)
                {
                    // Real output level, spread across bars with a little randomness so it reads as a spectrum.
                    double shape = 0.55 + 0.45 * Math.Sin(_phase * (0.8 + i * 0.37) + i * 1.7);
                    double jitter = 0.65 + _random.NextDouble() * 0.35;
                    target = Math.Min(1, 0.12 + Math.Pow(peak, 0.7) * 1.25 * shape * jitter);
                }
                else
                {
                    double s = Math.Sin(_phase * (1.0 + i * 0.29) + i * 2.1) * 0.5 + 0.5;
                    target = 0.2 + s * (0.5 + _random.NextDouble() * 0.3);
                }
                _targets[i] = target;
                double speed = target > _levels[i] ? 22 : 9; // fast attack, slow release
                _levels[i] += (target - _levels[i]) * Math.Min(1, speed * dt);
            }
            InvalidateVisual();
        }

        /// <summary>Feeds real frequency bands (0..1 each, low to high) from the spectrum analyser.</summary>
        public void PushBands(double[] bands, bool playing, double dt)
        {
            _phase += dt * 7;
            int n = _levels.Length;
            for (int i = 0; i < n; i++)
            {
                double target = 0.12;
                if (playing && bands != null && bands.Length > 0)
                {
                    // spread the bands over the bars, with a touch of motion so it never looks frozen
                    double pos = (double)i / Math.Max(1, n - 1) * (bands.Length - 1);
                    int lo = (int)Math.Floor(pos), hi = Math.Min(bands.Length - 1, lo + 1);
                    double v = bands[lo] + (bands[hi] - bands[lo]) * (pos - lo);
                    target = Math.Min(1, 0.12 + v * (0.92 + 0.08 * Math.Sin(_phase * 1.7 + i)));
                }
                double speed = target > _levels[i] ? 26 : 10;
                _levels[i] += (target - _levels[i]) * Math.Min(1, speed * dt);
            }
            InvalidateVisual();
        }

        protected override void OnRender(DrawingContext dc)
        {
            double w = ActualWidth, h = ActualHeight;
            if (w <= 0 || h <= 0) return;
            int n = _levels.Length;
            double gap = Math.Max(1.5, w * 0.09);
            double bw = (w - gap * (n - 1)) / n;
            for (int i = 0; i < n; i++)
            {
                double bh = Math.Max(bw, h * Math.Max(0.08, Math.Min(1, _levels[i])));
                double x = i * (bw + gap);
                double y = (h - bh) / 2;
                dc.DrawRoundedRectangle(Brush, null, new Rect(x, y, bw, bh), bw / 2, bw / 2);
            }
        }
    }

    /// <summary>Battery icon drawn like the iOS status bar battery.</summary>
    public sealed class BatteryGlyph : FrameworkElement
    {
        private double _level = 1;
        private bool _charging;
        private bool _saver;

        public double Level { get => _level; set { _level = Math.Max(0, Math.Min(1, value)); InvalidateVisual(); } }
        public bool Charging { get => _charging; set { _charging = value; InvalidateVisual(); } }
        /// <summary>Battery Saver on: yellow, like Low Power Mode.</summary>
        public bool Saver { get => _saver; set { _saver = value; InvalidateVisual(); } }
        public int LowThreshold { get; set; } = 20;

        private static readonly Brush Green = Freeze(new SolidColorBrush(Color.FromRgb(0x30, 0xD1, 0x58)));
        private static readonly Brush Red = Freeze(new SolidColorBrush(Color.FromRgb(0xFF, 0x45, 0x3A)));
        private static readonly Brush Yellow = Freeze(new SolidColorBrush(Color.FromRgb(0xFF, 0xD6, 0x0A)));
        private static readonly Brush Outline = Freeze(new SolidColorBrush(Color.FromArgb(0x90, 0xFF, 0xFF, 0xFF)));

        private static Brush Freeze(Brush b) { b.Freeze(); return b; }

        public Brush CurrentBrush => _saver ? Yellow : _charging ? Green : (_level * 100 <= LowThreshold ? Red : Brushes.White);

        public BatteryGlyph() { IsHitTestVisible = false; }

        protected override void OnRender(DrawingContext dc)
        {
            double w = ActualWidth, h = ActualHeight;
            if (w <= 4 || h <= 4) return;
            double tipW = Math.Max(1.5, w * 0.07);
            double bodyW = w - tipW - 1;
            var outlinePen = new Pen(Outline, 1);
            dc.DrawRoundedRectangle(null, outlinePen, new Rect(0.5, 0.5, bodyW - 1, h - 1), h * 0.28, h * 0.28);
            dc.DrawRoundedRectangle(Outline, null, new Rect(bodyW + 0.5, h * 0.32, tipW, h * 0.36), tipW / 2, tipW / 2);
            double inset = 2;
            double fillW = (bodyW - 1 - inset * 2) * _level;
            if (fillW > 0.5)
                dc.DrawRoundedRectangle(CurrentBrush, null, new Rect(0.5 + inset, 0.5 + inset, fillW, h - 1 - inset * 2), h * 0.18, h * 0.18);
        }
    }

    /// <summary>Circular progress ring (timer bubble).</summary>
    public sealed class RingProgress : FrameworkElement
    {
        private double _progress;
        public double Progress { get => _progress; set { _progress = Math.Max(0, Math.Min(1, value)); InvalidateVisual(); } }
        public Brush Brush { get; set; } = Brushes.Orange;
        public double Thickness { get; set; } = 2.5;

        public RingProgress() { IsHitTestVisible = false; }

        protected override void OnRender(DrawingContext dc)
        {
            double size = Math.Min(ActualWidth, ActualHeight);
            if (size <= Thickness * 2) return;
            double r = size / 2 - Thickness / 2;
            var c = new Point(ActualWidth / 2, ActualHeight / 2);
            var track = new Pen(new SolidColorBrush(Color.FromArgb(0x40, 0xFF, 0xFF, 0xFF)), Thickness);
            dc.DrawEllipse(null, track, c, r, r);
            if (_progress <= 0) return;
            var pen = new Pen(Brush, Thickness) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
            if (_progress >= 0.999)
            {
                dc.DrawEllipse(null, pen, c, r, r);
                return;
            }
            double angle = _progress * 2 * Math.PI;
            var start = new Point(c.X, c.Y - r);
            var end = new Point(c.X + r * Math.Sin(angle), c.Y - r * Math.Cos(angle));
            var geo = new StreamGeometry();
            using (var ctx = geo.Open())
            {
                ctx.BeginFigure(start, false, false);
                ctx.ArcTo(end, new Size(r, r), 0, _progress > 0.5, SweepDirection.Clockwise, true, false);
            }
            geo.Freeze();
            dc.DrawGeometry(null, pen, geo);
        }
    }

    internal static class Fmt
    {
        public static string Clock(TimeSpan t, bool tenths = false)
        {
            if (t < TimeSpan.Zero) t = TimeSpan.Zero;
            string s = t.TotalHours >= 1
                ? string.Format(CultureInfo.InvariantCulture, "{0}:{1:00}:{2:00}", (int)t.TotalHours, t.Minutes, t.Seconds)
                : string.Format(CultureInfo.InvariantCulture, "{0}:{1:00}", t.Minutes, t.Seconds);
            if (tenths) s += "." + (t.Milliseconds / 100).ToString(CultureInfo.InvariantCulture);
            return s;
        }
    }
}
