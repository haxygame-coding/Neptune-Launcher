using Avalonia.Controls;
using Avalonia.Interactivity;

namespace Neptune.Views;

public partial class InstanceJavaDialog : Window
{
    private readonly string _detected;

    public InstanceJavaDialog()
    {
        InitializeComponent();
        _detected = "";
    }

    public InstanceJavaDialog(Instance instance, SettingsStore settings)
    {
        InitializeComponent();
        _detected = settings.DetectJava();

        TitleText.Text = $"Java for {instance.Name}";
        PathBox.Text = instance.JavaPath ?? "";

        var detectedMajor = SettingsStore.MajorVersion(_detected);
        DetectedText.Text = detectedMajor is null
            ? $"Detected: {_detected}"
            : $"Detected: {_detected} (Java {detectedMajor})";
    }

    private void OnDetectClick(object? sender, RoutedEventArgs e) => PathBox.Text = _detected;

    private void OnClearClick(object? sender, RoutedEventArgs e) => Close("");

    private void OnCancelClick(object? sender, RoutedEventArgs e) => Close(null);

    private void OnSaveClick(object? sender, RoutedEventArgs e) => Close(PathBox.Text?.Trim() ?? "");
}
