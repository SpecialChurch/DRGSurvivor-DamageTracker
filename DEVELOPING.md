Notes for building, testing and publishing DamageTracker, and how the tracking works. The player-facing description is README.md, which is also what Thunderstore shows on the mod's page, so keep anything technical in here.

Authors: Turtle-12 & SlyVitality

## Testing a Build in r2modman
1. Open r2modman and select Deep Rock Galactic Survivor.
2. Make sure BepInEx is installed in the profile. The "BepInEx pack" mod does this.
3. Run the game once with the profile so BepInEx generates its interop files. You can quit right after the main menu.
4. Remove any DamageTracker already in the profile first (Mods, then Uninstall), the Thunderstore one included, so BepInEx does not find 2 copies. Settings and saved runs stay.
5. Go to Settings, then Profile, then "Import local mod", and pick the DamageTracker zip. A local import shows as "by Unknown", since the package format has no author field (Thunderstore installs show the team).
6. Start the game from r2modman. The log's first DamageTracker line says which version loaded.

## Build from Source
You need the .NET SDK (6 or newer) and an r2modman profile named `Default` with BepInEx installed and the game launched once. The build reads the interop DLLs BepInEx generates in that profile. They are the game's files, so they are not in this repo.

```powershell
git clone <this repo>
cd <folder>
dotnet build -c Release
```

The DLL lands in `bin\Release\net6.0\DamageTracker.dll`. A package for r2modman's "Import local mod" is one zip with these six files at its root: `DamageTracker.dll`, `manifest.json`, `icon.png`, `README.md`, `CHANGELOG.md` and `LICENSE`.

For quick testing, `dotnet build` skips the zip and copies the DLL into the profile: into the folder of the copy already installed (Unknown-DamageTracker for an import, SpecialChurch-DamageTracker from Thunderstore), or `plugins\DamageTracker` if there is none. The game loads the new DLL, but r2modman's mod list keeps showing the version and description it installed. To update those, uninstall it in r2modman and import the zip.

Different profile or location:
```powershell
dotnet build -p:BepInExDir="D:\path\to\profile\BepInEx"
```

## Releasing
1. Bump the version in `Plugin.cs` and `manifest.json` together.
2. Add the version's section at the top of `CHANGELOG.md`: `## 0.5.14 (date)`, then short lines in the game's wording for the big changes, small ones grouped into one line, and a Fixes list for bug fixes.
3. Commit and push to master.
4. Build the zip (above) and publish it as a GitHub release tagged `v<version>`, with that `CHANGELOG.md` section as the notes (`gh release create v0.5.14 <zip> --notes-file <notes>`). The workflow below uploads it to Thunderstore. The maintainers do this with a local script that is not in the repo.
5. Check the run under Actions, or `gh run list --workflow thunderstore.yml`.

README.md, CHANGELOG.md, icon.png, manifest.json and LICENSE ship inside the zip, so a change to any of them shows on Thunderstore with the next release. The README's pictures are links to `screenshots/` on master, read live. Every published version's README keeps its own links, so a screenshot a released README uses stays in the folder under the same name: add new ones beside it, and only remove old ones once no released README points at them. Thunderstore's Changelog tab reads `CHANGELOG.md` from the zip; versions up to 0.5.13 shipped without one, so their tab says there is none.

## Names in the Repo
Only the nicknames Turtle-12 and SlyVitality go in commits, code, docs and releases. Set them for this repo once, so your global git identity is never used here:
```powershell
git config user.name "Turtle-12"
git config user.email "turtle-12@specialchurch.invalid"
```
(SlyVitality: `SlyVitality` and `slyvitality@specialchurch.invalid`.) The `.invalid` addresses never link a commit to a GitHub account. No co-author or tool credit lines in commit messages. Release notes come from `CHANGELOG.md` rather than GitHub's generated notes, which name contributors by their GitHub accounts.

