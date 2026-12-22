using System.Collections.Concurrent;
using System.IO.Compression;
using System.Net;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace Neptune;

public sealed class ModsClient
{
    private const string CurseForgeApi = "https://api.curseforge.com/v1";
    private const string ModrinthApi = "https://api.modrinth.com/v2";

    private readonly SettingsStore _settings;
    private readonly InstanceStore _instances;
    private readonly ConcurrentDictionary<string, (string? Client, string? Server)> _sides = new();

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

    private static string ModrinthProjectType(ModKind kind) => kind switch
    {
        ModKind.Modpack => "modpack",
        ModKind.Shader => "shader",
        ModKind.ResourcePack => "resourcepack",
        _ => "mod"
    };

    private static int CurseForgeClassId(ModKind kind) => kind switch
    {
        ModKind.Modpack => 4471,
        ModKind.Shader => 6552,
        ModKind.ResourcePack => 12,
        _ => 6
    };

    private static bool SupportsLoaders(ModKind kind) => kind is ModKind.Mod or ModKind.Modpack;

    public async Task<List<ModSearchResult>> SearchAsync(
        ModSource source,
        ModKind kind,
        string query,
        string mcVersion,
        Loader loader,
        bool popular = false,
        CancellationToken ct = default)
    {
        if (loader == Loader.Vanilla && kind == ModKind.Mod)
        {
            throw new InvalidOperationException(
                "Vanilla instances cannot take mods. Pick a Fabric, Forge or NeoForge instance for mods, or search resource packs, shaders and modpacks.");
        }

        var results = source == ModSource.CurseForge
            ? await SearchCurseForgeAsync(kind, query, mcVersion, loader, popular, ct)
            : await SearchModrinthAsync(kind, query, mcVersion, loader, popular, ct);

        if (source == ModSource.Modrinth) await FillSidesAsync(results, ct);
        return results;
    }

