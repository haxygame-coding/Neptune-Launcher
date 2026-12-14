using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace Neptune;

public sealed class LauncherService
{
    private readonly Paths _paths;
    private readonly SettingsStore _settings;
    private readonly AccountStore _accounts;
    private readonly ServerStore _servers;
    private readonly InstanceStore _instances;
    private readonly MojangClient _mojang;
    private readonly FabricClient _fabric;

    private Process? _process;
    private bool _launching;

    public LauncherService(
        Paths paths,
        SettingsStore settings,
        AccountStore accounts,
        ServerStore servers,
        InstanceStore instances,
        MojangClient mojang,
        FabricClient fabric)
    {
        _paths = paths;
        _settings = settings;
        _accounts = accounts;
        _servers = servers;
        _instances = instances;
        _mojang = mojang;
        _fabric = fabric;
    }

    public event Action<string, bool>? LogLine;
    public event Action<string, int, int>? Progress;
    public event Action<int?>? Exited;

    public string? RunningInstanceId { get; private set; }

    public bool IsRunning => _process is { HasExited: false };

    public bool IsLaunching => _launching;

    public void Stop()
    {
        if (!IsRunning) return;
        try
        {
            _process!.Kill(entireProcessTree: true);
        }
        catch (InvalidOperationException)
        {
            // The game closed between the check and the kill.
        }
    }

    public async Task LaunchAsync(Instance instance, CancellationToken ct = default)
    {
        if (IsRunning || _launching) throw new InvalidOperationException("An instance is already running.");

        _launching = true;
        Process process;

        try
        {
            process = await StartAsync(instance, ct);
        }
        finally
        {
            _launching = false;
        }

        var code = await Task.Run(() =>
        {
            process.WaitForExit();
            return (int?)process.ExitCode;
        }, CancellationToken.None);

        Log($"Minecraft exited with code {code}", code is not 0);
        RunningInstanceId = null;
        Exited?.Invoke(code);
    }

    private async Task<Process> StartAsync(Instance instance, CancellationToken ct)
    {
        var account = _accounts.Active ?? throw new InvalidOperationException("Add an account before you launch the game.");
        var settings = _settings.Current;

        if (account.Type == AccountType.Microsoft &&
            account.ExpiresAt < DateTimeOffset.UtcNow.AddMinutes(1).ToUnixTimeMilliseconds())
        {
            Log("Refreshing the Microsoft session", false);
            account = await MicrosoftAuth.RefreshAsync(settings.MicrosoftClientId, account, ct);
            _accounts.UpsertMicrosoft(account);
        }

        Progress?.Invoke("Preparing files", 0, 1);
        var versionId = instance.Loader == Loader.Fabric
            ? await _fabric.EnsureProfileAsync(instance.McVersion, instance.FabricLoader, ct)
            : instance.McVersion;

        var prepared = await _mojang.PrepareAsync(versionId, (label, done, total) => Progress?.Invoke(label, done, total), ct);

        var required = RequiredJava(instance.McVersion, prepared.JavaMajor);
        var java = ResolveJava(instance, settings, required);
        var major = SettingsStore.MajorVersion(java);
        if (major is not null && required is not null && major < required)
        {
            Log($"Minecraft {instance.McVersion} needs Java {required}, found Java {major}. Set the Java path for this instance or in Settings.", true);
        }

        _servers.Save(instance.Id, _servers.Load(instance.Id));

        var instanceDir = _paths.InstanceDir(instance.Id);
        var arguments = BuildArguments(
            prepared,
            instance,
            account,
            settings,
            instance.MemoryMb ?? settings.MemoryMb,
            instanceDir,
            _paths.Assets,
            prepared.LoggingFile);

        Progress?.Invoke("Starting Minecraft", 1, 1);
        Log($"Java: {java}", false);

        var startInfo = new ProcessStartInfo
        {
            FileName = java,
            WorkingDirectory = instanceDir,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };

        foreach (var argument in arguments) startInfo.ArgumentList.Add(argument);

        var process = new Process { StartInfo = startInfo };
        process.OutputDataReceived += (_, eventArgs) => { if (eventArgs.Data is not null) Log(eventArgs.Data, false); };
        process.ErrorDataReceived += (_, eventArgs) => { if (eventArgs.Data is not null) Log(eventArgs.Data, true); };

        if (!process.Start()) throw new InvalidOperationException("Java did not start.");
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();

        _process = process;
        RunningInstanceId = instance.Id;
        instance.LastPlayed = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        _instances.Save(instance);

        return process;
    }

    /// <summary>An instance can point to its own Java; otherwise the release the version targets comes first.</summary>
    private string ResolveJava(Instance instance, Settings settings, int? requiredMajor)
    {
        if (!string.IsNullOrWhiteSpace(instance.JavaPath) && File.Exists(instance.JavaPath)) return instance.JavaPath;
        if (!string.IsNullOrWhiteSpace(settings.JavaPath) && File.Exists(settings.JavaPath)) return settings.JavaPath;
        return _settings.DetectJava(requiredMajor);
    }

