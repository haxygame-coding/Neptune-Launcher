using System.Collections.ObjectModel;
using System.Reflection;
using Avalonia.Controls;
using Avalonia.Interactivity;

namespace Neptune.Views;

public partial class HomeView : UserControl, IView
{
    private readonly MainWindow _shell;
    private readonly ObservableCollection<InstanceRow> _instances = new();
    private readonly ObservableCollection<ServerRow> _servers = new();
    private string _version = "";

    public HomeView(MainWindow shell)
    {
        InitializeComponent();
        _shell = shell;
        InstanceList.ItemsSource = _instances;
        ServerList.ItemsSource = _servers;
    }

    public void Activate()
    {
        _version = (typeof(HomeView).Assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "")
            .Split('+')[0];

        ShowNotes();

        var running = _shell.State.Launcher.IsRunning || _shell.State.Launcher.IsLaunching;

        _instances.Clear();
        foreach (var instance in _shell.State.InstanceList
                     .Where(instance => instance.LastPlayed is not null)
                     .Take(6))
        {
            _instances.Add(new InstanceRow(
                instance.Id,
                instance.Name,
                instance.VersionLine,
                instance.Initial,
                RecentStore.Ago(instance.LastPlayed!.Value),
                !running));
        }

        NoInstances.IsVisible = _instances.Count == 0;

        _servers.Clear();
        foreach (var entry in _shell.State.Recents.Load())
        {
            var instance = _shell.State.InstanceList.FirstOrDefault(candidate => candidate.Id == entry.InstanceId);
            if (instance is null) continue;

            _servers.Add(new ServerRow(
                instance.Id,
                entry.Name,
                entry.Ip,
                $"{entry.Ip} · {instance.Name} · {RecentStore.Ago(entry.LastPlayed)}",
                !running));
        }

        NoServers.IsVisible = _servers.Count == 0;
    }

    private void ShowNotes()
    {
        var notes = ReleaseNotes.For(_version);
        var seen = string.Equals(_shell.State.Settings.Current.NotesSeenVersion, _version, StringComparison.OrdinalIgnoreCase);

        NotesBanner.IsVisible = notes is not null && !seen;
        if (notes is null) return;

        NotesTitle.Text = $"What's new in {notes.Version}";
        NotesHeadline.Text = notes.Headline;
        NotesList.ItemsSource = notes.Items;
    }

    private void OnDismissNotes(object? sender, RoutedEventArgs e)
    {
        NotesBanner.IsVisible = false;

        try
        {
            _shell.State.Settings.Update(settings => settings.NotesSeenVersion = _version);
        }
        catch (Exception error)
        {
            _shell.Report(error);
        }
    }

    private async void OnPlayInstanceClick(object? sender, RoutedEventArgs e)
    {
        if ((sender as Control)?.DataContext is not InstanceRow row) return;

        var instance = _shell.State.InstanceList.FirstOrDefault(candidate => candidate.Id == row.Id);
        if (instance is null)
        {
            _shell.ReloadAll();
            _shell.SetStatus("That instance no longer exists", true);
            return;
        }

        _shell.State.SelectedInstanceId = instance.Id;
        _shell.ReloadAll();
        await _shell.LaunchSelectedAsync();
    }

    private async void OnPlayServerClick(object? sender, RoutedEventArgs e)
    {
        if ((sender as Control)?.DataContext is not ServerRow row) return;

        var instance = _shell.State.InstanceList.FirstOrDefault(candidate => candidate.Id == row.InstanceId);
        if (instance is null)
        {
            _shell.ReloadAll();
            _shell.SetStatus("The instance of that server no longer exists", true);
            return;
        }

        _shell.State.SelectedInstanceId = instance.Id;
        _shell.ReloadAll();
        await _shell.LaunchSelectedAsync(new ServerEntry { Name = row.Name, Ip = row.Ip });
    }
}

/// <summary>One card of the Home screen: the instance and when it was last started.</summary>
public sealed record InstanceRow(string Id, string Name, string VersionLine, string Initial, string Ago, bool CanPlay);

public sealed record ServerRow(string InstanceId, string Name, string Ip, string Detail, bool CanPlay);
