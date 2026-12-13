using System;
using System.Diagnostics;
using System.Linq;
using SkiaSharp;
using WinIsland.Morph;
using Xunit;
using Xunit.Abstractions;

namespace WinIsland.Tests
{
    public class ShaderOrbTests
    {
        private readonly ITestOutputHelper _out;
        public ShaderOrbTests(ITestOutputHelper output) => _out = output;

        private static SKRuntimeEffect Effect()
        {
            var fx = OrbView.Compile(out var err);
            Assert.True(fx != null, "SkSL compile failed: " + err);
            return fx;
        }

        private static float[] Alpha(SKRuntimeEffect fx, LookAnimator anim, int size)
        {
            using var surface = SKSurface.Create(new SKImageInfo(size, size, SKColorType.Rgba8888, SKAlphaType.Premul));
            OrbView.RenderTo(surface.Canvas, size, size, anim, fx);
            using var img = surface.Snapshot();
            using var bmp = SKBitmap.FromImage(img);
            var a = new float[size * size];
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                    a[y * size + x] = bmp.GetPixel(x, y).Alpha / 255f;
            return a;
        }

        [Fact]
        public void Shader_compiles()
        {
            Effect();
        }

        [Fact]
        public void Broken_sksl_returns_null_with_the_error_text()
        {
            var fx = OrbView.CompileSource("half4 main(float2 p) { return undefinedThing; }", out var err);
            Assert.Null(fx);
            Assert.Contains("undefinedThing", err);
        }

        private static OrbLook One(OrbIcon i) => Looks.Orb.Pinned(i);

        [Fact]
        public void Every_shape_draws_something_solid_and_keeps_the_corners_clear()
        {
            var fx = Effect();
            foreach (var icon in OrbIcons.All)
            {
                var anim = new LookAnimator();
                anim.Snap(One(icon));
                anim.Step(1 / 60f, 0.3f);
                var a = Alpha(fx, anim, 40);
                int solid = a.Count(v => v > 0.95f);
                Assert.True(solid > 100, $"{icon}: only {solid} solid pixels");
                Assert.True(a[0] < 0.02f && a[39] < 0.02f && a[39 * 40] < 0.02f && a[40 * 40 - 1] < 0.02f, $"{icon}: corner not clear");
            }
        }

        [Fact]
        public void Pictures_differ_from_each_other()
        {
            // a picture that renders like another one would not be recognisable
            var fx = Effect();
            var masks = OrbIcons.Pictures.ToDictionary(i => i, i =>
            {
                var anim = new LookAnimator();
                anim.Snap(One(i));
                return Alpha(fx, anim, 48);
            });
            foreach (var x in masks)
                foreach (var y in masks)
                {
                    if (x.Key >= y.Key) continue;
                    double diff = x.Value.Zip(y.Value, (p, q) => Math.Abs(p - q)).Sum() / x.Value.Length;
                    Assert.True(diff > 0.05, $"{x.Key} and {y.Key} look alike ({diff:0.000})");
                }
        }

        [Fact]
        public void Saturn_ring_reaches_beyond_the_planet()
        {
            var fx = Effect();
            float Coverage(OrbLook l)
            {
                var anim = new LookAnimator();
                anim.Snap(l);
                var a = Alpha(fx, anim, 80);
                int n = 0;
                for (int y = 0; y < 80; y++)
                    for (int x = 0; x < 80; x++)
                    {
                        double r = Math.Sqrt((x - 39.5) * (x - 39.5) + (y - 39.5) * (y - 39.5)) / 40;
                        if (r > 0.7 && a[y * 80 + x] > 0.9f) n++;
                    }
                return n;
            }
            _out.WriteLine($"solid pixels beyond r=0.7: saturn {Coverage(One(OrbIcon.Saturn))}, circle {Coverage(One(OrbIcon.Circle))}");
            Assert.True(Coverage(One(OrbIcon.Saturn)) > 40, "no ring");
            Assert.Equal(0, Coverage(One(OrbIcon.Circle)));
        }

