using System.Collections.ObjectModel;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;

namespace Neptune.Views;

/// <summary>The inline detail page of one instance: icon, Play, options and its mods.</summary>
public partial class InstanceDetailView : UserControl
{
    private readonly MainWindow _shell;
    private readonly ObservableCollection<InstalledMod> _mods = new();
    private string? _instanceId;

    public InstanceDetailView(MainWindow shell)
    {
        InitializeComponent();
        _shell = shell;
        ModList.ItemsSource = _mods;
    }

    public event Action? BackRequested;

    private Instance? Current =>
        _instanceId is null
            ? null
            : _shell.State.InstanceList.FirstOrDefault(instance => instance.Id == _instanceId);

    public void Show(Instance instance)
    {
        if (_instanceId != instance.Id)
        {
            _instanceId = instance.Id;
            ManagePanel.IsVisible = false;
        }

        DataContext = instance;

        var running = _shell.State.Launcher.IsRunning || _shell.State.Launcher.IsLaunching;
        DetailPlayButton.IsEnabled = !running;

        var instances = _shell.State.Instances;
        var modsDir = instances.ModsDir(instance.Id);
        var packs = CountFiles(instances.ResourcePacksDir(instance.Id));
        var shaders = CountFiles(instances.ShaderPacksDir(instance.Id));
        var jars = CountFiles(modsDir);
        SummaryText.Text = Loc.F("Detail_Summary", jars, packs, shaders);

        _mods.Clear();
        foreach (var mod in instance.Mods)
        {
            mod.Disabled = !File.Exists(Path.Combine(modsDir, mod.FileName)) &&
                           File.Exists(Path.Combine(modsDir, mod.FileName + ".disabled"));
            _mods.Add(mod);
        }

        // Jars dropped in the folder by hand are listed too, with the file name as title.
        var tracked = instance.Mods.Select(mod => mod.FileName).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (Directory.Exists(modsDir))
        {
            var listed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var file in Directory.GetFiles(modsDir).OrderBy(path => path, StringComparer.OrdinalIgnoreCase))
            {
                var rawName = Path.GetFileName(file);
                var disabled = rawName.EndsWith(".disabled", StringComparison.OrdinalIgnoreCase);
                var fileName = disabled ? rawName[..^9] : rawName;
                if (tracked.Contains(fileName) || !listed.Add(fileName)) continue;
                _mods.Add(new InstalledMod
                {
                    Name = Path.GetFileNameWithoutExtension(fileName),
                    FileName = fileName,
                    Disabled = disabled
                });
            }
        }

