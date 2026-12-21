using System.Collections.ObjectModel;
using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;

namespace Neptune.Views;

public partial class AccountsView : UserControl, IView
{
    private readonly MainWindow _shell;
    private readonly ObservableCollection<Account> _accounts = new();
    private DeviceCodeInfo? _device;
    private bool _cancelLogin;

    public AccountsView(MainWindow shell)
    {
        InitializeComponent();
        _shell = shell;
        List.ItemsSource = _accounts;
    }

    public void Activate()
    {
        // The list keeps one collection: replacing ItemsSource drops rows Avalonia still tracks.
        // Microsoft accounts always come before offline ones.
        _accounts.Clear();
        foreach (var account in _shell.State.Accounts.Accounts
                     .OrderByDescending(account => account.Type == AccountType.Microsoft)
                     .ThenBy(account => account.Name, StringComparer.OrdinalIgnoreCase))
        {
            _accounts.Add(account);
        }

        var active = _shell.State.ActiveAccount;
        ActiveText.Text = active is null ? Loc.T("Acc_NoAccount") : Loc.F("Acc_Active", active.Name);
        MicrosoftHint.Text = MicrosoftAuth.ClientIdOf(_shell.State.Settings.Current).Length > 0
            ? Loc.T("Acc_MicrosoftHint")
            : Loc.T("Acc_MicrosoftHintNoId");
    }

    private void OnAddOfflineClick(object? sender, RoutedEventArgs e)
    {
        try
        {
            _shell.State.Accounts.AddOffline(OfflineNameBox.Text ?? "");
            OfflineNameBox.Text = "";
            _shell.ReloadAll();
            _shell.SetStatus(Loc.F("Acc_OfflineActive", _shell.State.ActiveAccount?.Name));
        }
        catch (Exception error)
        {
            _shell.Report(error);
        }
    }

    private void OnUseClick(object? sender, RoutedEventArgs e)
    {
        if ((sender as Control)?.DataContext is not Account account) return;
        _shell.State.Accounts.SetActive(account.Id);
        _shell.ReloadAll();
        _shell.SetStatus(Loc.F("Acc_IsActive", account.Name));
    }

    private async void OnRemoveClick(object? sender, RoutedEventArgs e)
    {
        if ((sender as Control)?.DataContext is not Account account) return;

        var confirm = new ConfirmDialog(
            Loc.T("Acc_RemoveTitle"),
            Loc.F("Acc_RemoveMsg", account.Name),
            Loc.T("Acc_RemoveAccount"));
        if (!await confirm.ShowDialog<bool>(_shell)) return;

        _shell.State.Accounts.Remove(account.Id);
        _shell.ReloadAll();
        _shell.SetStatus(Loc.F("Acc_Removed", account.Name));
    }

    private async void OnMicrosoftClick(object? sender, RoutedEventArgs e)
    {
        MicrosoftButton.IsEnabled = false;
        _cancelLogin = false;
        DeviceHint.IsVisible = false;

        try
        {
            var clientId = MicrosoftAuth.ClientIdOf(_shell.State.Settings.Current);
            _device = await MicrosoftAuth.RequestDeviceCodeAsync(clientId);

            DevicePanel.IsVisible = true;
            DeviceText.Text = Loc.T("Acc_DeviceText");
            DeviceCodeText.Text = _device.UserCode;

            // Open the page before touching the clipboard: a clipboard locked by another app must not stop the page.
            var opened = OpenDevicePage();
            var copied = await CopyCodeAsync(_device.UserCode);
            var note = opened
                ? (copied
                    ? Loc.T("Acc_CodeCopied")
                    : Loc.T("Acc_CodeNotCopied"))
                : (copied
                    ? Loc.F("Acc_PageNotOpened", _device.VerificationUri) + "."
                    : Loc.F("Acc_PageNotOpenedCode", _device.VerificationUri));
            DeviceHint.Text = note;
            DeviceHint.IsVisible = true;

            _shell.SetStatus(copied ? Loc.T("Acc_CodeCopiedWaiting") : Loc.T("Acc_WaitingSignIn"));

            var account = await MicrosoftAuth.WaitForAccountAsync(clientId, _device, () => _cancelLogin);

            _shell.State.Accounts.UpsertMicrosoft(account);
            _shell.ReloadAll();
            _shell.SetStatus(Loc.F("Acc_SignedIn", account.Name));
        }
        catch (Exception error)
        {
            _shell.Report(error);
        }
        finally
        {
            _device = null;
            DevicePanel.IsVisible = false;
            DeviceHint.IsVisible = false;
            MicrosoftButton.IsEnabled = true;
        }
    }

    private void OnOpenDevicePageClick(object? sender, RoutedEventArgs e)
    {
        if (!OpenDevicePage())
        {
            DeviceHint.Text = Loc.F("Acc_PageNotOpenedSimple", _device?.VerificationUri);
            DeviceHint.IsVisible = true;
        }
    }

    private async void OnCopyCodeClick(object? sender, RoutedEventArgs e)
    {
        if (_device is null) return;

        DeviceHint.Text = await CopyCodeAsync(_device.UserCode)
            ? Loc.T("Acc_CodeCopied")
            : Loc.T("Acc_CodeNotCopied");
        DeviceHint.IsVisible = true;
    }

    /// <summary>The code goes to the clipboard before the page opens, so a paste is all the player does.</summary>
    private async Task<bool> CopyCodeAsync(string code)
    {
        var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
        if (clipboard is null) return false;

        try
        {
            // Windows can keep the clipboard locked by another app; a slow copy must not block the sign-in.
            var set = clipboard.SetTextAsync(code);
            if (await Task.WhenAny(set, Task.Delay(2000)) != set)
            {
                _ = set.ContinueWith(task => _ = task.Exception, TaskContinuationOptions.OnlyOnFaulted);
                return false;
            }

            await set;
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    private bool OpenDevicePage()
    {
        var url = _device?.VerificationUri;
        if (string.IsNullOrEmpty(url)) return false;

        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
            return true;
        }
        catch (Exception)
        {
            // ShellExecute can fail with no default browser association; cmd start uses the same binding as a fallback.
            if (OperatingSystem.IsWindows())
            {
                try
                {
                    Process.Start(new ProcessStartInfo("cmd.exe", $"/c start \"\" \"{url}\"")
                    {
                        UseShellExecute = false,
                        CreateNoWindow = true
                    });
                    return true;
                }
                catch (Exception)
                {
                    // Reported below.
                }
            }

            Dispatcher.UIThread.Post(() => _shell.SetStatus(Loc.F("Acc_OpenPageByHand", url), true));
            return false;
        }
    }

    private void OnCancelLoginClick(object? sender, RoutedEventArgs e)
    {
        _cancelLogin = true;
        DevicePanel.IsVisible = false;
        _shell.SetStatus(Loc.T("Acc_LoginCancelled"));
    }
}
