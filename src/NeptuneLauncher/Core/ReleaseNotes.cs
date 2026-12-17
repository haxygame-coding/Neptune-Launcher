namespace Neptune;

public sealed record ReleaseNote(string Version, string Headline, string[] Items);

/// <summary>What the Home screen announces. Add an entry for every version that ships.</summary>
public static class ReleaseNotes
{
    public static readonly ReleaseNote[] All =
    {
        new(
            "0.6.8",
            "New look, automatic Java and a safer Microsoft sign-in",
            new[]
            {
                "The launcher has a new visual identity with a dark slate theme and embedded fonts.",
                "Java is picked automatically from the version JSON, with portable runtimes in java/<major>.",
                "Settings lists every Java runtime and can download, open or delete portable runtimes.",
                "Microsoft sign-in keeps POST requests through redirects and explains each sign-in error.",
                "Home shows a red warning that this development build may have critical bugs."
            }),
        new(
            "0.5.6",
            "Modpacks, mod updates, portable Java and a new look",
            new[]
            {
                "Modpacks install into a new instance from Modrinth or CurseForge.",
                "The Mods screen shows recommendations, details and every compatible file.",
                "Instances check for mod updates and can disable, enable or remove a mod.",
                "Portable Java 8, 17 and 21 download once and resume when the connection drops.",
                "Home and Instances share the new theme, icons and inline detail pages."
            })
    };

    public static ReleaseNote? For(string version) =>
        All.FirstOrDefault(note => string.Equals(note.Version, version, StringComparison.OrdinalIgnoreCase));
}
