using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using WinIsland.Controls;

namespace WinIsland
{
    /// <summary>Spring-driven shape morphing, view selection and content cross-fades.</summary>
    public partial class IslandWindow
    {
        private const double BubbleGap = 8;

        private sealed class ViewSpec
        {
            public FrameworkElement Layer;
            public double W, H, R;
        }

        private Dictionary<string, ViewSpec> _views;
        private Spring _w, _h, _r, _shift, _bubble, _hudValue;
        private Spring[] AllSprings;
        private readonly Stopwatch _clock = Stopwatch.StartNew();
        private double _lastFrame;
        private bool _looping;

        private double _stageW = 700, _stageH = 320, _top = 8;
        private bool _notch;
        private bool _isHidden;
        private string _currentKey;
        private FrameworkElement _currentLayer;
        private string _bubbleKey;

        // state
        private bool _expanded;
        private bool _dropActive;
        private List<string> _pages = new List<string>();
        private int _pageIndex;
        private readonly List<string> _order = new List<string>();
        private bool _homeHasBrightness;
        private int _lastPageIndex;

        private void InitMorph()
        {
            _w = new Spring(126);
            _h = new Spring(36);
            _r = new Spring(18);
            _shift = new Spring(0);
            _bubble = new Spring(0, 0.002);
            _hudValue = new Spring(0, 0.001);
            _orbShow = new Spring(0, 0.002);
            AllSprings = new[] { _w, _h, _r, _shift, _bubble, _hudValue, _orbShow };

            // Each layer gets its own spring-driven fade/scale/blur state.
            foreach (var layer in IslandContent.Children.OfType<Grid>())
            {
                if (layer == IslandOrbHost) continue;   // the orb host is not a content layer
                bool row = layer.Name.StartsWith("LayerCompact") || layer == LayerIdle || layer == LayerHud || layer == LayerAlertCompact || layer == LayerUnlock;
                // compact rows grow from their centre; big views unfold downward from the pill
                layer.RenderTransformOrigin = row ? new Point(0.5, 0.5) : new Point(0.5, 0.08);
                GetAnim(layer);
            }
        }

        private double HomeHeight()
        {
            double h = _brightness != null && _brightness.IsSupported ? 212 : 186;
            h += 38;                                   // chips wrap onto a second row
            if (S.QuickActionsEnabled) h += 44;
            if (_pinnedCount > 0) h += 44;
            return h;
        }

