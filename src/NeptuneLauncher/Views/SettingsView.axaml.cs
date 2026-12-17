using System.Reflection;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;

namespace Neptune.Views;

public partial class SettingsView : UserControl, IView
{
    private readonly MainWindow _shell;
    private readonly AccountsView _accounts;
    private bool _installing;

    public SettingsView(MainWindow shell)
    {
        InitializeComponent();
        _shell = shell;
        _accounts = new AccountsView(shell);
        AccountsHost.Content = _accounts;
    }

    public void Activate()
    {
        _accounts.Activate();

        var settings = _shell.State.Settings.Current;
        JavaBox.Text = settings.JavaPath;
        MemoryBox.Text = settings.MemoryMb.ToString();
        CurseForgeBox.Text = settings.CurseForgeApiKey;
        ClientIdBox.Text = settings.MicrosoftClientId;
        CloseOnLaunchBox.IsChecked = settings.CloseOnLaunch;
        JavaHint.Text = $"Detected: {_shell.State.Settings.DetectJava()}";
        UpdatePortableStatus();

        var version = typeof(SettingsView).Assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "unknown";
        VersionText.Text = $"Neptune Launcher {version.Split('+')[0]}";
    }

    private void UpdatePortableStatus()
    {
        UpdatePortable(8, Portable8Text, Portable8Button);
        UpdatePortable(17, Portable17Text, Portable17Button);
        UpdatePortable(21, Portable21Text, Portable21Button);
    }

    private void UpdatePortable(int major, TextBlock text, Button button)
    {
        var path = JavaStore.PortablePath(_shell.State.Paths, major);
        text.Text = path ?? "Not installed";
        button.IsEnabled = !_installing;
    }

    private async void OnInstallJava8Click(object? sender, RoutedEventArgs e) => await InstallJavaAsync(8);

    private async void OnInstallJava17Click(object? sender, RoutedEventArgs e) => await InstallJavaAsync(17);

    private async void OnInstallJava21Click(object? sender, RoutedEventArgs e) => await InstallJavaAsync(21);

    private async Task InstallJavaAsync(int major)
    {
        if (_installing) return;

        _installing = true;
        UpdatePortableStatus();
        PortableHint.Text = $"Downloading Java {major}...";
        _shell.SetStatus($"Downloading Java {major}...");

        try
        {
            var path = await JavaStore.EnsureAsync(_shell.State.Paths, major,
                message => Dispatcher.UIThread.Post(() =>
                {
                    PortableHint.Text = message + "...";
                    _shell.SetStatus(message);
                }));
            PortableHint.Text = $"Java {major} installed: {path}";
            _shell.SetStatus($"Portable Java {major} installed");
        }
        catch (Exception error)
        {
            _shell.Report(error);
            PortableHint.Text = $"Java {major} could not be installed: {error.Message}";
        }
        finally
        {
            _installing = false;
            UpdatePortableStatus();
        }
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
