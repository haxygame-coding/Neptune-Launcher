using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace Neptune.Views;

public partial class ModsView : UserControl, IView
{
    private readonly MainWindow _shell;
    private ModSource _source = ModSource.Modrinth;

    public ModsView(MainWindow shell)
    {
        InitializeComponent();
        _shell = shell;
        UpdateSegments();
    }

    private Instance? Instance => _shell.State.SelectedInstance;

    private void UpdateSegments()
    {
        SegModrinth.Classes.Set("active", _source == ModSource.Modrinth);
        SegCurse.Classes.Set("active", _source == ModSource.CurseForge);
    }

    public void Activate()
    {
        var instance = Instance;
        if (instance is null)
        {
            HintText.Text = "Create an instance first, then search for mods.";
            InstalledTitle.Text = "INSTALLED";
            Installed.ItemsSource = null;
            Results.ItemsSource = null;
            SearchButton.IsEnabled = false;
            return;
        }

        SearchButton.IsEnabled = true;
        var loader = instance.Loader == Loader.Fabric ? "Fabric" : "vanilla";
        HintText.Text = $"Results match {instance.McVersion} and {loader}. CurseForge needs an API key in Settings.";
        InstalledTitle.Text = $"INSTALLED IN {instance.Name.ToUpperInvariant()}";
        Installed.ItemsSource = instance.Mods;
    }

    private void OnSourceClick(object? sender, RoutedEventArgs e)
    {
        _source = ReferenceEquals(sender, SegCurse) ? ModSource.CurseForge : ModSource.Modrinth;
        UpdateSegments();
    }

    private void OnQueryKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) OnSearchClick(sender, new RoutedEventArgs());
    }

    private async void OnSearchClick(object? sender, RoutedEventArgs e)
    {
        var instance = Instance;
        if (instance is null) return;

        SearchButton.IsEnabled = false;
        _shell.SetStatus("Searching mods...");

        try
        {
            var results = await _shell.State.Mods.SearchAsync(
                _source,
                QueryBox.Text?.Trim() ?? "",
                instance.McVersion,
                instance.Loader);

            Results.ItemsSource = results;
            _shell.SetStatus($"{results.Count} result(s)");
            HintText.Text = results.Count == 0
                ? "No result. Check the name, the version or the loader."
                : $"{results.Count} result(s) for {instance.McVersion} ({instance.Loader.ToString().ToLowerInvariant()}).";
        }
        catch (Exception error)
        {
            _shell.Report(error);
            HintText.Text = error.Message;
        }
        finally
        {
            SearchButton.IsEnabled = true;
        }
    }

    private async void OnInstallClick(object? sender, RoutedEventArgs e)
    {
        if ((sender as Control)?.DataContext is not ModSearchResult result) return;
        var instance = Instance;
        if (instance is null) return;

        _shell.SetStatus($"Installing {result.Name}...");

        try
        {
            var files = await _shell.State.Mods.FilesAsync(result.Source, result.ProjectId, instance.McVersion, instance.Loader);
            if (files.Count == 0) throw new InvalidOperationException($"No file for {instance.McVersion} with this loader.");

            var file = files[0];
            await _shell.State.Mods.InstallAsync(instance.Id, result, file);

            _shell.ReloadAll();
            _shell.SetStatus($"{result.Name} {file.VersionNumber} installed");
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
