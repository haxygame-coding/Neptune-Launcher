using System.Text.Json;
using System.Text.Json.Serialization;

namespace Neptune;

public sealed class ModsClient
{
    private const string CurseForgeApi = "https://api.curseforge.com/v1";
    private const string ModrinthApi = "https://api.modrinth.com/v2";
    private const int CurseForgeModClass = 6;

    private readonly SettingsStore _settings;
    private readonly InstanceStore _instances;

    public ModsClient(SettingsStore settings, InstanceStore instances)
    {
        _settings = settings;
        _instances = instances;
    }

    private static string LoaderTag(Loader loader) => loader switch
    {
        Loader.Fabric => "fabric",
        Loader.Forge => "forge",
        Loader.NeoForge => "neoforge",
        _ => ""
    };

    /// <summary>CurseForge numbers: 1 Forge, 4 Fabric, 6 NeoForge.</summary>
    private static int CurseForgeLoaderId(Loader loader) => loader switch
    {
        Loader.Forge => 1,
        Loader.Fabric => 4,
        Loader.NeoForge => 6,
        _ => 0
    };

    public async Task<List<ModSearchResult>> SearchAsync(
        ModSource source,
        string query,
        string mcVersion,
        Loader loader,
        CancellationToken ct = default)
    {
        return source == ModSource.CurseForge
            ? await SearchCurseForgeAsync(query, mcVersion, loader, ct)
            : await SearchModrinthAsync(query, mcVersion, loader, ct);
    }

    private async Task<List<ModSearchResult>> SearchModrinthAsync(string query, string mcVersion, Loader loader, CancellationToken ct)
    {
        var facets = new List<List<string>> { new() { "project_type:mod" } };
        var tag = LoaderTag(loader);
        if (tag.Length > 0) facets.Add(new List<string> { $"categories:{tag}" });
        if (!string.IsNullOrEmpty(mcVersion)) facets.Add(new List<string> { $"versions:{mcVersion}" });

        var url = $"{ModrinthApi}/search?query={Uri.EscapeDataString(query)}&limit=20&index=relevance" +
                  $"&facets={Uri.EscapeDataString(JsonSerializer.Serialize(facets))}";
        var json = await Downloader.GetStringAsync(url, ct);
        using var document = JsonDocument.Parse(json);

        var results = new List<ModSearchResult>();
        foreach (var hit in document.RootElement.GetProperty("hits").EnumerateArray())
        {
            results.Add(new ModSearchResult
            {
                ProjectId = hit.GetProperty("project_id").GetString() ?? "",
                Source = ModSource.Modrinth,
                Name = hit.GetProperty("title").GetString() ?? "",
                Summary = hit.TryGetProperty("description", out var description) ? description.GetString() ?? "" : "",
                IconUrl = hit.TryGetProperty("icon_url", out var icon) ? icon.GetString() : null,
                Downloads = hit.TryGetProperty("downloads", out var downloads) ? downloads.GetInt64() : 0,
                Author = hit.TryGetProperty("author", out var author) ? author.GetString() ?? "" : ""
            });
        }

        return results;
    }

    private async Task<List<ModSearchResult>> SearchCurseForgeAsync(string query, string mcVersion, Loader loader, CancellationToken ct)
    {
        var key = RequireCurseForgeKey();

        var loaderId = CurseForgeLoaderId(loader);
        var url = $"{CurseForgeApi}/mods/search?gameId=432&classId={CurseForgeModClass}" +
                  $"&searchFilter={Uri.EscapeDataString(query)}&sortField=2&sortOrder=desc&pageSize=20" +
                  (loaderId == 0 ? "" : $"&modLoaderType={loaderId}") +
                  (string.IsNullOrEmpty(mcVersion) ? "" : $"&gameVersion={Uri.EscapeDataString(mcVersion)}");

        var json = await GetCurseForgeAsync(url, key, ct);
        using var document = JsonDocument.Parse(json);

        var results = new List<ModSearchResult>();
        foreach (var mod in document.RootElement.GetProperty("data").EnumerateArray())
        {
            results.Add(new ModSearchResult
            {
                ProjectId = mod.GetProperty("id").GetInt64().ToString(),
                Source = ModSource.CurseForge,
                Name = mod.GetProperty("name").GetString() ?? "",
                Summary = mod.TryGetProperty("summary", out var summary) ? summary.GetString() ?? "" : "",
                IconUrl = mod.TryGetProperty("logo", out var logo) && logo.TryGetProperty("thumbnailUrl", out var thumb)
                    ? thumb.GetString()
                    : null,
                Downloads = mod.TryGetProperty("downloadCount", out var count) ? count.GetInt64() : 0,
                Author = mod.TryGetProperty("authors", out var authors) && authors.GetArrayLength() > 0
                    ? authors[0].GetProperty("name").GetString() ?? ""
                    : ""
            });
        }

        return results;
    }

    public async Task<List<ModFile>> FilesAsync(
        ModSource source,
        string projectId,
        string mcVersion,
        Loader loader,
        CancellationToken ct = default)
    {
        return source == ModSource.CurseForge
            ? await CurseForgeFilesAsync(projectId, mcVersion, loader, ct)
            : await ModrinthFilesAsync(projectId, mcVersion, loader, ct);
    }