        private void BuildViews()
        {
            double ih = Math.Max(24, S.IdleHeight);
            double iw = Math.Max(ih, S.IdleWidth);
            double cw = Math.Max(S.CompactWidth, iw + 40);
            double ew = Math.Max(300, S.ExpandedWidth);
            double er = Math.Max(8, S.ExpandedCornerRadius);
            double pill = ih / 2;
            _homeHasBrightness = _brightness != null && _brightness.IsSupported;

            _views = new Dictionary<string, ViewSpec>
            {
                ["hidden"] = new ViewSpec { Layer = null, W = iw * 0.7, H = ih * 0.7, R = ih * 0.35 },
                ["idle"] = new ViewSpec { Layer = LayerIdle, W = _idleDual ? Math.Max(iw, 196) : iw, H = ih, R = pill },
                ["compact.media"] = new ViewSpec { Layer = LayerCompactMedia, W = S.CompactShowTitle ? Math.Max(cw, S.CompactMediaWidth) : cw, H = ih, R = pill },
                ["compact.timer"] = new ViewSpec { Layer = LayerCompactTimer, W = cw, H = ih, R = pill },
                ["compact.stopwatch"] = new ViewSpec { Layer = LayerCompactStopwatch, W = cw, H = ih, R = pill },
                ["compact.shelf"] = new ViewSpec { Layer = LayerCompactShelf, W = cw, H = ih, R = pill },
                ["compact.call"] = new ViewSpec { Layer = LayerCompactCall, W = cw, H = ih, R = pill },
                ["compact.capture"] = new ViewSpec { Layer = LayerCompactCapture, W = cw + 20, H = ih, R = pill },
                ["expanded.call"] = new ViewSpec { Layer = LayerExpCall, W = ew, H = 96, R = Math.Min(er, 48) },
                ["alert.unlock"] = new ViewSpec { Layer = LayerUnlock, W = 104, H = 104, R = 40 },
                ["hud"] = new ViewSpec { Layer = LayerHud, W = cw + 50, H = ih, R = pill },
                ["alert.compact"] = new ViewSpec { Layer = LayerAlertCompact, W = cw + 80, H = ih, R = pill },
                ["alert.large"] = new ViewSpec { Layer = LayerAlertLarge, W = ew - 10, H = 82, R = Math.Min(er, 41) },
                ["expanded.media"] = new ViewSpec { Layer = LayerExpMedia, W = ew, H = 196, R = er },
                ["expanded.timer"] = new ViewSpec { Layer = LayerExpTimer, W = ew, H = 104, R = Math.Min(er, 52) },
                ["expanded.stopwatch"] = new ViewSpec { Layer = LayerExpStopwatch, W = ew, H = 104, R = Math.Min(er, 52) },
                ["expanded.home"] = new ViewSpec { Layer = LayerExpHome, W = ew, H = HomeHeight(), R = er },
                ["compact.focus"] = new ViewSpec { Layer = LayerCompactFocus, W = cw, H = ih, R = pill },
                ["expanded.focus"] = new ViewSpec { Layer = LayerExpFocus, W = ew, H = 124, R = Math.Min(er, 50) },
                ["compact.meeting"] = new ViewSpec { Layer = LayerCompactMeeting, W = Math.Max(cw, 320), H = ih, R = pill },
                ["expanded.agenda"] = new ViewSpec { Layer = LayerExpAgenda, W = ew, H = 196, R = er },
                ["expanded.mixer"] = new ViewSpec { Layer = LayerExpMixer, W = ew, H = 214, R = er },
                ["compact.captions"] = new ViewSpec { Layer = LayerCaptions, W = ew + 40, H = 66, R = 30 },
                ["expanded.camera"] = new ViewSpec { Layer = LayerExpCamera, W = ew, H = 250, R = er },
                ["expanded.clipboard"] = new ViewSpec { Layer = LayerExpClipboard, W = ew, H = 214, R = er },
                ["expanded.stats"] = new ViewSpec { Layer = LayerExpStats, W = ew, H = 124, R = Math.Min(er, 50) },
                ["expanded.shelf"] = new ViewSpec { Layer = LayerExpShelf, W = ew, H = 158, R = er },
                ["drop"] = new ViewSpec { Layer = LayerDrop, W = ew - 40, H = 120, R = er },
            };

            foreach (var v in _views.Values)
            {
                if (v.Layer == null) continue;
                v.Layer.Width = v.W;
                v.Layer.Height = v.H;
            }
            AddOrbSlot(ih);

            Bubble.Width = Bubble.Height = ih;
            Bubble.CornerRadius = _notch ? new CornerRadius(0, 0, ih / 2, ih / 2) : new CornerRadius(ih / 2);
        }

        /// <summary>Decides what the island should be showing right now and morphs to it.</summary>
        private void Update()
        {
            if (_views == null || _media == null) return;
            PumpAlerts();

            var acts = ActiveActivities();
            string key;
            bool snoozed = DateTime.UtcNow < _snoozeUntil;

            if (!S.IslandEnabled || snoozed || (S.HideInFullscreen && _fullscreen.IsFullscreen)) key = "hidden";
            else if (_dropActive) key = "drop";
            else if (_expanded)
            {
                _pages = BuildPages(acts);
                if (_pageIndex >= _pages.Count) _pageIndex = _pages.Count - 1;
                if (_pageIndex < 0) _pageIndex = 0;
                key = "expanded." + _pages[_pageIndex];
            }
            else if (_currentAlert != null) key = _currentAlert.View ?? (_currentAlert.Large ? "alert.large" : "alert.compact");
            else if (_hudActive) key = "hud";
            else if (acts.Count > 0) key = "compact." + acts[0];
            else key = S.AutoHideWhenIdle && !_hovering ? "hidden" : "idle";

            if (key == "hidden" && _expanded) _expanded = false;

            string bubble = S.SplitActivities && key.StartsWith("compact.") && acts.Count > 1 ? acts[1] : null;
            ApplyView(key, bubble);
        }

