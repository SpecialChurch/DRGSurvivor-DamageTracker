Damage meter for Deep Rock Galactic: Survivor, by Turtle-12 and SlyVitality. It shows damage and status application for every source during a run, and saves each run for a full Run Review afterwards.

Read only: it changes no game values, and Steam achievements still work.

![The meter during a run](https://raw.githubusercontent.com/SpecialChurch/DRGSurvivor-DamageTracker/master/screenshots/slitherrun-example-dmgmeterbars.png)

## Meter
- One bar per damage source: weapons, damage over time, Bosco, melee, artifacts and the environment
- DPS, total, share, and Critical Hit and Multi Crit rate for each source
- Weapon numbers come from the game's own tracking, so they match its end screen
- Status panel under the bars with who applied Burn, Corrode, Shock, Slow and Freeze
- Hover anything for the numbers behind it
- Shows in the shop too. Drag it anywhere while paused and lock it in place.
- Size, columns, colors and opacity are all in the settings

![A source tooltip next to the game's own weapon stats](https://raw.githubusercontent.com/SpecialChurch/DRGSurvivor-DamageTracker/master/screenshots/gameandmodstatsmatching-example.png)

## Run Review
- Opens on the end screen, or press F8 in the main menu to look back at old runs
- **Briefing**: totals, a few findings from the run, a DPS graph with your pickups on it, and a card per Depth

![Briefing page](https://raw.githubusercontent.com/SpecialChurch/DRGSurvivor-DamageTracker/master/screenshots/slitherrun-example-briefing.png)

- **Lanes**: every source in its own lane on one timeline

![Lanes page](https://raw.githubusercontent.com/SpecialChurch/DRGSurvivor-DamageTracker/master/screenshots/slitherrun-example-lanes.png)

- **Dive Stats**: damage taken, healing, Armor and Dodge, the final boss, Lootbugs, Exploders baited, who hurt you the most, and your Gold and Nitra over the run

![Dive Stats page](https://raw.githubusercontent.com/SpecialChurch/DRGSurvivor-DamageTracker/master/screenshots/slitherrun-example-stats.png)

- Filter to Player Only, or turn each kind of source on and off
- Tooltips show full numbers
- Tab or 1, 2, 3 switch pages, the Left and Right arrow keys switch runs, P switches Player Only, the mouse wheel zooms the graphs, and Escape or F8 closes it
- The last 50 runs are kept on your PC

## Install
- Install DamageTracker with r2modman, Gale or Thunderstore Mod Manager. BepInExPack IL2CPP comes with it.
- Manual install: install BepInExPack IL2CPP, run the game once, then put DamageTracker.dll in BepInEx/plugins

## Settings
- Change them in game with ModMenu by tobipolar, or in BepInEx/config/turtle12.drgsurvivor.damagetracker.cfg

![The settings in ModMenu](https://raw.githubusercontent.com/SpecialChurch/DRGSurvivor-DamageTracker/master/screenshots/mod-setting-example-requiressettinsmod.png)

## Known issues
- We only test in single player. In co-op it tracks your own damage only.
- Environment damage counts toward the run total, so our total can be a bit higher than the game's. Player Only in the Run Review leaves it out.
- Runs saved before 0.5.13 have no Dive Stats
- A big game update can break it until we put out a fix

## Feedback and bugs
- Ideas and questions go in our feedback discussion: https://github.com/SpecialChurch/DRGSurvivor-DamageTracker/discussions/1
- Bugs go in an issue: https://github.com/SpecialChurch/DRGSurvivor-DamageTracker/issues
- Before reporting a bug, turn on **DebugLog** in the General settings, restart the game and play until it happens again
- Attach LogOutput.log from the BepInEx folder, plus ErrorLog.log if the game crashed
  - In r2modman: Settings, then Browse profile folder, then BepInEx
- For a run's numbers, also attach the newest run file from %USERPROFILE%\AppData\LocalLow\Funday Games\DRG Survivor\DamageTracker\runs
- LogOutput.log has your Windows user name in it and ErrorLog.log has your Steam ID. Remove them before posting if you want to keep them private.

## More screenshots
![A Depth card highlighted on the graph](https://raw.githubusercontent.com/SpecialChurch/DRGSurvivor-DamageTracker/master/screenshots/slitherrun-example-briefing-depthhighlighted.png)

![The Peak DPS finding highlighted on the graph](https://raw.githubusercontent.com/SpecialChurch/DRGSurvivor-DamageTracker/master/screenshots/slitherrun-example-briefing-peakdpsfindinghighlighted.png)

![Status Applied tooltip](https://raw.githubusercontent.com/SpecialChurch/DRGSurvivor-DamageTracker/master/screenshots/statusapplicationtooltip-example.png)

![A Fire build: Briefing](https://raw.githubusercontent.com/SpecialChurch/DRGSurvivor-DamageTracker/master/screenshots/plasmarun-example-briefing.png)

![A Fire build: Lanes](https://raw.githubusercontent.com/SpecialChurch/DRGSurvivor-DamageTracker/master/screenshots/plasmarun-example-lanes.png)

![A Fire build: Dive Stats](https://raw.githubusercontent.com/SpecialChurch/DRGSurvivor-DamageTracker/master/screenshots/plasmarun-example-stats.png)

## Source
- Code and build notes: https://github.com/SpecialChurch/DRGSurvivor-DamageTracker
- Changes for every version are in the Changelog tab, or CHANGELOG.md in the repo
- MIT license
