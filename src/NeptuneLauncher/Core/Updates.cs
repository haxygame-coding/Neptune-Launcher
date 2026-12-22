using System.Reflection;
using System.Text.Json;

namespace Neptune;

/// <summary>A newer launcher release published on GitHub, with its installer, release page and release notes.</summary>
public sealed record UpdateInfo(string Current, string Latest, string? InstallerUrl, string PageUrl, string Notes);

public sealed record UpdateDownloadProgress(long BytesDone, long BytesTotal, double Percent);

/// <summary>Checks the latest GitHub release of the launcher and compares it with the running version.</summary>
public static class UpdateService
{
    private const string ReleasesUrl =
        "https://api.github.com/repos/haxygame-coding/Neptune-Launcher/releases?per_page=20";

    private static readonly object Gate = new();
    private static Task<UpdateInfo?>? _startupCheck;
    private static readonly HttpClient Http = CreateHttp();
    private static readonly HttpClient DownloadHttp = CreateDownloadHttp();

    public static string CurrentVersion =>
        (typeof(UpdateService).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
         ?? "0.0.0").Split('+')[0];

    private static HttpClient CreateHttp()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd($"NeptuneLauncher/{CurrentVersion}");
        client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return client;
    }

    private static HttpClient CreateDownloadHttp()
    {
        var client = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
        client.DefaultRequestHeaders.UserAgent.ParseAdd($"NeptuneLauncher/{CurrentVersion}");
        return client;
    }

    /// <summary>Checks once per run for the startup prompt; network errors and rate limits stay silent.</summary>
    public static Task<UpdateInfo?> CheckOnceAsync()
    {
        lock (Gate)
        {
            _startupCheck ??= CheckQuietlyAsync();
            return _startupCheck;
        }
    }

    private static async Task<UpdateInfo?> CheckQuietlyAsync()
    {
        try
        {
            return await CheckAsync();
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>Returns the newer release, or null when this build is up to date. Throws when GitHub cannot be read.</summary>
    public static async Task<UpdateInfo?> CheckAsync(CancellationToken ct = default)
    {
        using var response = await Http.GetAsync(ReleasesUrl, ct);
        if (!response.IsSuccessStatusCode)
        {
            throw new InvalidOperationException($"GitHub answered {(int)response.StatusCode}.");
        }

        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        using var json = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
        if (json.RootElement.ValueKind != JsonValueKind.Array) return null;

        ReleaseInfo? newest = null;
        foreach (var release in json.RootElement.EnumerateArray())
        {
            // This project publishes its releases as pre-releases, so /releases/latest stays empty.
            if (release.TryGetProperty("draft", out var draft) && draft.ValueKind == JsonValueKind.True) continue;
            var info = ReadRelease(release);
            if (info is null) continue;
            if (newest is null || info.Version > newest.Version) newest = info;
        }

        if (newest is null || !TryParse(CurrentVersion, out var current) || newest.Version <= current) return null;
        return new UpdateInfo(CurrentVersion, newest.Tag, newest.InstallerUrl, newest.PageUrl, newest.Notes);
    }

    private sealed record ReleaseInfo(
        Version Version,
        string Tag,
        string? InstallerUrl,
        string PageUrl,
        string Notes);

    private static ReleaseInfo? ReadRelease(JsonElement release)
    {
        var tag = release.TryGetProperty("tag_name", out var tagValue) ? tagValue.GetString() ?? "" : "";
        var latest = tag.Trim().TrimStart('v', 'V');
        if (latest.Length == 0 || !TryParse(latest, out var version)) return null;

        var page = release.TryGetProperty("html_url", out var pageValue) ? pageValue.GetString() ?? "" : "";
        var notes = release.TryGetProperty("body", out var bodyValue) ? bodyValue.GetString() ?? "" : "";
        return new ReleaseInfo(version, latest, FindInstaller(release), page, notes);
    }

    /// <summary>Downloads the release installer into the temp folder and returns its path.</summary>
    public static async Task<string> DownloadInstallerAsync(
        UpdateInfo update,
        IProgress<UpdateDownloadProgress>? progress = null,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(update.InstallerUrl))
        {
            throw new InvalidOperationException("This release has no installer asset.");
        }

        var uri = new Uri(update.InstallerUrl, UriKind.Absolute);
        var fileName = Path.GetFileName(uri.LocalPath);
        if (string.IsNullOrWhiteSpace(fileName)) fileName = $"NeptuneLauncher-{update.Latest}-setup.exe";

        var directory = Path.Combine(Path.GetTempPath(), "NeptuneLauncher", "updates");
        Directory.CreateDirectory(directory);
        var target = Path.Combine(directory, fileName);

        using var response = await DownloadHttp.GetAsync(update.InstallerUrl, HttpCompletionOption.ResponseHeadersRead, ct);
        if (!response.IsSuccessStatusCode)
        {
            throw new InvalidOperationException($"GitHub answered {(int)response.StatusCode}.");
        }

        var total = response.Content.Headers.ContentLength ?? -1;
        await using var remote = await response.Content.ReadAsStreamAsync(ct);
        await using var file = new FileStream(target, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true);

        var buffer = new byte[81920];
        long done = 0;
        var lastReport = 0L;
        int read;
        while ((read = await remote.ReadAsync(buffer, ct)) > 0)
        {
            await file.WriteAsync(buffer.AsMemory(0, read), ct);
            done += read;

            if (progress is null || (done - lastReport < 65536 && done != total)) continue;
            lastReport = done;
            progress.Report(new UpdateDownloadProgress(done, total, total > 0 ? Math.Min(100d, done * 100d / total) : 0));
        }

        progress?.Report(new UpdateDownloadProgress(done, total, total > 0 ? 100 : 0));
        return target;
    }

    /// <summary>True when candidate is a newer SemVer than current. Pre-release suffixes are ignored.</summary>
    public static bool IsNewer(string candidate, string current) =>
        TryParse(candidate, out var candidateVersion) &&
        TryParse(current, out var currentVersion) &&
        candidateVersion > currentVersion;

    private static bool TryParse(string text, out Version version)
    {
        version = new Version(0, 0, 0, 0);
        var core = (text ?? "").Trim().TrimStart('v', 'V').Split('+')[0].Split('-')[0];
        var parts = core.Split('.');
        if (parts.Length is < 2 or > 4) return false;

        var numbers = new int[4];
        for (var index = 0; index < parts.Length; index++)
        {
            if (!int.TryParse(parts[index], out numbers[index]) || numbers[index] < 0) return false;
        }

        version = new Version(numbers[0], numbers[1], numbers[2], numbers[3]);
        return true;
    }

    private static string? FindInstaller(JsonElement root)
    {
        if (!root.TryGetProperty("assets", out var assets) || assets.ValueKind != JsonValueKind.Array) return null;

        foreach (var asset in assets.EnumerateArray())
        {
            var name = asset.TryGetProperty("name", out var nameValue) ? nameValue.GetString() ?? "" : "";
            if (!name.EndsWith("-setup.exe", StringComparison.OrdinalIgnoreCase)) continue;
            if (asset.TryGetProperty("browser_download_url", out var urlValue)) return urlValue.GetString();
        }

        return null;
    }
}
