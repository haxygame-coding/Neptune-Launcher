using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.Json;
using System.Xml.Linq;

namespace Neptune;

/// <summary>
/// Forge and NeoForge have no loader profile endpoint: their installer writes the version JSON that the launcher
/// then merges with the vanilla version. The installer runs once per loader version and its files are kept.
/// </summary>
public sealed class ForgeClient
{
    private const string ForgeMaven = "https://maven.minecraftforge.net/net/minecraftforge/forge";
    private const string NeoForgeMaven = "https://maven.neoforged.net/releases/net/neoforged/neoforge";
    private const string NeoForgeLegacyMaven = "https://maven.neoforged.net/releases/net/neoforged/forge";

    private readonly Paths _paths;

    public ForgeClient(Paths paths) => _paths = paths;

    public static string Name(Loader loader) => loader == Loader.NeoForge ? "NeoForge" : "Forge";

    /// <summary>NeoForge builds for 1.20.1 are published as net.neoforged:forge with the 47.x numbers.</summary>
    private static bool IsLegacy(Loader loader, string mcVersion) =>
        loader == Loader.NeoForge && mcVersion == "1.20.1";

    /// <summary>NeoForge numbers start with the game version: 1.21.1 ships as 21.1.x, 26.4 as 26.4.0.x.</summary>
    private static string NeoForgePrefix(string mcVersion) =>
        mcVersion.StartsWith("1.", StringComparison.Ordinal)
            ? mcVersion[2..] + "."
            : mcVersion + ".";

    public static string VersionId(Loader loader, string mcVersion, string loaderVersion) =>
        loader switch
        {
            Loader.NeoForge when !IsLegacy(loader, mcVersion) => $"neoforge-{loaderVersion}",
            Loader.NeoForge => $"{mcVersion}-neoforge-{loaderVersion}",
            _ => $"{mcVersion}-forge-{loaderVersion}"
        };

    /// <summary>Newest builds first, from the maven metadata the installers are published to.</summary>
    public async Task<List<string>> ListLoadersAsync(Loader loader, string mcVersion, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(mcVersion)) return new List<string>();

        var legacy = IsLegacy(loader, mcVersion);
        var maven = loader == Loader.NeoForge ? legacy ? NeoForgeLegacyMaven : NeoForgeMaven : ForgeMaven;
        var prefix = loader == Loader.NeoForge && !legacy ? NeoForgePrefix(mcVersion) : $"{mcVersion}-";
        if (prefix.Length == 0) return new List<string>();

        // NeoForge numbers already contain the game version, Forge prefixes it and the installer drops it.
        var keepGameVersion = loader == Loader.NeoForge && !legacy;

        var xml = await Downloader.GetStringAsync($"{maven}/maven-metadata.xml", ct);
        var matches = XDocument.Parse(xml)
            .Descendants("version")
            .Select(entry => entry.Value)
            .Where(value => value.StartsWith(prefix, StringComparison.Ordinal))
            .Select(value => keepGameVersion ? value : value[prefix.Length..])
            .Where(value => value.Length > 0)
            .Distinct(StringComparer.Ordinal)
            .ToList();

        // A game version that only ships beta builds still gets them, marked as such in the list.
        var stable = matches.Where(value => !value.Contains("beta", StringComparison.OrdinalIgnoreCase)).ToList();
        var versions = stable.Count > 0 ? stable : matches;

