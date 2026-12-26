using System;
using System.Windows;
using System.Windows.Media;

namespace InsightwareLoader
{
    // Mono-only palette: neutral greys, the accent is white.
    // (The scheme picker was removed by design; the loader is Mono.)
    public static class Theme
    {
        public static readonly Color Accent = FromHex("#F0F0F2");
        public static readonly Color Glow = FromHex("#FFFFFF");
        public static readonly Color Text = FromHex("#F5F5F7");
        public static readonly Color Muted = FromHex("#94949C");
        public static readonly Color Warn = FromHex("#E9B45B");
        public static readonly Color Err = FromHex("#E5484D");

        public static void Apply()
        {
            SetColor("AccentBrush", Accent);
            SetColor("AccentGlowBrush", Glow);
            SetColor("TextBrush", Text);
            SetColor("MutedBrush", Muted);
            SetColor("HairlineBrush", Color.FromArgb(0x24, 0xFF, 0xFF, 0xFF));
            SetColor("PanelBrush", Color.FromArgb(0xE8, 0x14, 0x14, 0x18));
            SetColor("PrimaryTextBrush", Color.FromArgb(0xE8, 0x0E, 0x11, 0x16));

            var bg = new LinearGradientBrush
            {
                StartPoint = new Point(0, 0),
                EndPoint = new Point(0, 1)
            };
            bg.GradientStops.Add(new GradientStop(Color.FromRgb(0x0A, 0x0B, 0x0E), 0));
            bg.GradientStops.Add(new GradientStop(Color.FromRgb(0x04, 0x06, 0x0A), 1));
            Application.Current.Resources["BgBrush"] = bg;

            var primary = new LinearGradientBrush
            {
                StartPoint = new Point(0, 0),
                EndPoint = new Point(1, 1)
            };
            primary.GradientStops.Add(new GradientStop(Accent, 0));
            primary.GradientStops.Add(new GradientStop(Glow, 1));
            Application.Current.Resources["PrimaryBrush"] = primary;
        }

        private static Color FromHex(string hex)
        {
            return (Color)ColorConverter.ConvertFromString(hex);
        }

        private static void SetColor(string key, Color c)
        {
            Application.Current.Resources[key] = new SolidColorBrush(c);
        }
    }
}
