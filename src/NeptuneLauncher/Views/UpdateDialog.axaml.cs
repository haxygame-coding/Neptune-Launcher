using Avalonia.Controls;
using Avalonia.Interactivity;

namespace Neptune.Views;

/// <summary>Shows the new version and its release notes, then downloads the installer and starts it.</summary>
public partial class UpdateDialog : Window
{
    private readonly UpdateInfo _update;
    private readonly MainWindow _shell;
    private CancellationTokenSource? _download;
    private bool _busy;

    public UpdateDialog()
    {
        InitializeComponent();
        _update = new UpdateInfo("", "", null, "", "");
        _shell = null!;
    }

    public UpdateDialog(UpdateInfo update, MainWindow shell)
    {
        InitializeComponent();
        _update = update;
        _shell = shell;

        SummaryText.Text = Loc.F("Update_Message", update.Latest, update.Current);
        NotesTitle.Text = Loc.F("Update_NotesTitle", update.Latest);
        var notes = (update.Notes ?? "").Replace("\r\n", "\n").Trim();
        NotesText.Text = notes.Length == 0 ? Loc.T("Update_NoNotes") : notes;

        if (string.IsNullOrWhiteSpace(update.InstallerUrl))
        {
            InstallButton.Content = Loc.T("Update_OpenPage");
        }

        Closed += (_, _) => _download?.Cancel();
    }

    private void OnLaterClick(object? sender, RoutedEventArgs e) => Close();

    private async void OnInstallClick(object? sender, RoutedEventArgs e)
    {
        if (_busy) return;

        if (string.IsNullOrWhiteSpace(_update.InstallerUrl))
        {
            if (!MainWindow.OpenUrl(_update.PageUrl))
            {
                _shell.SetStatus(Loc.F("Acc_OpenPageByHand", _update.PageUrl), true);
            }

            Close();
            return;
        }

        _busy = true;
        LaterButton.IsEnabled = false;
        InstallButton.IsEnabled = false;
        ProgressPanel.IsVisible = true;
        DownloadProgress.IsIndeterminate = true;
        DownloadProgress.Value = 0;
        ProgressText.Text = Loc.T("Update_Downloading");

        _download = new CancellationTokenSource();
        var progress = new Progress<UpdateDownloadProgress>(update =>
        {
            if (update.BytesTotal > 0)
            {
                DownloadProgress.IsIndeterminate = false;
                DownloadProgress.Value = update.Percent;
                ProgressText.Text = Loc.F("Update_DownloadingPercent", Math.Round(update.Percent));
            }
            else
            {
                DownloadProgress.IsIndeterminate = true;
                ProgressText.Text = Loc.T("Update_Downloading");
            }
        });

        try
        {
            var path = await UpdateService.DownloadInstallerAsync(_update, progress, _download.Token);
            ProgressText.Text = Loc.T("Update_Installing");
            if (_shell.LaunchInstallerAndExit(path)) return;

            _busy = false;
            LaterButton.IsEnabled = true;
            InstallButton.IsEnabled = true;
            ProgressPanel.IsVisible = false;
        }
        catch (OperationCanceledException)
        {
            // The window was closed while downloading.
        }
        catch (Exception error)
        {
            _busy = false;
            LaterButton.IsEnabled = true;
            InstallButton.IsEnabled = true;
            DownloadProgress.IsIndeterminate = false;
            ProgressText.Text = Loc.F("Update_DownloadFailed", error.Message);
        }
    }
}
