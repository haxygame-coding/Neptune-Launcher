using System.Collections.ObjectModel;
using Avalonia.Controls;
using Avalonia.Interactivity;

namespace Neptune.Views;

public partial class TemplatesView : UserControl, IView
{
    private readonly MainWindow _shell;
    private readonly ObservableCollection<Instance> _instances = new();
    private readonly ObservableCollection<Template> _templates = new();

    public TemplatesView(MainWindow shell)
    {
        InitializeComponent();
        _shell = shell;
        InstanceBox.ItemsSource = _instances;
        List.ItemsSource = _templates;
    }

    public void Activate()
    {
        var instances = _shell.State.InstanceList;

        // Both lists keep one collection: replacing ItemsSource drops rows Avalonia still tracks.
        _instances.Clear();
        foreach (var instance in instances) _instances.Add(instance);

        _templates.Clear();
        foreach (var template in _shell.State.TemplateList) _templates.Add(template);

        InstanceBox.SelectedItem = _shell.State.SelectedInstance;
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
