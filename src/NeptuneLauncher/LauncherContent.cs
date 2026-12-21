namespace Neptune;

/// <summary>
/// The few values that are not translated text and that may change between builds.
/// Translated texts, the development warning and the release notes live in Languages/en.json and Languages/fr.json
/// (drop a new XX.json file there to add a language). Edit the values below, then rebuild.
/// </summary>
public static class LauncherContent
{
    // =====================================================================
    // Discord
    // =====================================================================

    /// <summary>Discord application ID for Rich Presence ("Playing ..."). Fixed for every build.</summary>
    public const string DiscordAppId = "1584715044283744276";

    /// <summary>
    /// Webhook that receives the reviews sent from the Review button.
    /// Discord: channel settings > Integrations > Webhooks > New webhook > Copy webhook URL.
    /// Keep the channel private: the URL is in the app. NEPTUNE_FEEDBACK_WEBHOOK overrides it for tests.
    /// </summary>
    public const string FeedbackWebhookUrl = "https://discord.com/api/webhooks/1584716587590623405/xeJQCb6fjMQdqG6BgjfRcwaAunE1-W7_hjG3nZjiBuD5NAaDjJGfSxknUSYB3kBrQCed";

    // =====================================================================
    // Microsoft sign-in
    // =====================================================================

    /// <summary>
    /// Client ID of the Azure app used by the Microsoft sign-in. A client ID is public, not a secret.
    /// Settings can still override it (useful for forks).
    /// </summary>
    public const string MicrosoftClientId = "60c9588d-3a8a-463a-a0f6-78cf8a037b79";

    // =====================================================================
    // Switches for the Home screen
    // =====================================================================

    /// <summary>Set to false for a stable release to hide the red development banner (keys DevWarning_* in Languages).</summary>
    public const bool ShowDevelopmentWarning = true;

    /// <summary>Set to false to hide the release notes panel ("releaseNotes" in Languages).</summary>
    public const bool ShowReleaseNotes = true;
}
