using Avalonia.Controls;
using Avalonia.Interactivity;

namespace Neptune.Views;

public partial class JavaMismatchDialog : Window
{
    public JavaMismatchDialog()
    {
        InitializeComponent();
    }

    public JavaMismatchDialog(Instance instance, JavaChoice choice, string warning, bool canDownload = false)
    {
        InitializeComponent();
        TitleText.Text = choice.Major is null
            ? Loc.T("Dlg_JavaUnreadable")
            : Loc.F("Dlg_JavaNotTarget", choice.Major, instance.McVersion);
        DetailText.Text = warning;

        if (canDownload && choice.Required is { } required)
        {
            DownloadButton.Content = Loc.F("Dlg_DownloadJavaN", required);
            DownloadButton.IsVisible = true;
            LaunchButton.Classes.Set("primary", false);
            LaunchButton.Classes.Set("secondary", true);
            ExtraText.Text = Loc.F("Dlg_JavaNeeded", instance.McVersion, required);
        }
    }

    private void OnCancelClick(object? sender, RoutedEventArgs e) => Close("cancel");

    private void OnSettingsClick(object? sender, RoutedEventArgs e) => Close("settings");

    private void OnDownloadClick(object? sender, RoutedEventArgs e) => Close("download");

    private void OnLaunchClick(object? sender, RoutedEventArgs e) => Close("launch");
}
