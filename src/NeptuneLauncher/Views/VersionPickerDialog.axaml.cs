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
        Title = Loc.F("Dlg_PickVersionTitle", projectName);
        MessageText.Text = message;
        VersionList.ItemsSource = files;
        HintText.Text = Loc.F("Dlg_VersionsAvailable", files.Count);
    }

    private void OnSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (VersionList.SelectedItem is ModFile file) HintText.Text = Loc.F("Dlg_Selected", file.DisplayLine);
    }

    private void OnInstallClick(object? sender, RoutedEventArgs e)
    {
        if (VersionList.SelectedItem is not ModFile file)
        {
            HintText.Text = Loc.T("Dlg_PickFromList");
            return;
        }

        Close(file);
    }

    private void OnAbortClick(object? sender, RoutedEventArgs e) => Close(null);
}
