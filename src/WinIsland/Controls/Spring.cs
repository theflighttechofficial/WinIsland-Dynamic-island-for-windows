using System;

namespace WinIsland.Controls
{
    /// <summary>
    /// Damped harmonic oscillator. This is what gives the island its "alive" morph:
    /// slightly under-damped springs overshoot a little and settle, like iOS.
    /// </summary>
    public sealed class Spring
    {
        private const double SubStep = 1.0 / 240.0;

        public double Value;
        public double Velocity;
        public double Target;
        public double Stiffness = 320;
        public double Damping = 26;
        public double Precision;
        public bool AtRest = true;

        public Spring(double initial, double precision = 0.05)
        {
            Value = Target = initial;
            Precision = precision;
        }

        public void SetTarget(double target)
        {
            if (Math.Abs(target - Target) < double.Epsilon && AtRest) return;
            Target = target;
            AtRest = false;
        }

        public void Snap(double value)
        {
            Value = Target = value;
            Velocity = 0;
            AtRest = true;
        }

        /// <summary>Advances the simulation; returns true while still moving.</summary>
        public bool Step(double dt)
        {
            if (AtRest) return false;
            int steps = Math.Max(1, (int)Math.Ceiling(dt / SubStep));
            double h = dt / steps;
            for (int i = 0; i < steps; i++)
            {
                double force = -Stiffness * (Value - Target) - Damping * Velocity;
                Velocity += force * h;   // semi-implicit Euler: stable for these stiffness ranges
                Value += Velocity * h;
            }

            if (Math.Abs(Velocity) < Precision * 10 && Math.Abs(Value - Target) < Precision)
            {
                Value = Target;
                Velocity = 0;
                AtRest = true;
                return false;
            }
            return true;
        }
    }
}
