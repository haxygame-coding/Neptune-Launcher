using System.Collections.ObjectModel;
using Avalonia.Controls;
using Avalonia.Interactivity;

namespace Neptune.Views;

public partial class InstancesView : UserControl, IView
{
    private readonly MainWindow _shell;
    private readonly ObservableCollection<Instance> _instances = new();
    private readonly InstanceDetailView _detailView;
    private string? _detailId;

    public InstancesView(MainWindow shell)
    {
        InitializeComponent();
        _shell = shell;
        List.ItemsSource = _instances;

        _detailView = new InstanceDetailView(shell);
        _detailView.BackRequested += OnDetailBack;
        DetailHost.Content = _detailView;
    }

    public void Activate()
    {
        var instances = _shell.State.InstanceList;

        // The list keeps one collection: replacing ItemsSource drops rows Avalonia still tracks.
        _instances.Clear();
        foreach (var instance in instances) _instances.Add(instance);

        CountText.Text = Loc.F("Inst_Count", instances.Count);
        EmptyBox.IsVisible = instances.Count == 0;

        if (_detailId is not null)
        {
            var detail = instances.FirstOrDefault(instance => instance.Id == _detailId);
            if (detail is not null)
            {
                ListPage.IsVisible = false;
                DetailHost.IsVisible = true;
                _detailView.Show(detail);
                return;
            }

            _detailId = null;
        }

        ShowList();
    }

    private void ShowList()
    {
        DetailHost.IsVisible = false;
        ListPage.IsVisible = true;
    }

    private void OnDetailBack()
    {
        _detailId = null;
        ShowList();
    }

    private void OnRefreshClick(object? sender, RoutedEventArgs e)
    {
        _shell.ReloadAll();
    }

    private void OnOpenDetailClick(object? sender, RoutedEventArgs e)
    {
        if ((sender as Control)?.DataContext is not Instance instance) return;

        _detailId = instance.Id;
        _shell.State.SelectedInstanceId = instance.Id;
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

        _shell.SetStatus(Loc.F("Inst_Creating", request.Name));

        try
        {
            var instance = await _shell.State.Instances.CreateAsync(
                request.Name,
                request.McVersion,
                request.Loader,
                request.LoaderVersion,
                request.TemplateId,
                request.MemoryMb);
            _detailId = null;
            _shell.State.SelectedInstanceId = instance.Id;
            _shell.ReloadAll();
            _shell.SetStatus(Loc.F("Inst_Created", instance.Name));
        }
        catch (Exception error)
        {
            _shell.Report(error);
        }
    }

    private async void OnPlayClick(object? sender, RoutedEventArgs e)
    {
        if ((sender as Control)?.DataContext is not Instance instance) return;

        _detailId = null;
        _shell.State.SelectedInstanceId = instance.Id;
        _shell.ReloadAll();
        await _shell.LaunchSelectedAsync();
    }
}

public sealed record CreateInstanceRequest(
    string Name,
    string McVersion,
    Loader Loader,
    string? LoaderVersion,
    string? TemplateId,
    int? MemoryMb = null);
