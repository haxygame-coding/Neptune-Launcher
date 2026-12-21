using System.Diagnostics;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace Neptune;

/// <summary>The Java an instance would start with, and the release its game version targets.</summary>
public sealed class JavaChoice
{
    public string Path { get; init; } = "";
    public int? Major { get; init; }
    public int? Required { get; init; }
}

public sealed class LauncherService
{
    private readonly Paths _paths;
    private readonly SettingsStore _settings;
    private readonly AccountStore _accounts;
    private readonly ServerStore _servers;
    private readonly InstanceStore _instances;
    private readonly MojangClient _mojang;
    private readonly FabricClient _fabric;
    private readonly ForgeClient _forge;
    private readonly RecentStore _recents;
    private readonly IJavaRuntimeService _java;

    private Process? _process;
    private bool _launching;

    public LauncherService(
        Paths paths,
        SettingsStore settings,
        AccountStore accounts,
        ServerStore servers,
        InstanceStore instances,
        MojangClient mojang,
        FabricClient fabric,
        ForgeClient forge,
        RecentStore recents,
        IJavaRuntimeService java)
    {
        _paths = paths;
        _settings = settings;
        _accounts = accounts;
        _servers = servers;
        _instances = instances;
        _mojang = mojang;
        _fabric = fabric;
        _forge = forge;
        _recents = recents;
        _java = java;
    }

    public event Action<string, bool>? LogLine;
    public event Action<string, int, int>? Progress;
    public event Action? Started;
    public event Action<int?>? Exited;

    public string? RunningInstanceId { get; private set; }

    /// <summary>The server name when the game was started straight into one.</summary>
    public string? RunningServerName { get; private set; }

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

