using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;

namespace Neptune.Views;

public partial class InstanceDialog : Window
{
    private readonly AppState _state;
    private List<McVersion> _versions = new();
    private List<string> _loaders = new();
    private bool _loading;

    public InstanceDialog()
    {
        InitializeComponent();
        _state = new AppState();
    }

    public InstanceDialog(AppState state)
    {
        InitializeComponent();
        _state = state;

        TemplateBox.ItemsSource = new List<Template> { new() { Id = "", Name = "No template" } }
            .Concat(state.TemplateList)
            .ToList();
        TemplateBox.SelectedIndex = 0;

        LoaderBox.ItemsSource = new List<string> { "vanilla", "fabric" };
        LoaderBox.SelectedIndex = 0;

        Opened += async (_, _) => await LoadVersionsAsync();
    }

    private async Task LoadVersionsAsync()
    {
        try
        {
            HintText.Text = "Loading the version list...";
            _versions = (await _state.Mojang.ListVersionsAsync())
                .Where(version => version.Type == "release")
                .ToList();

            VersionBox.ItemsSource = _versions;
            VersionBox.SelectedIndex = 0;
            HintText.Text = $"{_versions.Count} release versions";
            CreateButton.IsEnabled = true;
        }
        catch (Exception error)
        {
            HintText.Text = $"Could not load the versions: {error.Message}";
        }
    }

    private async void OnVersionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_loading || !this.IsLoaded) return;

        var fabric = LoaderBox.SelectedIndex == 1;
        FabricPanel.IsVisible = fabric;
        if (!fabric) return;

        _loading = true;
        try
        {
            HintText.Text = "Loading Fabric loaders...";
            var version = (VersionBox.SelectedItem as McVersion)?.Id ?? "";
            _loaders = await _state.Fabric.ListLoadersAsync(version);
            FabricBox.ItemsSource = _loaders;
            FabricBox.SelectedIndex = 0;
            HintText.Text = $"{_loaders.Count} Fabric loader(s)";
        }
        catch (Exception error)
        {
            HintText.Text = $"Could not load Fabric loaders: {error.Message}";
        }
        finally
        {
            _loading = false;
        }
    }

    private void OnTemplateChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (TemplateBox.SelectedItem is not Template template || template.Id.Length == 0) return;

        if (_versions.Count > 0)
        {
            var match = _versions.FirstOrDefault(version => version.Id == template.McVersion);
            if (match is not null) VersionBox.SelectedItem = match;
        }

        LoaderBox.SelectedIndex = template.Loader == Loader.Fabric ? 1 : 0;
    }

    private void OnCreateClick(object? sender, RoutedEventArgs e)
    {
        var name = NameBox.Text?.Trim() ?? "";
        if (name.Length == 0)
        {
            HintText.Text = "Give the instance a name.";
            return;
        }

        var version = (VersionBox.SelectedItem as McVersion)?.Id ?? "";
        if (version.Length == 0)
        {
            HintText.Text = "Pick a Minecraft version.";
            return;
        }

        var loader = LoaderBox.SelectedIndex == 1 ? Loader.Fabric : Loader.Vanilla;
        var fabricLoader = loader == Loader.Fabric ? FabricBox.SelectedItem as string : null;
        var templateId = (TemplateBox.SelectedItem as Template)?.Id;

        Dispatcher.UIThread.Post(() => Close(new CreateInstanceRequest(
            name,
            version,
            loader,
            fabricLoader,
            string.IsNullOrEmpty(templateId) ? null : templateId)));
    }

    private void OnCancelClick(object? sender, RoutedEventArgs e) => Close(null);
}
