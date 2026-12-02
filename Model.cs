// Authors: Turtle-12 & SlyVitality
// Plain data shared by the live tracker, the HUD, the review panel and the history files.

using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace DamageTracker
{
    internal enum Kind { Weapon = 0, Dot = 1, Hazard = 2, Untracked = 3, Direct = 4, Artifact = 5 }

    internal sealed class SourceRec
    {
        public string Name;
        public Kind Kind;
        public Color Color;
        public int Type = -1;   // damage type index while live, -1 when not a typed source
        public double Total, Dps;
        public float First;
        public long Hits, Crits, Supers;
        public double[] Status = new double[7]; // per status split of this source's applications (Slow counted per application, Freeze per enemy frozen)
        public double TypedTotal;               // weapon total already added to Dmg, see Tracker.Refresh
        public double[] Dmg = new double[6];    // damage split by damage type, for the colored bars
        public double Stacks;                   // the game's exact stack total for a weapon, the counted applications for anything else
        public double StackRate;                // Applied per second
        public double Frozen { get => Status[6]; set => Status[6] = value; }   // enemies this source froze
        // What the status panels show: the stacks above, and enemies frozen on top, since the game counts no stacks for a freeze.
        public double Applied => Stacks + Frozen;
        public Dictionary<string, double> Parts; // what an environment source is made of (Biome Hazards: plant, icicle...)
        public bool Unlisted;                   // a melee or artifact source not credited with anything yet, see Tracker.Use

        // live only
        public List<WeaponHandler> Live;
        public double DeadTotal, DeadStacks;
        public float DeadTime;
        public double[] StatusRaw = new double[7];   // the same in the game's own stack units, to match TrackedStatusEffectStacks
        public double FrameTracked, FramePlaced;    // this frame: stacks the game credited, stacks the hooks placed (Tracker.Settle)
        public double Unmatched;                    // stacks the game credited that no application in the same frame matched
        public double Carry;                        // the hooks ahead of the game in the last frame, see Tracker.Settle
        public int CarryFrame = -9;
        public bool InFrame;
        public double[] HitType = new double[6];    // damage of this weapon's hits by the type each hit had, see Tracker.HitStart
        public double HitTypeSum;
    }

    internal sealed class Sample
    {
        public float T;
        public int Depth, Threat;
        public float Hp = -1f;  // the player's health as a share of max, -1 when not known (runs saved before 0.5.13)
        public int Gold = -1, Nitra = -1;   // in the wallet at this time, -1 when not known (runs saved before 0.5.14)
        public double[] Cum;   // cumulative damage per source index at this time
        public double[] Stat;  // cumulative status applications per type
    }

    internal sealed class Ev
    {
        public float T;
        public string Kind, Text;
    }

    internal sealed class Run
    {
        public string Id;
        public DateTime Start;
        public float Duration;
        public double Total;      // everything, the environment included
        public double EnvTotal;   // the part dealt by the environment: hazards, exploders, the supply pod
        public int MaxThreat;
        public string Mission, Biome;   // the game's mission type (Elimination, Escort, EggHunt, Pursuit) and biome name
        public int Hazard = -1;         // the game's hazard level index
        public bool Resumed;            // continued from the game's mid-run save; weapons' damage from before it is left out
        public int Result = -1;         // how the run ended, the game's own end condition (Names.Result), -1 when not known
        public long Rolls, Crits, Supers;
        public double ChanceSum;  // sum of the crit chance the game rolled with, for the average
        public double[] StatusGlobal = new double[7];
        public double[] Spread = new double[7];   // statuses that jumped to nearby enemies, credited to nobody
        public double Frozen { get => StatusGlobal[6]; set => StatusGlobal[6] = value; }   // enemies frozen
        public RunStats Stats;                      // the player side numbers, from 0.5.13 on; null in older run files
        public List<SourceRec> Sources = new();
        public List<Sample> Samples = new();
        public List<Ev> Events = new();
    }

    // What happened to the player, and a few things the game does not count on its end screen. HitsTaken and Dodged
    // count hits, the rest is health or currency. See Tracker.PlayerHit for how each one is measured.
    internal sealed class RunStats
    {
        public double Taken, Healed, Regen, Overheal, Armor, DodgedDmg, BigHit, BigTaken, Gold, Nitra, Overkill;
        public long HitsTaken, Dodged, Lootbugs, Golden, Exploded, Baited;   // Baited: exploders that went off without hurting the player
        public string BigHitBy = "", BigTakenBy = "";
        public float BigHitAt, BigTakenAt, LowHp = 1f, LowHpAt;
        public readonly Dictionary<string, double> TakenBy = new();
        public readonly List<BossFight> Bosses = new();
        public double Mitigated => Armor + DodgedDmg;
    }

    // One stage boss: the depth it came in, when it spawned and when it died (-1 if it never did).
    internal sealed class BossFight
    {
        public int Depth;
        public float Start, End = -1f;
        public float Length(float runEnd) => (End >= 0 ? End : runEnd) - Start;
    }

    internal static class Names
    {
        public static readonly string[] Damage = { "Kinetic", "Cryo", "Fire", "Acid", "Plasma", "Electrical" };
        public static readonly Color[] DamageColor =
        {
            C(0xFFE683), C(0x96EAF6), C(0xFB9600), C(0x7DE900), C(0xD366FD), C(0x09AFF4)
        };
        // Sampled from the game's damage report text: each type fades from this top color to the line color above.
        public static readonly Color[] DamageTop =
        {
            C(0xFFF4B1), C(0x92F7E9), C(0xFECE00), C(0xBEF700), C(0xE091FE), C(0x03E2FC)
        };

        private static Color C(int rgb) => new Color(((rgb >> 16) & 255) / 255f, ((rgb >> 8) & 255) / 255f, (rgb & 255) / 255f);
        // The game's own status names. Freeze (index 6) is not applied in stacks: it counts enemies that actually froze.
        // StatusEnd stops before it, for the code that matches stacks to the game's counts. Shown includes it, for display.
        public static readonly string[] Status = { "None", "Slow", "Stun", "Burn", "Shock", "Corrode", "Freeze" };
        public const int StatusEnd = 6, Shown = 7;
        // Each status uses the gradient of the damage type it belongs to (-1 = unknown, flat gray).
        public static readonly int[] StatusType = { -1, 1, 0, 2, 5, 3, 1 };
        public static readonly Color[] StatusColor =
        {
            Color.gray, DamageColor[1], DamageColor[0], DamageColor[2], DamageColor[5], DamageColor[3], C(0xD4F6FF)
        };
        // The order statuses are listed and drawn in. Freeze comes right after Slow, since Slow is what builds up to it.
        public static readonly int[] Order = { 3, 5, 4, 1, 6, 2 };
        public static readonly string[] Hazard =
        {
            "", "", "", "", "Red Vine", "Toxic Fumes", "Hot Rock", "Mutator", "Falling Icicle", ""
        };

        // Names the mod builds from the game's class names, turned into what the game itself shows where the two differ.
        // Escort Duty's drilldozer is Bobby in the code and B0b-33 in the game's own text. Run files saved before 0.5.13
        // go through this too, so old runs show the game's name.
        public static string Game(string name)
        {
            if (string.IsNullOrEmpty(name)) return name;
            if (name.StartsWith("Bobby", StringComparison.Ordinal)) return "B0b-33" + name.Substring(5);
            return name;
        }

        // The game's names for its mission types, from its own text. A type added later shows its code name, split into words.
        public static string Mission(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return raw;
            string tail = "";
            int p = raw.IndexOf(" (endless)", StringComparison.Ordinal);
            if (p > 0) { tail = " (Endless)"; raw = raw.Substring(0, p); }
            switch (raw)
            {
                case "Elimination": return "Elimination" + tail;
                case "Escort": return "Escort Duty" + tail;
                case "EggHunt": return "Egg Hunt" + tail;
                case "Pursuit": return "Brood Harvest" + tail;
            }
            var sb = new System.Text.StringBuilder();
            for (int i = 0; i < raw.Length; i++)
            {
                if (i > 0 && char.IsUpper(raw[i]) && char.IsLower(raw[i - 1])) sb.Append(' ');
                sb.Append(raw[i]);
            }
            return sb.Append(tail).ToString();
        }

        // How a run ended, from the game's own end condition: WIN, DIE, MISSED_DROPPOD, ABORT.
        public static string Result(int code)
        {
            switch (code)
            {
                case 0: return "Mission Complete";
                case 1: return "Mission Failed";
                case 2: return "Missed the Drop Pod";
                case 3: return "Abandoned";
                default: return null;
            }
        }

        public static int Result(ECoreRunEndCondition c)
        {
            switch (c)
            {
                case ECoreRunEndCondition.WIN: return 0;
                case ECoreRunEndCondition.DIE: return 1;
                case ECoreRunEndCondition.MISSED_DROPPOD: return 2;
                case ECoreRunEndCondition.ABORT: return 3;
                default: Unknown("run end condition", (int)c, "not shown"); return -1;
            }
        }

        // The game keeps the hazard level as an index from 0; its menus show Hazard 1 to 6.
        public static string HazardLevel(int index) => index >= 0 ? "Hazard " + (index + 1) : null;

        // Enemy families as the game's kill counts name them.
        public static string Family(EKillScoreFamily f)
        {
            switch (f)
            {
                case EKillScoreFamily.MINI_ELITE: return "Mini Elites";
                case EKillScoreFamily.ELITE: return "Elites";
                case EKillScoreFamily.BOSS_DREAD: return "Dreadnoughts";
                case EKillScoreFamily.BOSS_TWIN: return "Dreadnought Twins";
                case EKillScoreFamily.GRUNT: return "Grunts";
                case EKillScoreFamily.ACID_SPITTER: return "Acid Spitters";
                case EKillScoreFamily.SLASHER: return "Slashers";
                case EKillScoreFamily.MACTERA_PATROL: return "Macteras";
                case EKillScoreFamily.LOOTBUG: return "Lootbugs";
                case EKillScoreFamily.LOOTBUG_GOLDEN: return "Golden Lootbugs";
                case EKillScoreFamily.HUUL_HOARDER: return "Huuli Hoarders";
                case EKillScoreFamily.STABBERVINE: return "Stabber Vines";
                case EKillScoreFamily.SPITBALL_INFECTOR: return "Spitball Infectors";
                case EKillScoreFamily.QRONAR_YOUNGLING: return "Q'ronar Younglings";
                case EKillScoreFamily.EXPLODER: return "Exploders";
                case EKillScoreFamily.PRAETORIAN: return "Praetorians";
                case EKillScoreFamily.PRAETORIAN_BIG: return "Big Praetorians";
                case EKillScoreFamily.EXPLODER_FAST: return "Mini Exploders";
                case EKillScoreFamily.GLYPHID_SPAWN: return "Glyphid Spawn";
                case EKillScoreFamily.EXPLODER_CRYO: return "Cryo Exploders";
                case EKillScoreFamily.BROODLING: return "Broodlings";
                default: return null;
            }
        }

        public static int Dmg(EDamageType t)
        {
            switch (t)
            {
                case EDamageType.KINETIC: return 0;
                case EDamageType.CRYO: return 1;
                case EDamageType.FIRE: return 2;
                case EDamageType.ACID: return 3;
                case EDamageType.PLASMA: return 4;
                case EDamageType.ELECTRICAL: return 5;
                default: Unknown("damage type", (int)t, "counted as Kinetic"); return 0;
            }
        }

        public static int Src(EDamageSource s)
        {
            switch (s)
            {
                case EDamageSource.PROJECTILE: return 0;
                case EDamageSource.STATUSEFFECT: return 1;
                case EDamageSource.EXPLOSION: return 2;
                case EDamageSource.GROUNDZONE: return 3;
                case EDamageSource.HB_REDVINE: return 4;
                case EDamageSource.TOXIC_FUMES: return 5;
                case EDamageSource.MC_HOTROCK: return 6;
                case EDamageSource.MUTATOR: return 7;
                case EDamageSource.GS_FALLINGICICLE: return 8;
                case EDamageSource.WIND: return 9;
                default: Unknown("damage source", (int)s, "counted as environment"); return 9;
            }
        }

        // Finds the damage type a saved color belongs to, or -1.
        public static int TypeFromColor(Color c)
        {
            for (int i = 0; i < DamageColor.Length; i++)
            {
                var d = DamageColor[i];
                if (Mathf.Abs(d.r - c.r) < 0.02f && Mathf.Abs(d.g - c.g) < 0.02f && Mathf.Abs(d.b - c.b) < 0.02f) return i;
            }
            return -1;
        }

        public static int Stat(EStatusEffect s)
        {
            switch (s)
            {
                case EStatusEffect.NONE: return 0;
                case EStatusEffect.SLOW: return 1;
                case EStatusEffect.STUN: return 2;
                case EStatusEffect.BURN: return 3;
                case EStatusEffect.ELECTROCUTE: return 4;
                case EStatusEffect.CORRODE: return 5;
                case EStatusEffect.FROZEN: return 6;
                default: Unknown("status", (int)s, "not counted"); return 0;
            }
        }

        // A value of a game enum the tables here do not know, from a game update. Logged once per value, so a new
        // damage type, source or status shows up in the log instead of being folded in silently.
        private static readonly HashSet<string> UnknownSeen = new();

        private static void Unknown(string what, int value, string handling)
        {
            if (UnknownSeen.Add(what + value)) Plugin.L.LogWarning("Unknown " + what + " " + value + " from the game, " + handling + ". The mod needs updating for it.");
        }
    }

    internal static class Fmt
    {
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        // Commas below a million, then M, B, T, then scientific notation.
        public static string Num(double v)
        {
            if (double.IsNaN(v) || double.IsInfinity(v)) return "0";
            double a = Math.Abs(v);
            if (a < 1e6) return v.ToString("N0", Inv);
            if (a < 1e9) return (v / 1e6).ToString("0.00", Inv) + "M";
            if (a < 1e12) return (v / 1e9).ToString("0.00", Inv) + "B";
            if (a < 1e15) return (v / 1e12).ToString("0.00", Inv) + "T";
            return v.ToString("0.00e+0", Inv);
        }

        // Every digit, with commas: 1,234,567,890. Tooltips use it, so hovering a short number shows the whole value.
        public static string Full(double v) => double.IsNaN(v) || double.IsInfinity(v) ? "0" : Math.Round(v).ToString("N0", Inv);

        // Short form for axes and tight spots: 950, 1.2K, 24K, 3.4M, 18M.
        public static string Short(double v)
        {
            double a = Math.Abs(v);
            if (a >= 1e9) return (v / 1e9).ToString(a >= 1e10 ? "0" : "0.0", Inv) + "B";
            if (a >= 1e6) return (v / 1e6).ToString(a >= 1e7 ? "0" : "0.0", Inv) + "M";
            if (a >= 1e3) return (v / 1e3).ToString(a >= 1e4 ? "0" : "0.0", Inv) + "K";
            return Math.Round(v).ToString("0", Inv);
        }

        // One decimal under 10%, whole numbers above.
        public static string Share(double fraction) => fraction * 100 < 10 ? (fraction * 100).ToString("0.0", Inv) + "%" : (fraction * 100).ToString("0", Inv) + "%";

        public static string Pct(double v) => v.ToString("0", Inv) + "%";

        public static string Time(float s)
        {
            int m = (int)(s / 60f);
            return m + ":" + ((int)s % 60).ToString("00", Inv);
        }
    }
}