        EmptyText.IsVisible = _mods.Count == 0;
    }

    private void FillManage(Instance instance)
    {
        MemoryBox.Text = instance.MemoryMb?.ToString() ?? "";
        MemoryBox.Watermark = Loc.F("Detail_MemoryDefault", _shell.State.Settings.Current.MemoryMb);
        JavaBox.Text = instance.JavaPath ?? "";
        FolderText.Text = _shell.State.Paths.InstanceDir(instance.Id);

        var required = LauncherService.RequiredJava(instance.McVersion, null);
        var detected = _shell.State.Settings.DetectJava(required);
        ManageHint.Text = required is null
            ? Loc.F("Detail_JavaDetected", instance.McVersion, detected)
            : Loc.F("Detail_JavaDetectedNeeds", instance.McVersion, required, detected);
    }

    private static int CountFiles(string dir) => Directory.Exists(dir) ? Directory.GetFiles(dir).Length : 0;

    private void OnBackClick(object? sender, RoutedEventArgs e) => BackRequested?.Invoke();

    private async void OnPlayClick(object? sender, RoutedEventArgs e)
    {
        var instance = Current;
        if (instance is null) return;

        _shell.State.SelectedInstanceId = instance.Id;
        _shell.ReloadAll();
        await _shell.LaunchSelectedAsync();
        DetailPlayButton.IsEnabled = !_shell.State.Launcher.IsRunning;
    }

    private async void OnIconClick(object? sender, RoutedEventArgs e)
    {
        var instance = Current;
        if (instance is null) return;

        var top = TopLevel.GetTopLevel(this);
        if (top is null) return;

        try
        {
            var files = await top.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = Loc.T("Detail_PickIcon"),
                AllowMultiple = false,
                FileTypeFilter = new[]
                {
                    new FilePickerFileType("Images") { Patterns = new[] { "*.png", "*.jpg", "*.jpeg", "*.webp" } }
                }
            });

            var file = files.FirstOrDefault();
            if (file is null) return;

            var extension = Path.GetExtension(file.Name);
            if (extension.Length == 0) extension = ".png";

            var dir = _shell.State.Paths.InstanceDir(instance.Id);
            Directory.CreateDirectory(dir);
            var dest = Path.Combine(dir, "icon" + extension);

            await using (var source = await file.OpenReadAsync())
            await using (var target = File.Create(dest))
            {
                await source.CopyToAsync(target);
            }

            instance.IconPath = dest;
            _shell.State.Instances.Save(instance);
            _shell.ReloadAll();
            _shell.SetStatus(Loc.F("Detail_IconUpdated", instance.Name));
        }
        catch (Exception error)
        {
            _shell.Report(error);
        }
    }

    private void OnFolderClick(object? sender, RoutedEventArgs e)
    {
        var instance = Current;
        if (instance is null) return;
        MainWindow.OpenFolder(_shell.State.Paths.InstanceDir(instance.Id));
    }

    private void OnModsFolderClick(object? sender, RoutedEventArgs e)
    {
        var instance = Current;
        if (instance is null) return;
        var dir = _shell.State.Instances.ModsDir(instance.Id);
        Directory.CreateDirectory(dir);
        MainWindow.OpenFolder(dir);
    }

    private async void OnCheckUpdatesClick(object? sender, RoutedEventArgs e)
    {
        var instance = Current;
        if (instance is null) return;

        var trackable = instance.Mods.Count(mod => mod.ProjectId.Length > 0);
        if (trackable == 0)
        {
            UpdatesHint.Text = Loc.T("Detail_NoProjectId");
            UpdatesHint.IsVisible = true;
            return;
        }

        UpdatesHint.Text = Loc.T("Detail_Checking");
        UpdatesHint.IsVisible = true;
        _shell.SetStatus(Loc.T("Detail_CheckingMods"));

        try
        {
            var updates = await _shell.State.Mods.CheckUpdatesAsync(instance.Id);
            var byName = updates.ToDictionary(update => update.Mod.FileName, StringComparer.OrdinalIgnoreCase);
            var count = 0;
            foreach (var mod in instance.Mods)
            {
                mod.UpdateFile = byName.TryGetValue(mod.FileName, out var update) ? update.File : null;
                if (mod.HasUpdate) count++;
            }

            Show(instance);
            if (Current is not null)
            {
                UpdatesHint.Text = count == 0
                    ? Loc.T("Detail_AllUpToDate")
                    : Loc.F("Detail_UpdatesAvailable", count);
                UpdatesHint.IsVisible = true;
            }

            _shell.SetStatus(count == 0 ? Loc.T("Detail_ModsUpToDate") : Loc.F("Detail_ModUpdatesAvailable", count));
        }
        catch (Exception error)
        {
            _shell.Report(error);
            UpdatesHint.Text = Loc.F("Detail_CheckFailed", error.Message);
            UpdatesHint.IsVisible = true;
        }
    }

    private async void OnUpdateModClick(object? sender, RoutedEventArgs e)
    {
        if ((sender as Control)?.DataContext is not InstalledMod mod) return;
        var instance = Current;
        if (instance is null || mod.UpdateFile is not { } latest) return;

        var label = latest.VersionNumber.Length > 0 ? latest.VersionNumber : latest.FileName;
        _shell.SetStatus(Loc.F("Detail_Updating", mod.Name, label));

        try
        {
            await _shell.State.Mods.UpdateAsync(instance.Id, mod, latest);
            _shell.ReloadAll();
            if (Current is { } reloaded) Show(reloaded);
            UpdatesHint.IsVisible = false;
            _shell.SetStatus(Loc.F("Detail_Updated", mod.Name, label));
        }
        catch (Exception error)
        {
            _shell.Report(error);
        }
    }

    private void OnToggleModClick(object? sender, RoutedEventArgs e)
    {
        if ((sender as Control)?.DataContext is not InstalledMod mod) return;
        var instance = Current;
        if (instance is null) return;

        try
        {
            var enabling = mod.Disabled;
            _shell.State.Mods.SetEnabled(instance.Id, mod.FileName, enabling);
            _shell.ReloadAll();
            if (Current is { } reloaded) Show(reloaded);
            _shell.SetStatus(Loc.F(enabling ? "Detail_Enabled" : "Detail_Disabled", mod.Name));
        }
        catch (Exception error)
        {
            _shell.Report(error);
        }
    }

    private async void OnRemoveModClick(object? sender, RoutedEventArgs e)
    {
        if ((sender as Control)?.DataContext is not InstalledMod mod) return;
        var instance = Current;
        if (instance is null) return;

        var confirm = new ConfirmDialog(
            Loc.T("Detail_RemoveTitle"),
            Loc.F("Detail_RemoveMsg", mod.Name, instance.Name),
            Loc.T("Detail_RemoveBtn"));
        if (!await confirm.ShowDialog<bool>(_shell)) return;

        try
        {
            _shell.State.Mods.Uninstall(instance.Id, mod.FileName);
            _shell.ReloadAll();
            if (Current is { } reloaded) Show(reloaded);
            _shell.SetStatus(Loc.F("Detail_Removed", mod.Name));
        }
        catch (Exception error)
        {
            _shell.Report(error);
        }
    }

    private async void OnDeleteClick(object? sender, RoutedEventArgs e)
    {
        var instance = Current;
        if (instance is null) return;

        var confirm = new ConfirmDialog(
            Loc.T("Detail_DeleteTitle"),
            Loc.F("Detail_DeleteMsg", instance.Name),
            Loc.T("Detail_DeleteBtn"));
        if (!await confirm.ShowDialog<bool>(_shell)) return;

        _shell.State.Instances.Remove(instance.Id, deleteFiles: true);
        BackRequested?.Invoke();
        _shell.ReloadAll();
        _shell.SetStatus(Loc.F("Detail_Deleted", instance.Name));
    }

    private void OnManageClick(object? sender, RoutedEventArgs e)
    {
        var instance = Current;
        if (instance is null) return;

        ManagePanel.IsVisible = !ManagePanel.IsVisible;
        if (ManagePanel.IsVisible) FillManage(instance);
    }

    private void OnManageDetectJavaClick(object? sender, RoutedEventArgs e)
    {
        var instance = Current;
        if (instance is null) return;

        var required = LauncherService.RequiredJava(instance.McVersion, null);
        JavaBox.Text = _shell.State.Settings.DetectJava(required);
    }

    private void OnManageSaveClick(object? sender, RoutedEventArgs e)
    {
        var instance = Current;
        if (instance is null) return;

        int? memory = null;
        var memoryText = MemoryBox.Text?.Trim() ?? "";
        if (memoryText.Length > 0)
        {
            if (!int.TryParse(memoryText, out var parsed) || parsed < 512)
            {
                _shell.SetStatus(Loc.T("Detail_MemoryInvalid"), true);
                return;
            }

            memory = parsed;
        }

        var java = JavaBox.Text?.Trim() ?? "";

        try
        {
            instance.MemoryMb = memory;
            instance.JavaPath = java.Length == 0 ? null : java;
            _shell.State.Instances.Save(instance);
            _shell.ReloadAll();
            if (Current is { } reloaded) FillManage(reloaded);
            _shell.SetStatus(Loc.F("Detail_Saved", instance.Name));
        }
        catch (Exception error)
        {
            _shell.Report(error);
        }
    }
}
