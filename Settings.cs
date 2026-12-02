// Authors: Turtle-12 & SlyVitality
// All user facing options. ModMenu shows every BepInEx config entry: bool = checkbox,
// number with a range = slider, string with a value list = selector.

using BepInEx.Configuration;
using UnityEngine;

namespace DamageTracker
{
    internal static class Settings
    {
        // Section names are part of the config file. Renaming one resets everything in it to defaults (0.4.1 moved
        // Status and History up a number when the font section went away).
        private const string General = "1 General", Layout = "2 Layout", Columns = "3 Columns",
            Text = "4 Text", Status = "5 Status", History = "6 History";

        public static ConfigEntry<bool> Enabled, HideWhenPaused, ShowInShop, DebugLog, DebugOverlay;
        public static ConfigEntry<string> ReviewKey;

        public static ConfigEntry<float> AnchorX, AnchorY, Scale, Opacity, BackgroundOpacity, MinPercent;
        public static ConfigEntry<int> PanelWidth, BarHeight, RowGap, MaxRows;
        public static ConfigEntry<string> SortBy, BarBasis;
        public static ConfigEntry<bool> Locked;

        public static ConfigEntry<bool> ShowIcons, ShowHeader, ShowTotal, ShowDps, ShowPercent, ShowCrit, ShowSummary;

        public static ConfigEntry<int> BodySize, NumberSize, HeaderSize, EffectThickness;
        public static ConfigEntry<string> TextEffect, BodyColor, NumberColor, HeaderColor;
        public static ConfigEntry<bool> UseGameFonts;

        public static ConfigEntry<bool> ShowStatus, ShowStatusHeader, ShowStatusRate, ShowStatusTotal, ShowStatusPercent, ShowStatusIcons;
        public static ConfigEntry<int> StatusRows;
        public static ConfigEntry<float> StatusMinPercent;
        public static ConfigEntry<string> StatusSortBy, StatusBarBasis;

        public static ConfigEntry<bool> SaveRuns, AutoOpenReview, ShowReviewIcons, SmoothLines, HideEmptySources;
        public static ConfigEntry<int> KeepRuns, SampleSeconds;

