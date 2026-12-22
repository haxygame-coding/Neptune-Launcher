using System.Diagnostics;
using System.Reflection;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using Neptune.Views;

namespace Neptune;

public interface IView
{
    /// <summary>Called when the view becomes visible or the state changed.</summary>
    void Activate();
}

public partial class MainWindow : Window
{
    private readonly AppState _state = new();
    private readonly Dictionary<string, Control> _views = new();
    private readonly Dictionary<string, Button> _navButtons = new();
    private readonly StringBuilder _log = new();
    private string _viewKey = "home";
    private bool _syncingPicker;
    private UpdateInfo? _update;
    private bool _updateDialogOpen;
    private string? _avatarUuid;
    private readonly DiscordRpcService _rpc = new();
    private readonly Dictionary<string, Bitmap?> _skinHeads = new();
    private static readonly HttpClient AvatarHttp = new() { Timeout = TimeSpan.FromSeconds(8) };

    public MainWindow()
    {
        _state.Reload();
        Loc.Language = string.IsNullOrWhiteSpace(_state.Settings.Current.Language) ? Loc.English : _state.Settings.Current.Language;
        InitializeComponent();
        Icon = new WindowIcon(AssetLoader.Open(new Uri("avares://NeptuneLauncher/Assets/neptune-launcher-icon.png")));
        BuildLabel.Text = $"{Loc.T("MW_DevBadge")} · {AppVersion()}";

        _state.Java.LogLine += (line, error) => Dispatcher.UIThread.Post(() => AppendLog(line, error));
        MicrosoftAuth.LogLine += (line, error) => Dispatcher.UIThread.Post(() => AppendLog(line, error));
        BuildNav();
        WireLauncher();
        RefreshShell();
        Show("home");

        _rpc.Configure(_state.Settings.Current);
        _rpc.SetIdle();
        Opened += (_, _) => _ = CheckStartupUpdateAsync();
        Closed += (_, _) => _rpc.Dispose();
    }

    public AppState State => _state;

    public UpdateInfo? AvailableUpdate => _update;

    private async Task CheckStartupUpdateAsync()
    {
        var update = await UpdateService.CheckOnceAsync();
        if (update is null) return;
        Dispatcher.UIThread.Post(() => PresentUpdate(update, prompt: true));
    }

    /// <summary>Keeps the available update in the sidebar and, when asked, opens the update window.</summary>
    public void PresentUpdate(UpdateInfo update, bool prompt)
    {
        _update = update;
        UpdateSideButton.IsVisible = true;
        ToolTip.SetTip(UpdateSideButton, Loc.F("Update_SideTip", update.Latest));
        if (prompt) _ = ShowUpdateDialogAsync();
    }

    private void OnUpdateIconClick(object? sender, RoutedEventArgs e) => _ = ShowUpdateDialogAsync();

    private async Task ShowUpdateDialogAsync()
    {
        if (_update is null || _updateDialogOpen) return;
        _updateDialogOpen = true;
        try
        {
            await new UpdateDialog(_update, this).ShowDialog(this);
        }
        finally
        {
            _updateDialogOpen = false;
        }
    }

    /// <summary>Starts the downloaded installer silently and closes the launcher so its files can be replaced.</summary>
    public bool LaunchInstallerAndExit(string installerPath)
    {
        try
        {
            Process.Start(new ProcessStartInfo(installerPath, "/SILENT /SUPPRESSMSGBOXES /NORESTART")
            {
                UseShellExecute = true
            });
        }
        catch (Exception error)
        {
            Report(error);
            return false;
        }

        Close();
        return true;
    }

    private static readonly (string Key, string LabelKey)[] Navigation =
    {
        ("home", "Nav_Home"),
        ("instances", "Nav_Instances"),
        ("mods", "Nav_Mods"),
        ("servers", "Nav_Servers"),
        ("templates", "Nav_Templates"),
        ("settings", "Nav_Settings")
    };

