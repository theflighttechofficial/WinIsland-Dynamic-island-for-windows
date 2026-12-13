using System;
using System.Collections.Generic;
using System.Linq;
using SkiaSharp;

namespace WinIsland.Morph
{
    /// <summary>Shapes the shader can draw. The numbers are the shader's shape indexes: keep them in sync.</summary>
    public enum OrbIcon
    {
        Circle = 0, Blob = 1, Flower = 2, Star = 3, Duet = 4, Saturn = 5, Wave = 6,
        Heart = 7, Note = 8, Bolt = 9, Moon = 10, Cloud = 11, Play = 12, Check = 13,
        Sparkle = 14, Drop = 15, Bubble = 16,
    }

    public static class OrbIcons
    {
        public static IReadOnlyList<OrbIcon> All { get; } = (OrbIcon[])Enum.GetValues(typeof(OrbIcon));

        /// <summary>The recognisable pictures (as opposed to the abstract shapes).</summary>
        public static IReadOnlyList<OrbIcon> Pictures { get; } = new[]
        {
            OrbIcon.Heart, OrbIcon.Note, OrbIcon.Bolt, OrbIcon.Moon, OrbIcon.Cloud, OrbIcon.Play,
            OrbIcon.Check, OrbIcon.Sparkle, OrbIcon.Drop, OrbIcon.Bubble, OrbIcon.Saturn, OrbIcon.Star,
        };

        public static string Name(OrbIcon i) => i.ToString().ToLowerInvariant();

        public static OrbIcon? Parse(string name) =>
            !string.IsNullOrWhiteSpace(name) && Enum.TryParse(name.Trim(), true, out OrbIcon i) && Enum.IsDefined(typeof(OrbIcon), i)
                ? i : null;

        /// <summary>
        /// Angle an icon settles at, or NaN for shapes that keep spinning. Pictures stand upright
        /// (a tilted heart or note reads wrong); Saturn keeps its slight tilt.
        /// </summary>
        public static float RestAngle(OrbIcon i) => i switch
        {
            OrbIcon.Circle or OrbIcon.Blob or OrbIcon.Flower or OrbIcon.Star or OrbIcon.Duet or OrbIcon.Wave or OrbIcon.Sparkle => float.NaN,
            OrbIcon.Saturn => -0.35f,
            _ => 0f,
        };
    }

    /// <summary>Four colours the shader swirls through (c0 -> c1 -> c2 -> c3 -> c0).</summary>
    public sealed record OrbPalette(string Name, SKColor C0, SKColor C1, SKColor C2, SKColor C3);

