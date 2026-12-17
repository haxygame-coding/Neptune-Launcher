namespace Neptune;

/// <summary>Owns the stores and the current selection. Views read from it and ask the shell to reload.</summary>
public sealed class AppState
{
    public AppState()
    {
        Paths = new Paths();
        Settings = new SettingsStore(Paths);
        Accounts = new AccountStore(Paths);
        Fabric = new FabricClient(Paths);
        Forge = new ForgeClient(Paths);
        Instances = new InstanceStore(Paths, Fabric, Forge);
        Templates = new TemplateStore(Paths, Instances);
        Servers = new ServerStore(Paths, Instances);
        Recents = new RecentStore(Paths);
        Mods = new ModsClient(Settings, Instances);
        Mojang = new MojangClient(Paths);
        Java = new JavaRuntimeService(Paths, Settings, Mojang);
        Launcher = new LauncherService(Paths, Settings, Accounts, Servers, Instances, Mojang, Fabric, Forge, Recents, Java);
    }

    public Paths Paths { get; }
    public SettingsStore Settings { get; }
    public AccountStore Accounts { get; }
    public InstanceStore Instances { get; }
    public TemplateStore Templates { get; }
    public ServerStore Servers { get; }
    public RecentStore Recents { get; }
    public ModsClient Mods { get; }
    public MojangClient Mojang { get; }
    public JavaRuntimeService Java { get; }
    public FabricClient Fabric { get; }
    public ForgeClient Forge { get; }
    public LauncherService Launcher { get; }

    public List<Instance> InstanceList { get; private set; } = new();
    public List<Template> TemplateList { get; private set; } = new();
    public string? SelectedInstanceId { get; set; }

    public Instance? SelectedInstance =>
        InstanceList.FirstOrDefault(instance => instance.Id == SelectedInstanceId) ?? InstanceList.FirstOrDefault();

    public Account? ActiveAccount => Accounts.Active;

    public void Reload()
    {
        Paths.Ensure();
        Settings.Load();
        Accounts.Load();
        InstanceList = Instances.LoadAll();
        TemplateList = Templates.LoadAll();

        if (SelectedInstanceId is null || InstanceList.All(instance => instance.Id != SelectedInstanceId))
        {
            SelectedInstanceId = InstanceList.FirstOrDefault()?.Id;
        }
    }
}
