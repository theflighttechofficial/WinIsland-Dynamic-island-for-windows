using System;
using System.Collections.Generic;
using System.Windows.Media;

namespace WinIsland.Morph
{
    /// <summary>
    /// One orb shape: a radial function r(theta, t, level) giving the radius (about 0..1.3) at each angle,
    /// plus the physics and look the orb takes on while this shape is the target.
    /// theta is in radians, 0 = right, growing clockwise on screen (WPF y points down).
    /// t is the orb's own clock in seconds (already scaled by Energy). level is 0..1 (audio / activity).
    /// </summary>
    public sealed record OrbShape(
        string Name,
        Func<double, double, double, double> R,
        double Aspect = 1.0,
        double Stiffness = 120,
        double Damping = 14,
        double Spin = 0,
        double Energy = 1.0,
        Color Tint = default)
    {
        /// <summary>Tint to use when none was given: neutral white.</summary>
        public Color EffectiveTint => Tint.A == 0 ? Colors.White : Tint;
    }

    public static class ShapeLibrary
    {
        private const double TwoPi = 2 * Math.PI;

        /// <summary>Superellipse |cos|^n + |sin|^n = r^-n. n = 2 is a circle, 4 an iOS-like squircle.</summary>
        public static double Superellipse(double th, double n) =>
            Math.Pow(Math.Pow(Math.Abs(Math.Cos(th)), n) + Math.Pow(Math.Abs(Math.Sin(th)), n), -1.0 / n);

        /// <summary>Regular polygon with <paramref name="sides"/> sides, a corner at theta = 0, circumradius 1.
        /// Corners are clipped at <paramref name="cornerCap"/> so the spline rounds them.</summary>
        public static double Polygon(double th, int sides, double cornerCap)
        {
            double seg = TwoPi / sides;
            double phi = th % seg;
            if (phi < 0) phi += seg;
            double apothem = Math.Cos(Math.PI / sides);
            double r = apothem / Math.Cos(phi - seg / 2);
            return Math.Min(r, cornerCap);
        }

        private static Color Rgb(byte r, byte g, byte b) => Color.FromRgb(r, g, b);

        public static readonly OrbShape Circle = new("circle", (th, t, l) => 1.0,
            Tint: Rgb(0xE5, 0xE5, 0xEA));

        /// <summary>Small, nearly still circle for Sleep.</summary>
        public static readonly OrbShape Dot = new("dot", (th, t, l) => 0.62 + 0.015 * Math.Sin(t * 0.8),
            Stiffness: 30, Damping: 11, Energy: 0.3, Tint: Rgb(0x63, 0x63, 0x66));

        public static readonly OrbShape Breathe = new("breathe", (th, t, l) => 0.92 + 0.05 * Math.Sin(t * 1.2),
            Stiffness: 40, Damping: 10, Energy: 0.6, Tint: Rgb(0x8E, 0x8E, 0x93));

        public static readonly OrbShape Squircle = new("squircle", (th, t, l) => Superellipse(th, 4) * 0.9,
            Tint: Rgb(0x0A, 0x84, 0xFF));

        public static readonly OrbShape Flower = new("flower", (th, t, l) => 0.85 + 0.15 * Math.Cos(5 * th),
            Spin: 1.5, Energy: 1.6, Tint: Rgb(0x5E, 0x5C, 0xE6));

        public static readonly OrbShape Star = new("star",
            (th, t, l) => 0.7 + 0.45 * Math.Pow(Math.Abs(Math.Cos(3 * th)), 6),
            Stiffness: 260, Damping: 9, Energy: 1.4, Tint: Rgb(0xFF, 0xD6, 0x0A));

        public static readonly OrbShape Wave = new("wave", (th, t, l) => 0.95 + 0.06 * Math.Sin(12 * th - t * 6),
            Energy: 0.8, Tint: Rgb(0x30, 0xD1, 0x58));

        public static readonly OrbShape Blob = new("blob", (th, t, l) =>
            0.85 + (0.06 + 0.18 * l) * Math.Sin(3 * th + t * 1.7) + 0.05 * Math.Sin(5 * th - t * 2.3),
            Tint: Rgb(0xFF, 0x37, 0x5F));

        /// <summary>Water drop: round body, tip at the top (theta = -pi/2), slowly sagging.</summary>
        public static readonly OrbShape Droplet = new("droplet", (th, t, l) =>
            0.8 + (0.32 + 0.03 * Math.Sin(t * 0.9)) * Math.Pow((1 - Math.Sin(th)) / 2, 6),
            Stiffness: 50, Damping: 14, Energy: 0.5, Tint: Rgb(0xFF, 0x45, 0x3A));

        /// <summary>Rounded play triangle pointing right.</summary>
        public static readonly OrbShape Play = new("play", (th, t, l) => Polygon(th, 3, 1.05) * 1.02,
            Tint: Rgb(0xFF, 0x45, 0x3A));

        public static readonly OrbShape Pill = new("pill", (th, t, l) => Superellipse(th, 6), Aspect: 3.2,
            Tint: Rgb(0xE5, 0xE5, 0xEA));

        public static IReadOnlyList<OrbShape> All { get; } = new[]
        {
            Circle, Dot, Breathe, Squircle, Flower, Star, Wave, Blob, Droplet, Play, Pill,
        };

        private static readonly Dictionary<string, OrbShape> ByNameMap = BuildMap();

        private static Dictionary<string, OrbShape> BuildMap()
        {
            var map = new Dictionary<string, OrbShape>(StringComparer.OrdinalIgnoreCase);
            foreach (var s in All) map[s.Name] = s;
            return map;
        }

        /// <summary>Looks a shape up by name (case-insensitive). Returns null when unknown.</summary>
        public static OrbShape ByName(string name) =>
            name != null && ByNameMap.TryGetValue(name.Trim(), out var s) ? s : null;
    }
}
