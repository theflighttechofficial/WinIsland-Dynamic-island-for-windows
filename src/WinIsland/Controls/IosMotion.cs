using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace WinIsland.Controls
{
    /// <summary>
    /// Easing curve that follows a damped spring (like SwiftUI's .spring), for WPF timeline animations.
    /// </summary>
    public sealed class SpringEase : IEasingFunction
    {
        public double DampingRatio { get; set; } = 0.78;
        /// <summary>Natural frequency in radians per unit of normalised time. ~10 settles by t = 1.</summary>
        public double Omega { get; set; } = 11;

        public double Ease(double t)
        {
            if (t <= 0) return 0;
            if (t >= 1) return 1;
            double z = Math.Min(0.999, Math.Max(0.05, DampingRatio));
            double wd = Omega * Math.Sqrt(1 - z * z);
            double decay = Math.Exp(-z * Omega * t);
            return 1 - decay * (Math.Cos(wd * t) + z * Omega / wd * Math.Sin(wd * t));
        }
    }

    /// <summary>
    /// Apple-style "continuous corner" (squircle) rounded rectangle, ported from the figma-squircle
    /// algorithm. Pills (radius = height / 2) degrade to a perfect stadium, exactly like iOS.
    /// </summary>
    public static class Squircle
    {
        private struct Corner
        {
            public double R, P, A, B, C, D, Arc;
        }

        private static Corner Params(double radius, double smoothing, double budget)
        {
            var k = new Corner();
            if (radius <= 0) return k;
            radius = Math.Min(radius, budget);
            double p = (1 + smoothing) * radius;
            if (p > budget)
            {
                p = budget;
                smoothing = Math.Max(0, p / radius - 1);
            }
            double arcMeasure = 90 * (1 - smoothing);
            double arcSection = Math.Sin(ToRad(arcMeasure / 2)) * radius * Math.Sqrt(2);
            double alpha = (90 - arcMeasure) / 2;
            double p3ToP4 = radius * Math.Tan(ToRad(alpha / 2));
            double beta = 45 * smoothing;
            double c = p3ToP4 * Math.Cos(ToRad(beta));
            double d = c * Math.Tan(ToRad(beta));
            double b = (p - arcSection - c - d) / 3;
            double a = 2 * b;
            k.R = radius; k.P = p; k.A = a; k.B = b; k.C = c; k.D = d; k.Arc = arcSection;
            return k;
        }

        private static double ToRad(double deg) => deg * Math.PI / 180;

        /// <summary>Builds the island outline. squareTop = Notch style (top edge fused to the screen).</summary>
        public static Geometry Build(double w, double h, double radius, double smoothing, bool squareTop, double x0 = 0, double y0 = 0)
        {
            var g = new StreamGeometry();
            if (w <= 0 || h <= 0)
            {
                g.Freeze();
                return g;
            }
            double budget = Math.Min(w, h) / 2;
            var bottom = Params(radius, smoothing, budget);
            var top = squareTop ? new Corner() : bottom;

            using (var ctx = g.Open())
            {
                double x = x0 + w - top.P, y = y0;
                ctx.BeginFigure(new Point(x, y), true, true);

                // top-right
                if (top.R > 0)
                {
                    Bez(ctx, ref x, ref y, top.A, 0, top.A + top.B, 0, top.A + top.B + top.C, top.D);
                    ArcRel(ctx, ref x, ref y, top.Arc, top.Arc, top.R);
                    Bez(ctx, ref x, ref y, top.D, top.C, top.D, top.B + top.C, top.D, top.A + top.B + top.C);
                }
                else
                {
                    x = x0 + w; ctx.LineTo(new Point(x, y), true, true);
                }

                // right edge -> bottom-right
                y = y0 + h - bottom.P; ctx.LineTo(new Point(x, y), true, true);
                if (bottom.R > 0)
                {
                    Bez(ctx, ref x, ref y, 0, bottom.A, 0, bottom.A + bottom.B, -bottom.D, bottom.A + bottom.B + bottom.C);
                    ArcRel(ctx, ref x, ref y, -bottom.Arc, bottom.Arc, bottom.R);
                    Bez(ctx, ref x, ref y, -bottom.C, bottom.D, -(bottom.B + bottom.C), bottom.D, -(bottom.A + bottom.B + bottom.C), bottom.D);
                }

                // bottom edge -> bottom-left
                x = x0 + bottom.P; ctx.LineTo(new Point(x, y), true, true);
                if (bottom.R > 0)
                {
                    Bez(ctx, ref x, ref y, -bottom.A, 0, -(bottom.A + bottom.B), 0, -(bottom.A + bottom.B + bottom.C), -bottom.D);
                    ArcRel(ctx, ref x, ref y, -bottom.Arc, -bottom.Arc, bottom.R);
                    Bez(ctx, ref x, ref y, -bottom.D, -bottom.C, -bottom.D, -(bottom.B + bottom.C), -bottom.D, -(bottom.A + bottom.B + bottom.C));
                }

                // left edge -> top-left
                y = y0 + top.P; ctx.LineTo(new Point(x, y), true, true);
                if (top.R > 0)
                {
                    Bez(ctx, ref x, ref y, 0, -top.A, 0, -(top.A + top.B), top.D, -(top.A + top.B + top.C));
                    ArcRel(ctx, ref x, ref y, top.Arc, -top.Arc, top.R);
                    Bez(ctx, ref x, ref y, top.C, -top.D, top.B + top.C, -top.D, top.A + top.B + top.C, -top.D);
                }
                else
                {
                    y = y0; ctx.LineTo(new Point(x, y), true, true);
                }
            }
            g.Freeze();
            return g;
        }

        private static void Bez(StreamGeometryContext ctx, ref double x, ref double y,
            double c1x, double c1y, double c2x, double c2y, double ex, double ey)
        {
            ctx.BezierTo(new Point(x + c1x, y + c1y), new Point(x + c2x, y + c2y), new Point(x + ex, y + ey), true, true);
            x += ex;
            y += ey;
        }

        private static void ArcRel(StreamGeometryContext ctx, ref double x, ref double y, double dx, double dy, double r)
        {
            x += dx;
            y += dy;
            ctx.ArcTo(new Point(x, y), new Size(r, r), 0, false, SweepDirection.Clockwise, true, true);
        }
    }

    /// <summary>
    /// iOS-style scrolling label ("title  artist"): holds, glides at a constant speed and loops seamlessly,
    /// with soft faded edges. Does nothing when the text fits.
    /// </summary>
    public sealed class MarqueeText : Canvas
    {
        private readonly StackPanel _panel;
        private readonly TextBlock _a;
        private readonly TextBlock _b;
        private readonly TranslateTransform _shift = new TranslateTransform();
        private string _key;
        private bool _queued;

        private static readonly Brush Fade = CreateFade();

        public double TextSize { get => _a.FontSize; set { _a.FontSize = value; _b.FontSize = value; } }
        public FontWeight TitleWeight { get; set; } = FontWeights.SemiBold;
        public Brush TitleBrush { get; set; } = Brushes.White;
        public Brush SubtitleBrush { get; set; } = new SolidColorBrush(Color.FromArgb(0x99, 0xFF, 0xFF, 0xFF));
        /// <summary>Pixels per second (iOS lock screen is roughly 30).</summary>
        public double Speed { get; set; } = 30;
        public double HoldSeconds { get; set; } = 2.2;
        public double Gap { get; set; } = 42;

        public MarqueeText()
        {
            ClipToBounds = true;
            IsHitTestVisible = false;
            _a = new TextBlock { FontSize = 13 };
            _b = new TextBlock { FontSize = 13, Visibility = Visibility.Collapsed };
            _panel = new StackPanel { Orientation = Orientation.Horizontal, RenderTransform = _shift };
            _panel.Children.Add(_a);
            _panel.Children.Add(_b);
            Children.Add(_panel);
            SizeChanged += (s, e) => { if (Math.Abs(e.PreviousSize.Width - e.NewSize.Width) > 0.5) Queue(); };
            IsVisibleChanged += (s, e) => Queue();
        }

        private static Brush CreateFade()
        {
            var b = new LinearGradientBrush { StartPoint = new Point(0, 0.5), EndPoint = new Point(1, 0.5) };
            b.GradientStops.Add(new GradientStop(Colors.Transparent, 0));
            b.GradientStops.Add(new GradientStop(Colors.Black, 0.06));
            b.GradientStops.Add(new GradientStop(Colors.Black, 0.94));
            b.GradientStops.Add(new GradientStop(Colors.Transparent, 1));
            b.Freeze();
            return b;
        }

        public void Set(string title, string subtitle)
        {
            var key = (title ?? "") + "\u0001" + (subtitle ?? "");
            if (key == _key) return;
            _key = key;
            Fill(_a, title, subtitle);
            Fill(_b, title, subtitle);
            InvalidateMeasure();
            Queue();
        }

        private void Fill(TextBlock tb, string title, string subtitle)
        {
            tb.Inlines.Clear();
            tb.Inlines.Add(new System.Windows.Documents.Run(title ?? "") { FontWeight = TitleWeight, Foreground = TitleBrush });
            if (!string.IsNullOrWhiteSpace(subtitle))
                tb.Inlines.Add(new System.Windows.Documents.Run("   " + subtitle) { FontWeight = FontWeights.Normal, Foreground = SubtitleBrush });
        }

        protected override Size MeasureOverride(Size constraint)
        {
            _panel.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            double w = double.IsInfinity(constraint.Width) ? _a.DesiredSize.Width : Math.Min(constraint.Width, _a.DesiredSize.Width);
            return new Size(w, _a.DesiredSize.Height);
        }

        protected override Size ArrangeOverride(Size arrangeSize)
        {
            _panel.Arrange(new Rect(0, Math.Max(0, (arrangeSize.Height - _panel.DesiredSize.Height) / 2),
                _panel.DesiredSize.Width, _panel.DesiredSize.Height));
            return arrangeSize;
        }

        public void Queue()
        {
            if (_queued) return;
            _queued = true;
            Dispatcher.BeginInvoke(new Action(() => { _queued = false; Restart(); }), DispatcherPriority.Loaded);
        }

        public void Restart()
        {
            _shift.BeginAnimation(TranslateTransform.XProperty, null);
            _shift.X = 0;
            if (!IsVisible) return;

            _a.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            double textW = _a.DesiredSize.Width;
            if (textW <= ActualWidth + 0.5 || ActualWidth < 4)
            {
                _b.Visibility = Visibility.Collapsed;
                OpacityMask = null;
                return;
            }

            _b.Margin = new Thickness(Gap, 0, 0, 0);
            _b.Visibility = Visibility.Visible;
            OpacityMask = Fade;
            double distance = textW + Gap;
            double glide = distance / Math.Max(5, Speed);
            var anim = new DoubleAnimationUsingKeyFrames { RepeatBehavior = RepeatBehavior.Forever };
            anim.KeyFrames.Add(new DiscreteDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.Zero)));
            anim.KeyFrames.Add(new DiscreteDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(HoldSeconds))));
            anim.KeyFrames.Add(new LinearDoubleKeyFrame(-distance, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(HoldSeconds + glide))));
            _shift.BeginAnimation(TranslateTransform.XProperty, anim);
        }
    }

    /// <summary>
    /// iOS "numericText" content transition: only the characters that change roll vertically and
    /// cross-fade, everything else stays put. Uses tabular digits so numbers never jitter.
    /// </summary>
    public sealed class RollingText : StackPanel
    {
        private string _text = "";
        private Brush _brush = Brushes.White;
        private static readonly IEasingFunction InEase = new SpringEase { DampingRatio = 0.82, Omega = 12 };
        private static readonly IEasingFunction OutEase = new CubicEase { EasingMode = EasingMode.EaseIn };

        public double TextSize { get; set; } = 14;
        public FontWeight TextWeight { get; set; } = FontWeights.SemiBold;
        /// <summary>When true new digits arrive from above (countdowns), otherwise from below.</summary>
        public bool CountsDown { get; set; }

        public Brush Brush
        {
            get => _brush;
            set
            {
                _brush = value;
                foreach (UIElement cell in Children)
                    if (cell is Grid g)
                        foreach (UIElement t in g.Children)
                            if (t is TextBlock tb) tb.Foreground = value;
            }
        }

        public string Text => _text;

        public RollingText()
        {
            Orientation = Orientation.Horizontal;
            IsHitTestVisible = false;
        }

        public void SetText(string text, bool animate = true)
        {
            text = text ?? "";
            if (text == _text) return;
            string old = _text;
            _text = text;

            if (!animate || !IsVisible || old.Length == 0)
            {
                Children.Clear();
                foreach (var ch in text) Children.Add(NewCell(ch, false));
                return;
            }

            int diff = text.Length - old.Length;
            if (diff > 0)
                for (int i = 0; i < diff; i++) Children.Insert(0, NewCell(null, false));
            else if (diff < 0)
                for (int i = 0; i < -diff && Children.Count > 0; i++) Children.RemoveAt(0);

            for (int i = 0; i < text.Length && i < Children.Count; i++)
            {
                int oi = i - diff;
                char? oldChar = oi >= 0 && oi < old.Length ? old[oi] : (char?)null;
                if (oldChar.HasValue && oldChar.Value == text[i]) continue;
                Roll((Grid)Children[i], text[i]);
            }
        }

        private TextBlock NewText(char c)
        {
            var tb = new TextBlock
            {
                Text = c.ToString(),
                FontSize = TextSize,
                FontWeight = TextWeight,
                Foreground = _brush,
                RenderTransform = new TranslateTransform(),
            };
            System.Windows.Documents.Typography.SetNumeralAlignment(tb, FontNumeralAlignment.Tabular);
            return tb;
        }

        private Grid NewCell(char? c, bool animate)
        {
            var g = new Grid();
            if (c.HasValue) g.Children.Add(NewText(c.Value));
            return g;
        }

        private void Roll(Grid cell, char c)
        {
            double d = TextSize * 0.62 * (CountsDown ? -1 : 1);
            var outgoing = cell.Children.Count > 0 ? cell.Children[cell.Children.Count - 1] as TextBlock : null;
            if (outgoing != null)
            {
                var tt = (TranslateTransform)outgoing.RenderTransform;
                var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(170)) { EasingFunction = OutEase };
                fade.Completed += (s, e) => cell.Children.Remove(outgoing);
                outgoing.BeginAnimation(OpacityProperty, fade);
                tt.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(-d, TimeSpan.FromMilliseconds(200)) { EasingFunction = OutEase });
            }

            var incoming = NewText(c);
            incoming.Opacity = 0;
            cell.Children.Add(incoming);
            var itt = (TranslateTransform)incoming.RenderTransform;
            itt.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(d, 0, TimeSpan.FromMilliseconds(520)) { EasingFunction = InEase });
            incoming.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(240)) { BeginTime = TimeSpan.FromMilliseconds(40) });
        }
    }
}
