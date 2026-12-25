using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace Tempo.Core
{
    /// <summary>
    /// Update check against the project's GitHub releases. It asks GitHub for the latest release
    /// (no account, nothing about you is sent beyond a normal web request), and only installs when
    /// you click Update. The download must come from this repo's releases and match the SHA-256
    /// written in the release notes, or it's refused.
    /// </summary>
    public static class Updater
    {
        public const string Repo = "Hasan-kanaan/tempo";
        private static readonly string DownloadPrefix = $"https://github.com/{Repo}/releases/download/";

        public sealed record Release(Version Version, string SetupUrl, string Sha256, long Size);

        public static Version Current
        {
            get
            {
                var v = Assembly.GetEntryAssembly()?.GetName().Version ?? new Version(1, 0, 0);
                return new Version(v.Major, v.Minor, Math.Max(0, v.Build));
            }
        }

        private static HttpClient Client()
        {
            var c = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
            c.DefaultRequestHeaders.UserAgent.ParseAdd("Tempo-updater");
            c.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
            return c;
        }

        /// <summary>The newer release, or null when up to date, offline, or the release isn't usable.</summary>
        public static async Task<Release> CheckAsync()
        {
            try
            {
                using var c = Client();
                using var res = await c.GetAsync($"https://api.github.com/repos/{Repo}/releases/latest");
                if (!res.IsSuccessStatusCode) return null;
                using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
                var root = doc.RootElement;
                if (root.TryGetProperty("draft", out var d) && d.GetBoolean()) return null;
                if (root.TryGetProperty("prerelease", out var pr) && pr.GetBoolean()) return null;
                var tag = root.GetProperty("tag_name").GetString()?.TrimStart('v', 'V') ?? "";
                if (!Version.TryParse(tag, out var ver) || ver <= Current) return null;
                var body = root.TryGetProperty("body", out var b) ? b.GetString() ?? "" : "";
                var hash = Regex.Match(body, @"sha-?256\W*([0-9a-fA-F]{64})", RegexOptions.IgnoreCase);
                if (!hash.Success) return null;
                foreach (var a in root.GetProperty("assets").EnumerateArray())
                {
                    var name = a.GetProperty("name").GetString() ?? "";
                    var url = a.GetProperty("browser_download_url").GetString() ?? "";
                    if (name.StartsWith("Tempo-Setup", StringComparison.OrdinalIgnoreCase) && name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
                        && url.StartsWith(DownloadPrefix, StringComparison.Ordinal))
                        return new Release(ver, url, hash.Groups[1].Value.ToLowerInvariant(), a.GetProperty("size").GetInt64());
                }
            }
            catch { }
            return null;
        }

        /// <summary>Downloads the setup to a temp folder and checks its hash. Throws if anything is off.</summary>
        public static async Task<string> DownloadAsync(Release r, IProgress<double> progress)
        {
            if (r.Size <= 0 || r.Size > 300_000_000) throw new InvalidOperationException("The update file looks wrong.");
            var dir = Path.Combine(Path.GetTempPath(), "Tempo-update");
            Directory.CreateDirectory(dir);
            var path = Path.Combine(dir, $"Tempo-Setup-{r.Version}.exe");
            using (var c = Client())
            {
                c.Timeout = TimeSpan.FromMinutes(10);
                using var res = await c.GetAsync(r.SetupUrl, HttpCompletionOption.ResponseHeadersRead);
                res.EnsureSuccessStatusCode();
                await using var src = await res.Content.ReadAsStreamAsync();
                await using var dst = File.Create(path);
                var buf = new byte[81920]; long got = 0; int n;
                while ((n = await src.ReadAsync(buf)) > 0)
                {
                    await dst.WriteAsync(buf.AsMemory(0, n));
                    got += n;
                    if (got > r.Size + 1024) throw new InvalidOperationException("The update file is bigger than expected.");
                    progress?.Report((double)got / r.Size);
                }
            }
            await using (var fs = File.OpenRead(path))
            {
                var hex = Convert.ToHexString(await SHA256.HashDataAsync(fs)).ToLowerInvariant();
                if (hex != r.Sha256) { try { File.Delete(path); } catch { } throw new InvalidOperationException("The update didn't pass its safety check, so it wasn't installed."); }
            }
            return path;
        }

        /// <summary>Runs the setup quietly. It closes Tempo, replaces it and opens the new version.</summary>
        public static void RunSetup(string path) =>
            Process.Start(new ProcessStartInfo(path, "/S") { UseShellExecute = true });
    }
}
