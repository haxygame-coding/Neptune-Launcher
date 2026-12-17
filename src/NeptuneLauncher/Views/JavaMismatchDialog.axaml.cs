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
            ? "Could not read the Java version"
            : $"Java {choice.Major} is not the Java Minecraft {instance.McVersion} targets";
        DetailText.Text = warning;

        if (canDownload && choice.Required is { } required)
        {
            DownloadButton.Content = $"Download Java {required}";
            DownloadButton.IsVisible = true;
            LaunchButton.Classes.Set("primary", false);
            LaunchButton.Classes.Set("secondary", true);
            ExtraText.Text = $"Minecraft {instance.McVersion} needs Java {required}. Neptune can download the portable Temurin JRE into java/{required} with checksum verification. You can also still start the game and see what happens.";
        }
    }

    private void OnCancelClick(object? sender, RoutedEventArgs e) => Close("cancel");

    private void OnSettingsClick(object? sender, RoutedEventArgs e) => Close("settings");

    private void OnDownloadClick(object? sender, RoutedEventArgs e) => Close("download");

    private void OnLaunchClick(object? sender, RoutedEventArgs e) => Close("launch");
}
