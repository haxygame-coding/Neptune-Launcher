<p align="center">
  <img src="src/NeptuneLauncher/Assets/neptune-launcher-icon.png" alt="Neptune Launcher logo" width="144" />
</p>

<h1 align="center">Neptune Launcher</h1>

<p align="center">
  <a href="src/NeptuneLauncher/NeptuneLauncher.csproj"><img src="https://img.shields.io/badge/version-0.6.11-blue" alt="Version 0.6.11" /></a>
  <a href="LICENSE"><img src="https://img.shields.io/badge/license-MIT-green" alt="License MIT" /></a>
  <img src="https://img.shields.io/badge/platform-Windows%20%7C%20Linux-lightgrey" alt="Platform Windows and Linux" />
  <img src="https://img.shields.io/badge/.NET-9.0-512BD4" alt=".NET 9.0" />
</p>

> **Development build.** This project is a work in progress below `1.0.0`. The data layout, interfaces and
> behaviours can still change between releases. Keep a backup of your data folder before updating.

An open-source launcher for Minecraft: Java Edition, written in C# with Avalonia. One app for Windows and Linux.
Each instance keeps its own folder, Modrinth and CurseForge are built in, Java is picked and installed
automatically, and a working setup can be saved as a template.

NOT AN OFFICIAL MINECRAFT PRODUCT. NOT APPROVED BY OR ASSOCIATED WITH MOJANG OR MICROSOFT.

## Features

- **Instances** — one folder per instance, with its own mods, resource packs, shaders and worlds.
- **Automatic Java management** — the launcher reads the required release from the Minecraft version JSON,
  picks the matching runtime and can download a portable JRE when it is missing. See [Java management](#java-management).
- **Mods** — search Modrinth (no key needed) or CurseForge (API key needed) and install a matching file in one click.
  The instance detail page checks for newer compatible files, updates a mod, and disables, enables or removes it.
- **Modpacks** — install Modrinth packs (`.mrpack`) or CurseForge packs (zip, API key needed) into a new instance that
  matches the pack (Minecraft version and loader). Quilt packs are not supported.
- **Accounts** — offline accounts for local testing, Microsoft accounts for online play (device code flow).
- **Servers** — keep a server list for the instance you pick, write it to `servers.dat` before the game starts, and
  join one straight from its **Play** button.
- **Templates** — save the mods, packs and shaders of an instance; a new instance from that template gets them all.
- **Loaders** — vanilla, Fabric, Forge and NeoForge.
- **Settings** — accounts, Java, memory, API keys and the list of installed Java runtimes.
- **Launcher updates** — checks GitHub releases at startup, shows the release notes and installs a newer version in one click.

## Java management

The launcher keeps portable Java runtimes in `java/` inside its data folder, one folder per major release:

```
java/8/
java/17/
java/21/
```

On launch, the launcher determines the Java release an instance needs from the `javaVersion.majorVersion` field of the
Minecraft version JSON. When the field is missing, it falls back to the version number:

- Minecraft 1.16.5 and older: Java 8
- Minecraft 1.17 to 1.20.4: Java 17
- Minecraft 1.20.5 and newer: Java 21
- Newer version schemes (for example `26.x`): read from the JSON, never guessed

Forge and NeoForge follow the Minecraft version rule: Forge on 1.16 and older needs Java 8. A Java path set by hand on an
instance always wins over the automatic choice.

Resolution order:

1. The Java path chosen for the instance, when set and present.
2. The portable runtime in `java/<major>/`.
3. A compatible Java already installed on the system (`JAVA_HOME`, `PATH`, standard install folders), with the Settings
   path preferred; the runtime is validated by running `java -version` with a timeout.
4. When no compatible Java is found, the launcher offers to download the portable Eclipse Temurin JRE from the Adoptium
   API. The download shows a progress bar, verifies the SHA-256 checksum, resumes after a cut, and extracts into
   `java/<major>/`.

The launch log states which Java was chosen and why, for example:
`MC 1.20.1 requires Java 17 → java/17 (...)`.

Settings → **Java / JDK installed** lists every detected runtime (portable and system) with its major and full version,
vendor, architecture, folder and origin. Each row can be opened in the file manager; portable runtimes can be deleted
after confirmation. Missing runtimes can be downloaded from the same panel, and **Rescan** refreshes the list.

## Requirements

- .NET 9 SDK to build and run from source, or the .NET 9 desktop runtime for a published build.
- Java is managed automatically. A system Java is used when present; otherwise the launcher offers to download the
  required portable runtime.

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
It installs the launcher per user by default, adds Start menu and desktop shortcuts (the desktop shortcut is checked by default and can be unchecked), and shows the Terms of Use and legal notices before installing.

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
java/<major>/        portable Java runtimes (8, 17, 21, ...)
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

The launcher uses `consumers` as tenant, the scope `XboxLive.signin offline_access`, and sends every request to
`/devicecode` and `/token` as a form-encoded POST. Redirects are not followed automatically, so a POST is never turned
into a GET. Sign-in errors are reported with a clear message for each step (Microsoft OAuth, Xbox Live, XSTS, Minecraft
profile), including accounts without an Xbox profile, child accounts that need family approval and unsupported countries.
Access tokens and refresh tokens are never written to the log.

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
- Modpacks install into a new instance that matches the pack (Minecraft version and loader). Modrinth packs (.mrpack) and
  CurseForge packs (zip, API key needed) are supported; Quilt packs are not.
- Updates are checked manually from the instance detail page; they are not installed in the background.
- The portable Java download uses Eclipse Temurin (Adoptium) and needs an internet connection.

## Project structure

```
src/NeptuneLauncher/
  Core/                     launcher services and game pipeline
    Paths.cs                data folder layout
    JavaStore.cs            java/<major> layout helpers
    JavaRuntimeService.cs   runtime scan, resolution, download and checksum
    Launcher.cs             Java selection, argument building, game process
    MicrosoftAuth.cs        device code flow, Xbox Live, XSTS, Minecraft profile
    Mojang.cs               version manifest, libraries, assets, natives
    Fabric.cs, Forge.cs     loader profiles and installers
    Instances.cs            instance store and creation
    Templates.cs            template store
    Servers.cs, Recents.cs  server list and recent servers
    Mods.cs                 Modrinth and CurseForge search and downloads
    Accounts.cs             account store and offline UUIDs
    SettingsStore.cs        settings.json and system Java detection
    Downloader.cs           HTTP download with resume
    Updates.cs              launcher update check, installer download and version compare
  Views/                    one UserControl per screen and the dialogs
  UI/                       front-end kit: tokens, theme, icons, localization and its README
    README.md               how to build or rework screens with the UI kit
    Tokens.axaml            colors, brushes, typography, spacing, radii
    Theme.axaml             control and class styles
    Icons.axaml             the vector icon set
    Localization.cs         language loader (texts live in Languages/*.json)
  Languages/                one JSON per language: UI texts, dev warning, release notes
  Assets/                   fonts, icons and licences
  LauncherContent.cs        editable values: Discord IDs, webhook, Microsoft ID, Home switches
  MainWindow.axaml(.cs)     shell, navigation, status bar and log panel
installer/windows/          Inno Setup installer and build script
```

## Contributing

Issues and pull requests are welcome. Keep changes focused, follow the code style of the project, write code,
comments and documentation in English, and run `dotnet build src/NeptuneLauncher` before opening a pull request.
Do not add new third-party packages unless they are necessary. Never commit tokens, API keys or personal data.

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
client ID and a real launch has been tested; the current version is `0.6.11`.

## License

MIT. See `LICENSE`.
