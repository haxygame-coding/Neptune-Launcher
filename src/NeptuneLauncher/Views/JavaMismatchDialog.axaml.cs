using Avalonia.Controls;
using Avalonia.Interactivity;

namespace Neptune.Views;

public partial class JavaMismatchDialog : Window
{
    public JavaMismatchDialog()
    {
        InitializeComponent();
    }

    public JavaMismatchDialog(Instance instance, JavaChoice choice, string warning)
    {
        InitializeComponent();
        TitleText.Text = choice.Major is null
            ? "Could not read the Java version"
            : $"Java {choice.Major} is not the Java Minecraft {instance.McVersion} targets";
        DetailText.Text = warning;
    }

    private void OnCancelClick(object? sender, RoutedEventArgs e) => Close("cancel");

    private void OnSettingsClick(object? sender, RoutedEventArgs e) => Close("settings");

    private void OnLaunchClick(object? sender, RoutedEventArgs e) => Close("launch");
}
