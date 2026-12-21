# Neptune UI kit

Everything the front end shares lives in this folder. A new screen or a full redesign should only use
what is described here; nothing else is needed. Read this file before you touch a view.

```
src/NeptuneLauncher/UI/
  Tokens.axaml       colors, brushes, fonts, type scale, spacing, radii, strokes (resources)
  Theme.axaml        styles for every control and every class used by the screens
  Icons.axaml        the vector icon set (StreamGeometry, 24x24 grid)
  Localization.cs    Loc loader and {loc:Tr Key} markup extension (reads ../Languages/*.json)
  README.md          this guide
```

The translated texts themselves are in `../Languages/` (`en.json`, `fr.json`). See the Localization section below.

These files are loaded once, in `App.axaml`:

- `Tokens.axaml` and `Icons.axaml` go into `Application.Resources` (lookup with `{DynamicResource}` / `{StaticResource}`).
- `Theme.axaml` goes into `Application.Styles`.

The screens themselves are in `../Views/` (one `UserControl` per screen, one `Window` per dialog) and the shell is
`../MainWindow.axaml(.cs)`. This kit has no runtime theme switch: to change the look, edit these files and every screen
follows.

## Rules for any new or reworked screen

1. Use tokens only. No raw colors, font sizes, radii or paddings in a view. Write
   `Foreground="{DynamicResource TextSecondaryBrush}"`, never `Foreground="#B3C2D0"`.
2. Use classes from `Theme.axaml` for every control (buttons, cards, badges, rows, inputs). Add a new class to
   `Theme.axaml` instead of styling one control inline in a screen.
3. Flat design: no gradients, no drop shadows, no large radii. Elevation comes from the surface steps
   (`Canvas` → `Surface` → `SurfaceRaised` → `SurfaceHover` → `SurfaceSelected`).
4. The accent (`AccentBrush`, trident cyan) is for the main action, the active nav marker, the focus ring and the logo.
   Do not use it for decoration or body text.
5. Never write text directly in a view. Use `{loc:Tr Key}` in XAML and `Loc.T("Key")` / `Loc.F("Key", args)` in code.
   Add every new text to `Languages/en.json` and `Languages/fr.json` (and to any other language file).
6. Views are created in code (`MainWindow.Show`), not by dependency injection or MVVM. A view receives the
   `MainWindow` shell in its constructor and implements `IView.Activate()` to reload its data.
7. Long work is `async` in `Core/`. Views call the core, show errors with `_shell.Report(error)` and status text
   with `_shell.SetStatus(...)`.
8. Icons are `Path` controls using a `StaticResource Icon*` geometry, `Stretch="Uniform"`, `StrokeThickness="1.6"` to
   `2`, round caps and joins. No bitmap icons except the launcher logo and instance icons.

## Tokens (`Tokens.axaml`)

### Colors and brushes

Every color has a matching brush; views use the brush name.

| Use | Color key | Brush key |
| --- | --- | --- |
| Window / page background | `ColorCanvas` | `CanvasBrush` |
| Sidebar | `ColorSidebar` | `SidebarBrush` |
| Panels, rows, cards | `ColorSurface` | `SurfaceBrush` |
| Raised blocks, hero card, chips, hovered card | `ColorSurfaceRaised` | `SurfaceRaisedBrush` |
| Hover | `ColorSurfaceHover` | `SurfaceHoverBrush` |
| Selected item, active segment | `ColorSurfaceSelected` | `SurfaceSelectedBrush` |
| Thin borders and dividers | `ColorBorderSubtle` | `BorderSubtleBrush` |
| Control borders | `ColorBorderStrong` | `BorderStrongBrush` |
| Main text | `ColorTextPrimary` | `TextPrimaryBrush` |
| Secondary text, muted buttons | `ColorTextSecondary` | `TextSecondaryBrush` |
| Labels, hints, captions | `ColorTextMuted` | `TextMutedBrush` |
| Disabled text | `ColorTextDisabled` | `TextDisabledBrush` |
| Accent / main action | `ColorAccent` (+ `Hover`, `Pressed`) | `AccentBrush`, `AccentHoverBrush`, `AccentPressedBrush` |
| Text on accent | `ColorOnAccent` | `OnAccentBrush` |
| Focus ring | `ColorAccent` | `FocusBrush` |
| Danger | `ColorDanger` (+ surface, border) | `DangerBrush`, `DangerSurfaceBrush`, `DangerBorderBrush` |
| Warning | `ColorWarning` (+ surface, border) | `WarningBrush`, `WarningSurfaceBrush`, `WarningBorderBrush` |
| Success | `ColorSuccess` (+ surface, border) | `SuccessBrush`, `SuccessSurfaceBrush`, `SuccessBorderBrush` |
| Loaders | `ColorLoaderVanilla/Fabric/Forge/NeoForge` | `LoaderVanillaBrush`, `LoaderFabricBrush`, `LoaderForgeBrush`, `LoaderNeoForgeBrush` |
| Modal scrim | `ColorScrim` | `ScrimBrush` |
| Accent tint | `ColorAccentSoft` | `AccentSoftBrush` |

