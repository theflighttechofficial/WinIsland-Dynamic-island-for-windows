using System;
using System.Linq;
using System.Windows.Media;

namespace WinIsland
{
    /// <summary>
    /// Picks the iOS-like UI font. SF Pro is used when the user has it installed (it is Apple's font and
    /// cannot be redistributed); otherwise the bundled Inter, which was designed with very similar metrics.
    /// </summary>
    public static class IslandFonts
    {
        private const string BundledInter = "./Fonts/#Inter";

        public static bool HasSfPro =>
            Fonts.SystemFontFamilies.Any(f => f.Source.StartsWith("SF Pro", StringComparison.OrdinalIgnoreCase));

        private static string SfName(bool display)
        {
            var names = Fonts.SystemFontFamilies.Select(f => f.Source).ToList();
            string preferred = display ? "SF Pro Display" : "SF Pro Text";
            if (names.Contains(preferred)) return preferred;
            return names.FirstOrDefault(n => n.StartsWith("SF Pro", StringComparison.OrdinalIgnoreCase)) ?? "SF Pro";
        }

        /// <param name="mode">Auto, SF Pro, Inter or Segoe UI.</param>
        public static FontFamily Resolve(string mode, bool display = false)
        {
            string list;
            switch (mode)
            {
                case "Segoe UI":
                    list = "Segoe UI Variable Text, Segoe UI";
                    break;
                case "Inter":
                    list = BundledInter + ", Segoe UI";
                    break;
                default: // Auto and "SF Pro"
                    list = HasSfPro ? SfName(display) + ", " + BundledInter + ", Segoe UI" : BundledInter + ", Segoe UI";
                    break;
            }
            try
            {
                return new FontFamily(new Uri("pack://application:,,,/"), list);
            }
            catch
            {
                return new FontFamily("Segoe UI");
            }
        }

        public static string Describe(string mode)
        {
            if (mode == "Segoe UI") return "Segoe UI";
            if (mode == "Inter") return "Inter (bundled)";
            return HasSfPro ? "SF Pro (installed)" : "Inter (bundled; install SF Pro to use it)";
        }
    }
}
