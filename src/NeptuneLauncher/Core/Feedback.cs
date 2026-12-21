using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace Neptune;

/// <summary>One review from the FeedbackDialog. Zero means "not rated"; empty strings mean skipped.</summary>
public sealed record FeedbackReview
{
    public int Overall { get; init; }
    public int Interface { get; init; }
    public int Ease { get; init; }
    public int Stability { get; init; }
    public int Features { get; init; }
    public IReadOnlyList<string> Used { get; init; } = Array.Empty<string>();
    public string Liked { get; init; } = "";
    public string Issues { get; init; } = "";
    public string Ideas { get; init; } = "";
    public string Other { get; init; } = "";
    public string Contact { get; init; } = "";

    public bool IsEmpty =>
        Overall == 0 && Interface == 0 && Ease == 0 && Stability == 0 && Features == 0
        && string.IsNullOrWhiteSpace(Liked) && string.IsNullOrWhiteSpace(Issues)
        && string.IsNullOrWhiteSpace(Ideas) && string.IsNullOrWhiteSpace(Other);
}

/// <summary>
/// Sends reviews to the developer through a Discord webhook (plain HTTPS POST, no package).
/// The webhook URL lives in LauncherContent.FeedbackWebhookUrl; NEPTUNE_FEEDBACK_WEBHOOK overrides it for tests.
/// The URL is read from the app, so keep the webhook on a private channel and recreate it if it gets abused.
/// </summary>
public static class FeedbackService
{
    private const int FieldLimit = 950;
    private const int EmbedColor = 0x00E5FF;

    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(15) };

    public static string WebhookUrl
    {
        get
        {
            var custom = Environment.GetEnvironmentVariable("NEPTUNE_FEEDBACK_WEBHOOK");
            return string.IsNullOrWhiteSpace(custom) ? LauncherContent.FeedbackWebhookUrl.Trim() : custom.Trim();
        }
    }

    public static bool IsConfigured => WebhookUrl.Length > 0;

    /// <summary>Sends the review to Discord. Throws <see cref="InvalidOperationException"/> when no webhook is set.</summary>
    public static async Task SendAsync(FeedbackReview review, string version, int instanceCount, CancellationToken cancellationToken = default)
    {
        if (!IsConfigured)
        {
            throw new InvalidOperationException("No feedback webhook is configured.");
        }

        var payload = BuildPayload(review, version, instanceCount);
        using var content = new StringContent(payload, System.Text.Encoding.UTF8, "application/json");
        using var response = await Http.PostAsync(WebhookUrl, content, cancellationToken);
        response.EnsureSuccessStatusCode();
    }

    /// <summary>Builds the Discord webhook JSON body. Public so a test can check it without the network.</summary>
    public static string BuildPayload(FeedbackReview review, string version, int instanceCount)
    {
        var fields = new List<object>();

        void AddRating(string name, int value)
        {
            if (value > 0) fields.Add(new { name, value = $"{value}/5", inline = true });
        }

        AddRating("Overall", review.Overall);
        AddRating("Interface", review.Interface);
        AddRating("Ease of use", review.Ease);
        AddRating("Stability", review.Stability);
        AddRating("Features", review.Features);

        if (review.Used.Count > 0)
        {
            fields.Add(new { name = "Used", value = Truncate(string.Join(", ", review.Used)), inline = false });
        }

        void AddText(string name, string text)
        {
            if (!string.IsNullOrWhiteSpace(text)) fields.Add(new { name, value = Truncate(text.Trim()), inline = false });
        }

        AddText("What works well", review.Liked);
        AddText("Bugs and problems", review.Issues);
        AddText("Ideas and improvements", review.Ideas);
        AddText("Other comments", review.Other);
        AddText("Contact", review.Contact);

        if (fields.Count == 0)
        {
            fields.Add(new { name = "Review", value = "(empty)", inline = false });
        }

        var context = ContextLine(version, instanceCount);
        var embed = new
        {
            title = $"Neptune Launcher review — {version}",
            color = EmbedColor,
            fields,
            footer = new { text = context },
            timestamp = DateTimeOffset.UtcNow.ToString("o")
        };

        var payload = new
        {
            username = "Neptune Launcher",
            allowed_mentions = new { parse = Array.Empty<string>() },
            embeds = new[] { embed }
        };

        return JsonSerializer.Serialize(payload);
    }

    /// <summary>Plain-text version of the review, used by the Copy button when the send fails or no webhook is set.</summary>
    public static string BuildPlainText(FeedbackReview review, string version, int instanceCount)
    {
        static string Rating(int value) => value > 0 ? $"{value}/5" : "-";

        var lines = new List<string>
        {
            $"Neptune Launcher review — {version}",
            $"Overall: {Rating(review.Overall)}",
            $"Interface: {Rating(review.Interface)}",
            $"Ease of use: {Rating(review.Ease)}",
            $"Stability: {Rating(review.Stability)}",
            $"Features: {Rating(review.Features)}",
            $"Used: {(review.Used.Count > 0 ? string.Join(", ", review.Used) : "-")}"
        };

        void AddSection(string label, string text)
        {
            if (!string.IsNullOrWhiteSpace(text)) lines.Add($"{label}: {text.Trim()}");
        }

        AddSection("What works well", review.Liked);
        AddSection("Bugs and problems", review.Issues);
        AddSection("Ideas and improvements", review.Ideas);
        AddSection("Other comments", review.Other);
        AddSection("Contact", review.Contact);
        lines.Add("---");
        lines.Add(ContextLine(version, instanceCount));
        return string.Join(Environment.NewLine, lines);
    }

    private static string ContextLine(string version, int instanceCount)
    {
        var os = RuntimeInformation.OSDescription.Split('(')[0].Trim();
        var language = Loc.IsFrench ? "fr" : "en";
        return $"Neptune Launcher {version} · {os} · {language} · {instanceCount} instance(s)";
    }

    private static string Truncate(string text) =>
        text.Length <= FieldLimit ? text : text[..(FieldLimit - 1)] + "…";
}