    private async Task<List<ModFile>> ModrinthFilesAsync(string projectId, string mcVersion, Loader loader, CancellationToken ct)
    {
        var gameVersions = Uri.EscapeDataString(JsonSerializer.Serialize(new[] { mcVersion }));
        var loaders = Uri.EscapeDataString(JsonSerializer.Serialize(new[] { LoaderTag(loader) }));
        var json = await Downloader.GetStringAsync(
            $"{ModrinthApi}/project/{projectId}/version?game_versions={gameVersions}&loaders={loaders}", ct);

        using var document = JsonDocument.Parse(json);
        var files = new List<ModFile>();

        foreach (var version in document.RootElement.EnumerateArray())
        {
            var fileList = version.GetProperty("files").EnumerateArray().ToList();
            var primary = fileList.FirstOrDefault(file => file.TryGetProperty("primary", out var isPrimary) && isPrimary.GetBoolean());
            if (primary.ValueKind == JsonValueKind.Undefined) primary = fileList.FirstOrDefault();
            if (primary.ValueKind == JsonValueKind.Undefined) continue;

            var url = primary.GetProperty("url").GetString() ?? "";
            if (url.Length == 0) continue;

            files.Add(new ModFile
            {
                VersionId = version.GetProperty("id").GetString() ?? "",
                VersionNumber = version.TryGetProperty("version_number", out var number) ? number.GetString() ?? "" : "",
                FileName = primary.GetProperty("filename").GetString() ?? "",
                Url = url,
                GameVersions = ReadStrings(version, "game_versions"),
                Loaders = ReadStrings(version, "loaders")
            });
        }

        return files;
    }

    private async Task<List<ModFile>> CurseForgeFilesAsync(string projectId, string mcVersion, Loader loader, CancellationToken ct)
    {
        var key = RequireCurseForgeKey();
        var loaderId = CurseForgeLoaderId(loader);
        var url = $"{CurseForgeApi}/mods/{projectId}/files?pageSize=50" +
                  (loaderId == 0 ? "" : $"&modLoaderType={loaderId}") +
                  (string.IsNullOrEmpty(mcVersion) ? "" : $"&gameVersion={Uri.EscapeDataString(mcVersion)}");

        var json = await GetCurseForgeAsync(url, key, ct);
        using var document = JsonDocument.Parse(json);

        var files = new List<ModFile>();
        foreach (var file in document.RootElement.GetProperty("data").EnumerateArray())
        {
            var downloadUrl = file.TryGetProperty("downloadUrl", out var value) ? value.GetString() : null;
            if (string.IsNullOrEmpty(downloadUrl)) continue; // the author blocked third-party downloads

            files.Add(new ModFile
            {
                VersionId = file.GetProperty("id").GetInt64().ToString(),
                VersionNumber = file.TryGetProperty("displayName", out var name) ? name.GetString() ?? "" : "",
                FileName = file.GetProperty("fileName").GetString() ?? "",
                Url = downloadUrl,
                GameVersions = ReadStrings(file, "gameVersions"),
                Loaders = new List<string> { loader.ToString().ToLowerInvariant() }
            });
        }

        return files;
    }

    public async Task<List<InstalledMod>> InstallAsync(
        string instanceId,
        ModSearchResult result,
        ModFile file,
        CancellationToken ct = default)
    {
        var instance = _instances.Get(instanceId)
                       ?? throw new InvalidOperationException($"Unknown instance: {instanceId}");

        var modsDir = _instances.ModsDir(instanceId);
        Directory.CreateDirectory(modsDir);
        await Downloader.DownloadAsync(file.Url, Path.Combine(modsDir, file.FileName), 0, ct);

        var mod = new InstalledMod
        {
            ProjectId = result.ProjectId,
            Source = result.Source,
            Name = result.Name,
            VersionId = file.VersionId,
            VersionNumber = file.VersionNumber,
            FileName = file.FileName,
            Url = file.Url,
            IconUrl = result.IconUrl
        };

        instance.Mods.RemoveAll(item => item.FileName == mod.FileName);
        instance.Mods.Add(mod);
        _instances.Save(instance);
        return instance.Mods;
    }

    public List<InstalledMod> Uninstall(string instanceId, string fileName)
    {
        var instance = _instances.Get(instanceId)
                       ?? throw new InvalidOperationException($"Unknown instance: {instanceId}");

        var path = Path.Combine(_instances.ModsDir(instanceId), fileName);
        if (File.Exists(path)) File.Delete(path);

        instance.Mods.RemoveAll(item => item.FileName == fileName);
        _instances.Save(instance);
        return instance.Mods;
    }

    private string RequireCurseForgeKey()
    {
        var key = _settings.Current.CurseForgeApiKey.Trim();
        return key.Length > 0
            ? key
            : throw new InvalidOperationException("Add a CurseForge API key in Settings to search CurseForge.");
    }

    private static async Task<string> GetCurseForgeAsync(string url, string key, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Add("x-api-key", key);
        request.Headers.Accept.ParseAdd("application/json");

        using var response = await Downloader.Http.SendAsync(request, ct);
        if (!response.IsSuccessStatusCode)
        {
            throw new InvalidOperationException($"CurseForge refused the request ({(int)response.StatusCode}). Check the API key.");
        }

        return await response.Content.ReadAsStringAsync(ct);
    }

    private static List<string> ReadStrings(JsonElement element, string property) =>
        element.TryGetProperty(property, out var array) && array.ValueKind == JsonValueKind.Array
            ? array.EnumerateArray().Select(item => item.GetString() ?? "").Where(item => item.Length > 0).ToList()
            : new List<string>();
}