    private async Task<List<ModSearchResult>> SearchModrinthAsync(
        ModKind kind,
        string query,
        string mcVersion,
        Loader loader,
        bool popular,
        CancellationToken ct)
    {
        var facets = new List<List<string>> { new() { $"project_type:{ModrinthProjectType(kind)}" } };
        var tag = LoaderTag(loader);
        if (SupportsLoaders(kind) && tag.Length > 0) facets.Add(new List<string> { $"categories:{tag}" });
        if (!string.IsNullOrEmpty(mcVersion)) facets.Add(new List<string> { $"versions:{mcVersion}" });

        var index = popular ? "downloads" : "relevance";
        var url = $"{ModrinthApi}/search?query={Uri.EscapeDataString(query)}&limit=20&index={index}" +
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
                Kind = kind,
                Name = hit.GetProperty("title").GetString() ?? "",
                Summary = hit.TryGetProperty("description", out var description) ? description.GetString() ?? "" : "",
                IconUrl = hit.TryGetProperty("icon_url", out var icon) ? icon.GetString() : null,
                Downloads = hit.TryGetProperty("downloads", out var downloads) ? downloads.GetInt64() : 0,
                Author = hit.TryGetProperty("author", out var author) ? author.GetString() ?? "" : ""
            });
        }

        return results;
    }

    private async Task<List<ModSearchResult>> SearchCurseForgeAsync(
        ModKind kind,
        string query,
        string mcVersion,
        Loader loader,
        bool popular,
        CancellationToken ct)
    {
        var key = RequireCurseForgeKey();

        var loaderId = SupportsLoaders(kind) ? CurseForgeLoaderId(loader) : 0;
        var sortField = popular ? 6 : 2; // 6 Total Downloads, 2 Popularity
        var url = $"{CurseForgeApi}/mods/search?gameId=432&classId={CurseForgeClassId(kind)}" +
                  $"&searchFilter={Uri.EscapeDataString(query)}&sortField={sortField}&sortOrder=desc&pageSize=20" +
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
                Kind = kind,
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

    /// <summary>Modrinth search hits have no side field, so the project of each hit is read once and cached.</summary>
    private async Task FillSidesAsync(List<ModSearchResult> results, CancellationToken ct)
    {
        var missing = results
            .Where(result => result.Source == ModSource.Modrinth && !_sides.ContainsKey(result.ProjectId))
            .Select(result => result.ProjectId)
            .Distinct()
            .ToList();

        await Downloader.ForEachLimitAsync(missing, 6, async projectId =>
        {
            try
            {
                var json = await Downloader.GetStringAsync($"{ModrinthApi}/project/{projectId}", ct);
                using var document = JsonDocument.Parse(json);
                var root = document.RootElement;
                _sides[projectId] = (
                    root.TryGetProperty("client_side", out var client) ? client.GetString() : null,
                    root.TryGetProperty("server_side", out var server) ? server.GetString() : null);
            }
            catch (Exception)
            {
                // The side is extra information; a failed lookup must not hide the result.
            }
        });

        foreach (var result in results)
        {
            if (result.Source != ModSource.Modrinth) continue;
            if (_sides.TryGetValue(result.ProjectId, out var side))
            {
                result.ClientSide = side.Client;
                result.ServerSide = side.Server;
            }
        }
    }

    public async Task<ModDetails> DetailsAsync(ModSource source, string projectId, CancellationToken ct = default)
    {
        if (source == ModSource.CurseForge)
        {
            var key = RequireCurseForgeKey();
            var json = await GetCurseForgeAsync($"{CurseForgeApi}/mods/{projectId}", key, ct);
            using var document = JsonDocument.Parse(json);
            var mod = document.RootElement.GetProperty("data");
            return new ModDetails
            {
                Name = mod.TryGetProperty("name", out var name) ? name.GetString() ?? "" : "",
                Summary = mod.TryGetProperty("summary", out var summary) ? summary.GetString() ?? "" : "",
                Description = Truncate(StripHtml(mod.TryGetProperty("description", out var description) ? description.GetString() ?? "" : ""), 6000)
            };
        }

        var projectJson = await Downloader.GetStringAsync($"{ModrinthApi}/project/{projectId}", ct);
        using var project = JsonDocument.Parse(projectJson);
        var root = project.RootElement;
        return new ModDetails
        {
            Name = root.TryGetProperty("title", out var title) ? title.GetString() ?? "" : "",
            Summary = root.TryGetProperty("description", out var text) ? text.GetString() ?? "" : "",
            Description = Truncate(root.TryGetProperty("body", out var body) ? body.GetString() ?? "" : "", 6000),
            ClientSide = root.TryGetProperty("client_side", out var client) ? client.GetString() : null,
            ServerSide = root.TryGetProperty("server_side", out var server) ? server.GetString() : null
        };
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

    /// <summary>Every published file, with no version or loader filter, for the manual version picker.</summary>
    public async Task<List<ModFile>> AllFilesAsync(
        ModSource source,
        string projectId,
        CancellationToken ct = default)
    {
        return source == ModSource.CurseForge
            ? await CurseForgeFilesAsync(projectId, "", Loader.Vanilla, ct)
            : await ModrinthFilesAsync(projectId, "", Loader.Vanilla, ct);
    }

    private async Task<List<ModFile>> ModrinthFilesAsync(string projectId, string mcVersion, Loader loader, CancellationToken ct)
    {
        var query = new List<string>();
        if (!string.IsNullOrEmpty(mcVersion))
        {
            query.Add($"game_versions={Uri.EscapeDataString(JsonSerializer.Serialize(new[] { mcVersion }))}");
        }

        var tag = LoaderTag(loader);
        if (tag.Length > 0)
        {
            query.Add($"loaders={Uri.EscapeDataString(JsonSerializer.Serialize(new[] { tag }))}");
        }

        var url = $"{ModrinthApi}/project/{projectId}/version" + (query.Count > 0 ? "?" + string.Join("&", query) : "");
        var json = await Downloader.GetStringAsync(url, ct);

        using var document = JsonDocument.Parse(json);
        var files = new List<ModFile>();

        foreach (var version in document.RootElement.EnumerateArray())
        {
            var file = ParseModrinthVersion(version);
            if (file is not null) files.Add(file);
        }

        return files;
    }

    private static ModFile? ParseModrinthVersion(JsonElement version)
    {
        var fileList = version.GetProperty("files").EnumerateArray().ToList();
        var primary = fileList.FirstOrDefault(file => file.TryGetProperty("primary", out var isPrimary) && isPrimary.GetBoolean());
        if (primary.ValueKind == JsonValueKind.Undefined) primary = fileList.FirstOrDefault();
        if (primary.ValueKind == JsonValueKind.Undefined) return null;

        var urlValue = primary.GetProperty("url").GetString() ?? "";
        if (urlValue.Length == 0) return null;

        return new ModFile
        {
            VersionId = version.GetProperty("id").GetString() ?? "",
            VersionNumber = version.TryGetProperty("version_number", out var number) ? number.GetString() ?? "" : "",
            FileName = primary.GetProperty("filename").GetString() ?? "",
            Url = urlValue,
            GameVersions = ReadStrings(version, "game_versions"),
            Loaders = ReadStrings(version, "loaders"),
            Dependencies = ReadModrinthDependencies(version),
            Published = version.TryGetProperty("date_published", out var published) &&
                        published.TryGetDateTimeOffset(out var publishedAt)
                ? publishedAt
                : null
        };
    }

    private static List<ModDependency> ReadModrinthDependencies(JsonElement version)
    {
        var result = new List<ModDependency>();
        if (!version.TryGetProperty("dependencies", out var dependencies) || dependencies.ValueKind != JsonValueKind.Array)
        {
            return result;
        }

        foreach (var dependency in dependencies.EnumerateArray())
        {
            var type = dependency.TryGetProperty("dependency_type", out var typeElement) ? typeElement.GetString() ?? "" : "";
            if (type != "required") continue;

            var projectId = dependency.TryGetProperty("project_id", out var project) ? project.GetString() ?? "" : "";
            var versionId = dependency.TryGetProperty("version_id", out var versionElement) ? versionElement.GetString() : null;
            if (projectId.Length == 0 && string.IsNullOrEmpty(versionId)) continue;

            result.Add(new ModDependency { ProjectId = projectId, VersionId = versionId, Type = type });
        }

        return result;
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
                Loaders = new List<string> { loader.ToString().ToLowerInvariant() },
                Dependencies = ReadCurseForgeDependencies(file),
                Published = file.TryGetProperty("fileDate", out var date) &&
                            date.TryGetDateTimeOffset(out var publishedAt)
                    ? publishedAt
                    : null
            });
        }

        return files;
    }

    private static List<ModDependency> ReadCurseForgeDependencies(JsonElement file)
    {
        var result = new List<ModDependency>();
        if (!file.TryGetProperty("dependencies", out var dependencies) || dependencies.ValueKind != JsonValueKind.Array)
        {
            return result;
        }

        foreach (var dependency in dependencies.EnumerateArray())
        {
            if (!dependency.TryGetProperty("modId", out var modId) || modId.ValueKind != JsonValueKind.Number) continue;
            var relation = dependency.TryGetProperty("relationType", out var relationElement) &&
                           relationElement.ValueKind == JsonValueKind.Number
                ? relationElement.GetInt32()
                : 0;
            if (relation != 3) continue; // 3 = RequiredDependency

            result.Add(new ModDependency { ProjectId = modId.GetInt64().ToString(), Type = "required" });
        }

        return result;
    }

    public async Task<List<InstalledMod>> InstallAsync(
        string instanceId,
        ModKind kind,
        ModSearchResult result,
        ModFile file,
        CancellationToken ct = default)
    {
        if (kind == ModKind.Modpack)
        {
            throw new InvalidOperationException("Modpacks go into a new instance; use InstallModpackAsync.");
        }

        var instance = _instances.Get(instanceId)
                       ?? throw new InvalidOperationException($"Unknown instance: {instanceId}");

        if (instance.Loader == Loader.Vanilla && kind == ModKind.Mod)
        {
            throw new InvalidOperationException("Vanilla instances cannot take mods. Pick a Fabric, Forge or NeoForge instance.");
        }

        var dir = kind switch
        {
            ModKind.Shader => _instances.ShaderPacksDir(instanceId),
            ModKind.ResourcePack => _instances.ResourcePacksDir(instanceId),
            _ => _instances.ModsDir(instanceId)
        };

        Directory.CreateDirectory(dir);
        var dest = Path.Combine(dir, file.FileName);
        if (File.Exists(dest + ".disabled")) File.Delete(dest + ".disabled");
        await Downloader.DownloadAsync(file.Url, dest, 0, ct);

        if (kind != ModKind.Mod) return instance.Mods;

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

        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (result.ProjectId.Length > 0) visited.Add(result.ProjectId);
        await InstallDependenciesAsync(instance, result.Source, file, visited, 0, ct);
        return instance.Mods;
    }

    /// <summary>Installs the required dependencies of a mod, then their own dependencies.</summary>
    private async Task InstallDependenciesAsync(
        Instance instance,
        ModSource source,
        ModFile file,
        HashSet<string> visited,
        int depth,
        CancellationToken ct)
    {
        if (depth > 8) return;

        foreach (var dependency in file.Dependencies)
        {
            if (dependency.Type != "required") continue;
            if (dependency.ProjectId.Length > 0 && visited.Contains(dependency.ProjectId)) continue;

            var resolved = await ResolveDependencyAsync(source, dependency, instance, ct);
            if (resolved is null) continue;

            var (dependencyResult, dependencyFile) = resolved.Value;
            if (dependencyResult.ProjectId.Length > 0 && !visited.Add(dependencyResult.ProjectId)) continue;
            if (dependencyResult.ProjectId.Length > 0 &&
                instance.Mods.Any(mod => mod.ProjectId.Length > 0 && mod.ProjectId == dependencyResult.ProjectId))
            {
                continue;
            }

            if (instance.Mods.Any(mod => mod.FileName == dependencyFile.FileName)) continue;

            var dir = _instances.ModsDir(instance.Id);
            Directory.CreateDirectory(dir);
            var dest = Path.Combine(dir, dependencyFile.FileName);
            if (File.Exists(dest)) continue;

            await Downloader.DownloadAsync(dependencyFile.Url, dest, 0, ct);
            instance.Mods.Add(new InstalledMod
            {
                ProjectId = dependencyResult.ProjectId,
                Source = source,
                Name = dependencyResult.Name,
                VersionId = dependencyFile.VersionId,
                VersionNumber = dependencyFile.VersionNumber,
                FileName = dependencyFile.FileName,
                Url = dependencyFile.Url,
                IconUrl = dependencyResult.IconUrl
            });
            _instances.Save(instance);

            await InstallDependenciesAsync(instance, source, dependencyFile, visited, depth + 1, ct);
        }
    }

    private async Task<(ModSearchResult Result, ModFile File)?> ResolveDependencyAsync(
        ModSource source,
        ModDependency dependency,
        Instance instance,
        CancellationToken ct)
    {
        if (source == ModSource.Modrinth)
        {
            var projectId = dependency.ProjectId;
            ModFile? file = null;

            if (!string.IsNullOrEmpty(dependency.VersionId))
            {
                try
                {
                    var json = await Downloader.GetStringAsync($"{ModrinthApi}/version/{dependency.VersionId}", ct);
                    using var document = JsonDocument.Parse(json);
                    var versionElement = document.RootElement;
                    if (projectId.Length == 0 && versionElement.TryGetProperty("project_id", out var project))
                    {
                        projectId = project.GetString() ?? "";
                    }

                    file = ParseModrinthVersion(versionElement);
                }
                catch (Exception) when (projectId.Length > 0)
                {
                    // A pinned version can be removed; the project lookup below finds another one.
                }
            }

            if (file is null && projectId.Length > 0)
            {
                var files = await ModrinthFilesAsync(projectId, instance.McVersion, instance.Loader, ct);
                file = files.FirstOrDefault();
            }

            if (projectId.Length == 0 || file is null) return null;

            var details = await DetailsAsync(ModSource.Modrinth, projectId, ct);
            var result = new ModSearchResult
            {
                ProjectId = projectId,
                Source = ModSource.Modrinth,
                Kind = ModKind.Mod,
                Name = details.Name.Length > 0 ? details.Name : projectId,
                Summary = details.Summary
            };
            return (result, file);
        }
        else
        {
            var projectId = dependency.ProjectId;
            if (projectId.Length == 0) return null;

            var files = await CurseForgeFilesAsync(projectId, instance.McVersion, instance.Loader, ct);
            var file = files.FirstOrDefault();
            if (file is null) return null;

            var details = await DetailsAsync(ModSource.CurseForge, projectId, ct);
            var result = new ModSearchResult
            {
                ProjectId = projectId,
                Source = ModSource.CurseForge,
                Kind = ModKind.Mod,
                Name = details.Name.Length > 0 ? details.Name : projectId,
                Summary = details.Summary
            };
            return (result, file);
        }
    }

    /// <summary>
    /// Installs a modpack into a new instance: the pack picks the game version, the loader and every file,
    /// so it never touches the instance that is currently selected.
    /// </summary>
    public async Task<Instance> InstallModpackAsync(
        ModSearchResult result,
        ModFile file,
        Action<string>? progress = null,
        CancellationToken ct = default)
    {
        if (result.Kind != ModKind.Modpack)
        {
            throw new InvalidOperationException("That item is not a modpack.");
        }

        progress?.Invoke($"Downloading modpack {result.Name}...");
        var temp = Path.Combine(Path.GetTempPath(), $"neptune-modpack-{Guid.NewGuid():N}.zip");
        try
        {
            await Downloader.DownloadAsync(file.Url, temp, 0, ct);
            return result.Source == ModSource.CurseForge
                ? await InstallCurseForgePackAsync(result, temp, progress, ct)
                : await InstallModrinthPackAsync(result, temp, progress, ct);
        }
        finally
        {
            if (File.Exists(temp)) File.Delete(temp);
        }
    }

    private async Task<Instance> InstallModrinthPackAsync(
        ModSearchResult result,
        string zipPath,
        Action<string>? progress,
        CancellationToken ct)
    {
        using var zip = ZipFile.OpenRead(zipPath);
        var indexEntry = zip.GetEntry("modrinth.index.json")
            ?? throw new InvalidOperationException("This file is not a Modrinth modpack: modrinth.index.json is missing.");
        using var indexDocument = JsonDocument.Parse(ReadEntryText(indexEntry));
        var root = indexDocument.RootElement;

        var packName = ReadString(root, "name");
        if (packName.Length == 0) packName = result.Name;

        var mcVersion = "";
        var loader = Loader.Vanilla;
        string? loaderVersion = null;
        if (root.TryGetProperty("dependencies", out var dependencies) && dependencies.ValueKind == JsonValueKind.Object)
        {
            mcVersion = ReadString(dependencies, "minecraft");
            if (dependencies.TryGetProperty("fabric-loader", out var fabric) && fabric.ValueKind == JsonValueKind.String)
            {
                loader = Loader.Fabric;
                loaderVersion = fabric.GetString();
            }
            else if (dependencies.TryGetProperty("neoforge", out var neo) && neo.ValueKind == JsonValueKind.String)
            {
                loader = Loader.NeoForge;
                loaderVersion = neo.GetString();
            }
            else if (dependencies.TryGetProperty("forge", out var forge) && forge.ValueKind == JsonValueKind.String)
            {
                loader = Loader.Forge;
                loaderVersion = forge.GetString();
            }
            else if (dependencies.TryGetProperty("quilt-loader", out _))
            {
                throw new InvalidOperationException("Quilt modpacks are not supported. Pick a Fabric, Forge or NeoForge modpack.");
            }
        }

        if (mcVersion.Length == 0)
        {
            throw new InvalidOperationException("This modpack has no Minecraft version.");
        }

        if (loaderVersion is { Length: > 0 } && loaderVersion.StartsWith($"{mcVersion}-", StringComparison.Ordinal))
        {
            loaderVersion = loaderVersion[(mcVersion.Length + 1)..];
        }

        var pending = new List<(string RelativePath, string Url, string FileName)>();
        if (root.TryGetProperty("files", out var filesElement) && filesElement.ValueKind == JsonValueKind.Array)
        {
            foreach (var entry in filesElement.EnumerateArray())
            {
                if (entry.TryGetProperty("env", out var env) && env.ValueKind == JsonValueKind.Object &&
                    ReadString(env, "client") == "unsupported")
                {
                    continue;
                }

                var path = ReadString(entry, "path");
                if (path.Length == 0) continue;

                var url = "";
                if (entry.TryGetProperty("downloads", out var downloads) && downloads.ValueKind == JsonValueKind.Array)
                {
                    foreach (var item in downloads.EnumerateArray())
                    {
                        if (item.ValueKind == JsonValueKind.String)
                        {
                            url = item.GetString() ?? "";
                            break;
                        }
                    }
                }

                if (url.Length == 0)
                {
                    throw new InvalidOperationException($"The modpack file {path} has no download link.");
                }

                pending.Add((path, url, Path.GetFileName(path)));
            }
        }

        var instance = await _instances.CreateAsync(packName, mcVersion, loader, loaderVersion, null, ct: ct);
        var dir = _instances.InstanceDir(instance.Id);

        try
        {
            ExtractOverrides(zip, dir, "overrides/");
            ExtractOverrides(zip, dir, "client-overrides/");

            var done = 0;
            foreach (var item in pending)
            {
                done++;
                progress?.Invoke($"Downloading modpack files ({done}/{pending.Count})...");
                await Downloader.DownloadAsync(item.Url, SafePath(dir, item.RelativePath), 0, ct);

                if (item.RelativePath.Replace('\\', '/').StartsWith("mods/", StringComparison.Ordinal))
                {
                    instance.Mods.Add(CreatePackMod(item.Url, item.FileName, ModSource.Modrinth));
                }
            }

            _instances.Save(instance);
            return instance;
        }
        catch
        {
            _instances.Remove(instance.Id, true);
            throw;
        }
    }

    private async Task<Instance> InstallCurseForgePackAsync(
        ModSearchResult result,
        string zipPath,
        Action<string>? progress,
        CancellationToken ct)
    {
        var key = RequireCurseForgeKey();
        using var zip = ZipFile.OpenRead(zipPath);
        var manifestEntry = zip.GetEntry("manifest.json")
            ?? throw new InvalidOperationException("This file is not a CurseForge modpack: manifest.json is missing.");
        using var manifestDocument = JsonDocument.Parse(ReadEntryText(manifestEntry));
        var root = manifestDocument.RootElement;

        var packName = ReadString(root, "name");
        if (packName.Length == 0) packName = result.Name;

        var mcVersion = "";
        var loader = Loader.Vanilla;
        string? loaderVersion = null;
        if (root.TryGetProperty("minecraft", out var minecraft) && minecraft.ValueKind == JsonValueKind.Object)
        {
            mcVersion = ReadString(minecraft, "version");
            if (minecraft.TryGetProperty("modLoaders", out var modLoaders) && modLoaders.ValueKind == JsonValueKind.Array)
            {
                var chosen = modLoaders.EnumerateArray().FirstOrDefault(entry =>
                    entry.TryGetProperty("primary", out var primary) && primary.ValueKind == JsonValueKind.True);
                if (chosen.ValueKind == JsonValueKind.Object)
                {
                    var id = ReadString(chosen, "id");
                    var dash = id.IndexOf('-');
                    if (dash > 0)
                    {
                        var name = id[..dash].ToLowerInvariant();
                        loaderVersion = id[(dash + 1)..];
                        loader = name switch
                        {
                            "fabric" => Loader.Fabric,
                            "forge" => Loader.Forge,
                            "neoforge" => Loader.NeoForge,
                            _ => throw new InvalidOperationException($"The {name} mod loader is not supported. Pick a Fabric, Forge or NeoForge modpack.")
                        };
                    }
                }
            }
        }

        if (mcVersion.Length == 0)
        {
            throw new InvalidOperationException("This modpack has no Minecraft version.");
        }

        var requested = new List<(long ProjectId, long FileId)>();
        if (root.TryGetProperty("files", out var filesElement) && filesElement.ValueKind == JsonValueKind.Array)
        {
            foreach (var entry in filesElement.EnumerateArray())
            {
                if (entry.TryGetProperty("projectID", out var project) && project.TryGetInt64(out var projectId) &&
                    entry.TryGetProperty("fileID", out var fileIdElement) && fileIdElement.TryGetInt64(out var fileId))
                {
                    requested.Add((projectId, fileId));
                }
            }
        }

        var overridesFolder = ReadString(root, "overrides");
        if (overridesFolder.Length == 0) overridesFolder = "overrides";

        var resolved = await ResolveCurseForgePackFilesAsync(requested, key, progress, ct);

        var instance = await _instances.CreateAsync(packName, mcVersion, loader, loaderVersion, null, ct: ct);
        var dir = _instances.InstanceDir(instance.Id);

        try
        {
            ExtractOverrides(zip, dir, overridesFolder.TrimEnd('/') + "/");

            var done = 0;
            foreach (var item in resolved)
            {
                done++;
                progress?.Invoke($"Downloading modpack files ({done}/{resolved.Count})...");
                var dest = Path.Combine(_instances.ModsDir(instance.Id), SafeFileName(item.FileName));
                await Downloader.DownloadAsync(item.Url, dest, 0, ct);
                instance.Mods.Add(new InstalledMod
                {
                    ProjectId = item.ProjectId.ToString(),
                    Source = ModSource.CurseForge,
                    Name = Path.GetFileNameWithoutExtension(item.FileName),
                    VersionId = item.FileId.ToString(),
                    FileName = Path.GetFileName(dest),
                    Url = item.Url
                });
            }

            _instances.Save(instance);
            return instance;
        }
        catch
        {
            _instances.Remove(instance.Id, true);
            throw;
        }
    }

    private sealed record PackFile(string ProjectId, string FileId, string FileName, string Url);

    private async Task<List<PackFile>> ResolveCurseForgePackFilesAsync(
        List<(long ProjectId, long FileId)> requested,
        string key,
        Action<string>? progress,
        CancellationToken ct)
    {
        var result = new List<PackFile>();
        if (requested.Count == 0) return result;

        var urls = new Dictionary<long, (string FileName, string Url)>();
        const int chunkSize = 100;

        for (var offset = 0; offset < requested.Count; offset += chunkSize)
        {
            var chunk = requested.Skip(offset).Take(chunkSize).ToList();
            progress?.Invoke($"Resolving modpack files ({Math.Min(offset + chunkSize, requested.Count)}/{requested.Count})...");

            try
            {
                var body = JsonSerializer.Serialize(new { fileIds = chunk.Select(item => item.FileId).ToArray() });
                using var content = new StringContent(body, System.Text.Encoding.UTF8, "application/json");
                using var request = new HttpRequestMessage(HttpMethod.Post, $"{CurseForgeApi}/mods/files") { Content = content };
                request.Headers.Add("x-api-key", key);
                request.Headers.Accept.ParseAdd("application/json");
                using var response = await Downloader.Http.SendAsync(request, ct);
                if (!response.IsSuccessStatusCode) throw new InvalidOperationException("CurseForge refused the file lookup.");

                using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
                foreach (var file in document.RootElement.GetProperty("data").EnumerateArray())
                {
                    var id = file.GetProperty("id").GetInt64();
                    var fileName = ReadString(file, "fileName");
                    var url = ReadString(file, "downloadUrl");
                    if (fileName.Length > 0 && url.Length > 0) urls[id] = (fileName, url);
                }
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                // Fall back to one request per file when the batch endpoint is unavailable.
                foreach (var item in chunk)
                {
                    try
                    {
                        var json = await GetCurseForgeAsync($"{CurseForgeApi}/mods/{item.ProjectId}/files/{item.FileId}", key, ct);
                        using var document = JsonDocument.Parse(json);
                        var file = document.RootElement.GetProperty("data");
                        var fileName = ReadString(file, "fileName");
                        var url = ReadString(file, "downloadUrl");
                        if (fileName.Length > 0 && url.Length > 0) urls[item.FileId] = (fileName, url);
                    }
                    catch (Exception)
                    {
                        // Authors can block third-party downloads; that file is skipped.
                    }
                }
            }
        }

        foreach (var (projectId, fileId) in requested)
        {
            if (urls.TryGetValue(fileId, out var found))
            {
                result.Add(new PackFile(projectId.ToString(), fileId.ToString(), found.FileName, found.Url));
            }
        }

        return result;
    }

    private static InstalledMod CreatePackMod(string url, string fileName, ModSource source)
    {
        var projectId = "";
        var versionId = "";
        var match = Regex.Match(url, @"modrinth\.com/data/([^/]+)/versions/([^/]+)/");
        if (match.Success)
        {
            projectId = match.Groups[1].Value;
            versionId = match.Groups[2].Value;
        }

        return new InstalledMod
        {
            ProjectId = projectId,
            Source = source,
            Name = Path.GetFileNameWithoutExtension(fileName),
            VersionId = versionId,
            FileName = SafeFileName(fileName),
            Url = url
        };
    }

    private static void ExtractOverrides(ZipArchive zip, string instanceDir, string prefix)
    {
        foreach (var entry in zip.Entries)
        {
            var name = entry.FullName.Replace('\\', '/');
            if (!name.StartsWith(prefix, StringComparison.Ordinal) || name.EndsWith('/')) continue;

            var relative = name[prefix.Length..];
            if (relative.Length == 0) continue;

            var dest = SafePath(instanceDir, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            entry.ExtractToFile(dest, overwrite: true);
        }
    }

    private static string SafePath(string root, string relative)
    {
        var cleaned = relative.Replace('\\', '/').TrimStart('/');
        var basePath = Path.GetFullPath(root);
        var full = Path.GetFullPath(Path.Combine(basePath, cleaned));
        if (full != basePath && !full.StartsWith(basePath + Path.DirectorySeparatorChar, StringComparison.Ordinal))
        {
            throw new InvalidOperationException($"Unsafe path in modpack: {relative}");
        }

        return full;
    }

    private static string SafeFileName(string fileName)
    {
        var name = Path.GetFileName(fileName.Replace('\\', '/'));
        return name.Length == 0 ? "file.jar" : name;
    }

    private static string ReadEntryText(ZipArchiveEntry entry)
    {
        using var stream = entry.Open();
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    private static string ReadString(JsonElement element, string property) =>
        element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() ?? ""
            : "";

    /// <summary>Finds a newer compatible file for each installed mod that has a project id.</summary>
    public async Task<List<ModUpdate>> CheckUpdatesAsync(string instanceId, CancellationToken ct = default)
    {
        var instance = _instances.Get(instanceId)
                       ?? throw new InvalidOperationException($"Unknown instance: {instanceId}");

        var updates = new List<ModUpdate>();
        var candidates = instance.Mods.Where(mod => mod.ProjectId.Length > 0).ToList();
        await Downloader.ForEachLimitAsync(candidates, 4, async mod =>
        {
            try
            {
                var files = await FilesAsync(mod.Source, mod.ProjectId, instance.McVersion, instance.Loader, ct);
                var latest = LatestFile(files);
                if (latest is null || !IsDifferent(mod, latest)) return;

                lock (updates) updates.Add(new ModUpdate { Mod = mod, File = latest });
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                // A mod that cannot be checked must not hide the others.
            }
        });

        return updates;
    }

    private static ModFile? LatestFile(List<ModFile> files) =>
        files.OrderByDescending(file => file.Published ?? DateTimeOffset.MinValue).FirstOrDefault();

    private static bool IsDifferent(InstalledMod mod, ModFile latest) =>
        mod.VersionId.Length > 0 && latest.VersionId.Length > 0
            ? !string.Equals(mod.VersionId, latest.VersionId, StringComparison.OrdinalIgnoreCase)
            : !string.Equals(mod.FileName, latest.FileName, StringComparison.OrdinalIgnoreCase);

    /// <summary>Replaces an installed mod file with the newer one and keeps its disabled state.</summary>
    public async Task<InstalledMod> UpdateAsync(
        string instanceId,
        InstalledMod mod,
        ModFile latest,
        CancellationToken ct = default)
    {
        var instance = _instances.Get(instanceId)
                       ?? throw new InvalidOperationException($"Unknown instance: {instanceId}");
        var dir = _instances.ModsDir(instanceId);
        Directory.CreateDirectory(dir);

        var tracked = instance.Mods.FirstOrDefault(item =>
            string.Equals(item.FileName, mod.FileName, StringComparison.OrdinalIgnoreCase)) ?? mod;

        var enabledPath = Path.Combine(dir, tracked.FileName);
        var disabledPath = enabledPath + ".disabled";
        var wasDisabled = !File.Exists(enabledPath) && File.Exists(disabledPath);

        var newName = SafeFileName(latest.FileName);
        var dest = Path.Combine(dir, wasDisabled ? newName + ".disabled" : newName);
        if (File.Exists(dest)) File.Delete(dest);
        await Downloader.DownloadAsync(latest.Url, dest, 0, ct);

        if (!string.Equals(newName, tracked.FileName, StringComparison.OrdinalIgnoreCase))
        {
            TryDeleteFile(enabledPath);
            TryDeleteFile(disabledPath);
        }

        // Only one state of the new file may stay on disk.
        TryDeleteFile(wasDisabled ? Path.Combine(dir, newName) : Path.Combine(dir, newName + ".disabled"));

        tracked.VersionId = latest.VersionId;
        tracked.VersionNumber = latest.VersionNumber;
        tracked.FileName = newName;
        tracked.Url = latest.Url;
        tracked.UpdateFile = null;
        tracked.Disabled = wasDisabled;

        if (!instance.Mods.Contains(tracked))
        {
            instance.Mods.RemoveAll(item => string.Equals(item.FileName, newName, StringComparison.OrdinalIgnoreCase));
            instance.Mods.Add(tracked);
        }

        _instances.Save(instance);

        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (tracked.ProjectId.Length > 0) visited.Add(tracked.ProjectId);
        await InstallDependenciesAsync(instance, tracked.Source, latest, visited, 0, ct);
        return tracked;
    }

    /// <summary>Renames a mod file to .disabled or back, so the game skips it without deleting it.</summary>
    public void SetEnabled(string instanceId, string fileName, bool enabled)
    {
        var dir = _instances.ModsDir(instanceId);
        var enabledPath = Path.Combine(dir, fileName);
        var disabledPath = enabledPath + ".disabled";

        if (enabled)
        {
            if (!File.Exists(enabledPath) && File.Exists(disabledPath)) File.Move(disabledPath, enabledPath);
        }
        else
        {
            if (File.Exists(enabledPath) && !File.Exists(disabledPath)) File.Move(enabledPath, disabledPath);
        }
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path)) File.Delete(path);
        }
        catch (IOException)
        {
            // A file that cannot be removed now is replaced on the next update.
        }
    }

    public List<InstalledMod> Uninstall(string instanceId, string fileName)
    {
        var instance = _instances.Get(instanceId)
                       ?? throw new InvalidOperationException($"Unknown instance: {instanceId}");

        var path = Path.Combine(_instances.ModsDir(instanceId), fileName);
        if (File.Exists(path)) File.Delete(path);
        if (File.Exists(path + ".disabled")) File.Delete(path + ".disabled");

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

    private static string StripHtml(string html)
    {
        var text = Regex.Replace(html, "(?i)<br\\s*/?>|</p>|</li>", "\n");
        text = Regex.Replace(text, "<[^>]+>", " ");
        text = WebUtility.HtmlDecode(text);
        text = Regex.Replace(text, "[ \\t]+", " ");
        text = Regex.Replace(text, "\\n\\s*\\n+", "\n\n");
        return text.Trim();
    }

    private static string Truncate(string text, int max) => text.Length <= max ? text : text[..max] + "...";
}
