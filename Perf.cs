// Author: Turtle-12
// Cheap timing for the hot paths so the log shows where time goes, and error counting so a failing
// draw path logs a few lines instead of thousands. Timing only runs while DebugLog is on.
//
//   SLOW <section>   a single call took over 6 ms
//   FRAME            a whole frame took over 50 ms, with how much of it was this mod
//   Perf:            every 30 seconds of a run, calls / average / max per section

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text;
using UnityEngine;
using EGameState = GameController.EGameState;

namespace DamageTracker
{
    internal enum Sec { Tick, Damage, Status, Roll, Weapon, Melee, ZoneTick, Rebuild, HudDraw, ReviewDraw, IconPump, ReviewOpen, HudText, Count }

    internal static class Perf
    {
        public static bool On;

        private static readonly long[] Calls = new long[(int)Sec.Count], Sum = new long[(int)Sec.Count], Max = new long[(int)Sec.Count];
        private static readonly double Ms = 1000.0 / Stopwatch.Frequency;
        private static long frameSum, frameTop;
        private static Sec frameSec;
        private static int slow, spikes;
        private static string note = "";
        private static float noteAt;

        public static long T() => On ? Stopwatch.GetTimestamp() : 0;

        public static void Add(Sec s, long start)
        {
            if (start == 0) return;
            long d = Stopwatch.GetTimestamp() - start;
            int i = (int)s;
            Calls[i]++;
            Sum[i] += d;
            if (d > Max[i]) Max[i] = d;
            frameSum += d;
            if (d > frameTop) { frameTop = d; frameSec = s; }
            if (d * Ms > 6.0 && slow < 40)
            {
                slow++;
                Plugin.L.LogInfo("SLOW " + s + " " + (d * Ms).ToString("0.0") + " ms, state " + Tracker.State + ", t=" + Tracker.Clock.ToString("0.0") + Recent());
            }
        }

        // For a part of something already timed (the text inside the HUD draw). Counted in the report but not
        // added to the frame total again.
        public static void Sub(Sec s, long start)
        {
            if (start == 0) return;
            long d = Stopwatch.GetTimestamp() - start;
            int i = (int)s;
            Calls[i]++;
            Sum[i] += d;
            if (d > Max[i]) Max[i] = d;
        }

        // What the mod did last, so a slow frame can be matched to a run start, an icon search and so on.
        public static void Note(string what)
        {
            if (!On) return;
            note = what;
            noteAt = Time.unscaledTime;
        }

        private static string Recent() => Time.unscaledTime - noteAt < 2f ? ", just after: " + note : "";

        // Called once per frame with the length of the previous frame.
        public static void Frame(float dt)
        {
            if (On && dt > 0.05f && spikes < 60 && (Tracker.State == EGameState.CORE_INTRO || Tracker.State == EGameState.CORE || Tracker.State == EGameState.ENDSCREEN))
            {
                spikes++;
                Plugin.L.LogInfo("FRAME " + (dt * 1000f).ToString("0") + " ms, mod " + (frameSum * Ms).ToString("0.0") + " ms" +
                    (frameTop > 0 ? " (biggest " + frameSec + " " + (frameTop * Ms).ToString("0.0") + " ms)" : "") +
                    ", state " + Tracker.State + ", t=" + Tracker.Clock.ToString("0.0") + Recent());
            }
            frameSum = 0;
            frameTop = 0;
        }

        public static string Report()
        {
            var sb = new StringBuilder("Perf (calls, average us, max ms):");
            for (int i = 0; i < (int)Sec.Count; i++)
            {
                if (Calls[i] == 0) continue;
                sb.Append(' ').Append((Sec)i).Append(" n=").Append(Calls[i]).Append(" avg=").Append((Sum[i] * Ms * 1000.0 / Calls[i]).ToString("0.0"))
                  .Append(" max=").Append((Max[i] * Ms).ToString("0.0"));
                Calls[i] = 0;
                Sum[i] = 0;
                Max[i] = 0;
            }
            return sb.ToString();
        }
    }

    internal static class Guard
    {
        private static readonly Dictionary<string, int> Counts = new();

        public static void Fail(string area, Exception e)
        {
            Counts.TryGetValue(area, out int n);
            Counts[area] = ++n;
            if (n <= 3) Plugin.L.LogError(area + " error " + n + ": " + e.GetType().Name + ": " + e.Message + Environment.NewLine + Top(e));
            else if (n == 10 || n == 100 || n == 1000 || n == 10000) Plugin.L.LogError(area + " has now failed " + n + " times");
        }

        private static string Top(Exception e)
        {
            var lines = (e.StackTrace ?? "").Split('\n');
            return string.Join("\n", lines, 0, Math.Min(6, lines.Length));
        }

        public static string Report()
        {
            if (Counts.Count == 0) return "";
            var sb = new StringBuilder("Errors caught this session:");
            foreach (var kv in Counts) sb.Append(' ').Append(kv.Key).Append('=').Append(kv.Value);
            return sb.ToString();
        }
    }
}
