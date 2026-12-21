namespace Neptune;

/// <summary>One release note entry, written in the Languages/*.json files.</summary>
public sealed record ReleaseNote(string Version, string Headline, string[] Items);

/// <summary>Looks up the release notes of the current language for one version.</summary>
public static class ReleaseNotes
{
    public static ReleaseNote? For(string version) => Loc.ReleaseNotesFor(version);
}
