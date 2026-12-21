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

[JsonConverter(typeof(JsonStringEnumConverter<ModKind>))]
public enum ModKind
{
    [JsonStringEnumMemberName("mod")] Mod,
    [JsonStringEnumMemberName("modpack")] Modpack,
    [JsonStringEnumMemberName("shader")] Shader,
    [JsonStringEnumMemberName("resourcepack")] ResourcePack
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

    [JsonIgnore] public string TypeLine => Type == AccountType.Microsoft ? Loc.T("Model_MicrosoftAccount") : Loc.T("Model_OfflineAccount");
}

public sealed class Settings
{
    public string JavaPath { get; set; } = "";
    public int MemoryMb { get; set; } = 4096;
    public string CurseForgeApiKey { get; set; } = "";
    public string MicrosoftClientId { get; set; } = "";
    public bool CloseOnLaunch { get; set; }

    /// <summary>Interface language: "en" or "fr".</summary>
    public string Language { get; set; } = "en";

    /// <summary>Shows what you play on Discord; the application ID is fixed in LauncherContent.cs.</summary>
    public bool DiscordRpc { get; set; } = true;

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

    [JsonIgnore] public string Detail =>
        (string.IsNullOrEmpty(VersionNumber) ? FileName : $"{VersionNumber} · {FileName}") + (Disabled ? Loc.T("Model_Disabled") : "");

    /// <summary>True when the file on disk has the .disabled suffix.</summary>
    [JsonIgnore] public bool Disabled { get; set; }

    /// <summary>The file the last update check found, or null when the mod is up to date.</summary>
    [JsonIgnore] public ModFile? UpdateFile { get; set; }

    [JsonIgnore] public bool HasUpdate => UpdateFile is not null;

    [JsonIgnore] public string UpdateLine => UpdateFile is null
        ? ""
        : Loc.F("Model_UpdateAvailable", UpdateFile.VersionNumber.Length > 0 ? UpdateFile.VersionNumber : UpdateFile.FileName);

    [JsonIgnore] public string ToggleLabel => Loc.T(Disabled ? "Model_Enable" : "Model_Disable");
}

/// <summary>One installed mod and the newer compatible file found for it.</summary>
public sealed class ModUpdate
{
    public InstalledMod Mod { get; init; } = new();
    public ModFile File { get; init; } = new();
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
    public string? IconPath { get; set; }

    /// <summary>Fabric keeps its own field; Forge and NeoForge share the loader version.</summary>
    public string? LoaderVersionOf => Loader == Loader.Fabric ? FabricLoader : LoaderVersion;

    [JsonIgnore] public bool HasIcon => !string.IsNullOrEmpty(IconPath);

    [JsonIgnore] public bool CanTakeMods => Loader != Loader.Vanilla;

    private static readonly Avalonia.Media.IBrush FabricColor = new Avalonia.Media.SolidColorBrush(Avalonia.Media.Color.Parse("#5fd996"));
    private static readonly Avalonia.Media.IBrush ForgeColor = new Avalonia.Media.SolidColorBrush(Avalonia.Media.Color.Parse("#ff7b7b"));
    private static readonly Avalonia.Media.IBrush NeoForgeColor = new Avalonia.Media.SolidColorBrush(Avalonia.Media.Color.Parse("#ffb066"));
    private static readonly Avalonia.Media.IBrush VanillaColor = new Avalonia.Media.SolidColorBrush(Avalonia.Media.Color.Parse("#9aa8b8"));
    private static readonly Avalonia.Media.IBrush FabricChip = new Avalonia.Media.SolidColorBrush(Avalonia.Media.Color.Parse("#12271b"));
    private static readonly Avalonia.Media.IBrush ForgeChip = new Avalonia.Media.SolidColorBrush(Avalonia.Media.Color.Parse("#2e1517"));
    private static readonly Avalonia.Media.IBrush NeoForgeChip = new Avalonia.Media.SolidColorBrush(Avalonia.Media.Color.Parse("#33210f"));
    private static readonly Avalonia.Media.IBrush VanillaChip = new Avalonia.Media.SolidColorBrush(Avalonia.Media.Color.Parse("#1d2733"));

    [JsonIgnore] public Avalonia.Media.IBrush LoaderColor => Loader switch
    {
        Loader.Fabric => FabricColor,
        Loader.Forge => ForgeColor,
        Loader.NeoForge => NeoForgeColor,
        _ => VanillaColor
    };

    [JsonIgnore] public Avalonia.Media.IBrush LoaderChip => Loader switch
    {
        Loader.Fabric => FabricChip,
        Loader.Forge => ForgeChip,
        Loader.NeoForge => NeoForgeChip,
        _ => VanillaChip
    };

    public string VersionLine => Loader switch
    {
        Loader.Fabric => $"{McVersion} · fabric {FabricLoader ?? "?"}",
        Loader.Forge => $"{McVersion} · forge {LoaderVersion ?? "?"}",
        Loader.NeoForge => $"{McVersion} · neoforge {LoaderVersion ?? "?"}",
        _ => $"{McVersion} · vanilla"
    };

    public string ModsLine => Loc.F("Model_ModsLine", Mods.Count);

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
    public ModKind Kind { get; set; }
    public string? ClientSide { get; set; }
    public string? ServerSide { get; set; }

    public string MetaLine => Loc.F("Model_MetaLine", Author, Downloads);

    public string DownloadsLine => Loc.F("Model_DownloadsLine", Downloads);

    [JsonIgnore] public string SideLine => SideLabel(ClientSide, ServerSide);

    [JsonIgnore] public bool HasSide => SideLine.Length > 0;

    public static string SideLabel(string? client, string? server)
    {
        var c = (client ?? "").Trim().ToLowerInvariant();
        var s = (server ?? "").Trim().ToLowerInvariant();
        if ((c.Length == 0 || c == "unknown") && (s.Length == 0 || s == "unknown")) return "";
        if (c == "unsupported") return Loc.T("Model_ServerOnly");
        if (s == "unsupported") return Loc.T("Model_ClientOnly");
        return Loc.T("Model_BothSides");
    }

    public string Initial => Name.Length > 0 ? Name[..1].ToUpperInvariant() : "?";
}

public sealed class ModDependency
{
    public string ProjectId { get; set; } = "";
    public string? VersionId { get; set; }
    public string Type { get; set; } = "required";
}

public sealed class ModFile
{
    public string VersionId { get; set; } = "";
    public string VersionNumber { get; set; } = "";
    public string FileName { get; set; } = "";
    public string Url { get; set; } = "";
    public List<string> GameVersions { get; set; } = new();
    public List<string> Loaders { get; set; } = new();
    public List<ModDependency> Dependencies { get; set; } = new();
    public DateTimeOffset? Published { get; set; }

    [JsonIgnore] public string DisplayLine
    {
        get
        {
            var versions = GameVersions.Count == 0 ? "" : " · " + string.Join(", ", GameVersions.Take(3));
            return $"{VersionNumber}{versions}";
        }
    }
}

public sealed class ModDetails
{
    public string Name { get; set; } = "";
    public string Summary { get; set; } = "";
    public string Description { get; set; } = "";
    public string? ClientSide { get; set; }
    public string? ServerSide { get; set; }

    [JsonIgnore] public string SideLine => ModSearchResult.SideLabel(ClientSide, ServerSide);
    [JsonIgnore] public bool HasSide => SideLine.Length > 0;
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
