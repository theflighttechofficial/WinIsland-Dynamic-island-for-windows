using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using WinIsland.Controls;
using WinIsland.Core;
using WinIsland.Morph;

namespace WinIsland
{
    /// <summary>
    /// The context orb: wiring between the island's services, the ActivityMonitor, the OrbStateMachine
    /// and the MorphOrb in the pill's left cap. Signals are level-triggered: every 250 ms the wanted
    /// state set is recomputed from plain booleans, so a missed event can never leave a state stuck.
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
        private DispatcherTimer _orbTick;     // 250 ms: expire transients, re-sync signals
        private DispatcherTimer _orbLevel;    // 33 ms: audio peak into the orb, only while it is a music blob
        private Spring _orbShow;
        private readonly HashSet<FrameworkElement> _orbLayers = new();
        private double _orbSlot;

        private OrbShape _ruleShape;
        private OrbState? _ruleState;
        private double _idleSeconds;
        private bool _orbOverride;            // the debug panel is driving the orb

        private void InitOrb()
        {
            _orbMachine = new OrbStateMachine();
            _orbMachine.Changed += OnOrbStateChanged;

            _activity = new ActivityMonitor();
            _activity.SetLoadingProcesses(_orbConfig.LoadingProcesses);
            _activity.ForegroundChanged += OnForegroundChanged;
            _activity.IdleTick += s => { _idleSeconds = s; SyncOrbSignals(); };
            _activity.BusyChanged += b => SyncOrbSignals();

            IslandOrb.MaxFps = _orbConfig.MaxFps;
            IslandOrb.LowPowerFps = _orbConfig.SleepFps;

            _orbTick = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
            _orbTick.Tick += (s, e) => { SyncOrbSignals(); _orbMachine.Evaluate(); };

            _orbLevel = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(33) };
            _orbLevel.Tick += (s, e) =>
            {
                double peak = _audio?.Peak ?? -1;
                IslandOrb.Level = peak < 0 ? 0 : Math.Min(1, Math.Sqrt(peak) * 1.15); // sqrt: quiet passages still move
            };

            if (!_orbConfig.Enabled) return;
            _activity.Start();
            _orbTick.Start();
            SyncOrbSignals();
            _orbMachine.Evaluate();
        }

        private void DisposeOrb()
        {
            _orbTick?.Stop();
            _orbLevel?.Stop();
            _activity?.Dispose();
            if (IslandOrb != null) IslandOrb.Active = false;
        }

        /// <summary>Quick "something happened" pop (star burst) that falls back after 2.5 s.</summary>
        public void OrbPulse()
        {
            if (_orbMachine == null || !_orbConfig.Enabled) return;
            _orbMachine.Set(OrbState.Notification, OrbPulseTtl);
        }

        private void OnForegroundChanged(string process, string title)
        {
            var rule = _orbConfig.Match(process, title);
            _ruleShape = rule == null ? null : ShapeLibrary.ByName(rule.Shape);
            _ruleState = rule != null && OrbConfig.TryParseState(rule.State, out var st) ? st : null;
            if (_ruleShape != null) _orbMachine.AppShape = _ruleShape;
            SyncOrbSignals();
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
                // an app's own shape only while the user is actually using it
                OrbState.AppContext => (_ruleShape != null || rule) && !idle,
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

        private void OnOrbStateChanged(OrbState state, OrbShape shape)
        {
            if (_orbOverride) return;
            ApplyOrbLook(state, shape);
        }

        private void ApplyOrbLook(OrbState state, OrbShape shape)
        {
            IslandOrb.SetShape(shape);
            IslandOrb.LowPower = state == OrbState.Sleep;
            IslandOrb.MaxFps = state == OrbState.Idle ? _orbConfig.IdleFps : _orbConfig.MaxFps;
            UpdateOrbLevelTimer();
        }

        private void UpdateOrbLevelTimer()
        {
            bool want = !_orbOverride && IslandOrb.Active && _orbMachine?.Current == OrbState.MediaPlaying;
            if (want && !_orbLevel.IsEnabled) _orbLevel.Start();
            else if (!want && _orbLevel.IsEnabled) { _orbLevel.Stop(); IslandOrb.Level = 0; }
        }

        #region Debug panel bridge

        /// <summary>The debug panel takes over the island orb while its "Drive island orb" box is ticked.</summary>
        private void OnOrbDebugDrive(bool drive, OrbState state, OrbShape shape, double level)
        {
            _orbOverride = drive;
            if (drive)
            {
                IslandOrb.SetShape(shape);
                IslandOrb.Level = level;
                IslandOrb.LowPower = state == OrbState.Sleep;
                IslandOrb.MaxFps = _orbConfig.MaxFps;
                UpdateOrbLevelTimer();
            }
            else if (_orbMachine != null)
            {
                ApplyOrbLook(_orbMachine.Current, _orbMachine.CurrentShape);
            }
        }

        private string OrbLiveStatus()
        {
            if (_orbMachine == null) return "orb not started";
            return $"island  {_orbMachine.Current} / {_orbMachine.CurrentShape.Name}{(_orbOverride ? "  (panel drives it)" : "")}\n" +
                   $"app     {_activity?.ForegroundProcess} · {Trim(_activity?.ForegroundTitle, 40)}\n" +
                   $"idle {_idleSeconds:0}s  busy {_activity?.Busy}  call {_callActive}  playing {_media?.IsPlaying}  " +
                   $"orb {(IslandOrb.Active ? IslandOrb.MeasuredFps.ToString("0") + " fps" : "off")}";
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
            IslandOrb.Width = IslandOrb.Height = Math.Max(1, _orbSlot);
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
            double show = Math.Max(0, Math.Min(1.2, _orbShow.Value));
            bool visible = show > 0.01 && !_isHidden;
            IslandOrb.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
            IslandOrb.Active = visible;
            UpdateOrbLevelTimer();
            if (!visible) return 0;

            double size = IslandOrb.Width;
            double band = Math.Min(islandHeight, S.IdleHeight + 4);   // same band compact rows use
            double inset = (band - size) / 2;
            Canvas.SetLeft(IslandOrb, inset);
            Canvas.SetTop(IslandOrb, inset);
            IslandOrb.Opacity = Math.Min(1, show);
            IslandOrbScale.ScaleX = IslandOrbScale.ScaleY = 0.5 + 0.5 * show;
            return _orbSlot * Math.Min(1, show) / 2;
        }

        #endregion
    }
}
