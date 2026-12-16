using System;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Reflection;
using System.Text.Json;
using System.Threading.Tasks;

namespace AstraTweak.Services;

public sealed record UpdateInfo(bool Available, string CurrentVersion, string LatestVersion, string? DownloadUrl, string? ReleaseUrl, string? Notes, string? Digest = null, long Size = 0);

public static class UpdateService
{
    // Set this to your GitHub repo: "owner/repo"
    public const string Repo = "arapxd/AstraTweak";

    private static readonly HttpClient Http = CreateClient();
    public static UpdateInfo? LastResult { get; private set; }
    public static DateTimeOffset? LastChecked { get; private set; }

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
            string? digest = null;
            long size = 0;
            if (root.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
            {
                foreach (var a in assets.EnumerateArray())
                {
                    var name = a.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "";
                    var url = a.TryGetProperty("browser_download_url", out var u) ? u.GetString() : null;
                    if (url == null) continue;
                    var pick = name.EndsWith("Setup.exe", StringComparison.OrdinalIgnoreCase)
                               || (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && download == null);
                    if (!pick) continue;
                    download = url;
                    if (a.TryGetProperty("digest", out var d)) digest = d.GetString();
                    if (a.TryGetProperty("size", out var sz) && sz.TryGetInt64(out var s)) size = s;
                    if (name.EndsWith("Setup.exe", StringComparison.OrdinalIgnoreCase)) break;
                }
            }
            download ??= html;

            var available = IsNewer(latest, current);
            var info = new UpdateInfo(available, current, latest, download, html, notes, digest, size);
            LastResult = info; LastChecked = DateTimeOffset.Now;
            return info;
        }
        catch (Exception ex)
        {
            var info = new UpdateInfo(false, current, current, null, releaseUrl, ex.Message);
            LastResult = info; LastChecked = DateTimeOffset.Now;
            return info;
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

    /// <summary>Downloads the release installer and verifies its SHA-256 digest against the GitHub asset digest when available.</summary>
    public static async Task<(bool Ok, string Message, string? FilePath)> DownloadAsync(UpdateInfo info, IProgress<double>? progress = null, CancellationToken ct = default)
    {
        if (string.IsNullOrEmpty(info.DownloadUrl))
            return (false, "İndirme bağlantısı yok.", null);

        string? temp = null;
        try
        {
            using var client = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
            client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("AstraTweak", CurrentVersion()));
            using var res = await client.GetAsync(info.DownloadUrl, HttpCompletionOption.ResponseHeadersRead, ct);
            if (!res.IsSuccessStatusCode) return (false, $"İndirme hatası: {(int)res.StatusCode}", null);

            var total = res.Content.Headers.ContentLength ?? info.Size;
            var fileName = info.DownloadUrl.Split('/').Last().Split('?')[0];
            if (string.IsNullOrWhiteSpace(fileName)) fileName = "AstraTweak-Setup.exe";
            temp = Path.Combine(Path.GetTempPath(), fileName);
            await using (var input = await res.Content.ReadAsStreamAsync(ct))
            await using (var output = File.Create(temp))
            {
                var buffer = new byte[81920];
                long read = 0;
                int n;
                while ((n = await input.ReadAsync(buffer, ct)) > 0)
                {
                    await output.WriteAsync(buffer.AsMemory(0, n), ct);
                    read += n;
                    if (total > 0) progress?.Report(Math.Clamp((double)read / total, 0, 1));
                }
            }

            // SHA-256 check when GitHub published an asset digest ("sha256:<hex>").
            if (!string.IsNullOrWhiteSpace(info.Digest))
            {
                var expected = info.Digest.Replace("sha256:", "", StringComparison.OrdinalIgnoreCase).Trim();
                using var sha = System.Security.Cryptography.SHA256.Create();
                await using var fs = File.OpenRead(temp);
                var actual = Convert.ToHexString(await sha.ComputeHashAsync(fs, ct));
                if (!string.Equals(actual, expected, StringComparison.OrdinalIgnoreCase))
                {
                    try { File.Delete(temp); } catch { }
                    return (false, "SHA-256 doğrulaması başarısız. Dosya silindi.", null);
                }
            }

            progress?.Report(1);
            return (true, info.Digest != null ? "İndirildi ve SHA-256 doğrulandı." : "İndirildi (hash bilgisi yayınlanmamış).", temp);
        }
        catch (Exception ex)
        {
            return (false, ex.Message, null);
        }
    }
}
