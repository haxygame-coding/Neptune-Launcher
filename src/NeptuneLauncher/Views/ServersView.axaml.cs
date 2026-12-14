using System.Collections.ObjectModel;
using Avalonia.Controls;
using Avalonia.Interactivity;

namespace Neptune.Views;

public partial class ServersView : UserControl, IView
{
    private readonly MainWindow _shell;
    private readonly ObservableCollection<ServerEntry> _servers = new();
    private readonly ObservableCollection<InstanceOption> _options = new();
    private string? _instanceId;
    private string? _loadedFor = "\0";

    public ServersView(MainWindow shell)
    {
        InitializeComponent();
        _shell = shell;
        List.ItemsSource = _servers;
        InstanceBox.ItemsSource = _options;
    }

    public void Activate()
    {
        var current = _instanceId ?? _shell.State.SelectedInstance?.Id ?? "";

        // The box keeps one collection: replacing ItemsSource drops items Avalonia still tracks.
        _options.Clear();
        _options.Add(new InstanceOption("", "No instance"));
        foreach (var instance in _shell.State.InstanceList)
        {
            _options.Add(new InstanceOption(instance.Id, instance.Name));
        }

        var selected = _options.FirstOrDefault(option => option.Id == current) ?? _options[0];
        InstanceBox.SelectedItem = selected;

        // Coming back to the screen keeps the rows that were not saved yet.
        if (selected.Id != _loadedFor) Load(selected);
    }

    private void OnInstanceChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (InstanceBox.SelectedItem is not InstanceOption option || option.Id == _loadedFor) return;
        Load(option);
    }

    private void Load(InstanceOption option)
    {
        _servers.Clear();
        _instanceId = option.Id.Length == 0 ? null : option.Id;
        _loadedFor = option.Id;

        if (_instanceId is null)
        {
            HintText.Text = "No instance selected";
            FootText.Text = "Pick an instance to edit the list it writes to servers.dat.";
            AddButton.IsEnabled = false;
            SaveButton.IsEnabled = false;
            return;
        }

        foreach (var server in _shell.State.Servers.Load(_instanceId)) _servers.Add(server);
        HintText.Text = $"{option.Name} · {_servers.Count} server(s)";
        FootText.Text = "Saved to servers.dat in the instance folder. Restart the game to see the list.";
        AddButton.IsEnabled = true;
        SaveButton.IsEnabled = true;
    }

    private void OnAddClick(object? sender, RoutedEventArgs e)
    {
        if (_instanceId is null) return;
        _servers.Add(new ServerEntry { Name = "", Ip = "" });
        HintText.Text = $"{_servers.Count} server(s)";
    }

    private async void OnPlayClick(object? sender, RoutedEventArgs e)
    {
        if ((sender as Control)?.DataContext is not ServerEntry server) return;
        if (_instanceId is null) return;

        if (server.Ip.Trim().Length == 0)
        {
            _shell.SetStatus("Fill in the server address first", true);
            return;
        }

        try
        {
            // The game reads servers.dat, so the rows on screen go to disk before joining.
            var saved = _shell.State.Servers.Save(_instanceId, _servers);
            _servers.Clear();
            foreach (var entry in saved) _servers.Add(entry);

            _shell.State.SelectedInstanceId = _instanceId;
            _shell.ReloadAll();
        }
        catch (Exception error)
        {
            _shell.Report(error);
            return;
        }

        await _shell.LaunchSelectedAsync(server);
    }

    private async void OnRemoveClick(object? sender, RoutedEventArgs e)
    {
        if ((sender as Control)?.DataContext is not ServerEntry server) return;

        var name = server.Name.Length > 0 ? server.Name : server.Ip;
        var confirm = new ConfirmDialog(
            "Remove server",
            $"Remove {name} from this list? Save the list afterwards to update servers.dat.",
            "Remove");
        if (!await confirm.ShowDialog<bool>(_shell)) return;

        _servers.Remove(server);
        HintText.Text = $"{_servers.Count} server(s)";
    }

    private void OnSaveClick(object? sender, RoutedEventArgs e)
    {
        if (_instanceId is null) return;

        try
        {
            var saved = _shell.State.Servers.Save(_instanceId, _servers);
            _servers.Clear();
            foreach (var server in saved) _servers.Add(server);
            HintText.Text = $"{saved.Count} server(s)";
            _shell.SetStatus($"{saved.Count} server(s) saved to servers.dat");
        }
        catch (Exception error)
        {
            _shell.Report(error);
        }
    }
}

/// <summary>The instance selector of the servers screen; an empty id means no instance.</summary>
public sealed record InstanceOption(string Id, string Name)
{
    public override string ToString() => Name;
}
