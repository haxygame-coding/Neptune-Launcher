using System.Reflection;
using Avalonia.Controls;
using Avalonia.Interactivity;

namespace Neptune.Views;

public partial class SettingsView : UserControl, IView
{
    private readonly MainWindow _shell;

    public SettingsView(MainWindow shell)
    {
        InitializeComponent();
        _shell = shell;
    }

    public void Activate()
    {
        var settings = _shell.State.Settings.Current;
        JavaBox.Text = settings.JavaPath;
        MemoryBox.Text = settings.MemoryMb.ToString();
        CurseForgeBox.Text = settings.CurseForgeApiKey;
        ClientIdBox.Text = settings.MicrosoftClientId;
        CloseOnLaunchBox.IsChecked = settings.CloseOnLaunch;
        JavaHint.Text = $"Detected: {_shell.State.Settings.DetectJava()}";

        var version = typeof(SettingsView).Assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "unknown";
        VersionText.Text = $"Neptune Launcher {version.Split('+')[0]}";
    }

    private void OnDetectClick(object? sender, RoutedEventArgs e)
    {
        try
        {
            var java = _shell.State.Settings.DetectJava();
            JavaBox.Text = java;
            var major = SettingsStore.MajorVersion(java);
            JavaHint.Text = major is null ? $"Detected: {java}" : $"Detected: {java} (Java {major})";
        }
        catch (Exception error)
        {
            _shell.Report(error);
        }
    }

    private void OnSaveClick(object? sender, RoutedEventArgs e)
    {
        var memory = int.TryParse(MemoryBox.Text, out var parsed) ? Math.Max(512, parsed) : 4096;

        try
        {
            _shell.State.Settings.Update(settings =>
            {
                settings.JavaPath = JavaBox.Text?.Trim() ?? "";
                settings.MemoryMb = memory;
                settings.CurseForgeApiKey = CurseForgeBox.Text?.Trim() ?? "";
                settings.MicrosoftClientId = ClientIdBox.Text?.Trim() ?? "";
                settings.CloseOnLaunch = CloseOnLaunchBox.IsChecked == true;
            });

            MemoryBox.Text = memory.ToString();
            _shell.SetStatus("Settings saved");
        }
        catch (Exception error)
        {
            _shell.Report(error);
        }
    }

    private void OnOpenDataClick(object? sender, RoutedEventArgs e)
    {
        MainWindow.OpenFolder(_shell.State.Paths.Root);
    }
}
