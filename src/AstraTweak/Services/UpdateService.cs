using System;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Reflection;
using System.Text.Json;
using System.Threading.Tasks;

namespace AstraTweak.Services;

public sealed record UpdateInfo(bool Available, string CurrentVersion, string LatestVersion, string? DownloadUrl, string? ReleaseUrl, string? Notes);

public static class UpdateService
{
    // Set this to your GitHub repo: "owner/repo"
    public const string Repo = "arapxd/AstraTweak";

    private static readonly HttpClient Http = CreateClient();

    private static HttpClient CreateClient()
    {
        var c = new HttpClient { Timeout = TimeSpan.FromSeconds(8) };
        c.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("AstraTweak", CurrentVersion()));
        c.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return c;
    }

    public static string CurrentVersion()
    {
        var asm = typeof(UpdateService).Assembly;
        var info = asm.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        var raw = info ?? asm.GetName().Version?.ToString() ?? "1.0.0";
        return raw.Split('+', ' ')[0].TrimStart('v', 'V');
    }

    public static async Task<UpdateInfo> CheckAsync()
    {
        var current = CurrentVersion();
        var releaseUrl = $"https://github.com/{Repo}/releases/latest";
        try
        {
            if (Repo.StartsWith("OWNER/", StringComparison.OrdinalIgnoreCase))
                return new UpdateInfo(false, current, current, null, releaseUrl, "GitHub repo is not configured.");

            using var res = await Http.GetAsync($"https://api.github.com/repos/{Repo}/releases/latest");
            if (!res.IsSuccessStatusCode)
                return new UpdateInfo(false, current, current, null, releaseUrl, $"GitHub: {(int)res.StatusCode}");

            await using var stream = await res.Content.ReadAsStreamAsync();
            using var doc = await JsonDocument.ParseAsync(stream);
            var root = doc.RootElement;
            var tag = root.TryGetProperty("tag_name", out var t) ? t.GetString() ?? "" : "";
            var latest = tag.TrimStart('v', 'V');
            var notes = root.TryGetProperty("body", out var b) ? b.GetString() : null;
            var html = root.TryGetProperty("html_url", out var h) ? h.GetString() : releaseUrl;

            string? download = null;
            if (root.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
            {
                foreach (var a in assets.EnumerateArray())
                {
                    var name = a.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "";
                    var url = a.TryGetProperty("browser_download_url", out var u) ? u.GetString() : null;
                    if (url == null) continue;
                    if (name.EndsWith("Setup.exe", StringComparison.OrdinalIgnoreCase)) { download = url; break; }
                    if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && download == null) download = url;
                }
            }
            download ??= html;

            var available = IsNewer(latest, current);
            return new UpdateInfo(available, current, latest, download, html, notes);
        }
        catch (Exception ex)
        {
            return new UpdateInfo(false, current, current, null, releaseUrl, ex.Message);
        }
    }

    public static void OpenUrl(string url)
    {
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); } catch { }
    }

    public static bool IsNewer(string latest, string current)
    {
        if (Version.TryParse(Normalize(latest), out var l) && Version.TryParse(Normalize(current), out var c))
            return l > c;
        return !string.Equals(latest?.Trim(), current?.Trim(), StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(latest);
    }

    private static string Normalize(string v)
    {
        var s = (v ?? "").Trim().TrimStart('v', 'V');
        // Version.TryParse needs up to 4 parts; "1.0" is ok.
        return s;
    }
}