        private List<string> BuildPages(List<string> acts)
        {
            var pages = acts.Where(a => a != "shelf" && a != "capture" && a != "captions" && a != "meeting").ToList();
            if (acts.Contains("meeting") || (_calendar != null && _calendar.Upcoming(DateTime.Now, TimeSpan.FromHours(12)).Any()))
                pages.Add("agenda");
            if (_camera != null && _camera.Running) pages.Insert(0, "camera");
            pages.Add("home");
            if (S.MixerPage) pages.Add("mixer");
            if (S.StatsPage) pages.Add("stats");
            if (S.ClipboardEnabled && _clipboard != null && _clipboard.Items.Count > 0) pages.Add("clipboard");
            if (S.ShelfEnabled) pages.Add("shelf");
            return pages;
        }

        private void ApplyView(string key, string bubble)
        {
            if (!_views.TryGetValue(key, out var v)) v = _views["idle"];

            bool small = key == "idle" || key.StartsWith("compact.");
            bool hoverGrow = _hovering && S.HoverGrow && small;
            double tw = v.W + (hoverGrow ? 12 : 0);
            double th = v.H + (hoverGrow ? 3 : 0);
            double tr = v.R + (hoverGrow ? 1.5 : 0);
            if (_pressed && small)
            {
                // press "squish", released into the expand spring for an elastic pop
                tw *= 0.94;
                th *= 0.9;
                tr *= 0.9;
            }

            // Growing uses the (slightly bouncy) preset; shrinking settles faster with less overshoot,
            // the way the iPhone island and macOS notch apps feel.
            bool growing = tw * th > _w.Target * _h.Target + 1;
            SetShapeSpring(growing);
            _w.SetTarget(tw);
            _h.SetTarget(th);
            _r.SetTarget(tr);
            _orbShow.SetTarget(OrbShownFor(key) ? 1 : 0);

            bool hidden = key == "hidden";
            if (hidden != _isHidden)
            {
                _isHidden = hidden;
                Stage.BeginAnimation(OpacityProperty, new DoubleAnimation(hidden ? 0 : 1, TimeSpan.FromMilliseconds(hidden ? 180 : 260)));
                Stage.IsHitTestVisible = !hidden;
            }

            // Paging between expanded views slides sideways, like swiping between iOS widgets.
            int slide = 0;
            if (key.StartsWith("expanded.") && _currentKey != null && _currentKey.StartsWith("expanded.") && key != _currentKey)
                slide = _pageIndex > _lastPageIndex ? 1 : -1;
            _lastPageIndex = _pageIndex;
            ShowLayer(v.Layer, slide);

            if (key != _currentKey)
            {
                OrbOnViewChange(_currentKey, key);
                _currentKey = key;
                if (key == "compact.media") CmMarquee.Queue();
                if (key == "expanded.media") EmMarquee.Queue();
                if (key.EndsWith(".call")) UpdateCallUI();
                if (key == "compact.capture") UpdateCaptureUI();
                if (key == "expanded.stats") { _stats.Sample(); UpdateStatsUI(); }
                if (key == "expanded.mixer") RefreshMixer();
                if (key == "expanded.agenda") UpdateAgendaUI();
                if (key.EndsWith(".focus")) UpdateFocusUI();
                if (key == "compact.meeting") { UpdateMeetingUI(); CmtTitle.Queue(); }
                if (key != "expanded.camera" && _camera != null && _camera.Running) _ = StopMirrorAsync();
                if (key == "expanded.home") UpdateHomeUI();
                if (key.EndsWith(".media")) UpdateMediaUI();
                if (key.EndsWith(".timer")) UpdateTimerUI();
                if (key.EndsWith(".stopwatch")) UpdateStopwatchUI();
                if (key.EndsWith(".shelf")) UpdateShelfUI();
                if (key == "idle") UpdateIdleUI();
            }

            _bubbleKey = bubble;
            if (bubble != null) UpdateBubbleUI();
            _bubble.SetTarget(bubble != null ? 1 : 0);
            _shift.SetTarget(bubble != null ? -(BubbleGap + S.IdleHeight) / 2 : 0);

            UpdatePageDots(key.StartsWith("expanded.") && _pages.Count > 1);
            UpdateVisualizerTimer();
            StartLoop();
        }

