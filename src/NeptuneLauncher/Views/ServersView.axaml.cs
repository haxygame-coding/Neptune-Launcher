using System.Collections.ObjectModel;
using Avalonia.Controls;
using Avalonia.Interactivity;

namespace Neptune.Views;

public partial class ServersView : UserControl, IView
{
    private readonly MainWindow _shell;
    private readonly ObservableCollection<ServerListRow> _rows = new();

    public ServersView(MainWindow shell)
    {
        InitializeComponent();
        _shell = shell;
        List.ItemsSource = _rows;
    }

    public void Activate() => Load();

    private void Load()
    {
        _rows.Clear();
        foreach (var instance in _shell.State.InstanceList)
        {
            foreach (var server in _shell.State.Servers.Load(instance.Id))
            {
                _rows.Add(new ServerListRow
                {
                    InstanceId = instance.Id,
                    InstanceName = instance.Name,
                    Name = server.Name,
                    Ip = server.Ip
                });
            }
        }

        UpdateHint();
    }

    private void UpdateHint()
    {
        var instances = _shell.State.InstanceList.Count;
        AddButton.IsEnabled = instances > 0;
        SaveButton.IsEnabled = instances > 0;
        HintText.Text = instances == 0 ? "Create an instance first." : $"{_rows.Count} server(s)";
    }

    /// <summary>Writes every instance list; an instance with no row left gets an empty list.</summary>
    private void SaveAll()
    {
        foreach (var instance in _shell.State.InstanceList)
        {
            var entries = _rows
                .Where(row => row.InstanceId == instance.Id)
                .Select(row => new ServerEntry { Name = row.Name, Ip = row.Ip })
                .ToList();
            _shell.State.Servers.Save(instance.Id, entries);
        }
    }

    private async void OnAddClick(object? sender, RoutedEventArgs e)
    {
        AddServerRequest? request;
        try
        {
            var dialog = new AddServerDialog(_shell.State, _shell.State.SelectedInstance?.Id);
            request = await dialog.ShowDialog<AddServerRequest?>(_shell);
        }
        catch (Exception error)
        {
            _shell.Report(error);
            return;
        }

        if (request is null) return;

        var instance = _shell.State.InstanceList.FirstOrDefault(candidate => candidate.Id == request.InstanceId);
        if (instance is null)
        {
            _shell.SetStatus("That instance no longer exists", true);
            return;
        }

        _rows.Add(new ServerListRow
        {
            InstanceId = instance.Id,
            InstanceName = instance.Name,
            Name = request.Name,
            Ip = request.Ip
        });

        try
        {
            SaveAll();
            UpdateHint();
            _shell.SetStatus($"Server {(request.Name.Length > 0 ? request.Name : request.Ip)} added to {instance.Name}");
        }
        catch (Exception error)
        {
            _shell.Report(error);
        }
    }

    private async void OnPlayClick(object? sender, RoutedEventArgs e)
    {
        if ((sender as Control)?.DataContext is not ServerListRow row) return;

        var address = row.Ip.Trim();
        if (address.Length == 0)
        {
            _shell.SetStatus("Fill in the server address first", true);
            return;
        }

        var instance = _shell.State.InstanceList.FirstOrDefault(candidate => candidate.Id == row.InstanceId);
        if (instance is null)
        {
            _shell.SetStatus("The instance of that server no longer exists", true);
            return;
        }

        try
        {
            // The game reads servers.dat, so the edited rows go to disk before joining.
            SaveAll();
            _shell.State.SelectedInstanceId = instance.Id;
            _shell.ReloadAll();
        }
        catch (Exception error)
        {
            _shell.Report(error);
            return;
        }

        var target = new ServerEntry { Name = row.Name, Ip = address };
        await _shell.LaunchSelectedAsync(target);
    }

    private async void OnRemoveClick(object? sender, RoutedEventArgs e)
    {
        if ((sender as Control)?.DataContext is not ServerListRow row) return;

        var name = row.Name.Length > 0 ? row.Name : row.Ip;
        var confirm = new ConfirmDialog(
            "Remove server",
            $"Remove {name} from {row.InstanceName}? The list is saved right away.",
            "Remove");
        if (!await confirm.ShowDialog<bool>(_shell)) return;

        _rows.Remove(row);
        try
        {
            SaveAll();
            UpdateHint();
            _shell.SetStatus($"{name} removed");
        }
        catch (Exception error)
        {
            _shell.Report(error);
        }
    }

    private void OnSaveClick(object? sender, RoutedEventArgs e)
    {
        try
        {
            SaveAll();
            _shell.SetStatus($"{_rows.Count} server(s) saved to servers.dat");
        }
        catch (Exception error)
        {
            _shell.Report(error);
        }
    }
}

/// <summary>One row of the servers screen: a server and the instance it belongs to.</summary>
public sealed class ServerListRow
{
    public string InstanceId { get; init; } = "";
    public string InstanceName { get; init; } = "";
    public string Name { get; set; } = "";
    public string Ip { get; set; } = "";
}
