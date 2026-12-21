using Avalonia.Controls;
using Avalonia.Interactivity;

namespace Neptune.Views;

/// <summary>Guided review form: ratings, used features, open comments. Sends to the Discord webhook or copies as text.</summary>
public partial class FeedbackDialog : Window
{
    private readonly AppState? _state;
    private readonly string _version = "0.0.0";
    private readonly ComboBox[] _ratings = Array.Empty<ComboBox>();
    private bool _sending;

    public FeedbackDialog()
    {
        InitializeComponent();
    }

    public FeedbackDialog(AppState state, string version)
    {
        InitializeComponent();
        _state = state;
        _version = version;
        _ratings = new[] { OverallBox, InterfaceBox, EaseBox, StabilityBox, FeaturesBox };

        var choices = new List<string> { Loc.T("Rev_NotRated") };
        for (var i = 1; i <= 5; i++)
        {
            choices.Add($"{i} — {Loc.T($"Rev_Rating{i}")}");
        }

        foreach (var box in _ratings)
        {
            box.ItemsSource = choices;
            box.SelectedIndex = 0;
        }

        if (!FeedbackService.IsConfigured)
        {
            HintText.Text = Loc.T("Rev_NotConfigured");
        }
    }

    private FeedbackReview Collect()
    {
        static int Rating(ComboBox box) => Math.Max(0, box.SelectedIndex);

        var used = new List<string>();
        if (VanillaBox.IsChecked == true) used.Add("Vanilla");
        if (FabricBox.IsChecked == true) used.Add("Fabric");
        if (ForgeBox.IsChecked == true) used.Add("Forge");
        if (NeoForgeBox.IsChecked == true) used.Add("NeoForge");
        if (ModsBox.IsChecked == true) used.Add("Mods");
        if (ServersBox.IsChecked == true) used.Add("Servers");
        if (TemplatesBox.IsChecked == true) used.Add("Templates");

        return new FeedbackReview
        {
            Overall = Rating(OverallBox),
            Interface = Rating(InterfaceBox),
            Ease = Rating(EaseBox),
            Stability = Rating(StabilityBox),
            Features = Rating(FeaturesBox),
            Used = used,
            Liked = LikedBox.Text ?? "",
            Issues = IssuesBox.Text ?? "",
            Ideas = IdeasBox.Text ?? "",
            Other = OtherBox.Text ?? "",
            Contact = ContactBox.Text ?? ""
        };
    }

    private int InstanceCount => _state?.InstanceList.Count ?? 0;

    private void SetHint(string text, bool error = false)
    {
        HintText.Text = text;
        HintText.Classes.Set("danger", error);
    }

    private async void OnCopyClick(object? sender, RoutedEventArgs e)
    {
        var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
        if (clipboard is null)
        {
            SetHint(Loc.T("MW_ClipboardUnavailable"), true);
            return;
        }

        try
        {
            await clipboard.SetTextAsync(FeedbackService.BuildPlainText(Collect(), _version, InstanceCount));
            SetHint(Loc.T("Rev_Copied"));
        }
        catch (Exception error)
        {
            SetHint(error.Message, true);
        }
    }

    private async void OnSendClick(object? sender, RoutedEventArgs e)
    {
        if (_sending) return;

        if (!FeedbackService.IsConfigured)
        {
            SetHint(Loc.T("Rev_NotConfigured"), true);
            return;
        }

        var review = Collect();
        if (review.IsEmpty)
        {
            SetHint(Loc.T("Rev_NeedAnswer"), true);
            return;
        }

        _sending = true;
        SendButton.IsEnabled = false;
        SendButton.Content = Loc.T("Rev_Sending");
        SetHint("");

        try
        {
            await FeedbackService.SendAsync(review, _version, InstanceCount);
            Close("sent");
        }
        catch (Exception error)
        {
            _sending = false;
            SendButton.IsEnabled = true;
            SendButton.Content = Loc.T("Rev_Send");
            SetHint(Loc.F("Rev_SendFailed", error.Message), true);
        }
    }

    private void OnCancelClick(object? sender, RoutedEventArgs e) => Close(null);
}