        [Fact]
        public void Morphs_never_pop()
        {
            var fx = Effect();
            const int size = 40;
            float worst = 0;
            string worstPair = "";
            foreach (var from in OrbIcons.All)
                foreach (var to in OrbIcons.All)
                {
                    if (from == to) continue;
                    var anim = new LookAnimator();
                    anim.Snap(One(from));
                    for (int f = 0; f < 10; f++) anim.Step(1 / 60f, 0.4f);
                    var prev = Alpha(fx, anim, size);
                    anim.SetLook(One(to));
                    for (int f = 0; f < 60; f++)
                    {
                        anim.Step(1 / 60f, 0.4f);
                        var cur = Alpha(fx, anim, size);
                        for (int i = 0; i < cur.Length; i++)
                        {
                            float d = Math.Abs(cur[i] - prev[i]);
                            if (d > worst) { worst = d; worstPair = $"{from} -> {to}, frame {f}"; }
                        }
                        prev = cur;
                    }
                }
            _out.WriteLine($"largest per-pixel alpha change between two 60 fps frames: {worst:0.000} ({worstPair})");
            Assert.True(worst < 0.8f, $"pop of {worst:0.00} at {worstPair}");
        }

        [Fact]
        public void Playlist_keeps_changing_and_every_morph_lands()
        {
            var anim = new LookAnimator();
            anim.Snap(Looks.Music);
            var seen = new System.Collections.Generic.HashSet<OrbIcon> { anim.From };
            int morphs = 0;
            bool was = false;
            for (int f = 0; f < 60 * 20; f++)              // 20 s
            {
                anim.Step(1 / 60f, 0.5f);
                if (anim.Morphing && !was) morphs++;
                was = anim.Morphing;
                if (!anim.Morphing) seen.Add(anim.From);
                Assert.InRange(anim.Mix, -0.05f, 1.16f);
                Assert.False(float.IsNaN(anim.Spin) || float.IsNaN(anim.Scale[0]) || float.IsNaN(anim.Scale[1]));
            }
            _out.WriteLine($"music playlist: {morphs} morphs in 20 s, shapes {string.Join(", ", seen)}");
            Assert.True(morphs >= 6, $"only {morphs} morphs in 20 s");
            Assert.Equal(Looks.Music.Shapes.Distinct().Count(), seen.Count);
        }

        [Fact]
        public void Pictures_come_to_rest_upright_and_spinning_shapes_keep_spinning()
        {
            var anim = new LookAnimator();
            anim.Snap(One(OrbIcon.Flower));
            for (int f = 0; f < 300; f++) anim.Step(1 / 60f, 0);
            anim.SetLook(One(OrbIcon.Heart));
            for (int f = 0; f < 180; f++) anim.Step(1 / 60f, 0);
            float off = MathF.Abs(anim.Spin - MathF.Round(anim.Spin / (2 * MathF.PI)) * 2 * MathF.PI);
            Assert.True(off < 0.02f, $"heart tilted by {off} rad");

            float before = anim.Spin;
            anim.SetLook(One(OrbIcon.Sparkle));
            for (int f = 0; f < 240; f++) anim.Step(1 / 60f, 0);
            Assert.True(MathF.Abs(anim.Spin - before) > 0.3f, "sparkle does not spin");
        }

        [Fact]
        public void Request_during_a_morph_waits_for_it_to_land()
        {
            var anim = new LookAnimator();
            anim.Snap(One(OrbIcon.Circle));
            anim.SetLook(One(OrbIcon.Heart));
            anim.Step(1 / 60f, 0);
            anim.SetLook(One(OrbIcon.Moon));
            Assert.Equal(OrbIcon.Heart, anim.To);
            for (int f = 0; f < 120 && anim.To != OrbIcon.Moon; f++) anim.Step(1 / 60f, 0);
            Assert.Equal(OrbIcon.Heart, anim.From);
            Assert.Equal(OrbIcon.Moon, anim.To);
        }

        [Fact]
        public void Palette_reaches_the_target()
        {
            var anim = new LookAnimator();
            anim.Snap(Looks.Saturn.Pinned(OrbIcon.Saturn));
            anim.SetLook(Looks.Music.Pinned(OrbIcon.Note));
            for (int f = 0; f < 180; f++) anim.Step(1 / 60f, 0);
            Assert.True(anim.Distance() < 0.01f, $"distance {anim.Distance()} after 3 s");
        }

        [Fact]
        public void Palette_override_and_lookup()
        {
            Assert.Same(Looks.Saturn, Looks.ByName("Saturn"));
            Assert.Same(Palettes.Ember, Palettes.ByName(" ember "));
            var l = Looks.DuetTwin.WithPalette(Palettes.Ocean);
            Assert.Equal(Palettes.Ocean, l.Palette);
            Assert.Same(Looks.DuetTwin.Shapes, l.Shapes);
            Assert.Equal(OrbIcon.Moon, OrbIcons.Parse("Moon"));
            Assert.Null(OrbIcons.Parse("unicorn"));
            Assert.Null(Looks.ByName("nope"));
            Assert.Same(Looks.Music, Looks.FromShapeName("blob"));
            Assert.Same(Looks.Orb, Looks.FromShapeName("squircle"));
        }

