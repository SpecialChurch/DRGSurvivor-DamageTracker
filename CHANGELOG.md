## 0.5.14 (2026-12-02)
- Run Review filter: All Sources, Player Only, or a switch for each kind of source. P switches Player Only on and off.
  - Player Only leaves out exploders, biome hazards, pods and hits with no known source
- Tooltips show full numbers, so hovering a short number like 31M shows every digit
- The Run Review uses the game's holo map background once the game has loaded it
- New Opacity setting fades the whole meter, and BackgroundOpacity at 1 is solid
- New DebugOverlay setting shows frame timing in the top right corner
- Gold and Nitra graph on the Dive Stats page, with how much of each you collected and spent
- UseGameFonts is removed. It never changed anything.
- The safety notes about shared game code no longer show as yellow warnings on every launch. They are in the debug log.
- Fixes
  - The lock sat outside the meter and disappeared before the mouse got to it. It now sits in the header whenever the meter can be moved.
  - The meter never showed in the shop. The mod missed the game switching to the shop, and now reads the game's state every frame.
  - Exploder blasts that hit you were not counted in Caught You in the Blast
  - F8 could do nothing in the main menu. The Run Review now reads its keys from the game's input too.
  - Tooltip labels wrapped while there was room, and the Run Review header chips let long text run past their edges

## 0.5.13 (2026-12-02)
- New Dive Stats page in the Run Review
  - Damage Taken, Healed, Mitigated by Armor and Dodge, Dodges, Biggest Hit Taken and Lowest Health
  - Biggest Hit, Overkill, Final Boss time, Lootbugs Killed, Exploders Baited and Interest Earned
  - Damage Taken From, by enemy family, and a Health graph for the whole run
- The meter shows in the shop between Depths, can be dragged anywhere while paused or in the shop, and has a lock
- Freeze is tracked as its own status next to Slow
- The Run Review header shows how the run ended, taken from the game's end screen
- Every data point reads "Label: value", and all text uses the game's own names (B0b-33, Multi Crit, Critical Hit)
- Every icon is one of the game's own
- Newer and Older swapped places in the Run Review
- MinPercent defaults to 0, so every source shows until the row limit is reached
- Fixes
  - The clock icon never picked up the game's icon
  - Overclock events showed the game's internal names

## 0.5.12 (2026-12-01)
- Tooltips on the meter work while playing, not only while paused
- The Run Review numbers runs oldest first and steps through them with Older and Newer buttons
- Bug report steps in the README, and the MIT license
- Fixes
  - A run continued from the game's mid-run save carried in damage from before the save, so DPS read far too high
  - The first meter frame of a continued run hitched
  - Exploders going off were logged as kills with no known cause

## 0.5.11 (2026-12-01)
- First Thunderstore release
- Supply Pods, Exchange Pods, the Drop Pod and B0b-33 get their own rows when they hurt enemies, and pod landings show on the timeline
- BepInExPack IL2CPP installs with the mod as a dependency
- Optional lookups no longer fill the log with warnings on every launch

## 0.5.9 (2026-12-01)
- Fix: the game crashed when a Salt Pits column dropped rocks

## 0.5.8 (2026-11-30)
- Map hazards that hurt enemies are named (falling rocks, TNT, Ommoran crystals and others)
- Hits nobody names go to the weapon or ability that caused them

## 0.5.7 (2026-11-30)
- Every hook checks it is running for the right object, the likely cause of a wrong Hazard level in 0.5.4
- Artifacts are found by one search, so new artifacts show up without an update
- Each freeze is counted once
- The text shadow defaults to 2 px

## 0.5.6 (2026-11-30)
- Fix: a black screen on start in 0.5.5

## 0.5.5 (2026-11-30)
- Environment damage is split into Exploders, Biome Hazards and Supply Pod rows
- Weapon damage is split by the damage type of each hit
- Sharper meter text

## 0.5.4 (2026-11-30)
- Damage the environment deals to enemies is tracked as its own sources

## 0.5.3 (2026-11-30)
- Status application is credited from the game's own call, so drones, trails and zones count for their weapon
- Threat is read live and kept per Depth, and the Run Review shows the mission, biome and Hazard level

## 0.5.2 (2026-11-30)
- The status panel works like the damage bars, with its own sort and filter settings
- Fewer hitches at the start of a run and when picking up weapons
- Fix: the game froze on the end screen at 1440p

## 0.5.1 (2026-11-30)
- Fix: errors in the meter, icons and Run Review on game version 1.2.4p

## 0.5.0 (2026-11-25)
- The game's own icons and fonts, a compact meter, and the Briefing and Lanes pages in the Run Review

## 0.3.1 to 0.4.1 (2026-11-25)
- First versions: the damage meter, the status panel, saved runs and the first Run Review
- Fixes to an end screen freeze and to status and freeze counting
