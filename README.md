An in-run damage meter for Deep Rock Galactic: Survivor, by Turtle-12 and SlyVitality.

The game tracks DPS per weapon. This shows the rest of the picture while you play: statuses, artifacts, Bosco, melee, the environment, Critical Hit rates and who is applying what. When the run ends you get a full breakdown with graphs, and every run is saved so you can look back at it later.

Read only. It does not change any game values, and Steam achievements still work with it installed.

![The meter during a run](https://raw.githubusercontent.com/SpecialChurch/DRGSurvivor-DamageTracker/master/screenshots/drone-run-example.png)

## In-run meter
- One bar per **damage source**
  - Every weapon, each damage over time status, Bosco, melee, and any artifact or class artifact that deals damage
  - Columns for DPS, total damage, share of all damage, and the Critical Hit and Multi Crit rate each source is actually hitting
  - Weapon DPS and totals come from the game's own tracking, so they match the in-game numbers
  - Bars are colored by damage type and split when a source deals more than 1 type, Carrier Drone for example
- Status panel under it shows who is applying what
  - Applications per second, totals and share for each source, split by status
  - Freeze counts enemies actually frozen, so a FRZ Shield Belt or a Cryo weapon shows up even next to a big Burn build
- Environment damage gets its own rows
  - Exploders blowing up other enemies, Biome Hazards (explosive plants, falling rocks, icicles, twisters, Red Vines, etc.) and pods landing on enemies (Supply Pods, Brood Harvest's Exchange Pods, the Drop Pod)
- Chips under the header for Critical Hit rate, Multi Crit rate, Threat and Depth
- Uses the game's own icons throughout
- Hover any row or chip to see what it means and the numbers behind it, while playing or paused
- Shows in the shop too, so your numbers are right there while you pick upgrades. Can be turned off.
- Drag it anywhere while paused or in the shop, it stays where you drop it. The lock next to it stops it moving.

![A source tooltip on the meter](https://raw.githubusercontent.com/SpecialChurch/DRGSurvivor-DamageTracker/master/screenshots/tooltip-drone-run-example.png)

## Run review
- Opens on the end screen, or press **F8** in the main menu to look back at old runs
- Briefing page
  - Total damage, average DPS, run length, max Threat and Critical Hit rate
  - A few findings pulled from the run, like which Depth carried it or which weapon applied the most of a status
  - Graph of damage, DPS, or DPS by damage type across the run, with weapon and artifact pickups marked and Threat underneath
  - A card per Depth with its DPS, damage type mix, Threat and what you picked up there

![Briefing page](https://raw.githubusercontent.com/SpecialChurch/DRGSurvivor-DamageTracker/master/screenshots/run-review-briefing-drone-run-example.png)

![A finding highlighted on the DPS graph](https://raw.githubusercontent.com/SpecialChurch/DRGSurvivor-DamageTracker/master/screenshots/run-review-peakdpstooltipandhighlight-drone-run-example.png)

![Milestones on the timeline](https://raw.githubusercontent.com/SpecialChurch/DRGSurvivor-DamageTracker/master/screenshots/timeline-milestone-example.png)

![Status Applied tooltip](https://raw.githubusercontent.com/SpecialChurch/DRGSurvivor-DamageTracker/master/screenshots/run-review-statusapplicationexample-drone-run-example.png)

- Lanes page puts every source in its own lane on one timeline, so you can trace a spike back to what caused it

![Lanes page](https://raw.githubusercontent.com/SpecialChurch/DRGSurvivor-DamageTracker/master/screenshots/run-review-lanes-drone-run-example.png)

- Dive Stats page
  - Damage taken, healing (and how much was Life Regen), damage mitigated by Armor and Dodge, how many hits you dodged, lowest health
  - Biggest hit you dealt and biggest hit you took, with what did it, and total overkill damage
  - How long the final boss took to kill, from your first hit on it
  - Who hurt you the most, by enemy type, plus enemy projectiles, explosions, Ground Zones and status effects
  - Lootbugs killed, Exploders baited into going off without hurting you, Gold and Nitra interest paid at the Drop Pod
  - Health over the whole run on one graph

![Dive Stats page](https://raw.githubusercontent.com/SpecialChurch/DRGSurvivor-DamageTracker/master/screenshots/run-review-dive-stats-example.png)

- The header shows the mission, Hazard level, biome and how the run ended
- Controls
  - Tab or 1, 2, 3 switches page, Newer and Older (or Left and Right) change run, Up and Down change graph
  - Runs are numbered oldest first, so the latest is "Run N / N"
  - Mouse wheel zooms the graph, click a Depth to zoom to it, Home resets
  - Escape or F8 closes it
- Runs are saved as small files on your PC, the last 50 by default. Nothing is uploaded anywhere.

## Install
- In r2modman, Gale or Thunderstore Mod Manager, search for DamageTracker, install it and launch the game from the mod manager
  - BepInExPack IL2CPP is installed with it
- Manual install: install BepInExPack IL2CPP, run the game once, then put DamageTracker.dll in BepInEx/plugins
- Updates keep your settings and saved runs

## Settings
- Change everything in game with **ModMenu** by tobipolar, or in the config file at BepInEx/config/turtle12.drgsurvivor.damagetracker.cfg
- Position, lock, scale, width, bar height and how many rows show, and whether it shows in the shop
- Which columns show, sort by DPS or total, text sizes and colors, shadow or outline on text
- Status panel on or off with its own columns, rows and sorting
- Review key, opening the review automatically, how many runs to keep

![The settings in ModMenu](https://raw.githubusercontent.com/SpecialChurch/DRGSurvivor-DamageTracker/master/screenshots/mod-setting-example-requiressettinsmod.png)

## Known issues
- Built and tested in single player. Co-op mods are not tested and only your own damage is tracked.
- Environment damage counts toward the run total, so the mod's total can be a bit higher than the game's
- Runs saved before 0.5.13 have no Dive Stats
- A big game update can break it until we put out a fix

## Feedback
- Ideas, questions and anything else go in the feedback discussion: https://github.com/SpecialChurch/DRGSurvivor-DamageTracker/discussions/1
- Bugs go in an issue, see below

## Reporting a bug
- Open an issue at https://github.com/SpecialChurch/DRGSurvivor-DamageTracker/issues, the bug report form asks for everything below
- Turn on **DebugLog** in the General settings, restart the game and play until it happens again
- Attach LogOutput.log
  - In r2modman: Settings, then Browse profile folder, then the BepInEx folder
  - Add ErrorLog.log from the same folder if the game crashed
- For anything about a run's numbers, attach that run's file too
  - The newest run-....json in %USERPROFILE%\AppData\LocalLow\Funday Games\DRG Survivor\DamageTracker\runs
- Say which mod version, the mission and biome, what happened and what you expected
- LogOutput.log has your Windows user name in a file path and ErrorLog.log has your Steam ID. Remove them before posting if you would rather keep them private.

## Source
- Code, issues and build notes: https://github.com/SpecialChurch/DRGSurvivor-DamageTracker
- Every version's changes are in the Changelog tab, or CHANGELOG.md in the repo
- MIT license
