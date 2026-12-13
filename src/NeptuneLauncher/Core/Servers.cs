namespace Neptune;

public sealed class ServerStore
{
    private readonly Paths _paths;
    private readonly InstanceStore _instances;

    public ServerStore(Paths paths, InstanceStore instances)
    {
        _paths = paths;
        _instances = instances;
    }

    private string ListFile(string instanceId) => Path.Combine(_paths.InstanceDir(instanceId), "servers.json");

    public List<ServerEntry> Load(string instanceId) =>
        Json.Load(ListFile(instanceId), new List<ServerEntry>());

    /// <summary>Keeps servers.json as the source of truth and mirrors it to servers.dat for the game.</summary>
    public List<ServerEntry> Save(string instanceId, IEnumerable<ServerEntry> servers)
    {
        var clean = servers
            .Select(server => new ServerEntry
            {
                Name = string.IsNullOrWhiteSpace(server.Name) ? server.Ip.Trim() : server.Name.Trim(),
                Ip = server.Ip.Trim()
            })
            .Where(server => server.Ip.Length > 0)
            .ToList();

        Json.Save(ListFile(instanceId), clean);
        File.WriteAllBytes(_instances.ServersDatPath(instanceId), Nbt.ServersDat(clean));
        return clean;
    }
}