        [Fact]
        public void Showcase_cycles_every_period()
        {
            Assert.Same(Looks.Saturn, Looks.ShowcaseAt(0, 8));
            Assert.Same(Looks.DuetTwin, Looks.ShowcaseAt(8.1, 8));
            Assert.Same(Looks.AuroraBlob, Looks.ShowcaseAt(16.5, 8));
            Assert.Same(Looks.NebulaFlower, Looks.ShowcaseAt(31, 8));
            Assert.Same(Looks.Saturn, Looks.ShowcaseAt(32, 8));
        }

        /// <summary>Set ORB_SNAPSHOT_DIR to get PNGs: every shape (orb-icons.png) and a morph filmstrip (orb-morph.png).</summary>
        [Fact]
        public void Snapshot_sheet_when_requested()
        {
            var dir = Environment.GetEnvironmentVariable("ORB_SNAPSHOT_DIR");
            if (string.IsNullOrEmpty(dir)) return;
            var fx = Effect();
            const int size = 110, pad = 6;
            using var cell = SKSurface.Create(new SKImageInfo(size, size, SKColorType.Rgba8888, SKAlphaType.Premul));

            void Save(SKSurface s, string name)
            {
                using var img = s.Snapshot();
                using var data = img.Encode(SKEncodedImageFormat.Png, 100);
                System.IO.File.WriteAllBytes(System.IO.Path.Combine(dir, name), data.ToArray());
            }

            var icons = OrbIcons.All;
            int cols = 9;
            using (var sheet = SKSurface.Create(new SKImageInfo((size + pad) * cols, (size + pad) * 2, SKColorType.Rgba8888, SKAlphaType.Premul)))
            {
                sheet.Canvas.Clear(SKColors.Black);
                for (int i = 0; i < icons.Count; i++)
                {
                    var anim = new LookAnimator();
                    anim.Snap(Looks.Icons.Pinned(icons[i]).WithPalette(Palettes.All[i % Palettes.All.Count]));
                    for (int f = 0; f < 30; f++) anim.Step(1 / 60f, 0.3f);
                    OrbView.RenderTo(cell.Canvas, size, size, anim, fx);
                    using var img = cell.Snapshot();
                    sheet.Canvas.DrawImage(img, (i % cols) * (size + pad), (i / cols) * (size + pad));
                }
                Save(sheet, "orb-icons.png");
            }

            // filmstrip: the music playlist, one frame every 0.1 s for 4 s
            int frames = 40;
            using (var strip = SKSurface.Create(new SKImageInfo((size / 2 + 2) * 20, (size / 2 + 2) * 2, SKColorType.Rgba8888, SKAlphaType.Premul)))
            {
                strip.Canvas.Clear(SKColors.Black);
                var anim = new LookAnimator();
                anim.Snap(Looks.Music);
                using var small = SKSurface.Create(new SKImageInfo(size / 2, size / 2, SKColorType.Rgba8888, SKAlphaType.Premul));
                for (int i = 0; i < frames; i++)
                {
                    for (int f = 0; f < 6; f++) anim.Step(1 / 60f, 0.4f);
                    OrbView.RenderTo(small.Canvas, size / 2, size / 2, anim, fx);
                    using var img = small.Snapshot();
                    strip.Canvas.DrawImage(img, (i % 20) * (size / 2 + 2), (i / 20) * (size / 2 + 2));
                }
                Save(strip, "orb-morph.png");
            }
        }

        [Fact]
        public void Report_render_cost()
        {
            var fx = Effect();
            foreach (int size in new[] { 40, 96 })
            {
                var anim = new LookAnimator();
                anim.Snap(Looks.Icons);
                using var surface = SKSurface.Create(new SKImageInfo(size, size, SKColorType.Bgra8888, SKAlphaType.Premul));
                for (int i = 0; i < 20; i++) { anim.Step(1 / 60f, 0.5f); OrbView.RenderTo(surface.Canvas, size, size, anim, fx); }
                surface.Flush();
                var sw = Stopwatch.StartNew();
                const int frames = 300;
                for (int i = 0; i < frames; i++) { anim.Step(1 / 60f, 0.5f); OrbView.RenderTo(surface.Canvas, size, size, anim, fx); surface.Flush(); }
                double ms = sw.Elapsed.TotalMilliseconds / frames;
                _out.WriteLine($"{size} px: {ms:0.000} ms per frame -> {ms * 60 / 10:0.0}% of one core at 60 fps (shader only)");
            }
        }
    }
}