    public async Task LaunchAsync(Instance instance, ServerEntry? server = null, CancellationToken ct = default)
    {
        if (IsRunning || _launching) throw new InvalidOperationException(Loc.T("Launch_AlreadyRunning"));

        _launching = true;
        Process process;

        try
        {
            process = await StartAsync(instance, server, ct);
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

        Log(Loc.F("Launch_Exited", code), code is not 0);
        RunningInstanceId = null;
        RunningServerName = null;
        Exited?.Invoke(code);
    }

    private async Task<Process> StartAsync(Instance instance, ServerEntry? server, CancellationToken ct)
    {
        var account = _accounts.Active ?? throw new InvalidOperationException(Loc.T("Launch_NoAccount"));
        var settings = _settings.Current;

        if (account.Type == AccountType.Microsoft &&
            account.ExpiresAt < DateTimeOffset.UtcNow.AddMinutes(1).ToUnixTimeMilliseconds())
        {
            Log(Loc.T("Launch_RefreshingSession"), false);
            account = await MicrosoftAuth.RefreshAsync(MicrosoftAuth.ClientIdOf(settings), account, ct);
            _accounts.UpsertMicrosoft(account);
        }

        Progress?.Invoke(Loc.T("Launch_PreparingFiles"), 0, 1);

        // The version JSON gives javaVersion.majorVersion; the version number is only a fallback.
        var resolution = await _java.ResolveRuntimeForInstanceAsync(instance, ct);
        var java = resolution.Path;
        Log(resolution.Reason, false);

        // Forge and NeoForge run their installer with this Java before the files can be prepared.
        var versionId = await ResolveVersionIdAsync(instance, java, ct);

        var prepared = await _mojang.PrepareAsync(versionId, (label, done, total) => Progress?.Invoke(label, done, total), ct);

        var required = RequiredJava(instance.McVersion, prepared.JavaMajor);
        var choice = new JavaChoice { Path = java, Major = resolution.Major, Required = required };
        if (required != resolution.Required)
        {
            Log(Loc.F("Launch_JsonNeeds", instance.McVersion, required?.ToString() ?? "?", resolution.Required?.ToString() ?? "?"), false);
        }

        if (JavaWarning(instance.McVersion, choice) is { } warning)
        {
            Log(Loc.F("Launch_JavaSetAnother", warning), true);
        }
        else if (required is { } need)
        {
            Log(Loc.F("Launch_JavaOk", choice.Major?.ToString() ?? "?", instance.McVersion, need), false);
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
            _paths.Libraries,
            prepared.LoggingFile,
            server);

        Progress?.Invoke(Loc.T("Launch_StartingMinecraft"), 1, 1);
        Log(Loc.F("Launch_JavaPath", java), false);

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
        var stdout = new GameLogFormatter();
        var stderr = new GameLogFormatter();
        process.OutputDataReceived += (_, eventArgs) =>
        {
            if (eventArgs.Data is null) return;
            foreach (var line in stdout.Feed(eventArgs.Data)) Log(line, false);
        };
        process.ErrorDataReceived += (_, eventArgs) =>
        {
            if (eventArgs.Data is null) return;
            foreach (var line in stderr.Feed(eventArgs.Data)) Log(line, true);
        };

        if (!process.Start()) throw new InvalidOperationException("Java did not start.");
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();

        _process = process;
        RunningInstanceId = instance.Id;
        RunningServerName = server?.Name;
        instance.LastPlayed = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        _instances.Save(instance);
        Started?.Invoke();

        if (server is not null)
        {
            try
            {
                _recents.Record(instance.Id, server.Name, server.Ip);
            }
            catch (IOException)
            {
                // A recent list that cannot be written must not stop the game.
            }
        }

        return process;
    }

    /// <summary>The Java the instance starts with, judged from its version number rather than the downloaded JSON.</summary>
    public JavaChoice ChooseJava(Instance instance)
    {
        var required = RequiredJava(instance.McVersion, null);
        var java = ResolveJava(instance, _settings.Current, required);
        return new JavaChoice { Path = java, Major = SettingsStore.MajorVersion(java), Required = required };
    }

    /// <summary>Same choice as ResolveRuntimeForInstanceAsync, without waiting for the version JSON.</summary>
    public async Task<JavaChoice> ChooseJavaAsync(Instance instance, CancellationToken ct = default)
    {
        var resolution = await _java.ResolveRuntimeForInstanceAsync(instance, ct);
        return new JavaChoice { Path = resolution.Path, Major = resolution.Major, Required = resolution.Required };
    }

    /// <summary>A message when the Java that would start the game is not the release the version targets.</summary>
    public static string? JavaWarning(string mcVersion, JavaChoice choice)
    {
        if (choice.Required is null || choice.Major == choice.Required) return null;
        if (choice.Major is null)
            return Loc.F("Launch_JavaUnreadable", choice.Path, mcVersion, choice.Required);
        if (choice.Major < choice.Required)
            return Loc.F("Launch_JavaNeeds", mcVersion, choice.Required, choice.Path, choice.Major);
        return Loc.F("Launch_JavaBuiltFor", mcVersion, choice.Required, choice.Path, choice.Major);
    }

    /// <summary>The version the game starts from: vanilla, a Fabric profile or an installed Forge profile.</summary>
    private async Task<string> ResolveVersionIdAsync(Instance instance, string java, CancellationToken ct)
    {
        if (instance.Loader == Loader.Vanilla) return instance.McVersion;

        var versionId = instance.Loader == Loader.Fabric
            ? await _fabric.EnsureProfileAsync(instance.McVersion, instance.FabricLoader, ct)
            : await _forge.EnsureProfileAsync(
                instance.Loader, instance.McVersion, instance.LoaderVersion, java, line => Log(line, false), ct);

        // Keep the instance on the loader build that was really installed, after a fallback.
        string resolved;
        if (instance.Loader == Loader.Fabric)
        {
            var prefix = "fabric-loader-";
            var suffix = $"-{instance.McVersion}";
            resolved = versionId.StartsWith(prefix, StringComparison.Ordinal) &&
                       versionId.EndsWith(suffix, StringComparison.Ordinal)
                ? versionId[prefix.Length..^suffix.Length]
                : instance.FabricLoader ?? "";
            if (resolved.Length > 0 && resolved != instance.FabricLoader)
            {
                instance.FabricLoader = resolved;
                _instances.Save(instance);
            }
        }
        else
        {
            resolved = ForgeClient.LoaderVersionOf(instance.Loader, instance.McVersion, versionId);
            if (resolved.Length > 0 && resolved != instance.LoaderVersion)
            {
                instance.LoaderVersion = resolved;
                _instances.Save(instance);
            }
        }

        return versionId;
    }

    /// <summary>A Java chosen for the instance wins; then the portable runtime for the release; then Settings.</summary>
    private string ResolveJava(Instance instance, Settings settings, int? requiredMajor)
    {
        if (!string.IsNullOrWhiteSpace(instance.JavaPath) && File.Exists(instance.JavaPath)) return instance.JavaPath;
        if (requiredMajor is { } major && JavaStore.PortablePath(_paths, major) is { } portable) return portable;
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
        string librariesRoot,
        string? loggingFile,
        ServerEntry? server = null)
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
            ["clientid"] = MicrosoftAuth.ClientIdOf(settings),
            ["user_type"] = account.Type == AccountType.Microsoft ? "msa" : "legacy",
            ["user_properties"] = "{}",
            ["version_name"] = version.Id,
            ["version_type"] = version.Type ?? "release",
            ["game_directory"] = instanceDir,
            ["assets_root"] = assetsRoot,
            ["assets_index_name"] = prepared.AssetIndexId,
            ["natives_directory"] = prepared.NativesDirectory,
            ["launcher_name"] = "neptune-launcher",
            ["launcher_version"] = typeof(LauncherService).Assembly
                .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
                ?.Split('+')[0] ?? "0.0.0",
            ["classpath"] = classpath,
            ["library_directory"] = librariesRoot,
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

        // Joining a server from the list: the game dials it as soon as the title screen would show.
        if (server is not null && server.Ip.Trim() is { Length: > 0 } address)
        {
            var (host, port) = ServerAddress(address);
            arguments.Add("--server");
            arguments.Add(host);
            arguments.Add("--port");
            arguments.Add(port.ToString());
        }

        return arguments;
    }

    /// <summary>Reads "host" or "host:port" the way the vanilla server list accepts it.</summary>
    public static (string Host, int Port) ServerAddress(string address)
    {
        var trimmed = address.Trim();
        var colon = trimmed.LastIndexOf(':');
        if (colon > 0 && int.TryParse(trimmed[(colon + 1)..], out var port) && port is > 0 and <= 65535)
        {
            return (trimmed[..colon], port);
        }

        return (trimmed, 25565);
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