        versions.Sort(CompareVersions);
        versions.Reverse();
        return versions;
    }

    public async Task<string> LatestAsync(Loader loader, string mcVersion, CancellationToken ct = default)
    {
        var versions = await ListLoadersAsync(loader, mcVersion, ct);
        return versions.Count > 0
            ? versions[0]
            : throw new InvalidOperationException($"{Name(loader)} has no build for Minecraft {mcVersion}");
    }

    /// <summary>The loader number recorded in a version id written by the installer.</summary>
    public static string LoaderVersionOf(Loader loader, string mcVersion, string versionId)
    {
        if (loader == Loader.NeoForge)
        {
            return IsLegacy(loader, mcVersion)
                ? versionId.Replace($"{mcVersion}-neoforge-", "", StringComparison.Ordinal)
                : versionId.Replace("neoforge-", "", StringComparison.Ordinal);
        }

        return versionId.Replace($"{mcVersion}-forge-", "", StringComparison.Ordinal);
    }

    /// <summary>Returns the version id of an installed profile, running the installer the first time.</summary>
    public async Task<string> EnsureProfileAsync(
        Loader loader,
        string mcVersion,
        string? loaderVersion,
        string javaPath,
        Action<string>? log = null,
        CancellationToken ct = default)
    {
        var version = loaderVersion?.Trim() ?? "";
        if (version.Length == 0)
        {
            version = await LatestAsync(loader, mcVersion, ct);
        }
        else if (!File.Exists(Path.Combine(_paths.Versions, VersionId(loader, mcVersion, version), $"{VersionId(loader, mcVersion, version)}.json")))
        {
            // A build number that does not exist for this game version falls back to the newest build.
            var builds = await ListLoadersAsync(loader, mcVersion, ct);
            if (builds.Count == 0)
            {
                throw new InvalidOperationException($"{Name(loader)} has no build for Minecraft {mcVersion}");
            }

            if (!builds.Contains(version))
            {
                log?.Invoke($"{Name(loader)} {version} is not a build for Minecraft {mcVersion}; using {builds[0]}");
                version = builds[0];
            }
        }

        var id = VersionId(loader, mcVersion, version);

        var installed = Path.Combine(_paths.Versions, id, $"{id}.json");
        var complete = File.Exists(installed) && HasClientJars(loader, mcVersion, version, installed);
        if (!complete)
        {
            // A previous run that stopped early can leave the version JSON without the client jars.
            var brokenDir = Path.Combine(_paths.Versions, id);
            if (Directory.Exists(brokenDir)) Directory.Delete(brokenDir, recursive: true);
            await InstallAsync(loader, mcVersion, version, javaPath, log, ct);
        }

        if (!File.Exists(installed))
        {
            throw new InvalidOperationException(
                $"The {Name(loader)} installer did not write versions/{id}/{id}.json.");
        }

        if (!HasClientJars(loader, mcVersion, version, installed))
        {
            throw new InvalidOperationException(
                $"The {Name(loader)} installer did not finish: the client jars are missing. Launch again to retry.");
        }

        var cached = Path.Combine(_paths.Cache, "versions", $"{id}.json");
        Directory.CreateDirectory(Path.GetDirectoryName(cached)!);
        File.Copy(installed, cached, overwrite: true);
        return id;
    }

    private async Task InstallAsync(
        Loader loader,
        string mcVersion,
        string version,
        string javaPath,
        Action<string>? log,
        CancellationToken ct)
    {
        var legacy = IsLegacy(loader, mcVersion);
        var (url, fileName) = loader switch
        {
            Loader.NeoForge when !legacy =>
                ($"{NeoForgeMaven}/{version}/neoforge-{version}-installer.jar", $"neoforge-{version}-installer.jar"),
            Loader.NeoForge =>
                ($"{NeoForgeLegacyMaven}/{mcVersion}-{version}/forge-{mcVersion}-{version}-installer.jar",
                 $"neoforge-{mcVersion}-{version}-installer.jar"),
            _ => ($"{ForgeMaven}/{mcVersion}-{version}/forge-{mcVersion}-{version}-installer.jar",
                  $"forge-{mcVersion}-{version}-installer.jar")
        };

        var installer = Path.Combine(_paths.Cache, "installers", fileName);
        log?.Invoke($"Downloading {fileName}");
        await Downloader.DownloadAsync(url, installer, 0, ct);

        // The installers refuse to run in a folder without a launcher profile file.
        var profiles = Path.Combine(_paths.Root, "launcher_profiles.json");
        if (!File.Exists(profiles))
        {
            File.WriteAllText(profiles, "{\"profiles\":{},\"settings\":{\"language\":\"en_us\"},\"version\":3}");
        }

        var id = VersionId(loader, mcVersion, version);
        var versionDir = Path.Combine(_paths.Versions, id);
        const int attempts = 3;
        Exception? lastError = null;

        for (var attempt = 1; attempt <= attempts; attempt++)
        {
            try
            {
                await RunInstallerAsync(loader, version, id, javaPath, installer, log, ct);
                var installedJson = Path.Combine(versionDir, $"{id}.json");
                if (!File.Exists(installedJson))
                {
                    throw new InvalidOperationException(
                        $"The {Name(loader)} installer did not write versions/{id}/{id}.json.");
                }

                if (!HasClientJars(loader, mcVersion, version, installedJson))
                {
                    throw new InvalidOperationException(
                        $"The {Name(loader)} installer stopped before the client jars were written.");
                }

                lastError = null;
                break;
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                lastError = error;
                if (Directory.Exists(versionDir)) Directory.Delete(versionDir, recursive: true);
                if (attempt < attempts)
                {
                    log?.Invoke($"{Name(loader)} installer attempt {attempt} failed, retrying");
                    await Task.Delay(1500, ct);
                }
            }
        }

        if (lastError is not null) throw lastError;
    }

    /// <summary>The installer writes the version JSON first and the client jars last, so both must be checked.</summary>
    private bool HasClientJars(Loader loader, string mcVersion, string version, string jsonFile)
    {
        try
        {
            using var document = JsonDocument.Parse(File.ReadAllText(jsonFile));
            var mcpVersion = "";
            if (document.RootElement.TryGetProperty("arguments", out var arguments) &&
                arguments.TryGetProperty("game", out var game) && game.ValueKind == JsonValueKind.Array)
            {
                string? previous = null;
                foreach (var item in game.EnumerateArray())
                {
                    if (item.ValueKind != JsonValueKind.String)
                    {
                        previous = null;
                        continue;
                    }

                    var text = item.GetString() ?? "";
                    if (previous is "--fml.mcpVersion" or "--fml.neoFormVersion" && text.Length > 0) mcpVersion = text;
                    previous = text;
                }
            }

            // Newer installers name their client jars differently; only check the profiles that use mcpVersion.
            if (mcpVersion.Length == 0) return true;

            var clientBase = Path.Combine(_paths.Libraries, "net", "minecraft", "client", $"{mcVersion}-{mcpVersion}");
            var srg = Path.Combine(clientBase, $"client-{mcVersion}-{mcpVersion}-srg.jar");
            var extra = Path.Combine(clientBase, $"client-{mcVersion}-{mcpVersion}-extra.jar");
            var loaderJar = loader switch
            {
                Loader.NeoForge when !IsLegacy(loader, mcVersion) =>
                    Path.Combine(_paths.Libraries, "net", "neoforged", "neoforge", version, $"neoforge-{version}-client.jar"),
                Loader.NeoForge =>
                    Path.Combine(_paths.Libraries, "net", "neoforged", "forge", $"{mcVersion}-{version}", $"forge-{mcVersion}-{version}-client.jar"),
                _ =>
                    Path.Combine(_paths.Libraries, "net", "minecraftforge", "forge", $"{mcVersion}-{version}", $"forge-{mcVersion}-{version}-client.jar")
            };

            return File.Exists(srg) && File.Exists(extra) && File.Exists(loaderJar);
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private async Task RunInstallerAsync(
        Loader loader,
        string version,
        string id,
        string javaPath,
        string installer,
        Action<string>? log,
        CancellationToken ct)
    {
        log?.Invoke($"Installing {Name(loader)} {version}");
        var startInfo = new ProcessStartInfo
        {
            FileName = javaPath,
            WorkingDirectory = _paths.Root,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        startInfo.ArgumentList.Add("-jar");
        startInfo.ArgumentList.Add(installer);
        startInfo.ArgumentList.Add("--installClient");
        startInfo.ArgumentList.Add(_paths.Root);

        var output = new ConcurrentQueue<string>();
        using var process = new Process { StartInfo = startInfo };
        process.OutputDataReceived += (_, eventArgs) => { if (eventArgs.Data is { Length: > 0 } line) output.Enqueue(line); };
        process.ErrorDataReceived += (_, eventArgs) => { if (eventArgs.Data is { Length: > 0 } line) output.Enqueue(line); };

        if (!process.Start()) throw new InvalidOperationException($"Java did not start the {Name(loader)} installer.");
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        await process.WaitForExitAsync(ct);

        if (process.ExitCode != 0)
        {
            var tail = string.Join(Environment.NewLine, output.TakeLast(8));
            throw new InvalidOperationException(
                $"The {Name(loader)} installer failed with code {process.ExitCode}. {tail}".Trim());
        }

        log?.Invoke($"{Name(loader)} {version} installed");
    }

    private static int CompareVersions(string left, string right)
    {
        var a = NumericParts(left);
        var b = NumericParts(right);
        for (var i = 0; i < Math.Min(a.Count, b.Count); i++)
        {
            var result = a[i].CompareTo(b[i]);
            if (result != 0) return result;
        }

        return a.Count.CompareTo(b.Count);
    }

    /// <summary>Reads 26.4.0.31-beta as 26, 4, 0, 31 so a stable build sorts above its betas.</summary>
    private static List<int> NumericParts(string value)
    {
        var parts = new List<int>();
        foreach (var part in value.Split('.'))
        {
            var end = 0;
            while (end < part.Length && char.IsDigit(part[end])) end++;
            if (end == 0) break;

            parts.Add(int.Parse(part[..end]));
            if (end < part.Length) break;
        }

        return parts;
    }
}
