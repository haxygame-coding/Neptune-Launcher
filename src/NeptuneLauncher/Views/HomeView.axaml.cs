using System.Collections.ObjectModel;
using System.Reflection;
using Avalonia.Controls;
using Avalonia.Interactivity;

namespace Neptune.Views;

public partial class HomeView : UserControl, IView
{
    private readonly MainWindow _shell;
    private readonly ObservableCollection<InstanceRow> _instances = new();
    private readonly ObservableCollection<InstanceRow> _moreInstances = new();
    private readonly ObservableCollection<ServerRow> _servers = new();
    private readonly InstanceDetailView _detailView;
    private string _version = "";
    private string? _detailId;

    public HomeView(MainWindow shell)
    {
        InitializeComponent();
        _shell = shell;
        InstanceList.ItemsSource = _moreInstances;
        ServerList.ItemsSource = _servers;

        _detailView = new InstanceDetailView(shell);
        _detailView.BackRequested += OnDetailBack;
        DetailHost.Content = _detailView;
    }

    public void Activate()
    {
        _version = (typeof(HomeView).Assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "")
            .Split('+')[0];

        ShowNotes();
        DevWarningBanner.IsVisible = LauncherContent.ShowDevelopmentWarning;
        DevWarningTitle.Text = Loc.T("DevWarning_Title");
        DevWarningHeadline.Text = Loc.T("DevWarning_Headline");
        DevWarningText.Text = Loc.F("DevWarning_Text", _version);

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
                instance.LoaderLine,
                instance.LoaderColor,
                instance.LoaderChip,
                instance.Initial,
                instance.IconPath ?? "",
                instance.HasIcon,
                RecentStore.Ago(instance.LastPlayed!.Value),
                !running));
        }

        NoInstances.IsVisible = _instances.Count == 0;
        RecentSection.IsVisible = _instances.Count > 0;
        ResumeCard.DataContext = _instances.Count > 0 ? _instances[0] : null;
        _moreInstances.Clear();
        foreach (var row in _instances.Skip(1)) _moreInstances.Add(row);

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

        if (_detailId is not null)
        {
            var detail = _shell.State.InstanceList.FirstOrDefault(instance => instance.Id == _detailId);
            if (detail is not null)
            {
                HomePage.IsVisible = false;
                DetailHost.IsVisible = true;
                _detailView.Show(detail);
                return;
            }

            _detailId = null;
        }

        DetailHost.IsVisible = false;
        HomePage.IsVisible = true;
    }

    private void ShowNotes()
    {
        var notes = ReleaseNotes.For(_version);
        var seen = string.Equals(_shell.State.Settings.Current.NotesSeenVersion, _version, StringComparison.OrdinalIgnoreCase);

        NotesBanner.IsVisible = LauncherContent.ShowReleaseNotes && notes is not null && !seen;
        if (notes is null) return;

        NotesTitle.Text = Loc.F("Home_WhatsNewIn", notes.Version);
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

    private void OnDetailBack()
    {
        _detailId = null;
        Activate();
    }

    private void OnOpenInstanceDetailClick(object? sender, RoutedEventArgs e)
    {
        if ((sender as Control)?.DataContext is not InstanceRow row) return;

        _detailId = row.Id;
        _shell.State.SelectedInstanceId = row.Id;
        _shell.ReloadAll();
    }

    private async void OnPlayInstanceClick(object? sender, RoutedEventArgs e)
    {
        if ((sender as Control)?.DataContext is not InstanceRow row) return;

        var instance = _shell.State.InstanceList.FirstOrDefault(candidate => candidate.Id == row.Id);
        if (instance is null)
        {
            _shell.ReloadAll();
            _shell.SetStatus(Loc.T("Home_InstanceGone"), true);
            return;
        }

        _detailId = null;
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
            _shell.SetStatus(Loc.T("Home_ServerInstanceGone"), true);
            return;
        }

        _detailId = null;
        _shell.State.SelectedInstanceId = instance.Id;
        _shell.ReloadAll();
        await _shell.LaunchSelectedAsync(new ServerEntry { Name = row.Name, Ip = row.Ip });
    }
}

/// <summary>One card of the Home screen: the instance and when it was last started.</summary>
public sealed record InstanceRow(
    string Id,
    string Name,
    string VersionLine,
    string LoaderLine,
    Avalonia.Media.IBrush LoaderColor,
    Avalonia.Media.IBrush LoaderChip,
    string Initial,
    string IconPath,
    bool HasIcon,
    string Ago,
    bool CanPlay);

public sealed record ServerRow(string InstanceId, string Name, string Ip, string Detail, bool CanPlay);
