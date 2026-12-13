using System;
using SkiaSharp;

namespace WinIsland.Morph
{
    /// <summary>
    /// Drives the shader uniforms so the orb never stands still. A look is a playlist: each shape is
    /// held for a moment, then the orb morphs to the next one with a lively transition:
    /// <list type="bullet">
    /// <item>the morph rides an under-damped spring, so the new shape overshoots a little and settles;</item>
    /// <item>the body squashes and stretches (scale spring kicked at the start);</item>
    /// <item>a twist impulse spins it, then pictures spring back upright while abstract shapes keep spinning.</item>
    /// </list>
    /// A new shape requested mid-morph waits for the morph to land, so only two shapes are ever blended.
    /// All motion is integrated with clamped dt; Step allocates nothing.
    /// </summary>
    public sealed class LookAnimator
    {
        private const float TwoPi = MathF.PI * 2;
        private const float MixOmega = 9f, MixZeta = 0.5f;        // ~0.8 s morph, ~16% overshoot
        private const float MaxOvershoot = 1.15f;
        private const float ScaleOmega = 11f, ScaleZeta = 0.32f;  // bouncy squash and stretch
        private const float SpinOmega = 6.5f, SpinZeta = 0.45f;   // pictures wobble back upright
        private const float SquashKick = -2.6f, TwistKick = 3.2f;   // velocity added per morph
        private const float KickSeconds = 0.15f;                    // ...spread over this time, never in one frame

        /// <summary>Palette as 4 x (r, g, b, 1) in 0..1, ready for the c0..c3 uniforms.</summary>
        public readonly float[][] Pal = { new float[4], new float[4], new float[4], new float[4] };
        /// <summary>Squash and stretch (x, y) for the iScale uniform.</summary>
        public readonly float[] Scale = { 1, 1 };

        public float Spin, Energy = 1, Level, Time;
        public OrbIcon From { get; private set; } = OrbIcon.Circle;
        public OrbIcon To { get; private set; } = OrbIcon.Circle;
        /// <summary>0 = <see cref="From"/>, 1 = <see cref="To"/>; overshoots a little while landing.</summary>
        public float Mix { get; private set; }
        public float Ring { get; private set; }
        public bool Morphing { get; private set; }

        /// <summary>Colour blend rate (1/s).</summary>
        public float ColorRate { get; set; } = 2.5f;
        /// <summary>Multiplies every hold time (debug "tempo"); 0 stops the playlist.</summary>
        public float Tempo { get; set; } = 1f;

        public OrbLook Target { get; private set; }

        private float _mixVel, _scale = 1, _scaleVel, _spinVel;
        private int _index;
        private float _hold;
        private OrbIcon? _queued;
        private OrbPalette _palette;
        private int _twistSign = 1;
        private float _kickLeft, _kickTwist;

        public LookAnimator() { Snap(Looks.DuetIdle); }

        /// <summary>Switches playlist. Same look (by name): nothing happens, the playlist keeps going.</summary>
        public void SetLook(OrbLook look)
        {
            if (look == null || (Target != null && look.Name == Target.Name)) return;
            Target = look;
            _index = 0;
            _hold = 0;
            _palette = look.Palettes[0];
            Request(look.Shapes[0]);
        }

        /// <summary>Jumps straight to a look (first show only).</summary>
        public void Snap(OrbLook look)
        {
            Target = look ?? Looks.DuetIdle;
            _index = 0;
            _hold = 0;
            From = To = Target.Shapes[0];
            Mix = 0; _mixVel = 0; Morphing = false; _queued = null;
            _palette = Target.Palettes[0];
            SetPalette(_palette, 1);
            Energy = Target.Energy;
            float rest = OrbIcons.RestAngle(From);
            if (!float.IsNaN(rest)) { Spin = rest; _spinVel = 0; }
            else _spinVel = Target.SpinSpeed * Target.Energy;
            _scale = 1; _scaleVel = 0;
            Ring = From == OrbIcon.Saturn ? 1 : 0;
            Scale[0] = Scale[1] = 1;
        }

        /// <summary>Moves to the next shape in the playlist now.</summary>
        public void Next()
        {
            var t = Target;
            _index++;
            _hold = 0;
            _palette = t.Palettes[_index % t.Palettes.Length];
            Request(t.Shapes[_index % t.Shapes.Length]);
        }

        private void Request(OrbIcon icon)
        {
            if (Morphing) { _queued = icon; return; }
            if (icon == To) return;
            To = icon;
            Morphing = true;
            _mixVel = 0;
            _kickLeft = KickSeconds;                  // squash dip + twist, eased in by Step
            _kickTwist = TwistKick * _twistSign;      // alternate twist direction for variety
            _twistSign = -_twistSign;
        }

        private static float Ease(float dt, float rate) => 1f - MathF.Exp(-dt * rate);

