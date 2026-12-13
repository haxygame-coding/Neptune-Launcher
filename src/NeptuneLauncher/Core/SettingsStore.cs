using System.Diagnostics;

namespace Neptune;

public sealed class SettingsStore
{
    private readonly Paths _paths;
    private string? _cachedJava;

    public SettingsStore(Paths paths) => _paths = paths;

    public Settings Current { get; private set; } = new();

    public void Load() => Current = Json.Load(_paths.SettingsFile, new Settings());

    public Settings Update(Action<Settings> change)
    {
        change(Current);
        Json.Save(_paths.SettingsFile, Current);
        return Current;
    }

    public string DetectJava()
    {
        if (!string.IsNullOrWhiteSpace(Current.JavaPath) && File.Exists(Current.JavaPath)) return Current.JavaPath;
        if (_cachedJava is { Length: > 0 } cached && File.Exists(cached)) return cached;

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

        candidates = candidates.Where(File.Exists).Distinct().Take(12).ToList();
        if (candidates.Count == 0) return exe;

        // The newest Java on the machine runs the most game versions.
        return candidates
            .Select(path => (path, major: MajorVersion(path) ?? -1))
            .OrderByDescending(item => item.major)
            .First().path
            .Also(value => _cachedJava = value);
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

            var output = process.StandardError.ReadToEnd() + process.StandardOutput.ReadToEnd();
            process.WaitForExit(5000);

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

internal static class ExtensionHelpers
{
    public static T Also<T>(this T value, Action<T> action)
    {
        action(value);
        return value;
    }
}
