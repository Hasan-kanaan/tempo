using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;

namespace Tempo.Views
{
    /// <summary>Swaps the color brushes between the dark and light palettes.</summary>
    public static class ThemeManager
    {
        private static readonly Dictionary<string, string> Dark = new()
        {
            ["Bg"] = "#0E1014", ["Side"] = "#12151B", ["Surf"] = "#171B22", ["Surf2"] = "#1E232C", ["Surf3"] = "#262C37",
            ["Line"] = "#262C37", ["LineHi"] = "#3A4150", ["Text"] = "#E9ECF2", ["Muted"] = "#8B93A3", ["Dim"] = "#5D6575",
            ["Acc"] = "#5AA2FF", ["AccHi"] = "#8CC0FF", ["AccD"] = "#132A47", ["SwOn"] = "#2E6FD8", ["On"] = "#3DDC97", ["OnD"] = "#163A2C", ["Red"] = "#FF6B81",
        };
        private static readonly Dictionary<string, string> Light = new()
        {
            ["Bg"] = "#F4F6F9", ["Side"] = "#ECEFF3", ["Surf"] = "#FFFFFF", ["Surf2"] = "#EEF1F5", ["Surf3"] = "#D9DEE6",
            ["Line"] = "#E0E4EA", ["LineHi"] = "#C5CCD7", ["Text"] = "#161A21", ["Muted"] = "#5B6474", ["Dim"] = "#8A93A3",
            ["Acc"] = "#2F7FEA", ["AccHi"] = "#1E6AD2", ["AccD"] = "#E2EDFD", ["SwOn"] = "#2F7FEA", ["On"] = "#18A86B", ["OnD"] = "#DCF4E9", ["Red"] = "#E5484D",
        };

        /// <summary>The dark colours, for things that are always dark (the in-game overlay) whatever the app's theme is.</summary>
        public static ResourceDictionary DarkBrushes()
        {
            var d = new ResourceDictionary();
            foreach (var kv in Dark) d[kv.Key] = Frozen(new SolidColorBrush((Color)ColorConverter.ConvertFromString(kv.Value)));
            return d;
        }

        public static bool IsLight { get; private set; }

        public static void Apply(int theme)
        {
            bool light = theme == 1 || (theme == 2 && WindowsUsesLight());
            IsLight = light;
            var pal = light ? Light : Dark;
            var res = Application.Current.Resources;
            foreach (var kv in pal)
            {
                var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(kv.Value));
                b.Freeze();
                res[kv.Key] = b;
            }
            var red = (Color)ColorConverter.ConvertFromString(pal["Red"]);
            res["RedSoft"] = Frozen(new SolidColorBrush(red) { Opacity = light ? 0.10 : 0.12 });
            res["RedLine"] = Frozen(new SolidColorBrush(red) { Opacity = 0.35 });
            // Dotted background for note boards.
            var dot = (Color)ColorConverter.ConvertFromString(pal["LineHi"]);
            var dots = new DrawingBrush(new GeometryDrawing(new SolidColorBrush(dot), null, new EllipseGeometry(new Point(1, 1), 1, 1)))
            {
                TileMode = TileMode.Tile, Viewport = new Rect(0, 0, 18, 18), ViewportUnits = BrushMappingMode.Absolute,
                Viewbox = new Rect(0, 0, 18, 18), ViewboxUnits = BrushMappingMode.Absolute, Stretch = Stretch.None
            };
            res["BoardDots"] = Frozen(dots);
            // Fade at the bottom of cut-off previews.
            var surf = (Color)ColorConverter.ConvertFromString(pal["Surf"]);
            res["FadeSurf"] = Frozen(new LinearGradientBrush(Color.FromArgb(0, surf.R, surf.G, surf.B), surf, 90));
        }

        private static Brush Frozen(Brush b) { b.Freeze(); return b; }

        private static bool WindowsUsesLight()
        {
            try
            {
                using var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
                return k?.GetValue("AppsUseLightTheme") is int v && v == 1;
            }
            catch { return false; }
        }
    }
}
