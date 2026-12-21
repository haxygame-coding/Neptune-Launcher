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
        HintText.Text = instances == 0 ? Loc.T("Srv_CreateFirst") : Loc.F("Srv_Count", _rows.Count);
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
            _shell.SetStatus(Loc.T("Srv_InstanceGone"), true);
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
            _shell.SetStatus(Loc.F("Srv_Added", request.Name.Length > 0 ? request.Name : request.Ip, instance.Name));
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
            _shell.SetStatus(Loc.T("Srv_FillAddress"), true);
            return;
        }

        var instance = _shell.State.InstanceList.FirstOrDefault(candidate => candidate.Id == row.InstanceId);
        if (instance is null)
        {
            _shell.SetStatus(Loc.T("Srv_InstanceGone2"), true);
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
            Loc.T("Srv_RemoveTitle"),
            Loc.F("Srv_RemoveMsg", name, row.InstanceName),
            Loc.T("Srv_RemoveBtn"));
        if (!await confirm.ShowDialog<bool>(_shell)) return;

        _rows.Remove(row);
        try
        {
            SaveAll();
            UpdateHint();
            _shell.SetStatus(Loc.F("Srv_Removed", name));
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
            _shell.SetStatus(Loc.F("Srv_Saved", _rows.Count));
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
