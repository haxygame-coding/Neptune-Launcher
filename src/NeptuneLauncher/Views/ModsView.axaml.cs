using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace Neptune.Views;

public partial class ModsView : UserControl, IView
{
    private readonly MainWindow _shell;
    private List<ModSearchResult> _results = new();

    public ModsView(MainWindow shell)
    {
        InitializeComponent();
        _shell = shell;

        SourceBox.ItemsSource = new List<string> { "Modrinth", "CurseForge" };
        SourceBox.SelectedIndex = 0;
        SourceBox.Width = 130;
    }

    private Instance? Instance => _shell.State.SelectedInstance;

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
        HintText.Text = $"Results are filtered for {instance.McVersion} and {instance.Loader.ToString().ToLowerInvariant()}. CurseForge needs an API key in Settings.";
        InstalledTitle.Text = $"INSTALLED IN {instance.Name.ToUpperInvariant()}";
        Installed.ItemsSource = instance.Mods;
    }

    private ModSource Source => SourceBox.SelectedIndex == 1 ? ModSource.CurseForge : ModSource.Modrinth;

    private void OnSourceChanged(object? sender, SelectionChangedEventArgs e)
    {
        // Selection only affects the next search.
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
            _results = await _shell.State.Mods.SearchAsync(
                Source,
                QueryBox.Text?.Trim() ?? "",
                instance.McVersion,
                instance.Loader);

            Results.ItemsSource = _results;
            _shell.SetStatus($"{_results.Count} result(s)");
            HintText.Text = _results.Count == 0 ? "No result. Check the name, the version or the loader." : HintText.Text;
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
