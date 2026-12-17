using Avalonia.Controls;
using Avalonia.Interactivity;

namespace Neptune.Views;

/// <summary>Shown when no file matches the instance automatically; picking one closes with that file.</summary>
public partial class VersionPickerDialog : Window
{
    public VersionPickerDialog()
    {
        InitializeComponent();
    }

    public VersionPickerDialog(string projectName, string message, List<ModFile> files)
    {
        InitializeComponent();
        Title = $"Pick a version: {projectName}";
        MessageText.Text = message;
        VersionList.ItemsSource = files;
        HintText.Text = $"{files.Count} version(s) available.";
    }

    private void OnSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (VersionList.SelectedItem is ModFile file) HintText.Text = $"Selected: {file.DisplayLine}";
    }

    private void OnInstallClick(object? sender, RoutedEventArgs e)
    {
        if (VersionList.SelectedItem is not ModFile file)
        {
            HintText.Text = "Pick a version from the list first.";
            return;
        }

        Close(file);
    }

    private void OnAbortClick(object? sender, RoutedEventArgs e) => Close(null);
}
