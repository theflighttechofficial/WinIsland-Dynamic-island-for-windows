using System;
using System.Windows;
using SkiaSharp;
using SkiaSharp.Views.Desktop;
using SkiaSharp.Views.WPF;

namespace WinIsland.Morph
{
    /// <summary>
    /// The shader orb: draws <see cref="OrbShader"/> with Skia on the CPU (SKElement raster, transparent,
    /// at the control's real pixel size). <see cref="Anim"/> blends uniforms between looks every frame.
    /// Create it only through <see cref="TryCreate"/>, which compiles the SkSL once and reports errors.
    /// </summary>
    public sealed class OrbView : SKElement, IOrbRenderer
    {
        private static SKRuntimeEffect s_effect;
        private static string s_error;
        private static bool s_compiled;

        private readonly SKRuntimeEffectUniforms _u;
        private readonly SKPaint _paint = new() { IsAntialias = false, IsDither = true };
        private readonly OrbFrameClock _frameClock;
        private readonly float[] _resolution = new float[2];
        private bool _snapped;

        public LookAnimator Anim { get; } = new();

        /// <summary>Compiles the shader once per process. Returns null and the SkSL error text on failure.</summary>
        public static SKRuntimeEffect Compile(out string error)
        {
            if (!s_compiled)
            {
                s_compiled = true;
                s_effect = CompileSource(OrbShader.Source, out s_error);
            }
            error = s_error;
            return s_effect;
        }

        /// <summary>Compiles SkSL without caching. Never throws: a missing libSkiaSharp.dll
        /// (DllNotFoundException / TypeInitializationException) is reported like a compile error.</summary>
        public static SKRuntimeEffect CompileSource(string source, out string error)
        {
            try
            {
                var fx = SKRuntimeEffect.CreateShader(source, out error);
                if (fx == null && string.IsNullOrEmpty(error)) error = "CreateShader returned null";
                return fx;
            }
            catch (Exception ex)
            {
                error = ex.GetBaseException().GetType().Name + ": " + ex.GetBaseException().Message;
                return null;
            }
        }

        /// <summary>The shader orb, or null (with the reason) when the shader or Skia is unavailable.</summary>
        public static OrbView TryCreate(out string error)
        {
            var fx = Compile(out error);
            if (fx == null) return null;
            try { return new OrbView(fx); }
            catch (Exception ex) { error = ex.GetBaseException().Message; return null; }
        }

        private OrbView(SKRuntimeEffect effect)
        {
            _u = new SKRuntimeEffectUniforms(effect);
            IgnorePixelScaling = false;                 // render at physical pixels (DPI aware)
            IsHitTestVisible = false;
            _frameClock = new OrbFrameClock(this, Tick);
        }

        public FrameworkElement Element => this;

        /// <summary>The body has radius 0.62 of the half-box; the rest is glow and the Saturn ring.</summary>
        public double SizeFactor => 1.3;

        public double MeasuredFps => _frameClock.MeasuredFps;
        public bool Active { get => _frameClock.Active; set => _frameClock.Active = value; }
        public int MaxFps { get => _frameClock.MaxFps; set => _frameClock.MaxFps = value; }
        public int LowPowerFps { get => _frameClock.LowPowerFps; set => _frameClock.LowPowerFps = value; }
        public bool LowPower { get => _frameClock.LowPower; set => _frameClock.LowPower = value; }

        private double _level;
        public double Level
        {
            get => _level;
            set => _level = double.IsNaN(value) ? 0 : Math.Clamp(value, 0, 1);
        }

        /// <summary>Optional level source read every frame (overrides <see cref="Level"/> when set).</summary>
        public Func<float> LevelSource { get; set; }

        public void Show(OrbShape shape, OrbLook look)
        {
            if (look == null) return;
            if (!_snapped) { Anim.Snap(look); _snapped = true; }
            else Anim.SetLook(look);
        }

        private void Tick(double dt)
        {
            _snapped = true;
            float level = LevelSource != null ? LevelSource() : (float)_level;
            Anim.Step((float)dt, level);
            InvalidateVisual();
        }

        protected override void OnPaintSurface(SKPaintSurfaceEventArgs e)
        {
            var canvas = e.Surface.Canvas;
            var info = e.Info;
            canvas.Clear(SKColors.Transparent);
            if (info.Width <= 0 || info.Height <= 0) return;

            _resolution[0] = info.Width;
            _resolution[1] = info.Height;
            _u["iResolution"] = _resolution;
            _u["iTime"] = Anim.Time;
            _u["iLevel"] = Anim.Level;
            _u["iSpin"] = Anim.Spin;
            _u["iA"] = (float)Anim.From;
            _u["iB"] = (float)Anim.To;
            _u["iMix"] = Anim.Morphing ? Anim.Mix : 0f;
            _u["iRing"] = Anim.Ring;
            _u["iScale"] = Anim.Scale;
            _u["c0"] = Anim.Pal[0];
            _u["c1"] = Anim.Pal[1];
            _u["c2"] = Anim.Pal[2];
            _u["c3"] = Anim.Pal[3];

            using var shader = s_effect.ToShader(_u);
            _paint.Shader = shader;
            canvas.DrawRect(0, 0, info.Width, info.Height, _paint);
            _paint.Shader = null;
        }

        /// <summary>Renders one frame into a raster surface (tests, snapshots). Same code path as on screen.</summary>
        public static void RenderTo(SKCanvas canvas, int width, int height, LookAnimator anim, SKRuntimeEffect effect)
        {
            var u = new SKRuntimeEffectUniforms(effect)
            {
                ["iResolution"] = new float[] { width, height },
                ["iTime"] = anim.Time,
                ["iLevel"] = anim.Level,
                ["iSpin"] = anim.Spin,
                ["iA"] = (float)anim.From,
                ["iB"] = (float)anim.To,
                ["iMix"] = anim.Morphing ? anim.Mix : 0f,
                ["iRing"] = anim.Ring,
                ["iScale"] = anim.Scale,
                ["c0"] = anim.Pal[0],
                ["c1"] = anim.Pal[1],
                ["c2"] = anim.Pal[2],
                ["c3"] = anim.Pal[3],
            };
            using var shader = effect.ToShader(u);
            using var paint = new SKPaint { Shader = shader };
            canvas.Clear(SKColors.Transparent);
            canvas.DrawRect(0, 0, width, height, paint);
        }
    }
}
