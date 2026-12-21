using Avalonia.Controls;
using Avalonia.Interactivity;

namespace Neptune.Views;

public sealed record AddServerRequest(string Name, string Ip, string InstanceId);

public partial class AddServerDialog : Window
{
    private IReadOnlyList<Instance> _instances = Array.Empty<Instance>();

    public AddServerDialog()
    {
        InitializeComponent();
    }

    public AddServerDialog(AppState state, string? defaultInstanceId)
    {
        InitializeComponent();

        _instances = state.InstanceList;
        InstanceBox.ItemsSource = _instances;
        InstanceBox.SelectedItem = _instances.FirstOrDefault(instance => instance.Id == defaultInstanceId)
                                   ?? _instances.FirstOrDefault();
        HintText.Text = _instances.Count == 0 ? Loc.T("Dlg_NoInstance") : "";
    }

    private void OnAddClick(object? sender, RoutedEventArgs e)
    {
        var address = AddressBox.Text?.Trim() ?? "";
        if (address.Length == 0)
        {
            HintText.Text = Loc.T("Dlg_GiveAddress");
            return;
        }

        if (InstanceBox.SelectedItem is not Instance instance)
        {
            HintText.Text = _instances.Count == 0
                ? Loc.T("Dlg_NoInstance")
                : Loc.T("Dlg_PickInstance");
            return;
        }

        Close(new AddServerRequest(NameBox.Text?.Trim() ?? "", address, instance.Id));
    }

    private void OnCancelClick(object? sender, RoutedEventArgs e) => Close(null);
}
