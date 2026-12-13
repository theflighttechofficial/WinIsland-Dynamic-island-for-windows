using System;
using System.Collections.Generic;
using System.Linq;
using WinIsland.Morph;
using Xunit;

namespace WinIsland.Tests
{
    public class OrbStateMachineTests
    {
        private DateTime _now = new(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);
        private OrbStateMachine Make() => new(() => _now);

        [Fact]
        public void Defaults_to_idle_and_fires_once_on_first_evaluate()
        {
            var m = Make();
            var seen = new List<OrbState>();
            m.Changed += (s, _) => seen.Add(s);
            m.Evaluate();
            m.Evaluate();
            Assert.Equal(new[] { OrbState.Idle }, seen);
            Assert.Same(ShapeLibrary.Breathe, m.CurrentShape);
        }

        [Fact]
        public void Highest_priority_wins_and_falls_back_when_cleared()
        {
            var m = Make();
            m.Set(OrbState.AppContext);
            m.Set(OrbState.MediaPlaying);
            m.Set(OrbState.LowBattery);
            Assert.Equal(OrbState.MediaPlaying, m.Current);

            m.Set(OrbState.Call);
            Assert.Equal(OrbState.Call, m.Current);

            m.Clear(OrbState.Call);
            Assert.Equal(OrbState.MediaPlaying, m.Current);
            m.Clear(OrbState.MediaPlaying);
            Assert.Equal(OrbState.AppContext, m.Current);
            m.Clear(OrbState.AppContext);
            Assert.Equal(OrbState.LowBattery, m.Current);
            m.ClearAll();
            Assert.Equal(OrbState.Idle, m.Current);
        }

        [Fact]
        public void Priority_order_matches_spec()
        {
            var expected = new[]
            {
                OrbState.Notification, OrbState.Call, OrbState.MediaPlaying, OrbState.Loading,
                OrbState.AppContext, OrbState.LowBattery, OrbState.Idle, OrbState.Sleep,
            };
            var m = Make();
            foreach (var s in expected) m.Set(s);
            foreach (var s in expected)
            {
                Assert.Equal(s, m.Current);
                m.Clear(s);
            }
        }

        [Fact]
        public void Sleep_beats_the_empty_default()
        {
            var m = Make();
            m.Set(OrbState.Sleep);
            Assert.Equal(OrbState.Sleep, m.Current);
        }

        [Fact]
        public void Transient_state_expires_and_falls_back()
        {
            var m = Make();
            m.Set(OrbState.MediaPlaying);
            m.Set(OrbState.Notification, TimeSpan.FromSeconds(2.5));
            Assert.Equal(OrbState.Notification, m.Current);

            _now += TimeSpan.FromSeconds(2.4);
            m.Evaluate();
            Assert.Equal(OrbState.Notification, m.Current);

            _now += TimeSpan.FromSeconds(0.2);
            m.Evaluate();
            Assert.Equal(OrbState.MediaPlaying, m.Current);
            Assert.False(m.IsActive(OrbState.Notification));
        }

        [Fact]
        public void Setting_a_transient_again_extends_it()
        {
            var m = Make();
            m.Set(OrbState.Notification, TimeSpan.FromSeconds(2.5));
            _now += TimeSpan.FromSeconds(2);
            m.Set(OrbState.Notification, TimeSpan.FromSeconds(2.5));
            _now += TimeSpan.FromSeconds(2);
            m.Evaluate();
            Assert.Equal(OrbState.Notification, m.Current);
        }

        [Fact]
        public void App_shape_change_remorphs_only_while_app_context_shows()
        {
            var m = Make();
            m.Set(OrbState.AppContext);
            OrbShape last = null;
            m.Changed += (_, shape) => last = shape;

            m.AppShape = ShapeLibrary.Play;
            Assert.Same(ShapeLibrary.Play, last);

            m.Set(OrbState.MediaPlaying);
            last = null;
            m.AppShape = ShapeLibrary.Squircle;
            Assert.Null(last);
            m.Clear(OrbState.MediaPlaying);
            Assert.Same(ShapeLibrary.Squircle, last);
        }
    }

    public class MorphEngineTests
    {
        public static IEnumerable<object[]> StaticShapes() => new[]
        {
            ShapeLibrary.Circle, ShapeLibrary.Squircle, ShapeLibrary.Star, ShapeLibrary.Play,
            ShapeLibrary.Pill, ShapeLibrary.Droplet, ShapeLibrary.Dot,
        }.Select(s => new object[] { s.Name });

        private static double RelError(MorphEngine e)
        {
            double m = 0;
            for (int i = 0; i < MorphEngine.N; i++)
                m = Math.Max(m, Math.Abs(e.Radius(i) - e.Goal(i)) / Math.Max(1e-6, Math.Abs(e.Goal(i))));
            return m;
        }

