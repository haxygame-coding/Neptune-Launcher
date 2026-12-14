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
        var settings = new SettingsStore(paths);
        settings.Load();
        var instances = new InstanceStore(paths, fabric);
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

        var hits = await mods.SearchAsync(ModSource.Modrinth, "sodium", mc, Loader.Fabric);
        Check("modrinth search", hits.Count > 0, hits.FirstOrDefault()?.Name ?? "");
        var files = hits.Count > 0
            ? await mods.FilesAsync(ModSource.Modrinth, hits[0].ProjectId, mc, Loader.Fabric)
            : new List<ModFile>();
        Check("modrinth files", files.Count > 0, files.FirstOrDefault()?.FileName ?? "");

        var instanceId = "smoke-instance";
        Directory.CreateDirectory(paths.InstanceDir(instanceId));
        servers.Save(instanceId, new List<ServerEntry> { new() { Name = "Test", Ip = "play.example.net" } });
        var saved = servers.Load(instanceId);
        var dat = paths.InstanceDir(instanceId) is var dir && File.Exists(Path.Combine(dir, "servers.dat"))
            ? File.ReadAllBytes(Path.Combine(dir, "servers.dat"))
            : Array.Empty<byte>();
        Check("servers round trip", saved.Count == 1 && saved[0].Ip == "play.example.net");
        Check("servers.dat written", dat.Length > 0 && dat[0] == 0x0A, $"{dat.Length} bytes");

        var account = new Account { Type = AccountType.Offline, Name = "Tester", Uuid = new string('0', 32) };
        var instance = new Instance { Id = instanceId, Name = "Smoke", McVersion = mc, Loader = Loader.Vanilla };
        var args = LauncherService.BuildArguments(prepared, instance, account, settings.Current, 2048,
            paths.InstanceDir(instanceId), paths.Assets, prepared.LoggingFile);
        var line = string.Join(' ', args);
        Check("launch classpath", line.Contains("-cp") && line.Contains("client"));
        Check("launch username", line.Contains("--username Tester"));
        Check("launch game dir", line.Contains("--gameDir"));
        Check("java found", File.Exists(settings.DetectJava()) || settings.DetectJava() == "java", settings.DetectJava());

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

        Console.WriteLine(_failures == 0 ? "ALL CHECKS PASSED" : $"{_failures} CHECK(S) FAILED");
        return _failures == 0 ? 0 : 1;
    }

    private static void Check(string label, bool condition, string detail = "")
    {
        Console.WriteLine($"{(condition ? "PASS" : "FAIL")} {label}{(detail.Length > 0 ? ": " + detail : "")}");
        if (!condition) _failures++;
    }
}