    /// <summary>Old versions have no javaVersion field, so the version number gives the Java release.</summary>
    public static int? RequiredJava(string mcVersion, int? fromJson)
    {
        if (fromJson is not null) return fromJson;

        var parts = mcVersion.Split('.');
        if (parts.Length < 2 || parts[0] != "1" || !int.TryParse(parts[1], out var minor)) return null;

        var patch = parts.Length > 2 && int.TryParse(parts[2], out var value) ? value : 0;
        if (minor < 17) return 8;
        if (minor < 20 || (minor == 20 && patch < 5)) return 17;
        return 21;
    }

    /// <summary>Mirrors the vanilla argument layout: memory, JVM arguments, main class, then game arguments.</summary>
    public static List<string> BuildArguments(
        PreparedVersion prepared,
        Instance instance,
        Account account,
        Settings settings,
        int memoryMb,
        string instanceDir,
        string assetsRoot,
        string? loggingFile)
    {
        var version = prepared.Json;
        var classpath = string.Join(Path.PathSeparator, prepared.Classpath);

        var variables = new Dictionary<string, string>
        {
            ["auth_player_name"] = account.Name,
            ["auth_uuid"] = account.Uuid.Replace("-", ""),
            ["auth_access_token"] = string.IsNullOrEmpty(account.AccessToken) ? "0" : account.AccessToken,
            ["auth_session"] = string.IsNullOrEmpty(account.AccessToken) ? "0" : account.AccessToken,
            ["auth_xuid"] = account.Xuid ?? "",
            ["clientid"] = settings.MicrosoftClientId,
            ["user_type"] = account.Type == AccountType.Microsoft ? "msa" : "legacy",
            ["user_properties"] = "{}",
            ["version_name"] = version.Id,
            ["version_type"] = version.Type ?? "release",
            ["game_directory"] = instanceDir,
            ["assets_root"] = assetsRoot,
            ["assets_index_name"] = prepared.AssetIndexId,
            ["natives_directory"] = prepared.NativesDirectory,
            ["launcher_name"] = "neptune-launcher",
            ["launcher_version"] = "0.2.0",
            ["classpath"] = classpath,
            ["library_directory"] = "",
            ["classpath_separator"] = Path.PathSeparator.ToString(),
            ["resolution_width"] = "854",
            ["resolution_height"] = "480"
        };

        string Substitute(string value) => Regex.Replace(
            value,
            "\\$\\{([a-z_]+)\\}",
            match =>
            {
                var key = match.Groups[1].Value;
                if (key == "path") return loggingFile ?? "";
                return variables.TryGetValue(key, out var replacement) ? replacement : match.Value;
            });

        var arguments = new List<string> { $"-Xmx{Math.Max(512, memoryMb)}M" };

        if (version.Arguments?.Jvm is { Count: > 0 } jvmEntries)
        {
            arguments.AddRange(Collect(jvmEntries).Select(Substitute));
        }
        else
        {
            arguments.Add($"-Djava.library.path={prepared.NativesDirectory}");
            arguments.Add("-cp");
            arguments.Add(classpath);
        }

        if (!string.IsNullOrEmpty(loggingFile) && !string.IsNullOrEmpty(version.Logging?.Client?.Argument))
        {
            arguments.Add(Substitute(version.Logging.Client.Argument));
        }

        arguments.AddRange(SplitArguments(instance.JvmArgs));
        arguments.Add(version.MainClass ?? "net.minecraft.client.main.Main");

        if (version.Arguments?.Game is { Count: > 0 } gameEntries)
        {
            arguments.AddRange(Collect(gameEntries).Select(Substitute));
        }
        else if (!string.IsNullOrEmpty(version.MinecraftArguments))
        {
            arguments.AddRange(version.MinecraftArguments
                .Split(' ', StringSplitOptions.RemoveEmptyEntries)
                .Select(Substitute));
        }

        return arguments;
    }

    private static IEnumerable<string> Collect(List<JsonElement> entries)
    {
        foreach (var entry in entries)
        {
            if (entry.ValueKind == JsonValueKind.String)
            {
                var text = entry.GetString();
                if (!string.IsNullOrEmpty(text)) yield return text;
                continue;
            }

            if (entry.ValueKind != JsonValueKind.Object) continue;
            if (!MojangClient.RulesAllow(ReadRules(entry))) continue;
            if (!entry.TryGetProperty("value", out var value)) continue;

            if (value.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in value.EnumerateArray())
                {
                    var text = item.GetString();
                    if (!string.IsNullOrEmpty(text)) yield return text;
                }
            }
            else
            {
                var text = value.GetString();
                if (!string.IsNullOrEmpty(text)) yield return text;
            }
        }
    }

    private static List<Rule>? ReadRules(JsonElement entry)
    {
        if (!entry.TryGetProperty("rules", out var rules) || rules.ValueKind != JsonValueKind.Array) return null;
        return JsonSerializer.Deserialize<List<Rule>>(rules.GetRawText(), Json.Options);
    }

    private static IEnumerable<string> SplitArguments(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) yield break;
        foreach (Match match in Regex.Matches(value, "\"([^\"]*)\"|'([^']*)'|(\\S+)"))
        {
            yield return match.Groups[1].Success
                ? match.Groups[1].Value
                : match.Groups[2].Success
                    ? match.Groups[2].Value
                    : match.Groups[3].Value;
        }
    }

    private void Log(string line, bool error) => LogLine?.Invoke(line, error);
}
