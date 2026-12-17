using System.Formats.Tar;
using System.IO.Compression;
using System.Runtime.InteropServices;

namespace Neptune;

/// <summary>Portable Java runtimes kept in the launcher data folder, one per required release.</summary>
public static class JavaStore
{
    public static readonly int[] SupportedMajors = { 8, 17, 21 };

    private static string ExecutableName => OperatingSystem.IsWindows() ? "java.exe" : "java";

    public static string RuntimeDir(Paths paths, int major) => Path.Combine(paths.JavaDir, $"jre-{major}");

    /// <summary>The portable executable for this release, or null when it is not installed.</summary>
    public static string? PortablePath(Paths paths, int major)
    {
        var exe = Path.Combine(RuntimeDir(paths, major), "bin", ExecutableName);
        return File.Exists(exe) ? exe : null;
    }

    public static bool IsInstalled(Paths paths, int major) => PortablePath(paths, major) is not null;

    /// <summary>Downloads the Eclipse Temurin JRE for one release into the data folder and returns its executable.</summary>
    public static async Task<string> EnsureAsync(Paths paths, int major, Action<string>? progress = null, CancellationToken ct = default)
    {
        if (PortablePath(paths, major) is { } installed) return installed;

        Directory.CreateDirectory(paths.JavaDir);
        var os = OperatingSystem.IsWindows() ? "windows" : OperatingSystem.IsMacOS() ? "mac" : "linux";
        var arch = RuntimeInformation.ProcessArchitecture switch
        {
            Architecture.Arm64 => "aarch64",
            Architecture.X86 => "x86",
            _ => "x64"
        };

        var windows = OperatingSystem.IsWindows();
        var archive = Path.Combine(paths.Cache, $"temurin-jre{major}-{os}-{arch}.{(windows ? "zip" : "tar.gz")}");
        var url = $"https://api.adoptium.net/v3/binary/latest/{major}/ga/{os}/{arch}/jre/hotspot/normal/eclipse?project=jdk";

        CleanStaleParts(paths.Cache, Path.GetFileName(archive));
        if (!File.Exists(archive))
        {
            progress?.Invoke($"Downloading Java {major}");
            await Downloader.DownloadAsync(url, archive, 0, ct);
        }

        progress?.Invoke($"Extracting Java {major}");
        var temp = Path.Combine(paths.JavaDir, $".tmp-{major}-{Guid.NewGuid():N}");
        Directory.CreateDirectory(temp);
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
                TarFile.ExtractToDirectory(gzip, temp, overwriteFiles: true);
            }

            var root = FindRuntimeRoot(temp) ?? throw new InvalidOperationException($"The Java {major} archive has no bin folder.");
            var target = RuntimeDir(paths, major);
            if (Directory.Exists(target)) Directory.Delete(target, recursive: true);
            Directory.Move(root, target);

            if (!OperatingSystem.IsWindows())
            {
                var exe = Path.Combine(target, "bin", "java");
                if (File.Exists(exe))
                {
                    File.SetUnixFileMode(exe,
                        UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute |
                        UnixFileMode.GroupRead | UnixFileMode.GroupExecute |
                        UnixFileMode.OtherRead | UnixFileMode.OtherExecute);
                }
            }
        }
        finally
        {
            if (Directory.Exists(temp)) Directory.Delete(temp, recursive: true);
        }

        return PortablePath(paths, major) ?? throw new InvalidOperationException($"Java {major} was downloaded but bin/java is missing.");
    }

    /// <summary>Removes the per-attempt partial files left by older launcher versions.</summary>
    private static void CleanStaleParts(string cacheDir, string archiveName)
    {
        try
        {
            foreach (var stale in Directory.GetFiles(cacheDir, archiveName + ".*.part"))
            {
                File.Delete(stale);
            }
        }
        catch (IOException)
        {
            // Old partial files are optional cleanup.
        }
    }

    private static string? FindRuntimeRoot(string dir)
    {
        if (File.Exists(Path.Combine(dir, "bin", ExecutableName))) return dir;

        foreach (var sub in Directory.GetDirectories(dir))
        {
            var found = FindRuntimeRoot(sub);
            if (found is not null) return found;
        }

        return null;
    }
}
