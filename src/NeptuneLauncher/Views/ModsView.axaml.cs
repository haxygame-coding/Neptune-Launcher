using System.Collections.ObjectModel;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace Neptune.Views;

public partial class ModsView : UserControl, IView
{
    private readonly MainWindow _shell;
    private readonly ObservableCollection<InstalledMod> _installed = new();
    private readonly ObservableCollection<ModSearchResult> _results = new();
    private readonly ObservableCollection<ModFile> _detailFiles = new();
    private ModSource _source = ModSource.Modrinth;
    private ModKind _kind = ModKind.Mod;
    private ModSearchResult? _detailResult;
    private string? _detailInstanceId;
    private int _detailGeneration;
    private string? _lastInstanceId;
    private int _searchGeneration;
    private string? _recommendedKey;

    public ModsView(MainWindow shell)
    {
        InitializeComponent();
        _shell = shell;
        Installed.ItemsSource = _installed;
        Results.ItemsSource = _results;
        DetailFiles.ItemsSource = _detailFiles;
        UpdateSegments();
    }

    private Instance? Instance => _shell.State.SelectedInstance;

    private void UpdateSegments()
    {
        SegModrinth.Classes.Set("active", _source == ModSource.Modrinth);
        SegCurse.Classes.Set("active", _source == ModSource.CurseForge);
        SegKindMod.Classes.Set("active", _kind == ModKind.Mod);
        SegKindModpack.Classes.Set("active", _kind == ModKind.Modpack);
        SegKindShader.Classes.Set("active", _kind == ModKind.Shader);
        SegKindPack.Classes.Set("active", _kind == ModKind.ResourcePack);
    }

    private bool BlockedForVanilla(Instance? instance) =>
        instance is not null && instance.Loader == Loader.Vanilla && _kind == ModKind.Mod;

    private bool CanSearch(Instance? instance) =>
        !BlockedForVanilla(instance) && (instance is not null || _kind == ModKind.Modpack);

    private void RefreshAvailability()
    {
        var instance = Instance;
        if (instance is null && _kind != ModKind.Modpack)
        {
            HintText.Text = "Create an instance first, then search.";
            SearchButton.IsEnabled = false;
            return;
        }

        if (BlockedForVanilla(instance))
        {
            SearchButton.IsEnabled = false;
            HintText.Text = "Vanilla instances cannot take mods. Pick a Fabric, Forge or NeoForge instance, or search resource packs, shaders and modpacks.";
            return;
        }

        SearchButton.IsEnabled = true;
        if (_kind == ModKind.Modpack)
        {
            HintText.Text = "Search modpacks. Installing one creates a new instance.";
            return;
        }

        var label = KindLabel(_kind);
        HintText.Text = $"Searching {label} for {instance!.McVersion} ({instance.LoaderLine}). CurseForge needs an API key in Settings.";
    }

    private static string KindLabel(ModKind kind) => kind switch
    {
        ModKind.Modpack => "modpacks",
        ModKind.Shader => "shaders",
        ModKind.ResourcePack => "resource packs",
        _ => "mods"
    };

    public void Activate()
    {
        var instance = Instance;
        if (instance is null)
        {
            InstalledTitle.Text = "INSTALLED";
            _installed.Clear();
            _lastInstanceId = null;
            if (_detailResult is not null) CloseDetail();
            RefreshAvailability();
            if (_kind == ModKind.Modpack)
            {
                _ = LoadRecommendationsAsync(null);
            }
            else
            {
                _results.Clear();
            }
            return;
        }

        var sameInstance = _detailInstanceId is null && instance.Id == _lastInstanceId;
        _lastInstanceId = instance.Id;

        InstalledTitle.Text = $"INSTALLED IN {instance.Name.ToUpperInvariant()}";
        _installed.Clear();
        var modsDir = _shell.State.Instances.ModsDir(instance.Id);
        foreach (var mod in instance.Mods)
        {
            mod.Disabled = !File.Exists(Path.Combine(modsDir, mod.FileName)) &&
                           File.Exists(Path.Combine(modsDir, mod.FileName + ".disabled"));
            _installed.Add(mod);
        }
        RefreshAvailability();

        if (_detailResult is not null)
        {
            if (_detailResult.Kind == ModKind.Modpack || instance.Id == _detailInstanceId)
            {
                SearchPage.IsVisible = false;
                DetailPage.IsVisible = true;
                return;
            }

            CloseDetail();
        }

        if (!sameInstance) _results.Clear();
        if (string.IsNullOrWhiteSpace(QueryBox.Text) && !BlockedForVanilla(instance))
        {
            _ = LoadRecommendationsAsync(instance);
        }
    }

