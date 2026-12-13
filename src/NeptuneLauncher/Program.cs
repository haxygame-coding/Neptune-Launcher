using Avalonia;

namespace Neptune;

internal static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        if (args.Contains("--smoke"))
        {
            Environment.Exit(SmokeTest.RunAsync().GetAwaiter().GetResult());
            return;
        }

        var prepareIndex = Array.IndexOf(args, "--prepare");
        if (prepareIndex >= 0 && prepareIndex + 1 < args.Length)
        {
            Environment.Exit(PrepareCommand.RunAsync(args[prepareIndex + 1]).GetAwaiter().GetResult());
            return;
        }

        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .LogToTrace();
}