## Publishing to Thunderstore
Each published GitHub release is uploaded to Thunderstore by `.github/workflows/thunderstore.yml`, so r2modman users get it as a normal update. The job uploads the release's zip as it is: it builds nothing, since the build needs the game's interop DLLs. Prereleases are skipped. Settings live in `thunderstore.toml` (community `deep-rock-galactic-survivor`, category `mods`). The BepInEx dependency in `manifest.json` makes r2modman install BepInExPack IL2CPP along with the mod.

One-time setup:
1. Create a team at https://thunderstore.io/teams/. The team name cannot be changed later and becomes part of the mod's ID, and it allows only letters, digits and `_`.
2. Under Settings > Teams > (team) > Service Accounts, add a service account and copy its token. It is shown only once.
3. In this repo's Settings > Secrets and variables > Actions, add the secret `TCLI_AUTH_TOKEN` (the token) and `THUNDERSTORE_TEAM` (the team name, exactly as written on Thunderstore) as a variable or a secret. The first upload (v0.5.11) failed because the workflow only read a variable and the team was saved as a secret; it reads either now.

The team is SpecialChurch, so the mod is SpecialChurch-DamageTracker, first published as 0.5.11. The team name shows as the author in mod managers, so the credit to Turtle-12 and SlyVitality lives in the description and README; use those names anywhere the authors are mentioned.

To upload a release that already exists (a failed upload, say), go to Actions > Publish to Thunderstore > Run workflow and enter its tag. Thunderstore refuses a version number it already has, so every release needs a new version. Releases before v0.5.11 should never be uploaded: their DLLs carry the builder's Windows user folder, which `PathMap` in the csproj now keeps out.

## Logs
```
%APPDATA%\r2modmanPlus-local\DeepRockGalacticSurvivor\profiles\Default\BepInEx\LogOutput.log
```
Grab `ErrorLog.log` too if the game crashed.

## Debug Overlay
`DebugOverlay` in the General settings shows frame timing in the top right corner, averaged over half a second: FPS and frame time, the slowest frame, the mod's time per frame and its share of the frame, that time split into meter drawing, Run Review drawing and tracking (the hooks), hooks per frame, hitches this run (frames over 50 ms) with the longest, the game's heap and the mod's .NET heap, and the game state. It turns on the same timing as the debug log without writing anything to the log.

## Debug Log
Off by default for new installs since 0.5.11 (an existing config keeps its value). It writes a calibration line every 30 seconds of a run and a line the first time each hook fires, so the stuff that needs a specific item to test can be confirmed later. Turn it on for testing. If something looks off, send the whole `LogOutput.log` and the run files.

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
- `Run: mission ..., biome ..., hazard level index ...` once per run, and `Threat A to B in depth N` for every change of the game's threat counter. The index starts at 0, so the review shows index 4 as Hazard 5.

State and wallet lines:
- `Game state A to B at m:ss` for every change of the game's state. The game sets some states (the shop) without going through `UpdateGameState`, so since 0.5.14 the mod also reads the state every frame (`Tracker.PollState`), and the meter's in-shop display depends on that.
- `Could not read Gold and Nitra from the wallet` once, if the wallet cannot be read; the Gold and Nitra graph is then empty.

Dive Stats lines:
- `Player hit, first of its kind: source ..., type ..., attacker ..., inside ... code` once for every way a hit on the player arrives, and `Player hit N s after an exploder went off: ...` for the first 20 hits within a second of an exploder going off, with what the mod counted it as.
- `Dodge seen inside a hit on the player` or `Dodge seen outside any hit` the first time each happens: which way dodge damage is being worked out.
- `Run ended: WIN` (or `DIE`, `MISSED_DROPPOD`, `ABORT`) when the game ends the run.
- `Interest at the drop pod: N gold, M nitra` every time the interest quirk pays out.