        /// <summary>Jumps straight to the current view without animating (first show).</summary>
        private void SnapToCurrentView()
        {
            Update();
            foreach (var sp in AllSprings) sp.Snap(sp.Target);
            ApplyLayout();
        }

        private void Expand(string page = null)
        {
            if (!S.IslandEnabled || DateTime.UtcNow < _snoozeUntil) return;
            if (_currentAlert != null) DismissAlert(false);
            _hudActive = false;
            _expanded = true;
            var acts = ActiveActivities();
            _pages = BuildPages(acts);
            // default page = whatever the compact island was showing
            _pageIndex = Math.Max(0, _pages.IndexOf(page ?? (acts.Count > 0 ? acts[0] : "home")));
            if (!_hovering)
            {
                // opened from the hotkey, tray or a timer button: close by itself if the mouse never arrives
                _collapseTimer.Interval = TimeSpan.FromMilliseconds(Math.Max(4000, S.CollapseDelayMs));
                _collapseTimer.Start();
            }
            Update();
        }

        private void Collapse()
        {
            if (!_expanded) return;
            _expanded = false;
            Update();
        }

        #region Render loop

        private void StartLoop()
        {
            if (_looping) return;
            _looping = true;
            _lastFrame = -1;
            CompositionTarget.Rendering += OnFrame;
        }

        private void SetShapeSpring(bool growing)
        {
            double k = Math.Max(40, S.SpringStiffness);
            double c = Math.Max(2, S.SpringDamping);
            if (!growing)
            {
                k *= 1.35;
                double critical = 2 * Math.Sqrt(k);
                c = Math.Max(c * Math.Sqrt(1.35), critical * 0.9);
            }
            foreach (var sp in new[] { _w, _h, _r })
            {
                sp.Stiffness = k;
                sp.Damping = c;
            }
        }

        private void OnFrame(object sender, EventArgs e)
        {
            // RenderingTime is the compositor's frame clock: smoother pacing than a stopwatch.
            double now = e is RenderingEventArgs re ? re.RenderingTime.TotalSeconds : _clock.Elapsed.TotalSeconds;
            double dt = now - _lastFrame;
            if (_lastFrame < 0) { _lastFrame = now; return; }
            if (dt < 0.001) return; // Rendering can fire more than once per frame
            _lastFrame = now;
            dt = Math.Min(dt, 1.0 / 30);

            bool moving = false;
            foreach (var sp in AllSprings) moving |= sp.Step(dt);
            foreach (var a in _layerAnims.Values)
            {
                if (a.P.AtRest && !a.Dirty) continue;
                moving |= a.P.Step(dt);
                ApplyLayerVisual(a);
            }
            ApplyLayout();

            if (!moving)
            {
                CompositionTarget.Rendering -= OnFrame;
                _looping = false;
            }
        }