### Typography

| Resource | Value |
| --- | --- |
| `FontDisplay` | Chakra Petch (embedded in `Assets/Fonts`) — titles, headings, section labels, big numbers |
| `FontBody` | IBM Plex Sans (embedded) — body text, buttons, inputs |
| `FontMono` | Cascadia Mono fallback list — paths and code |
| `FontSizeDisplay` / `Title` / `Heading` / `Subtitle` / `Body` / `Caption` | 32 / 24 / 18 / 15 / 14 / 13 |
| `FontWeightDisplay` / `Heading` / `Strong` / `Body` / `Caption` | SemiBold / SemiBold / SemiBold / Normal / Medium |

Text classes (put on a `TextBlock`): `display`, `title`, `heading`, `subtitle`, `section`, `label`, `muted`, `caption`,
`mono`, `danger`, `warning`, `success`. Example: `<TextBlock Text="{loc:Tr Nav_Home}" Classes="heading" />`.

### Spacing, shape, strokes

- Spacing scale: `Space1` 4, `Space2` 8, `Space3` 12, `Space4` 16, `Space5` 24, `Space6` 32, `Space7` 48, `Space8` 64.
- Padding presets: `PaddingBadge` (8,2), `PaddingControl` (12,8), `PaddingCard` (16), `PaddingPanel` (24),
  `PaddingScreen` (24), and thickness helpers `ThicknessNone`, `ThicknessBottom`, `ThicknessTop`, `ThicknessLeft`,
  `ThicknessFocus`.
- Radii: `RadiusXs` 2, `RadiusSm` 4, `RadiusMd` 6, `RadiusFull` 999.
- Strokes: `StrokeThin` 1, `StrokeMedium` 2, `StrokeAccent` 3.
- `ShadowNone` exists to forbid shadows.

## Styles (`Theme.axaml`)

Everyday classes, all applied with `Classes="..."`:

| Class | Where | Look |
| --- | --- | --- |
| `card` (+ `interactive` for hover) | `Border` | Surface panel with 1 px border, radius 6, padding 16 |
| `panel` | `Border` | Same, padding 20; used for settings blocks and side notes |
| `row` | `Border` | List row: radius 4, padding 12, bottom margin 8 |
| `hero` | `Border` | Raised panel for the main card, padding 24 |
| `empty` | `Border` | Empty-state block, centered content, padding 32 |
| `toolbar` | `Border` | Top bar of the shell (canvas background, bottom border) |
| `sidebar` | `Border` | Left navigation column |
| `divider` | `Border` | 1 px horizontal line |
| `badge` (+ `accent`, `warn`, `danger`, `success`) | `Border` wrapping a `TextBlock` | Small status label |
| `chip` | `Border` wrapping a `TextBlock` | Loader chip; set `Background` to `LoaderChip` and text `Foreground` to `LoaderColor` |
| `instance-icon` (+ `large`) | `Border` | Square tile for the instance icon, 48 px or 96 px |
| `segmented` | `Border` | Container for segment buttons |

Buttons (`Button` classes):

