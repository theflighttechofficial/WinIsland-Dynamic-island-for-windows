using System;
using System.Collections.Generic;
using SkiaSharp;

namespace WinIsland.Morph
{
    /// <summary>Four colours the shader swirls through (c0 -> c1 -> c2 -> c3 -> c0).</summary>
    public sealed record OrbPalette(string Name, SKColor C0, SKColor C1, SKColor C2, SKColor C3);

    /// <summary>
    /// A shader look: shape weights (WA = circle, blob, flower, star; WB = duet, saturn, wave, spare circle),
    /// a palette and motion. Weights of a look should add up to 1.
    /// </summary>
    public sealed record OrbLook(string Name, float[] WA, float[] WB, OrbPalette Palette,
                                 float SpinSpeed = 0.2f, float Energy = 1f, float FixedSpin = float.NaN)
    {
        public OrbLook WithPalette(OrbPalette p) => p == null || p == Palette ? this : this with { Palette = p, Name = Name + "+" + p.Name };
    }

    public static class Palettes
    {
        public static readonly OrbPalette Duet   = new("duet",   SKColor.Parse("#FF8A5B"), SKColor.Parse("#FFC6A5"), SKColor.Parse("#8B5CF6"), SKColor.Parse("#5BC0FF"));
        public static readonly OrbPalette Saturn = new("saturn", SKColor.Parse("#E8C07D"), SKColor.Parse("#F3E3C3"), SKColor.Parse("#B5651D"), SKColor.Parse("#FFF1D6"));
        public static readonly OrbPalette Aurora = new("aurora", SKColor.Parse("#34F5C5"), SKColor.Parse("#1E90FF"), SKColor.Parse("#A855F7"), SKColor.Parse("#22D3EE"));
        public static readonly OrbPalette Ember  = new("ember",  SKColor.Parse("#FF4D2E"), SKColor.Parse("#FF9F1C"), SKColor.Parse("#FFD166"), SKColor.Parse("#9E2A2B"));
        public static readonly OrbPalette Nebula = new("nebula", SKColor.Parse("#6D28D9"), SKColor.Parse("#EC4899"), SKColor.Parse("#3B82F6"), SKColor.Parse("#F472B6"));
        public static readonly OrbPalette Ocean  = new("ocean",  SKColor.Parse("#0EA5E9"), SKColor.Parse("#14B8A6"), SKColor.Parse("#1E3A8A"), SKColor.Parse("#67E8F9"));
        public static readonly OrbPalette Moon   = new("moon",   SKColor.Parse("#9CA3AF"), SKColor.Parse("#E5E7EB"), SKColor.Parse("#6B7280"), SKColor.Parse("#D1D5DB"));

        public static IReadOnlyList<OrbPalette> All { get; } = new[] { Duet, Saturn, Aurora, Ember, Nebula, Ocean, Moon };

        public static OrbPalette ByName(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return null;
            foreach (var p in All) if (string.Equals(p.Name, name.Trim(), StringComparison.OrdinalIgnoreCase)) return p;
            return null;
        }
    }

    public static class Looks
    {
        private static float[] A(float c = 0, float b = 0, float f = 0, float s = 0) => new[] { c, b, f, s };
        private static float[] B(float d = 0, float sat = 0, float w = 0, float x = 0) => new[] { d, sat, w, x };

        public static readonly OrbLook DuetIdle   = new("duet-idle",   A(b: 1), B(),       Palettes.Duet,   0.15f, 0.8f);
        public static readonly OrbLook DuetTwin   = new("duet-twin",   A(),     B(d: 1),   Palettes.Nebula, 0.6f,  1.4f);
        public static readonly OrbLook Saturn     = new("saturn",      A(),     B(sat: 1), Palettes.Saturn, 0f,    0.6f, FixedSpin: -0.35f);
        public static readonly OrbLook Music      = new("music",       A(b: 1), B(),       Palettes.Aurora, 0.3f,  1.2f);
        public static readonly OrbLook Thinking   = new("thinking",    A(f: 1), B(),       Palettes.Nebula, 1.5f,  1.8f);
        public static readonly OrbLook Alert      = new("alert",       A(s: 1), B(),       Palettes.Ember,  0.8f,  2.0f);
        public static readonly OrbLook Call       = new("call",        A(),     B(w: 1),   Palettes.Ocean,  0.2f,  1.0f);
        public static readonly OrbLook Sleep      = new("sleep",       A(c: 1), B(),       Palettes.Moon,   0.05f, 0.3f);
        // not in the brief, needed so every state has a look
        public static readonly OrbLook Orb        = new("orb",         A(c: 1), B(),       Palettes.Ocean,  0.2f,  0.8f);
        public static readonly OrbLook LowBattery = new("low-battery", A(c: 1), B(),       Palettes.Ember,  0.1f,  0.4f);
        // calmer showcase variants of Music / Thinking
        public static readonly OrbLook AuroraBlob   = new("aurora-blob",   A(b: 1), B(), Palettes.Aurora, 0.25f, 0.8f);
        public static readonly OrbLook NebulaFlower = new("nebula-flower", A(f: 1), B(), Palettes.Nebula, 0.4f,  0.8f);

        public static IReadOnlyList<OrbLook> All { get; } = new[]
        {
            DuetIdle, DuetTwin, Saturn, Music, Thinking, Alert, Call, Sleep, Orb, LowBattery, AuroraBlob, NebulaFlower,
        };

        /// <summary>Idle showcase, one look every <c>showcaseCycleSeconds</c>.</summary>
        public static IReadOnlyList<OrbLook> Showcase { get; } = new[] { Saturn, DuetTwin, AuroraBlob, NebulaFlower };

        public static OrbLook ByName(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return null;
            foreach (var l in All) if (string.Equals(l.Name, name.Trim(), StringComparison.OrdinalIgnoreCase)) return l;
            return null;
        }

        /// <summary>Closest look for an old path-orb shape name (config rules that only give "shape").</summary>
        public static OrbLook FromShapeName(string shape) => shape?.Trim().ToLowerInvariant() switch
        {
            "blob" => Music,
            "flower" => Thinking,
            "star" => Alert,
            "wave" => Call,
            "dot" => Sleep,
            "breathe" => DuetIdle,
            null or "" => null,
            _ => Orb,
        };

        /// <summary>The look for a state. <paramref name="appLook"/> is used for AppContext.</summary>
        public static OrbLook ForState(OrbState state, OrbLook appLook) => state switch
        {
            OrbState.Notification => Alert,
            OrbState.Call => Call,
            OrbState.MediaPlaying => Music,
            OrbState.Loading => Thinking,
            OrbState.AppContext => appLook ?? Orb,
            OrbState.LowBattery => LowBattery,
            OrbState.Sleep => Sleep,
            _ => DuetIdle,
        };

        /// <summary>Showcase look for a given time since the showcase started.</summary>
        public static OrbLook ShowcaseAt(double secondsIn, double cycleSeconds)
        {
            int i = (int)Math.Floor(Math.Max(0, secondsIn) / Math.Max(1, cycleSeconds));
            return Showcase[i % Showcase.Count];
        }
    }
}