        [Theory]
        [MemberData(nameof(StaticShapes))]
        public void Settles_within_1_percent_in_under_1_5_s_from_every_start(string targetName)
        {
            var target = ShapeLibrary.ByName(targetName);
            foreach (var start in ShapeLibrary.All)
            {
                var e = new MorphEngine();
                e.SetTarget(start);
                e.Snap();
                for (int f = 0; f < 30; f++) e.Step(1 / 60.0);   // let animated starts move

                e.SetTarget(target);
                double settledAt = double.NaN;
                for (int f = 1; f <= 90; f++)                    // 1.5 s at 60 fps
                {
                    e.Step(1 / 60.0);
                    for (int i = 0; i < MorphEngine.N; i++)
                        Assert.False(double.IsNaN(e.Radius(i)), $"NaN {start.Name}->{target.Name}");
                    if (double.IsNaN(settledAt) && RelError(e) < 0.01 &&
                        Math.Abs(e.Aspect - target.Aspect) / target.Aspect < 0.01)
                        settledAt = f / 60.0;
                }
                Assert.True(RelError(e) < 0.01, $"{start.Name}->{target.Name}: error {RelError(e):P2} after 1.5 s");
                Assert.True(Math.Abs(e.Aspect - target.Aspect) / target.Aspect < 0.01,
                    $"{start.Name}->{target.Name}: aspect {e.Aspect:0.000} vs {target.Aspect}");
                Assert.False(double.IsNaN(settledAt));
            }
        }

        [Fact]
        public void Motion_is_frame_rate_independent()
        {
            double[] Run(double fps)
            {
                var e = new MorphEngine();
                e.SetTarget(ShapeLibrary.Circle);
                e.Snap();
                e.SetTarget(ShapeLibrary.Star);
                int frames = (int)Math.Round(0.3 * fps);
                for (int f = 0; f < frames; f++) e.Step(1 / fps);
                return Enumerable.Range(0, MorphEngine.N).Select(e.Radius).ToArray();
            }

            var a = Run(30);
            var b = Run(144);
            for (int i = 0; i < a.Length; i++) Assert.InRange(Math.Abs(a[i] - b[i]), 0, 0.01);
        }

        [Fact]
        public void Changing_target_never_jumps_a_radius()
        {
            var e = new MorphEngine();
            e.SetTarget(ShapeLibrary.Circle);
            e.Snap();
            var before = Enumerable.Range(0, MorphEngine.N).Select(e.Radius).ToArray();
            e.SetTarget(ShapeLibrary.Star);
            e.Step(1 / 60.0);
            for (int i = 0; i < MorphEngine.N; i++)
                Assert.InRange(Math.Abs(e.Radius(i) - before[i]), 0, 0.05);
        }

        [Fact]
        public void Non_spinning_shape_stays_upright_after_a_spinning_one()
        {
            var e = new MorphEngine();
            e.SetTarget(ShapeLibrary.Flower);
            for (int f = 0; f < 200; f++) e.Step(1 / 60.0);
            e.SetTarget(ShapeLibrary.Droplet);
            for (int f = 0; f < 120; f++) e.Step(1 / 60.0);
            for (int i = 0; i < MorphEngine.N; i++)
            {
                double th = i * 2 * Math.PI / MorphEngine.N;
                Assert.Equal(ShapeLibrary.Droplet.R(th, e.Time, e.Level), e.Goal(i), 6);
            }
        }

        [Fact]
        public void Bad_shape_function_cannot_produce_nan()
        {
            var bad = new OrbShape("bad", (th, t, l) => th > 3 ? double.NaN : 1 / 0.0);
            var e = new MorphEngine();
            e.SetTarget(bad);
            for (int f = 0; f < 120; f++) e.Step(1 / 60.0);
            for (int i = 0; i < MorphEngine.N; i++)
            {
                Assert.False(double.IsNaN(e.Radius(i)));
                Assert.False(double.IsInfinity(e.Radius(i)));
            }
        }

        [Fact]
        public void Level_smoothing_has_fast_attack_and_slow_release()
        {
            var e = new MorphEngine();
            e.TargetLevel = 1;
            for (int f = 0; f < 6; f++) e.Step(1 / 60.0);
            Assert.True(e.Level > 0.95, $"attack too slow: {e.Level}");
            e.TargetLevel = 0;
            for (int f = 0; f < 6; f++) e.Step(1 / 60.0);
            Assert.True(e.Level > 0.5, $"release too fast: {e.Level}");
        }

        [Fact]
        public void Shape_lookup_by_name_is_case_insensitive()
        {
            Assert.Same(ShapeLibrary.Squircle, ShapeLibrary.ByName("Squircle"));
            Assert.Same(ShapeLibrary.Blob, ShapeLibrary.ByName(" blob "));
            Assert.Null(ShapeLibrary.ByName("nope"));
        }
    }
}
