using Avalonia.Controls;
using Avalonia.Interactivity;

namespace Neptune.Views;

public partial class TemplatesView : UserControl, IView
{
    private readonly MainWindow _shell;

    public TemplatesView(MainWindow shell)
    {
        InitializeComponent();
        _shell = shell;
    }

    public void Activate()
    {
        var instances = _shell.State.InstanceList;
        InstanceBox.ItemsSource = instances;
        InstanceBox.SelectedItem = _shell.State.SelectedInstance;
        List.ItemsSource = _shell.State.TemplateList;
        HintText.Text = instances.Count == 0
            ? "Create an instance first: a template copies from an existing instance."
            : $"{_shell.State.TemplateList.Count} template(s)";
    }

    private void OnCreateClick(object? sender, RoutedEventArgs e)
    {
        if (InstanceBox.SelectedItem is not Instance instance)
        {
            _shell.SetStatus("Pick an instance first", true);
            return;
        }

        try
        {
            var template = _shell.State.Templates.CreateFromInstance(
                instance.Id,
                NameBox.Text ?? "",
                DescriptionBox.Text ?? "");

            NameBox.Text = "";
            DescriptionBox.Text = "";
            _shell.ReloadAll();
            _shell.SetStatus($"Template {template.Name} saved");
        }
        catch (Exception error)
        {
            _shell.Report(error);
        }
    }

    private void OnDeleteClick(object? sender, RoutedEventArgs e)
    {
        if ((sender as Control)?.DataContext is not Template template) return;

        _shell.State.Templates.Remove(template.Id);
        _shell.ReloadAll();
        _shell.SetStatus($"Template {template.Name} deleted");
    }
}
