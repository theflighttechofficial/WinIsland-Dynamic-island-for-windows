using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using WinIsland.Controls;
using WinIsland.Core;
using WinIsland.Morph;

namespace WinIsland
{
    /// <summary>
    /// The context orb: wiring between the island's services, the ActivityMonitor, the OrbStateMachine,
    /// orb-config.json and the orb renderer in the pill's left cap (the Skia shader orb, or the path orb
    /// when the shader is unavailable). Signals are level-triggered: every 250 ms the wanted state set
    /// is recomputed from plain booleans, so a missed event can never leave a state stuck.
    /// </summary>
    public partial class IslandWindow
    {
        private static readonly TimeSpan OrbPulseTtl = TimeSpan.FromSeconds(2.5);
        private static readonly OrbState[] OrbSignalStates =
        {
            OrbState.Call, OrbState.MediaPlaying, OrbState.Loading, OrbState.AppContext,
            OrbState.LowBattery, OrbState.Idle, OrbState.Sleep,
        };

        private OrbConfig _orbConfig = OrbConfig.CreateDefault();
        private OrbStateMachine _orbMachine;
        private ActivityMonitor _activity;
        private IOrbRenderer _orb;
        private DispatcherTimer _orbTick;     // 250 ms: expire transients, re-sync signals, showcase
        private DispatcherTimer _orbLevel;    // 33 ms: audio peak into the orb, only while music plays
        private DispatcherTimer _orbConfigDebounce;
        private FileSystemWatcher _orbConfigWatcher;
        private Spring _orbShow;
        private readonly HashSet<FrameworkElement> _orbLayers = new();
        private double _orbSlot;

        private OrbAppRule _rule;
        private OrbShape _ruleShape;
        private OrbLook _ruleLook;
        private OrbState? _ruleState;
        private double _idleSeconds;
        private bool _orbOverride;            // the debug panel is driving the orb

        private void InitOrb()
        {
            _orbConfig = OrbConfig.Load(OrbConfig.DefaultPath, out var configError);
            if (configError != null) AppPaths.Log("Orb config: " + configError + " (using defaults)");
            foreach (var p in _orbConfig.Validate()) AppPaths.Log("Orb config: " + p);

            _orbMachine = new OrbStateMachine();
            _orbMachine.Changed += (state, shape) => RefreshOrbLook();

            _activity = new ActivityMonitor();
            _activity.ForegroundChanged += (process, title) => ApplyAppRule();
            _activity.IdleTick += s => { _idleSeconds = s; SyncOrbSignals(); };
            _activity.BusyChanged += b => SyncOrbSignals();

            _orbTick = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
            _orbTick.Tick += (s, e) => { SyncOrbSignals(); _orbMachine.Evaluate(); RefreshOrbLook(); };

            _orbLevel = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(33) };
            _orbLevel.Tick += (s, e) =>
            {
                double peak = _audio?.Peak ?? -1;
                _orb.Level = peak < 0 ? 0 : Math.Min(1, Math.Sqrt(peak) * 1.15); // sqrt: quiet passages still move
            };

            _orbConfigDebounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
            _orbConfigDebounce.Tick += (s, e) => { _orbConfigDebounce.Stop(); ReloadOrbConfig(); };
            StartOrbConfigWatcher();

            CreateOrbRenderer();
            ApplyOrbConfig();
        }

        private void DisposeOrb()
        {
            _orbTick?.Stop();
            _orbLevel?.Stop();
            _orbConfigDebounce?.Stop();
            _orbConfigWatcher?.Dispose();
            _activity?.Dispose();
            if (_orb != null) _orb.Active = false;
        }

        #region Renderer and config

        /// <summary>Puts the shader orb (or, if it cannot run, the path orb) into the orb host.</summary>
        private void CreateOrbRenderer()
        {
            if (_orb != null)
            {
                _orb.Active = false;
                IslandOrbHost.Children.Clear();
            }

            IOrbRenderer r = null;
            if (_orbConfig.UseShader)
            {
                r = OrbView.TryCreate(out var err);
                if (r == null) AppPaths.Log("Orb: shader orb unavailable, using the path orb. " + err);
            }
            r ??= new MorphOrb();
            _orb = r;
            r.Element.HorizontalAlignment = HorizontalAlignment.Stretch;
            r.Element.VerticalAlignment = VerticalAlignment.Stretch;
            IslandOrbHost.Children.Add(r.Element);
            r.Active = false;                       // LayoutOrb turns it on when the pill shows it
            r.LowPowerFps = _orbConfig.SleepFps;
            if (_orbMachine != null) ShowOrbNow();
        }

        private void StartOrbConfigWatcher()
        {
            try
            {
                _orbConfigWatcher = new FileSystemWatcher(AppPaths.DataDir)
                {
                    Filter = Path.GetFileName(OrbConfig.DefaultPath),
                    NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.Size,
                    EnableRaisingEvents = true,
                };
                FileSystemEventHandler changed = (s, e) => Dispatcher.InvokeAsync(() => { _orbConfigDebounce.Stop(); _orbConfigDebounce.Start(); });
                _orbConfigWatcher.Changed += changed;
                _orbConfigWatcher.Created += changed;
                _orbConfigWatcher.Renamed += (s, e) => changed(s, e);
            }
            catch (Exception ex)
            {
                AppPaths.Log("Orb config watcher failed: " + ex.Message);
            }
        }

