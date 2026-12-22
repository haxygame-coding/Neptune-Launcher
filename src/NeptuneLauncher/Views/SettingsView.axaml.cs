using System.Collections.ObjectModel;
using System.Reflection;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;

namespace Neptune.Views;

public partial class SettingsView : UserControl, IView
{
    private const string CurseForgeConsoleUrl = "https://console.curseforge.com";

    private readonly MainWindow _shell;
    private readonly AccountsView _accounts;
    private readonly ObservableCollection<JavaRuntimeInfo> _runtimes = new();
    private readonly List<LanguageItem> _languages = new();

    private sealed record LanguageItem(string Code, string Label)
    {
        public override string ToString() => Label;
    }
    private bool _javaBusy;

    public SettingsView(MainWindow shell)
    {
        InitializeComponent();
        _shell = shell;
        _accounts = new AccountsView(shell);
        AccountsHost.Content = _accounts;
        RuntimeList.ItemsSource = _runtimes;
        _languages.AddRange(Loc.Languages.Select(item => new LanguageItem(item.Code, item.Name)));
        LanguageBox.ItemsSource = _languages;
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
        LanguageBox.SelectedIndex = Math.Max(0, _languages.FindIndex(item => item.Code == settings.Language));
        DiscordEnabledBox.IsChecked = settings.DiscordRpc;
        JavaHint.Text = Loc.F("Set_Detected", _shell.State.Settings.DetectJava());
        _ = RefreshRuntimesAsync(force: false);

        var version = typeof(SettingsView).Assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "unknown";
        VersionText.Text = Loc.F("Set_AboutVersion", version.Split('+')[0]);
        if (_shell.AvailableUpdate is { } available)
        {
            UpdateText.Text = Loc.F("Set_UpdateAvailable", available.Latest, available.Current);
        }
    }

    private async Task RefreshRuntimesAsync(bool force)
    {
        try
        {
            var list = await Task.Run(() => _shell.State.Java.ScanInstalledRuntimes(force));
            _runtimes.Clear();
            foreach (var runtime in list) _runtimes.Add(runtime);

            NoRuntimeBox.IsVisible = _runtimes.Count == 0;
            JavaListHint.Text = Loc.F("Set_RuntimeCount", _runtimes.Count, _shell.State.Paths.JavaDir);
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
                Content = Loc.F(folderExists ? "Set_RepairJava" : "Set_DownloadJava", major),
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
                Text = Loc.T("Set_AllRuntimes"),
                Classes = { "label" }
            });
        }
    }

    private async void OnRescanJavaClick(object? sender, RoutedEventArgs e)
    {
        RescanButton.IsEnabled = false;
        PortableHint.Text = Loc.T("Set_Scanning");
        try
        {
            await RefreshRuntimesAsync(force: true);
            PortableHint.Text = Loc.F("Set_ScanDone", _runtimes.Count);
            _shell.SetStatus(Loc.T("Set_JavaRescanned"));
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
        PortableHint.Text = Loc.F("Set_ResolvingJava", major);
        _shell.SetStatus(Loc.F("Set_DownloadingJava", major));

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
            PortableHint.Text = Loc.F("Set_JavaInstalledAt", major, path);
            _shell.SetStatus(Loc.F("Set_JavaPortableInstalled", major));
        }
        catch (Exception error)
        {
            _shell.Report(error);
            PortableHint.Text = Loc.F("Set_JavaFailed", major, error.Message);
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
        else _shell.SetStatus(Loc.F("Set_FolderNotFound", runtime.FolderPath), true);
    }

    private async void OnDeleteRuntimeClick(object? sender, RoutedEventArgs e)
    {
        if ((sender as Control)?.DataContext is not JavaRuntimeInfo runtime) return;

        var confirm = new ConfirmDialog(
            Loc.T("Set_DeleteJavaTitle"),
            Loc.F("Set_DeleteJavaMsg", runtime.Major?.ToString() ?? "?", runtime.FolderPath),
            Loc.T("Set_DeleteRuntime"));
        if (!await confirm.ShowDialog<bool>(_shell)) return;

        try
        {
            await _shell.State.Java.DeleteRuntimeAsync(runtime);
            _shell.SetStatus(Loc.F("Set_JavaDeleted", runtime.Major?.ToString() ?? "?"));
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
            JavaHint.Text = major is null ? Loc.F("Set_Detected", java) : Loc.F("Set_DetectedMajor", java, major);
        }
        catch (Exception error)
        {
            _shell.Report(error);
        }
    }

    private void OnSaveClick(object? sender, RoutedEventArgs e)
    {
        var memory = int.TryParse(MemoryBox.Text, out var parsed) ? Math.Max(512, parsed) : 4096;
        var language = LanguageBox.SelectedItem is LanguageItem selected ? selected.Code : Loc.Language;
        var previousLanguage = Loc.Language;

        try
        {
            _shell.State.Settings.Update(settings =>
            {
                settings.JavaPath = JavaBox.Text?.Trim() ?? "";
                settings.MemoryMb = memory;
                settings.CurseForgeApiKey = CurseForgeBox.Text?.Trim() ?? "";
                settings.MicrosoftClientId = ClientIdBox.Text?.Trim() ?? "";
                settings.CloseOnLaunch = CloseOnLaunchBox.IsChecked == true;
                settings.Language = language;
                settings.DiscordRpc = DiscordEnabledBox.IsChecked == true;
            });

            MemoryBox.Text = memory.ToString();
            _shell.SetStatus(Loc.T("MW_SettingsSaved"));
            _shell.OnSettingsSaved();
            if (!string.Equals(language, previousLanguage, StringComparison.OrdinalIgnoreCase)) return;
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

    private void OnOpenCurseForgeClick(object? sender, RoutedEventArgs e)
    {
        if (!MainWindow.OpenUrl(CurseForgeConsoleUrl))
        {
            _shell.SetStatus(Loc.F("Acc_OpenPageByHand", CurseForgeConsoleUrl), true);
        }
    }

    private async void OnCheckUpdatesClick(object? sender, RoutedEventArgs e)
    {
        CheckUpdatesButton.IsEnabled = false;
        UpdateText.Text = Loc.T("Set_CheckingUpdates");
        try
        {
            var update = await UpdateService.CheckAsync();
            if (update is null)
            {
                UpdateText.Text = Loc.F("Set_UpToDate", UpdateService.CurrentVersion);
            }
            else
            {
                UpdateText.Text = Loc.F("Set_UpdateAvailable", update.Latest, update.Current);
                _shell.PresentUpdate(update, prompt: true);
            }
        }
        catch (Exception error)
        {
            UpdateText.Text = Loc.F("Set_UpdateFailed", error.Message);
        }
        finally
        {
            CheckUpdatesButton.IsEnabled = true;
        }
    }
}
