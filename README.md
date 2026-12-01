An in-run damage meter for Deep Rock Galactic: Survivor, by Turtle-12 and SlyVitality.

The game tracks DPS per weapon. This shows the rest of the picture while you play: statuses, artifacts, Bosco, melee, the environment, crit rates and who is applying what. When the run ends you get a full breakdown with graphs, and every run is saved so you can look back at it later.

Read only. It doesn't change any game values, so achievements should still work.

## In-run meter
- One bar per **damage source**
  - Every weapon, each damage over time status, Bosco, melee, and any artifact or class artifact that deals damage
  - Columns for DPS, total damage, share of all damage, and the crit and super crit rate each source is actually hitting
  - Weapon DPS and totals come from the game's own tracking, so they match the in-game numbers
  - Bars are colored by damage type and split when a source deals more than 1 type, Carrier Drone for example
- Status panel under it shows who is applying what
  - Applications per second, totals and share for each source, split by status
  - Freezes are counted as enemies actually frozen, shown in each source's tooltip
- Environment damage gets its own rows
  - Exploders blowing up other enemies, Biome Hazards (explosive plants, falling rocks, icicles, twisters, red vines, etc.) and pods landing on things (supply pods, Brood Harvest's exchange pods, the drop pod)
- Chips under the header for crit rate, super crit rate, threat and depth
- Uses the game's own damage type and HUD icons
- Hover any row or chip to see what it means and the numbers behind it, while playing or paused

## Run review
- Opens on the end screen, or press **F8** in the main menu to look back at old runs
- Briefing page
  - Total damage, average DPS, run length, max threat and crit rate
  - A few findings pulled from the run, like which depth carried it or which weapon applied the most of a status
  - Graph of damage, DPS, or DPS by damage type across the run, with weapon and artifact pickups marked and threat underneath
  - A card per depth with its DPS, damage type mix, threat and what you picked up there
- Lanes page puts every source in its own lane on one timeline, so you can trace a spike back to what caused it
- Controls
  - Tab switches page, Older and Newer (or Left and Right) change run, Up and Down change graph
  - Runs are numbered oldest first, so the latest is "Run N / N"
  - Mouse wheel zooms the graph, click a depth to zoom to it, Home resets
  - Escape or F8 closes it
- Runs are saved as small files on your PC, the last 50 by default. Nothing is uploaded anywhere.

## Install
- In r2modman, Gale or Thunderstore Mod Manager, search for DamageTracker, install it and launch the game from the mod manager
  - BepInExPack IL2CPP is installed with it
- Manual install: install BepInExPack IL2CPP, run the game once, then put DamageTracker.dll in BepInEx/plugins
- Updates keep your settings and saved runs

## Settings
- Change everything in game with **ModMenu** by tobipolar, or in the config file at BepInEx/config/turtle12.drgsurvivor.damagetracker.cfg
- Position, scale, width, bar height and how many rows show
- Which columns show, sort by DPS or total, text sizes and colors, shadow or outline on text
- Status panel on or off with its own columns, rows and sorting
- Review key, opening the review automatically, how many runs to keep

## Known issues
- Built and tested in single player. Co-op mods aren't tested and only your own damage is tracked.
- Damage taken isn't tracked yet
- Environment damage counts toward the run total, so the mod's total can be a bit higher than the game's
- Text uses Unity's default font for now
- A big game update can break it until we put out a fix

## Reporting a bug
- Open an issue at https://github.com/SpecialChurch/DRGSurvivor-DamageTracker/issues, the bug report form asks for everything below
- Turn on **DebugLog** in the General settings, restart the game and play until it happens again
- Attach LogOutput.log
  - In r2modman: Settings, then Browse profile folder, then the BepInEx folder
  - Add ErrorLog.log from the same folder if the game crashed
- For anything about a run's numbers, attach that run's file too
  - The newest run-....json in %USERPROFILE%\AppData\LocalLow\Funday Games\DRG Survivor\DamageTracker\runs
- Say which mod version, the mission and biome, what happened and what you expected
- LogOutput.log has your Windows user name in a file path and ErrorLog.log has your Steam ID. Remove them before posting if you'd rather keep them private.

## Source
- Code, issues and build notes: https://github.com/SpecialChurch/DRGSurvivor-DamageTracker
- MIT license