        private void ApplyLayout()
        {
            double w = Math.Max(8, _w.Value);
            // Jelly: a fast horizontal stretch borrows a little height, then gives it back.
            double stretch = Math.Max(-3, Math.Min(3, _w.Velocity * 0.0018));
            double h = Math.Max(6, _h.Value + stretch);
            double r = Math.Max(0, Math.Min(_r.Value, Math.Min(w, h) / 2));
            double cx = _stageW / 2 + _shift.Value;
            double left = cx - w / 2;

            Canvas.SetLeft(Island, left);
            Canvas.SetTop(Island, _top);
            Island.Width = w;
            Island.Height = h;

            // Continuous-corner outline, shared by the fill and the content clip.
            double smooth = Math.Max(0, Math.Min(1, S.CornerSmoothing));
            var shape = Squircle.Build(w, h, r, smooth, _notch);
            IslandShape.Data = shape;
            IslandContent.Clip = shape;
            if (IslandGlow.Visibility == Visibility.Visible)
            {
                IslandGlow.Data = shape;
                IslandRim.Data = shape;
                _glowScale.CenterX = w / 2;
                _glowScale.CenterY = h / 2;
            }
            double cw = w, ch = h;
            IslandContent.Width = cw;
            IslandContent.Height = ch;
            HudBar.Value = Math.Max(0, Math.Min(1, _hudValue.Value));

            double orbShift = LayoutOrb(ch);
            foreach (UIElement child in IslandContent.Children)
            {
                if (!(child is FrameworkElement fe) || fe.Visibility != Visibility.Visible) continue;
                if (fe == IslandOrbHost) continue;
                if (fe == PageDots)
                {
                    Canvas.SetLeft(fe, (cw - fe.ActualWidth) / 2);
                    Canvas.SetTop(fe, ch - 15);
                    continue;
                }
                Canvas.SetLeft(fe, (cw - fe.Width) / 2 + (_orbLayers.Contains(fe) ? orbShift : 0));
                double top;
                if (fe.Height <= S.IdleHeight + 1)
                    top = (Math.Min(ch, fe.Height + 4) - fe.Height) / 2;   // compact rows stay in the top band
                else
                    top = Math.Max(0, (ch - fe.Height) / 2);              // big views are revealed from the top
                Canvas.SetTop(fe, top);
            }

            if (_notch)
            {
                Canvas.SetLeft(EarLeft, left - EarLeft.Width + 0.5);
                Canvas.SetTop(EarLeft, 0);
                Canvas.SetLeft(EarRight, left + w - 0.5);
                Canvas.SetTop(EarRight, 0);
            }

            double bs = Bubble.Width;
            double bubbleLeft = left + w + BubbleGap;
            double b = Math.Max(0, _bubble.Value);
            Canvas.SetLeft(Bubble, bubbleLeft);
            Canvas.SetTop(Bubble, _top);
            BubbleScale.ScaleX = BubbleScale.ScaleY = b;
            Bubble.Visibility = b > 0.01 ? Visibility.Visible : Visibility.Collapsed;

            double dotX = (b > 0.01 ? bubbleLeft + bs * b : left + w) + 8;
            Canvas.SetLeft(PrivacyDot, dotX);
            Canvas.SetTop(PrivacyDot, _top + Math.Max(24, S.IdleHeight) / 2 - PrivacyDot.Height / 2);
        }

        #endregion

        #region Content cross-fade

        private sealed class LayerAnim
        {
            public FrameworkElement El;
            public Spring P;
            public ScaleTransform Scale;
            public TranslateTransform Shift;
            public int Slide;
            public BlurEffect Blur;
            public bool Showing;
            public bool Dirty;
        }

        private readonly Dictionary<FrameworkElement, LayerAnim> _layerAnims = new Dictionary<FrameworkElement, LayerAnim>();

        private LayerAnim GetAnim(FrameworkElement el)
        {
            if (!_layerAnims.TryGetValue(el, out var a))
            {
                var st = new ScaleTransform(1, 1);
                var tt = new TranslateTransform();
                var group = new TransformGroup();
                group.Children.Add(st);
                group.Children.Add(tt);
                el.RenderTransform = group;
                a = new LayerAnim { El = el, P = new Spring(0, 0.002), Scale = st, Shift = tt };
                _layerAnims[el] = a;
            }
            return a;
        }

