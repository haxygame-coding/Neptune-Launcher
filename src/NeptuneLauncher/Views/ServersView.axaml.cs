using System.Collections.ObjectModel;
using Avalonia.Controls;
using Avalonia.Interactivity;

namespace Neptune.Views;

public partial class ServersView : UserControl, IView
{
    private readonly MainWindow _shell;
    private readonly ObservableCollection<ServerEntry> _servers = new();
    private string? _loadedFor;

    public ServersView(MainWindow shell)
    {
        InitializeComponent();
        _shell = shell;
        List.ItemsSource = _servers;
    }

    public void Activate()
    {
        var instance = _shell.State.SelectedInstance;
        if (instance is null)
        {
            HintText.Text = "Create an instance first.";
            _servers.Clear();
            _loadedFor = null;
            return;
        }

        if (_loadedFor == instance.Id) return;

        _servers.Clear();
        foreach (var server in _shell.State.Servers.Load(instance.Id)) _servers.Add(server);
        _loadedFor = instance.Id;
        HintText.Text = instance.Name;
    }

    private void OnAddClick(object? sender, RoutedEventArgs e)
    {
        if (_shell.State.SelectedInstance is null) return;
        _servers.Add(new ServerEntry { Name = "", Ip = "" });
    }

    private void OnRemoveClick(object? sender, RoutedEventArgs e)
    {
        if ((sender as Control)?.DataContext is not ServerEntry server) return;
        _servers.Remove(server);
    }

    private void OnSaveClick(object? sender, RoutedEventArgs e)
    {
        var instance = _shell.State.SelectedInstance;
        if (instance is null) return;

        try
        {
            var saved = _shell.State.Servers.Save(instance.Id, _servers);
            _servers.Clear();
            foreach (var server in saved) _servers.Add(server);
            _shell.SetStatus($"{saved.Count} server(s) saved to servers.dat");
        }
        catch (Exception error)
        {
            _shell.Report(error);
        }
    }
}
