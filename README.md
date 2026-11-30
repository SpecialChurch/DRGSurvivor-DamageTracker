# DamageTracker
Author: Turtle-12

A mod to add an in-run damage meter for Deep Rock Galactic: Survivor. The whole mod is read only, modifies no values, and achievements should still function. 
The game itself already tracks DPS and damage values for weapons, but does not offer the granularity I wanted. This provides a classic DPS tracker experience in real-time while playing, helping you determine where status application and damage is being sourced from, and what is being effective in your build. 

There is also a two page review at the end of the run, because I like data and it looks sick.

It borrows the game's own look where it can: its damage type and HUD icons, its fonts (Rift Soft Bold and Acumin Pro Condensed), the dark fade behind its HUD and the hazard stripe bracket. Icons the game doesn't have are drawn in the same flat white style so they sit next to the real ones. The fonts only work once the game has them loaded as plain fonts, which hasn't happened in testing yet, so text is still Unity's default for now (see Fonts).

_Built for BepInEx 6 (IL2CPP) and installed through r2modman.
Compatible with [ModMenu](https://thunderstore.io/c/deep-rock-galactic-survivor/p/tobipolar/ModMenu/) by tobipolar_

## DPS Tracker Overlay
- One bar per damage source: each weapon, each damage over time status type, Bosco, Default Melee, each artifact and class artifact that deals damage, and an "Other sources" bar for anything not claimed yet.
- Per-second value first (DPS, or applications per second (APS) for statuses), then run total, then share of all damage and the actual real crit rate its hitting at. Every column can be turned off in settings with [ModMenu](https://thunderstore.io/c/deep-rock-galactic-survivor/p/tobipolar/ModMenu/) by tobipolar or with the config file manually. 
- Calculations all match how the game calculates existing damage tracking, so DPS and Damage Total values in-game and on the mod should always match.
- Damage over time is tracked per type, not credited directly to the weapon source itself that applied it. However, we do also track application per source, so you can still understand where the status DoT is coming from.
- Actual effective rate for crits and super crits are counted per weapon.
- Bars are split by damage type. A weapon that changes type mid run (an overclock, or a Carrier Drone cycling types) shows each type as its share of the bar. A weapon that deals several types at the same moment can't be split, because the game doesn't say which hit was which.
- Cold is one status. Frozen is not a separate status row: it is counted as enemies actually frozen, with a total and a per second rate in the run summary.
- A status is only credited to a source when the game code that applied it is known. Electrocute and corrode that jump to nearby enemies are counted separately as "spread" and credited to nobody, so a weapon can't pick up a status it never applies. The one exception: when the game's own per weapon count is higher than what the hooks placed on it (the Fist Bomb fire trail overclock, for one), the difference is taken from the unplaced pool of the status that weapon's damage type applies.
- Status bars work like the damage bars: sorted by applications per second or total, as long as the source's rate against the top source (or as its share of everything applied), and split by status, each in its damage type's color. The Status settings have their own sort order, bar basis, minimum percent, rows and columns.
- Each row starts with a chip in its damage type color with the game's icon for that type. The chips under the header show crit rate, super crit rate, threat and depth.
- Pause the game and hover a row, a status row or a chip to see what it means and the numbers behind it.

### How Non-Native Damage Tracking Is Sourced
- **Bosco:** everything Bosco does goes to one "Bosco" source.
- **Default Melee:** covers all _default_ melee damage, so the pickaxe hits, punches, and Demolisher's Rockdozer.
- **Artifacts:** artifacts will attempt to source properly, but the mod must build a case for each one to track properly if it deals any direct damage or status application (shield belts, dodge zones, ground zones, shrapnel and similar).
- **Anything unclaimed so far:** goes to "Other sources" until they have support added to the mod.

## Run Review
Opens on the end screen, or with F8 from the menu. Two pages, switched with the tabs at the top or Tab.

**Briefing** is the summary:
- Total damage with a DPS sparkline, then average DPS, run length, max threat and crit rate. Hover any of them for what they mean.
- Findings: up to five plain sentences worked out from the run (which depth carried it, the main damage type, peak DPS, how fast threat climbed, who applied the most of a status). Hovering one highlights what it's talking about on the graph.
- Sources, sorted by damage, with the line style each one uses on the graph. Hover for the full breakdown, click to keep that line highlighted. The bar underneath splits every status applied in the run.
- One graph with three views: cumulative damage, DPS and DPS by damage type. Only the four biggest sources (or the one you're hovering) get color, the rest are grey. Sources that share a damage type get dashed lines. Weapon and artifact names sit slanted above an icon lane, and events close together share one icon with a count on it. The orange ribbon under the graph is threat.
- A card per depth with its DPS, share of the damage, damage type mix, threat and what you picked up there.

**Lanes** puts every source in its own lane on one shared clock, with lanes above for objectives and bosses, loadout changes, level ups and threat, and a stacked total by type at the bottom. Hovering anywhere shows every lane's value at that moment, so a spike can be traced up to whatever caused it. The header switches between DPS and share of all DPS, and between one scale for every lane and each lane scaled to its own peak.

On both pages: hover anything for details, mouse wheel over a graph zooms, click a depth tag or card to zoom to it, Home resets the zoom. Left and Right change run, Up and Down change the graph, Escape or the review key closes it.

Each run is saved as a small JSON file in the game's persistent data folder, under `DamageTracker/runs` (on Windows, inside `AppData\LocalLow` in the game's own folder). Old runs are pruned to the number set in History settings. Nothing is exported or uploaded.

## How to Import This as a Local Mod With r2modman
1. Open r2modman and select Deep Rock Galactic Survivor.
2. Make sure BepInEx is installed in the profile. The "BepInEx pack" mod does this.
3. Run the game once with the profile so BepInEx generates its interop files. You can quit right after the main menu.
4. Go to Settings, then Profile, then "Import local mod", and pick the DamageTracker zip.
5. If you had an older DamageTracker, remove it first (Mods, then Uninstall) so no old files are left behind.
6. Start the game from r2modman.

## Build from Source
You need the .NET SDK (6 or newer) and an r2modman profile named `Default` with BepInEx installed and the game launched once. The build reads the interop DLLs BepInEx generates in that profile. They're the game's files, so they aren't in this repo.

```powershell
git clone <this repo>
cd <folder>
.\package.bat
```

That builds the mod and drops `Turtle-12-DamageTracker-<version>.zip` in the project folder, ready to import as above. If it fails, `build-log.txt` has the output.

When the version in `manifest.json` is new, it also publishes that zip as a GitHub release. That needs `gh`, and the code committed and pushed first. `.\package.ps1 -NoRelease` skips it.

For quick testing, `dotnet build` skips the zip and copies the DLL straight into the profile's plugins folder.

Different profile or location:
```powershell
dotnet build -p:BepInExDir="D:\path\to\profile\BepInEx"
```

## Logs
```
%APPDATA%\r2modmanPlus-local\DeepRockGalacticSurvivor\profiles\Default\BepInEx\LogOutput.log
```
Grab `ErrorLog.log` too if the game crashed.

## Settings
Grouped into General, Layout, Columns, Text, Status and History. They show up in ModMenu, or in the mod's file in the profile's `BepInEx\config` folder. The review key defaults to F8 and works from the menu or the end screen.

## Fonts
The game can't load font files at runtime, so bundling fonts didn't work (tried up to 0.3.9). Since 0.5.0 the mod tries to borrow the game's own Rift Soft Bold and Acumin Pro Condensed, and falls back to Unity's default font until it finds them. `UseGameFonts` in the Text settings turns it off. In 0.5.1 they were never found: the game draws its text with TextMeshPro, and the plain fonts weren't loaded during the two minutes the search ran. Since 0.5.2 it searches in the menu, the run and the end screen, also checks the source font behind each TextMeshPro font asset, and logs what it saw (`Fonts loaded in ...` and `TextMeshPro font assets in ...`). The log says `Using the game font ...` when it finds one.

## Stripped Engine Methods
IL2CPP drops engine C# methods the game itself never calls, and BepInEx's generated interop only lists what's left. Game 1.2.4p (Unity 6000.4.7f1, Nov 2026) lost several the mod used, so 0.5.0 failed with `MissingMethodException` on every install that had updated. Since 0.5.1 the mod calls only methods that still exist in the bindings. Two kinds of stripped method get stand-ins in `Stripped.cs`:
- The `GUIStyle.font` and `.clipping` setters and the GL matrix calls go straight to the engine's native functions, which are still in `UnityPlayer.dll`. Each style setter is checked with its getter. If a check fails, the log says so and text uses Unity's default font or clipping. If the GL calls are missing, graphs draw as bars.
- `RotateAroundPivot`, `BeginClip`, `Sprite.textureRect`, `RenderTexture.GetTemporary(w, h, depth, format)` and the `Mathf` constants are rebuilt from methods that are still there.

After a game update, build against the regenerated `BepInEx/interop` to catch new gaps: each stripped method shows up as a compile error.

## Project Layout
| File | What it does |
| --- | --- |
| `Plugin.cs` | Entry point and version. Ticks the tracker and draws the HUD and review |
| `Settings.cs` | Config entries |
| `Model.cs` | Data types, name and color tables, number formatting |
| `Tracker.cs` | The live run: damage ledger, source attribution, weapon and status tracking |
| `Hooks.cs` | Every Harmony patch on the game |
| `Hud.cs` | In-run overlay |
| `Review.cs` | Post-run review, Briefing and Lanes pages |
| `Ui.cs` | Drawing helpers shared by both: notched panels, lines, text, tooltips |
| `Icons.cs` | Game icon lookup and copying, plus the fallback icons drawn in the same style |
| `Fonts.cs` | Finds the game's fonts once they're loaded |
| `History.cs` | Saving, loading and pruning run files |
| `Perf.cs` | Timing and error counting for the debug log |
| `Stripped.cs` | Stand-ins for Unity methods the game build stripped (see below) |
| `package.ps1`, `package.bat` | Build and zip for r2modman |
| `manifest.json`, `icon.png` | Thunderstore package info |

## How It Works
The game's interop assembly is just stubs, so its logic can't be read. The mod puts Harmony patches on a small set of methods and reads the game's own counters.
- Damage comes from the game's per-player damage event, which carries the damage type and source category. Anything no other source claims lands in "Other sources".
- Weapon totals and DPS come straight from the game's weapon tracking.
- Artifact and melee damage uses a context stack: damage reported between the start and end of a trigger or swing goes to that source.
- Status comes from the game's status handler, crits from its crit roll. Damage by type per weapon: whatever the weapon's total grew by since the last refresh (four times a second) goes to the type it has right then. The debug log compares that against the game's per type totals (`typeCheck`).
- Enemies frozen are counted when an enemy goes from not frozen to frozen, watched in three places in the game's status code, with a short per-enemy window so one freeze isn't counted twice.
- Icons get copied into textures the mod owns. Drawing the game's own sprites crashes once the game unloads them. They're looked up by exact sprite name a few times per game state (menu, run, end screen), a slice per frame so it doesn't hitch. Each one found is logged as `Icon X = game sprite Y`. Weapon and artifact icons picked up during a run are copied on the graphics card only, since reading them back stalled the frame for 20 to 25 ms.

## Debug Log
On by default for now. It writes a calibration line every 30 seconds of a run and a line the first time each hook fires, so the stuff that needs a specific item to test can be confirmed later. If something looks off, send the whole `LogOutput.log` and the run files.

Performance lines:
- `FRAME` is any frame over 50 ms in a run or on the end screen: how much of it was the mod, how many of the mod's hooks ran in it, and whether the game's garbage collector ran (`game GC freed N MB`). A hitch with low mod time, few hooks and a game GC is the game's own.
- The `Perf` line every 30 seconds ends with a hitch count for that stretch: how many had a game GC, how many were at least a quarter the mod's, and the most hooks seen in one frame.
- `Warm up took` (menu), `First HUD frame of the run took` and `First review frame took` show the one-off costs.
- Every review frame is timed even with the debug log off. One over 250 ms is logged with where the time went, and one over 3 seconds closes the review so the game keeps running.

## Not Done Yet
- Co-op and damage taken aren't tracked.
- Some artifact and class ability hooks are written but haven't been confirmed in play. The debug log lists the ones that haven't fired yet.
- Icons are matched by sprite name. Any the game hasn't loaded yet show the mod's own version until it has. Stun and Frozen don't have a game icon I could find, so those are always the mod's.

## Contributing
Branch and open a PR. Make sure `.\package.bat` builds clean first, and bump the version in `Plugin.cs` and `manifest.json` together (`package.ps1` refuses to build if they differ). Nothing that allocates or logs per frame.

## License
No license picked yet.