        /// <summary>Hot reload. A broken file keeps the current config and logs where it broke.</summary>
        private void ReloadOrbConfig()
        {
            OrbConfig next;
            try
            {
                next = OrbConfig.Parse(File.ReadAllText(OrbConfig.DefaultPath), out var error);
                if (next == null) { AppPaths.Log("Orb config not reloaded: " + error); return; }
            }
            catch (Exception ex)
            {
                AppPaths.Log("Orb config not reloaded: " + ex.Message);   // editor still holds the file: next event retries
                return;
            }
            foreach (var p in next.Validate()) AppPaths.Log("Orb config: " + p);

            bool rebuild = next.Enabled != _orbConfig.Enabled || next.UseShader != _orbConfig.UseShader;
            _orbConfig = next;
            if (next.UseShader != (_orb is OrbView)) CreateOrbRenderer();
            ApplyOrbConfig();
            if (rebuild) ApplySettings();               // the orb slot in the pill comes and goes with Enabled
            AppPaths.Log("Orb config reloaded.");
        }

        private void ApplyOrbConfig()
        {
            _activity.SetLoadingProcesses(_orbConfig.LoadingProcesses);
            _orb.LowPowerFps = _orbConfig.SleepFps;
            if (_orbConfig.Enabled)
            {
                _activity.Start();
                _orbTick.Start();
            }
            else
            {
                _orbTick.Stop();
                _orbMachine.ClearAll();
            }
            ApplyAppRule();
            SyncOrbSignals();
            _orbMachine.Evaluate();
            ShowOrbNow();
        }

        #endregion

        #region State -> look

        /// <summary>Quick "something happened" pop (Alert look / star) that falls back after 2.5 s.</summary>
        public void OrbPulse()
        {
            if (_orbMachine == null || !_orbConfig.Enabled) return;
            _orbMachine.Set(OrbState.Notification, OrbPulseTtl);
        }

        private void ApplyAppRule()
        {
            if (_activity == null) return;
            _rule = _orbConfig.Match(_activity.ForegroundProcess, _activity.ForegroundTitle);
            _ruleShape = _rule == null ? null : ShapeLibrary.ByName(_rule.Shape);
            _ruleLook = OrbConfig.LookFor(_rule);
            _ruleState = _rule != null && OrbConfig.TryParseState(_rule.State, out var st) ? st : null;
            if (_ruleShape != null || _ruleLook != null) _orbMachine.AppShape = _ruleShape ?? ShapeLibrary.Circle;
            SyncOrbSignals();
            RefreshOrbLook();
        }

        private bool OrbWants(OrbState s)
        {
            bool idle = _idleSeconds >= _orbConfig.IdleSeconds;
            bool asleep = _idleSeconds >= _orbConfig.SleepSeconds;
            bool rule = _ruleState == s;
            return s switch
            {
                OrbState.Call => _callActive || rule,
                OrbState.MediaPlaying => (S.MediaEnabled && _media != null && _media.IsPlaying) || rule,
                OrbState.Loading => (_activity != null && _activity.Busy) || rule,
                // an app's own look only while the user is actually using it
                OrbState.AppContext => (_ruleShape != null || _ruleLook != null || rule) && !idle,
                OrbState.LowBattery => (_battery != null && _battery.HasBattery && !_battery.Charging &&
                                        _battery.Percent < _orbConfig.LowBatteryPercent) || rule,
                OrbState.Idle => idle && !asleep,
                OrbState.Sleep => asleep,
                _ => false,
            };
        }

        private void SyncOrbSignals()
        {
            if (_orbMachine == null || !_orbConfig.Enabled) return;
            foreach (var s in OrbSignalStates)
            {
                bool want = OrbWants(s);
                if (want == _orbMachine.IsActive(s)) continue;
                if (want) _orbMachine.Set(s); else _orbMachine.Clear(s);
            }
        }

        /// <summary>Look for the current state; in a long idle the orb cycles through the showcase looks.</summary>
        private OrbLook CurrentOrbLook()
        {
            var state = _orbMachine.Current;
            if (state == OrbState.Idle && _idleSeconds >= _orbConfig.ShowcaseAfterSeconds)
                return Looks.ShowcaseAt(_idleSeconds - _orbConfig.ShowcaseAfterSeconds, _orbConfig.ShowcaseCycleSeconds);
            return Looks.ForState(state, _ruleLook);
        }

        private void RefreshOrbLook()
        {
            if (_orbOverride || _orbMachine == null || _orb == null) return;
            var state = _orbMachine.Current;
            _orb.Show(_orbMachine.CurrentShape, CurrentOrbLook());
            _orb.LowPower = state == OrbState.Sleep;
            _orb.MaxFps = state == OrbState.Idle ? _orbConfig.IdleFps : _orbConfig.MaxFps;
            UpdateOrbLevelTimer();
        }

