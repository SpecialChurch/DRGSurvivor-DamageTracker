// Authors: Turtle-12 & SlyVitality
// Cheap timing for the hot paths so the log shows where time goes, and error counting so a failing
// draw path logs a few lines instead of thousands. Timing only runs while DebugLog or DebugOverlay is on, and only
// DebugLog writes to the log. DebugOverlay shows the same timing in the top right corner, see DebugOverlay below.
//
//   SLOW <section>   a single call took over 6 ms
//   FRAME            a whole frame took over 50 ms, with how much of it was this mod, how many of our hooks ran in it,
//                    and whether either garbage collector ran (a game collection is a common cause of a hitch)
//   Perf:            every 30 seconds of a run, calls / average / max per section, then a hitch summary
//
// The SLOW and FRAME limits start over in every game state, so the end screen always gets its own lines.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text;
using Il2CppInterop.Runtime;
using UnityEngine;
using EGameState = GameController.EGameState;

namespace DamageTracker
{
    internal enum Sec { Tick, Damage, Status, Roll, Melee, Hit, Rebuild, HudDraw, ReviewDraw, IconPump, ReviewOpen, HudText, Count }

    internal static class Perf
    {
        public static bool On;    // timing on: DebugLog or DebugOverlay
        public static bool Log;   // DebugLog: SLOW and FRAME lines in the log
        public static int FrameHooks;   // hook calls since the last frame, counted always (one add per call)

        private static readonly long[] Calls = new long[(int)Sec.Count], Sum = new long[(int)Sec.Count], Max = new long[(int)Sec.Count];
        public static readonly long[] Win = new long[(int)Sec.Count];   // per section since the overlay last read it
        public static readonly double Ms = 1000.0 / Stopwatch.Frequency;
        private static long frameSum, frameTop, heapBefore;
        private static Sec frameSec;
        private static int slow, spikes, hooksBefore, g0Before, g1Before, g2Before;
        private static int hitches, hitchesGc, hitchesMod, maxHooks;
        private static EGameState capState;
        private static string note = "";
        private static float noteAt;
        private static bool heapBroken;

        public static long T() => On ? Stopwatch.GetTimestamp() : 0;

        public static void Add(Sec s, long start)
        {
            if (start == 0) return;
            long d = Stopwatch.GetTimestamp() - start;
            int i = (int)s;
            if (s >= Sec.Damage && s <= Sec.Hit) FrameHooks++;
            Calls[i]++;
            Sum[i] += d;
            Win[i] += d;
            if (d > Max[i]) Max[i] = d;
            frameSum += d;
            if (d > frameTop) { frameTop = d; frameSec = s; }
            if (Log && d * Ms > 6.0 && slow < 40)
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
            Win[i] += d;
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

        // Bytes in use on the game's own heap. A drop from one frame to the next means the game's collector ran.
        public static long GameHeap()
        {
            if (heapBroken) return 0;
            try { return IL2CPP.il2cpp_gc_get_used_size(); }
            catch (Exception) { heapBroken = true; return 0; }
        }

        // Called once per frame from Update, with the length of the previous frame.
        public static void Frame(float dt)
        {
            int hooks = FrameHooks - hooksBefore;
            hooksBefore = FrameHooks;
            if (!On) { frameSum = frameTop = 0; return; }

            var state = Tracker.State;
            if (state != capState) { capState = state; slow = 0; spikes = 0; }

            long heap = GameHeap();
            int g0 = GC.CollectionCount(0), g1 = GC.CollectionCount(1), g2 = GC.CollectionCount(2);
            bool gameGc = heapBefore > 0 && heap > 0 && heap < heapBefore - 1024 * 1024;
            int ours = (g0 - g0Before) + (g1 - g1Before) + (g2 - g2Before);
            bool inRun = state == EGameState.CORE_INTRO || state == EGameState.CORE || state == EGameState.ENDSCREEN;
            if (hooks > maxHooks && state == EGameState.CORE) maxHooks = hooks;

            DebugOverlay.Frame(dt, frameSum * Ms, hooks, state == EGameState.CORE && dt > 0.05f);
            if (dt > 0.05f && inRun)
            {
                if (state == EGameState.CORE)
                {
                    hitches++;
                    if (gameGc) hitchesGc++;
                    if (frameSum * Ms > dt * 1000f * 0.25f) hitchesMod++;
                }
                if (Log && spikes < 60)
                {
                    spikes++;
                    var sb = new StringBuilder("FRAME ");
                    sb.Append((dt * 1000f).ToString("0")).Append(" ms, mod ").Append((frameSum * Ms).ToString("0.0")).Append(" ms");
                    if (frameTop > 0) sb.Append(" (biggest ").Append(frameSec).Append(' ').Append((frameTop * Ms).ToString("0.0")).Append(" ms)");
                    sb.Append(", hooks ").Append(hooks);
                    if (gameGc) sb.Append(", game GC freed ").Append(((heapBefore - heap) / (1024.0 * 1024.0)).ToString("0")).Append(" MB");
                    if (ours > 0) sb.Append(", mod GC x").Append(ours).Append(g2 > g2Before ? " (full)" : "");
                    sb.Append(", state ").Append(state).Append(", t=").Append(Tracker.Clock.ToString("0.0")).Append(Recent());
                    Plugin.L.LogInfo(sb.ToString());
                }
            }
            heapBefore = heap;
            g0Before = g0; g1Before = g1; g2Before = g2;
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
            if (hitches > 0 || maxHooks > 0)
            {
                sb.Append(" | hitches=").Append(hitches).Append(" withGameGC=").Append(hitchesGc).Append(" modOverQuarter=").Append(hitchesMod)
                  .Append(" maxHooksInAFrame=").Append(maxHooks);
                if (!heapBroken) sb.Append(" gameHeapMB=").Append((GameHeap() / (1024.0 * 1024.0)).ToString("0"));
            }
            hitches = hitchesGc = hitchesMod = maxHooks = 0;
            return sb.ToString();
        }
    }

