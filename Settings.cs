// Author: Turtle-12
// All user facing options. ModMenu shows every BepInEx config entry: bool = checkbox,
// number with a range = slider, string with a value list = selector.

using BepInEx.Configuration;
using UnityEngine;

namespace DamageTracker
{
    internal static class Settings
    {
        private const string General = "1 General", Layout = "2 Layout", Columns = "3 Columns",
            Text = "4 Text", FontsSection = "5 Fonts", Status = "6 Status", History = "7 History";

        public static ConfigEntry<bool> Enabled, HideWhenPaused, DebugLog;
        public static ConfigEntry<string> ReviewKey;

        public static ConfigEntry<float> AnchorX, AnchorY, Scale, BackgroundOpacity, MinPercent;
        public static ConfigEntry<int> PanelWidth, BarHeight, RowGap, MaxRows;
        public static ConfigEntry<string> SortBy, BarBasis;

        public static ConfigEntry<bool> ShowIcons, ShowHeader, ShowTotal, ShowDps, ShowPercent, ShowCrit, ShowSummary;

        public static ConfigEntry<int> BodySize, NumberSize, HeaderSize, EffectThickness;
        public static ConfigEntry<string> TextEffect, BodyColor, NumberColor, HeaderColor;

        public static ConfigEntry<string> BodyFont, NumberFont, HeaderFont;

        public static ConfigEntry<bool> ShowStatus, ShowStatusRate, ShowStatusTotal, ShowStatusIcons;
        public static ConfigEntry<int> StatusRows;

        public static ConfigEntry<bool> SaveRuns, AutoOpenReview, ShowReviewIcons, SmoothLines, HideEmptySources;
        public static ConfigEntry<int> KeepRuns, SampleSeconds;

