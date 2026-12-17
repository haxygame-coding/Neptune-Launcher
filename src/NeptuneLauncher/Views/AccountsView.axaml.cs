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
        ActiveText.Text = active is null ? "No account selected." : $"Active: {active.Name}";
        MicrosoftHint.Text = MicrosoftAuth.ClientIdOf(_shell.State.Settings.Current).Length > 0
            ? "Needed for online play. Signing in opens a Microsoft page and copies the code for you."
            : "Needed for online play. Set a Microsoft client ID in Settings first; the README explains the Azure app and the Mojang approval.";
    }

    private void OnAddOfflineClick(object? sender, RoutedEventArgs e)
    {
        try
        {
            _shell.State.Accounts.AddOffline(OfflineNameBox.Text ?? "");
            OfflineNameBox.Text = "";
            _shell.ReloadAll();
            _shell.SetStatus($"Offline account {_shell.State.ActiveAccount?.Name} is active");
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
        _shell.SetStatus($"{account.Name} is active");
    }

    private async void OnRemoveClick(object? sender, RoutedEventArgs e)
    {
        if ((sender as Control)?.DataContext is not Account account) return;

        var confirm = new ConfirmDialog(
            "Remove account",
            $"Remove {account.Name}? It is deleted from accounts.json and its token is lost.",
            "Remove account");
        if (!await confirm.ShowDialog<bool>(_shell)) return;

        _shell.State.Accounts.Remove(account.Id);
        _shell.ReloadAll();
        _shell.SetStatus($"{account.Name} removed");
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
            DeviceText.Text = "Your browser opens the Microsoft page. Sign in and paste the code:";
            DeviceCodeText.Text = _device.UserCode;

            var copied = await CopyCodeAsync(_device.UserCode);
            var note = copied
                ? "Code copied to the clipboard."
                : "The code could not be copied. Type it on the page by hand.";
            if (!OpenDevicePage()) note += $" Open {_device.VerificationUri} yourself.";
            DeviceHint.Text = note;
            DeviceHint.IsVisible = true;

            _shell.SetStatus(copied ? "Code copied, waiting for the Microsoft sign-in" : "Waiting for the Microsoft sign-in");

            var account = await MicrosoftAuth.WaitForAccountAsync(clientId, _device, () => _cancelLogin);

            _shell.State.Accounts.UpsertMicrosoft(account);
            _shell.ReloadAll();
            _shell.SetStatus($"Signed in as {account.Name}");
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
        OpenDevicePage();
    }

    private async void OnCopyCodeClick(object? sender, RoutedEventArgs e)
    {
        if (_device is null) return;

        DeviceHint.Text = await CopyCodeAsync(_device.UserCode)
            ? "Code copied to the clipboard."
            : "The code could not be copied. Type it on the page by hand.";
        DeviceHint.IsVisible = true;
    }

    /// <summary>The code goes to the clipboard before the page opens, so a paste is all the player does.</summary>
    private async Task<bool> CopyCodeAsync(string code)
    {
        var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
        if (clipboard is null) return false;

        try
        {
            await clipboard.SetTextAsync(code);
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
            Dispatcher.UIThread.Post(() => _shell.SetStatus("Open the page by hand: " + url, true));
            return false;
        }
    }

    private void OnCancelLoginClick(object? sender, RoutedEventArgs e)
    {
        _cancelLogin = true;
        DevicePanel.IsVisible = false;
        _shell.SetStatus("Login cancelled");
    }
}
