namespace Neptune;

public sealed class InstanceStore
{
    private static readonly string[] SubDirectories =
    {
        "mods", "resourcepacks", "shaderpacks", "saves", "logs", "config", "screenshots"
    };

    private readonly Paths _paths;
    private readonly FabricClient _fabric;
    private readonly ForgeClient _forge;
    private readonly TemplateStore? _templates;

    public InstanceStore(Paths paths, FabricClient fabric, ForgeClient forge, TemplateStore? templates = null)
    {
        _paths = paths;
        _fabric = fabric;
        _forge = forge;
        _templates = templates;
    }

    public string FileOf(string id) => Path.Combine(_paths.InstanceDir(id), "instance.json");

    public List<Instance> LoadAll()
    {
        var result = new List<Instance>();
        if (!Directory.Exists(_paths.Instances)) return result;

        foreach (var dir in Directory.GetDirectories(_paths.Instances))
        {
            var instance = Json.Load<Instance?>(Path.Combine(dir, "instance.json"), null);
            if (instance is not null) result.Add(instance);
        }

        return result
            .OrderByDescending(instance => instance.LastPlayed ?? instance.Created)
            .ToList();
    }

    public Instance? Get(string id) => Json.Load<Instance?>(FileOf(id), null);

    public void Save(Instance instance)
    {
        Directory.CreateDirectory(_paths.InstanceDir(instance.Id));
        Json.Save(FileOf(instance.Id), instance);
    }

    public static void EnsureLayout(string dir)
    {
        Directory.CreateDirectory(dir);
        foreach (var name in SubDirectories) Directory.CreateDirectory(Path.Combine(dir, name));
    }

    public async Task<Instance> CreateAsync(
        string name,
        string mcVersion,
        Loader loader,
        string? loaderVersion,
        string? templateId,
        int? memoryMb = null,
        CancellationToken ct = default)
    {
        var trimmed = name.Trim();
        if (trimmed.Length == 0) throw new InvalidOperationException("Instance name is empty.");
        if (string.IsNullOrWhiteSpace(mcVersion)) throw new InvalidOperationException("Pick a Minecraft version.");

        var template = templateId is { Length: > 0 } && _templates is not null ? _templates.Get(templateId) : null;
        var version = string.IsNullOrWhiteSpace(mcVersion) ? template?.McVersion ?? "" : mcVersion;
        var effectiveLoader = template is not null ? template.Loader : loader;

        var requested = string.IsNullOrWhiteSpace(loaderVersion)
            ? template?.LoaderVersionOf
            : loaderVersion;

        string? resolvedLoader = null;
        if (effectiveLoader == Loader.Fabric)
        {
            var profileId = await _fabric.EnsureProfileAsync(version, requested, ct);
            resolvedLoader = profileId.Replace("fabric-loader-", "").Replace($"-{version}", "");
        }
        else if (effectiveLoader is Loader.Forge or Loader.NeoForge)
        {
            // The installer runs at launch; creating the instance only records the build to use.
            var builds = await _forge.ListLoadersAsync(effectiveLoader, version, ct);
            if (builds.Count == 0)
            {
                throw new InvalidOperationException($"{ForgeClient.Name(effectiveLoader)} has no build for Minecraft {version}");
            }

            resolvedLoader = !string.IsNullOrWhiteSpace(requested) && builds.Contains(requested.Trim())
                ? requested.Trim()
                : builds[0];
        }

        var instance = new Instance
        {
            Id = $"{Slug(trimmed)}-{Guid.NewGuid().ToString("N")[..6]}",
            Name = trimmed,
            McVersion = version,
            Loader = effectiveLoader,
            FabricLoader = effectiveLoader == Loader.Fabric ? resolvedLoader : null,
            LoaderVersion = effectiveLoader == Loader.Fabric ? null : resolvedLoader,
            Created = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
            MemoryMb = memoryMb ?? template?.MemoryMb,
            JvmArgs = template?.JvmArgs,
            TemplateId = template?.Id
        };

        var dir = _paths.InstanceDir(instance.Id);
        EnsureLayout(dir);

        if (template is not null)
        {
            foreach (var file in template.Mods)
            {
                var dest = Path.Combine(dir, "mods", file.FileName);
                var copied = await MaterializeAsync(file.Url, file.LocalPath, dest, ct);
                if (copied && file.ProjectId is { Length: > 0 } && file.Source is { } source)
                {
                    instance.Mods.Add(new InstalledMod
                    {
                        ProjectId = file.ProjectId,
                        Source = source,
                        Name = file.Name,
                        VersionId = file.VersionId ?? "",
                        VersionNumber = file.VersionNumber ?? "",
                        FileName = file.FileName,
                        Url = file.Url ?? "",
                        LocalPath = file.Url is null ? file.LocalPath : null
                    });
                }
            }

            foreach (var asset in template.Assets)
            {
                var folder = asset.Kind == "shader" ? "shaderpacks" : "resourcepacks";
                await MaterializeAsync(asset.Url, asset.LocalPath, Path.Combine(dir, folder, asset.FileName), ct);
            }
        }

        Save(instance);
        return instance;
    }

    private static async Task<bool> MaterializeAsync(string? url, string? localPath, string dest, CancellationToken ct)
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(url))
            {
                await Downloader.DownloadAsync(url, dest, 0, ct);
                return true;
            }

            if (!string.IsNullOrWhiteSpace(localPath) && File.Exists(localPath))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                File.Copy(localPath, dest, overwrite: true);
                return true;
            }
        }
        catch (Exception)
        {
            return false;
        }

        return false;
    }

    public void Remove(string id, bool deleteFiles)
    {
        var dir = _paths.InstanceDir(id);
        if (deleteFiles)
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
        else
        {
            var file = FileOf(id);
            if (File.Exists(file)) File.Delete(file);
        }
    }

    public string InstanceDir(string id) => _paths.InstanceDir(id);
    public string ModsDir(string id) => Path.Combine(_paths.InstanceDir(id), "mods");
    public string ResourcePacksDir(string id) => Path.Combine(_paths.InstanceDir(id), "resourcepacks");
    public string ShaderPacksDir(string id) => Path.Combine(_paths.InstanceDir(id), "shaderpacks");
    public string ServersDatPath(string id) => Path.Combine(_paths.InstanceDir(id), "servers.dat");

    private static string Slug(string name)
    {
        var slug = new string(name.ToLowerInvariant().Select(ch => char.IsLetterOrDigit(ch) ? ch : '-').ToArray());
        var compact = string.Join("-", slug.Split('-', StringSplitOptions.RemoveEmptyEntries));
        return compact.Length > 32 ? compact[..32] : compact.Length == 0 ? "instance" : compact;
    }
}
