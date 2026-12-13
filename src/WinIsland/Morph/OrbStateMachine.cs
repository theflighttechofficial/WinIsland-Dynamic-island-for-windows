using System;
using System.Collections.Generic;

namespace WinIsland.Morph
{
    /// <summary>Orb states. Enum order is priority: a higher value wins.</summary>
    public enum OrbState { Sleep, Idle, LowBattery, AppContext, Loading, MediaPlaying, Call, Notification }

    /// <summary>
    /// Turns many simultaneous activity signals into ONE active state. Each signal sets or clears a state;
    /// transient states carry an expiry and drop out on the next <see cref="Evaluate"/> after it passes.
    /// Not thread-safe: call it on the UI thread only.
    /// </summary>
    public sealed class OrbStateMachine
    {
        private static readonly OrbState[] ByPriority = BuildPriority();

        private readonly Dictionary<OrbState, DateTime?> _active = new();   // null = until cleared
        private readonly Func<DateTime> _now;
        private OrbShape _appShape;
        private bool _started;

        public OrbStateMachine(Func<DateTime> clock = null)
        {
            _now = clock ?? (() => DateTime.UtcNow);
        }

        /// <summary>Fires on the first Evaluate and whenever the winning state or its shape changes.</summary>
        public event Action<OrbState, OrbShape> Changed;

        public OrbState Current { get; private set; } = OrbState.Idle;
        public OrbShape CurrentShape => ShapeFor(Current);

        /// <summary>Shape for AppContext (from the foreground app rules). Changing it re-morphs if AppContext is showing.</summary>
        public OrbShape AppShape
        {
            get => _appShape;
            set
            {
                if (ReferenceEquals(_appShape, value)) return;
                _appShape = value;
                if (Current == OrbState.AppContext) Changed?.Invoke(Current, ShapeFor(Current));
            }
        }

        public bool IsActive(OrbState s) => _active.ContainsKey(s);

        /// <summary>Turns a state on. With a ttl it expires by itself; setting it again extends it.</summary>
        public void Set(OrbState s, TimeSpan? ttl = null)
        {
            _active[s] = ttl is null ? null : _now() + ttl.Value;
            Evaluate();
        }

        public void Clear(OrbState s)
        {
            if (_active.Remove(s)) Evaluate();
        }

        public void ClearAll()
        {
            _active.Clear();
            Evaluate();
        }

        /// <summary>Drops expired states and picks the highest priority. Call it from a timer (~250 ms).</summary>
        public void Evaluate()
        {
            var now = _now();
            OrbState next = OrbState.Idle;
            bool found = false;
            foreach (var s in ByPriority)
            {
                if (!_active.TryGetValue(s, out var until)) continue;
                if (until.HasValue && until.Value <= now) { _active.Remove(s); continue; }
                if (!found) { next = s; found = true; }
            }

            if (_started && next == Current) return;
            _started = true;
            Current = next;
            Changed?.Invoke(next, ShapeFor(next));
        }

        public OrbShape ShapeFor(OrbState s) => s switch
        {
            OrbState.Notification => ShapeLibrary.Star,
            OrbState.Call => ShapeLibrary.Wave,
            OrbState.MediaPlaying => ShapeLibrary.Blob,
            OrbState.Loading => ShapeLibrary.Flower,
            OrbState.AppContext => _appShape ?? ShapeLibrary.Circle,
            OrbState.LowBattery => ShapeLibrary.Droplet,
            OrbState.Sleep => ShapeLibrary.Dot,
            _ => ShapeLibrary.Breathe,
        };

        private static OrbState[] BuildPriority()
        {
            var values = (OrbState[])Enum.GetValues(typeof(OrbState));
            Array.Sort(values);
            Array.Reverse(values);
            return values;
        }
    }
}