| Class | Use |
| --- | --- |
| `primary` | One main action per area (Create, Save, Install, Launch) |
| `secondary` | Standard action with border |
| `ghost` | Low-emphasis action, icon-only buttons (`ghost icon` is 36x36) |
| `danger` | Destructive action (Remove, Delete) |
| `link` | Text-only clickable block (list rows that open a detail page) |
| `nav` (+ `active`) | Sidebar navigation buttons |
| `account` | Account button at the bottom of the sidebar |
| `seg` (+ `active`) | Segment inside `Border.segmented` |
| `play`, `hero-play` | Play button sizes |
| `icon` | Square icon button |

Controls styled globally: `Window`, `TextBlock`, `Button`, `TextBox`, `ComboBox`, `ComboBoxItem`, `ListBox`,
`ListBoxItem`, `CheckBox`, `ProgressBar`, `ToolTip`, `MenuFlyoutPresenter`, `MenuItem`. Use them without local
properties for color or border; add local properties only for layout (`Width`, `Margin`, `Grid.Column`, ...).

Inputs: `TextBox` takes `Watermark` for placeholder text; for secrets set `PasswordChar="●"`.

## Icons (`Icons.axaml`)

Available keys (use as `Data="{StaticResource IconName}"` on a `Path`):
`IconHome`, `IconInstances`, `IconMods`, `IconServers`, `IconTemplates`, `IconSettings`, `IconPlay`, `IconFolder`,
`IconRefresh`, `IconPlus`, `IconSearch`, `IconChevronLeft`, `IconChevronDown`, `IconTrash`, `IconDownload`, `IconCube`,
`IconUser`, `IconClose`, `IconInfo`, `IconServer`, `IconCheck`, `IconWarning`, `IconSliders`, `IconMore`, `IconStar`.

Stroke icons: set `Stroke="{DynamicResource TextMutedBrush}"`, `StrokeThickness="1.8"`, `StrokeLineCap="Round"`,
`StrokeJoin="Round"`. Filled icons such as `IconPlay` use `Fill`.

To add an icon, add one `StreamGeometry` line to `Icons.axaml` on a 24x24 grid, then use it like the others.

## Localization (`Localization.cs` + `Languages/*.json`)

```xml
<TextBlock Text="{loc:Tr Set_Java}" />
<TextBox Watermark="{loc:Tr Set_JavaWatermark}" />
```

```csharp
_shell.SetStatus(Loc.T("MW_SettingsSaved"));
_shell.SetStatus(Loc.F("MW_Launched", instance.Name));
```

One JSON file per language in `src/NeptuneLauncher/Languages/`. The name of the file is the language code
(`en.json` -> `"en"`). `Localization.cs` only loads them: `Loc.T` reads the key in `strings`, falls back to English,
then to the key itself.

```json
{
  "name": "English",
  "releaseNotes": [
    {
      "version": "0.6.8",
      "headline": "Short title shown on Home",
      "items": ["First change", "Second change"]
    }
  ],
  "strings": {
    "Nav_Home": "Home",
    "DevWarning_Title": "DEVELOPMENT BUILD",
    "DevWarning_Headline": "This is a development version. Critical bugs are possible.",
    "DevWarning_Text": "Neptune Launcher {0} is a work in progress..."
  }
}
```

- `name` is the label shown in the Settings language selector, written in that language.
- `releaseNotes` feeds the "What's new" panel; add one entry per shipped version (same version as the csproj).
- `DevWarning_*` are the red banner texts on Home; `{0}` is replaced by the launcher version.
  `LauncherContent.ShowDevelopmentWarning` and `ShowReleaseNotes` hide the banner and the notes for a stable release.
- `strings` holds every interface key. Keys are grouped by prefix: `Nav_`, `Head_` (shell), `MW_` (main window),
  `Home_`, `Inst_`, `Detail_`, `Srv_`, `Tpl_`, `Mods_`, `Dlg_`, `Acc_`, `Set_`, `Model_` (computed labels in models),
  `Core_`, `Launch_`, `Rpc_`, `Rev_`, `DevWarning_`.
- To add a text: add the key to `en.json` and `fr.json` (and to the other language files). The English file is the fallback.
- To add a language: copy `en.json` to `XX.json`, translate the values, set `name`. It appears in Settings without code
  changes. Set `Settings.Language` default if it should be proposed first.
