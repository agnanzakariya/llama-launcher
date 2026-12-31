using System.Security.Cryptography;
using System.Text.Json.Nodes;

namespace LlamaLauncher;

/// <param name="SetupUrl">null bila rilis tidak punya installer yang cocok dan bisa diverifikasi.</param>
public sealed record UpdateInfo(Version Version, string PageUrl, string? SetupUrl, string? Sha256);

/// <summary>Mengecek dan mengunduh installer terbaru dari GitHub Releases.</summary>
public static class Updater
{
    const string Repo = "agnanzakariya/llama-launcher";
    const string Page = $"https://github.com/{Repo}/releases";

    static readonly HttpClient Http = CreateClient();

    static HttpClient CreateClient()
    {
        var http = new HttpClient { Timeout = TimeSpan.FromMinutes(15) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("LlamaLauncher");
        return http;
    }

    public static Version Current => Normalize(typeof(Updater).Assembly.GetName().Version!);
    /// <summary>true bila aplikasi ini dipasang dari installer SelfContained.</summary>
    public static bool SelfContained => File.Exists(Path.Combine(AppContext.BaseDirectory, "hostfxr.dll"));
    public static string DownloadDir => Path.Combine(Path.GetTempPath(), "LlamaLauncher-update");

    static Version Normalize(Version v) => new(v.Major, v.Minor, Math.Max(v.Build, 0));

    public static async Task<UpdateInfo?> CheckAsync()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var json = await Http.GetStringAsync($"https://api.github.com/repos/{Repo}/releases/latest", timeout.Token);
        return Parse(JsonNode.Parse(json), Current, SelfContained);
    }

    /// <summary>null bila rilis itu tidak lebih baru dari versi yang berjalan.</summary>
    public static UpdateInfo? Parse(JsonNode? release, Version current, bool selfContained)
    {
        var tag = (string?)release?["tag_name"] ?? "";
        if (!Version.TryParse(tag.TrimStart('v'), out var parsed)) return null;
        var version = Normalize(parsed);
        if (version <= current) return null;

        var name = $"LlamaLauncher-Setup-{version}{(selfContained ? "-SelfContained" : "")}.exe";
        var asset = (release!["assets"] as JsonArray ?? []).FirstOrDefault(a => (string?)a?["name"] == name);
        var url = (string?)asset?["browser_download_url"];
        var digest = (string?)asset?["digest"];
        // Hanya unduh dari repo ini, dan hanya bila ada checksum untuk diperiksa.
        var usable = url?.StartsWith($"{Page}/download/", StringComparison.OrdinalIgnoreCase) == true
            && digest?.StartsWith("sha256:") == true;
        return new(version, $"{Page}/tag/{Uri.EscapeDataString(tag)}", usable ? url : null, usable ? digest![7..] : null);
    }

    /// <summary>Mengunduh installer; melempar InvalidDataException bila checksum tidak cocok.</summary>
    public static async Task<string> DownloadAsync(string url, string sha256, string folder, IProgress<int>? progress = null)
    {
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, Path.GetFileName(new Uri(url).LocalPath));
        using var response = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead);
        response.EnsureSuccessStatusCode();
        var total = response.Content.Headers.ContentLength ?? 0;
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        await using (var input = await response.Content.ReadAsStreamAsync())
        await using (var output = File.Create(path))
        {
            var buffer = new byte[81920];
            long done = 0;
            for (int n; (n = await input.ReadAsync(buffer)) > 0;)
            {
                hash.AppendData(buffer, 0, n);
                await output.WriteAsync(buffer.AsMemory(0, n));
                done += n;
                if (total > 0) progress?.Report((int)(done * 100 / total));
            }
        }
        if (Convert.ToHexString(hash.GetHashAndReset()).Equals(sha256, StringComparison.OrdinalIgnoreCase)) return path;
        File.Delete(path);
        throw new InvalidDataException("The downloaded installer does not match its checksum.");
    }

    public static void CleanUp()
    {
        try { if (Directory.Exists(DownloadDir)) Directory.Delete(DownloadDir, true); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