    private void CloseDetail()
    {
        _detailGeneration++;
        _detailResult = null;
        _detailInstanceId = null;
        _detailFiles.Clear();
        DetailPage.IsVisible = false;
        SearchPage.IsVisible = true;
    }

    private void OnSourceClick(object? sender, RoutedEventArgs e)
    {
        _source = ReferenceEquals(sender, SegCurse) ? ModSource.CurseForge : ModSource.Modrinth;
        UpdateSegments();
        var instance = Instance;
        if (string.IsNullOrWhiteSpace(QueryBox.Text) && CanSearch(instance))
        {
            _ = LoadRecommendationsAsync(instance);
        }
    }

    private void OnKindClick(object? sender, RoutedEventArgs e)
    {
        _kind = sender switch
        {
            _ when ReferenceEquals(sender, SegKindModpack) => ModKind.Modpack,
            _ when ReferenceEquals(sender, SegKindShader) => ModKind.Shader,
            _ when ReferenceEquals(sender, SegKindPack) => ModKind.ResourcePack,
            _ => ModKind.Mod
        };

        UpdateSegments();
        _results.Clear();
        _recommendedKey = null;
        RefreshAvailability();

        var instance = Instance;
        if (string.IsNullOrWhiteSpace(QueryBox.Text) && CanSearch(instance))
        {
            _ = LoadRecommendationsAsync(instance);
        }
    }