        public static void Bind(ConfigFile c)
        {
            Enabled = Add(c, General, "Enabled", true, "Shows the damage meter during a dive.");
            HideWhenPaused = Add(c, General, "HideWhenPaused", false, "Hides the meter while the game is paused.");
            ShowInShop = Add(c, General, "ShowInShop", true, "Shows the meter in the shop between Depths as well, so your numbers are there while you pick upgrades.");
            ReviewKey = Add(c, General, "ReviewKey", "F8", "Key that opens the Run Review from the main menu or the end screen.",
                new AcceptableValueList<string>("F6", "F7", "F8", "F9", "F10", "F11", "F12", "Home", "End", "Insert", "Delete"));
            // Off for new installs. BepInEx keeps the value already in an existing config file, so this only changes new ones.
            DebugLog = Add(c, General, "DebugLog", false, "Writes extra detail to the BepInEx log (LogOutput.log). Turn this on when sending a bug report.");
            DebugOverlay = Add(c, General, "DebugOverlay", false, "Shows frame timing in the top right corner: FPS, how much of each frame the mod uses, hooks per frame, hitches and memory.");

            AnchorX = Add(c, Layout, "AnchorX", 0.015f, "Horizontal position of the meter. 0 is the left edge of the screen and 1 is the right. Dragging the meter while paused also sets this.", new AcceptableValueRange<float>(0f, 1f));
            AnchorY = Add(c, Layout, "AnchorY", 0.26f, "Vertical position of the meter. 0 is the top edge of the screen and 1 is the bottom. Dragging the meter while paused also sets this.", new AcceptableValueRange<float>(0f, 1f));
            Locked = Add(c, Layout, "Locked", false, "Locks the meter so it cannot be repositioned by dragging. The lock in the meter header while paused or in the shop does the same.");
            Scale = Add(c, Layout, "Scale", 1f, "Scales the size of the whole meter.", new AcceptableValueRange<float>(0.5f, 3f));
            PanelWidth = Add(c, Layout, "PanelWidth", 440, "Width of the meter in pixels, before Scale is applied.", new AcceptableValueRange<int>(240, 900));
            BarHeight = Add(c, Layout, "BarHeight", 24, "Height of each bar in pixels.", new AcceptableValueRange<int>(14, 48));
            RowGap = Add(c, Layout, "RowGap", 2, "Space between bars in pixels.", new AcceptableValueRange<int>(0, 12));
            MaxRows = Add(c, Layout, "MaxRows", 10, "The most damage sources shown at once.", new AcceptableValueRange<int>(1, 24));
            MinPercent = Add(c, Layout, "MinPercent", 0f, "Hides damage sources below this percent of all damage. At 0, every source shows until MaxRows is reached.", new AcceptableValueRange<float>(0f, 20f));
            Opacity = Add(c, Layout, "Opacity", 1f, "Opacity of the whole meter: bars, text, icons and background.", new AcceptableValueRange<float>(0.1f, 1f));
            BackgroundOpacity = Add(c, Layout, "BackgroundOpacity", 0.35f, "How dark the background behind the meter is. At 1 it is solid.", new AcceptableValueRange<float>(0f, 1f));
            SortBy = Add(c, Layout, "SortOrder", "DPS", "Sorts the damage bars by DPS or by total damage.", new AcceptableValueList<string>("DPS", "Total"));
            BarBasis = Add(c, Layout, "BarBasis", "Top source", "Top source scales every bar against the biggest source. Share of total scales each bar to its share of all damage.",
                new AcceptableValueList<string>("Top source", "Share of total"));

            ShowIcons = Add(c, Columns, "ShowIcons", true, "Shows the damage type icon in front of each source.");
            ShowHeader = Add(c, Columns, "ShowHeader", true, "Shows the column names above the bars.");
            ShowTotal = Add(c, Columns, "ShowTotal", true, "Shows the total damage of each source.");
            ShowDps = Add(c, Columns, "ShowDps", true, "Shows the DPS of each source.");
            ShowPercent = Add(c, Columns, "ShowPercent", true, "Shows each source's share of all damage.");
            ShowCrit = Add(c, Columns, "ShowCrit", true, "Shows each weapon's real Critical Hit rate.");
            ShowSummary = Add(c, Columns, "ShowSummary", true, "Shows the Critical Hit, Multi Crit, Threat and Depth chips under the header.");

            BodySize = Add(c, Text, "BodySize", 16, "Text size of the source names.", new AcceptableValueRange<int>(8, 40));
            NumberSize = Add(c, Text, "NumberSize", 16, "Text size of the numbers and column names.", new AcceptableValueRange<int>(8, 40));
            HeaderSize = Add(c, Text, "HeaderSize", 20, "Text size of the headers.", new AcceptableValueRange<int>(8, 48));
            TextEffect = Add(c, Text, "TextEffect", "Shadow", "Edge drawn behind the text. Shadow is soft and Outline is hard.", new AcceptableValueList<string>("None", "Shadow", "Outline"));
            EffectThickness = Add(c, Text, "EffectThickness", 2, "Size of the text shadow or outline in pixels.", new AcceptableValueRange<int>(1, 3));
            BodyColor = Add(c, Text, "BodyColor", "#FFFFFF", "Color of the source names, as a hex code.");
            NumberColor = Add(c, Text, "NumberColor", "#FFE08A", "Color of the numbers, as a hex code.");
            HeaderColor = Add(c, Text, "HeaderColor", "#FFB000", "Color of the column names, as a hex code.");
            UseGameFonts = Add(c, Text, "UseGameFonts", true, "Uses the game's own fonts, Rift Soft for headers and Acumin Pro for everything else. Turning this off uses Unity's default font.");

            ShowStatus = Add(c, Status, "ShowStatus", true, "Shows the status panel under the damage bars, with which sources applied which status and how often.");
            ShowStatusHeader = Add(c, Status, "ShowHeader", true, "Shows the column names above the status bars.");
            ShowStatusRate = Add(c, Status, "ShowRate", true, "Shows each source's status applications per second (APS).");
            ShowStatusTotal = Add(c, Status, "ShowTotal", true, "Shows each source's total status applications.");
            ShowStatusPercent = Add(c, Status, "ShowPercent", true, "Shows each source's share of all status applications.");
            ShowStatusIcons = Add(c, Status, "ShowIcons", true, "Shows the damage type icon in front of each source in the status panel.");
            StatusRows = Add(c, Status, "StatusRows", 6, "The most status sources shown at once.", new AcceptableValueRange<int>(1, 12));
            StatusMinPercent = Add(c, Status, "MinPercent", 0f, "Hides sources below this percent of all status applications, unless they applied at least this percent of one status. At 0, every source shows until StatusRows is reached.", new AcceptableValueRange<float>(0f, 20f));
            StatusSortBy = Add(c, Status, "SortOrder", "Rate", "Sorts the status bars by applications per second or by total applications.", new AcceptableValueList<string>("Rate", "Total"));
            StatusBarBasis = Add(c, Status, "BarBasis", "Top source", "Top source scales every bar against the biggest source. Share of total scales each bar to its share of all status applications.",
                new AcceptableValueList<string>("Top source", "Share of total"));

            SaveRuns = Add(c, History, "SaveRuns", true, "Saves a small file for every finished run, which the Run Review reads.");
            AutoOpenReview = Add(c, History, "AutoOpenReview", true, "Opens the Run Review on the end screen. The review key still works when this is off.");
            KeepRuns = Add(c, History, "KeepRuns", 50, "How many saved runs to keep. The oldest are deleted first.", new AcceptableValueRange<int>(5, 200));
            SampleSeconds = Add(c, History, "SampleSeconds", 2, "Seconds between timeline points in saved runs. Lower gives more detail and bigger files.", new AcceptableValueRange<int>(1, 10));
            ShowReviewIcons = Add(c, History, "ShowIcons", true, "Shows damage type icons on the source chips in the Run Review.");
            HideEmptySources = Add(c, History, "HideEmptySources", true, "Leaves sources that dealt no damage and applied no status out of the Run Review.");
            SmoothLines = Add(c, History, "SmoothLines", true, "Draws the Run Review graphs with smooth lines. Turn this off if the lines look broken.");

            MoveOffOldDefaults();
        }

