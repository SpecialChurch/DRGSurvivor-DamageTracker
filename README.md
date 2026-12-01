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
- Bars are split by damage type. Each weapon hit is paired with the weapon's own damage call just before it (`GetTotalDamage` on the same enemy), so the bar shows the types its hits actually had. The Carrier Drone's sub drones each carry their own type, so its bar shows all four; a weapon an overclock switches to another type shows both. The run end log says how much of each weapon's damage was paired.
- Cold is one status. Frozen is not a separate status row: it is counted as enemies actually frozen, with a total and a per second rate in the run summary.
- How a status finds its source:
  1. Applied inside a weapon's own apply call: that weapon.
  2. Applied inside an artifact or other hooked source that can make that status: that source.
  3. Anything else waits until the end of the frame. The game credits every weapon's statuses through one call (`TrackStatusEffects`), whatever applied them: the weapon itself, its projectiles, drones, trails or zones. A weapon the game credited with more than the hooks placed on it in that frame takes that frame's unplaced statuses, so things the hooks can't see (Fist Bomb's fire trail, Firefly and Carrier drones) still land on the right weapon with the right status.
  4. A second pass every refresh fills any weapon that is still short of the game's own count from the unplaced pool.
  5. What nothing claims shows as "Other sources", the same row unclaimed damage uses. That's the environment (ice biome freezes, for one) and code the mod doesn't know yet.
- Electrocute and corrode that jump to nearby enemies are counted separately as "spread" and credited to nobody, since the game doesn't credit them to a weapon either.
- Status bars work like the damage bars: sorted by applications per second or total, as long as the source's rate against the top source (or as its share of everything applied), and split by status, each in its damage type's color. The Status settings have their own sort order, bar basis, minimum percent, rows and columns.
- Each row starts with a chip in its damage type color with the game's icon for that type. The chips under the header show crit rate, super crit rate, threat and depth.
- Pause the game and hover a row, a status row or a chip to see what it means and the numbers behind it.

