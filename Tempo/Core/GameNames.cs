using System;
using System.Diagnostics;
using System.Linq;
using System.Text.RegularExpressions;

namespace Tempo.Core
{
    /// <summary>Guesses a game's display name from its running process.</summary>
    public static class GameNames
    {
        // names that describe the engine or launcher, not the game
        private static readonly string[] Generic =
        {
            "unreal", "unity", "epic games", "microsoft", "windows", "launcher", "bootstrapper", "game", "client", "application",
            "cryengine", "godot", "source engine", "anticheat", "easyanticheat", "battleye"
        };

        public static string Guess(string exe)
        {
            if (string.IsNullOrWhiteSpace(exe)) return null;
            try
            {
                foreach (var p in Process.GetProcessesByName(exe))
                {
                    using (p)
                    {
                        string product = null, desc = null;
                        try
                        {
                            var info = p.MainModule?.FileVersionInfo;
                            product = info?.ProductName; desc = info?.FileDescription;
                        }
                        catch { } // protected or 64/32-bit mismatch: fall back to the title / exe name
                        foreach (var c in new[] { product, desc })
                            if (Good(c)) return Tidy(c);
                        var title = SafeTitle(p);
                        if (Good(title) && title.Length <= 40) return Tidy(title);
                    }
                }
            }
            catch { }
            return FromExe(exe);
        }

        /// <summary>Saves the running game's icon to notes\icons and returns its file name, or null.</summary>
        public static string SaveIcon(string exe)
        {
            if (string.IsNullOrWhiteSpace(exe)) return null;
            try
            {
                foreach (var p in Process.GetProcessesByName(exe))
                {
                    using (p)
                    {
                        string path = null;
                        try { path = p.MainModule?.FileName; } catch { }
                        if (string.IsNullOrEmpty(path) || !System.IO.File.Exists(path)) continue;
                        using var icon = System.Drawing.Icon.ExtractAssociatedIcon(path);
                        if (icon == null) continue;
                        System.IO.Directory.CreateDirectory(NotesStore.IconsFolder);
                        var name = Regex.Replace(exe.ToLowerInvariant(), @"[^a-z0-9_-]", "_") + ".png";
                        using (var bmp = icon.ToBitmap()) bmp.Save(System.IO.Path.Combine(NotesStore.IconsFolder, name), System.Drawing.Imaging.ImageFormat.Png);
                        return name;
                    }
                }
            }
            catch { }
            return null;
        }

        private static string SafeTitle(Process p) { try { return p.MainWindowTitle; } catch { return null; } }

        private static bool Good(string s)
        {
            if (string.IsNullOrWhiteSpace(s)) return false;
            var t = s.Trim().ToLowerInvariant();
            if (t.Length < 2) return false;
            return !Generic.Any(g => t == g || t.StartsWith(g + " ") || t.Contains(g + "®") || (g.Length > 6 && t.Contains(g)));
        }

        private static string Tidy(string s)
        {
            s = Regex.Replace(s, @"[®™©]", "");
            s = Regex.Replace(s, @"\s*\(.*?\)\s*", " ");
            s = Regex.Replace(s, @"\s+", " ").Trim();
            return s.Length > 40 ? s.Substring(0, 40).Trim() : s;
        }

        /// <summary>"Cyberpunk2077" → "Cyberpunk 2077", "EldenRing-Win64-Shipping" → "Elden Ring".</summary>
        public static string FromExe(string exe)
        {
            var s = Regex.Replace(exe, @"(?i)([-_ ]?(win(32|64)|x64|x86|shipping|dx(11|12)|vulkan|launcher|client|game|retail))+$", "");
            s = Regex.Replace(s, @"(?i)([-_ ]?(win(32|64)|x64|x86|shipping|dx(11|12)|vulkan))+", "");
            s = s.Replace('_', ' ').Replace('-', ' ');
            s = Regex.Replace(s, @"(?<=[a-z])(?=[A-Z])|(?<=[A-Za-z])(?=\d)|(?<=\d)(?=[A-Za-z])", " ");
            s = Regex.Replace(s, @"\s+", " ").Trim();
            if (s.Length == 0) return null;
            return char.ToUpper(s[0]) + s.Substring(1);
        }
    }
}