        public static void Bind(ConfigFile c)
        {
            Enabled = Add(c, General, "Enabled", true, "Show the damage tracker.");
            HideWhenPaused = Add(c, General, "HideWhenPaused", false, "Hide the tracker while the game is paused.");
            ReviewKey = Add(c, General, "ReviewKey", "F8", "Key that opens the run review in the menu or end screen.",
                new AcceptableValueList<string>("F6", "F7", "F8", "F9", "F10", "F11", "F12", "Home", "End", "Insert", "Delete"));
            DebugLog = Add(c, General, "DebugLog", true, "Write calibration lines to the BepInEx log every 30 seconds of a run.");

            AnchorX = Add(c, Layout, "AnchorX", 0.015f, "Horizontal position, 0 is the left edge and 1 the right edge.", new AcceptableValueRange<float>(0f, 1f));
            AnchorY = Add(c, Layout, "AnchorY", 0.26f, "Vertical position, 0 is the top edge and 1 the bottom edge.", new AcceptableValueRange<float>(0f, 1f));
            Scale = Add(c, Layout, "Scale", 1f, "Scales the whole panel.", new AcceptableValueRange<float>(0.5f, 3f));
            PanelWidth = Add(c, Layout, "PanelWidth", 440, "Panel width in pixels before scaling.", new AcceptableValueRange<int>(240, 900));
            BarHeight = Add(c, Layout, "BarHeight", 24, "Height of each bar in pixels.", new AcceptableValueRange<int>(14, 48));
            RowGap = Add(c, Layout, "RowGap", 2, "Space between bars in pixels.", new AcceptableValueRange<int>(0, 12));
            MaxRows = Add(c, Layout, "MaxRows", 10, "Maximum number of damage bars.", new AcceptableValueRange<int>(1, 24));
            MinPercent = Add(c, Layout, "MinPercent", 0.5f, "Hide sources below this percent of total damage.", new AcceptableValueRange<float>(0f, 20f));
            BackgroundOpacity = Add(c, Layout, "BackgroundOpacity", 0.35f, "Opacity of the panel background.", new AcceptableValueRange<float>(0f, 1f));
            SortBy = Add(c, Layout, "SortOrder", "DPS", "Order the bars by DPS or by total damage.", new AcceptableValueList<string>("DPS", "Total"));
            BarBasis = Add(c, Layout, "BarBasis", "Top source", "Bar length is relative to the top source or to the share of total damage.",
                new AcceptableValueList<string>("Top source", "Share of total"));

            ShowIcons = Add(c, Columns, "ShowIcons", true, "Show icons next to source names in the damage panel.");
            ShowHeader = Add(c, Columns, "ShowHeader", true, "Show the row of column titles above the bars.");
            ShowTotal = Add(c, Columns, "ShowTotal", true, "Show total damage per source.");
            ShowDps = Add(c, Columns, "ShowDps", true, "Show DPS per source.");
            ShowPercent = Add(c, Columns, "ShowPercent", true, "Show share of total damage per source.");
            ShowCrit = Add(c, Columns, "ShowCrit", true, "Show crit and super crit rate per source where known.");
            ShowSummary = Add(c, Columns, "ShowSummary", true, "Show the summary line with total, DPS and crit rates.");

            BodySize = Add(c, Text, "BodySize", 16, "Size of names.", new AcceptableValueRange<int>(8, 40));
            NumberSize = Add(c, Text, "NumberSize", 16, "Size of numbers and subheadings.", new AcceptableValueRange<int>(8, 40));
            HeaderSize = Add(c, Text, "HeaderSize", 20, "Size of headers.", new AcceptableValueRange<int>(8, 48));
            TextEffect = Add(c, Text, "TextEffect", "Outline", "Effect behind the text.", new AcceptableValueList<string>("None", "Shadow", "Outline"));
            EffectThickness = Add(c, Text, "EffectThickness", 1, "Shadow offset or outline thickness in pixels.", new AcceptableValueRange<int>(1, 4));
            BodyColor = Add(c, Text, "BodyColor", "#FFFFFF", "Hex color of names.");
            NumberColor = Add(c, Text, "NumberColor", "#FFE08A", "Hex color of numbers.");
            HeaderColor = Add(c, Text, "HeaderColor", "#FFB000", "Hex color of headers.");

            BodyFont = Add(c, FontsSection, "Body", "BarlowCondensed-Regular", "Font for names: the file name of a .ttf or .otf in the plugins folder, without the extension. Blank uses the Unity default.");
            NumberFont = Add(c, FontsSection, "Numbers", "JetBrainsMono-Medium", "Font for numbers and subheadings.");
            HeaderFont = Add(c, FontsSection, "Headers", "BarlowCondensed-SemiBold", "Font for headers.");

            ShowStatus = Add(c, Status, "ShowStatus", true, "Show the status effect application panel under the damage panel.");
            ShowStatusRate = Add(c, Status, "ShowRate", true, "Show applications per second (APS) per weapon.");
            ShowStatusTotal = Add(c, Status, "ShowTotal", true, "Show total status applications per weapon.");
            StatusRows = Add(c, Status, "StatusRows", 6, "Maximum number of weapon rows in the status panel.", new AcceptableValueRange<int>(1, 12));
            ShowStatusIcons = Add(c, Status, "ShowIcons", true, "Show icons next to source names in the status panel.");

            SaveRuns = Add(c, History, "SaveRuns", true, "Save a small file for every finished run.");
            AutoOpenReview = Add(c, History, "AutoOpenReview", true, "Open the run review automatically on the end screen. The review key still opens it when this is off.");
            KeepRuns = Add(c, History, "KeepRuns", 50, "Number of saved runs to keep.", new AcceptableValueRange<int>(5, 200));
            SampleSeconds = Add(c, History, "SampleSeconds", 2, "Seconds between timeline samples in saved runs.", new AcceptableValueRange<int>(1, 10));
            ShowReviewIcons = Add(c, History, "ShowIcons", true, "Show icons next to source names in the run review.");
            HideEmptySources = Add(c, History, "HideEmptySources", true, "Leave sources that did no damage and applied no status out of the run review, such as the second half of a weapon the game tracks in two parts.");
            SmoothLines = Add(c, History, "SmoothLines", true, "Draw the review graph lines with the GPU line batch. Turn off if the lines look broken.");
        }

        public static Color Parse(ConfigEntry<string> entry, Color fallback) =>
            ColorUtility.TryParseHtmlString(entry.Value, out var c) ? c : fallback;

        private static ConfigEntry<T> Add<T>(ConfigFile c, string section, string key, T value, string info, AcceptableValueBase range = null) =>
            c.Bind(section, key, value, new ConfigDescription(info, range));
    }
}
