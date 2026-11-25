# DamageTracker
Author: Turtle-12

A mod to add an in-run damage meter for Deep Rock Galactic: Survivor. The whole mod is read only, modifies no values, and achievements should still function. 
The game itself already tracks DPS and damage values for weapons, but does not offer the granularity I wanted. This provides a classic DPS tracker experience in real-time while playing, helping you determine where status application and damage is being sourced from, and what is being effective in your build. 

There is also a timeline view at the end of the run, because I like data and it looks sick.

_Built for BepInEx 6 (IL2CPP) and installed through r2modman.
Compatible with [ModMenu](https://thunderstore.io/c/deep-rock-galactic-survivor/p/tobipolar/ModMenu/) by tobipolar_

## DPS Tracker Overlay
- One bar per damage source: each weapon, each damage over time status type, Bosco, Default Melee, each artifact and class artifact that deals damage, and an "Other sources" bar for anything not claimed yet.
- Per-second value first (DPS, or applications per second (APS) for statuses), then run total, then share of all damage and the actual real crit rate its hitting at. Every column can be turned off in settings with [ModMenu](https://thunderstore.io/c/deep-rock-galactic-survivor/p/tobipolar/ModMenu/) by tobipolar or with the config file manually. 
- Calculations all match how the game calculates existing damage tracking, so DPS and Damage Total values in-game and on the mod should always match.
- Damage over time is tracked per type, not credited directly to the weapon source itself that applied it. However, we do also track application per source, so you can still understand where the status DoT is coming from.
- Actual effective rate for crits and super crits are counted per weapon.

### How non-Native Damage Tracking is Sourced
- **Bosco:** everything Bosco does goes to one "Bosco" source.
- **Default Melee:** covers all _default_ melee damage, so the pickaxe hits, punches, and Demolisher's Rockdozer.
- **Artifacts:** artifacts will attempt to source properly, but the mod must build a case for each one to track properly if it deals any direct damage or status application (shield belts, dodge zones, ground zones, shrapnel and similar).
- **Anything unclaimed so far:** goes to "Other sources" until they have support added to the mod.

## Run Review Page
Opens automatically at the end of a run to display a timeline of the run's damage and status sources over time.
- Click a source to see its details, click its colored box to hide its line.
- Mouse wheel over the graph zooms, click the graph to pin a moment, click a depth label or a stage row to zoom to that stage.
- Tabs switch the graph between total damage, DPS and status applied. Left and Right change run.
- Hover event markers to see weapons, upgrades, overclocks, damage type changes and artifacts as they happened.
- Threat level per depth is tracked and shown on the timeline.
Each run is saved as a small JSON file in the game's persistent data folder, under `DamageTracker/runs` (on Windows, inside `AppData\LocalLow` in the game's own folder). Old runs are pruned to the number set in History settings. Nothing is exported or uploaded.

## How to Import this as a Local Mod with r2modman
1. Open r2modman and select Deep Rock Galactic Survivor.
2. Make sure BepInEx is installed in the profile. The "BepInEx pack" mod does this.
3. Run the game once with the profile so BepInEx generates its interop files. You can quit right after the main menu.
4. Go to Settings, then Profile, then "Import local mod", and pick the DamageTracker zip.
5. If you had an older DamageTracker, remove it first (Mods, then Uninstall) so no old files are left behind.
6. Start the game from r2modman.

Optional: install [ModMenu](https://thunderstore.io/c/deep-rock-galactic-survivor/p/tobipolar/ModMenu/) to change every setting from inside the game. Without it the same settings live in the config file under Config in the r2modman profile.

## Build from source
You need:
- The .NET SDK, version 6 or newer (`dotnet --version` to check).
- r2modman with a Deep Rock Galactic Survivor profile named `Default`, with BepInEx installed and the game run once. The build references the game's generated interop DLLs from that profile, so it cannot build without them. Those files are the game's, so they are not in this repository.

Build and package:
```powershell
git clone <this repository>
cd <folder>
.\package.bat
```

`package.bat` runs `package.ps1`, which builds in Release mode and writes `Turtle-12-DamageTracker-<version>.zip` next to the code. The window stays open at the end and the full output is saved to `build-log.txt`. Then import the zip into r2modman as above.

Quick developer loop: `dotnet build` builds and copies the DLL straight into the profile's `plugins\DamageTracker` folder, so you can start the game without importing a zip. (Fonts are only included by the zip.)

If your profile is not the default one or lives somewhere else, point the build at it:

```powershell
dotnet build -p:BepInExDir="D:\path\to\profile\BepInEx"
```

### Where the log is
```
%APPDATA%\r2modmanPlus-local\DeepRockGalacticSurvivor\profiles\Default\BepInEx\LogOutput.log
```

After a crash, also check `ErrorLog.log` in the same BepInEx folder, or the one r2modman shows under Settings, then Profile, then Browse profile folder.

## Settings
Every option is a normal BepInEx setting and also shows up in ModMenu.

| Section | What it controls |
| --- | --- |
| General | Enable, hide when paused, review key, debug log |
| Layout | Position, scale, panel width, bar height, row gap, max rows, minimum share, background opacity, sort order (DPS or Total), bar basis |
| Columns | Icons, header row, total, DPS, percent, crit, summary line |
| Text | Body, number and header sizes, shadow or outline and thickness, colors |
| Fonts | Body, number and header font names |
| Status | Show the status panel, show rate, show total, rows |
| History | Save runs, open the review automatically, how many runs to keep, graph sample interval |

## Fonts
Barlow Condensed (headers and body) and JetBrains Mono (numbers) are bundled in the `fonts` folder, both under the SIL Open Font License (licenses included). This game's Unity build does not allow loading a font file at runtime, so the files may not load and the Unity default font is used instead. The log says which route was tried. This is a known limitation.

## Project layout
| File | Purpose |
| --- | --- |
| `Plugin.cs` | Plugin entry point, version, and the injected component that ticks the tracker and draws the HUD and review |
| `Settings.cs` | All BepInEx config entries |
| `Model.cs` | Data types (sources, samples, events, runs), name and color tables, number formatting |
| `Tracker.cs` | The live run: damage ledger, source attribution, weapon and status tracking, calibration logging |
| `Hooks.cs` | All Harmony patches on the game's methods |
| `Hud.cs` | The in run HUD, gradients and text styles |
| `Review.cs` | The post run review screen |
| `Icons.cs` | Copies the game's sprites into textures the mod owns, and looks up damage type icons |
| `Fonts.cs` | Font lookup and loading |
| `History.cs` | Saving, loading and pruning run files |
| `package.ps1` and `package.bat` | Build and zip for r2modman |
| `manifest.json` and `icon.png` | Thunderstore package information |
| `fonts/` | Bundled fonts and licenses |

## How it works, briefly
The game's interop assembly only contains stubs, so game logic cannot be read directly. The mod patches a small set of methods with Harmony and reads the game's own counters.

- Damage comes from the game's per player damage event, which names the damage type and source category. Anything not claimed by a more specific source lands in "Other sources".
- Weapon totals and DPS come from the game's own weapon tracking, so they match the game.
- Artifact and melee damage is attributed with a context stack: when an artifact trigger or melee swing starts, damage reported until it ends is credited to it.
- Status application is counted from the game's status handler.
- Crits are counted from the game's crit roll.
- Drawing uses IMGUI. Icons are copied into textures the mod owns, because drawing the game's own textures can crash once the game unloads them.

## Debug log

With DebugLog on (the default for now), calibration lines are written every 30 seconds of a run, plus one line the first time each hook fires, hook counts, and the font and icon lookups. These exist to confirm behavior that cannot be checked without the right item or situation. When reporting a bug, send the whole `LogOutput.log` and any run files involved.

## Known limitations

- Single player only. Co-op and damage taken are not tracked.
- Fonts may fall back to the Unity default (see Fonts).
- Some artifact and class ability hooks are written but not yet confirmed in play. The debug log lists which hooks have not fired yet.
- Damage type icons are matched by name from the game's loaded sprites, so a type can be missing an icon.

## Contributing

- Work on a branch and open a pull request.
- Keep code small, allocation free in per frame paths, and free of per frame logging.
- Before pushing, run `.\package.bat` and make sure it builds with 0 warnings and 0 errors.
- Bump the version in `Plugin.cs`, `manifest.json` and `package.ps1` together for each release.

## License

Code: choose a license before publishing (MIT is a common choice). Bundled fonts keep their own SIL Open Font License.