        // Defaults that changed after release. BepInEx keeps whatever an existing config file says, so a player who never
        // touched a setting would keep its old default forever. A setting still at the old default moves to the new one,
        // once. What has been done is kept in a small file of its own, so it never shows in ModMenu. A player who picked
        // the old value on purpose before the change gets moved too; that is the cost of not tracking every edit.
        private static void MoveOffOldDefaults()
        {
            try
            {
                var state = new ConfigFile(System.IO.Path.Combine(BepInEx.Paths.ConfigPath, Plugin.Guid + ".state.cfg"), true);
                var done = state.Bind("State", "DefaultsVersion", 0, "Which changes to default settings have been applied. Not a setting.");
                if (done.Value >= 1) return;
                // 0.5.13: MinPercent 0.5 to 0 for both panels, so every source shows until the row limit
                if (Mathf.Approximately(MinPercent.Value, 0.5f)) MinPercent.Value = 0f;
                if (Mathf.Approximately(StatusMinPercent.Value, 0.5f)) StatusMinPercent.Value = 0f;
                done.Value = 1;
            }
            catch (System.Exception e) { Plugin.L.LogWarning("Could not update old default settings: " + e.Message); }
        }

        public static Color Parse(ConfigEntry<string> entry, Color fallback) =>
            ColorUtility.TryParseHtmlString(entry.Value, out var c) ? c : fallback;

        private static ConfigEntry<T> Add<T>(ConfigFile c, string section, string key, T value, string info, AcceptableValueBase range = null) =>
            c.Bind(section, key, value, new ConfigDescription(info, range));
    }
}
