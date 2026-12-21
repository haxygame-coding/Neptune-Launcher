using System.Text.Json;
using Avalonia.Markup.Xaml;

namespace Neptune;

/// <summary>
/// Interface texts. One JSON file per language in the Languages folder:
///   "name": label shown in Settings (in that language),
///   "releaseNotes": [{ "version", "headline", "items": [] }],
///   "strings": { "Key": "Text" }.
/// The folder next to the exe wins; the copy embedded in the exe is the fallback.
/// Add a language by dropping a new XX.json file in Languages/: it shows up in Settings.
/// </summary>
public static class Loc
{
    public const string English = "en";
    public const string French = "fr";

    public static string Language { get; set; } = English;

    public static bool IsFrench => string.Equals(Language, French, StringComparison.OrdinalIgnoreCase);

    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };
    private static Dictionary<string, Pack>? _packs;

    private sealed class Pack
    {
        public string Code { get; set; } = "";
        public string Name { get; set; } = "";
        public Dictionary<string, string> Strings { get; set; } = new();
        public ReleaseNote[] ReleaseNotes { get; set; } = Array.Empty<ReleaseNote>();
    }

    private static Dictionary<string, Pack> Packs
    {
        get
        {
            if (_packs is not null) return _packs;

            var packs = new Dictionary<string, Pack>(StringComparer.OrdinalIgnoreCase);
            foreach (var (code, json) in ReadLanguageFiles())
            {
                try
                {
                    var pack = JsonSerializer.Deserialize<Pack>(json, JsonOptions);
                    if (pack is null) continue;
                    pack.Code = code;
                    if (string.IsNullOrWhiteSpace(pack.Name)) pack.Name = code;
                    pack.Strings = new Dictionary<string, string>(pack.Strings, StringComparer.Ordinal);
                    packs[code] = pack;
                }
                catch (JsonException)
                {
                    // A broken language file is skipped; the built-in English one still works.
                }
            }

            return _packs = packs;
        }
    }

    /// <summary>Loaded languages, English first, then by code. Settings builds its selector from this list.</summary>
    public static IReadOnlyList<(string Code, string Name)> Languages =>
        Packs.Values
            .OrderBy(pack => pack.Code.Equals(English, StringComparison.OrdinalIgnoreCase) ? 0 : 1)
            .ThenBy(pack => pack.Code, StringComparer.OrdinalIgnoreCase)
            .Select(pack => (pack.Code, pack.Name))
            .ToList();

    public static string T(string key)
    {
        var packs = Packs;
        if (packs.TryGetValue(Language, out var pack) && pack.Strings.TryGetValue(key, out var text)) return text;
        if (packs.TryGetValue(English, out var fallback) && fallback.Strings.TryGetValue(key, out var english)) return english;
        return key;
    }

    public static string F(string key, params object?[] args) => string.Format(T(key), args);

    /// <summary>Release notes of the current language for one version, with English as the fallback.</summary>
    public static ReleaseNote? ReleaseNotesFor(string version)
    {
        var packs = Packs;
        if (packs.TryGetValue(Language, out var pack) && Find(pack, version) is { } note) return note;
        if (packs.TryGetValue(English, out var fallback)) return Find(fallback, version);
        return null;

        static ReleaseNote? Find(Pack source, string wanted) =>
            source.ReleaseNotes.FirstOrDefault(item => string.Equals(item.Version, wanted, StringComparison.OrdinalIgnoreCase));
    }

    private static List<(string Code, string Json)> ReadLanguageFiles()
    {
        var files = new List<(string Code, string Json)>();

        var dir = Path.Combine(AppContext.BaseDirectory, "Languages");
        if (Directory.Exists(dir))
        {
            foreach (var file in Directory.GetFiles(dir, "*.json"))
            {
                try
                {
                    files.Add((Path.GetFileNameWithoutExtension(file), File.ReadAllText(file)));
                }
                catch (IOException)
                {
                    // Try the next file.
                }
            }
        }

        if (files.Count > 0) return files;

        // Fallback: the JSON files embedded in the exe (Neptune.Languages.en.json, ...).
        const string marker = ".Languages.";
        var assembly = typeof(Loc).Assembly;
        foreach (var resource in assembly.GetManifestResourceNames())
        {
            var index = resource.LastIndexOf(marker, StringComparison.Ordinal);
            if (index < 0 || !resource.EndsWith(".json", StringComparison.OrdinalIgnoreCase)) continue;

            using var stream = assembly.GetManifestResourceStream(resource);
            if (stream is null) continue;
            using var reader = new StreamReader(stream);
            files.Add((resource[(index + marker.Length)..^".json".Length], reader.ReadToEnd()));
        }

        return files;
    }
}

/// <summary>XAML helper: Text="{loc:Tr Nav_Home}".</summary>
public sealed class TrExtension : MarkupExtension
{
    public TrExtension()
    {
    }

    public TrExtension(string key) => Key = key;

    public string Key { get; set; } = "";

    public override object ProvideValue(IServiceProvider serviceProvider) => Loc.T(Key);
}