    private static readonly Dictionary<string, (string TitleKey, string HintKey)> Headers = new()
    {
        ["home"] = ("Head_Home_Title", "Head_Home_Hint"),
        ["instances"] = ("Head_Instances_Title", "Head_Instances_Hint"),
        ["mods"] = ("Head_Mods_Title", "Head_Mods_Hint"),
        ["servers"] = ("Head_Servers_Title", "Head_Servers_Hint"),
        ["templates"] = ("Head_Templates_Title", "Head_Templates_Hint"),
        ["settings"] = ("Head_Settings_Title", "Head_Settings_Hint")
    };

    private static readonly Dictionary<string, string> NavIcons = new()
    {
        ["home"] = "IconHome",
        ["instances"] = "IconInstances",
        ["mods"] = "IconMods",
        ["servers"] = "IconServers",
        ["templates"] = "IconTemplates",
        ["settings"] = "IconSettings"
    };

    private void BuildNav()
    {
        foreach (var (key, labelKey) in Navigation)
        {
            var label = Loc.T(labelKey);
            var content = new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, Spacing = 12 };
            if (Application.Current?.TryFindResource(NavIcons[key], out var resource) == true &&
                resource is Geometry geometry)
            {
                content.Children.Add(new Avalonia.Controls.Shapes.Path
                {
                    Data = geometry,
                    Width = 18,
                    Height = 18,
                    Stretch = Stretch.Uniform,
                    StrokeThickness = 1.8,
                    StrokeLineCap = PenLineCap.Round,
                    StrokeJoin = PenLineJoin.Round,
                    VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center
                });
            }

            content.Children.Add(new TextBlock
            {
                Text = label,
                VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center
            });

            var button = new Button { Content = content };
            button.Classes.Add("nav");
            button.Click += (_, _) => Show(key);
            _navButtons[key] = button;
            NavPanel.Children.Add(button);
        }
    }

    private static string AppVersion() =>
        (typeof(MainWindow).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "0.0.0")
        .Split('+')[0];

    private void WireLauncher()
    {
        _state.Launcher.LogLine += (line, isError) => Dispatcher.UIThread.Post(() => AppendLog(line, isError));
        _state.Launcher.Progress += (label, done, total) => Dispatcher.UIThread.Post(() =>
        {
            LaunchProgress.IsVisible = true;
            LaunchProgress.Maximum = Math.Max(1, total);
            LaunchProgress.Value = Math.Min(done, LaunchProgress.Maximum);
            SetStatus($"{label} {done}/{total}");
        });
        _state.Launcher.Started += () => Dispatcher.UIThread.Post(() =>
        {
            var running = _state.SelectedInstance;
            SetStatus(running is null ? Loc.T("MW_StatusRunning") : Loc.F("MW_StatusRunningX", running.Name));
            if (running is not null) _rpc.SetPlaying(running.Name, running.VersionLine, _state.Launcher.RunningServerName);
            RefreshShell();
            if (ContentHost.Content is IView view) view.Activate();
        });
        _state.Launcher.Exited += code => Dispatcher.UIThread.Post(() =>
        {
            LaunchProgress.IsVisible = false;
            _rpc.SetIdle();
            ReloadAll();
            SetStatus(code is 0 ? Loc.T("MW_GameClosed") : Loc.F("MW_GameClosedCode", code), code is not 0);
        });
    }

    public void Show(string key)
    {
        _viewKey = key;

        foreach (var (navKey, button) in _navButtons)
        {
            button.Classes.Set("active", navKey == key);
        }

        var (titleKey, hintKey) = Headers[key];
        ViewTitle.Text = Loc.T(titleKey);
        ViewHint.Text = Loc.T(hintKey);

        if (!_views.TryGetValue(key, out var view))
        {
            view = key switch
            {
                "home" => new HomeView(this),
                "mods" => new ModsView(this),
                "servers" => new ServersView(this),
                "templates" => new TemplatesView(this),
                "settings" => new SettingsView(this),
                _ => new InstancesView(this)
            };
            _views[key] = view;
        }

        ContentHost.Content = view;
        if (view is IView reloadable) reloadable.Activate();
    }

    /// <summary>Shows the message and keeps the full stack in the log and in errors.log.</summary>
    public void Report(Exception error)
    {
        SetStatus(error.Message, true);
        AppendLog(error.ToString(), true);

        try
        {
            File.AppendAllText(
                Path.Combine(_state.Paths.Root, "errors.log"),
                $"[{DateTimeOffset.Now:u}] {error}\n");
        }
        catch (IOException)
        {
            // The log file is optional.
        }
    }

    public void SetStatus(string text, bool error = false)
    {
        StatusText.Text = text;
        StatusText.Classes.Set("danger", error);
    }

    private void OnAccountClick(object? sender, RoutedEventArgs e) => Show("settings");

    /// <summary>Reloads every store, then refreshes the shell and the visible view.</summary>
    public void ReloadAll()
    {
        _state.Reload();
        RefreshShell();
        if (ContentHost.Content is IView view) view.Activate();
    }

    private void RefreshShell()
    {
        var instances = _state.InstanceList;
        var selected = _state.SelectedInstance;

        // Replacing the list resets the selection, and that event must not activate a view in the middle of it.
        _syncingPicker = true;
        try
        {
            InstancePicker.ItemsSource = instances;
            InstancePicker.SelectedIndex = selected is null ? -1 : instances.IndexOf(selected);
        }
        finally
        {
            _syncingPicker = false;
        }

        var account = _state.ActiveAccount;
        AccountText.Text = account?.Name ?? Loc.T("MW_NoAccount");
        AccountKind.Text = account is null ? Loc.T("MW_AddAccountHint") : account.TypeLine;
        UpdateAccountAvatar(account);

        var running = _state.Launcher.IsRunning;
        PlayButton.IsEnabled = selected is not null && !running && !_state.Launcher.IsLaunching;
        StopButton.IsEnabled = running;
    }

    /// <summary>Shows the Minecraft skin head of the active account; falls back to the vector user icon.</summary>
    private void UpdateAccountAvatar(Account? account)
    {
        _avatarUuid = account?.Uuid;
        if (account is null || string.IsNullOrWhiteSpace(account.Uuid))
        {
            AccountAvatar.Source = null;
            AccountAvatar.IsVisible = false;
            AccountAvatarFallback.IsVisible = true;
            return;
        }

        if (_skinHeads.TryGetValue(account.Uuid, out var cached))
        {
            AccountAvatar.Source = cached;
            AccountAvatar.IsVisible = cached is not null;
            AccountAvatarFallback.IsVisible = cached is null;
            return;
        }

        AccountAvatar.IsVisible = false;
        AccountAvatarFallback.IsVisible = true;
        _ = LoadSkinHeadAsync(account.Uuid);
    }

    private async Task LoadSkinHeadAsync(string uuid)
    {
        Bitmap? bitmap = null;
        try
        {
            var bytes = await AvatarHttp.GetByteArrayAsync($"https://mc-heads.net/avatar/{Uri.EscapeDataString(uuid)}/64");
            using var stream = new MemoryStream(bytes);
            bitmap = new Bitmap(stream);
        }
        catch
        {
            // No network or unknown UUID: keep the vector fallback.
        }

        Dispatcher.UIThread.Post(() =>
        {
            _skinHeads[uuid] = bitmap;
            if (_avatarUuid == uuid && bitmap is not null)
            {
                AccountAvatar.Source = bitmap;
                AccountAvatar.IsVisible = true;
                AccountAvatarFallback.IsVisible = false;
            }
        });
    }

    private void OnInstancePicked(object? sender, SelectionChangedEventArgs e)
    {
        if (_syncingPicker) return;

        if (InstancePicker.SelectedItem is Instance instance)
        {
            _state.SelectedInstanceId = instance.Id;
        }

        if (ContentHost.Content is IView view) view.Activate();
        RefreshShell();
    }

    /// <summary>Starts the selected instance, optionally straight into a server. The header button and the cards use it.</summary>
    public async Task LaunchSelectedAsync(ServerEntry? server = null)
    {
        var instance = _state.SelectedInstance;
        if (instance is null)
        {
            SetStatus(Loc.T("MW_CreateFirst"), true);
            return;
        }

        if (_state.Launcher.IsRunning || _state.Launcher.IsLaunching)
        {
            SetStatus(Loc.T("MW_AlreadyRunning"), true);
            return;
        }

        try
        {
            var choice = await _state.Launcher.ChooseJavaAsync(instance);
            var warning = LauncherService.JavaWarning(instance.McVersion, choice);

            // The required release is not in java/: ask to download the portable runtime before launching.
            if (warning is not null && choice.Required is { } required && JavaStore.PortablePath(_state.Paths, required) is null)
            {
                var answer = await new JavaMismatchDialog(instance, choice, warning, canDownload: true).ShowDialog<string>(this);
                if (answer == "settings")
                {
                    Show("settings");
                    SetStatus(Loc.T("MW_SetJavaThenLaunch"), true);
                    return;
                }

                if (answer == "download")
                {
                    await DownloadPortableJavaAsync(required, instance);
                    choice = await _state.Launcher.ChooseJavaAsync(instance);
                    warning = LauncherService.JavaWarning(instance.McVersion, choice);
                }
                else if (answer == "launch")
                {
                    warning = null;
                }
                else
                {
                    SetStatus(Loc.T("MW_LaunchCancelled"));
                    return;
                }
            }

            if (warning is not null)
            {
                var answer = await new JavaMismatchDialog(instance, choice, warning).ShowDialog<string>(this);
                if (answer == "settings")
                {
                    Show("settings");
                    SetStatus(Loc.T("MW_SetJavaThenLaunch"), true);
                    return;
                }

                if (answer != "launch")
                {
                    SetStatus(Loc.T("MW_LaunchCancelled"));
                    return;
                }
            }
        }
        catch (Exception error)
        {
            Report(error);
            LaunchProgress.IsVisible = false;
            return;
        }

        PlayButton.IsEnabled = false;
        SetStatus(Loc.F("MW_Launching", instance.Name));

        try
        {
            await _state.Launcher.LaunchAsync(instance, server);
            RefreshShell();
        }
        catch (Exception error)
        {
            Report(error);
            LaunchProgress.IsVisible = false;
            RefreshShell();
        }
    }

    /// <summary>Downloads a portable JRE for one release and shows its progress in the status bar.</summary>
    private async Task DownloadPortableJavaAsync(int major, Instance instance)
    {
        LaunchProgress.IsVisible = true;
        LaunchProgress.IsIndeterminate = true;
        LaunchProgress.Value = 0;
        SetStatus(Loc.F("MW_DownloadingJava", major, instance.Name));

        var progress = new Progress<JavaDownloadProgress>(update =>
        {
            if (update.BytesTotal > 0)
            {
                LaunchProgress.IsIndeterminate = false;
                LaunchProgress.Value = update.Percent;
            }

            SetStatus(update.Message);
        });

        try
        {
            var path = await _state.Java.DownloadRuntimeAsync(major, progress);
            AppendLog(Loc.F("MW_JavaReady", major, path), false);
            SetStatus(Loc.F("MW_JavaInstalledLaunching", major, instance.Name));
        }
        catch (Exception error)
        {
            Report(error);
            SetStatus(Loc.F("MW_JavaDownloadFailed", major, error.Message), true);
        }
        finally
        {
            LaunchProgress.IsIndeterminate = false;
            LaunchProgress.IsVisible = false;
        }
    }

    private async void OnPlayClick(object? sender, RoutedEventArgs e) => await LaunchSelectedAsync();

    private async void OnReviewClick(object? sender, RoutedEventArgs e)
    {
        var result = await new FeedbackDialog(_state, AppVersion()).ShowDialog<string?>(this);
        if (result == "sent") SetStatus(Loc.T("Rev_Thanks"));
    }

    private void OnStopClick(object? sender, RoutedEventArgs e)
    {
        _state.Launcher.Stop();
        SetStatus(Loc.T("MW_Stopping"));
    }

    private void OnOpenFolderClick(object? sender, RoutedEventArgs e)
    {
        var instance = _state.SelectedInstance;
        if (instance is null) return;

        var dir = _state.Paths.InstanceDir(instance.Id);
        OpenFolder(dir);
    }

    public static void OpenFolder(string dir)
    {
        try
        {
            if (OperatingSystem.IsWindows()) Process.Start(new ProcessStartInfo("explorer.exe", $"\"{dir}\"") { UseShellExecute = true });
            else if (OperatingSystem.IsMacOS()) Process.Start("open", dir);
            else Process.Start("xdg-open", dir);
        }
        catch (Exception)
        {
            // Opening a folder is best effort.
        }
    }

    /// <summary>Opens an http(s) link in the default browser. Returns false when no browser could be started.</summary>
    public static bool OpenUrl(string url)
    {
        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
            return true;
        }
        catch (Exception)
        {
            // ShellExecute can fail with no default browser association; cmd start uses the same binding as a fallback.
            if (OperatingSystem.IsWindows())
            {
                try
                {
                    Process.Start(new ProcessStartInfo("cmd.exe", $"/c start \"\" \"{url}\"")
                    {
                        UseShellExecute = false,
                        CreateNoWindow = true
                    });
                    return true;
                }
                catch (Exception)
                {
                    // Caller reports the failure.
                }
            }

            return false;
        }
    }

    private void OnToggleLogClick(object? sender, RoutedEventArgs e)
    {
        var open = !LogPanel.IsVisible;
        LogPanel.IsVisible = open;
        LogSplitter.IsVisible = open;
        ShellGrid.RowDefinitions[2].Height = open ? new GridLength(6) : new GridLength(0);
        ShellGrid.RowDefinitions[3].Height = open ? new GridLength(200) : new GridLength(0);
        ShellGrid.RowDefinitions[3].MinHeight = open ? 80 : 0;
    }

    private async void OnCopyLogClick(object? sender, RoutedEventArgs e)
    {
        var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
        if (clipboard is null)
        {
            SetStatus(Loc.T("MW_ClipboardUnavailable"), true);
            return;
        }

        try
        {
            await clipboard.SetTextAsync(_log.ToString());
            SetStatus(Loc.T("MW_LogCopied"));
        }
        catch (Exception error)
        {
            Report(error);
        }
    }

    private void OnClearLogClick(object? sender, RoutedEventArgs e)
    {
        _log.Clear();
        LogBox.Text = "";
    }

    private void AppendLog(string line, bool error)
    {
        _log.AppendLine((error ? "! " : "> ") + line);

        if (_log.Length > 200_000)
        {
            _log.Remove(0, _log.Length - 150_000);
        }

        LogBox.Text = _log.ToString();
        LogBox.CaretIndex = LogBox.Text?.Length ?? 0;
    }

    /// <summary>Rebuilds the shell and the current view after a language change or a Discord setting change.</summary>
    public void OnSettingsSaved()
    {
        _rpc.Configure(_state.Settings.Current);

        var language = string.IsNullOrWhiteSpace(_state.Settings.Current.Language) ? Loc.English : _state.Settings.Current.Language;
        if (string.Equals(language, Loc.Language, StringComparison.OrdinalIgnoreCase))
        {
            _rpc.SetIdle();
            return;
        }

        Loc.Language = language;
        BuildLabel.Text = $"{Loc.T("MW_DevBadge")} · {AppVersion()}";
        _navButtons.Clear();
        NavPanel.Children.Clear();
        BuildNav();

        ToolTip.SetTip(AccountButton, Loc.T("MW_OpenAccountSettings"));
        if (_update is not null) ToolTip.SetTip(UpdateSideButton, Loc.F("Update_SideTip", _update.Latest));
        InstancePicker.PlaceholderText = Loc.T("MW_NoInstance");
        PlayText.Text = Loc.T("MW_Play");
        StopButton.Content = Loc.T("MW_Stop");
        ToolTip.SetTip(FolderButton, Loc.T("MW_OpenInstanceFolder"));
        ReviewText.Text = Loc.T("MW_Review");
        ToolTip.SetTip(ReviewButton, Loc.T("MW_OpenReview"));
        LaunchLogTitle.Text = Loc.T("MW_LaunchLog");
        CopyLogButton.Content = Loc.T("MW_Copy");
        ClearLogButton.Content = Loc.T("MW_Clear");
        LogText.Text = Loc.T("MW_Log");
        StatusText.Text = Loc.T("MW_Ready");

        _views.Clear();
        _rpc.SetIdle();
        RefreshShell();
        Show(_viewKey);
    }
}
