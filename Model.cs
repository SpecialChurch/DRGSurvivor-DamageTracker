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
        public double[] Status = new double[7]; // per status split of this source's applications (cold counted per application)
        public double TypedTotal;               // weapon total already added to Dmg, see Tracker.Refresh
        public double[] Dmg = new double[6];    // damage split by damage type, for the colored bars
        public double Frozen;                   // enemies this source froze
        public double Stacks, StackRate;        // the game's exact totals for this weapon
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
        public long Rolls, Crits, Supers;
        public double ChanceSum;  // sum of the crit chance the game rolled with, for the average
        public double[] StatusGlobal = new double[7];
        public double[] Spread = new double[7];   // statuses that jumped to nearby enemies, credited to nobody
        public double Frozen;                     // enemies frozen
        public List<SourceRec> Sources = new();
        public List<Sample> Samples = new();
        public List<Ev> Events = new();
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
        // Slow is the game's name for the cold status. Frozen (index 6) is not a status row: it is the count of
        // enemies that actually froze, kept as its own number. Status rows and bars use indices 1 to 5.
        public static readonly string[] Status = { "None", "Cold", "Stun", "Burn", "Electrocute", "Corrode", "Frozen" };
        public const int StatusEnd = 6;
        // Each status uses the gradient of the damage type it belongs to (-1 = unknown, flat gray).
        public static readonly int[] StatusType = { -1, 1, 0, 2, 5, 3, 1 };
        public static readonly Color[] StatusColor =
        {
            Color.gray, DamageColor[1], DamageColor[0], DamageColor[2], DamageColor[5], DamageColor[3], DamageColor[1]
        };
        public static readonly string[] Hazard =
        {
            "", "", "", "", "Red Vine", "Toxic Fumes", "Hot Rock", "Mutator", "Falling Icicle", ""
        };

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
