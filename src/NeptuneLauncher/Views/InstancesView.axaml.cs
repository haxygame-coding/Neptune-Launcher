using System.Collections.ObjectModel;
using Avalonia.Controls;
using Avalonia.Interactivity;

namespace Neptune.Views;

public partial class InstancesView : UserControl, IView
{
    private readonly MainWindow _shell;
    private readonly ObservableCollection<Instance> _instances = new();

    public InstancesView(MainWindow shell)
    {
        InitializeComponent();
        _shell = shell;
        List.ItemsSource = _instances;
    }

    public void Activate()
    {
        var instances = _shell.State.InstanceList;

        // The list keeps one collection: replacing ItemsSource drops rows Avalonia still tracks.
        _instances.Clear();
        foreach (var instance in instances) _instances.Add(instance);

        CountText.Text = $"{instances.Count} instance(s)";
        EmptyBox.IsVisible = instances.Count == 0;
    }

    private void OnRefreshClick(object? sender, RoutedEventArgs e)
    {
        _shell.ReloadAll();
    }

    private async void OnCreateClick(object? sender, RoutedEventArgs e)
    {
        CreateInstanceRequest? request;
        try
        {
            request = await new InstanceDialog(_shell.State).ShowDialog<CreateInstanceRequest?>(_shell);
        }
        catch (Exception error)
        {
            _shell.Report(error);
            return;
        }

        if (request is null) return;

        _shell.SetStatus($"Creating {request.Name}");

        try
        {
            var instance = await _shell.State.Instances.CreateAsync(
                request.Name,
                request.McVersion,
                request.Loader,
                request.LoaderVersion,
                request.TemplateId);
            _shell.State.SelectedInstanceId = instance.Id;
            _shell.ReloadAll();
            _shell.SetStatus($"Created {instance.Name}");
        }
        catch (Exception error)
        {
            _shell.Report(error);
        }
    }

    private async void OnPlayClick(object? sender, RoutedEventArgs e)
    {
        if ((sender as Control)?.DataContext is not Instance instance) return;

        _shell.State.SelectedInstanceId = instance.Id;
        _shell.ReloadAll();
        await _shell.LaunchSelectedAsync();
    }

    private void OnSelectClick(object? sender, RoutedEventArgs e)
    {
        if ((sender as Control)?.DataContext is not Instance instance) return;
        _shell.State.SelectedInstanceId = instance.Id;
        _shell.ReloadAll();
    }

    private async void OnJavaClick(object? sender, RoutedEventArgs e)
    {
        if ((sender as Control)?.DataContext is not Instance instance) return;

        string? javaPath;
        try
        {
            var dialog = new InstanceJavaDialog(instance, _shell.State.Settings);
            javaPath = await dialog.ShowDialog<string?>(_shell);
        }
        catch (Exception error)
        {
            _shell.Report(error);
            return;
        }

        if (javaPath is null) return;

        instance.JavaPath = javaPath.Length == 0 ? null : javaPath;
        _shell.State.Instances.Save(instance);
        _shell.ReloadAll();
        _shell.SetStatus(javaPath.Length == 0 ? "This instance uses the Java from Settings" : $"Java set to {javaPath}");
    }

    private void OnFolderClick(object? sender, RoutedEventArgs e)
    {
        if ((sender as Control)?.DataContext is not Instance instance) return;
        MainWindow.OpenFolder(_shell.State.Paths.InstanceDir(instance.Id));
    }

    private async void OnDeleteClick(object? sender, RoutedEventArgs e)
    {
        if ((sender as Control)?.DataContext is not Instance instance) return;

        var confirm = new ConfirmDialog(
            "Delete instance",
            $"Delete {instance.Name} and its folder? Mods, worlds, packs and screenshots in it are removed.",
            "Delete instance");
        if (!await confirm.ShowDialog<bool>(_shell)) return;

        _shell.State.Instances.Remove(instance.Id, deleteFiles: true);
        _shell.ReloadAll();
        _shell.SetStatus($"Deleted {instance.Name}");
    }
}

public sealed record CreateInstanceRequest(
    string Name,
    string McVersion,
    Loader Loader,
    string? LoaderVersion,
    string? TemplateId);
