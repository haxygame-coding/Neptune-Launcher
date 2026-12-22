using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Neptune;

public sealed class LibraryDownload
{
    public string Path { get; set; } = "";
    public string Url { get; set; } = "";
    public long Size { get; set; }
}

public sealed class LibraryDownloads
{
    public LibraryDownload? Artifact { get; set; }
    public Dictionary<string, LibraryDownload>? Classifiers { get; set; }
}

public sealed class RuleOs
{
    public string? Name { get; set; }
    public string? Arch { get; set; }
    public string? Version { get; set; }
}

public sealed class Rule
{
    public string? Action { get; set; }
    public RuleOs? Os { get; set; }
    public Dictionary<string, bool>? Features { get; set; }
}

public sealed class Library
{
    public string Name { get; set; } = "";
    public string? Url { get; set; }
    public List<Rule>? Rules { get; set; }
    public Dictionary<string, string>? Natives { get; set; }
    public ExtractRule? Extract { get; set; }
    public LibraryDownloads? Downloads { get; set; }
}

public sealed class ExtractRule
{
    public List<string>? Exclude { get; set; }
}

public sealed class VersionArguments
{
    public List<JsonElement>? Game { get; set; }
    public List<JsonElement>? Jvm { get; set; }
}

public sealed class AssetIndexRef
{
    public string Id { get; set; } = "";
    public string Url { get; set; } = "";
    public string Sha1 { get; set; } = "";
    public long Size { get; set; }
}

public sealed class VersionDownloads
{
    public LibraryDownload? Client { get; set; }
}

public sealed class LoggingFile
{
    public string Id { get; set; } = "";
    public string Url { get; set; } = "";
    public long Size { get; set; }
}

public sealed class LoggingClient
{
    public string Argument { get; set; } = "";
    public LoggingFile File { get; set; } = new();
}

public sealed class LoggingInfo
{
    public LoggingClient? Client { get; set; }
}

public sealed class JavaVersionInfo
{
    public int MajorVersion { get; set; }
    public string? Component { get; set; }
}

public sealed class VersionJson
{
    public string Id { get; set; } = "";
    public string? Type { get; set; }
    public string? MainClass { get; set; }
    public string? InheritsFrom { get; set; }
    public VersionArguments? Arguments { get; set; }
    public string? MinecraftArguments { get; set; }
    public List<Library> Libraries { get; set; } = new();
    public AssetIndexRef? AssetIndex { get; set; }
    public VersionDownloads? Downloads { get; set; }
    public LoggingInfo? Logging { get; set; }
    public JavaVersionInfo? JavaVersion { get; set; }

    [JsonIgnore] public string JarId { get; set; } = "";
}

public sealed class PreparedVersion
{
    public required VersionJson Json { get; init; }
    public required List<string> Classpath { get; init; }
    public required string NativesDirectory { get; init; }
    public required string AssetIndexId { get; init; }
    public string? LoggingFile { get; init; }
    public int? JavaMajor { get; init; }
}

public sealed class MojangClient
{
    private const string ManifestUrl = "https://piston-meta.mojang.com/mc/game/version_manifest_v2.json";
    private const string ResourcesUrl = "https://resources.download.minecraft.net/";
    private const string DefaultLibraryUrl = "https://libraries.minecraft.net/";

    private static readonly Dictionary<string, bool> DefaultFeatures = new()
    {
        ["is_demo_user"] = false,
        ["has_custom_resolution"] = false,
        ["has_quick_plays_support"] = false,
        ["is_quick_play_singleplayer"] = false,
        ["is_quick_play_multiplayer"] = false,
        ["is_quick_play_realms"] = false
    };

    private readonly Paths _paths;

    public MojangClient(Paths paths) => _paths = paths;

    public static string OsName => OperatingSystem.IsWindows() ? "windows" : OperatingSystem.IsMacOS() ? "osx" : "linux";

    public async Task<List<McVersion>> ListVersionsAsync(bool force = false, CancellationToken ct = default)
    {
        var cacheFile = Path.Combine(_paths.Cache, "version_manifest_v2.json");
        var manifest = await LoadManifestAsync(cacheFile, force, ct);
        return manifest.Versions
            .Where(version => version.Type is "release" or "snapshot")
            .ToList();
    }

    private async Task<Manifest> LoadManifestAsync(string cacheFile, bool force, CancellationToken ct)
    {
        var fresh = File.Exists(cacheFile) && DateTime.UtcNow - File.GetLastWriteTimeUtc(cacheFile) < TimeSpan.FromHours(1);
        if (!force && fresh)
        {
            var cached = Json.Load<Manifest?>(cacheFile, null);
            if (cached is not null) return cached;
        }

        try
        {
            var json = await Downloader.GetStringAsync(ManifestUrl, ct);
            File.WriteAllText(cacheFile, json);
            return JsonSerializer.Deserialize<Manifest>(json, Json.Options) ?? new Manifest();
        }
        catch (Exception) when (File.Exists(cacheFile))
        {
            return Json.Load(cacheFile, new Manifest());
        }
    }