        private void ShowOrbNow() => RefreshOrbLook();

        private void UpdateOrbLevelTimer()
        {
            if (_orbLevel == null || _orb == null) return;
            bool want = !_orbOverride && _orb.Active && _orbMachine?.Current == OrbState.MediaPlaying;
            if (want && !_orbLevel.IsEnabled) _orbLevel.Start();
            else if (!want && _orbLevel.IsEnabled) { _orbLevel.Stop(); _orb.Level = 0; }
        }

        #endregion

        #region Debug panel bridge

        /// <summary>The debug panel takes over the island orb while its "Drive island orb" box is ticked.</summary>
        private void OnOrbDebugDrive(bool drive, OrbState state, OrbShape shape, OrbLook look, double level)
        {
            _orbOverride = drive;
            if (_orb == null) return;
            if (drive)
            {
                _orb.Show(shape, look);
                _orb.Level = level;
                _orb.LowPower = state == OrbState.Sleep;
                _orb.MaxFps = _orbConfig.MaxFps;
                UpdateOrbLevelTimer();
            }
            else
            {
                RefreshOrbLook();
            }
        }

        private string OrbLiveStatus()
        {
            if (_orbMachine == null || _orb == null) return "orb not started";
            string look = _orb is OrbView v ? v.Anim.Target.Name : "(path orb)";
            return $"island  {_orbMachine.Current} / {look}{(_orbOverride ? "  (panel drives it)" : "")}\n" +
                   $"app     {_activity?.ForegroundProcess} · {Trim(_activity?.ForegroundTitle, 40)}\n" +
                   $"idle {_idleSeconds:0}s  busy {_activity?.Busy}  call {_callActive}  playing {_media?.IsPlaying}\n" +
                   $"orb {(_orb is OrbView ? "shader" : "path")} {(_orb.Active ? _orb.MeasuredFps.ToString("0") + " fps" : "off")}  " +
                   $"{(int)Math.Round(IslandOrbHost.Width * VisualTreeHelper_Dpi())} px";
        }

        private double VisualTreeHelper_Dpi()
        {
            try { return System.Windows.Media.VisualTreeHelper.GetDpi(this).DpiScaleX; } catch { return 1; }
        }

        private static string Trim(string s, int max) =>
            string.IsNullOrEmpty(s) ? "" : s.Length <= max ? s : s.Substring(0, max - 1) + "…";

        #endregion

        #region Layout

        /// <summary>Idle and compact rows get a slot on the left for the orb; their content moves right.</summary>
        private void AddOrbSlot(double ih)
        {
            _orbLayers.Clear();
            _orbSlot = _orbConfig.Enabled ? Math.Round(ih * 0.72) : 0;
            double box = Math.Max(1, _orbSlot * (_orb?.SizeFactor ?? 1));
            IslandOrbHost.Width = IslandOrbHost.Height = box;
            if (_orbSlot <= 0) return;
            foreach (var kv in _views)
            {
                if (!IsOrbRow(kv.Key, kv.Value, ih)) continue;
                kv.Value.W += _orbSlot;
                _orbLayers.Add(kv.Value.Layer);
            }
        }

        private static bool IsOrbRow(string key, ViewSpec v, double ih) =>
            v.Layer != null && v.H <= ih + 0.5 && (key == "idle" || key == "alert.compact" || key.StartsWith("compact."));

        /// <summary>Alerts make the orb pop: at once for a compact alert (the orb is visible beside it),
        /// or as a large alert hands the island back to the pill (the orb is hidden while it shows).</summary>
        private void OrbOnViewChange(string from, string to)
        {
            if (to == "alert.compact" || (from == "alert.large" && OrbShownFor(to))) OrbPulse();
        }

        private bool OrbShownFor(string key) =>
            _orbConfig.Enabled && _orbSlot > 0 && _views.TryGetValue(key, out var v) &&
            _orbLayers.Contains(v.Layer) && !(_fullscreen?.IsFullscreen ?? false);

        /// <summary>Places the orb in the pill's left cap; returns how far row content moves right.</summary>
        private double LayoutOrb(double islandHeight)
        {
            if (_orb == null) return 0;
            double show = Math.Max(0, Math.Min(1.2, _orbShow.Value));
            bool visible = show > 0.01 && !_isHidden;
            IslandOrbHost.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
            _orb.Active = visible;
            UpdateOrbLevelTimer();
            if (!visible) return 0;

            double box = IslandOrbHost.Width;
            double band = Math.Min(islandHeight, S.IdleHeight + 4);   // same band compact rows use
            double centre = band / 2;                                  // concentric with the pill's left cap
            Canvas.SetLeft(IslandOrbHost, centre - box / 2);
            Canvas.SetTop(IslandOrbHost, centre - box / 2);
            IslandOrbHost.Opacity = Math.Min(1, show);
            IslandOrbScale.ScaleX = IslandOrbScale.ScaleY = 0.5 + 0.5 * show;
            return _orbSlot * Math.Min(1, show) / 2;
        }

        #endregion
    }
}
