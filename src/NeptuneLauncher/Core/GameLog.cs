using System.Text;
using System.Text.RegularExpressions;

namespace Neptune;

/// <summary>
/// Turns a game output stream into readable log lines. Vanilla and loaders write the vanilla log4j config
/// (LegacyXMLLayout) to stdout; its XML events become "[HH:MM:SS] [thread/LEVEL] [logger] message" lines.
/// Access tokens are masked so they never reach the log panel or the log file.
/// </summary>
public sealed class GameLogFormatter
{
    private readonly StringBuilder _event = new();
    private bool _inEvent;

    private static readonly Regex TokenPattern = new(
        @"((?:--accessToken|--session|--auth_access_token|--clientId)[,=]?\s+)([^\s,\]]+)",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex EventOpen = new(@"<log4j:Event\b([^>]*)>", RegexOptions.Compiled);
    private static readonly Regex MessageCdata = new(@"<log4j:Message><!\[CDATA\[(.*?)\]\]></log4j:Message>", RegexOptions.Singleline | RegexOptions.Compiled);
    private static readonly Regex ThrowableCdata = new(@"<log4j:Throwable><!\[CDATA\[(.*?)\]\]></log4j:Throwable>", RegexOptions.Singleline | RegexOptions.Compiled);
    private static readonly Regex MessagePlain = new(@"<log4j:Message>(.*?)</log4j:Message>", RegexOptions.Singleline | RegexOptions.Compiled);

    public static string Redact(string line) => TokenPattern.Replace(line, "$1<redacted>");

    /// <summary>Feeds one output line and returns the clean lines to show, if any.</summary>
    public IEnumerable<string> Feed(string line)
    {
        if (!_inEvent)
        {
            var match = EventOpen.Match(line);
            if (match.Success && line.Contains("log4j:Event", StringComparison.Ordinal) &&
                !line.Contains("<log4j:Message", StringComparison.Ordinal))
            {
                _inEvent = true;
                _event.Clear();
                _event.Append(line);
                if (line.Contains("</log4j:Event>", StringComparison.Ordinal)) return Flush();
                return Array.Empty<string>();
            }

            return new[] { Redact(line) };
        }

        _event.Append('\n').Append(line);
        if (!line.Contains("</log4j:Event>", StringComparison.Ordinal)) return Array.Empty<string>();
        return Flush();
    }

    private IEnumerable<string> Flush()
    {
        _inEvent = false;
        var raw = _event.ToString();
        _event.Clear();

        var open = EventOpen.Match(raw);
        if (!open.Success) return new[] { Redact(raw) };

        var attrs = open.Groups[1].Value;
        var logger = Attr(attrs, "logger");
        var level = Attr(attrs, "level");
        var thread = Attr(attrs, "thread");
        var time = TimeOf(Attr(attrs, "timestamp"));

        var message = MessageCdata.Match(raw);
        var text = message.Success
            ? message.Groups[1].Value
            : MessagePlain.Match(raw) is { Success: true } plain
                ? plain.Groups[1].Value
                : "";

        var throwable = ThrowableCdata.Match(raw);
        if (throwable.Success) text += "\n" + throwable.Groups[1].Value;

        var lines = new List<string>();
        var prefix = $"[{time}] [{thread}/{level}] [{ShortLogger(logger)}]";
        var parts = text.Replace("\r\n", "\n").Split('\n');
        for (var index = 0; index < parts.Length; index++)
        {
            var part = Redact(parts[index]);
            lines.Add(index == 0 ? $"{prefix} {part}" : "    " + part);
        }

        return lines;
    }

    private static string Attr(string attrs, string name)
    {
        var match = Regex.Match(attrs, $@"\b{name}\s*=\s*""([^""]*)""");
        return match.Success ? match.Groups[1].Value : "";
    }

    private static string TimeOf(string timestamp)
    {
        if (long.TryParse(timestamp, out var millis))
        {
            var time = DateTimeOffset.FromUnixTimeMilliseconds(millis).ToLocalTime();
            return time.ToString("HH:mm:ss");
        }

        return DateTime.Now.ToString("HH:mm:ss");
    }

    private static string ShortLogger(string logger)
    {
        if (logger.Length == 0) return "game";
        var dot = logger.LastIndexOf('.');
        return dot >= 0 && dot + 1 < logger.Length ? logger[(dot + 1)..] : logger;
    }
}