    /// <summary>
    /// A look is a playlist: the orb shows each shape for about <see cref="HoldSeconds"/>, then morphs
    /// to the next one, forever. Palettes cycle along with the shapes. <see cref="Energy"/> speeds up
    /// time, spin and the playlist; <see cref="SpinSpeed"/> is the spin of shapes that spin.
    /// </summary>
    public sealed record OrbLook(string Name, OrbIcon[] Shapes, OrbPalette[] Palettes,
                                 float HoldSeconds = 2.2f, float SpinSpeed = 0.3f, float Energy = 1f)
    {
        public OrbPalette Palette => Palettes[0];

        public OrbLook WithPalette(OrbPalette p) =>
            p == null ? this : this with { Palettes = new[] { p }, Name = Name + "+" + p.Name };

        public OrbLook WithShapes(IEnumerable<OrbIcon> shapes)
        {
            var list = shapes?.ToArray();
            return list == null || list.Length == 0 ? this : this with { Shapes = list, Name = Name + "*" };
        }

        /// <summary>The same look held on one shape (debug panel "pin").</summary>
        public OrbLook Pinned(OrbIcon icon) => this with { Shapes = new[] { icon }, Name = Name + "@" + OrbIcons.Name(icon) };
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
        private static OrbIcon[] S(params OrbIcon[] s) => s;
        private static OrbPalette[] P(params OrbPalette[] p) => p;

        public static readonly OrbLook DuetIdle = new("duet-idle",
            S(OrbIcon.Duet, OrbIcon.Heart, OrbIcon.Sparkle, OrbIcon.Moon, OrbIcon.Cloud, OrbIcon.Flower, OrbIcon.Saturn,
              OrbIcon.Blob, OrbIcon.Star, OrbIcon.Bubble, OrbIcon.Drop, OrbIcon.Note),
            P(Palettes.Duet, Palettes.Aurora, Palettes.Nebula, Palettes.Ocean, Palettes.Saturn), 2.4f, 0.15f, 0.8f);

        public static readonly OrbLook DuetTwin = new("duet-twin",
            S(OrbIcon.Duet, OrbIcon.Bolt, OrbIcon.Check, OrbIcon.Sparkle, OrbIcon.Bubble, OrbIcon.Star),
            P(Palettes.Nebula, Palettes.Duet), 2.2f, 0.6f, 1.3f);

        public static readonly OrbLook Saturn = new("saturn",
            S(OrbIcon.Saturn, OrbIcon.Moon, OrbIcon.Sparkle, OrbIcon.Star),
            P(Palettes.Saturn, Palettes.Moon), 3.0f, 0.1f, 0.6f);

        public static readonly OrbLook Music = new("music",
            S(OrbIcon.Note, OrbIcon.Blob, OrbIcon.Heart, OrbIcon.Play, OrbIcon.Wave, OrbIcon.Sparkle),
            P(Palettes.Aurora, Palettes.Nebula, Palettes.Duet), 1.6f, 0.3f, 1.2f);

        public static readonly OrbLook Thinking = new("thinking",
            S(OrbIcon.Flower, OrbIcon.Sparkle, OrbIcon.Bolt, OrbIcon.Star, OrbIcon.Cloud),
            P(Palettes.Nebula, Palettes.Aurora), 1.2f, 1.5f, 1.8f);

        public static readonly OrbLook Alert = new("alert",
            S(OrbIcon.Star, OrbIcon.Sparkle),
            P(Palettes.Ember), 1.0f, 0.8f, 2.0f);

        public static readonly OrbLook Call = new("call",
            S(OrbIcon.Wave, OrbIcon.Bubble, OrbIcon.Heart),
            P(Palettes.Ocean), 2.0f, 0.2f, 1.0f);

        public static readonly OrbLook Sleep = new("sleep",
            S(OrbIcon.Moon, OrbIcon.Cloud, OrbIcon.Circle),
            P(Palettes.Moon), 5.0f, 0.05f, 0.3f);

        public static readonly OrbLook Orb = new("orb",
            S(OrbIcon.Circle, OrbIcon.Sparkle, OrbIcon.Blob, OrbIcon.Drop),
            P(Palettes.Ocean, Palettes.Aurora), 2.4f, 0.2f, 0.8f);

        public static readonly OrbLook LowBattery = new("low-battery",
            S(OrbIcon.Drop, OrbIcon.Bolt, OrbIcon.Circle),
            P(Palettes.Ember), 2.5f, 0.1f, 0.5f);

        public static readonly OrbLook AuroraBlob = new("aurora-blob",
            S(OrbIcon.Blob, OrbIcon.Heart, OrbIcon.Cloud), P(Palettes.Aurora), 2.4f, 0.25f, 0.8f);

        public static readonly OrbLook NebulaFlower = new("nebula-flower",
            S(OrbIcon.Flower, OrbIcon.Sparkle, OrbIcon.Star), P(Palettes.Nebula), 2.4f, 0.4f, 0.8f);

        /// <summary>Every shape and picture, every palette.</summary>
        public static readonly OrbLook Icons = new("icons",
            ((OrbIcon[])Enum.GetValues(typeof(OrbIcon))).ToArray(),
            P(Palettes.Duet, Palettes.Aurora, Palettes.Nebula, Palettes.Ember, Palettes.Ocean, Palettes.Saturn), 1.8f, 0.3f, 1.0f);

        public static IReadOnlyList<OrbLook> All { get; } = new[]
        {
            DuetIdle, DuetTwin, Saturn, Music, Thinking, Alert, Call, Sleep, Orb, LowBattery, AuroraBlob, NebulaFlower, Icons,
        };

        /// <summary>Long-idle showcase, one look every <c>showcaseCycleSeconds</c>.</summary>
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
            "play" => Music,
            "droplet" => LowBattery,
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