    private void OnQueryKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) OnSearchClick(sender, new RoutedEventArgs());
    }

    private async void OnSearchClick(object? sender, RoutedEventArgs e)
    {
        var instance = Instance;
        if (BlockedForVanilla(instance) || !CanSearch(instance))
        {
            RefreshAvailability();
            return;
        }

        var query = QueryBox.Text?.Trim() ?? "";
        if (query.Length == 0)
        {
            await LoadRecommendationsAsync(instance, force: true);
            return;
        }

        var generation = ++_searchGeneration;
        _recommendedKey = null;
        SearchButton.IsEnabled = false;
        _shell.SetStatus("Searching...");

        try
        {
            var results = await _shell.State.Mods.SearchAsync(
                _source,
                _kind,
                query,
                instance?.McVersion ?? "",
                instance?.Loader ?? Loader.Vanilla);
            if (generation != _searchGeneration) return;

            _results.Clear();
            foreach (var result in results) _results.Add(result);
            _shell.SetStatus($"{results.Count} result(s)");
            HintText.Text = results.Count == 0
                ? "No result. Check the name, the version or the loader."
                : instance is not null
                    ? $"{results.Count} result(s) for {instance.McVersion} ({instance.LoaderLine})."
                    : $"{results.Count} modpack(s). Installing one creates a new instance.";
        }
        catch (Exception error)
        {
            if (generation != _searchGeneration) return;
            _shell.Report(error);
            HintText.Text = error.Message;
        }
        finally
        {
            if (generation == _searchGeneration) SearchButton.IsEnabled = CanSearch(instance);
        }
    }

    /// <summary>Shows the most downloaded items for the selected kind when the search box is empty.</summary>
    private async Task LoadRecommendationsAsync(Instance? instance, bool force = false)
    {
        if (!CanSearch(instance)) return;

        var mcVersion = instance?.McVersion ?? "";
        var loader = instance?.Loader ?? Loader.Vanilla;
        var key = $"{instance?.Id ?? ""}|{mcVersion}|{loader}|{_source}|{_kind}";
        if (!force && _recommendedKey == key) return;
        _recommendedKey = key;

        var generation = ++_searchGeneration;
        var label = KindLabel(_kind);
        SearchButton.IsEnabled = false;
        _shell.SetStatus($"Loading recommended {label}...");
        HintText.Text = instance is not null
            ? $"Recommended {label} for {instance.McVersion} ({instance.LoaderLine})."
            : $"Recommended {label}. Installing one creates a new instance.";

        try
        {
            var results = await _shell.State.Mods.SearchAsync(
                _source,
                _kind,
                "",
                mcVersion,
                loader,
                popular: true);
            if (generation != _searchGeneration) return;

            _results.Clear();
            foreach (var result in results) _results.Add(result);
            _shell.SetStatus($"{results.Count} recommended {label}");
            HintText.Text = results.Count == 0
                ? $"No recommended {label}. Type a name to search."
                : instance is not null
                    ? $"Recommended {label} for {instance.McVersion} ({instance.LoaderLine})."
                    : $"Recommended {label}. Installing one creates a new instance.";
        }
        catch (Exception error)
        {
            if (generation != _searchGeneration) return;
            _recommendedKey = null;
            _shell.SetStatus(error.Message, true);
            HintText.Text = $"Could not load recommendations: {error.Message}";
        }
        finally
        {
            if (generation == _searchGeneration) SearchButton.IsEnabled = CanSearch(instance);
        }
    }

    private async void OnOpenDetailClick(object? sender, RoutedEventArgs e)
    {
        if ((sender as Control)?.DataContext is not ModSearchResult result) return;
        var instance = Instance;
        if (instance is null && result.Kind != ModKind.Modpack) return;

        var generation = ++_detailGeneration;
        _detailResult = result;
        _detailInstanceId = instance?.Id;

        SearchPage.IsVisible = false;
        DetailPage.IsVisible = true;

        DetailInitial.Text = result.Initial;
        DetailName.Text = result.Name;
        DetailMeta.Text = result.MetaLine;
        DetailSummary.Text = result.Summary;
        DetailSideText.Text = result.SideLine;
        DetailSideBorder.IsVisible = result.HasSide;
        DetailDescription.Text = "Loading the description...";
        DetailFilesHint.Text = "VERSIONS";
        DetailNoFiles.IsVisible = false;
        _detailFiles.Clear();

        try
        {
            var details = await _shell.State.Mods.DetailsAsync(result.Source, result.ProjectId);
            if (generation != _detailGeneration) return;

            DetailDescription.Text = details.Description.Length > 0
                ? details.Description
                : details.Summary.Length > 0
                    ? details.Summary
                    : "No description.";

            if (!result.HasSide && details.HasSide)
            {
                DetailSideText.Text = details.SideLine;
                DetailSideBorder.IsVisible = true;
            }

            List<ModFile> files;
            if (result.Kind == ModKind.Modpack)
            {
                DetailFilesHint.Text = "PUBLISHED VERSIONS · INSTALLING ONE CREATES A NEW INSTANCE";
                files = await _shell.State.Mods.AllFilesAsync(result.Source, result.ProjectId);
                if (generation != _detailGeneration) return;
            }
            else
            {
                files = await _shell.State.Mods.FilesAsync(result.Source, result.ProjectId, instance!.McVersion, instance.Loader);
                if (generation != _detailGeneration) return;

                if (files.Count > 0)
                {
                    DetailFilesHint.Text = $"VERSIONS FOR {instance.McVersion.ToUpperInvariant()} · {instance.LoaderLine.ToUpperInvariant()}";
                }
                else
                {
                    DetailFilesHint.Text = "NO VERSION MATCHES THIS INSTANCE · ALL PUBLISHED VERSIONS";
                    files = await _shell.State.Mods.AllFilesAsync(result.Source, result.ProjectId);
                    if (generation != _detailGeneration) return;
                }
            }

            _detailFiles.Clear();
            foreach (var file in files) _detailFiles.Add(file);
            DetailNoFiles.IsVisible = files.Count == 0;
        }
        catch (Exception error)
        {
            if (generation != _detailGeneration) return;
            DetailDescription.Text = $"Could not load the details: {error.Message}";
        }
    }

    private void OnDetailBackClick(object? sender, RoutedEventArgs e)
    {
        CloseDetail();
    }

    private async void OnDetailInstallClick(object? sender, RoutedEventArgs e)
    {
        if ((sender as Control)?.DataContext is not ModFile file) return;
        if (_detailResult is null) return;
        if (_detailResult.Kind == ModKind.Modpack)
        {
            await InstallModpackFileAsync(_detailResult, file);
            return;
        }

        var instance = Instance;
        if (instance is null || instance.Id != _detailInstanceId) return;

        await InstallFileAsync(instance, _detailResult, file);
    }

    private async void OnInstallClick(object? sender, RoutedEventArgs e)
    {
        if ((sender as Control)?.DataContext is not ModSearchResult result) return;
        var instance = Instance;
        if (result.Kind == ModKind.Modpack)
        {
            await InstallModpackAsync(result);
            return;
        }

        if (instance is null) return;

        _shell.SetStatus($"Looking for a version of {result.Name}...");

        try
        {
            var files = await _shell.State.Mods.FilesAsync(result.Source, result.ProjectId, instance.McVersion, instance.Loader);
            if (files.Count == 0)
            {
                // No automatic match: tell the player and let them pick a version or abort.
                var all = await _shell.State.Mods.AllFilesAsync(result.Source, result.ProjectId);
                if (all.Count == 0)
                {
                    _shell.SetStatus($"{result.Name} has no published file", true);
                    return;
                }

                var message = $"Neptune cannot find the right version of {result.Name} automatically for {instance.McVersion} ({instance.LoaderLine}). " +
                              "Abort the install, or choose a version in the list below.";
                var picker = new VersionPickerDialog(result.Name, message, all);
                var picked = await picker.ShowDialog<ModFile?>(_shell);
                if (picked is null)
                {
                    _shell.SetStatus("Install aborted");
                    return;
                }

                await InstallFileAsync(instance, result, picked);
                return;
            }

            await InstallFileAsync(instance, result, files[0]);
        }
        catch (Exception error)
        {
            _shell.Report(error);
        }
    }

    private async Task InstallModpackAsync(ModSearchResult result)
    {
        _shell.SetStatus($"Looking for a version of {result.Name}...");

        try
        {
            var files = await _shell.State.Mods.AllFilesAsync(result.Source, result.ProjectId);
            if (files.Count == 0)
            {
                _shell.SetStatus($"{result.Name} has no published file", true);
                return;
            }

            await InstallModpackFileAsync(result, files[0]);
        }
        catch (Exception error)
        {
            _shell.Report(error);
        }
    }

    private async Task InstallModpackFileAsync(ModSearchResult result, ModFile file)
    {
        _shell.SetStatus($"Installing modpack {result.Name}...");

        try
        {
            var instance = await _shell.State.Mods.InstallModpackAsync(
                result,
                file,
                message => _shell.SetStatus(message));
            _shell.State.SelectedInstanceId = instance.Id;
            CloseDetail();
            _shell.ReloadAll();
            _shell.SetStatus($"Created {instance.Name} from modpack ({instance.McVersion} · {instance.LoaderLine})");
        }
        catch (Exception error)
        {
            _shell.Report(error);
            RefreshAvailability();
        }
    }

    private async Task InstallFileAsync(Instance instance, ModSearchResult result, ModFile file)
    {
        _shell.SetStatus($"Installing {result.Name} {file.VersionNumber}...");

        try
        {
            var before = instance.Mods.Count;
            var mods = await _shell.State.Mods.InstallAsync(instance.Id, result.Kind, result, file);
            _shell.ReloadAll();
            var added = Math.Max(0, mods.Count - before);
            var dependencyLine = added > 1 ? $" with {added - 1} dependency(ies)" : "";
            _shell.SetStatus($"{result.Name} {file.VersionNumber} installed{dependencyLine}");
        }
        catch (Exception error)
        {
            _shell.Report(error);
        }
    }

    private void OnRemoveClick(object? sender, RoutedEventArgs e)
    {
        if ((sender as Control)?.DataContext is not InstalledMod mod) return;
        var instance = Instance;
        if (instance is null) return;

        try
        {
            _shell.State.Mods.Uninstall(instance.Id, mod.FileName);
            _shell.ReloadAll();
            _shell.SetStatus($"{mod.Name} removed");
        }
        catch (Exception error)
        {
            _shell.Report(error);
        }
    }
}
