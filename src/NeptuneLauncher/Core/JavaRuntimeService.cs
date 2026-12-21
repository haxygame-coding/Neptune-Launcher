using System.Diagnostics;
using System.Formats.Tar;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Neptune;

/// <summary>One Java runtime found on this computer or in the portable java/ folder.</summary>
public sealed class JavaRuntimeInfo
{
    public int? Major { get; init; }
    public string FullVersion { get; init; } = "";
    public string Vendor { get; init; } = "";
    public string Architecture { get; init; } = "";
    public string FolderPath { get; init; } = "";
    public string ExecutablePath { get; init; } = "";
    public bool IsPortable { get; init; }
    public bool IsValid { get; init; }
    public string Error { get; init; } = "";

    /// <summary>Top-level folder under java/ for a portable runtime; empty for a system runtime.</summary>
    public string PortableDir { get; init; } = "";

    public string Title => $"Java {Major?.ToString() ?? "?"}";

    public string VersionLabel => string.IsNullOrEmpty(FullVersion) ? Loc.T("Model_UnknownVersion") : FullVersion;

    public string MetaLine => string.Join(" · ", new[] { Vendor, Architecture }.Where(part => part.Length > 0));

    public string OriginLabel => IsPortable ? Loc.T("Model_PortableNeptune") : Loc.T("Model_System");

    public string StateLabel => IsValid ? Loc.T("Model_Valid") : Loc.T("Model_Corrupt");

    public bool IsCorrupt => !IsValid;
}

/// <summary>The Java chosen for an instance, with the reason shown in the launch log.</summary>
public sealed class JavaResolution
{
    public string Path { get; init; } = "";
    public int? Major { get; init; }
    public int? Required { get; init; }
    public string Origin { get; init; } = "";
    public string Portability { get; init; } = "";
    public string Reason { get; init; } = "";
}

public sealed record JavaDownloadProgress(string Stage, string Message, long BytesDone, long BytesTotal)
{
    public double Percent => BytesTotal > 0 ? Math.Clamp(BytesDone * 100.0 / BytesTotal, 0, 100) : 0;
}

public interface IJavaRuntimeService
{
    IReadOnlyList<JavaRuntimeInfo> ScanInstalledRuntimes(bool rescan = false);

    Task<int?> RequiredMajorAsync(Instance instance, CancellationToken ct = default);

    Task<JavaResolution> ResolveRuntimeForInstanceAsync(Instance instance, CancellationToken ct = default);

    Task<string> DownloadRuntimeAsync(int majorVersion, IProgress<JavaDownloadProgress>? progress = null, CancellationToken ct = default);

    Task DeleteRuntimeAsync(JavaRuntimeInfo runtime);
}

/// <summary>Scans, resolves and installs Java runtimes. Portable runtimes live in java/&lt;major&gt;.</summary>
public sealed class JavaRuntimeService : IJavaRuntimeService
{
    private readonly Paths _paths;
    private readonly SettingsStore _settings;
    private readonly MojangClient _mojang;
    private List<JavaRuntimeInfo>? _cache;
    private readonly Dictionary<string, JavaProbe> _probes = new(StringComparer.OrdinalIgnoreCase);

    public JavaRuntimeService(Paths paths, SettingsStore settings, MojangClient mojang)
    {
        _paths = paths;
        _settings = settings;
        _mojang = mojang;
    }

    public event Action<string, bool>? LogLine;

    private void Log(string line, bool error = false) => LogLine?.Invoke(line, error);

    public IReadOnlyList<JavaRuntimeInfo> ScanInstalledRuntimes(bool rescan = false)
    {
        if (!rescan && _cache is not null) return _cache;
        if (rescan) _probes.Clear();

        var result = new List<JavaRuntimeInfo>();
        var seenExecutables = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        ScanPortable(result, seenExecutables);
        ScanSystem(result, seenExecutables);

        _cache = result
            .OrderBy(runtime => runtime.IsPortable ? 0 : 1)
            .ThenBy(runtime => runtime.Major ?? 0)
            .ThenBy(runtime => runtime.FolderPath, StringComparer.OrdinalIgnoreCase)
            .ToList();
        return _cache;
    }