    public async Task<VersionJson> GetVersionJsonAsync(string id, CancellationToken ct = default)
    {
        var cacheFile = Path.Combine(_paths.Cache, "versions", $"{id}.json");
        if (File.Exists(cacheFile))
        {
            var cached = Json.Load<VersionJson?>(cacheFile, null);
            if (cached is not null) return cached;
        }

        var manifest = await LoadManifestAsync(Path.Combine(_paths.Cache, "version_manifest_v2.json"), false, ct);
        var entry = manifest.Versions.FirstOrDefault(version => version.Id == id)
                    ?? throw new InvalidOperationException($"Unknown Minecraft version: {id}");

        var text = await Downloader.GetStringAsync(entry.Url, ct);
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(cacheFile)!);
        File.WriteAllText(cacheFile, text);

        return JsonSerializer.Deserialize<VersionJson>(text, Json.Options)
               ?? throw new InvalidOperationException($"Bad version JSON for {id}");
    }

    /// <summary>Loaders such as Fabric inherit from a vanilla version; libraries and arguments are merged.</summary>
    public async Task<VersionJson> GetMergedVersionAsync(string id, int depth = 0, CancellationToken ct = default)
    {
        if (depth > 4) throw new InvalidOperationException($"Version inheritance is too deep: {id}");

        var json = await GetVersionJsonAsync(id, ct);
        if (string.IsNullOrEmpty(json.InheritsFrom))
        {
            json.JarId = json.Id;
            return json;
        }

        var parent = await GetMergedVersionAsync(json.InheritsFrom, depth + 1, ct);

        // Old Forge and NeoForge ignore ${version_name}.jar on the classpath: the client jar must carry that name.
        var ignoresVersionJar = json.Arguments?.Jvm?.Any(entry =>
            entry.ValueKind == JsonValueKind.String &&
            (entry.GetString() ?? "").Contains("${version_name}.jar", StringComparison.Ordinal)) == true;

        return new VersionJson
        {
            Id = json.Id,
            JarId = ignoresVersionJar ? json.Id : parent.JarId,
            Type = json.Type ?? parent.Type,
            MainClass = json.MainClass ?? parent.MainClass,
            Arguments = new VersionArguments
            {
                Game = (parent.Arguments?.Game ?? new()).Concat(json.Arguments?.Game ?? new()).ToList(),
                Jvm = (parent.Arguments?.Jvm ?? new()).Concat(json.Arguments?.Jvm ?? new()).ToList()
            },
            MinecraftArguments = json.MinecraftArguments ?? parent.MinecraftArguments,
            Libraries = MergeLibraries(parent.Libraries, json.Libraries),
            AssetIndex = json.AssetIndex ?? parent.AssetIndex,
            Downloads = json.Downloads ?? parent.Downloads,
            Logging = json.Logging ?? parent.Logging,
            JavaVersion = json.JavaVersion ?? parent.JavaVersion
        };
    }

    public async Task<PreparedVersion> PrepareAsync(
        string versionId,
        Action<string, int, int>? progress = null,
        CancellationToken ct = default)
    {
        var json = await GetMergedVersionAsync(versionId, ct: ct);

        var classpath = new List<string>();
        var classpathSeen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var downloads = new List<(string Url, string Dest, long Size)>();
        var natives = new List<(string Dest, List<string> Exclude)>();

        foreach (var library in json.Libraries)
        {
            if (!RulesAllow(library.Rules)) continue;

            var classifier = NativeClassifier(library);
            if (classifier is not null)
            {
                if (library.Downloads?.Classifiers is not null &&
                    library.Downloads.Classifiers.TryGetValue(classifier, out var nativeDownload))
                {
                    var dest = Path.Combine(_paths.Libraries, nativeDownload.Path);
                    downloads.Add((nativeDownload.Url, dest, nativeDownload.Size));
                    natives.Add((dest, library.Extract?.Exclude ?? new List<string>()));
                }

                continue;
            }

            var artifact = ArtifactOf(library);
            if (artifact is null) continue;

            var target = Path.Combine(_paths.Libraries, artifact.Path);
            if (IsNativeOnly(library))
            {
                downloads.Add((artifact.Url, target, artifact.Size));
                natives.Add((target, library.Extract?.Exclude ?? new List<string>()));
                continue;
            }

            if (classpathSeen.Add(target)) classpath.Add(target);
            downloads.Add((artifact.Url, target, artifact.Size));
        }

        var clientJar = Path.Combine(_paths.Versions, json.JarId, $"{json.JarId}.jar");
        if (json.Downloads?.Client is not null)
        {
            downloads.Add((json.Downloads.Client.Url, clientJar, json.Downloads.Client.Size));
        }

        var pending = downloads
            .GroupBy(item => item.Dest, StringComparer.OrdinalIgnoreCase)
            .Select(group => group.First())
            .ToList();

        var done = 0;
        var total = pending.Count;
        await Downloader.ForEachLimitAsync(pending, 8, async item =>
        {
            await Downloader.DownloadAsync(item.Url, item.Dest, item.Size, ct);
            var current = Interlocked.Increment(ref done);
            progress?.Invoke("Downloading game files", current, total);
        });

        var nativesDir = Path.Combine(_paths.Natives, json.Id);
        if (Directory.Exists(nativesDir)) Directory.Delete(nativesDir, recursive: true);
        Directory.CreateDirectory(nativesDir);

        foreach (var (jar, exclude) in natives)
        {
            if (File.Exists(jar)) ExtractNatives(jar, nativesDir, exclude);
        }

        string? loggingFile = null;
        if (json.Logging?.Client is not null)
        {
            loggingFile = Path.Combine(_paths.Cache, "logging", json.Logging.Client.File.Id);
            await Downloader.DownloadAsync(json.Logging.Client.File.Url, loggingFile, json.Logging.Client.File.Size, ct);
        }

        var assetIndexId = json.AssetIndex?.Id ?? "legacy";
        if (json.AssetIndex is not null)
        {
            var indexFile = Path.Combine(_paths.Assets, "indexes", $"{assetIndexId}.json");
            await Downloader.DownloadAsync(json.AssetIndex.Url, indexFile, json.AssetIndex.Size, ct);
            await DownloadAssetsAsync(indexFile, progress, ct);
        }

        if (classpathSeen.Add(clientJar)) classpath.Add(clientJar);

        return new PreparedVersion
        {
            Json = json,
            Classpath = classpath,
            NativesDirectory = nativesDir,
            AssetIndexId = assetIndexId,
            LoggingFile = loggingFile,
            JavaMajor = json.JavaVersion?.MajorVersion
        };
    }

    /// <summary>Child libraries replace the parent library with the same Maven coordinates.</summary>
    private static List<Library> MergeLibraries(List<Library> parent, List<Library> child)
    {
        var merged = new List<Library>(parent);
        var indexByKey = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (var index = 0; index < merged.Count; index++)
        {
            var key = LibraryKey(merged[index]);
            if (key.Length > 0 && !indexByKey.ContainsKey(key)) indexByKey[key] = index;
        }

        foreach (var library in child)
        {
            var key = LibraryKey(library);
            if (key.Length > 0 && indexByKey.TryGetValue(key, out var existing))
            {
                merged[existing] = library;
                continue;
            }

            if (key.Length > 0) indexByKey[key] = merged.Count;
            merged.Add(library);
        }

        return merged;
    }

    private static string LibraryKey(Library library)
    {
        if (string.IsNullOrWhiteSpace(library.Name)) return "";
        var coords = library.Name.Split('@')[0].Split(':');
        if (coords.Length < 3) return library.Name;
        var classifier = coords.Length > 3 ? ":" + coords[3] : "";
        return $"{coords[0]}:{coords[1]}{classifier}".ToLowerInvariant();
    }

    public static bool RulesAllow(List<Rule>? rules, Dictionary<string, bool>? features = null)
    {
        if (rules is null || rules.Count == 0) return true;
        features ??= DefaultFeatures;

        var allowed = false;
        foreach (var rule in rules)
        {
            if (!RuleApplies(rule, features)) continue;
            allowed = rule.Action == "allow";
        }

        return allowed;
    }

    private static bool RuleApplies(Rule rule, Dictionary<string, bool> features)
    {
        if (rule.Os is not null)
        {
            if (!string.IsNullOrEmpty(rule.Os.Name) && rule.Os.Name != OsName) return false;
            if (!string.IsNullOrEmpty(rule.Os.Arch) && !ArchMatches(rule.Os.Arch)) return false;
        }

        if (rule.Features is not null)
        {
            foreach (var (key, value) in rule.Features)
            {
                if ((features.TryGetValue(key, out var enabled) && enabled) != value) return false;
            }
        }

        return true;
    }

    private static bool ArchMatches(string arch) => arch switch
    {
        "x86" => System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture ==
                 System.Runtime.InteropServices.Architecture.X86,
        "arm64" => System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture ==
                   System.Runtime.InteropServices.Architecture.Arm64,
        _ => System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture ==
             System.Runtime.InteropServices.Architecture.X64
    };

    private static string? NativeClassifier(Library library)
    {
        if (library.Natives is null) return null;
        if (!library.Natives.TryGetValue(OsName, out var classifier)) return null;

        var arch = System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture ==
                   System.Runtime.InteropServices.Architecture.X86
            ? "32"
            : "64";

        return classifier.Replace("${arch}", arch);
    }

    private static bool IsNativeOnly(Library library)
    {
        if (library.Natives is not null) return false;
        var parts = library.Name.Split('@')[0].Split(':');
        if (parts.Length < 4 || !parts[3].StartsWith("natives-", StringComparison.Ordinal)) return false;
        return NativeClassifierMatchesArch(parts[3]);
    }

    /// <summary>
    /// The OS rules in version JSONs allow every Windows/Linux/macOS native jar, including the
    /// arm64 and x86 builds. LWJGL appends the architecture to the classifier only for non-x64
    /// builds, so the bare classifier is the x64 one and the suffixed ones target other CPUs.
    /// </summary>
    private static bool NativeClassifierMatchesArch(string classifier)
    {
        if (classifier.Contains("arm64", StringComparison.OrdinalIgnoreCase))
            return System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture ==
                   System.Runtime.InteropServices.Architecture.Arm64;
        if (classifier.Contains("x86", StringComparison.OrdinalIgnoreCase))
            return System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture ==
                   System.Runtime.InteropServices.Architecture.X86;
        if (classifier.Contains("arm32", StringComparison.OrdinalIgnoreCase))
            return System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture ==
                   System.Runtime.InteropServices.Architecture.Arm;
        return System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture ==
               System.Runtime.InteropServices.Architecture.X64;
    }

    private static LibraryDownload? ArtifactOf(Library library)
    {
        if (library.Downloads?.Artifact is not null) return library.Downloads.Artifact;
        if (string.IsNullOrEmpty(library.Name)) return null;

        var relative = MavenPath(library.Name);
        var baseUrl = (library.Url ?? DefaultLibraryUrl).TrimEnd('/');
        return new LibraryDownload { Path = relative, Url = $"{baseUrl}/{relative}", Size = 0 };
    }

    private static string MavenPath(string name)
    {
        var parts = name.Split('@');
        var coords = parts[0].Split(':');
        var ext = parts.Length > 1 ? parts[1] : "jar";
        var group = coords[0];
        var artifact = coords[1];
        var version = coords[2];
        var classifier = coords.Length > 3 ? $"-{coords[3]}" : "";
        return $"{group.Replace('.', '/')}/{artifact}/{version}/{artifact}-{version}{classifier}.{ext}";
    }

    private static void ExtractNatives(string jarFile, string targetDir, List<string> exclude)
    {
        try
        {
            using var archive = ZipFile.OpenRead(jarFile);
            foreach (var entry in archive.Entries)
            {
                if (entry.Name.Length == 0) continue;
                if (exclude.Any(prefix => entry.FullName.StartsWith(prefix, StringComparison.Ordinal))) continue;

                var extension = Path.GetExtension(entry.Name).ToLowerInvariant();
                if (extension is not (".dll" or ".so" or ".dylib" or ".jnilib")) continue;

                entry.ExtractToFile(Path.Combine(targetDir, entry.Name), overwrite: true);
            }
        }
        catch (InvalidDataException)
        {
            // A broken native archive must not stop the launch.
        }
    }

    private async Task DownloadAssetsAsync(string indexFile, Action<string, int, int>? progress, CancellationToken ct)
    {
        using var document = JsonDocument.Parse(await File.ReadAllTextAsync(indexFile, ct));
        var pending = new List<(string Hash, long Size)>();
        var seen = new HashSet<string>(StringComparer.Ordinal);

        // Several names can point to the same object; download each hash once.
        foreach (var objectEntry in document.RootElement.GetProperty("objects").EnumerateObject())
        {
            var hash = objectEntry.Value.GetProperty("hash").GetString() ?? "";
            var size = objectEntry.Value.GetProperty("size").GetInt64();
            if (hash.Length < 2 || !seen.Add(hash)) continue;

            var dest = Path.Combine(_paths.Assets, "objects", hash[..2], hash);
            if (!File.Exists(dest)) pending.Add((hash, size));
        }

        if (pending.Count == 0) return;

        var done = 0;
        var total = pending.Count;
        await Downloader.ForEachLimitAsync(pending, 16, async item =>
        {
            var prefix = item.Hash[..2];
            await Downloader.DownloadAsync(
                $"{ResourcesUrl}{prefix}/{item.Hash}",
                Path.Combine(_paths.Assets, "objects", prefix, item.Hash),
                item.Size,
                ct);
            var current = Interlocked.Increment(ref done);
            if (current % 50 == 0 || current == total) progress?.Invoke("Downloading assets", current, total);
        });
    }

    private sealed class Manifest
    {
        public List<McVersion> Versions { get; set; } = new();
    }
}
