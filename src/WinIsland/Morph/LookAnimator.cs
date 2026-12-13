using System;
using SkiaSharp;

namespace WinIsland.Morph
{
    /// <summary>
    /// Blends the shader uniforms toward the target look, frame-rate independently (exponential easing
    /// per second). Weights, palette, energy and spin all move continuously, so no switch ever pops.
    /// Colours are kept as floats so blends do not stall on byte rounding. No allocations in Step.
    /// </summary>
    public sealed class LookAnimator
    {
        private const float TwoPi = MathF.PI * 2;

        public readonly float[] WA = { 0, 1, 0, 0 };
        public readonly float[] WB = { 0, 0, 0, 0 };
        /// <summary>Palette as 4 x (r, g, b, 1) in 0..1, ready for the c0..c3 uniforms.</summary>
        public readonly float[][] Pal = { new float[4], new float[4], new float[4], new float[4] };

        public float Spin, Energy = 1, Level, Time;
        private float _spinVel;
        private const float SpinOmega = 4f;   // 1/s, critically damped spring toward a fixed angle

        /// <summary>Shape blend rate (1/s); 4 gives about 0.75 s to blend.</summary>
        public float ShapeRate { get; set; } = 4f;
        /// <summary>Colour blend rate (1/s); a bit slower than the shape.</summary>
        public float ColorRate { get; set; } = 2.5f;

        public OrbLook Target { get; private set; }

        public LookAnimator() { Snap(Looks.DuetIdle); }

        public void SetLook(OrbLook look)
        {
            if (look != null) Target = look;
        }

        public void Snap(OrbLook look)
        {
            Target = look ?? Looks.DuetIdle;
            Target.WA.CopyTo(WA, 0);
            Target.WB.CopyTo(WB, 0);
            SetPalette(Target.Palette, 1);
            Energy = Target.Energy;
            if (!float.IsNaN(Target.FixedSpin)) { Spin = Target.FixedSpin; _spinVel = 0; }
            else _spinVel = Target.SpinSpeed * Target.Energy;
        }

        private static float Ease(float dt, float rate) => 1f - MathF.Exp(-dt * rate);

        public void Step(float dt, float rawLevel)
        {
            if (!(dt > 0)) return;
            dt = MathF.Min(dt, 1f / 30f);
            if (float.IsNaN(rawLevel)) rawLevel = 0;
            rawLevel = Math.Clamp(rawLevel, 0f, 1f);

            float k = Ease(dt, ShapeRate);
            var t = Target;
            for (int i = 0; i < 4; i++)
            {
                WA[i] += (t.WA[i] - WA[i]) * k;
                WB[i] += (t.WB[i] - WB[i]) * k;
            }
            SetPalette(t.Palette, Ease(dt, ColorRate));
            Energy += (t.Energy - Energy) * k;
            Level += (rawLevel - Level) * (rawLevel > Level ? Ease(dt, 25f) : Ease(dt, 4f)); // fast attack, slow release
            Time += dt * Energy;

            // Spin keeps its velocity across switches: a spinning look eases to its own speed, a fixed
            // look is a critically damped spring to the nearest equivalent angle (never unwinds turns).
            if (float.IsNaN(t.FixedSpin))
            {
                _spinVel += (t.SpinSpeed * Energy - _spinVel) * Ease(dt, 3f);
            }
            else
            {
                float goal = t.FixedSpin + TwoPi * MathF.Round((Spin - t.FixedSpin) / TwoPi);
                _spinVel += (SpinOmega * SpinOmega * (goal - Spin) - 2 * SpinOmega * _spinVel) * dt;
            }
            Spin += _spinVel * dt;
            if (Spin > 1000 * TwoPi) Spin -= 1000 * TwoPi;        // keep float precision; whole turns are invisible
            else if (Spin < -1000 * TwoPi) Spin += 1000 * TwoPi;
        }

        private void SetPalette(OrbPalette p, float k)
        {
            Mix(Pal[0], p.C0, k);
            Mix(Pal[1], p.C1, k);
            Mix(Pal[2], p.C2, k);
            Mix(Pal[3], p.C3, k);
        }

        private static void Mix(float[] c, SKColor to, float k)
        {
            c[0] += (to.Red / 255f - c[0]) * k;
            c[1] += (to.Green / 255f - c[1]) * k;
            c[2] += (to.Blue / 255f - c[2]) * k;
            c[3] = 1f;
        }

        /// <summary>Largest remaining difference to the target (weights and colours), for tests and the debug panel.</summary>
        public float Distance()
        {
            var t = Target;
            float m = 0;
            for (int i = 0; i < 4; i++)
            {
                m = MathF.Max(m, MathF.Abs(t.WA[i] - WA[i]));
                m = MathF.Max(m, MathF.Abs(t.WB[i] - WB[i]));
            }
            SKColor[] cs = { t.Palette.C0, t.Palette.C1, t.Palette.C2, t.Palette.C3 };
            for (int i = 0; i < 4; i++)
            {
                m = MathF.Max(m, MathF.Abs(cs[i].Red / 255f - Pal[i][0]));
                m = MathF.Max(m, MathF.Abs(cs[i].Green / 255f - Pal[i][1]));
                m = MathF.Max(m, MathF.Abs(cs[i].Blue / 255f - Pal[i][2]));
            }
            return m;
        }
    }
}
