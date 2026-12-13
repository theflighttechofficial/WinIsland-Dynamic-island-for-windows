using System;
using System.Windows;

namespace WinIsland.Morph
{
    /// <summary>
    /// Physics for the orb outline. N points sit at fixed angles; each has a radius and a velocity and is
    /// pulled toward the target shape's radius by a damped spring. Switching shapes only changes the
    /// target, so every change is a morph, never a snap. Pure maths: no WPF objects, no allocations in Step.
    /// </summary>
    public sealed class MorphEngine
    {
        public const int N = 64;

        // Springs are integrated in fixed sub-steps so the motion is the same at 15, 60 or 144 fps.
        private const double SubStep = 1.0 / 240.0;
        private const double MaxFrame = 1.0 / 30.0;     // longer gaps (stalls, sleep) are clamped
        private const double AspectStiffness = 90, AspectDamping = 16;

        private static readonly double[] Cos = new double[N];
        private static readonly double[] Sin = new double[N];
        private static readonly double[] Theta = new double[N];

        private readonly double[] _r = new double[N];
        private readonly double[] _v = new double[N];
        private readonly double[] _goal = new double[N];

        private double _aspect = 1, _aspectV;
        private double _time;

        static MorphEngine()
        {
            for (int i = 0; i < N; i++)
            {
                Theta[i] = i * 2 * Math.PI / N;
                Cos[i] = Math.Cos(Theta[i]);
                Sin[i] = Math.Sin(Theta[i]);
            }
        }

        public MorphEngine()
        {
            Array.Fill(_r, 1.0);
            Target = ShapeLibrary.Circle;
        }

        public OrbShape Target { get; private set; }

        /// <summary>Raw 0..1 level (audio peak). Smoothed into <see cref="Level"/> with fast attack, slow release.</summary>
        public double TargetLevel { get; set; }

        /// <summary>Smoothed level the shapes see.</summary>
        public double Level { get; private set; }

        /// <summary>Attack/release per 1/60 s, applied frame-rate independently.</summary>
        public double LevelAttack { get; set; } = 0.5;
        public double LevelRelease { get; set; } = 0.08;

        /// <summary>Extra speed multiplier on top of the shape's own Energy (debug / state use).</summary>
        public double EnergyScale { get; set; } = 1.0;

        public double Aspect => _aspect;
        public double Time => _time;

        public void SetTarget(OrbShape shape)
        {
            if (shape == null) return;
            Target = shape;
        }

        /// <summary>Instantly jumps to the target (first show only; never used for state changes).</summary>
        public void Snap()
        {
            ComputeGoals();
            for (int i = 0; i < N; i++) { _r[i] = _goal[i]; _v[i] = 0; }
            _aspect = Target.Aspect; _aspectV = 0;
        }

        public void Step(double dt)
        {
            if (!(dt > 0)) return;
            if (dt > MaxFrame) dt = MaxFrame;

            // level: exponential smoothing expressed per 1/60 s
            double k = TargetLevel > Level ? LevelAttack : LevelRelease;
            Level += (TargetLevel - Level) * (1 - Math.Pow(1 - k, dt * 60));

            double energy = Target.Energy * EnergyScale;
            _time += dt * energy;

            ComputeGoals();

            int steps = (int)Math.Ceiling(dt / SubStep);
            double h = dt / steps;
            double ks = Target.Stiffness, kd = Target.Damping;
            for (int s = 0; s < steps; s++)
            {
                for (int i = 0; i < N; i++)
                {
                    double a = ks * (_goal[i] - _r[i]) - kd * _v[i];
                    _v[i] += a * h;          // semi-implicit Euler
                    _r[i] += _v[i] * h;
                }
                double aa = AspectStiffness * (Target.Aspect - _aspect) - AspectDamping * _aspectV;
                _aspectV += aa * h;
                _aspect += _aspectV * h;
            }

            // a bad shape function must never poison the orb
            for (int i = 0; i < N; i++)
            {
                if (double.IsNaN(_r[i]) || double.IsInfinity(_r[i])) { _r[i] = 1; _v[i] = 0; }
            }
            if (double.IsNaN(_aspect) || double.IsInfinity(_aspect)) { _aspect = 1; _aspectV = 0; }
        }

        private void ComputeGoals()
        {
            var f = Target.R;
            // Spin belongs to the shape: a shape without spin is always drawn upright, whatever spun before.
            // A spin change makes the goal jump, but the radii are springs, so it still reads as a morph.
            double t = _time, l = Level, phase = Target.Spin * _time;
            for (int i = 0; i < N; i++)
            {
                double g = f(Theta[i] - phase, t, l);
                _goal[i] = double.IsNaN(g) || double.IsInfinity(g) ? 1.0 : Math.Clamp(g, 0.05, 1.6);
            }
        }

        public double Radius(int i) => _r[i];
        public double Goal(int i) => _goal[i];

        /// <summary>Largest |radius - goal| over all points.</summary>
        public double MaxError()
        {
            double m = 0;
            for (int i = 0; i < N; i++) m = Math.Max(m, Math.Abs(_r[i] - _goal[i]));
            return m;
        }

        /// <summary>Largest current radius (used to fit the orb in its box).</summary>
        public double MaxRadius()
        {
            double m = 0;
            for (int i = 0; i < N; i++) if (_r[i] > m) m = _r[i];
            return m;
        }

        /// <summary>Writes the N outline points into <paramref name="pts"/> (length N). No allocation.</summary>
        public void Fill(Point[] pts, double cx, double cy, double baseR)
        {
            double sx = baseR * _aspect;
            for (int i = 0; i < N; i++)
                pts[i] = new Point(cx + Cos[i] * _r[i] * sx, cy + Sin[i] * _r[i] * baseR);
        }
    }
}