### How Non-Native Damage Tracking Is Sourced
- **Bosco:** everything Bosco does goes to one "Bosco" source.
- **Default Melee:** damage the game reports while the player's own bonk, mine or collision code runs, for every class: pickaxe hits, punches, and the Driver's ram (Demolisher's Rockdozer).
- **Artifacts:** every artifact is hooked the same way, trigger artifacts (the game's `AbstractArtifactTrigger`) and class artifacts alike. While an artifact's code runs, the damage, statuses and freezes in it, and the ground zones and projectiles it creates, go to that artifact under the name in its own data. An artifact only gets a row once something is credited to it, so ones that only buff or heal don't show up.
- **Anything unclaimed so far:** goes to "Other sources".
- **The environment:** damage to enemies that isn't the player's. Every hit on an enemy passes through the game's `Enemy.TakeDamage`, which says who dealt it (the player, Bosco, another enemy, or nobody). A hit the game doesn't report as the player's is counted as the health it took off the enemy, on one of three rows:
  - **Exploders:** other enemies caught when an exploder blows up, all three kinds (cryo included). The blast reaches them a moment later from a coroutine, which is hooked along with the explosion itself. The exploder's own death isn't counted.
  - **Biome Hazards:** explosive plants and spores, falling icicles, desert twisters, hot rocks, red vines and toxic fumes, plus every block-type map object (all subclasses of the game's `MineableBlock`), each named after its own class: Salt Pits falling rocks (dropped by mining a Salt Pits column), TNT detonators, Ommoran crystals, ground spikes, and any a game update adds. Blocks only name hits the game didn't report as the player's, so a mining perk's damage stays with the player. The tooltip and the run file keep each part's share.
  - **Supply Pod:** enemies hit by the pod landing. Ones it kills outright count the health they had left.

  A hit nobody names is routed in this order: if a weapon worked out its damage just before, or handed it to the game's explosion code, it is that weapon's (the game already counts it in the weapon's total, so it only joins the run total); if melee or an artifact's code is running, it goes to that source; otherwise it lands on the Environment row, as "Explosion" when it came from the game's explosion code. Rarer cases get their own row: Enemies (any other enemy hurting enemies) and Mutators. Whatever stays unnamed is described in the debug log so it can be named. Damage the game reports as the player's but with a map damage source (anything other than projectile, status, explosion or ground zone) goes to Biome Hazards under the game's name for that source, so a source a game update adds still lands there. Statuses and freezes from these sources go to the same rows. Environment damage is part of the run total, so the total can be higher than the game's own by that much; the run file keeps it separately as `env`.

## Run Review
Opens on the end screen, or with F8 from the menu. Two pages, switched with the tabs at the top or Tab.

**Briefing** is the summary:
- Total damage with a DPS sparkline, then average DPS, run length, max threat and crit rate. Hover any of them for what they mean.
- Findings: up to five plain sentences worked out from the run (which depth carried it, the main damage type, peak DPS, how fast threat climbed, who applied the most of a status). Hovering one highlights what it's talking about on the graph.
- Sources, sorted by damage, with the line style each one uses on the graph. Hover for the full breakdown, click to keep that line highlighted. The bar underneath splits every status applied in the run.
- One graph with three views: cumulative damage, DPS and DPS by damage type. Only the four biggest sources (or the one you're hovering) get color, the rest are grey. Sources that share a damage type get dashed lines. Weapon and artifact names sit slanted above an icon lane, and events close together share one icon with a count on it. The orange ribbon under the graph is threat.
- A card per depth with its DPS, share of the damage, damage type mix, threat and what you picked up there.

Threat is shown per depth: the depth cards, the ribbon under the graph and the findings all use the highest threat in each depth, and say whether threat started over at each new depth in that run. The header shows the mission type and biome. Runs saved before 0.5.3 only kept the highest threat of the whole run, so their later depths repeat it.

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

## Publishing to Thunderstore
Each published GitHub release is uploaded to Thunderstore by `.github/workflows/thunderstore.yml`, so r2modman users get it as a normal update. The job uploads the release's zip as it is: it builds nothing, since the build needs the game's interop DLLs. Prereleases are skipped. Settings live in `thunderstore.toml` (community `deep-rock-galactic-survivor`, category `mods`). The BepInEx dependency in `manifest.json` makes r2modman install BepInExPack IL2CPP along with the mod.

One-time setup:
1. Create a team at https://thunderstore.io/teams/. The team name can't be changed later and becomes part of the mod's ID, and it allows only letters, digits and `_`.
2. Under Settings > Teams > (team) > Service Accounts, add a service account and copy its token. It's shown only once.
3. In this repo's Settings > Secrets and variables > Actions, add the secret `TCLI_AUTH_TOKEN` (the token) and the variable `THUNDERSTORE_TEAM` (the team name, exactly as written on Thunderstore).

To upload a release that already exists, such as the first one, go to Actions > Publish to Thunderstore > Run workflow and enter its tag (`v0.5.9`). Thunderstore refuses a version number it already has, so every release needs a new version.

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
| `thunderstore.toml`, `.github/workflows/thunderstore.yml` | Uploads each GitHub release to Thunderstore |

## How It Works
The game's interop assembly is just stubs, so its logic can't be read. The mod puts Harmony patches on a small set of methods and reads the game's own counters.
- Damage comes from the game's per-player damage event, which carries the damage type and source category. Anything no other source claims lands in "Other sources".
- Weapon totals and DPS come straight from the game's weapon tracking.
- Artifact and melee damage uses a context stack: damage reported between the start and end of a trigger or swing goes to that source.
- The game's build merges functions that compile to the same code, across the whole game, so a hook can be called from other classes' methods. Every hook that gets an object checks that it really is the hooked class (or a subclass) and ignores the call if not. The first ignored call per hook is logged with the class it came from, and the run end log counts them. 0.5.4's nonsense hazard level and missing biome most likely came from the threat counter's `Inject` hook running for another class.
- Map features, exploders and artifacts are hooked by search rather than one by one: their own methods (by name for map features, all of them for artifacts) and the body of any coroutine they run. The search skips property accessors, the compiler's closure classes, any method whose compiled code is under 64 bytes or calls nothing, and any whose code sits more than 256 KB from the rest of its class's. The game's code is laid out class by class, and a merged function's one copy stays in whichever class's stretch the linker kept it. In 0.5.5 the exploder's `Explode()`, a few instructions shared with other game code, was hooked and the game stayed on a black screen. Every hook, explicit or searched, also goes through a check on its compiled-code address first: a method the build merged into a function that is already hooked is left alone, since the hook that is there runs for it too. Two hooks on one function crashed the game in 0.5.8 (a falling rock's `Inject` and another block's were one function). The debug log lists what each search hooked (`Map feature hooks on ...`, `Artifact hooks: ...`), warns about anything it left out, and lists any hooked method, explicit ones included, whose code is small enough to be shared.
- Status comes from the game's status handler, crits from its crit roll. Damage by type per weapon comes from its hits: the weapon's damage call names the enemy, and the hit on that enemy right after carries the type. Until a weapon has a paired hit, its growth goes to the type its handler lists. The debug log compares the result against the game's per type totals (`typeCheck`).
- HUD text is collected while the panel draws and then drawn in screen pixels, with fonts built at the HUD's scale. Drawn under the scale matrix it came out stretched and blurry, and a shadow offset landed between pixels. The shadow or outline is eight copies one ring of whole pixels out.
- Enemies frozen are counted when an enemy goes from not frozen to frozen. The game compiled `DoFreeze` into its callers, so a freeze can start inside `Apply`, `AttemptFreeze` or `DoFreeze`, and those calls nest. The outermost call on an enemy notes whether it was frozen when it began and counts a freeze at its end if it is now. The frozen state's coroutine (`IEFrozen`) starting outside those counts too. There is no time window, so an enemy that thaws and freezes again counts again.
- The tables that turn the game's damage types, damage sources and statuses into the mod's own log a warning once for any value they don't know, instead of folding it into Kinetic or nothing without a word.
- Icons get copied into textures the mod owns. Drawing the game's own sprites crashes once the game unloads them. They're looked up by exact sprite name a few times per game state (menu, run, end screen), a slice per frame so it doesn't hitch. Each one found is logged as `Icon X = game sprite Y`. Weapon and artifact icons picked up during a run are copied on the graphics card only, since reading them back stalled the frame for 20 to 25 ms.

## Debug Log
On by default for now. It writes a calibration line every 30 seconds of a run and a line the first time each hook fires, so the stuff that needs a specific item to test can be confirmed later. If something looks off, send the whole `LogOutput.log` and the run files.

Performance lines:
- `FRAME` is any frame over 50 ms in a run or on the end screen: how much of it was the mod, how many of the mod's hooks ran in it, and whether the game's garbage collector ran (`game GC freed N MB`). A hitch with low mod time, few hooks and a game GC is the game's own.
- The `Perf` line every 30 seconds ends with a hitch count for that stretch: how many had a game GC, how many were at least a quarter the mod's, and the most hooks seen in one frame.
- `Warm up took` (menu), `First HUD frame of the run took` and `First review frame took` show the one-off costs.
- Every review frame is timed even with the debug log off. One over 250 ms is logged with where the time went, and one over 3 seconds closes the review so the game keeps running.

Status and threat lines:
- `Status report` at the end of a run: for every source, the game's own count against what the mod placed, any shortfall, and what was left with no source.
- `Environment report` at the end of a run: hits by the player side, player hits with no attacker set, environment hits and outright kills, each environment row's total with its parts, exploders that went off, and enemies killed outright with no known cause. `Enemies damaging enemies: ...` and `Environment source: ...` mark the first of each.
- `Damage types by weapon` at the end of a run: how much of each weapon's damage was paired with a hit, and the type split of those hits.
- `... with no known source at ...` and `Environment damage with no known cause at ...` describe a sample of unclaimed statuses, freezes and environment hits: the hit in progress (enemy, damage source and type) and whose code was running. Unity's call stacks come back empty in this game build, so this replaced them in 0.5.5.
- `Run: mission ..., biome ..., hazard level index ...` once per run, and `Threat A to B in depth N` for every change of the game's threat counter.

Hook lines:
- `Hook on X was called for a Y` the first time a hook is reached from another class's code, and `Hook calls ignored as not the hooked class` with the counts at the end of a run.
- `Artifact hooks: N methods on M artifacts` and `Map block hooks: N methods on M kinds of block` at start, `Artifact X` the first time each one runs, and `Source credited: X` when a melee or artifact source first gets something.
- `Unknown damage type / damage source / status N` if a game update adds a value the mod doesn't know.

## Not Done Yet
- Co-op and damage taken aren't tracked.
- Map block hooks and the routing of unnamed hits are new in 0.5.8 and not checked in play yet. The universal artifact hook and the hook class check were confirmed in a short 0.5.7 run; freezes, spreads and ground zones still need a run that uses them.
- Icons are matched by sprite name. Any the game hasn't loaded yet show the mod's own version until it has. Stun and Frozen don't have a game icon I could find, so those are always the mod's.

## Contributing
Branch and open a PR. Make sure `.\package.bat` builds clean first, and bump the version in `Plugin.cs` and `manifest.json` together (`package.ps1` refuses to build if they differ). Nothing that allocates or logs per frame.

## License
No license picked yet.