- Placeholders use `{0}`, `{1}`, ... with `Loc.F`; XAML keys never take arguments.
- The folder `Languages/` next to the exe is read first, so a JSON file can be edited without rebuilding. The same files
  are embedded in the exe as a fallback when the folder is missing.
- `Loc.Language` holds the active code. It is read before the shell loads its XAML; `MainWindow.OnSettingsSaved()`
  rebuilds the shell and the current view when the language changes.
- The XAML namespace is `xmlns:loc="clr-namespace:Neptune"`.

## Shell and screens

- `MainWindow` owns the sidebar, the top toolbar (title, hint, instance picker, Play, Stop, folder), the log panel
  and the status bar. It creates each view with `new XView(this)` on first use, caches it in `_views`, and calls
  `IView.Activate()` when the view is shown or the data changed.
- Navigation entries and header titles/hints are declared in `MainWindow.axaml.cs` (`Navigation`, `Headers`,
  `NavIcons`). Add the key of the new screen in all three, add its case in `MainWindow.Show`, and add its view.
- A view is a `UserControl` pair: `Views/MyView.axaml` and `Views/MyView.axaml.cs`. Put binding models and row records
  at the bottom of the code-behind. Keep `ObservableCollection` fields and bind `ItemsSource` once in the constructor;
  clear and refill them in `Activate()`. Do not replace `ItemsSource` on every refresh.
- Dialogs are `Window` classes in `Views/`, with `WindowStartupLocation="CenterOwner"`,
  `Background="{DynamicResource CanvasBrush}"` and a `CanResize="False"` small size. Return results with `Close(value)`
  and read them with `await dialog.ShowDialog<T>(shell)`. Reuse `ConfirmDialog` for yes/no questions.
- Data and logic come from `AppState` (`_shell.State`): `Instances`, `Settings`, `Accounts`, `Mods`, `Launcher`,
  `Mojang`, `Java`, `Fabric`, `Forge`, `Servers`, `Recents`, `Templates`.

### Checklist for a new screen

1. Add `Views/NameView.axaml` + `.axaml.cs` implementing `IView`, following the rules above.
2. Add the `Nam_` keys to `Languages/en.json` and `Languages/fr.json` (and the other language files).
3. Register the screen in `MainWindow.axaml.cs`: `Navigation`, `Headers`, `NavIcons`, and the switch in `Show`.
4. Use only `DynamicResource` tokens, classes from `Theme.axaml`, icons from `Icons.axaml`, and `{loc:Tr ...}`.
5. Run `dotnet build src/NeptuneLauncher` and open the screen in both languages.

## Quick reference: common blocks

```xml
<!-- Section title -->
<TextBlock Text="{loc:Tr Detail_Mods}" Classes="section" />

<!-- Panel with a heading -->
<Border Classes="panel">
  <StackPanel Spacing="12">
    <TextBlock Text="{loc:Tr Set_Java}" Classes="heading" />
    <TextBlock Text="{loc:Tr Set_JavaWatermark}" Classes="label" TextWrapping="Wrap" />
    <Button Content="{loc:Tr Set_SaveSettings}" Classes="primary" />
  </StackPanel>
</Border>

<!-- Badge -->
<Border Classes="badge success">
  <TextBlock Text="{loc:Tr Set_Valid}" />
</Border>

<!-- Icon button -->
<Button Classes="ghost icon" ToolTip.Tip="{loc:Tr Detail_Options}">
  <Path Data="{StaticResource IconMore}" Width="18" Height="18" Stretch="Uniform"
        Stroke="{DynamicResource TextSecondaryBrush}" StrokeThickness="2"
        StrokeLineCap="Round" StrokeJoin="Round" />
</Button>
```

## Where NOT to look

- `Core/` is the launcher logic (downloads, Java, mods, game process). A redesign does not need it.
- `Models.cs` holds the data classes; a few display-only properties (`VersionLine`, `LoaderLine`, `MetaLine`, ...)
  build text with `Loc`. Keep that pattern or move the text to the view, but do not hardcode English there.
- `AppState.cs` wires the stores; `Program.cs` handles `--smoke` and `--prepare`.
