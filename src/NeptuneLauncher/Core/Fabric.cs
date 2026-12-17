using System.Text.Json;

namespace Neptune;

public sealed class FabricClient
{
    private const string MetaUrl = "https://meta.fabricmc.net/v2";

    private readonly Paths _paths;

    public FabricClient(Paths paths) => _paths = paths;

    public async Task<List<string>> ListLoadersAsync(string mcVersion, CancellationToken ct = default)
    {
        var json = await Downloader.GetStringAsync($"{MetaUrl}/versions/loader/{Uri.EscapeDataString(mcVersion)}", ct);
        using var document = JsonDocument.Parse(json);

        var stable = new List<string>();
        var all = new List<string>();

        foreach (var entry in document.RootElement.EnumerateArray())
        {
            var loader = entry.GetProperty("loader");
            var version = loader.GetProperty("version").GetString() ?? "";
            if (version.Length == 0) continue;

            all.Add(version);
            if (loader.TryGetProperty("stable", out var isStable) && isStable.GetBoolean()) stable.Add(version);
        }

        return stable.Count > 0 ? stable : all;
    }

    public async Task<string> LatestStableAsync(string mcVersion, CancellationToken ct = default)
    {
        var loaders = await ListLoadersAsync(mcVersion, ct);
        return loaders.Count > 0
            ? loaders[0]
            : throw new InvalidOperationException($"Fabric has no loader for Minecraft {mcVersion}");
    }

    /// <summary>Stores the Fabric profile as a version that inherits from vanilla, then returns its id.</summary>
    public async Task<string> EnsureProfileAsync(string mcVersion, string? loaderVersion, CancellationToken ct = default)
    {
        var loader = loaderVersion?.Trim() ?? "";
        if (loader.Length == 0)
        {
            loader = await LatestStableAsync(mcVersion, ct);
        }
        else if (!File.Exists(ProfileFile(loader, mcVersion)))
        {
            // An unknown loader build (old or wrong data) falls back to the newest one for this game version.
            var loaders = await ListLoadersAsync(mcVersion, ct);
            if (loaders.Count == 0) throw new InvalidOperationException($"Fabric has no loader for Minecraft {mcVersion}");
            if (!loaders.Contains(loader)) loader = loaders[0];
        }

        var profileId = $"fabric-loader-{loader}-{mcVersion}";
        var file = ProfileFile(loader, mcVersion);
        if (File.Exists(file)) return profileId;

        var url = $"{MetaUrl}/versions/loader/{Uri.EscapeDataString(mcVersion)}/{Uri.EscapeDataString(loader)}/profile/json";
        var json = await Downloader.GetStringAsync(url, ct);

        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        await File.WriteAllTextAsync(file, json, ct);
        return profileId;
    }

    private string ProfileFile(string loader, string mcVersion) =>
        Path.Combine(_paths.Cache, "versions", $"fabric-loader-{loader}-{mcVersion}.json");
}
