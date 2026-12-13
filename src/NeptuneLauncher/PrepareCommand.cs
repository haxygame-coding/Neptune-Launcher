namespace Neptune;

/// <summary>Downloads and prepares one version without the interface: useful to check a launch problem.</summary>
public static class PrepareCommand
{
    public static async Task<int> RunAsync(string version)
    {
        var paths = new Paths();
        paths.Ensure();

        Console.WriteLine($"Preparing {version} in {paths.Root}");

        try
        {
            var prepared = await new MojangClient(paths).PrepareAsync(version, (label, done, total) =>
            {
                if (done % 200 == 0 || done == total) Console.WriteLine($"  {label} {done}/{total}");
            });

            Console.WriteLine($"OK {version}: {prepared.Classpath.Count} classpath entries");
            Console.WriteLine($"Natives: {prepared.NativesDirectory}");
            Console.WriteLine($"Assets: {prepared.AssetIndexId}");
            return 0;
        }
        catch (Exception error)
        {
            Console.WriteLine($"FAILED {version}: {error}");
            return 1;
        }
    }
}
