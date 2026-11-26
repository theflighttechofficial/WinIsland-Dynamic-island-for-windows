using System;
using System.IO;
using System.Text.Json;
using System.Threading;

namespace WinIsland.Core
{
    /// <summary>File locations shared by both apps.</summary>
    public static class AppPaths
    {
        public static string DataDir
        {
            get
            {
                var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "WinIsland");
                Directory.CreateDirectory(dir);
                return dir;
            }
        }

        public static string SettingsFile => Path.Combine(DataDir, "settings.json");
        public static string ShelfFile => Path.Combine(DataDir, "shelf.json");
        public static string LogFile => Path.Combine(DataDir, "island.log");

        public static void Log(string message)
        {
            try
            {
                File.AppendAllText(LogFile, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {message}{Environment.NewLine}");
            }
            catch
            {
                // logging must never crash the app
            }
        }
    }

    /// <summary>Loads and saves <see cref="IslandSettings"/> as JSON in %AppData%\WinIsland.</summary>
    public static class SettingsStore
    {
        private static readonly JsonSerializerOptions Options = new JsonSerializerOptions
        {
            WriteIndented = true,
            ReadCommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true,
        };

        public static IslandSettings Load()
        {
            var path = AppPaths.SettingsFile;
            // The settings app may be writing the file at the same moment: retry a few times.
            for (int attempt = 0; attempt < 5; attempt++)
            {
                try
                {
                    if (!File.Exists(path))
                    {
                        var fresh = new IslandSettings();
                        Save(fresh);
                        return fresh;
                    }

                    string json;
                    using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                    using (var reader = new StreamReader(fs))
                    {
                        json = reader.ReadToEnd();
                    }

                    var loaded = JsonSerializer.Deserialize<IslandSettings>(json, Options);
                    return loaded ?? new IslandSettings();
                }
                catch (IOException)
                {
                    Thread.Sleep(60);
                }
                catch (JsonException ex)
                {
                    AppPaths.Log("Settings file is invalid, using defaults: " + ex.Message);
                    return new IslandSettings();
                }
            }
            return new IslandSettings();
        }

        public static void Save(IslandSettings settings)
        {
            var path = AppPaths.SettingsFile;
            var tmp = path + ".tmp";
            try
            {
                File.WriteAllText(tmp, JsonSerializer.Serialize(settings, Options));
                File.Move(tmp, path, true);
            }
            catch (Exception ex)
            {
                AppPaths.Log("Could not save settings: " + ex.Message);
            }
        }
    }

    /// <summary>Spring presets used by the morph animation.</summary>
    public static class AnimationPresets
    {
        public static readonly string[] Names = { "iOS", "Bouncy", "Smooth", "Snappy", "Custom" };

        public static bool TryGet(string name, out double stiffness, out double damping)
        {
            // Defined like SwiftUI springs: response (seconds per oscillation) and damping fraction.
            switch (name)
            {
                case "iOS": return FromResponse(0.42, 0.74, out stiffness, out damping);    // Dynamic Island feel
                case "Bouncy": return FromResponse(0.50, 0.58, out stiffness, out damping);
                case "Smooth": return FromResponse(0.50, 0.96, out stiffness, out damping);  // macOS-like glide
                case "Snappy": return FromResponse(0.30, 0.86, out stiffness, out damping);
                default: stiffness = 0; damping = 0; return false;
            }
        }

        public static bool FromResponse(double response, double dampingFraction, out double stiffness, out double damping)
        {
            double w = 2 * System.Math.PI / response;
            stiffness = System.Math.Round(w * w);
            damping = System.Math.Round(2 * dampingFraction * w * 10) / 10;
            return true;
        }
    }
}