Hook lines (the skip notes and `Hook on X was called for a Y` are debug log only since 0.5.14; they used to show as warnings in the console on every launch, though each one is the mod working as intended):
- `Not hooking X: its code is a few instructions ...` and `... compiled it into the same function as Y ... by the same hook, so it is covered`: methods left alone because the game shares their code. A warning is left only for a shared function held by a different hook, since that one would lose its own handling.
- `Hook on X was called for a Y` the first time a hook is reached from another class's code, and `Hook calls ignored as not the hooked class` with the counts at the end of a run.
- `Artifact hooks: N methods on M artifacts` and `Map block hooks: N methods on M kinds of block` at start, `Artifact X` the first time each one runs, and `Source credited: X` when a melee or artifact source first gets something.
- `Unknown damage type / damage source / status N` if a game update adds a value the mod does not know.
- `Mission object hooks: N pod landings and M other methods` at start.
- `Enemy killed outright with no known cause at ...` for the first 8 kills nothing claimed, and `Environment damage with no known cause` now names the attacker's class when there is one.

## How Sources Are Credited
- Calculations all match how the game calculates existing damage tracking, so DPS and Damage Total values in-game and on the mod should always match.
- Damage over time is tracked per type, not credited directly to the weapon source itself that applied it. However, we do also track application per source, so you can still understand where the status DoT is coming from.
- Actual effective rate for crits and super crits are counted per weapon.
- Bars are split by damage type. Each weapon hit is paired with the weapon's own damage call just before it (`GetTotalDamage` on the same enemy), so the bar shows the types its hits actually had. The Carrier Drone's sub drones each carry their own type, so its bar shows all four; a weapon an overclock switches to another type shows both. The run end log says how much of each weapon's damage was paired.
- Statuses use the game's names: Slow (the game's cold), Stun, Burn, Shock (electrocute in the code) and Corrode. Freeze is not applied in stacks, so it is counted as enemies actually frozen and shown next to the others in the status panels and the review. It is index 6 of a source's `Status` array (`Frozen` is the same number). Code that matches stacks to the game's own counts stops at `Names.StatusEnd`, which leaves Freeze out; display code goes to `Names.Shown`.
- How a status finds its source:
  1. Applied inside a weapon's own apply call: that weapon.
  2. Applied inside an artifact or other hooked source that can make that status: that source.
  3. Anything else waits until the end of the frame. The game credits every weapon's statuses through one call (`TrackStatusEffects`), whatever applied them: the weapon itself, its projectiles, drones, trails or zones. A weapon the game credited with more than the hooks placed on it in that frame takes that frame's unplaced statuses, so things the hooks cannot see (Fist Bomb's fire trail, Firefly and Carrier drones) still land on the right weapon with the right status.
  4. A second pass every refresh fills any weapon that is still short of the game's own count from the unplaced pool.
  5. What nothing claims shows as "Other Sources", the same row unclaimed damage uses. That is the environment (ice biome freezes, for one) and code the mod does not know yet.
- Shock and Corrode that jump to nearby enemies are counted separately as "spread" and credited to nobody, since the game does not credit them to a weapon either.
- Status bars work like the damage bars: sorted by applications per second or total, as long as the source's rate against the top source (or as its share of everything applied), and split by status, each in its damage type's color. The Status settings have their own sort order, bar basis, minimum percent, rows and columns. A source stays on the panel when it applied at least the minimum share of any one status, since Burn counts stacks, Slow counts hits and Freeze counts enemies: the FRZ Shield Belt froze about a fifth of the enemies in one test run and was still 0.05% of everything applied.

- **Bosco:** everything Bosco does goes to one "Bosco" source.
- **Default Melee:** damage the game reports while the player's own bonk, mine or collision code runs, for every class: pickaxe hits, punches, and the Driver's ram (Demolisher's Rockdozer).
- **Artifacts:** every artifact is hooked the same way, trigger artifacts (the game's `AbstractArtifactTrigger`) and class artifacts alike. While an artifact's code runs, the damage, statuses and freezes in it, and the ground zones and projectiles it creates, go to that artifact under the name in its own data. An artifact only gets a row once something is credited to it, so ones that only buff or heal do not show up.
- **Anything unclaimed so far:** goes to "Other Sources".
- **The environment:** damage to enemies that is not the player's. Every hit on an enemy passes through the game's `Enemy.TakeDamage`, which says who dealt it (the player, Bosco, another enemy, or nobody). A hit the game does not report as the player's is counted as the health it took off the enemy, on one of these rows:
  - **Exploders:** other enemies caught when an exploder blows up, all three kinds (cryo included). The blast reaches them a moment later from a coroutine, which is hooked along with the explosion itself. The exploder's own death is not counted: an exploder dying with health left, outside a pod landing or other feature, is it going off (the debug report's `exploders that went off`). Its `Explode()` is too small to hook, so that death usually happens outside the exploder hooks.
  - **Biome Hazards:** explosive plants and spores, falling icicles, desert twisters, hot rocks, red vines and toxic fumes, plus every block-type map object (all subclasses of the game's `MineableBlock`), each named after its own class: Salt Pits falling rocks (dropped by mining a Salt Pits column), TNT detonators, Ommoran crystals, ground spikes, and any a game update adds. Blocks only name hits the game did not report as the player's, so a mining perk's damage stays with the player. The tooltip and the run file keep each part's share.
  - **Supply Pod:** enemies hit by a pod landing: the supply pod, Brood Harvest's exchange pod (the game's Pursuit mission), and any pod a later update adds. Ones it kills outright count the health they had left. Found by search (`Missions` in `Hooks.cs`): every MonoBehaviour whose class name ends in `Pod`, through its methods with `Land` in the name. The drop pod gets a row of its own (**Drop Pod**). Each pod's landing also goes on the review timeline.
  - **B0b-33:** Escort Duty's drilldozer, named the way the game's own text names it. The game's classes call it Bobby: everything those classes run is hooked, plus the mission handler's `IEBobbyExplosionSequence`. Names built from class names go through `Names.Game`, which turns Bobby into B0b-33, for old run files too. Not checked in play yet.

  A hit nobody names is routed in this order: if a weapon worked out its damage just before, or handed it to the game's explosion code, it is that weapon's (the game already counts it in the weapon's total, so it only joins the run total); if melee or an artifact's code is running, it goes to that source; otherwise it lands on the Environment row, as "Explosion" when it came from the game's explosion code. Rarer cases get their own row: Enemies (any other enemy hurting enemies) and Mutators. Whatever stays unnamed is described in the debug log so it can be named. Damage the game reports as the player's but with a map damage source (anything other than projectile, status, explosion or ground zone) goes to Biome Hazards under the game's name for that source, so a source a game update adds still lands there. Statuses and freezes from these sources go to the same rows. Environment damage is part of the run total, so the total can be higher than the game's own by that much; the run file keeps it separately as `env`.

## Dive Stats
The review's third page. All of it is in the run file under `ps`, and runs from before 0.5.13 do not have it.
- **Damage taken:** `Player.TakeDamage` is hooked, and a hit counts the health it took off. A hit bigger than the health left only counts what was left. Each one is credited to the attacker's enemy family as the game's kill counts name it, or to the map's damage source. A hit the game gives no attacker is named by its damage source: Enemy Projectiles, Explosions (Exploders when an exploder went off within 0.75 seconds), Ground Zones, or the status effect for status damage (Burn, Corrode, Shock). Up to 0.5.12 all of those were "Other".
- **Mitigated:** what a hit would have done past the health it took, as long as the player lived through it and the game did not skip damage reduction for it, is counted as armor.
- **Dodges:** counted from the game's own dodge event (`CoreGameEvents.TriggerPlayerDodge`). When it fires inside a hit on the player, that hit's damage counts as dodged, at what got through armor lately (a running share of each landed hit that armor let through), since armor never got to work on it. A dodge outside any hit counts as the average health a landed hit took. Hits that take no health and were not dodged (the grace period after a hit, or the game making the player invulnerable) count for nothing.
- **Healed:** `Player.Heal`, as the health actually gained. Regen is the game's `REGEN` heal type. Healing past full health is kept as overheal; max HP raises are not.
- **Lowest health and the Health graph:** the player's health share after every hit and heal, kept with each timeline sample.
- **Biggest hit:** the largest single damage event the game reports as the player's, named after the weapon whose hit it was (the same pairing as the damage type split), the status ticking, or whatever melee or artifact code was running.
- **Lootbugs:** every `Enemy.Die` of the game's `LOOTBUG` and `LOOTBUG_GOLDEN` kill families.
- **Overkill:** the `playerOverkillDamage` the game hands `Enemy.Die`, added up.
- **Final boss:** `TriggerStageBossSpawned` hands over a `StageBossSpawnArgs` whose `Bosses` list holds every boss of that spawn (the Dreadnought Twins come as two). The fight runs from the first hit on any of them, since the spawn comes the moment the Depth starts, to the last of them dying in `Enemy.Die`, and the last fight of the run is the final boss. Up to 0.5.12 the spawn was read as a single enemy, which it never is, so no fight was ever recorded.
- **Run result:** the end condition the game passes `TriggerCoreRunEnd` (win, died, missed the drop pod, abandoned), shown in the review header and kept in the run file as `res`. `TriggerCoreRunOutro` and the end screen (`DRS.UI.UIEndScreen.Setup`, with its own `isWin`) are read too, and the end screen's call wins: a Brood Harvest run in 0.5.13 testing reported a win at the run's end while the player says the mission failed. A fail is never overwritten by a later win from `TriggerCoreRunEnd`. The debug log shows all three (`Run outro:`, `Run ended:`, `End screen:`).
- **Exploders baited:** an exploder going off (see Exploders below) with no exploder blast taking health off the player within 0.75 seconds either side. Ones that do hurt the player pair off one for one.
- **Interest:** the wallet's gold and nitra just before and after `QHandlerCurrencyInterest.OnDropPodEnter`, the only interest payout in the game.

## Text Style
All text in the mod uses the game's own names and terms (B0b-33, Multi Crit, Critical Hit, Threat, Depth). A data point is written "Label: value", with the label in Title Case: tooltip rows, the Dive Stats card lines and labels in the review all follow it. `TipData.Row(value, label)` keeps that argument order, and `TipBox` draws the label first, with the values lined up after the widest label. The value only comes first where the game writes it that way. A value can carry its context, as in "Critical Hit Rate: 19% over 3,155 hits". Findings stay as sentences, since each one is a statement about the run, written plainly.

## How It Works
The game's interop assembly is just stubs, so its logic cannot be read. The mod puts Harmony patches on a small set of methods and reads the game's own counters.
- Damage comes from the game's per-player damage event, which carries the damage type and source category. Anything no other source claims lands in "Other Sources".
- Weapon totals and DPS come straight from the game's weapon tracking.
- Artifact and melee damage uses a context stack: damage reported between the start and end of a trigger or swing goes to that source.
- The game's build merges functions that compile to the same code, across the whole game, so a hook can be called from other classes' methods. Every hook that gets an object checks that it really is the hooked class (or a subclass) and ignores the call if not. The first ignored call per hook is logged with the class it came from, and the run end log counts them. 0.5.4's nonsense hazard level and missing biome most likely came from the threat counter's `Inject` hook running for another class.
- Map features, exploders and artifacts are hooked by search rather than one by one: their own methods (by name for map features, all of them for artifacts) and the body of any coroutine they run. The search skips property accessors, the compiler's closure classes, any method whose compiled code is under 64 bytes or calls nothing, and any whose code sits more than 256 KB from the rest of its class's. The game's code is laid out class by class, and a merged function's one copy stays in whichever class's stretch the linker kept it. In 0.5.5 the exploder's `Explode()`, a few instructions shared with other game code, was hooked and the game stayed on a black screen. Every hook, explicit or searched, also goes through a check on its compiled-code address first: a method the build merged into a function that is already hooked is left alone, since the hook that is there runs for it too. Two hooks on one function crashed the game in 0.5.8 (a falling rock's `Inject` and another block's were one function). The debug log lists what each search hooked (`Map feature hooks on ...`, `Artifact hooks: ...`), warns about anything it left out, and lists any hooked method, explicit ones included, whose code is small enough to be shared.
- Status comes from the game's status handler, crits from its crit roll. Damage by type per weapon comes from its hits: the weapon's damage call names the enemy, and the hit on that enemy right after carries the type. Until a weapon has a paired hit, its growth goes to the type its handler lists. The debug log compares the result against the game's per type totals (`typeCheck`).
- The HUD also shows in the shop (`ShowInShop`). While paused or in the shop it can be dragged by any part of it, and the new spot is saved to `AnchorX` and `AnchorY` on release. The lock at the right end of the header (`Locked`) turns dragging off; it shows the whole time the meter can be moved. In 0.5.13 it sat outside the panel and only showed while the mouse was over the panel, so it was gone before the mouse reached it.
- `Opacity` fades the whole meter: `Gfx.Alpha` scales every colored fill and GL shape, and `GUI.color`'s alpha does the same for plain textures, icons and text, both only while the HUD draws. Tooltips stay solid. `BackgroundOpacity` past 0.5 adds a solid fill under the game's fade, which runs out to the right, so at 1 the background is solid. While the mouse is over the HUD then, the game's UI input is paused the same way the review pauses it (`UiBlock` in `Ui.cs`), so a click on the HUD cannot buy something in the shop behind it.
- HUD text is collected while the panel draws and then drawn in screen pixels, with fonts built at the HUD's scale. Drawn under the scale matrix it came out stretched and blurry, and a shadow offset landed between pixels. The shadow or outline is eight copies one ring of whole pixels out.
- A run continued from the game's mid-run save starts the mod's run from nothing, but the weapons come back with their damage, statuses and active time from before the save. Each weapon handler's carried values are set aside the first time its active time is longer than the run has lasted, which never happens in a fresh run (checked against a 23 minute run), and the review header says "continued from a save". The mod does not save its own state, so the part before the save is not in the run file.
- Enemies frozen are counted when an enemy goes from not frozen to frozen. The game compiled `DoFreeze` into its callers, so a freeze can start inside `Apply`, `AttemptFreeze` or `DoFreeze`, and those calls nest. The outermost call on an enemy notes whether it was frozen when it began and counts a freeze at its end if it is now. The frozen state's coroutine (`IEFrozen`) starting outside those counts too. There is no time window, so an enemy that thaws and freezes again counts again.
- The tables that turn the game's damage types, damage sources and statuses into the mod's own log a warning once for any value they do not know, instead of folding it into Kinetic or nothing without a word.
- The Run Review background is the game's holo map (`BG_PostgameRewards`, 1920 x 1080, the contour lines behind its post-game screens), scaled to cover the screen. It is found like the HUD decorations but only searched for in the menu and on the end screen, copied on the graphics card at full size, and the flat dark color shows until then.
- The Run Review filter (All Sources, Player Only, and a switch per kind of source) decides which sources go into the review's numbers: the source list, the graphs, the lanes, the Depth cards, the findings and the totals. Player Only hides Environment and Other. The filter lasts for the session, across runs. The header's Total Damage stays the whole run's.
- Tooltips show full numbers (`Fmt.Full`), so hovering a shortened number shows every digit. The page itself keeps the short forms.
- Icons get copied into textures the mod owns. Drawing the game's own sprites crashes once the game unloads them. They are looked up by exact sprite name a few times per game state (menu, run, end screen), a slice per frame so it does not hitch. Each one found is logged as `Icon X = game sprite Y`. One sprite name can serve several icons; up to 0.5.12 a name only reached the first icon that listed it, so the clock never got `Icon_Duration`. Weapon and artifact icons picked up during a run are copied on the graphics card only, since reading them back stalled the frame for 20 to 25 ms.

## Fonts
All text uses Unity's default font. Borrowing the game's own fonts was tried from 0.5.0 to 0.5.14 and never worked, so `UseGameFonts` and `Fonts.cs` were removed in 0.5.14:
- Bundling font files did not work: the game cannot load them at runtime (tried up to 0.3.9).
- The game's Rift Soft Bold and Acumin Pro Condensed are Unity fonts in its Resources (`Fonts & Materials/Rift_Soft_Bold`, `Fonts & Materials/AcuminProCondensed`), but the game never loads them itself. It draws its text with TextMeshPro assets that keep no source font, so searching loaded objects (0.5.1 to 0.5.13) found nothing.
- Loading them from Resources worked (0.5.14 dev build), but Unity unloaded them again at the next scene change, since nothing in the game uses them and a GC handle only pins the wrapper. Setting `hideFlags` to `DontUnloadUnusedAsset` on them would likely keep them, if this is ever picked up again.

## Stripped Engine Methods
IL2CPP drops engine C# methods the game itself never calls, and BepInEx's generated interop only lists what is left. Game 1.2.4p (Unity 6000.4.7f1, Nov 2026) lost several the mod used, so 0.5.0 failed with `MissingMethodException` on every install that had updated. Since 0.5.1 the mod calls only methods that still exist in the bindings. Two kinds of stripped method get stand-ins in `Stripped.cs`:
- The `GUIStyle.clipping` setter and the GL matrix calls go straight to the engine's native functions, which are still in `UnityPlayer.dll`. The setter is checked with its getter. If the check fails, the log says so and text keeps Unity's default clipping. If the GL calls are missing, graphs draw as bars.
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
| `Review.cs` | Post-run review: Briefing, Lanes and Dive Stats pages |
| `Ui.cs` | Drawing helpers shared by both: notched panels, lines, text, tooltips |
| `Icons.cs` | Game icon lookup and copying, plus drawn fallbacks shown until the game's sprites turn up |
| `History.cs` | Saving, loading and pruning run files |
| `Perf.cs` | Timing and error counting for the debug log, and the debug overlay |
| `Stripped.cs` | Stand-ins for Unity methods the game build stripped (see below) |
| `manifest.json`, `icon.png`, `README.md`, `LICENSE` | Thunderstore package: info, icon, the mod's page and the license |
| `.github/ISSUE_TEMPLATE/bug_report.yml` | The bug report form: version, run, logs, DebugLog |
| `DEVELOPING.md` | This file |
| `thunderstore.toml`, `.github/workflows/thunderstore.yml` | Uploads each GitHub release to Thunderstore |

## Not Done Yet
- Co-op is not tracked.
- Not seen in play yet: freezes, spreads and artifact ground zones (the run end log's `Not seen yet this session` line), map blocks naming hits (Salt Pits falling rocks), the pod rows from 0.5.11 and B0b-33.
- Slow counts every hit that applies it, enemies already slowed included. Counting only enemies newly slowed may be worth doing later.
- Checked in play for 0.5.14: the holo map background, the debug overlay, the meter in the shop, exploder blasts on the player and the Gold and Nitra graph. Not checked yet: F8 from the game's input (see Keys below).
- Exploder blasts on the player arrive as `PROJECTILE`, `KINETIC`, with no attacker, while the exploder's `ActivateWeapon` runs (game 1.2.4p). So they are recognized by that context (`EnvCtx == "Exploders"`), and the attacker and no-attacker explosion checks stay as fallbacks. In the test run, hits from other enemies in the same frame as a blast came with their attacker and outside that context, and were counted as those enemies. One exploder can hit twice on back to back frames: both hits count as damage taken, and Caught You in the Blast counts the exploder once.
- Keys: the Run Review takes its keys from Unity's GUI events and from the game's input (the Input System's keyboard, or the legacy Input if that is missing), read every frame in `Review.PollKeys`, and handles a key that comes both ways once. Added in 0.5.14 after F8 did nothing in the main menu with GUI events as the only way in, for a reason the log could not show. The debug log's `Run Review key ... from the ...` lines say which way each key came.
- Default settings that change after release are moved over once for players still on the old default (`MoveOffOldDefaults` in `Settings.cs`, tracked in `turtle12.drgsurvivor.damagetracker.state.cfg`). 0.5.13 moved MinPercent from 0.5 to 0.
- Icons are matched by sprite name. Any the game has not loaded yet show the mod's drawn version until it has. Where the game has no icon for the exact thing, a game icon that fits stands in: `Icon_Swarm` for Lootbugs, `Icon_Impact-vs-Potency` for Stun and `Icon_AddCryo` for Freeze.

## Contributing
Branch and open a PR. Make sure `dotnet build -c Release` builds clean first, and leave the version bump to the release. Nothing that allocates or logs per frame.

## License
MIT, see `LICENSE`.
