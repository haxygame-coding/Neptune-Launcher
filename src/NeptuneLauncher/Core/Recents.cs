namespace Neptune;

public sealed class RecentServer
{
    public string InstanceId { get; set; } = "";
    public string Name { get; set; } = "";
    public string Ip { get; set; } = "";
    public long LastPlayed { get; set; }
}

/// <summary>Servers joined from the launcher, newest first. Instances keep their own <see cref="Instance.LastPlayed"/>.</summary>
public sealed class RecentStore
{
    public const int MaxEntries = 8;

    private readonly Paths _paths;

    public RecentStore(Paths paths) => _paths = paths;

    public List<RecentServer> Load() =>
        Json.Load(_paths.RecentsFile, new List<RecentServer>())
            .Where(entry => entry.Ip.Length > 0)
            .OrderByDescending(entry => entry.LastPlayed)
            .ToList();

    /// <summary>Moves the server to the top of the list, so replaying it does not add a second row.</summary>
    public List<RecentServer> Record(string instanceId, string name, string ip)
    {
        var cleanIp = ip.Trim();
        var cleanName = string.IsNullOrWhiteSpace(name) ? cleanIp : name.Trim();
        if (cleanIp.Length == 0) return Load();

        var entries = Load();
        entries.RemoveAll(entry => entry.InstanceId == instanceId && entry.Ip == cleanIp);
        entries.Insert(0, new RecentServer
        {
            InstanceId = instanceId,
            Name = cleanName,
            Ip = cleanIp,
            LastPlayed = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()
        });

        if (entries.Count > MaxEntries) entries.RemoveRange(MaxEntries, entries.Count - MaxEntries);
        Json.Save(_paths.RecentsFile, entries);
        return entries;
    }

    public static string Ago(long unixMilliseconds)
    {
        var played = DateTimeOffset.FromUnixTimeMilliseconds(unixMilliseconds);
        var span = DateTimeOffset.UtcNow - played;

        if (span < TimeSpan.FromMinutes(1)) return Loc.T("Model_JustNow");
        if (span < TimeSpan.FromHours(1)) return Loc.F("Model_MinAgo", (int)span.TotalMinutes);
        if (span < TimeSpan.FromDays(1)) return Loc.F("Model_HAgo", (int)span.TotalHours);
        if (span < TimeSpan.FromDays(7)) return Loc.F("Model_DAgo", (int)span.TotalDays);
        return played.LocalDateTime.ToString("d MMM yyyy");
    }
}
