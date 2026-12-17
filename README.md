# Neptune Launcher

NOT AN OFFICIAL MINECRAFT PRODUCT. NOT APPROVED BY OR ASSOCIATED WITH MOJANG OR MICROSOFT

An open Modding launcher written in C# with Avalonia. One app for Windows, Arch and Ubuntu. Each instance keeps its
own folder, Modrinth and CurseForge are built in, and your usual setup can be saved as a template.

## Features

- **Instances** — one folder per instance, with its own mods, resource packs, shaders and worlds.
- **Settings** — accounts (offline for testing, Microsoft for online play), Java, memory and API keys.
- **Mods** — search Modrinth (no key needed) or CurseForge (API key needed) and install a matching file in one click.
  The instance detail page checks for newer compatible files, updates a mod, and disables, enables or removes it.
- **Servers** — keep a server list for the instance you pick, write it to `servers.dat` before the game starts, and join one straight from its **Play** button.
- **Templates** — save the mods, packs and shaders of an instance; a new instance from that template gets them all.
- **Loaders** — vanilla, Fabric, Forge and NeoForge.

## Requirements

- .NET 9 SDK to build and run from source.
- Java 21 for Minecraft 1.20.5 and newer, Java 17 for older versions. The launcher picks the release the version
  needs, warns before starting when it only finds another one, and Settings lets you set a path by hand.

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

## Windows installer

Releases include `NeptuneLauncher-<version>-win-x64-setup.exe`, an Inno Setup installer with the installer icon from the brand pack.
It installs the launcher per user by default, adds Start menu and optional desktop shortcuts, and shows the Terms of Use and legal notices before installing.

Rebuild it on Windows from the repository root:

```powershell
powershell -ExecutionPolicy Bypass -File installer\windows\build.ps1
```

The script publishes a self-contained `win-x64` build, then runs Inno Setup 7 (`ISCC.exe`).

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

Offline accounts work without setup. Online play needs a Microsoft sign-in, which runs through the device code flow: the
launcher shows a short code, you type it on the Microsoft page, and no password reaches the app.

**Players.** Once the build carries a client ID, Settings → Accounts → **Sign in with Microsoft** is all it takes; nobody has to
create an Azure app. The refresh token is stored in `accounts.json` in plain text, so keep the data folder private.

**Publishing a build.** A client ID identifies the app on the Microsoft consent page. It is public, not a secret, and it
belongs to whoever ships the launcher. One registration serves every player, and it never changes per release:

1. Open the [Azure portal](https://portal.azure.com) and go to **App registrations** → **New registration**.
2. Name it after the launcher. Under **Supported account types** pick **Personal Microsoft accounts only**.
3. Open **Authentication** → **Advanced settings** → set **Allow public client flows** to **Yes**. No secret and no
   redirect URI are needed for the device code flow.
4. Copy the **Application (client) ID** into `MicrosoftAuth.DefaultClientId` in `Core/MicrosoftAuth.cs`.
5. Since 2022 Minecraft refuses unapproved apps with HTTP 403 `Invalid app registration`. Submit the client ID once at
   [aka.ms/mce-reviewappid](https://aka.ms/mce-reviewappid) so Mojang allow-lists it; approval usually takes days. Every
   build already carrying that ID works after approval, with nothing to rebuild.

Until the ID is approved the sign-in fails with a message saying so. Settings → Microsoft client ID overrides the
built-in ID, which is what forks and local tests should use rather than borrowing another launcher's ID.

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
- Modpacks install into a new instance that matches the pack (Minecraft version and loader). Modrinth packs (.mrpack) and CurseForge packs (zip, API key needed) are supported; Quilt packs are not.
- Updates are checked manually from the instance detail page; they are not installed in the background.

## Checks

```bash
dotnet build src/NeptuneLauncher
dotnet run --project src/NeptuneLauncher -- --smoke
```

The smoke run downloads a real Minecraft version, then checks the classpath, the natives, the assets, Modrinth search,
`servers.dat` and the launch arguments. It writes to `.smoke-data/`, which git ignores.

Add `NEPTUNE_SMOKE_FORGE=1` to also run the Forge installer and check the resulting classpath and JVM arguments.

## Legal

See `TERMS.md` for the Terms of Use and `LEGAL.md` for the legal notices and privacy information.

Minecraft is a trademark of Mojang Synergies AB. The name appears here only to say what the launcher runs, and the
launcher is not an official Minecraft product. The launcher ships no Mojang code, art, sound or data: like any launcher,
it downloads the game files from Mojang's servers with the account the player signs in with.

Microsoft sign-in uses the OAuth device code flow. The launcher never sees a password and keeps the tokens Microsoft
returns on the player's own machine, in `accounts.json`. The client ID in `Core/MicrosoftAuth.cs` names the app on the
Microsoft consent page; it is public, not a secret, and it belongs to whoever publishes the build. Minecraft refuses
unapproved client IDs, so each published ID needs the Mojang allow-list described above.

The name `Neptune Launcher` and the code in this repository are the only things distributed here. Nothing suggests that
Mojang, Microsoft or the Minecraft brand endorses this project.

## Versioning

Releases follow SemVer: `MAJOR.MINOR.PATCH`, tagged `vX.Y.Z`, with no build counter and no date in the version.

- **PATCH** for fixes, documentation and small interface corrections.
- **MINOR** for new features: a loader, a screen, an integration.
- **MAJOR** for a change players must act on, such as a data layout that needs migrating, or the 1.0.0 release.

The single source is `<Version>` in `src/NeptuneLauncher/NeptuneLauncher.csproj`. Settings → About reads it, so no code
hardcodes a number, and a tag has to match it exactly. The project stays below `1.0.0` until Mojang approves the built-in
client ID and a real launch has been tested; the current version is `0.5.6`.

## License

MIT. See `LICENSE`.