    // Frame timing in the top right corner while DebugOverlay is on. The numbers are averaged over half a second and the
    // text is rebuilt only then, so the overlay itself costs a few labels a frame.
    //
    //   FPS              frames per second, with the average frame time
    //   Slowest Frame    the longest frame in the last half second
    //   Mod Time         time spent in this mod per frame, and its share of the frame
    //   Meter, Review, Tracking   where the mod time went: drawing the meter, drawing the Run Review, and the hooks
    //   Hooks per Frame  how many of our hooks ran per frame on average
    //   Hitches          frames over 50 ms during this run, and the longest one
    //   Game Heap, Mod Heap   memory in use on the game's heap and in the mod's .NET heap
    internal static class DebugOverlay
    {
        private static int frames, hookSum, hitches;
        private static double dtSum, dtMax, modSum, worstHitch;
        private static float nextText;
        private static object run;
        private static string text = "";

        public static void Frame(float dt, double modMs, int hooks, bool hitch)
        {
            if (!Settings.DebugOverlay.Value) return;
            if (!ReferenceEquals(run, Tracker.Run)) { run = Tracker.Run; hitches = 0; worstHitch = 0; }
            if (hitch) { hitches++; if (dt * 1000.0 > worstHitch) worstHitch = dt * 1000.0; }
            frames++;
            dtSum += dt;
            if (dt > dtMax) dtMax = dt;
            modSum += modMs;
            hookSum += hooks;
            if (Time.unscaledTime < nextText || frames == 0) return;
            nextText = Time.unscaledTime + 0.5f;

            double frameMs = dtSum * 1000.0 / frames, mod = modSum / frames;
            double meter = Per(Sec.HudDraw) + Per(Sec.Rebuild), review = Per(Sec.ReviewDraw) + Per(Sec.ReviewOpen);
            double track = Per(Sec.Tick) + Per(Sec.Damage) + Per(Sec.Status) + Per(Sec.Roll) + Per(Sec.Melee) + Per(Sec.Hit);
            var sb = new StringBuilder(320);
            sb.Append("FPS: ").Append((frames / Math.Max(1e-6, dtSum)).ToString("0")).Append(" (").Append(frameMs.ToString("0.0")).Append(" ms)\n");
            sb.Append("Slowest Frame: ").Append((dtMax * 1000.0).ToString("0.0")).Append(" ms\n");
            sb.Append("Mod Time: ").Append(mod.ToString("0.00")).Append(" ms (").Append((frameMs > 0 ? mod * 100.0 / frameMs : 0).ToString("0.0")).Append("%)\n");
            sb.Append("Meter: ").Append(meter.ToString("0.00")).Append(" ms\n");
            if (review > 0.005) sb.Append("Review: ").Append(review.ToString("0.00")).Append(" ms\n");
            sb.Append("Tracking: ").Append(track.ToString("0.00")).Append(" ms\n");
            sb.Append("Hooks per Frame: ").Append((hookSum / (double)frames).ToString("0")).Append('\n');
            sb.Append("Hitches: ").Append(hitches);
            if (hitches > 0) sb.Append(" (longest ").Append(worstHitch.ToString("0")).Append(" ms)");
            sb.Append('\n');
            long heap = Perf.GameHeap();
            if (heap > 0) sb.Append("Game Heap: ").Append((heap / (1024.0 * 1024.0)).ToString("0")).Append(" MB\n");
            sb.Append("Mod Heap: ").Append((GC.GetTotalMemory(false) / (1024.0 * 1024.0)).ToString("0.0")).Append(" MB\n");
            sb.Append("State: ").Append(Tracker.State);
            text = sb.ToString();

            frames = hookSum = 0;
            dtSum = dtMax = modSum = 0;
            Array.Clear(Perf.Win, 0, Perf.Win.Length);
        }

        private static double Per(Sec s) => frames > 0 ? Perf.Win[(int)s] * Perf.Ms / frames : 0;

        // From OnGUI, after the meter and the Run Review, so it sits on top of both.
        public static void Draw()
        {
            if (!Settings.DebugOverlay.Value || Event.current.type != EventType.Repaint || text.Length == 0) return;
            int size = Mathf.Clamp(Mathf.RoundToInt(Screen.height / 1080f * 14f), 10, 28);
            float lh = size + 4, w = size * 17f;
            int lines = 1;
            for (int i = 0; i < text.Length; i++) if (text[i] == '\n') lines++;
            var box = new Rect(Screen.width - w - 12, 12, w, lines * lh + 10);
            Gfx.Fill(box, new Color(0f, 0f, 0f, 0.55f));
            Txt.Wrapped(new Rect(box.x + 8, box.y + 5, w - 16, box.height - 10), text, size, Txt.Main);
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
