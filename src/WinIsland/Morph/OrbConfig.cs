using System;
using System.Collections.Generic;

namespace WinIsland.Morph
{
    /// <summary>One app rule: when <see cref="Process"/> (and, if set, a title keyword) matches the
    /// foreground window, show <see cref="Shape"/> and/or raise <see cref="State"/>.</summary>
    public sealed class OrbAppRule
    {
        public string Process { get; set; }
        public string TitleContains { get; set; }
        public string Shape { get; set; }
        public string State { get; set; }
    }

    /// <summary>Orb behaviour that can change without a rebuild (loaded from orb-config.json in phase 3).</summary>
    public sealed class OrbConfig
    {
        public bool Enabled { get; set; } = true;
        public List<OrbAppRule> Apps { get; set; } = new();

        /// <summary>Process names that mean "something is building / working": the orb shows Loading.</summary>
        public List<string> LoadingProcesses { get; set; } = new();

        public int IdleSeconds { get; set; } = 60;
        public int SleepSeconds { get; set; } = 300;
        public int MaxFps { get; set; } = 60;
        public int IdleFps { get; set; } = 30;
        public int SleepFps { get; set; } = 15;
        public int LowBatteryPercent { get; set; } = 20;

        public static OrbConfig CreateDefault() => new()
        {
            Apps = new List<OrbAppRule>
            {
                new() { Process = "chrome", TitleContains = "YouTube", Shape = "play" },
                new() { Process = "msedge", TitleContains = "YouTube", Shape = "play" },
                new() { Process = "firefox", TitleContains = "YouTube", Shape = "play" },
                new() { Process = "chrome", TitleContains = "Netflix", Shape = "play" },
                new() { Process = "msedge", TitleContains = "Netflix", Shape = "play" },
                new() { Process = "firefox", TitleContains = "Netflix", Shape = "play" },
                new() { Process = "chrome", TitleContains = "Google Meet", State = "Call" },
                new() { Process = "msedge", TitleContains = "Google Meet", State = "Call" },
                new() { Process = "ms-teams", TitleContains = "Meeting", State = "Call" },
                new() { Process = "zoom", TitleContains = "Zoom Meeting", State = "Call" },
                new() { Process = "code", Shape = "squircle" },
                new() { Process = "devenv", Shape = "squircle" },
                new() { Process = "rider64", Shape = "squircle" },
                new() { Process = "chrome", Shape = "squircle" },
                new() { Process = "msedge", Shape = "squircle" },
                new() { Process = "firefox", Shape = "squircle" },
                new() { Process = "brave", Shape = "squircle" },
                new() { Process = "spotify", Shape = "blob" },
                new() { Process = "explorer", Shape = "circle" },
            },
            LoadingProcesses = new List<string> { "msbuild", "cl", "link", "cargo", "rustc", "javac", "gradle", "tsc" },
        };

        /// <summary>
        /// First matching rule wins, but every rule with a title keyword is tried before any process-only rule,
        /// so "chrome + YouTube" beats a plain "chrome" rule wherever it appears in the list.
        /// Matching ignores case; process names are compared without ".exe".
        /// </summary>
        public OrbAppRule Match(string process, string title)
        {
            if (string.IsNullOrEmpty(process) || Apps == null) return null;
            process = Normalize(process);
            title ??= "";

            foreach (var r in Apps)
            {
                if (r == null || string.IsNullOrEmpty(r.TitleContains)) continue;
                if (Normalize(r.Process) == process && title.IndexOf(r.TitleContains, StringComparison.OrdinalIgnoreCase) >= 0)
                    return r;
            }
            foreach (var r in Apps)
            {
                if (r == null || !string.IsNullOrEmpty(r.TitleContains)) continue;
                if (Normalize(r.Process) == process) return r;
            }
            return null;
        }

        internal static string Normalize(string process)
        {
            if (string.IsNullOrWhiteSpace(process)) return "";
            var p = process.Trim().ToLowerInvariant();
            return p.EndsWith(".exe") ? p.Substring(0, p.Length - 4) : p;
        }

        public static bool TryParseState(string name, out OrbState state)
        {
            state = OrbState.Idle;
            return !string.IsNullOrWhiteSpace(name) && Enum.TryParse(name.Trim(), true, out state) &&
                   Enum.IsDefined(typeof(OrbState), state);
        }
    }
}
