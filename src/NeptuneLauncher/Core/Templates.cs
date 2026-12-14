namespace Neptune;

public sealed class TemplateStore
{
    private readonly Paths _paths;
    private readonly InstanceStore _instances;

    public TemplateStore(Paths paths, InstanceStore instances)
    {
        _paths = paths;
        _instances = instances;
    }

    public List<Template> LoadAll()
    {
        var result = new List<Template>();
        if (!Directory.Exists(_paths.Templates)) return result;

        foreach (var file in Directory.GetFiles(_paths.Templates, "*.json"))
        {
            var template = Json.Load<Template?>(file, null);
            if (template is not null) result.Add(template);
        }

        return result.OrderBy(template => template.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public Template? Get(string id) => Json.Load<Template?>(_paths.TemplateFile(id), null);

    public void Save(Template template)
    {
        if (string.IsNullOrEmpty(template.Id)) template.Id = Guid.NewGuid().ToString();
        Json.Save(_paths.TemplateFile(template.Id), template);
    }

    public void Remove(string id)
    {
        var file = _paths.TemplateFile(id);
        if (File.Exists(file)) File.Delete(file);
    }

    /// <summary>Captures the jars, resource packs and shaders an instance already has.</summary>
    public Template CreateFromInstance(string instanceId, string name, string description)
    {
        var instance = _instances.Get(instanceId)
                       ?? throw new InvalidOperationException($"Unknown instance: {instanceId}");

        var installed = instance.Mods.ToDictionary(mod => mod.FileName);
        var mods = new List<TemplateFile>();

        foreach (var path in FilesOf(_instances.ModsDir(instanceId)))
        {
            var fileName = Path.GetFileName(path);
            installed.TryGetValue(fileName, out var mod);

            mods.Add(new TemplateFile
            {
                FileName = fileName,
                Name = mod?.Name ?? Path.GetFileNameWithoutExtension(fileName),
                Url = string.IsNullOrEmpty(mod?.Url) ? null : mod.Url,
                LocalPath = string.IsNullOrEmpty(mod?.Url) ? mod?.LocalPath ?? path : null,
                ProjectId = mod?.ProjectId,
                Source = mod?.Source,
                VersionId = mod?.VersionId,
                VersionNumber = mod?.VersionNumber
            });
        }

        var assets = new List<TemplateAsset>();
        foreach (var path in FilesOf(_instances.ResourcePacksDir(instanceId)))
        {
            assets.Add(new TemplateAsset
            {
                Kind = "resourcepack",
                FileName = Path.GetFileName(path),
                Name = Path.GetFileNameWithoutExtension(path),
                LocalPath = path
            });
        }

        foreach (var path in FilesOf(_instances.ShaderPacksDir(instanceId)))
        {
            assets.Add(new TemplateAsset
            {
                Kind = "shader",
                FileName = Path.GetFileName(path),
                Name = Path.GetFileNameWithoutExtension(path),
                LocalPath = path
            });
        }

        var template = new Template
        {
            Name = string.IsNullOrWhiteSpace(name) ? $"{instance.Name} template" : name.Trim(),
            Description = description.Trim(),
            McVersion = instance.McVersion,
            Loader = instance.Loader,
            FabricLoader = instance.FabricLoader,
            LoaderVersion = instance.LoaderVersion,
            MemoryMb = instance.MemoryMb,
            JvmArgs = instance.JvmArgs,
            Mods = mods,
            Assets = assets
        };

        Save(template);
        return template;
    }

    private static IEnumerable<string> FilesOf(string dir) =>
        Directory.Exists(dir) ? Directory.GetFiles(dir).OrderBy(path => path, StringComparer.OrdinalIgnoreCase) : Array.Empty<string>();
}
