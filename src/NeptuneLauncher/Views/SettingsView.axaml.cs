using System.Collections.ObjectModel;
using System.Reflection;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;

namespace Neptune.Views;

public partial class SettingsView : UserControl, IView
{
    private readonly MainWindow _shell;
    private readonly AccountsView _accounts;
    private readonly ObservableCollection<JavaRuntimeInfo> _runtimes = new();
    private bool _javaBusy;

    public SettingsView(MainWindow shell)
    {
        InitializeComponent();
        _shell = shell;
        _accounts = new AccountsView(shell);
        AccountsHost.Content = _accounts;
        RuntimeList.ItemsSource = _runtimes;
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
        _ = RefreshRuntimesAsync(force: false);

        var version = typeof(SettingsView).Assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "unknown";
        VersionText.Text = $"Neptune Launcher {version.Split('+')[0]}";
    }

    private async Task RefreshRuntimesAsync(bool force)
    {
        try
        {
            var list = await Task.Run(() => _shell.State.Java.ScanInstalledRuntimes(force));
            _runtimes.Clear();
            foreach (var runtime in list) _runtimes.Add(runtime);

            NoRuntimeBox.IsVisible = _runtimes.Count == 0;
            JavaListHint.Text = $"{_runtimes.Count} runtime(s) found. Portable folder: {_shell.State.Paths.JavaDir}";
            BuildMissingButtons(list);
        }
        catch (Exception error)
        {
            _shell.Report(error);
        }
    }

    private void BuildMissingButtons(IReadOnlyList<JavaRuntimeInfo> runtimes)
    {
        MissingPanel.Children.Clear();

        var majors = new SortedSet<int>(JavaStore.SupportedMajors);
        foreach (var instance in _shell.State.InstanceList)
        {
            var required = LauncherService.RequiredJava(instance.McVersion, null);
            if (required is { } need) majors.Add(need);
        }

        foreach (var major in majors)
        {
            var portable = runtimes.FirstOrDefault(runtime => runtime.IsPortable && runtime.Major == major);
            if (portable is { IsValid: true }) continue;

            var folderExists = Directory.Exists(JavaStore.RuntimeDir(_shell.State.Paths, major));
            var button = new Button
            {
                Content = folderExists ? $"Repair Java {major}" : $"Download Java {major}",
                Tag = major
            };
            button.Classes.Add("secondary");
            button.Margin = new Avalonia.Thickness(0, 0, 8, 8);
            button.IsEnabled = !_javaBusy;
            button.Click += OnDownloadRuntimeClick;
            MissingPanel.Children.Add(button);
        }

        if (MissingPanel.Children.Count == 0)
        {
            MissingPanel.Children.Add(new TextBlock
            {
                Text = "All portable runtimes are installed.",
                Classes = { "label" }
            });
        }
    }

    private async void OnRescanJavaClick(object? sender, RoutedEventArgs e)
    {
        RescanButton.IsEnabled = false;
        PortableHint.Text = "Scanning Java runtimes...";
        try
        {
            await RefreshRuntimesAsync(force: true);
            PortableHint.Text = $"Scan complete: {_runtimes.Count} runtime(s).";
            _shell.SetStatus("Java runtimes rescanned");
        }
        catch (Exception error)
        {
            _shell.Report(error);
        }
        finally
        {
            RescanButton.IsEnabled = true;
        }
    }

    private async void OnDownloadRuntimeClick(object? sender, RoutedEventArgs e)
    {
        if ((sender as Control)?.Tag is not int major) return;
        await DownloadRuntimeAsync(major);
    }

    private async Task DownloadRuntimeAsync(int major)
    {
        if (_javaBusy) return;

        _javaBusy = true;
        RescanButton.IsEnabled = false;
        foreach (var child in MissingPanel.Children.OfType<Button>()) child.IsEnabled = false;
        JavaProgress.IsVisible = true;
        JavaProgress.IsIndeterminate = true;
        JavaProgress.Value = 0;
        PortableHint.Text = $"Resolving Java {major}...";
        _shell.SetStatus($"Downloading Java {major}...");

        var progress = new Progress<JavaDownloadProgress>(update =>
        {
            JavaProgress.IsIndeterminate = update.BytesTotal <= 0;
            if (update.BytesTotal > 0) JavaProgress.Value = update.Percent;
            PortableHint.Text = update.Message;
            _shell.SetStatus(update.Message);
        });

        try
        {
            var path = await _shell.State.Java.DownloadRuntimeAsync(major, progress);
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
            _javaBusy = false;
            JavaProgress.IsVisible = false;
            JavaProgress.IsIndeterminate = false;
            RescanButton.IsEnabled = true;
            await RefreshRuntimesAsync(force: true);
        }
    }

    private void OnOpenRuntimeFolderClick(object? sender, RoutedEventArgs e)
    {
        if ((sender as Control)?.DataContext is not JavaRuntimeInfo runtime) return;
        if (Directory.Exists(runtime.FolderPath)) MainWindow.OpenFolder(runtime.FolderPath);
        else _shell.SetStatus($"Folder not found: {runtime.FolderPath}", true);
    }

    private async void OnDeleteRuntimeClick(object? sender, RoutedEventArgs e)
    {
        if ((sender as Control)?.DataContext is not JavaRuntimeInfo runtime) return;

        var confirm = new ConfirmDialog(
            "Delete portable Java",
            $"Delete the portable Java {runtime.Major?.ToString() ?? "?"} runtime in {runtime.FolderPath}? Instances that need it will look for a system Java or offer to download it again.",
            "Delete runtime");
        if (!await confirm.ShowDialog<bool>(_shell)) return;

        try
        {
            await _shell.State.Java.DeleteRuntimeAsync(runtime);
            _shell.SetStatus($"Portable Java {runtime.Major?.ToString() ?? "?"} deleted");
            await RefreshRuntimesAsync(force: true);
        }
        catch (Exception error)
        {
            _shell.Report(error);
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
            _ = RefreshRuntimesAsync(force: true);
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
