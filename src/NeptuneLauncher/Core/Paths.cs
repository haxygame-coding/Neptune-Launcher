namespace Neptune;

/// <summary>All launcher data lives under one root: instances, templates, game files and JSON stores.</summary>
public sealed class Paths
{
    public Paths()
    {
        Root = Environment.GetEnvironmentVariable("NEPTUNE_DATA_DIR") is { Length: > 0 } custom
            ? System.IO.Path.GetFullPath(custom)
            : DefaultRoot();

        Instances = System.IO.Path.Combine(Root, "instances");
        Templates = System.IO.Path.Combine(Root, "templates");
        Versions = System.IO.Path.Combine(Root, "versions");
        Libraries = System.IO.Path.Combine(Root, "libraries");
        Assets = System.IO.Path.Combine(Root, "assets");
        Natives = System.IO.Path.Combine(Root, "natives");
        Cache = System.IO.Path.Combine(Root, "cache");
        JavaDir = System.IO.Path.Combine(Root, "java");
        AccountsFile = System.IO.Path.Combine(Root, "accounts.json");
        SettingsFile = System.IO.Path.Combine(Root, "settings.json");
        RecentsFile = System.IO.Path.Combine(Root, "recent-servers.json");
    }

    public string Root { get; }
    public string Instances { get; }
    public string Templates { get; }
    public string Versions { get; }
    public string Libraries { get; }
    public string Assets { get; }
    public string Natives { get; }
    public string Cache { get; }
    public string JavaDir { get; }
    public string AccountsFile { get; }
    public string SettingsFile { get; }
    public string RecentsFile { get; }

    public string InstanceDir(string id) => System.IO.Path.Combine(Instances, id);
    public string TemplateFile(string id) => System.IO.Path.Combine(Templates, $"{id}.json");

    public void Ensure()
    {
        foreach (var dir in new[] { Root, Instances, Templates, Versions, Libraries, Assets, Natives, Cache, JavaDir })
        {
            Directory.CreateDirectory(dir);
        }
    }

    private static string DefaultRoot()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

        if (OperatingSystem.IsWindows())
        {
            var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            return System.IO.Path.Combine(appData, "NeptuneLauncher");
        }

        if (OperatingSystem.IsMacOS())
        {
            return System.IO.Path.Combine(home, "Library", "Application Support", "NeptuneLauncher");
        }

        var dataHome = Environment.GetEnvironmentVariable("XDG_DATA_HOME");
        var baseDir = string.IsNullOrWhiteSpace(dataHome) ? System.IO.Path.Combine(home, ".local", "share") : dataHome;
        return System.IO.Path.Combine(baseDir, "NeptuneLauncher");
    }
}