    private void ScanPortable(List<JavaRuntimeInfo> result, HashSet<string> seen)
    {
        if (!Directory.Exists(_paths.JavaDir)) return;

        string[] folders;
        try
        {
            folders = Directory.GetDirectories(_paths.JavaDir);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Log($"Could not list the portable Java folder: {error.Message}", true);
            return;
        }

        foreach (var folder in folders.OrderBy(path => path, StringComparer.OrdinalIgnoreCase))
        {
            var name = Path.GetFileName(folder);
            if (name.StartsWith('.')) continue;

            var expected = ParseFolderMajor(name);
            var home = JavaStore.ResolveHome(folder);
            if (home is null)
            {
                result.Add(new JavaRuntimeInfo
                {
                    Major = expected,
                    FolderPath = folder,
                    IsPortable = true,
                    IsValid = false,
                    Error = "No bin/java executable found in this folder.",
                    PortableDir = folder
                });
                continue;
            }

            var executable = JavaStore.ExecutableIn(home);
            if (!seen.Add(executable)) continue;

            var probe = Probe(executable);
            result.Add(new JavaRuntimeInfo
            {
                Major = probe.Major ?? expected,
                FullVersion = probe.FullVersion,
                Vendor = probe.Vendor,
                Architecture = probe.Architecture,
                FolderPath = home,
                ExecutablePath = executable,
                IsPortable = true,
                IsValid = probe.Valid,
                Error = probe.Error,
                PortableDir = folder
            });
        }
    }

