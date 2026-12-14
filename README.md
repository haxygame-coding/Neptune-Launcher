# Neptune Launcher

NOT AN OFFICIAL MINECRAFT PRODUCT. NOT APPROVED BY OR ASSOCIATED WITH MOJANG OR MICROSOFT

An open Modding launcher written in C# with Avalonia. One app for Windows, Arch and Ubuntu. Each instance keeps its
own folder, Modrinth and CurseForge are built in, and your usual setup can be saved as a template.

## Features

- **Instances** — one folder per instance, with its own mods, resource packs, shaders and worlds.
- **Accounts** — offline accounts for testing and Microsoft accounts for online play.
- **Mods** — search Modrinth (no key needed) or CurseForge (API key needed) and install a matching file in one click.
- **Servers** — keep a server list for the instance you pick, write it to `servers.dat` before the game starts, and join one straight from its **Play** button.
- **Templates** — save the mods, packs and shaders of an instance; a new instance from that template gets them all.
- **Loaders** — vanilla, Fabric, Forge and NeoForge.

## Requirements

- .NET 9 SDK to build and run from source.
- Java 21 for Minecraft 1.20.5 and newer, Java 17 for older versions. The launcher picks the newest Java it finds, and
  Settings lets you set a path by hand.

## Run from source

```bash
dotnet build src/NeptuneLauncher
dotnet run --project src/NeptuneLauncher
```

Build a single folder you can copy to another machine:

```bash
dotnet publish src/NeptuneLauncher -c Release -r win-x64 --self-contained false
dotnet publish src/NeptuneLauncher -c Release -r linux-x64 --self-contained false
```

Both need the .NET 9 desktop runtime on the target machine. Add `--self-contained true` to ship the runtime too.

## Data location

- Windows: `%APPDATA%\NeptuneLauncher`
- Linux: `$XDG_DATA_HOME/NeptuneLauncher`, or `~/.local/share/NeptuneLauncher`

```
instances/<id>/      instance.json, mods/, resourcepacks/, shaderpacks/, saves/, servers.dat
templates/           one JSON file per template
versions/            client jars
libraries/           library jars
assets/              asset index and objects
natives/             extracted native libraries
accounts.json        accounts and the active one
settings.json        Java, memory and API keys
```

Set `NEPTUNE_DATA_DIR` to use another folder, for example for a test run.

## Microsoft sign-in

Offline accounts work without setup. For online play you need an Azure app that allows public clients:

1. Open the [Azure portal](https://portal.azure.com) and go to **App registrations** → **New registration**.
2. Name it anything. Under **Supported account types** pick **Personal Microsoft accounts only**.
3. Open **Authentication** → **Advanced settings** → set **Allow public client flows** to **Yes**.
4. Copy the **Application (client) ID** and paste it in Settings → Microsoft client ID.

Then open Accounts → **Sign in with Microsoft**. The launcher shows a code, you enter it on the Microsoft page, and the
account appears in the list. The refresh token is stored in `accounts.json` in plain text, so keep the data folder
private.

## CurseForge search

Modrinth works out of the box. CurseForge needs a free API key:

1. Create an account at [console.curseforge.com](https://console.curseforge.com).
2. Create an API key and paste it in Settings → CurseForge API key.

CurseForge blocks automatic downloads for some authors. When a file has no download link, the launcher hides it.

## Loaders

Fabric profiles come from the Fabric meta API and are ready in a second. Forge and NeoForge have no such profile:
the first launch of an instance runs their official installer with the chosen Java, which downloads the loader into
`libraries/` and `versions/`. That first launch takes longer, and the loader build is picked when the instance is
created.

## Limitations

- A Forge or NeoForge instance needs Java and an internet connection on its first launch to run the installer.
- Instances do not install modpacks. Install mods one by one, or save a template and reuse it.
- The launcher does not check for mod updates after install.

## Checks

```bash
dotnet build src/NeptuneLauncher
dotnet run --project src/NeptuneLauncher -- --smoke
```

The smoke run downloads a real Minecraft version, then checks the classpath, the natives, the assets, Modrinth search,
`servers.dat` and the launch arguments. It writes to `.smoke-data/`, which git ignores.

## License

MIT. See `LICENSE`.
