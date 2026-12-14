using System.Text.Json.Serialization;

namespace Neptune;

[JsonConverter(typeof(JsonStringEnumConverter<Loader>))]
public enum Loader
{
    [JsonStringEnumMemberName("vanilla")] Vanilla,
    [JsonStringEnumMemberName("fabric")] Fabric,
    [JsonStringEnumMemberName("forge")] Forge,
    [JsonStringEnumMemberName("neoforge")] NeoForge
}

[JsonConverter(typeof(JsonStringEnumConverter<AccountType>))]
public enum AccountType
{
    [JsonStringEnumMemberName("offline")] Offline,
    [JsonStringEnumMemberName("microsoft")] Microsoft
}

[JsonConverter(typeof(JsonStringEnumConverter<ModSource>))]
public enum ModSource
{
    [JsonStringEnumMemberName("modrinth")] Modrinth,
    [JsonStringEnumMemberName("curseforge")] CurseForge
}

public sealed class Account
{
    public string Id { get; set; } = Guid.NewGuid().ToString();
    public AccountType Type { get; set; }
    public string Name { get; set; } = "";
    public string Uuid { get; set; } = "";
    public string? AccessToken { get; set; }
    public string? RefreshToken { get; set; }
    public long ExpiresAt { get; set; }
    public string? Xuid { get; set; }
}

public sealed class Settings
{
    public string JavaPath { get; set; } = "";
    public int MemoryMb { get; set; } = 4096;
    public string CurseForgeApiKey { get; set; } = "";
    public string MicrosoftClientId { get; set; } = "";
    public bool CloseOnLaunch { get; set; }

    /// <summary>The version whose release notes were dismissed on the Home screen.</summary>
    public string NotesSeenVersion { get; set; } = "";
}

public sealed class InstalledMod
{
    public string ProjectId { get; set; } = "";
    public ModSource Source { get; set; }
    public string Name { get; set; } = "";
    public string VersionId { get; set; } = "";
    public string VersionNumber { get; set; } = "";
    public string FileName { get; set; } = "";
    public string Url { get; set; } = "";
    public string? IconUrl { get; set; }
    public string? LocalPath { get; set; }

    public string Initial => Name.Length > 0 ? Name[..1].ToUpperInvariant() : "?";
}

public sealed class Instance
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string McVersion { get; set; } = "";
    public Loader Loader { get; set; }
    public string? FabricLoader { get; set; }
    public string? LoaderVersion { get; set; }
    public long Created { get; set; }
    public long? LastPlayed { get; set; }
    public int? MemoryMb { get; set; }
    public string? JvmArgs { get; set; }
    public string? JavaPath { get; set; }
    public List<InstalledMod> Mods { get; set; } = new();
    public string? TemplateId { get; set; }

    /// <summary>Fabric keeps its own field; Forge and NeoForge share the loader version.</summary>
    public string? LoaderVersionOf => Loader == Loader.Fabric ? FabricLoader : LoaderVersion;

    public string VersionLine => Loader switch
    {
        Loader.Fabric => $"{McVersion} · fabric {FabricLoader ?? "?"}",
        Loader.Forge => $"{McVersion} · forge {LoaderVersion ?? "?"}",
        Loader.NeoForge => $"{McVersion} · neoforge {LoaderVersion ?? "?"}",
        _ => $"{McVersion} · vanilla"
    };

    public string ModsLine => $"{Mods.Count} mod(s)";

    public string LoaderLine => Loader switch
    {
        Loader.Fabric => "Fabric",
        Loader.Forge => "Forge",
        Loader.NeoForge => "NeoForge",
        _ => "Vanilla"
    };

    public string Initial => Name.Length > 0 ? Name[..1].ToUpperInvariant() : "?";

    public override string ToString() => Name;
}

public sealed class TemplateFile
{
    public string FileName { get; set; } = "";
    public string Name { get; set; } = "";
    public string? Url { get; set; }
    public string? LocalPath { get; set; }
    public string? ProjectId { get; set; }
    public ModSource? Source { get; set; }
    public string? VersionId { get; set; }
    public string? VersionNumber { get; set; }
}

public sealed class TemplateAsset
{
    public string Kind { get; set; } = "resourcepack";
    public string FileName { get; set; } = "";
    public string Name { get; set; } = "";
    public string? Url { get; set; }
    public string? LocalPath { get; set; }
}

public sealed class Template
{
    public string Id { get; set; } = Guid.NewGuid().ToString();
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    public string McVersion { get; set; } = "";
    public Loader Loader { get; set; }
    public string? FabricLoader { get; set; }
    public string? LoaderVersion { get; set; }
    public int? MemoryMb { get; set; }
    public string? JvmArgs { get; set; }
    public List<TemplateFile> Mods { get; set; } = new();
    public List<TemplateAsset> Assets { get; set; } = new();

    public string? LoaderVersionOf => Loader == Loader.Fabric ? FabricLoader : LoaderVersion;

    public string Summary =>
        $"{McVersion} · {Loader.ToString().ToLowerInvariant()} · {Mods.Count} mod(s) · {Assets.Count} pack(s)";

    public override string ToString() => Name;
}

public sealed class ServerEntry
{
    public string Name { get; set; } = "";
    public string Ip { get; set; } = "";
}

public sealed class McVersion
{
    public string Id { get; set; } = "";
    public string Type { get; set; } = "";
    public DateTimeOffset ReleaseTime { get; set; }
    public string Url { get; set; } = "";

    public override string ToString() => Id;
}

public sealed class ModSearchResult
{
    public string ProjectId { get; set; } = "";
    public ModSource Source { get; set; }
    public string Name { get; set; } = "";
    public string Summary { get; set; } = "";
    public string? IconUrl { get; set; }
    public long Downloads { get; set; }
    public string Author { get; set; } = "";

    public string MetaLine => $"{Author} · {Downloads:N0} downloads";

    public string DownloadsLine => $"{Downloads:N0} downloads";

    public string Initial => Name.Length > 0 ? Name[..1].ToUpperInvariant() : "?";
}

public sealed class ModFile
{
    public string VersionId { get; set; } = "";
    public string VersionNumber { get; set; } = "";
    public string FileName { get; set; } = "";
    public string Url { get; set; } = "";
    public List<string> GameVersions { get; set; } = new();
    public List<string> Loaders { get; set; } = new();
}

public sealed class DeviceCodeInfo
{
    public string DeviceCode { get; set; } = "";
    public string UserCode { get; set; } = "";
    public string VerificationUri { get; set; } = "";
    public int ExpiresIn { get; set; }
    public int Interval { get; set; }
    public string Message { get; set; } = "";
}
