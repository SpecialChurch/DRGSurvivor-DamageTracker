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

        public static ConfigEntry<bool> Enabled, HideWhenPaused, ShowInShop, DebugLog;
        public static ConfigEntry<string> ReviewKey;

        public static ConfigEntry<float> AnchorX, AnchorY, Scale, BackgroundOpacity, MinPercent;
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
            ShowInShop = Add(c, General, "ShowInShop", true, "Shows the meter in the shop as well, so your numbers are there while you pick upgrades.");
            ReviewKey = Add(c, General, "ReviewKey", "F8", "Opens the run review in the main menu or on the end screen.",
                new AcceptableValueList<string>("F6", "F7", "F8", "F9", "F10", "F11", "F12", "Home", "End", "Insert", "Delete"));
            // Off for new installs. BepInEx keeps the value already in an existing config file, so this only changes new ones.
            DebugLog = Add(c, General, "DebugLog", false, "Writes extra detail to the BepInEx log (LogOutput.log). Turn it on when sending us a bug report.");

            AnchorX = Add(c, Layout, "AnchorX", 0.015f, "Where the meter sits across the screen. 0 is the left edge, 1 the right. Dragging the meter sets this too.", new AcceptableValueRange<float>(0f, 1f));
            AnchorY = Add(c, Layout, "AnchorY", 0.26f, "Where the meter sits down the screen. 0 is the top edge, 1 the bottom.", new AcceptableValueRange<float>(0f, 1f));
            Locked = Add(c, Layout, "Locked", false, "Locks the meter in place so it can't be dragged. Same as the lock next to the meter while paused.");
            Scale = Add(c, Layout, "Scale", 1f, "Size of the whole meter.", new AcceptableValueRange<float>(0.5f, 3f));
            PanelWidth = Add(c, Layout, "PanelWidth", 440, "Width of the meter in pixels, before Scale.", new AcceptableValueRange<int>(240, 900));
            BarHeight = Add(c, Layout, "BarHeight", 24, "Height of each bar in pixels.", new AcceptableValueRange<int>(14, 48));
            RowGap = Add(c, Layout, "RowGap", 2, "Space between bars in pixels.", new AcceptableValueRange<int>(0, 12));
            MaxRows = Add(c, Layout, "MaxRows", 10, "Most damage bars shown at once.", new AcceptableValueRange<int>(1, 24));
            MinPercent = Add(c, Layout, "MinPercent", 0.5f, "Hides sources that dealt less than this percent of all damage.", new AcceptableValueRange<float>(0f, 20f));
            BackgroundOpacity = Add(c, Layout, "BackgroundOpacity", 0.35f, "How dark the backing behind the meter is.", new AcceptableValueRange<float>(0f, 1f));
            SortBy = Add(c, Layout, "SortOrder", "DPS", "Sorts the damage bars by DPS or by total damage.", new AcceptableValueList<string>("DPS", "Total"));
            BarBasis = Add(c, Layout, "BarBasis", "Top source", "Top source measures every bar against the biggest one. Share of total makes each bar its part of all damage.",
                new AcceptableValueList<string>("Top source", "Share of total"));

            ShowIcons = Add(c, Columns, "ShowIcons", true, "Shows the damage type icon in front of each source.");
            ShowHeader = Add(c, Columns, "ShowHeader", true, "Shows the column names above the bars.");
            ShowTotal = Add(c, Columns, "ShowTotal", true, "Shows each source's total damage.");
            ShowDps = Add(c, Columns, "ShowDps", true, "Shows each source's DPS.");
            ShowPercent = Add(c, Columns, "ShowPercent", true, "Shows each source's share of all damage.");
            ShowCrit = Add(c, Columns, "ShowCrit", true, "Shows each weapon's crit rate.");
            ShowSummary = Add(c, Columns, "ShowSummary", true, "Shows the crit, super crit, threat and depth chips under the header.");

            BodySize = Add(c, Text, "BodySize", 16, "Size of source names.", new AcceptableValueRange<int>(8, 40));
            NumberSize = Add(c, Text, "NumberSize", 16, "Size of numbers and column names.", new AcceptableValueRange<int>(8, 40));
            HeaderSize = Add(c, Text, "HeaderSize", 20, "Size of the headers.", new AcceptableValueRange<int>(8, 48));
            TextEffect = Add(c, Text, "TextEffect", "Shadow", "Edge behind the text. Shadow is soft, Outline is hard.", new AcceptableValueList<string>("None", "Shadow", "Outline"));
            EffectThickness = Add(c, Text, "EffectThickness", 2, "Size of the shadow or outline in pixels.", new AcceptableValueRange<int>(1, 3));
            BodyColor = Add(c, Text, "BodyColor", "#FFFFFF", "Color of source names, as a hex code.");
            NumberColor = Add(c, Text, "NumberColor", "#FFE08A", "Color of numbers, as a hex code.");
            HeaderColor = Add(c, Text, "HeaderColor", "#FFB000", "Color of the column names, as a hex code.");
            UseGameFonts = Add(c, Text, "UseGameFonts", true, "Uses the game's own fonts once they load. Off uses Unity's default font.");

            ShowStatus = Add(c, Status, "ShowStatus", true, "Shows the status panel under the damage bars: who applied which status, and how often.");
            ShowStatusHeader = Add(c, Status, "ShowHeader", true, "Shows the column names above the status bars.");
            ShowStatusRate = Add(c, Status, "ShowRate", true, "Shows each source's applications per second (APS).");
            ShowStatusTotal = Add(c, Status, "ShowTotal", true, "Shows each source's total applications.");
            ShowStatusPercent = Add(c, Status, "ShowPercent", true, "Shows each source's share of all applications.");
            ShowStatusIcons = Add(c, Status, "ShowIcons", true, "Shows the damage type icon in front of each source in the status panel.");
            StatusRows = Add(c, Status, "StatusRows", 6, "Most status bars shown at once.", new AcceptableValueRange<int>(1, 12));
            StatusMinPercent = Add(c, Status, "MinPercent", 0.5f, "Hides sources below this percent of all applications, unless they applied at least this much of one status.", new AcceptableValueRange<float>(0f, 20f));
            StatusSortBy = Add(c, Status, "SortOrder", "Rate", "Sorts the status bars by applications per second or by total.", new AcceptableValueList<string>("Rate", "Total"));
            StatusBarBasis = Add(c, Status, "BarBasis", "Top source", "Top source measures every bar against the biggest one. Share of total makes each bar its part of all applications.",
                new AcceptableValueList<string>("Top source", "Share of total"));

            SaveRuns = Add(c, History, "SaveRuns", true, "Saves a small file for every finished run. The run review reads these.");
            AutoOpenReview = Add(c, History, "AutoOpenReview", true, "Opens the run review on the end screen. The review key works either way.");
            KeepRuns = Add(c, History, "KeepRuns", 50, "How many saved runs to keep. The oldest go first.", new AcceptableValueRange<int>(5, 200));
            SampleSeconds = Add(c, History, "SampleSeconds", 2, "Seconds between timeline points in saved runs. Lower means more detail and bigger files.", new AcceptableValueRange<int>(1, 10));
            ShowReviewIcons = Add(c, History, "ShowIcons", true, "Shows damage type icons on the source chips in the run review.");
            HideEmptySources = Add(c, History, "HideEmptySources", true, "Leaves sources that dealt no damage and applied nothing out of the run review.");
            SmoothLines = Add(c, History, "SmoothLines", true, "Draws the review graphs with smooth lines. Turn it off if the lines look broken.");
        }

        public static Color Parse(ConfigEntry<string> entry, Color fallback) =>
            ColorUtility.TryParseHtmlString(entry.Value, out var c) ? c : fallback;

        private static ConfigEntry<T> Add<T>(ConfigFile c, string section, string key, T value, string info, AcceptableValueBase range = null) =>
            c.Bind(section, key, value, new ConfigDescription(info, range));
    }
}
