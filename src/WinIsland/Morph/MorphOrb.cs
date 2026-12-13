using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;

namespace WinIsland.Morph
{
    /// <summary>
    /// Renders a <see cref="MorphEngine"/> as a smooth closed outline (Catmull-Rom through the N points,
    /// drawn as cubic Beziers into one reused StreamGeometry). Rendering only: what shape to show is
    /// decided by whoever calls <see cref="SetShape"/> (normally the OrbStateMachine).
    /// </summary>
    public sealed class MorphOrb : FrameworkElement, IOrbRenderer
    {
        private readonly MorphEngine _engine = new();
        private readonly Point[] _pts = new Point[MorphEngine.N];
        private readonly StreamGeometry _geo = new();
        private readonly Path _path;
        private readonly GradientStop _inner, _outer;
        private readonly OrbFrameClock _frameClock;
        private bool _snapped;

        public MorphOrb()
        {
            _inner = new GradientStop(Colors.White, 0.0);
            _outer = new GradientStop(Colors.Gray, 1.0);
            var fill = new RadialGradientBrush(new GradientStopCollection { _inner, _outer })
            {
                GradientOrigin = new Point(0.35, 0.3),
                Center = new Point(0.45, 0.42),
                RadiusX = 0.75,
                RadiusY = 0.75,
            };

            _path = new Path { Data = _geo, Fill = fill, IsHitTestVisible = false };
            AddVisualChild(_path);
            AddLogicalChild(_path);

            _frameClock = new OrbFrameClock(this, Tick);
            ApplyTint(_engine.Target, animate: false);
        }

        public MorphEngine Engine => _engine;

        public FrameworkElement Element => this;
        public double SizeFactor => 1.0;
        public double MeasuredFps => _frameClock.MeasuredFps;

        /// <summary>When false the orb stops rendering entirely (island hidden, fullscreen app in front).</summary>
        public bool Active { get => _frameClock.Active; set => _frameClock.Active = value; }

        /// <summary>Frame cap while awake.</summary>
        public int MaxFps { get => _frameClock.MaxFps; set => _frameClock.MaxFps = value; }

        /// <summary>Frame rate used in low-power mode (Sleep).</summary>
        public int LowPowerFps { get => _frameClock.LowPowerFps; set => _frameClock.LowPowerFps = value; }

        /// <summary>Low-power mode drops to <see cref="LowPowerFps"/> on a timer instead of the compositor loop.</summary>
        public bool LowPower { get => _frameClock.LowPower; set => _frameClock.LowPower = value; }

        public void Show(OrbShape shape, OrbLook look) => SetShape(shape);

        /// <summary>Audio / activity level 0..1. Smoothed inside the engine.</summary>
        public double Level
        {
            get => _engine.TargetLevel;
            set => _engine.TargetLevel = double.IsNaN(value) ? 0 : Math.Clamp(value, 0, 1);
        }

        /// <summary>Morphs to a new shape. The outline is spring-driven; the colour cross-fades over 400 ms.</summary>
        public void SetShape(OrbShape shape)
        {
            if (shape == null || ReferenceEquals(shape, _engine.Target)) return;
            _engine.SetTarget(shape);
            ApplyTint(shape, animate: _snapped);
        }

        private void ApplyTint(OrbShape shape, bool animate)
        {
            var c = shape.EffectiveTint;
            var inner = Lerp(c, Colors.White, 0.45);
            var outer = Lerp(c, Colors.Black, 0.15);
            if (!animate)
            {
                _inner.BeginAnimation(GradientStop.ColorProperty, null);
                _outer.BeginAnimation(GradientStop.ColorProperty, null);
                _inner.Color = inner;
                _outer.Color = outer;
                return;
            }
            var d = new Duration(TimeSpan.FromMilliseconds(400));
            var ease = new CubicEase { EasingMode = EasingMode.EaseInOut };
            _inner.BeginAnimation(GradientStop.ColorProperty, new ColorAnimation(inner, d) { EasingFunction = ease });
            _outer.BeginAnimation(GradientStop.ColorProperty, new ColorAnimation(outer, d) { EasingFunction = ease });
        }

        private static Color Lerp(Color a, Color b, double t) => Color.FromArgb(
            (byte)(a.A + (b.A - a.A) * t), (byte)(a.R + (b.R - a.R) * t),
            (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));

        #region Loop

        private void Tick(double dt)
        {
            if (!_snapped) { _engine.Snap(); _snapped = true; }
            _engine.Step(dt);
            Redraw();
        }

        private void Redraw()
        {
            double w = ActualWidth, h = ActualHeight;
            // fixed scale (no size pumping): radius 1.0 uses 80% of the box, peaks up to 1.25 still fit
            double baseR = 0.40 * Math.Min(w / Math.Max(1, _engine.Aspect), h);
            _engine.Fill(_pts, w / 2, h / 2, baseR);

            using (var ctx = _geo.Open())
                DrawCatmullRom(ctx, _pts);
        }

        /// <summary>Closed Catmull-Rom spline (tension 0.5) through <paramref name="p"/>, as cubic Beziers.</summary>
        private static void DrawCatmullRom(StreamGeometryContext ctx, Point[] p)
        {
            int n = p.Length;
            ctx.BeginFigure(p[0], true, true);
            for (int i = 0; i < n; i++)
            {
                Point p0 = p[(i - 1 + n) % n], p1 = p[i], p2 = p[(i + 1) % n], p3 = p[(i + 2) % n];
                var c1 = new Point(p1.X + (p2.X - p0.X) / 6, p1.Y + (p2.Y - p0.Y) / 6);
                var c2 = new Point(p2.X - (p3.X - p1.X) / 6, p2.Y - (p3.Y - p1.Y) / 6);
                ctx.BezierTo(c1, c2, p2, true, true);
            }
        }

        #endregion

        #region Visual plumbing

        protected override int VisualChildrenCount => 1;
        protected override Visual GetVisualChild(int index) => _path;

        protected override Size MeasureOverride(Size availableSize)
        {
            _path.Measure(availableSize);
            return new Size(0, 0);
        }

        protected override Size ArrangeOverride(Size finalSize)
        {
            _path.Arrange(new Rect(finalSize));
            return finalSize;
        }

        #endregion
    }
}
