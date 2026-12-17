using System.Diagnostics;

namespace Neptune;

/// <summary>A Java runtime found on the machine.</summary>
public sealed class JavaRuntime
{
    public string Path { get; init; } = "";
    public int? Major { get; init; }
}

public sealed class SettingsStore
{
    private readonly Paths _paths;
    private List<JavaRuntime>? _runtimes;

    public SettingsStore(Paths paths) => _paths = paths;

    public Settings Current { get; private set; } = new();

    public void Load() => Current = Json.Load(_paths.SettingsFile, new Settings());

    public Settings Update(Action<Settings> change)
    {
        change(Current);
        Json.Save(_paths.SettingsFile, Current);
        return Current;
    }

    /// <summary>Returns a Java that can run the game, preferring the release the version targets.</summary>
    public string DetectJava(int? requiredMajor = null)
    {
        if (!string.IsNullOrWhiteSpace(Current.JavaPath) && File.Exists(Current.JavaPath)) return Current.JavaPath;

        _runtimes ??= ScanJavaRuntimes();
        if (_runtimes.Count == 0) return OperatingSystem.IsWindows() ? "java.exe" : "java";

        return Pick(_runtimes, requiredMajor).Path;
    }

    /// <summary>The exact release wins. Otherwise the oldest release above the minimum, which still runs the game.</summary>
    public static JavaRuntime Pick(IReadOnlyList<JavaRuntime> runtimes, int? requiredMajor)
    {
        var ordered = runtimes.OrderBy(runtime => runtime.Major ?? 0).ToList();
        if (requiredMajor is null) return ordered[^1];

        var exact = ordered.FirstOrDefault(runtime => runtime.Major == requiredMajor);
        if (exact is not null) return exact;

        var above = ordered.FirstOrDefault(runtime => (runtime.Major ?? 0) > requiredMajor);
        return above ?? ordered[^1];
    }

    private List<JavaRuntime> ScanJavaRuntimes()
    {
        var candidates = new List<string>();
        var exe = OperatingSystem.IsWindows() ? "java.exe" : "java";

        var javaHome = Environment.GetEnvironmentVariable("JAVA_HOME");
        if (!string.IsNullOrWhiteSpace(javaHome)) candidates.Add(Path.Combine(javaHome, "bin", exe));

        if (OperatingSystem.IsWindows())
        {
            var roots = new[]
            {
                @"C:\Program Files\Java",
                @"C:\Program Files\Eclipse Adoptium",
                @"C:\Program Files\Microsoft",
                @"C:\Program Files\Zulu",
                @"C:\Program Files\BellSoft",
                @"C:\Program Files\Amazon Corretto"
            };

            foreach (var root in roots)
            {
                if (!Directory.Exists(root)) continue;
                foreach (var dir in Directory.GetDirectories(root))
                {
                    var candidate = Path.Combine(dir, "bin", exe);
                    if (File.Exists(candidate)) candidates.Add(candidate);
                }
            }
        }
        else
        {
            foreach (var root in new[] { "/usr/lib/jvm", "/usr/java", "/opt/java" })
            {
                if (!Directory.Exists(root)) continue;
                foreach (var dir in Directory.GetDirectories(root))
                {
                    var candidate = Path.Combine(dir, "bin", exe);
                    if (File.Exists(candidate)) candidates.Add(candidate);
                }
            }
        }

        var fromPath = FindOnPath(exe);
        if (fromPath is not null) candidates.Add(fromPath);

        return candidates
            .Where(File.Exists)
            .Distinct()
            .Take(12)
            .Select(path => new JavaRuntime { Path = path, Major = MajorVersion(path) })
            .ToList();
    }

    public static int? MajorVersion(string javaPath)
    {
        try
        {
            var info = new ProcessStartInfo(javaPath, "-version")
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };

            using var process = Process.Start(info);
            if (process is null) return null;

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

                return null;
            }

            var output = stderr.GetAwaiter().GetResult() + stdout.GetAwaiter().GetResult();

            var match = System.Text.RegularExpressions.Regex.Match(output, "version \"(\\d+)(?:\\.(\\d+))?");
            if (!match.Success) return null;

            var first = int.Parse(match.Groups[1].Value);
            if (first == 1 && match.Groups[2].Success) return int.Parse(match.Groups[2].Value);
            return first;
        }
        catch (Exception)
        {
            return null;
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
                var candidate = Path.Combine(dir.Trim(), exe);
                if (File.Exists(candidate)) return candidate;
            }
            catch (ArgumentException)
            {
                // Some PATH entries are not valid paths; skip them.
            }
        }

        return null;
    }
}
