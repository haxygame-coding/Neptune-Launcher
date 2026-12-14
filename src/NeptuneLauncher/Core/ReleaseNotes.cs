namespace Neptune;

public sealed record ReleaseNote(string Version, string Headline, string[] Items);

/// <summary>What the Home screen announces. Add an entry for every version that ships.</summary>
public static class ReleaseNotes
{
    public static readonly ReleaseNote[] All =
    {
        new(
            "0.9.0",
            "Loaders, servers and a Microsoft sign-in that works for every player",
            new[]
            {
                "Forge and NeoForge install through their official installer on the first launch.",
                "The Servers screen picks an instance and starts the game straight into a server.",
                "One Microsoft client ID is built in: signing in opens the page and copies the code.",
                "Dangerous removals ask first, and the launcher now says it is unofficial."
            })
    };

    public static ReleaseNote? For(string version) =>
        All.FirstOrDefault(note => string.Equals(note.Version, version, StringComparison.OrdinalIgnoreCase));
}
