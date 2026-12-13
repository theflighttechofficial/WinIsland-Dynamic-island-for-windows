using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace WinIsland.Morph
{
    /// <summary>One app rule: when <see cref="Process"/> (and, if set, a title keyword) matches the
    /// foreground window, show <see cref="Shape"/> and/or raise <see cref="State"/>.</summary>
    public sealed class OrbAppRule
    {
        public string Process { get; set; }
        public string TitleContains { get; set; }
        public string Shape { get; set; }
        /// <summary>Shader look name (see Looks); falls back to the closest look for <see cref="Shape"/>.</summary>
        public string Look { get; set; }
        /// <summary>Palette name (see Palettes) applied on top of the look.</summary>
        public string Palette { get; set; }
        /// <summary>Own playlist of shader shapes/icons (see OrbIcon), replacing the look's playlist.</summary>
        public List<string> Icons { get; set; }
        public string State { get; set; }
    }

    /// <summary>Orb behaviour that can change without a rebuild: %AppData%\WinIsland\orb-config.json, hot-reloaded.</summary>
    public sealed class OrbConfig
    {
        public bool Enabled { get; set; } = true;
        /// <summary>"shader" (Skia orb, default) or "path" (simple outline orb).</summary>
        public string Renderer { get; set; } = "shader";
        public List<OrbAppRule> Apps { get; set; } = new();

        /// <summary>Process names that mean "something is building / working": the orb shows Loading.</summary>
        public List<string> LoadingProcesses { get; set; } = new();

        public int IdleSeconds { get; set; } = 60;
        public int SleepSeconds { get; set; } = 300;
        public int MaxFps { get; set; } = 60;
        public int IdleFps { get; set; } = 30;
        public int SleepFps { get; set; } = 15;
        public int LowBatteryPercent { get; set; } = 20;
        /// <summary>Seconds without input before the idle orb starts the look showcase.</summary>
        public int ShowcaseAfterSeconds { get; set; } = 180;
        public int ShowcaseCycleSeconds { get; set; } = 8;

        [JsonIgnore]
        public bool UseShader => !string.Equals(Renderer?.Trim(), "path", StringComparison.OrdinalIgnoreCase);

        public static OrbConfig CreateDefault() => new()
        {
            Apps = new List<OrbAppRule>
            {
                new() { Process = "chrome", TitleContains = "YouTube", Shape = "play", Look = "music" },
                new() { Process = "msedge", TitleContains = "YouTube", Shape = "play", Look = "music" },
                new() { Process = "firefox", TitleContains = "YouTube", Shape = "play", Look = "music" },
                new() { Process = "chrome", TitleContains = "Netflix", Shape = "play", Look = "music", Palette = "ember" },
                new() { Process = "msedge", TitleContains = "Netflix", Shape = "play", Look = "music", Palette = "ember" },
                new() { Process = "firefox", TitleContains = "Netflix", Shape = "play", Look = "music", Palette = "ember" },
                new() { Process = "chrome", TitleContains = "Google Meet", State = "Call" },
                new() { Process = "msedge", TitleContains = "Google Meet", State = "Call" },
                new() { Process = "ms-teams", TitleContains = "Meeting", State = "Call" },
                new() { Process = "zoom", TitleContains = "Zoom Meeting", State = "Call" },
                new() { Process = "code", Shape = "squircle", Look = "duet-twin" },
                new() { Process = "devenv", Shape = "squircle", Look = "duet-twin" },
                new() { Process = "rider64", Shape = "squircle", Look = "duet-twin" },
                new() { Process = "chrome", Shape = "squircle", Look = "orb" },
                new() { Process = "msedge", Shape = "squircle", Look = "orb" },
                new() { Process = "firefox", Shape = "squircle", Look = "orb" },
                new() { Process = "brave", Shape = "squircle", Look = "orb" },
                new() { Process = "spotify", Shape = "blob", Look = "music",
                        Icons = new List<string> { "note", "heart", "play", "blob", "wave" } },
                new() { Process = "obsidian", Shape = "circle", Look = "saturn" },
                new() { Process = "notion", Shape = "circle", Look = "saturn" },
                new() { Process = "explorer", Shape = "circle", Look = "orb", Palette = "moon" },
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

        #region File

        public static string DefaultPath => Path.Combine(WinIsland.Core.AppPaths.DataDir, "orb-config.json");

        private static readonly JsonSerializerOptions Json = new()
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            PropertyNameCaseInsensitive = true,
            ReadCommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true,
            WriteIndented = true,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        };

        public string ToJson() => JsonSerializer.Serialize(this, Json);

        /// <summary>Parses config JSON. Returns null and the reason when it is not valid.</summary>
        public static OrbConfig Parse(string json, out string error)
        {
            error = null;
            try
            {
                var c = JsonSerializer.Deserialize<OrbConfig>(json, Json);
                if (c == null) { error = "empty file"; return null; }
                c.Apps ??= new List<OrbAppRule>();
                c.LoadingProcesses ??= new List<string>();
                c.IdleSeconds = Math.Max(5, c.IdleSeconds);
                c.SleepSeconds = Math.Max(c.IdleSeconds, c.SleepSeconds);
                c.MaxFps = Math.Clamp(c.MaxFps, 5, 240);
                c.IdleFps = Math.Clamp(c.IdleFps, 5, 240);
                c.SleepFps = Math.Clamp(c.SleepFps, 1, 60);
                c.ShowcaseCycleSeconds = Math.Max(2, c.ShowcaseCycleSeconds);
                return c;
            }
            catch (JsonException ex)
            {
                error = $"line {ex.LineNumber + 1}: {ex.Message}";
                return null;
            }
        }

        /// <summary>Loads the file, writing the defaults first when it does not exist. On any error the
        /// defaults are returned together with the error text, so the orb always has a config.</summary>
        public static OrbConfig Load(string path, out string error)
        {
            error = null;
            try
            {
                if (!File.Exists(path))
                {
                    var d = CreateDefault();
                    File.WriteAllText(path, d.ToJson());
                    return d;
                }
                var c = Parse(File.ReadAllText(path), out error);
                return c ?? CreateDefault();
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return CreateDefault();
            }
        }

        /// <summary>Names in the rules that do not exist (typos), one message per problem.</summary>
        public List<string> Validate()
        {
            var problems = new List<string>();
            for (int i = 0; i < Apps.Count; i++)
            {
                var r = Apps[i];
                if (r == null) { problems.Add($"apps[{i}] is empty"); continue; }
                if (string.IsNullOrWhiteSpace(r.Process)) problems.Add($"apps[{i}] has no process");
                if (r.Shape != null && ShapeLibrary.ByName(r.Shape) == null) problems.Add($"apps[{i}] unknown shape '{r.Shape}'");
                if (r.Look != null && Looks.ByName(r.Look) == null) problems.Add($"apps[{i}] unknown look '{r.Look}'");
                if (r.Palette != null && Palettes.ByName(r.Palette) == null) problems.Add($"apps[{i}] unknown palette '{r.Palette}'");
                if (r.State != null && !TryParseState(r.State, out _)) problems.Add($"apps[{i}] unknown state '{r.State}'");
                if (r.Icons != null)
                    foreach (var n in r.Icons)
                        if (OrbIcons.Parse(n) == null) problems.Add($"apps[{i}] unknown icon '{n}'");
            }
            return problems;
        }

        #endregion

        /// <summary>The shader look for a rule: its look (or the closest look to its shape), recoloured by its palette.</summary>
        public static OrbLook LookFor(OrbAppRule rule)
        {
            if (rule == null) return null;
            var look = Looks.ByName(rule.Look) ?? Looks.FromShapeName(rule.Shape);
            var pal = Palettes.ByName(rule.Palette);
            var icons = new List<OrbIcon>();
            if (rule.Icons != null)
                foreach (var n in rule.Icons)
                    if (OrbIcons.Parse(n) is OrbIcon ic) icons.Add(ic);
            if (look == null && (pal != null || icons.Count > 0)) look = Looks.Orb;
            return look?.WithShapes(icons).WithPalette(pal);
        }

        public static bool TryParseState(string name, out OrbState state)
        {
            state = OrbState.Idle;
            return !string.IsNullOrWhiteSpace(name) && Enum.TryParse(name.Trim(), true, out state) &&
                   Enum.IsDefined(typeof(OrbState), state);
        }
    }
}
