# Agent instructions

This file tells an AI coding agent how to work in this repository.

## Commit rules

- Write commit messages in English, in the imperative mood, with a conventional prefix:
  `feat:`, `fix:`, `docs:`, `chore:`, `refactor:`, `test:`.
- One commit is one change. The subject line is 72 characters or less and describes the result, not the steps.
- Never add a co-author trailer, an AI signature, or any tool credit to a commit.
- Never advertise a tool, service, product or agent in commits, code, comments or documentation.
- Never push, publish or open a pull request without explicit approval. When you ask for approval, paste the exact
  commit messages and the target branch.

## Language

- Everything inside the repository is in English: code, identifiers, comments, documentation, commit messages, issue
  and pull request text.
- Talk to the user in the language they use.

## Code conventions

- C# on .NET 9, nullable reference types on, no external packages other than Avalonia.
- The app is one process: no separate backend, no JavaScript. All work happens in `NeptuneLauncher`.
- Keep the interface plain: flat panels, thin borders, no gradients, no drop shadows, no large corner radii.
- A view is a `UserControl` that receives the `MainWindow` shell in its constructor and implements `IView.Activate()`
  to reload when it becomes visible. There is no MVVM framework and no dependency injection container.
- Long work runs with `async`/`await` in the core classes. Views call the core and show errors through
  `MainWindow.SetStatus(text, error: true)`.
- Never log access tokens, refresh tokens or API keys.

## Layout

```
src/NeptuneLauncher/
  Core/            Paths, JSON store, downloads, settings
  Core/Accounts.cs Account store, offline UUIDs
  Core/MicrosoftAuth.cs  device code flow
  Core/Mojang.cs   version manifest, libraries, assets, natives
  Core/Fabric.cs   Fabric loader profiles
  Core/Launcher.cs argument building and the game process
  Core/Instances.cs, Templates.cs, Servers.cs, Mods.cs, Nbt.cs
  Views/           one UserControl per screen
  MainWindow.axaml shell, navigation, status bar, log panel
```

## Checks

- `dotnet build src/NeptuneLauncher` must pass before a commit that touches C#.
- `dotnet run --project src/NeptuneLauncher -- --smoke` checks the game pipeline against the live APIs. It writes to
  `.smoke-data/` (ignored by git).
