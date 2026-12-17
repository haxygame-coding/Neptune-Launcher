using System.Globalization;

namespace Neptune;

/// <summary>Layout helpers for the portable Java runtimes kept in the launcher data folder.</summary>
public static class JavaStore
{
    public static readonly int[] SupportedMajors = { 8, 17, 21 };

    public static string ExecutableName => OperatingSystem.IsWindows() ? "java.exe" : "java";

    /// <summary>One folder per major release: java/8, java/17, java/21, ...</summary>
    public static string RuntimeDir(Paths paths, int major) =>
        Path.Combine(paths.JavaDir, major.ToString(CultureInfo.InvariantCulture));

    /// <summary>The portable executable for this release, or null when it is not installed.</summary>
    public static string? PortablePath(Paths paths, int major)
    {
        var home = ResolveHome(RuntimeDir(paths, major));
        return home is null ? null : ExecutableIn(home);
    }

    public static string ExecutableIn(string home) => Path.Combine(home, "bin", ExecutableName);

    /// <summary>
    /// Finds the runtime home inside a folder: bin/java(.exe) or Contents/Home/bin/java(.exe), at most three levels deep.
    /// </summary>
    public static string? ResolveHome(string dir, int depth = 0)
    {
        if (!Directory.Exists(dir) || depth > 3) return null;

        if (File.Exists(ExecutableIn(dir))) return dir;

        var macHome = Path.Combine(dir, "Contents", "Home");
        if (File.Exists(ExecutableIn(macHome))) return macHome;

        try
        {
            foreach (var sub in Directory.GetDirectories(dir))
            {
                if (Path.GetFileName(sub).StartsWith('.')) continue;
                var found = ResolveHome(sub, depth + 1);
                if (found is not null) return found;
            }
        }
        catch (IOException)
        {
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }

        return null;
    }
}