        private void ShowLayer(FrameworkElement next, int slide = 0)
        {
            if (_currentLayer == next) return;
            var prev = _currentLayer;
            _currentLayer = next;

            if (prev != null)
            {
                // outgoing content dissolves quickly (critically damped)
                var a = GetAnim(prev);
                a.Showing = false;
                a.Slide = -slide;
                a.P.Stiffness = 700;
                a.P.Damping = 2 * Math.Sqrt(700);
                a.P.SetTarget(0);
                a.Dirty = true;
            }
            if (next != null)
            {
                // incoming content rides a softer spring that trails the shape slightly
                var a = GetAnim(next);
                a.Showing = true;
                a.Slide = slide;
                double k = Math.Max(80, S.SpringStiffness * 0.9);
                a.P.Stiffness = k;
                a.P.Damping = 2 * 0.88 * Math.Sqrt(k);
                if (next.Visibility != Visibility.Visible) a.P.Snap(0);
                a.P.SetTarget(1);
                a.Dirty = true;
                next.Visibility = Visibility.Visible;
                ApplyLayerVisual(a);
            }
            StartLoop();
        }

        private static double Clamp01(double v) => v < 0 ? 0 : v > 1 ? 1 : v;

        private void ApplyLayerVisual(LayerAnim a)
        {
            double raw = a.P.Value;
            double p = Clamp01(raw);
            double opacity, scale, blur;
            if (a.Showing)
            {
                double q = Clamp01((p - 0.12) / 0.88);
                opacity = q * q * (3 - 2 * q);            // smoothstep
                scale = 0.84 + 0.16 * raw;                // follows the spring, including its overshoot
                blur = (1 - q) * 12;
            }
            else
            {
                opacity = p * p;
                scale = 1 + (1 - p) * 0.07;               // swells a touch while dissolving
                blur = (1 - p) * 10;
            }

            a.El.Opacity = opacity;
            if (a.Slide != 0)
            {
                // sideways page change: no zoom, just a short glide
                scale = 1;
                a.Shift.X = a.Slide * 46 * (a.Showing ? (1 - raw) : (1 - p));
            }
            else
            {
                a.Shift.X = 0;
            }
            a.Scale.ScaleX = a.Scale.ScaleY = scale;

            if (S.BlurTransitions && blur > 0.4)
            {
                if (a.Blur == null)
                {
                    a.Blur = new BlurEffect { KernelType = KernelType.Gaussian, RenderingBias = RenderingBias.Performance };
                    a.El.Effect = a.Blur;
                }
                a.Blur.Radius = blur;
            }
            else if (a.Blur != null)
            {
                a.El.Effect = null;
                a.Blur = null;
            }

            if (a.P.AtRest)
            {
                a.Dirty = false;
                if (!a.Showing && a.El != _currentLayer)
                {
                    a.El.Visibility = Visibility.Collapsed;
                    a.El.Effect = null;
                    a.Blur = null;
                }
            }
        }

        private int _dotsBuiltFor = -1;
        private int _dotsActive = -1;

        private void UpdatePageDots(bool visible)
        {
            if (visible && (_dotsBuiltFor != _pages.Count || _dotsActive != _pageIndex))
            {
                PageDots.Children.Clear();
                for (int i = 0; i < _pages.Count; i++)
                {
                    int index = i;
                    var dot = new Ellipse
                    {
                        Width = 6,
                        Height = 6,
                        Margin = new Thickness(3, 0, 3, 0),
                        Fill = Brushes.White,
                        Opacity = i == _pageIndex ? 1 : 0.32,
                        Cursor = Cursors.Hand,
                    };
                    dot.MouseLeftButtonUp += (s, e) => { _pageIndex = index; Update(); e.Handled = true; };
                    PageDots.Children.Add(dot);
                }
                _dotsBuiltFor = _pages.Count;
                _dotsActive = _pageIndex;
            }

            bool shown = PageDots.Visibility == Visibility.Visible && PageDots.Opacity > 0.5;
            if (visible && !shown)
            {
                PageDots.Visibility = Visibility.Visible;
                PageDots.BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(250)) { BeginTime = TimeSpan.FromMilliseconds(120) });
            }
            else if (!visible && PageDots.Visibility == Visibility.Visible)
            {
                var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(120));
                fade.Completed += (s, e) => { if (!_expanded) PageDots.Visibility = Visibility.Collapsed; };
                PageDots.BeginAnimation(OpacityProperty, fade);
            }
        }

        #endregion
    }
}
