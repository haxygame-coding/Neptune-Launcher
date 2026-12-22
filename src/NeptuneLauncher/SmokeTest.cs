using System.Reflection;

namespace Neptune;

/// <summary>Runs the game pipeline against the live APIs without the interface.</summary>
public static class SmokeTest
{
    private static int _failures;

    public static async Task<int> RunAsync()
    {
        var paths = new Paths();
        paths.Ensure();

        Console.WriteLine($"Data folder: {paths.Root}");

        var mojang = new MojangClient(paths);
        var fabric = new FabricClient(paths);
        var forge = new ForgeClient(paths);
        var settings = new SettingsStore(paths);
        settings.Load();
        var instances = new InstanceStore(paths, fabric, forge);
        var servers = new ServerStore(paths, instances);
        var mods = new ModsClient(settings, instances);

        const string mc = "1.21.1";

        var versions = await mojang.ListVersionsAsync();
        Check("version manifest", versions.Count > 100, $"{versions.Count} versions");

        var vanilla = await mojang.GetMergedVersionAsync(mc);
        Check("vanilla version json", vanilla.MainClass is { Length: > 0 }, vanilla.MainClass ?? "");

        var fabricId = await fabric.EnsureProfileAsync(mc, null);
        var merged = await mojang.GetMergedVersionAsync(fabricId);
        Check("fabric merge", (merged.MainClass ?? "").Contains("fabric", StringComparison.OrdinalIgnoreCase), merged.MainClass ?? "");
        Check("fabric keeps vanilla libraries", merged.Libraries.Count > vanilla.Libraries.Count,
            $"{merged.Libraries.Count} libraries");

        var lastLabel = "";
        var prepared = await mojang.PrepareAsync(mc, (label, done, total) =>
        {
            if (label == lastLabel && done % 400 != 0 && done != total) return;
            lastLabel = label;
            Console.WriteLine($"  {label} {done}/{total}");
        });

        var clientJar = prepared.Classpath.LastOrDefault() ?? "";
        Check("client jar", File.Exists(clientJar), clientJar);
        Check("classpath", prepared.Classpath.Count > 5, $"{prepared.Classpath.Count} entries");
        var natives = Directory.Exists(prepared.NativesDirectory) ? Directory.GetFiles(prepared.NativesDirectory).Length : 0;
        Check("natives extracted", natives > 0, $"{natives} files");
        var assets = Directory.Exists(Path.Combine(paths.Assets, "objects")) ? Directory.GetDirectories(Path.Combine(paths.Assets, "objects")).Length : 0;
        Check("assets downloaded", assets > 100, $"{assets} buckets, index {prepared.AssetIndexId}");

        var concurrentDest = Path.Combine(paths.Cache, "concurrent-check.json");
        if (File.Exists(concurrentDest)) File.Delete(concurrentDest);
        var manifestUrl = "https://piston-meta.mojang.com/mc/game/version_manifest_v2.json";
        await Task.WhenAll(
            Downloader.DownloadAsync(manifestUrl, concurrentDest),
            Downloader.DownloadAsync(manifestUrl, concurrentDest));
        Check("two downloads of one file", File.Exists(concurrentDest) && new FileInfo(concurrentDest).Length > 1000);

        var hits = await mods.SearchAsync(ModSource.Modrinth, ModKind.Mod, "sodium", mc, Loader.Fabric);
        Check("modrinth search", hits.Count > 0, hits.FirstOrDefault()?.Name ?? "");
        Check("modrinth result says its side", hits.Any(hit => hit.HasSide), hits.FirstOrDefault(hit => hit.HasSide)?.SideLine ?? "none");
        var files = hits.Count > 0
            ? await mods.FilesAsync(ModSource.Modrinth, hits[0].ProjectId, mc, Loader.Fabric)
            : new List<ModFile>();
        Check("modrinth files", files.Count > 0, files.FirstOrDefault()?.FileName ?? "");

        var vanillaBlocked = false;
        try
        {
            await mods.SearchAsync(ModSource.Modrinth, ModKind.Mod, "sodium", mc, Loader.Vanilla);
        }
        catch (InvalidOperationException)
        {
            vanillaBlocked = true;
        }
        Check("vanilla instances cannot search mods", vanillaBlocked);
        Check("side label: client only", ModSearchResult.SideLabel("required", "unsupported") == "Client only");
        Check("side label: server only", ModSearchResult.SideLabel("unsupported", "required") == "Server only");
        Check("side label: both sides", ModSearchResult.SideLabel("required", "required") == "Client & server");
        Check("side label: unknown stays empty", ModSearchResult.SideLabel("unknown", "unknown") == "");
        Check("portable java stays inside the data folder",
            JavaStore.RuntimeDir(paths, 21).StartsWith(paths.Root, StringComparison.Ordinal), JavaStore.RuntimeDir(paths, 21));

        var instanceId = "smoke-instance";
        Directory.CreateDirectory(paths.InstanceDir(instanceId));
        servers.Save(instanceId, new List<ServerEntry> { new() { Name = "Test", Ip = "play.example.net" } });
        var saved = servers.Load(instanceId);
        var dat = paths.InstanceDir(instanceId) is var dir && File.Exists(Path.Combine(dir, "servers.dat"))
            ? File.ReadAllBytes(Path.Combine(dir, "servers.dat"))
            : Array.Empty<byte>();
        Check("servers round trip", saved.Count == 1 && saved[0].Ip == "play.example.net");
        Check("servers.dat written", dat.Length > 0 && dat[0] == 0x0A, $"{dat.Length} bytes");

        var recents = new RecentStore(paths);
        recents.Record(instanceId, "Test", "play.example.net");
        recents.Record("other-instance", "Other", "other.example.net");
        var recent = recents.Record(instanceId, "Test", "play.example.net");
        Check("recent servers keep the newest first", recent.Count == 2 && recent[0].Ip == "play.example.net",
            string.Join(", ", recent.Select(entry => entry.Ip)));
        Check("recent server time text",
            RecentStore.Ago(DateTimeOffset.UtcNow.AddHours(-3).ToUnixTimeMilliseconds()) == "3 h ago");

        var account = new Account { Type = AccountType.Offline, Name = "Tester", Uuid = new string('0', 32) };
        var instance = new Instance { Id = instanceId, Name = "Smoke", McVersion = mc, Loader = Loader.Vanilla };
        var args = LauncherService.BuildArguments(prepared, instance, account, settings.Current, 2048,
            paths.InstanceDir(instanceId), paths.Assets, paths.Libraries, prepared.LoggingFile);
        var line = string.Join(' ', args);
        Check("launch classpath", line.Contains("-cp") && line.Contains("client"));
        Check("launch username", line.Contains("--username Tester"));
        Check("launch game dir", line.Contains("--gameDir"));
        Check("server address with a port", LauncherService.ServerAddress("play.example.net:25566") == ("play.example.net", 25566));
        Check("server address default port", LauncherService.ServerAddress(" play.example.net ") == ("play.example.net", 25565));
        var serverArgs = LauncherService.BuildArguments(prepared, instance, account, settings.Current, 2048,
            paths.InstanceDir(instanceId), paths.Assets, paths.Libraries, prepared.LoggingFile,
            new ServerEntry { Name = "Test", Ip = "play.example.net:25566" });
        Check("launch straight into a server", string.Join(' ', serverArgs).Contains("--server play.example.net --port 25566"));
        Check("java found", File.Exists(settings.DetectJava()) || settings.DetectJava() == "java", settings.DetectJava());
        Check("microsoft client id falls back to the built-in one",
            MicrosoftAuth.ClientIdOf(new Settings()) == MicrosoftAuth.DefaultClientId);
        Check("built-in microsoft client id looks like a GUID",
            Guid.TryParse(MicrosoftAuth.DefaultClientId, out _), MicrosoftAuth.DefaultClientId);

        var version = typeof(SmokeTest).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "";
        var parts = version.Split('.');
        Check("version has three numeric parts",
            parts.Length == 3 && parts.All(part => int.TryParse(part, out _)), version);
        Check("release notes for this version", ReleaseNotes.For(version.Split('+')[0]) is { Items.Length: > 0 }, version);
        Check("newer launcher version is detected", UpdateService.IsNewer("0.6.12", "0.6.11"));
        Check("same launcher version is not newer", !UpdateService.IsNewer("0.6.11", "0.6.11"));
        Check("new major launcher version is newer", UpdateService.IsNewer("v1.0.0", "0.9.9"));
        Check("microsoft client id from settings wins",
            MicrosoftAuth.ClientIdOf(new Settings { MicrosoftClientId = " test-id " }) == "test-id");
        var noClientId = "";
        try
        {
            await MicrosoftAuth.RequestDeviceCodeAsync("");
        }
        catch (InvalidOperationException error)
        {
            noClientId = error.Message;
        }
        Check("microsoft sign-in says when no client id is built in", noClientId.Contains("client ID", StringComparison.Ordinal), noClientId);

        var runtimes = new List<JavaRuntime>
        {
            new() { Path = "/java8", Major = 8 },
            new() { Path = "/java17", Major = 17 },
            new() { Path = "/java21", Major = 21 },
            new() { Path = "/java27", Major = 27 }
        };
        Check("java matches the version", SettingsStore.Pick(runtimes, 17).Path == "/java17", SettingsStore.Pick(runtimes, 17).Path);
        Check("java falls back above the minimum", SettingsStore.Pick(runtimes, 19).Path == "/java21", SettingsStore.Pick(runtimes, 19).Path);
        Check("java newest when nothing is required", SettingsStore.Pick(runtimes, null).Path == "/java27", SettingsStore.Pick(runtimes, null).Path);
        Check("java for 1.21.1", SettingsStore.Pick(runtimes, LauncherService.RequiredJava("1.21.1", null)).Path == "/java21");
        Check("java for 1.16.5", SettingsStore.Pick(runtimes, LauncherService.RequiredJava("1.16.5", null)).Path == "/java8");

        var forGame = settings.DetectJava(LauncherService.RequiredJava(mc, null));
        Check("java for the game version", SettingsStore.MajorVersion(forGame) is >= 21, forGame);

        Check("java warning on a lower release",
            LauncherService.JavaWarning(mc, new JavaChoice { Path = "/java17", Major = 17, Required = 21 }) is { } low && low.Contains("needs Java 21"));
        Check("java warning on a newer release",
            LauncherService.JavaWarning(mc, new JavaChoice { Path = "/java27", Major = 27, Required = 21 }) is not null);
        Check("no java warning on the right release",
            LauncherService.JavaWarning(mc, new JavaChoice { Path = "/java21", Major = 21, Required = 21 }) is null);

        var forgeBuilds = await forge.ListLoadersAsync(Loader.Forge, mc);
        Check("forge builds", forgeBuilds.Count > 0, forgeBuilds.FirstOrDefault() ?? "");
        var neoBuilds = await forge.ListLoadersAsync(Loader.NeoForge, mc);
        Check("neoforge builds", neoBuilds.Count > 0, neoBuilds.FirstOrDefault() ?? "");
        Check("neoforge builds keep the game version",
            neoBuilds.FirstOrDefault(build => build.StartsWith("21.1.", StringComparison.Ordinal)) is not null);
        var neoTwoPart = await forge.ListLoadersAsync(Loader.NeoForge, "26.4");
        Check("neoforge builds for a two part version", neoTwoPart.Count > 0, neoTwoPart.FirstOrDefault() ?? "");
        var neoBetaOnly = await forge.ListLoadersAsync(Loader.NeoForge, "1.21.9");
        Check("neoforge keeps betas when nothing is stable", neoBetaOnly.Count > 0, neoBetaOnly.FirstOrDefault() ?? "");
        var neoLegacy = await forge.ListLoadersAsync(Loader.NeoForge, "1.20.1");
        Check("neoforge 1.20.1 builds", neoLegacy.Count > 0, neoLegacy.FirstOrDefault() ?? "");
        Check("forge version id", ForgeClient.VersionId(Loader.Forge, "1.20.1", "47.2.0") == "1.20.1-forge-47.2.0");
        Check("neoforge version id", ForgeClient.VersionId(Loader.NeoForge, "1.21.1", "21.1.80") == "neoforge-21.1.80");
        Check("neoforge 1.20.1 version id", ForgeClient.VersionId(Loader.NeoForge, "1.20.1", "47.1.106") == "1.20.1-neoforge-47.1.106");

        // The installers download a full loader, so they only run when asked for.
        if (Environment.GetEnvironmentVariable("NEPTUNE_SMOKE_FORGE") is { Length: > 0 })
        {
            var java = settings.DetectJava(LauncherService.RequiredJava(mc, null));
            var forgeId = await forge.EnsureProfileAsync(Loader.Forge, mc, null, java, line => Console.WriteLine($"  {line}"));
            Check("forge profile installed", File.Exists(Path.Combine(paths.Versions, forgeId, $"{forgeId}.json")), forgeId);

            var forgeMerged = await mojang.GetMergedVersionAsync(forgeId);
            Check("forge main class", (forgeMerged.MainClass ?? "").Contains("forge", StringComparison.OrdinalIgnoreCase), forgeMerged.MainClass ?? "");
            Check("forge keeps vanilla libraries", forgeMerged.Libraries.Count > vanilla.Libraries.Count, $"{forgeMerged.Libraries.Count} libraries");

            var forgePrepared = await mojang.PrepareAsync(forgeId);
            var forgeArgs = LauncherService.BuildArguments(forgePrepared, instance, account, settings.Current, 2048,
                paths.InstanceDir(instanceId), paths.Assets, paths.Libraries, forgePrepared.LoggingFile);
            var forgeLine = string.Join(' ', forgeArgs);
            Check("forge classpath", forgePrepared.Classpath.Count > prepared.Classpath.Count, $"{forgePrepared.Classpath.Count} entries");
            Check("forge library directory", forgeLine.Contains(paths.Libraries), paths.Libraries);
            Check("forge resolves every variable", !forgeLine.Contains("${"), forgeLine.Length > 4000 ? "long command" : forgeLine);

            var neoId = await forge.EnsureProfileAsync(Loader.NeoForge, mc, null, java);
            var neoMerged = await mojang.GetMergedVersionAsync(neoId);
            Check("neoforge profile installed", File.Exists(Path.Combine(paths.Versions, neoId, $"{neoId}.json")), neoId);
            var neoMain = neoMerged.MainClass ?? "";
            Check("neoforge main class",
                neoMain.Contains("neoforge", StringComparison.OrdinalIgnoreCase) ||
                neoMain.Contains("bootstraplauncher", StringComparison.OrdinalIgnoreCase), neoMain);

            var neoPrepared = await mojang.PrepareAsync(neoId);
            var neoArgs = LauncherService.BuildArguments(neoPrepared, instance, account, settings.Current, 2048,
                paths.InstanceDir(instanceId), paths.Assets, paths.Libraries, neoPrepared.LoggingFile);
            var neoLine = string.Join(' ', neoArgs);
            Check("neoforge classpath", neoPrepared.Classpath.Count > prepared.Classpath.Count, $"{neoPrepared.Classpath.Count} entries");
            Check("neoforge resolves every variable", !neoLine.Contains("${"));
        }

        Console.WriteLine(_failures == 0 ? "ALL CHECKS PASSED" : $"{_failures} CHECK(S) FAILED");
        return _failures == 0 ? 0 : 1;
    }

    private static void Check(string label, bool condition, string detail = "")
    {
        Console.WriteLine($"{(condition ? "PASS" : "FAIL")} {label}{(detail.Length > 0 ? ": " + detail : "")}");
        if (!condition) _failures++;
    }
}