        public void Step(float dt, float rawLevel)
        {
            if (!(dt > 0)) return;
            dt = MathF.Min(dt, 1f / 30f);
            if (float.IsNaN(rawLevel)) rawLevel = 0;
            rawLevel = Math.Clamp(rawLevel, 0f, 1f);
            var t = Target;

            Energy += (t.Energy - Energy) * Ease(dt, 4f);
            Level += (rawLevel - Level) * (rawLevel > Level ? Ease(dt, 25f) : Ease(dt, 4f)); // fast attack, slow release
            Time += dt * Energy;
            SetPalette(_palette, Ease(dt, ColorRate));

            // playlist: hold, then morph to the next shape
            if (!Morphing && t.Shapes.Length > 1 && Tempo > 0)
            {
                _hold += dt * (0.5f + 0.5f * Energy) / Tempo;
                if (_hold >= t.HoldSeconds) Next();
            }

            // morph spring (from -> to), under-damped so the new shape lands with a pop
            if (Morphing)
            {
                _mixVel += (MixOmega * MixOmega * (1 - Mix) - 2 * MixZeta * MixOmega * _mixVel) * dt;
                Mix = MathF.Min(Mix + _mixVel * dt, MaxOvershoot);
                if (MathF.Abs(1 - Mix) < 0.01f && MathF.Abs(_mixVel) < 0.08f)
                {
                    From = To;                         // fully landed: same picture, new baseline
                    Mix = 0; _mixVel = 0; Morphing = false;
                    if (_queued is OrbIcon q) { _queued = null; Request(q); }
                }
            }

            // morph kick: constant push for KickSeconds, so velocity ramps instead of jumping
            if (_kickLeft > 0)
            {
                float k = MathF.Min(dt, _kickLeft) / KickSeconds;
                _scaleVel += SquashKick * k;
                _spinVel += _kickTwist * k;
                _kickLeft -= dt;
            }

            // squash and stretch; music adds a gentle pulse
            float scaleGoal = 1f + 0.08f * Level;
            _scaleVel += (ScaleOmega * ScaleOmega * (scaleGoal - _scale) - 2 * ScaleZeta * ScaleOmega * _scaleVel) * dt;
            _scale += _scaleVel * dt;
            float squash = Math.Clamp(_scaleVel * 0.06f, -0.18f, 0.18f);
            Scale[0] = MathF.Max(0.3f, _scale * (1 + squash));
            Scale[1] = MathF.Max(0.3f, _scale * (1 - squash));

            // spin: spinning shapes ease to their speed; pictures spring to their rest angle (nearest turn)
            float rest = OrbIcons.RestAngle(Morphing ? To : From);
            if (float.IsNaN(rest))
            {
                _spinVel += (t.SpinSpeed * Energy - _spinVel) * Ease(dt, 2f);
            }
            else
            {
                float goal = rest + TwoPi * MathF.Round((Spin - rest) / TwoPi);
                _spinVel += (SpinOmega * SpinOmega * (goal - Spin) - 2 * SpinZeta * SpinOmega * _spinVel) * dt;
            }
            Spin += _spinVel * dt;
            if (Spin > 1000 * TwoPi) Spin -= 1000 * TwoPi;        // keep float precision; whole turns are invisible
            else if (Spin < -1000 * TwoPi) Spin += 1000 * TwoPi;

            float m = Math.Clamp(Mix, 0f, 1f);
            Ring = (From == OrbIcon.Saturn ? 1 - m : 0) + (To == OrbIcon.Saturn && Morphing ? m : 0);
            if (!Morphing && From == OrbIcon.Saturn) Ring = 1;
        }

        private void SetPalette(OrbPalette p, float k)
        {
            Mix4(Pal[0], p.C0, k);
            Mix4(Pal[1], p.C1, k);
            Mix4(Pal[2], p.C2, k);
            Mix4(Pal[3], p.C3, k);
        }

        private static void Mix4(float[] c, SKColor to, float k)
        {
            c[0] += (to.Red / 255f - c[0]) * k;
            c[1] += (to.Green / 255f - c[1]) * k;
            c[2] += (to.Blue / 255f - c[2]) * k;
            c[3] = 1f;
        }

        /// <summary>How far the palette still has to blend, plus the unfinished part of a morph.</summary>
        public float Distance()
        {
            var p = _palette;
            SKColor[] cs = { p.C0, p.C1, p.C2, p.C3 };
            float m = 0;
            for (int i = 0; i < 4; i++)
            {
                m = MathF.Max(m, MathF.Abs(cs[i].Red / 255f - Pal[i][0]));
                m = MathF.Max(m, MathF.Abs(cs[i].Green / 255f - Pal[i][1]));
                m = MathF.Max(m, MathF.Abs(cs[i].Blue / 255f - Pal[i][2]));
            }
            return Morphing ? MathF.Max(m, MathF.Abs(1 - Mix)) : m;
        }
    }
}
