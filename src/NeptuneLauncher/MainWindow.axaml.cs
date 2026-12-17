using System.Diagnostics;
using System.Reflection;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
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

    public MainWindow()
    {
        InitializeComponent();
        Icon = new WindowIcon(AssetLoader.Open(new Uri("avares://NeptuneLauncher/Assets/neptune-launcher-icon.png")));
        BuildLabel.Text = $"DEV Pre-Version {AppVersion()}";

        _state.Reload();
        BuildNav();
        WireLauncher();
        RefreshShell();
        Show("home");
    }

    public AppState State => _state;

    private static readonly (string Key, string Label)[] Navigation =
    {
        ("home", "Home"),
        ("instances", "Instances"),
        ("mods", "Mods"),
        ("servers", "Servers"),
        ("templates", "Templates"),
        ("settings", "Settings")
    };

    private static readonly Dictionary<string, (string Title, string Hint)> Headers = new()
    {
        ["home"] = ("Home", "Pick up where you left off, and see what changed in this version."),
        ["instances"] = ("Instances", "One folder per instance, with its own mods and worlds."),
        ["mods"] = ("Mods", "Search Modrinth or CurseForge and install into the selected instance."),
        ["servers"] = ("Servers", "The list is written to servers.dat before the game starts."),
        ["templates"] = ("Templates", "Save the mods, packs and shaders of an instance and reuse them."),
        ["settings"] = ("Settings", "Accounts, Java, portable Java, memory and API keys.")
    };

    private void BuildNav()
    {
        foreach (var (key, label) in Navigation)
        {
            var button = new Button { Content = label };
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
            SetStatus(running is null ? "Running" : $"Running {running.Name}");
            RefreshShell();
            if (ContentHost.Content is IView view) view.Activate();
        });
        _state.Launcher.Exited += code => Dispatcher.UIThread.Post(() =>
        {
            LaunchProgress.IsVisible = false;
            ReloadAll();
            SetStatus(code is 0 ? "Game closed" : $"Game closed with code {code}. Open Log for details.", code is not 0);
        });
    }

    public void Show(string key)
    {
        _viewKey = key;

        foreach (var (navKey, button) in _navButtons)
        {
            button.Classes.Set("active", navKey == key);
        }

        var (title, hint) = Headers[key];
        ViewTitle.Text = title;
        ViewHint.Text = hint;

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
        StatusText.Foreground = error
            ? new Avalonia.Media.SolidColorBrush(Avalonia.Media.Color.Parse("#FF5252"))
            : new Avalonia.Media.SolidColorBrush(Avalonia.Media.Color.Parse("#8FA8B8"));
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
        AccountText.Text = account?.Name ?? "no account";
        AccountKind.Text = account is null ? "add one in Settings" : account.TypeLine;

        var running = _state.Launcher.IsRunning;
        PlayButton.IsEnabled = selected is not null && !running && !_state.Launcher.IsLaunching;
        StopButton.IsEnabled = running;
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
            SetStatus("Create an instance first", true);
            return;
        }

        if (_state.Launcher.IsRunning || _state.Launcher.IsLaunching)
        {
            SetStatus("An instance is already running", true);
            return;
        }

        try
        {
            var choice = await Task.Run(() => _state.Launcher.ChooseJava(instance));
            var warning = LauncherService.JavaWarning(instance.McVersion, choice);

            // When no Java on the machine fits the version, download the portable one for this instance first.
            if (warning is not null && choice.Required is { } required && JavaStore.PortablePath(_state.Paths, required) is null)
            {
                try
                {
                    await JavaStore.EnsureAsync(_state.Paths, required, line => Dispatcher.UIThread.Post(() => SetStatus(line)));
                    choice = await Task.Run(() => _state.Launcher.ChooseJava(instance));
                    warning = LauncherService.JavaWarning(instance.McVersion, choice);
                }
                catch (Exception error)
                {
                    AppendLog($"Portable Java {required} could not be installed: {error.Message}", true);
                }
            }

            if (warning is not null)
            {
                var answer = await new JavaMismatchDialog(instance, choice, warning).ShowDialog<string>(this);
                if (answer == "settings")
                {
                    Show("settings");
                    SetStatus("Set a Java for this version, then launch again", true);
                    return;
                }

                if (answer != "launch")
                {
                    SetStatus("Launch cancelled");
                    return;
                }
            }
        }
        catch (Exception error)
        {
            Report(error);
            return;
        }

        PlayButton.IsEnabled = false;
        SetStatus($"Launching {instance.Name}");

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

    private async void OnPlayClick(object? sender, RoutedEventArgs e) => await LaunchSelectedAsync();

    private void OnStopClick(object? sender, RoutedEventArgs e)
    {
        _state.Launcher.Stop();
        SetStatus("Stopping the game");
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
            SetStatus("The clipboard is not available", true);
            return;
        }

        try
        {
            await clipboard.SetTextAsync(_log.ToString());
            SetStatus("Launch log copied");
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
}
