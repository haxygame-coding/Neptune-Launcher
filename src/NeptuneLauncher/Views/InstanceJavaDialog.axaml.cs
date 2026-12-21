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

        var required = LauncherService.RequiredJava(instance.McVersion, null);
        _detected = settings.DetectJava(required);

        TitleText.Text = Loc.F("Dlg_JavaFor", instance.Name);
        PathBox.Text = instance.JavaPath ?? "";

        var detectedMajor = SettingsStore.MajorVersion(_detected);
        var label = required is null
            ? Loc.F("Dlg_DetectedFor", instance.McVersion, _detected)
            : Loc.F("Dlg_DetectedForNeeds", instance.McVersion, required, _detected);
        DetectedText.Text = detectedMajor is null ? label : $"{label} (Java {detectedMajor})";
    }

    private void OnDetectClick(object? sender, RoutedEventArgs e) => PathBox.Text = _detected;

    private void OnClearClick(object? sender, RoutedEventArgs e) => Close("");

    private void OnCancelClick(object? sender, RoutedEventArgs e) => Close(null);

    private void OnSaveClick(object? sender, RoutedEventArgs e) => Close(PathBox.Text?.Trim() ?? "");
}
