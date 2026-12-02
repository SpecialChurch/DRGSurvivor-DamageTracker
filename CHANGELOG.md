## 0.5.14 (2026-12-02)
- Filters in the Run Review: show All Sources, Player Only, or turn each kind of source on and off. Player Only hides exploders, biome hazards, pods and anything with no known source. P toggles it.
- Tooltips show full numbers, so hovering something like 31M shows 31,265,815
- The Run Review background is the holo map from the game's own end screens
- Gold and Nitra graph on the Dive Stats page, with how much of each you collected and spent
- New Opacity setting for the whole meter
- New DebugOverlay setting that shows your FPS and how much time the mod takes each frame
- Removed the UseGameFonts setting, it never did anything
- Fewer yellow warnings in the BepInEx console when the game starts
- Fixed the meter not showing in the shop between Depths
- Fixed the lock button disappearing before you could click it. It sits in the meter's header now.
- Fixed exploders that blew up on you not counting toward Caught You in the Blast
- Fixed BackgroundOpacity at max still being a bit see-through
- Fixed some Run Review text running past its box, and tooltip labels wrapping when they had room

## 0.5.13 (2026-12-02)
- New Dive Stats page in the Run Review: damage taken, healing, what Armor and Dodge saved you, your biggest hit, overkill, the final boss, Lootbugs, exploders you baited, interest, which enemies hurt you the most, and a health graph for the whole run
- Drag the meter anywhere while paused, and lock it in place
- Freeze is tracked on its own, separate from Slow
- The Run Review header shows whether the mission was completed, failed or abandoned
- Text uses the game's own names (B0b-33, Multi Crit, Critical Hit) and every icon comes from the game
- Small sources aren't hidden by default anymore, every source shows until the meter runs out of rows
- Newer and Older swapped sides in the Run Review
- Fixed overclocks showing the game's internal names in the Run Review

## 0.5.12 (2026-12-01)
- Meter tooltips work while you play as well as while paused
- The Run Review numbers your runs oldest to newest, with Older and Newer buttons to step through them
- Steps for reporting a bug in the README
- Fixed DPS reading way too high after continuing a run from the game's mid-run save
- Fixed a hitch on the first frame of a continued run

## 0.5.11 (2026-12-01)
- First release on Thunderstore
- Supply Pods, Exchange Pods, the Drop Pod and B0b-33 get their own rows when they hurt enemies, and pod landings show on the Run Review timeline
- BepInExPack IL2CPP installs automatically with the mod
- Fewer warnings in the BepInEx log on every launch