    private void ScanSystem(List<JavaRuntimeInfo> result, HashSet<string> seen)
    {
        // Symlinked folders on Linux and macOS point at the same runtime; keep one row per build.
        var seenBuilds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var executable in SystemCandidates())
        {
            if (!File.Exists(executable)) continue;
            if (!seen.Add(executable)) continue;

            var probe = Probe(executable);
            if (probe.Valid)
            {
                var buildKey = $"{probe.Major}|{probe.FullVersion}|{probe.Vendor}|{probe.Architecture}";
                if (!seenBuilds.Add(buildKey)) continue;
            }

            result.Add(new JavaRuntimeInfo
            {
                Major = probe.Major,
                FullVersion = probe.FullVersion,
                Vendor = probe.Vendor,
                Architecture = probe.Architecture,
                FolderPath = RuntimeHomeOf(executable),
                ExecutablePath = executable,
                IsPortable = false,
                IsValid = probe.Valid,
                Error = probe.Error
            });
        }
    }

    private IEnumerable<string> SystemCandidates()
    {
        var exe = JavaStore.ExecutableName;
        var candidates = new List<string>();

        var configured = _settings.Current.JavaPath?.Trim() ?? "";
        if (configured.Length > 0) candidates.Add(configured);

        var javaHome = Environment.GetEnvironmentVariable("JAVA_HOME");
        if (!string.IsNullOrWhiteSpace(javaHome)) candidates.Add(Path.Combine(javaHome.Trim(), "bin", exe));

        if (OperatingSystem.IsWindows())
        {
            var roots = new[]
            {
                @"C:\Program Files\Java",
                @"C:\Program Files\Eclipse Adoptium",
                @"C:\Program Files\Microsoft",
                @"C:\Program Files\Zulu",
                @"C:\Program Files\BellSoft",
                @"C:\Program Files\Amazon Corretto",
                @"C:\Program Files\IBM",
                @"C:\Program Files\Semeru",
                @"C:\Program Files\GraalVM"
            };

            foreach (var root in roots)
            {
                if (!Directory.Exists(root)) continue;
                try
                {
                    foreach (var dir in Directory.GetDirectories(root))
                    {
                        var home = JavaStore.ResolveHome(dir);
                        if (home is not null) candidates.Add(JavaStore.ExecutableIn(home));
                    }
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException)
                {
                    // A protected folder must not stop the scan.
                }
            }
        }
        else if (OperatingSystem.IsMacOS())
        {
            foreach (var root in new[] { "/Library/Java/JavaVirtualMachines", "/System/Library/Java/JavaVirtualMachines" })
            {
                if (!Directory.Exists(root)) continue;
                try
                {
                    foreach (var dir in Directory.GetDirectories(root))
                    {
                        var home = JavaStore.ResolveHome(dir);
                        if (home is not null) candidates.Add(JavaStore.ExecutableIn(home));
                    }
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException)
                {
                    // Skip folders we cannot read.
                }
            }
        }
        else
        {
            foreach (var root in new[] { "/usr/lib/jvm", "/usr/java", "/opt/java", "/opt/jdk", "/usr/lib64/jvm" })
            {
                if (!Directory.Exists(root)) continue;
                try
                {
                    foreach (var dir in Directory.GetDirectories(root))
                    {
                        var home = JavaStore.ResolveHome(dir);
                        if (home is not null) candidates.Add(JavaStore.ExecutableIn(home));
                    }
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException)
                {
                    // Skip folders we cannot read.
                }
            }
        }

        var fromPath = FindOnPath(exe);
        if (fromPath is not null) candidates.Add(fromPath);

        return candidates
            .Where(path => !string.IsNullOrWhiteSpace(path))
            .Select(path => SafeFullPath(path))
            .Where(path => path.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase);
    }

    private static string SafeFullPath(string path)
    {
        try
        {
            return Path.GetFullPath(path);
        }
        catch (Exception error) when (error is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return "";
        }
    }

    private static string? FindOnPath(string exe)
    {
        var path = Environment.GetEnvironmentVariable("PATH");
        if (string.IsNullOrEmpty(path)) return null;

        foreach (var dir in path.Split(Path.PathSeparator))
        {
            if (string.IsNullOrWhiteSpace(dir)) continue;
            try
            {
                var candidate = Path.Combine(dir.Trim().Trim('"'), exe);
                if (File.Exists(candidate)) return candidate;
            }
            catch (ArgumentException)
            {
                // Some PATH entries are not valid paths.
            }
        }

        return null;
    }

    private static int? ParseFolderMajor(string folderName)
    {
        if (int.TryParse(folderName, out var parsed)) return parsed;
        var trimmed = folderName.StartsWith("jre-", StringComparison.OrdinalIgnoreCase) ? folderName[4..] : folderName;
        return int.TryParse(trimmed, out parsed) ? parsed : null;
    }

    /// <summary>Runs java -XshowSettings:properties -version with a timeout to validate and read the runtime.</summary>
    private JavaProbe Probe(string executable)
    {
        var key = SafeFullPath(executable);
        if (key.Length > 0 && _probes.TryGetValue(key, out var cached)) return cached;

        var probe = ProbeCore(executable);
        if (key.Length > 0) _probes[key] = probe;
        return probe;
    }

    private static JavaProbe ProbeCore(string executable)
    {
        try
        {
            var info = new ProcessStartInfo(executable, "-XshowSettings:properties -version")
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };

            using var process = Process.Start(info);
            if (process is null) return JavaProbe.Invalid("java could not start.");

            var stdout = process.StandardOutput.ReadToEndAsync();
            var stderr = process.StandardError.ReadToEndAsync();

            if (!process.WaitForExit(5000))
            {
                try
                {
                    process.Kill(entireProcessTree: true);
                }
                catch (InvalidOperationException)
                {
                    // The process exited between the timeout and the kill.
                }

                return JavaProbe.Invalid("java -version timed out after 5 seconds.");
            }

            var output = stdout.GetAwaiter().GetResult() + "\n" + stderr.GetAwaiter().GetResult();
            var properties = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (Match match in Regex.Matches(output, @"^\s*([A-Za-z0-9_.]+)\s*=\s*(.*)$", RegexOptions.Multiline))
            {
                properties[match.Groups[1].Value] = match.Groups[2].Value.Trim();
            }

            var version = properties.TryGetValue("java.version", out var propertyVersion) && propertyVersion.Length > 0
                ? propertyVersion
                : Regex.Match(output, "version \"([^\"]+)\"").Groups[1].Value;

            var major = ParseMajor(version);
            var vendor = DetectVendor(output, properties);
            var architecture = DetectArchitecture(output, properties);

            if (process.ExitCode != 0)
            {
                return JavaProbe.Invalid($"java -version exited with code {process.ExitCode}.");
            }

            if (version.Length == 0 || major is null)
            {
                return JavaProbe.Invalid("java -version did not report a version.");
            }

            return new JavaProbe
            {
                Valid = true,
                Major = major,
                FullVersion = version,
                Vendor = vendor,
                Architecture = architecture
            };
        }
        catch (Exception error) when (error is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
        {
            return JavaProbe.Invalid(error.Message);
        }
    }

    private static int? ParseMajor(string version)
    {
        if (string.IsNullOrWhiteSpace(version)) return null;
        var clean = version.Trim().Trim('"');
        var parts = clean.Split('.', '_', '-', '+');
        if (parts.Length == 0 || !int.TryParse(parts[0], out var first)) return null;
        if (first == 1 && parts.Length > 1 && int.TryParse(parts[1], out var legacy)) return legacy;
        return first > 0 ? first : null;
    }

    private static string DetectVendor(string output, Dictionary<string, string> properties)
    {
        var vendor = properties.TryGetValue("java.vendor", out var direct) ? direct : "";
        var vendorVersion = properties.TryGetValue("java.vendor.version", out var version) ? version : "";
        var runtimeName = properties.TryGetValue("java.runtime.name", out var runtime) ? runtime : "";
        var vmName = properties.TryGetValue("java.vm.name", out var vm) ? vm : "";
        // Do not scan the whole output: java.specification.vendor is often "Oracle Corporation" on OpenJDK builds.
        var haystack = $"{vendor} {vendorVersion} {runtimeName} {vmName}";

        if (haystack.Contains("temurin", StringComparison.OrdinalIgnoreCase) ||
            haystack.Contains("adoptium", StringComparison.OrdinalIgnoreCase)) return "Temurin";
        if (haystack.Contains("zulu", StringComparison.OrdinalIgnoreCase) ||
            haystack.Contains("azul", StringComparison.OrdinalIgnoreCase)) return "Zulu";
        if (haystack.Contains("microsoft", StringComparison.OrdinalIgnoreCase)) return "Microsoft";
        if (haystack.Contains("corretto", StringComparison.OrdinalIgnoreCase) ||
            haystack.Contains("amazon", StringComparison.OrdinalIgnoreCase)) return "Corretto";
        if (haystack.Contains("liberica", StringComparison.OrdinalIgnoreCase) ||
            haystack.Contains("bellsoft", StringComparison.OrdinalIgnoreCase)) return "BellSoft";
        if (haystack.Contains("semeru", StringComparison.OrdinalIgnoreCase) ||
            haystack.Contains("ibm", StringComparison.OrdinalIgnoreCase)) return "Semeru";
        if (haystack.Contains("graal", StringComparison.OrdinalIgnoreCase)) return "GraalVM";
        if (haystack.Contains("oracle", StringComparison.OrdinalIgnoreCase)) return "Oracle";
        if (haystack.Contains("openjdk", StringComparison.OrdinalIgnoreCase)) return "OpenJDK";

        return vendor.Length > 0 ? vendor : "Unknown";
    }

    private static string DetectArchitecture(string output, Dictionary<string, string> properties)
    {
        var arch = properties.TryGetValue("os.arch", out var value) ? value.Trim().ToLowerInvariant() : "";
        if (arch.Length == 0)
        {
            if (output.Contains("64-Bit", StringComparison.OrdinalIgnoreCase)) arch = "64";
            else if (output.Contains("32-Bit", StringComparison.OrdinalIgnoreCase)) arch = "32";
        }

        return arch switch
        {
            "amd64" or "x86_64" or "x64" => "x64",
            "aarch64" or "arm64" => "arm64",
            "x86" or "i386" or "i686" or "32" => "x86",
            "64" => "x64",
            _ => arch.Length > 0 ? arch : "Unknown"
        };
    }

    private static string RuntimeHomeOf(string executable)
    {
        try
        {
            var bin = Path.GetDirectoryName(executable) ?? "";
            var home = Path.GetDirectoryName(bin) ?? bin;
            return home;
        }
        catch (ArgumentException)
        {
            return "";
        }
    }

    public async Task<int?> RequiredMajorAsync(Instance instance, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(instance.McVersion)) return null;

        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(10));
            var json = await _mojang.GetVersionJsonAsync(instance.McVersion, timeout.Token).ConfigureAwait(false);
            if (json.JavaVersion?.MajorVersion is > 0 and var major) return major;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            Log($"Could not read the version JSON of Minecraft {instance.McVersion} in time; using the version number fallback.", true);
        }
        catch (Exception error) when (!ct.IsCancellationRequested)
        {
            Log($"Could not read the version JSON of Minecraft {instance.McVersion}: {error.Message}", true);
        }

        return LauncherService.RequiredJava(instance.McVersion, null);
    }

    public async Task<JavaResolution> ResolveRuntimeForInstanceAsync(Instance instance, CancellationToken ct = default)
    {
        var required = await RequiredMajorAsync(instance, ct).ConfigureAwait(false);
        var all = await Task.Run(() => ScanInstalledRuntimes(), ct).ConfigureAwait(false);

        // 1. A Java picked by hand on the instance always wins.
        if (!string.IsNullOrWhiteSpace(instance.JavaPath))
        {
            var overridePath = instance.JavaPath.Trim();
            if (File.Exists(overridePath))
            {
                var probe = Probe(overridePath);
                return new JavaResolution
                {
                    Path = overridePath,
                    Major = probe.Major,
                    Required = required,
                    Origin = "instance override",
                    Reason = Describe(instance, required, overridePath, probe.Major, "instance override")
                };
            }

            Log($"Java override for {instance.Name} not found: {overridePath}; ignored.", true);
        }

        // 2. The portable runtime for the required release.
        if (required is { } requiredMajor)
        {
            var portable = all.FirstOrDefault(runtime =>
                runtime.IsPortable && runtime.IsValid && runtime.Major == requiredMajor);
            if (portable is not null)
            {
                return new JavaResolution
                {
                    Path = portable.ExecutablePath,
                    Major = portable.Major,
                    Required = required,
                    Origin = "Portable Neptune",
                    Portability = "portable",
                    Reason = Describe(instance, required, $"{Path.Combine("java", requiredMajor.ToString())} ({portable.ExecutablePath})", portable.Major, "Portable Neptune")
                };
            }

            var broken = all.FirstOrDefault(runtime =>
                runtime.IsPortable && !runtime.IsValid && runtime.Major == requiredMajor);
            if (broken is not null)
            {
                Log($"Portable Java {requiredMajor} is corrupt ({broken.Error}); looking for a system Java.", true);
            }
        }

        // 3. A compatible Java already installed on the machine, preferring the Settings path.
        var system = all.Where(runtime => !runtime.IsPortable && runtime.IsValid).ToList();
        var configured = _settings.Current.JavaPath?.Trim() ?? "";
        if (configured.Length > 0)
        {
            var index = system.FindIndex(runtime => PathsEqual(runtime.ExecutablePath, configured));
            if (index > 0)
            {
                var preferred = system[index];
                system.RemoveAt(index);
                system.Insert(0, preferred);
            }
        }

        if (system.Count > 0)
        {
            if (required is { } need)
            {
                var exact = system.FirstOrDefault(runtime => runtime.Major == need);
                if (exact is not null)
                {
                    return new JavaResolution
                    {
                        Path = exact.ExecutablePath,
                        Major = exact.Major,
                        Required = required,
                        Origin = "System",
                        Reason = Describe(instance, required, exact.ExecutablePath, exact.Major, "System")
                    };
                }

                var picked = SettingsStore.Pick(
                    system.Select(runtime => new JavaRuntime { Path = runtime.ExecutablePath, Major = runtime.Major }).ToList(),
                    need);
                var chosen = system.First(runtime => PathsEqual(runtime.ExecutablePath, picked.Path));
                return new JavaResolution
                {
                    Path = chosen.ExecutablePath,
                    Major = chosen.Major,
                    Required = required,
                    Origin = "System",
                    Reason = $"MC {instance.McVersion} requires Java {need}, no exact match → using {chosen.ExecutablePath} (Java {chosen.Major?.ToString() ?? "?"}, System)"
                };
            }

            var newest = system.OrderByDescending(runtime => runtime.Major ?? 0).First();
            return new JavaResolution
            {
                Path = newest.ExecutablePath,
                Major = newest.Major,
                Required = required,
                Origin = "System",
                Reason = Describe(instance, required, newest.ExecutablePath, newest.Major, "System")
            };
        }

        // 4. A path set in Settings even when the probe failed, then PATH as a last resort.
        if (configured.Length > 0 && File.Exists(configured))
        {
            var probe = Probe(configured);
            return new JavaResolution
            {
                Path = configured,
                Major = probe.Major,
                Required = required,
                Origin = "Settings path",
                Reason = Describe(instance, required, configured, probe.Major, "Settings path")
            };
        }

        var fallback = OperatingSystem.IsWindows() ? "java.exe" : "java";
        return new JavaResolution
        {
            Path = fallback,
            Major = null,
            Required = required,
            Origin = "PATH",
            Reason = Describe(instance, required, fallback, null, "PATH")
        };
    }

    private static string Describe(Instance instance, int? required, string path, int? major, string origin)
    {
        var mc = string.IsNullOrEmpty(instance.McVersion) ? instance.Name : instance.McVersion;
        var originText = origin == "System" ? Loc.T("Model_System") : origin;
        return required is { } need
            ? $"MC {mc} requires Java {need} → {path} ({originText}, detected Java {major?.ToString() ?? "?"})"
            : $"Minecraft {mc} Java requirement unknown → {path} ({originText}, detected Java {major?.ToString() ?? "?"})";
    }

    private static bool PathsEqual(string left, string right) =>
        string.Equals(SafeFullPath(left), SafeFullPath(right), StringComparison.OrdinalIgnoreCase);

    public async Task<string> DownloadRuntimeAsync(int majorVersion, IProgress<JavaDownloadProgress>? progress = null, CancellationToken ct = default)
    {
        if (majorVersion < 6 || majorVersion > 99)
        {
            throw new InvalidOperationException($"Java {majorVersion} is not a supported major version.");
        }

        Directory.CreateDirectory(_paths.JavaDir);
        var installed = JavaStore.PortablePath(_paths, majorVersion);
        if (installed is not null && Probe(installed).Valid)
        {
            progress?.Report(new JavaDownloadProgress("ready", $"Java {majorVersion} is already installed", 0, 0));
            return installed;
        }

        var os = OperatingSystem.IsWindows() ? "windows" : OperatingSystem.IsMacOS() ? "mac" : "linux";
        var arch = RuntimeInformation.ProcessArchitecture switch
        {
            Architecture.Arm64 => "aarch64",
            Architecture.X86 => "x86",
            _ => "x64"
        };

        progress?.Report(new JavaDownloadProgress("resolve", $"Resolving Java {majorVersion}...", 0, 0));
        var package = await ResolveAdoptiumPackageAsync(majorVersion, os, arch, ct).ConfigureAwait(false);

        var windows = OperatingSystem.IsWindows();
        var archiveName = string.IsNullOrEmpty(package.Name)
            ? $"temurin-jre{majorVersion}-{os}-{arch}.{(windows ? "zip" : "tar.gz")}"
            : Path.GetFileName(package.Name);
        var archive = Path.Combine(_paths.Cache, archiveName);
        Directory.CreateDirectory(_paths.Cache);

        Log($"Downloading Temurin JRE {majorVersion} ({os}/{arch}) from {package.Link}");

        var downloaded = false;
        for (var attempt = 0; attempt < 2; attempt++)
        {
            if (!File.Exists(archive) || (package.Size > 0 && new FileInfo(archive).Length != package.Size))
            {
                if (File.Exists(archive)) File.Delete(archive);
                await Downloader.DownloadAsync(
                    package.Link,
                    archive,
                    package.Size,
                    ct,
                    (done, total) => progress?.Report(new JavaDownloadProgress(
                        "download",
                        $"Downloading Java {majorVersion}... {FormatBytes(done)} / {FormatBytes(total)}",
                        done,
                        total))).ConfigureAwait(false);
                downloaded = true;
            }

            if (string.IsNullOrEmpty(package.Checksum))
            {
                Log($"Adoptium published no checksum for Java {majorVersion}; checksum verification is skipped.", true);
                break;
            }

            progress?.Report(new JavaDownloadProgress("verify", $"Verifying Java {majorVersion} checksum...", 0, 0));
            var actual = await Sha256Async(archive, ct).ConfigureAwait(false);
            if (string.Equals(actual, package.Checksum, StringComparison.OrdinalIgnoreCase))
            {
                if (!downloaded)
                {
                    progress?.Report(new JavaDownloadProgress("download", $"Using cached Java {majorVersion} archive", package.Size, package.Size));
                }

                break;
            }

            Log($"Checksum mismatch for {Path.GetFileName(archive)}: expected {package.Checksum}, got {actual}.", true);
            try
            {
                File.Delete(archive);
                if (File.Exists(archive + ".part")) File.Delete(archive + ".part");
            }
            catch (IOException)
            {
                // The next attempt reports the real error.
            }

            if (attempt == 1)
            {
                throw new InvalidOperationException($"The Java {majorVersion} download failed its SHA-256 checksum check.");
            }
        }

        progress?.Report(new JavaDownloadProgress("extract", $"Extracting Java {majorVersion}...", 0, 0));
        var temp = Path.Combine(_paths.JavaDir, $".tmp-{majorVersion}-{Guid.NewGuid():N}");
        Directory.CreateDirectory(temp);
        var target = JavaStore.RuntimeDir(_paths, majorVersion);
        try
        {
            if (windows)
            {
                ZipFile.ExtractToDirectory(archive, temp, overwriteFiles: true);
            }
            else
            {
                await using var file = File.OpenRead(archive);
                await using var gzip = new GZipStream(file, CompressionMode.Decompress);
                await TarFile.ExtractToDirectoryAsync(gzip, temp, overwriteFiles: true, ct).ConfigureAwait(false);
            }

            var home = JavaStore.ResolveHome(temp)
                       ?? throw new InvalidOperationException($"The Java {majorVersion} archive has no bin/java folder.");

            if (Directory.Exists(target)) Directory.Delete(target, recursive: true);
            Directory.Move(home, target);
            MakeExecutable(target);
        }
        finally
        {
            try
            {
                if (Directory.Exists(temp)) Directory.Delete(temp, recursive: true);
            }
            catch (IOException)
            {
                // Leftover temp folder is harmless.
            }
        }

        progress?.Report(new JavaDownloadProgress("validate", $"Checking Java {majorVersion}...", 0, 0));
        var executable = JavaStore.ExecutableIn(target);
        var probe = ProbeCore(executable);
        if (!probe.Valid || probe.Major != majorVersion)
        {
            try
            {
                if (Directory.Exists(target)) Directory.Delete(target, recursive: true);
            }
            catch (IOException)
            {
                // Report the validation error below.
            }

            _probes.Clear();
            _cache = null;
            throw new InvalidOperationException(
                probe.Valid
                    ? $"The downloaded Java reported version {probe.Major}, not {majorVersion}."
                    : $"The downloaded Java {majorVersion} is not usable: {probe.Error}");
        }

        _probes.Clear();
        _cache = null;
        progress?.Report(new JavaDownloadProgress("ready", $"Java {majorVersion} installed", 1, 1));
        Log($"Portable Java {majorVersion} installed in {target} ({probe.FullVersion}, {probe.Vendor}, {probe.Architecture}).");
        return executable;
    }

    private static void MakeExecutable(string home)
    {
        if (OperatingSystem.IsWindows()) return;
        var exe = JavaStore.ExecutableIn(home);
        if (!File.Exists(exe)) return;
        try
        {
            File.SetUnixFileMode(exe,
                UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute |
                UnixFileMode.GroupRead | UnixFileMode.GroupExecute |
                UnixFileMode.OtherRead | UnixFileMode.OtherExecute);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // The probe below reports a non executable runtime.
        }
    }

    private static async Task<string> Sha256Async(string file, CancellationToken ct)
    {
        await using var stream = File.OpenRead(file);
        var hash = await SHA256.HashDataAsync(stream, ct).ConfigureAwait(false);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    private static string FormatBytes(long bytes)
    {
        if (bytes <= 0) return "0 MB";
        if (bytes < 1024 * 1024) return $"{bytes / 1024.0:0} KB";
        return $"{bytes / (1024.0 * 1024.0):0.0} MB";
    }

    private sealed class AdoptiumPackage
    {
        public string Link { get; init; } = "";
        public string Checksum { get; init; } = "";
        public long Size { get; init; }
        public string Name { get; init; } = "";
    }

    private static async Task<AdoptiumPackage> ResolveAdoptiumPackageAsync(int major, string os, string arch, CancellationToken ct)
    {
        var fallbackLink = $"https://api.adoptium.net/v3/binary/latest/{major}/ga/{os}/{arch}/jre/hotspot/normal/eclipse?project=jdk";
        var api = $"https://api.adoptium.net/v3/assets/latest/{major}/hotspot?architecture={arch}&image_type=jre&os={os}&vendor=eclipse";

        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(30));
            var json = await Downloader.GetStringAsync(api, timeout.Token).ConfigureAwait(false);
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            if (root.ValueKind == JsonValueKind.Array && root.GetArrayLength() > 0)
            {
                var package = root[0].GetProperty("binary").GetProperty("package");
                var link = package.TryGetProperty("link", out var linkElement) ? linkElement.GetString() ?? "" : "";
                if (link.Length > 0)
                {
                    return new AdoptiumPackage
                    {
                        Link = link,
                        Checksum = package.TryGetProperty("checksum", out var checksum) ? checksum.GetString() ?? "" : "",
                        Size = package.TryGetProperty("size", out var size) && size.TryGetInt64(out var length) ? length : 0,
                        Name = package.TryGetProperty("name", out var name) ? name.GetString() ?? "" : ""
                    };
                }
            }
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            // The metadata call is optional; the binary endpoint still works.
        }
        catch (Exception error) when (!ct.IsCancellationRequested)
        {
            // Fall back to the direct binary endpoint; no checksum is available there.
            _ = error;
        }

        return new AdoptiumPackage { Link = fallbackLink };
    }

    public Task DeleteRuntimeAsync(JavaRuntimeInfo runtime)
    {
        if (!runtime.IsPortable || string.IsNullOrEmpty(runtime.PortableDir))
        {
            throw new InvalidOperationException("Only portable runtimes can be deleted.");
        }

        var root = Path.GetFullPath(_paths.JavaDir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                   + Path.DirectorySeparatorChar;
        var folder = SafeFullPath(runtime.PortableDir);
        if (!folder.StartsWith(root, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Refusing to delete a folder outside the Java folder.");
        }

        if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        _probes.Clear();
        _cache = null;
        Log($"Removed portable Java {runtime.Major?.ToString() ?? "?"} from {folder}.");
        return Task.CompletedTask;
    }

    private sealed class JavaProbe
    {
        public bool Valid { get; init; }
        public int? Major { get; init; }
        public string FullVersion { get; init; } = "";
        public string Vendor { get; init; } = "";
        public string Architecture { get; init; } = "";
        public string Error { get; init; } = "";

        public static JavaProbe Invalid(string error) => new() { Valid = false, Error = error };
    }
}
