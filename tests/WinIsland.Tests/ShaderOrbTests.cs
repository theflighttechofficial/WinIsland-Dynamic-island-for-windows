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

        [Fact]
        public void Every_look_draws_a_solid_centre_and_a_clear_corner()
        {
            var fx = Effect();
            foreach (var look in Looks.All)
            {
                var anim = new LookAnimator();
                anim.Snap(look);
                anim.Step(1 / 60f, 0.3f);
                var a = Alpha(fx, anim, 40);
                Assert.True(a[20 * 40 + 20] > 0.95f || look == Looks.DuetTwin, $"{look.Name}: centre alpha {a[20 * 40 + 20]}");
                Assert.True(a.Max() > 0.95f, $"{look.Name}: nothing solid");
                Assert.True(a[0] < 0.02f && a[39] < 0.02f && a[39 * 40] < 0.02f, $"{look.Name}: corner not clear");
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
                // solid pixels further than 0.6 half-widths from the centre
                int n = 0;
                for (int y = 0; y < 80; y++)
                    for (int x = 0; x < 80; x++)
                    {
                        double r = Math.Sqrt((x - 39.5) * (x - 39.5) + (y - 39.5) * (y - 39.5)) / 40;
                        if (r > 0.7 && a[y * 80 + x] > 0.9f) n++;
                    }
                return n;
            }
            _out.WriteLine($"solid pixels beyond r=0.7: saturn {Coverage(Looks.Saturn)}, sleep {Coverage(Looks.Sleep)}");
            Assert.True(Coverage(Looks.Saturn) > 40, "no ring");
            Assert.Equal(0, Coverage(Looks.Sleep));
        }

        [Fact]
        public void Look_switches_never_pop()
        {
            var fx = Effect();
            const int size = 40;
            float worst = 0;
            string worstPair = "";
            foreach (var from in Looks.All)
                foreach (var to in Looks.All)
                {
                    if (from == to) continue;
                    var anim = new LookAnimator();
                    anim.Snap(from);
                    for (int f = 0; f < 20; f++) anim.Step(1 / 60f, 0.4f);
                    var prev = Alpha(fx, anim, size);
                    anim.SetLook(to);
                    for (int f = 0; f < 60; f++)
                    {
                        anim.Step(1 / 60f, 0.4f);
                        var cur = Alpha(fx, anim, size);
                        for (int i = 0; i < cur.Length; i++)
                        {
                            float d = Math.Abs(cur[i] - prev[i]);
                            if (d > worst) { worst = d; worstPair = $"{from.Name} -> {to.Name}, frame {f}"; }
                        }
                        prev = cur;
                    }
                }
            _out.WriteLine($"largest per-pixel alpha change between two 60 fps frames: {worst:0.000} ({worstPair})");
            Assert.True(worst < 0.75f, $"pop of {worst:0.00} at {worstPair}");
        }

        [Fact]
        public void Uniforms_move_in_small_steps_and_spin_never_unwinds()
        {
            foreach (var from in Looks.All)
                foreach (var to in Looks.All)
                {
                    var anim = new LookAnimator();
                    anim.Snap(from);
                    for (int f = 0; f < 600; f++) anim.Step(1 / 60f, 0);   // 10 s: spin has wound up
                    anim.SetLook(to);
                    float spin = anim.Spin;
                    float[] wa = (float[])anim.WA.Clone();
                    for (int f = 0; f < 120; f++)
                    {
                        anim.Step(1 / 60f, 0);
                        Assert.InRange(Math.Abs(anim.Spin - spin), 0, 0.2f);
                        for (int i = 0; i < 4; i++) Assert.InRange(Math.Abs(anim.WA[i] - wa[i]), 0, 0.07f);
                        spin = anim.Spin;
                        anim.WA.CopyTo(wa, 0);
                    }
                }
        }

        [Fact]
        public void Blend_reaches_the_target_look()
        {
            var anim = new LookAnimator();
            anim.Snap(Looks.Saturn);
            anim.SetLook(Looks.Music);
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
            Assert.Equal(Looks.DuetTwin.WB, l.WB);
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

        /// <summary>Set ORB_SNAPSHOT_DIR to get a contact sheet of every look (and a blend strip) as PNG.</summary>
        [Fact]
        public void Snapshot_sheet_when_requested()
        {
            var dir = Environment.GetEnvironmentVariable("ORB_SNAPSHOT_DIR");
            if (string.IsNullOrEmpty(dir)) return;
            var fx = Effect();
            const int size = 120, pad = 8;
            var looks = Looks.All.ToList();
            using var sheet = SKSurface.Create(new SKImageInfo((size + pad) * looks.Count, (size + pad) * 2, SKColorType.Rgba8888, SKAlphaType.Premul));
            sheet.Canvas.Clear(SKColors.Black);
            using var cell = SKSurface.Create(new SKImageInfo(size, size, SKColorType.Rgba8888, SKAlphaType.Premul));
            for (int i = 0; i < looks.Count; i++)
            {
                var anim = new LookAnimator();
                anim.Snap(looks[i]);
                for (int f = 0; f < 90; f++) anim.Step(1 / 60f, 0.5f);
                OrbView.RenderTo(cell.Canvas, size, size, anim, fx);
                using (var img = cell.Snapshot()) sheet.Canvas.DrawImage(img, i * (size + pad), 0);
                // second row: blend from this look to the next one, 12 frames in
                anim.SetLook(looks[(i + 1) % looks.Count]);
                for (int f = 0; f < 12; f++) anim.Step(1 / 60f, 0.5f);
                OrbView.RenderTo(cell.Canvas, size, size, anim, fx);
                using (var img = cell.Snapshot()) sheet.Canvas.DrawImage(img, i * (size + pad), size + pad);
            }
            using var snap = sheet.Snapshot();
            using var data = snap.Encode(SKEncodedImageFormat.Png, 100);
            System.IO.File.WriteAllBytes(System.IO.Path.Combine(dir, "orb-looks.png"), data.ToArray());
            _out.WriteLine(string.Join(", ", looks.Select(l => l.Name)));
        }

        [Fact]
        public void Report_render_cost()
        {
            var fx = Effect();
            foreach (int size in new[] { 40, 96 })
            {
                var anim = new LookAnimator();
                anim.Snap(Looks.DuetTwin);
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
