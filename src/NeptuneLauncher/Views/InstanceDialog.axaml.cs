using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;

namespace Neptune.Views;

public partial class InstanceDialog : Window
{
    private static readonly Loader[] Loaders = { Loader.Vanilla, Loader.Fabric, Loader.Forge, Loader.NeoForge };

    private readonly AppState _state;
    private List<McVersion> _versions = new();
    private List<string> _loaders = new();
    private string? _templateLoaderVersion;
    private bool _initializing;
    private int _loadGeneration;

    public InstanceDialog()
    {
        InitializeComponent();
        _state = new AppState();
    }

    public InstanceDialog(AppState state)
    {
        InitializeComponent();
        _state = state;

        TemplateBox.ItemsSource = new List<Template> { new() { Id = "", Name = Loc.T("Dlg_NoTemplate") } }
            .Concat(state.TemplateList)
            .ToList();
        TemplateBox.SelectedIndex = 0;

        LoaderBox.ItemsSource = Loaders.Select(loader => loader.ToString().ToLowerInvariant()).ToList();
        LoaderBox.SelectedIndex = 0;
        MemoryBox.Watermark = Loc.F("Detail_MemoryDefault", state.Settings.Current.MemoryMb);

        Opened += async (_, _) => await LoadVersionsAsync();
    }

    private async Task LoadVersionsAsync()
    {
        try
        {
            HintText.Text = Loc.T("Dlg_LoadingVersions");
            _versions = (await _state.Mojang.ListVersionsAsync())
                .Where(version => version.Type == "release")
                .ToList();

            _initializing = true;
            VersionBox.ItemsSource = _versions;
            VersionBox.SelectedIndex = 0;
            _initializing = false;

            CreateButton.IsEnabled = true;
            HintText.Text = Loc.F("Dlg_ReleaseVersions", _versions.Count);
        }
        catch (Exception error)
        {
            HintText.Text = Loc.F("Dlg_VersionsFailed", error.Message);
        }
    }

    private Loader SelectedLoader => LoaderBox.SelectedIndex >= 0 && LoaderBox.SelectedIndex < Loaders.Length
        ? Loaders[LoaderBox.SelectedIndex]
        : Loader.Vanilla;

    private async void OnVersionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_initializing || !this.IsLoaded) return;

        var loader = SelectedLoader;
        LoaderVersionPanel.IsVisible = loader != Loader.Vanilla;

        // A new choice makes the old build list unusable at once, even before the new list arrives.
        var generation = ++_loadGeneration;
        _loaders = new List<string>();
        LoaderVersionBox.ItemsSource = null;

        if (loader == Loader.Vanilla)
        {
            HintText.Text = "";
            return;
        }

        var version = (VersionBox.SelectedItem as McVersion)?.Id ?? "";
        var name = loader == Loader.Fabric ? "Fabric" : ForgeClient.Name(loader);

        try
        {
            HintText.Text = Loc.F("Dlg_LoadingBuilds", name);
            var loaders = loader == Loader.Fabric
                ? await _state.Fabric.ListLoadersAsync(version)
                : await _state.Forge.ListLoadersAsync(loader, version);

            // A slow answer for an older choice must not overwrite the current choice.
            if (generation != _loadGeneration) return;

            _loaders = loaders;
            LoaderVersionBox.ItemsSource = _loaders;
            LoaderVersionBox.SelectedIndex = _loaders.Count > 0 ? 0 : -1;
            if (_templateLoaderVersion is { Length: > 0 } preferred && _loaders.Contains(preferred))
            {
                LoaderVersionBox.SelectedItem = preferred;
            }

            _templateLoaderVersion = null;
            HintText.Text = _loaders.Count == 0
                ? Loc.F("Dlg_NoBuild", name, version)
                : Loc.F("Dlg_BuildsCount", _loaders.Count, name, version);
        }
        catch (Exception error)
        {
            if (generation != _loadGeneration) return;
            HintText.Text = Loc.F("Dlg_BuildsFailed", name, error.Message);
        }
    }

    private void OnTemplateChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (TemplateBox.SelectedItem is not Template template || template.Id.Length == 0) return;

        _initializing = true;
        if (_versions.Count > 0)
        {
            var match = _versions.FirstOrDefault(version => version.Id == template.McVersion);
            if (match is not null) VersionBox.SelectedItem = match;
        }

        _templateLoaderVersion = template.LoaderVersionOf;
        LoaderBox.SelectedIndex = Array.IndexOf(Loaders, template.Loader);
        _initializing = false;

        OnVersionChanged(sender, e);
    }

    private void OnCreateClick(object? sender, RoutedEventArgs e)
    {
        var name = NameBox.Text?.Trim() ?? "";
        if (name.Length == 0)
        {
            HintText.Text = Loc.T("Dlg_GiveName");
            return;
        }

        var version = (VersionBox.SelectedItem as McVersion)?.Id ?? "";
        if (version.Length == 0)
        {
            HintText.Text = Loc.T("Dlg_PickMcVersion");
            return;
        }

        var loader = SelectedLoader;
        var loaderVersion = loader == Loader.Vanilla ? null : LoaderVersionBox.SelectedItem as string;
        if (loader != Loader.Vanilla && string.IsNullOrEmpty(loaderVersion))
        {
            HintText.Text = Loc.F("Dlg_NoBuildPick", loader == Loader.Fabric ? "Fabric" : ForgeClient.Name(loader), version);
            return;
        }

        int? memory = null;
        var memoryText = MemoryBox.Text?.Trim() ?? "";
        if (memoryText.Length > 0)
        {
            if (!int.TryParse(memoryText, out var parsed) || parsed < 512)
            {
                HintText.Text = Loc.T("Detail_MemoryInvalid");
                return;
            }

            memory = parsed;
        }

        var templateId = (TemplateBox.SelectedItem as Template)?.Id;

        Dispatcher.UIThread.Post(() => Close(new CreateInstanceRequest(
            name,
            version,
            loader,
            loaderVersion,
            string.IsNullOrEmpty(templateId) ? null : templateId,
            memory)));
    }

    private void OnCancelClick(object? sender, RoutedEventArgs e) => Close(null);
}
