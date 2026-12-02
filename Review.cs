// Authors: Turtle-12 & SlyVitality
// Post run review, three pages. Only shown in the menu or on the end screen, so it costs nothing during a run. While it
// is open the game's own UI input is paused so clicks cannot reach the buttons behind it.
//
//   Briefing:   headline, findings worked out from the run, sources, one graph with milestones, and a card per depth.
//   Lanes:      one lane per source on a shared clock, with lanes for objectives, loadout, level ups and threat.
//   Dive Stats: damage taken, healing, armor and dodges, biggest hits, lootbugs, exploders, interest, health over time.
//
//   Hover anything for details           Click a source: keep it highlighted     Wheel over a graph: zoom
//   Click a depth tag or card: zoom to it Tab or 1 / 2 / 3: change page           Left/Right: change run
//   Up/Down: change graph                 Home: reset zoom                        Review key or Escape: close
//
// Everything is laid out on a 1600 x 900 grid and scaled to the screen, text included, so it stays sharp at any size.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using UnityEngine;
using EGameState = GameController.EGameState;

namespace DamageTracker
{
    internal static class Review
    {
        // ---- run data worked out once when a run is shown ------------------------------------------------

        private sealed class StageInfo
        {
            public int Depth, Threat;   // Threat: the highest it got in this depth
            public float T0, T1, ReachT; // ReachT: when it first got there
            public double Dmg, Dps;
            public double[] Src;
            public readonly double[] Type = new double[6];
            public readonly List<Ev> Loot = new();
            public string Name, Time, DpsText, Share;
        }

        private sealed class Finding
        {
            public Ico Icon;
            public Color Tint;
            public string Lead, Rest, Title, Note;
            public readonly List<string[]> Rows = new();
            public int Focus = -1;
            public bool Span;
            public float A, B;
        }

        private sealed class Data
        {
            public Run Run;
            public int N, K, Window;
            public float Interval, Peak, Dur;
            public int PeakK, MaxThreat, ThreatTop, Deepest;
            public int[] Order, Sib;
            public Color[] Col;
            public float[] T, DpsAll;
            public float[][] Dps, TypeDps;
            public double[][] Mix;
            public double Tracked, Total;            // Total: damage of the sources the filter shows
            public readonly bool[] Present = new bool[6];   // kinds of source this run has, filtered or not
            public string[] TotalText, SubText;
            public readonly List<StageInfo> Stages = new();
            public readonly List<Ev> Evs = new();
            public readonly List<Finding> Finds = new();
        }

        private struct Cluster { public float X, X0; public List<Ev> Evs; public Ev Top; public Ev Named; public int NamedCount; }

        // ---- state ------------------------------------------------------------------------------------------

        private static List<Run> runs = new();
        private static int idx, page, metric, laneMetric, laneScale, srcTop, laneTop, pinned = -1;
        private static int focusNow = -1, focusNext = -1;
        private static bool spanNow, spanNext;
        private static float spanA, spanB, spanNextA, spanNextB;
        private static bool open, blocking, drawn, clicked, click;
        private static Vector2 clickPos, mouse, cp;
        private static float wheel, wh, v0, v1, u, ox, oy;
        private static EGameState prev;
        private static string keyName = "";
        private static KeyCode key = KeyCode.F8;
        private static Run shown;
        private static Data D;
        private static TipData tip;
        private static Rect tipAnchor;
        private static bool hideShown = true;
        private static Vector2[] bufA = new Vector2[1024], bufB = new Vector2[1024];
        private static readonly List<Cluster> clusters = new();
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        // Which kinds of source the Briefing and Lanes pages show, by Kind. Kept for the session, across runs and pages.
        private static readonly bool[] KindOn = { true, true, true, true, true, true };

        private static readonly Color PageBg = C(0x071012), PanelBg = C(0x0C1517), RowBg = C(0x0F1A1D), RowHot = C(0x16252A), GreyLine = C(0x2F4247), Threat = C(0xFF6B38);

        private static Color C(int rgb) => new Color(((rgb >> 16) & 255) / 255f, ((rgb >> 8) & 255) / 255f, (rgb & 255) / 255f);
        private static Color A(Color c, float a) { c.a = a; return c; }
        private static Rect R(float x, float y, float w, float h) => new Rect(ox + x * u, oy + y * u, w * u, h * u);
        private static int Fs(float size) => Mathf.Max(7, Mathf.RoundToInt(size * u));
        private static void T(Rect r, string s, float size, Color c, TextAnchor a = TextAnchor.MiddleLeft, int face = Txt.Body) => Txt.Draw(r, s, face, Fs(size), c, a);
        private static int Focus => focusNow >= 0 ? focusNow : pinned;
        private static void ShowTip(TipData t, Rect anchor) { tip = t; tipAnchor = anchor; }
        private static bool Hot(Rect r) => r.Contains(mouse);
        private static bool Clicked(Rect r) => click && r.Contains(cp);

        // ---- input ----------------------------------------------------------------------------------------------

        public static void OnGUI()
        {
            var e = Event.current;
            bool menu = Tracker.State == EGameState.MENU || Tracker.State == EGameState.ENDSCREEN;
            if (Tracker.State != prev)
            {
                prev = Tracker.State;
                if (prev == EGameState.ENDSCREEN && Settings.AutoOpenReview.Value) Open();
            }
            for (int i = 0; i < Pressed.Count; i++) Handle(Pressed[i], menu, "game input");
            Pressed.Clear();
            if (e.type == EventType.KeyDown && e.keyCode != KeyCode.None && Handle(e.keyCode, menu, "GUI event")) e.Use();
            if (open && drawn && e.type == EventType.MouseDown && e.button == 0) { clicked = true; clickPos = e.mousePosition; e.Use(); }
            else if (open && drawn && e.type == EventType.ScrollWheel) { wheel += e.delta.y; e.Use(); }
            if (!menu) open = false;
            if (open && e.type == EventType.Repaint)
            {
                long t = Perf.T(), w0 = Stopwatch.GetTimestamp();
                Draw();
                drawn = true;
                Perf.Add(Sec.ReviewDraw, t);
                Watch((Stopwatch.GetTimestamp() - w0) * Perf.Ms);
            }
            if (!open) drawn = false;
            Block(open && drawn); // the game's input is only taken once the review has drawn a frame without an error
        }

        // Called when drawing failed: close the review and give the game its input back.
        public static void Abort()
        {
            open = false;
            drawn = false;
            Block(false);
        }

        private static void Block(bool on)
        {
            if (on == blocking) return;
            blocking = on;
            UiBlock.Set(UiBlock.Review, on);
        }

        private static void Open()
        {
            long t = Perf.T(), w0 = Stopwatch.GetTimestamp();
            runs = History.LoadAll();
            idx = 0;
            open = true;
            shown = null;
            firstFrame = true;
            slowFrames = 0;
            Perf.Add(Sec.ReviewOpen, t);
            if (Settings.DebugLog.Value) Plugin.L.LogInfo("Run review opened in " + ((Stopwatch.GetTimestamp() - w0) * Perf.Ms).ToString("0.0") + " ms, " + runs.Count + " runs loaded");
        }

        // Every review frame is timed, debug log or not. A slow one is logged with where its time went, and one that takes
        // seconds closes the review, so a drawing bug can never again hold the game up on the end screen like 0.5.1 did.
        private static readonly string[] PartNames = { "data", "header", "headline", "findings", "sources", "graph", "depths", "lanes", "tooltip" };
        private static readonly string[] PageNames = { "Briefing", "Lanes", "Stats" };
        private static readonly double[] Part = new double[9];
        private static long lapAt;
        private static int slowFrames;
        private static bool firstFrame;

        private static void Lap(int i)
        {
            long now = Stopwatch.GetTimestamp();
            Part[i] += (now - lapAt) * Perf.Ms;
            lapAt = now;
        }

        private static string Parts()
        {
            var sb = new System.Text.StringBuilder(" (");
            bool any = false;
            for (int i = 0; i < Part.Length; i++)
            {
                if (Part[i] < 0.05) continue;
                if (any) sb.Append(", ");
                sb.Append(PartNames[i]).Append(' ').Append(Part[i].ToString("0.0"));
                any = true;
            }
            return sb.Append(')').ToString();
        }

        private static void Watch(double ms)
        {
            if (firstFrame)
            {
                firstFrame = false;
                if (Settings.DebugLog.Value) Plugin.L.LogInfo("First review frame took " + ms.ToString("0.0") + " ms" + Parts());
            }
            else if (ms > 250 && slowFrames < 20)
            {
                slowFrames++;
                Plugin.L.LogWarning("Review frame took " + ms.ToString("0") + " ms" + Parts() + ", page " + PageNames[page]);
            }
            if (ms > 3000)
            {
                open = false;
                Plugin.L.LogWarning("Closed the run review after a " + ms.ToString("0") + " ms frame so the game keeps running. Please send this log.");
            }
        }

        // ---- keys ---------------------------------------------------------------------------------------------------
        // Keys arrive two ways: Unity's GUI events (OnGUI KeyDown), and the game's own input, read every frame in
        // PollKeys. In 0.5.14 testing F8 did nothing in the main menu while the GUI events were the only way, so the review
        // now reads the keyboard itself too. A key that comes both ways within 0.15 s is handled once. The debug log says
        // which way the first presses of each key came.
        private static readonly KeyCode[] Watched =
        {
            KeyCode.Escape, KeyCode.LeftArrow, KeyCode.RightArrow, KeyCode.UpArrow, KeyCode.DownArrow, KeyCode.Tab,
            KeyCode.Alpha1, KeyCode.Alpha2, KeyCode.Alpha3, KeyCode.Home, KeyCode.P
        };
        private static readonly List<KeyCode> Pressed = new();
        private static readonly Dictionary<KeyCode, float> LastKeyAt = new();
        private static readonly HashSet<string> KeyLogged = new();
        private static int keyPath = -1;   // -1 not found yet, 1 Input System, 2 legacy Input
        private static bool inputSystemBroken, legacyBroken;

        // From Update. Queues the review's keys pressed this frame; OnGUI handles them. The Input System's keyboard can
        // take a moment to show up after launch, so it is asked again each frame until it does.
        public static void PollKeys()
        {
            if (keyName != Settings.ReviewKey.Value)
            {
                keyName = Settings.ReviewKey.Value;
                if (!Enum.TryParse(keyName, out key)) key = KeyCode.F8;
            }
            if (!inputSystemBroken)
            {
                try { if (PollInputSystem()) return; }
                catch (Exception e) { inputSystemBroken = true; Plugin.L.LogInfo("Run Review keys cannot come from the Input System: " + e.GetType().Name + ": " + e.Message); }
            }
            if (keyPath == 1 || legacyBroken) return;
            try { PollLegacy(); }
            catch (Exception e) { legacyBroken = true; if (Settings.DebugLog.Value) Plugin.L.LogInfo("Run Review keys cannot come from the legacy Input: " + e.GetType().Name); }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool PollInputSystem()
        {
            var kb = UnityEngine.InputSystem.Keyboard.current;
            if (kb == null) return false;
            if (keyPath != 1) { keyPath = 1; Tracker.LogOnce("keys-is", "Run Review keys read from the Input System"); }
            Down(kb, key);
            if (open) foreach (var k in Watched) Down(kb, k);
            return true;
        }

        private static void Down(UnityEngine.InputSystem.Keyboard kb, KeyCode k)
        {
            var ik = ToInputKey(k);
            if (ik != UnityEngine.InputSystem.Key.None && kb[ik].wasPressedThisFrame) Pressed.Add(k);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void PollLegacy()
        {
            if (keyPath != 2) { keyPath = 2; Tracker.LogOnce("keys-legacy", "Run Review keys read from the legacy Input"); }
            if (Input.GetKeyDown(key)) Pressed.Add(key);
            if (open) foreach (var k in Watched) if (Input.GetKeyDown(k)) Pressed.Add(k);
        }

        private static UnityEngine.InputSystem.Key ToInputKey(KeyCode k)
        {
            switch (k)
            {
                case KeyCode.F6: return UnityEngine.InputSystem.Key.F6;
                case KeyCode.F7: return UnityEngine.InputSystem.Key.F7;
                case KeyCode.F8: return UnityEngine.InputSystem.Key.F8;
                case KeyCode.F9: return UnityEngine.InputSystem.Key.F9;
                case KeyCode.F10: return UnityEngine.InputSystem.Key.F10;
                case KeyCode.F11: return UnityEngine.InputSystem.Key.F11;
                case KeyCode.F12: return UnityEngine.InputSystem.Key.F12;
                case KeyCode.Home: return UnityEngine.InputSystem.Key.Home;
                case KeyCode.End: return UnityEngine.InputSystem.Key.End;
                case KeyCode.Insert: return UnityEngine.InputSystem.Key.Insert;
                case KeyCode.Delete: return UnityEngine.InputSystem.Key.Delete;
                case KeyCode.Escape: return UnityEngine.InputSystem.Key.Escape;
                case KeyCode.LeftArrow: return UnityEngine.InputSystem.Key.LeftArrow;
                case KeyCode.RightArrow: return UnityEngine.InputSystem.Key.RightArrow;
                case KeyCode.UpArrow: return UnityEngine.InputSystem.Key.UpArrow;
                case KeyCode.DownArrow: return UnityEngine.InputSystem.Key.DownArrow;
                case KeyCode.Tab: return UnityEngine.InputSystem.Key.Tab;
                case KeyCode.Alpha1: return UnityEngine.InputSystem.Key.Digit1;
                case KeyCode.Alpha2: return UnityEngine.InputSystem.Key.Digit2;
                case KeyCode.Alpha3: return UnityEngine.InputSystem.Key.Digit3;
                case KeyCode.P: return UnityEngine.InputSystem.Key.P;
                default: return UnityEngine.InputSystem.Key.None;
            }
        }

        // One key press from either way in. True when the review used it.
        private static bool Handle(KeyCode k, bool menu, string how)
        {
            if (k != key && !open) return false;
            float now = Time.unscaledTime;
            if (LastKeyAt.TryGetValue(k, out var at) && now - at < 0.15f) return true;
            LastKeyAt[k] = now;
            if (Settings.DebugLog.Value && KeyLogged.Count < 40 && KeyLogged.Add(k + how))
                Plugin.L.LogInfo("Run Review key " + k + " from the " + how + " in " + Tracker.State + (open ? ", review open" : ""));
            return Keys(k, menu);
        }

        private static bool Keys(KeyCode code, bool menu)
        {
            if (code == key && menu)
            {
                if (open) open = false; else Open();
                return true;
            }
            if (!open) return false;
            switch (code)
            {
                case KeyCode.Escape: open = false; return true;
                case KeyCode.LeftArrow: idx = Newer(idx); shown = null; return true;
                case KeyCode.RightArrow: idx = Older(idx, runs.Count); shown = null; return true;
                case KeyCode.UpArrow: if (page == 0) metric = (metric + 2) % 3; else laneMetric = 1 - laneMetric; return true;
                case KeyCode.DownArrow: if (page == 0) metric = (metric + 1) % 3; else laneMetric = 1 - laneMetric; return true;
                case KeyCode.Tab: page = (page + 1) % 3; return true;
                case KeyCode.Alpha1: page = 0; return true;
                case KeyCode.Alpha2: page = 1; return true;
                case KeyCode.Alpha3: page = 2; return true;
                case KeyCode.Home: v0 = v1 = 0; return true;
                case KeyCode.P: if (D != null && page < 2) SetFilter(!(PlayerOnly() && !AllOn())); return true;
            }
            return false;
        }

        private static bool Used(SourceRec s) => !Settings.HideEmptySources.Value || s.Total > 0 || s.Applied > 0;

        // ---- source filter ----------------------------------------------------------------------------------------
        // Player Only hides the environment (exploders, biome hazards, pods, B0b-33) and hits with no known source, which
        // leaves what your weapons, their damage over time, your melee and your artifacts did.

        private static readonly Kind[] FilterKinds = { Kind.Weapon, Kind.Dot, Kind.Direct, Kind.Artifact, Kind.Hazard, Kind.Untracked };
        private static readonly string[] FilterNames = { "Weapons", "Over Time", "Melee", "Artifacts", "Environment", "Other" };

        private static bool Shows(SourceRec s) { int k = (int)s.Kind; return k < 0 || k >= KindOn.Length || KindOn[k]; }
        private static bool IsPlayer(Kind k) => k != Kind.Hazard && k != Kind.Untracked;

        private static bool AllOn()
        {
            foreach (var k in FilterKinds) if (!KindOn[(int)k] && (D == null || D.Present[(int)k])) return false;
            return true;
        }

        private static bool PlayerOnly()
        {
            foreach (var k in FilterKinds) if (KindOn[(int)k] != IsPlayer(k) && (D == null || D.Present[(int)k])) return false;
            return D == null || D.Present[(int)Kind.Hazard] || D.Present[(int)Kind.Untracked];
        }

        private static bool Filtered => !AllOn();

        private static string FilterLabel => AllOn() ? "All Sources" : PlayerOnly() ? "Player Only" : "Custom";

        private static void SetFilter(bool player)
        {
            foreach (var k in FilterKinds) KindOn[(int)k] = !player || IsPlayer(k);
            Refilter();
        }

        // Turns one kind on or off. The last kind left showing stays on, so the pages never go empty.
        private static void ToggleKind(Kind k)
        {
            int i = (int)k;
            if (KindOn[i])
            {
                int left = 0;
                foreach (var q in FilterKinds) if (KindOn[(int)q] && D.Present[(int)q]) left++;
                if (left <= 1 && D.Present[i]) return;
            }
            KindOn[i] = !KindOn[i];
            Refilter();
        }

        // Works the run out again for the new filter, keeping the zoom and the pinned source when it still shows.
        private static void Refilter()
        {
            if (D == null) return;
            int keep = pinned;
            D = Build(D.Run);
            pinned = Array.IndexOf(D.Order, keep) >= 0 ? keep : -1;
            srcTop = laneTop = 0;
        }

        private static TipData FilterTip(int which)
        {
            var t = new TipData { Title = which == 0 ? "All Sources" : "Player Only", Icon = Icons.Get(which == 0 ? Ico.Dps : Ico.Weapon) };
            if (which == 0) { t.Sub = "Shows every source of damage."; t.Note = "Click to show everything again."; }
            else
            {
                t.Sub = "Shows only the damage you dealt: weapons, damage over time, melee and artifacts.";
                t.Note = "Hides Environment (exploders, biome hazards, pods and B0b-33) and hits with no known source. Click again, or press P, to switch back.";
            }
            return t;
        }

        private static TipData KindTip(int j)
        {
            var k = FilterKinds[j];
            var run = D.Run;
            double dmg = 0;
            int n = 0;
            foreach (var s in run.Sources) if (s.Kind == k && Used(s)) { dmg += s.Total; n++; }
            var t = new TipData { Title = FilterNames[j], Sub = KindOn[(int)k] ? "Shown. Click to hide these sources." : "Hidden. Click to show these sources." };
            t.Row(Fmt.Full(dmg), "Total Damage", Icons.Get(Ico.Dps), Txt.Value);
            t.Row(n.ToString(Inv), "Sources", null, Txt.Dim);
            if (k == Kind.Hazard) t.Note = "Exploders, biome hazards, Supply Pods, Exchange Pods, the Drop Pod and B0b-33.";
            else if (k == Kind.Untracked) t.Note = "Hits the game gave no source for.";
            else if (k == Kind.Dot) t.Note = "Burn, Corrode and other damage over time, credited to the weapon that applied it where known.";
            return t;
        }

        // The filter switches in a panel's amber header bar: All Sources and Player Only, ending at the right edge given.
        private static void FilterTabs(float right, float y)
        {
            bool all = AllOn(), player = !all && PlayerOnly();
            var rp = R(right - 88, y, 88, 24);
            var ra = R(right - 88 - 4 - 88, y, 88, 24);
            if (HeaderTab(ra, "All Sources", all)) SetFilter(false);
            if (Hot(ra)) ShowTip(FilterTip(0), ra);
            if (HeaderTab(rp, "Player Only", player)) SetFilter(!player);
            if (Hot(rp)) ShowTip(FilterTip(1), rp);
        }

        // One switch per kind of source the run has, in a row from x, y in layout units. Returns the row's height.
        private static float KindChips(float x, float y, float maxW)
        {
            float cx = x;
            for (int j = 0; j < FilterKinds.Length; j++)
            {
                var k = FilterKinds[j];
                if (!D.Present[(int)k]) continue;
                bool on = KindOn[(int)k];
                float w = Txt.Width(FilterNames[j], Txt.Head, Fs(11)) / u + 22f;
                if (cx + w > x + maxW) break;
                var r = R(cx, y, w, 22);
                bool hot = Hot(r);
                Gfx.Fill(r, on ? (hot ? RowHot : C(0x12201F)) : (hot ? C(0x111C1F) : new Color(0f, 0f, 0f, 0f)));
                Gfx.Rim(r, on ? A(Gfx.Amber, hot ? 0.9f : 0.55f) : new Color(1f, 1f, 1f, hot ? 0.3f : 0.12f), 1f);
                Gfx.Fill(new Rect(r.x + 7 * u, r.y + 8 * u, 6 * u, 6 * u), on ? Gfx.Amber : new Color(1f, 1f, 1f, 0.15f));
                T(new Rect(r.x + 17 * u, r.y, r.width - 19 * u, r.height), FilterNames[j], 11, on ? Txt.Main : Txt.Faint, TextAnchor.MiddleLeft, Txt.Head);
                if (hot) ShowTip(KindTip(j), r);
                if (Clicked(r)) ToggleKind(k);
                cx += w + 5f;
            }
            return 22f;
        }

        // ---- working out the run ------------------------------------------------------------------------------

        private static double Cum(Sample s, int i) => i < s.Cum.Length ? s.Cum[i] : 0;

        private static Data Build(Run run)
        {
            var d = new Data { Run = run, N = run.Sources.Count, K = run.Samples.Count, Dur = Mathf.Max(1f, run.Duration), MaxThreat = Mathf.Max(15, run.MaxThreat) };
            var smp = run.Samples;
            d.ThreatTop = Mathf.Max(1, run.MaxThreat);
            foreach (var x in smp) { d.ThreatTop = Mathf.Max(d.ThreatTop, x.Threat); d.Deepest = Mathf.Max(d.Deepest, x.Depth + 1); }
            d.T = new float[d.K];
            for (int k = 0; k < d.K; k++) d.T[k] = smp[k].T;
            if (d.K > 0) d.Dur = Mathf.Max(d.Dur, d.T[d.K - 1]);
            d.Interval = d.K > 1 ? Mathf.Max(0.5f, smp[1].T - smp[0].T) : 2f;
            d.Window = Mathf.Max(1, Mathf.RoundToInt(10f / d.Interval));

            var list = new List<int>();
            for (int i = 0; i < d.N; i++)
            {
                var src = run.Sources[i];
                if (!Used(src)) continue;
                int kd = (int)src.Kind;
                if (kd >= 0 && kd < 6) d.Present[kd] = true;
                if (Shows(src)) { list.Add(i); d.Total += src.Total; }
            }
            list.Sort((a, b) => run.Sources[b].Total.CompareTo(run.Sources[a].Total));
            d.Order = list.ToArray();

            // Sources share a color when they share a damage type, so the second and third of a type get dashed lines.
            d.Sib = new int[d.N];
            d.Col = new Color[d.N];
            d.Mix = new double[d.N][];
            var seen = new int[7];
            for (int i = 0; i < d.N; i++)
            {
                var s = run.Sources[i];
                d.Col[i] = Hud.ChipColor(s);
                var m = new double[6];
                double sum = 0;
                for (int t = 0; t < 6; t++) sum += s.Dmg[t];
                if (sum > 0) for (int t = 0; t < 6; t++) m[t] = s.Dmg[t] / sum;
                else if (s.Type >= 0 && s.Type < 6) m[s.Type] = 1;
                d.Mix[i] = m;
            }
            foreach (int i in d.Order) { var s = run.Sources[i]; int ty = s.Type >= 0 && s.Type < 6 ? s.Type : 6; d.Sib[i] = seen[ty]++; }

            d.Dps = new float[d.N][];
            d.DpsAll = new float[d.K];
            d.TypeDps = new float[6][];
            for (int t = 0; t < 6; t++) d.TypeDps[t] = new float[d.K];
            bool[] used = new bool[d.N];
            foreach (int i in d.Order) used[i] = true;
            for (int i = 0; i < d.N; i++)
            {
                var a = new float[d.K];
                for (int k = 0; k < d.K; k++)
                {
                    int j = Mathf.Max(0, k - d.Window);
                    float dt = smp[k].T - smp[j].T;
                    a[k] = dt > 0.1f ? (float)Math.Max(0, (Cum(smp[k], i) - Cum(smp[j], i)) / dt) : 0f;
                    if (!used[i]) continue;
                    d.DpsAll[k] += a[k];
                    for (int t = 0; t < 6; t++) d.TypeDps[t][k] += (float)(a[k] * d.Mix[i][t]);
                }
                d.Dps[i] = a;
            }
            for (int k = 0; k < d.K; k++) if (d.DpsAll[k] > d.Peak) { d.Peak = d.DpsAll[k]; d.PeakK = k; }
            if (d.K > 0) foreach (int i in d.Order) d.Tracked += Cum(smp[d.K - 1], i);

            d.TotalText = new string[d.N];
            d.SubText = new string[d.N];
            for (int i = 0; i < d.N; i++)
            {
                var s = run.Sources[i];
                d.TotalText[i] = Fmt.Short(s.Total);
                d.SubText[i] = (s.Type >= 0 ? Names.Damage[s.Type] : Hud.KindName(s.Kind)) + "  ·  Share: " + Fmt.Share(d.Total > 0 ? s.Total / d.Total : 0) +
                    (s.Hits > 0 ? "  ·  Crit: " + Fmt.Pct(s.Crits * 100.0 / s.Hits) : "") + (s.Applied > 0 ? "  ·  Status: " + Fmt.Short(s.Applied) : "");
            }

            foreach (var ev in run.Events) if (ev.Kind != "upgrade") d.Evs.Add(ev);

            // depths, from where the depth changes in the samples
            int start = 0;
            for (int k = 1; k <= d.K; k++)
            {
                if (k < d.K && smp[k].Depth == smp[start].Depth) continue;
                var a = start > 0 ? smp[start - 1] : null;
                var b = smp[k - 1];
                var sg = new StageInfo { Depth = smp[start].Depth, T0 = a != null ? a.T : 0f, T1 = b.T, Src = new double[d.N] };
                for (int q = start; q < k; q++) if (smp[q].Threat > sg.Threat) { sg.Threat = smp[q].Threat; sg.ReachT = smp[q].T; }
                if (sg.Threat == 0) sg.ReachT = sg.T0;
                foreach (int i in d.Order)
                {
                    double v = Cum(b, i) - (a != null ? Cum(a, i) : 0);
                    sg.Src[i] = v;
                    sg.Dmg += v;
                    for (int t = 0; t < 6; t++) sg.Type[t] += v * d.Mix[i][t];
                }
                sg.Dps = sg.Dmg / Mathf.Max(1f, sg.T1 - sg.T0);
                foreach (var ev in d.Evs)
                    if (ev.T >= sg.T0 && ev.T < sg.T1 + 0.05f && (ev.Kind == "weapon" || ev.Kind == "artifact" || ev.Kind == "overclock")) sg.Loot.Add(ev);
                d.Stages.Add(sg);
                start = k;
            }
            double stageSum = 0;
            foreach (var sg in d.Stages) stageSum += sg.Dmg;
            foreach (var sg in d.Stages)
            {
                sg.Name = "Depth " + (sg.Depth + 1);
                sg.Time = Fmt.Time(sg.T0) + " to " + Fmt.Time(sg.T1);
                sg.DpsText = Fmt.Short(sg.Dps);
                sg.Share = Fmt.Share(stageSum > 0 ? sg.Dmg / stageSum : 0);
            }
            Findings(d, stageSum);
            return d;
        }

        private static string StatusLabel(int k) => Hud.StatusLabel(k);

        private static string StatusWord(int type)
        {
            switch (type)
            {
                case 2: return "Burn";
                case 3: return "Corrode";
                case 5: return "Shock";
                default: return null;
            }
        }

        // The run's main facts in plain sentences, each tied to something on the graph.
        private static void Findings(Data d, double stageSum)
        {
            var run = d.Run;
            var smp = run.Samples;
            if (d.Stages.Count >= 2 && stageSum > 0)
            {
                int bi = 0;
                for (int j = 1; j < d.Stages.Count; j++) if (d.Stages[j].Dmg > d.Stages[bi].Dmg) bi = j;
                var sg = d.Stages[bi];
                var f = new Finding { Icon = Ico.Depth, Tint = Gfx.Amber, Lead = sg.Name + " dealt " + Fmt.Share(sg.Dmg / stageSum) + " of all damage,", Rest = "at " + Fmt.Short(sg.Dps) + " DPS.",
                    Title = sg.Name + " carried the run", Span = true, A = sg.T0, B = sg.T1 };
                f.Rows.Add(new[] { Fmt.Full(sg.Dmg), sg.Name + " Damage" });
                f.Rows.Add(new[] { Fmt.Full(stageSum - sg.Dmg), "Other Depths Combined" });
                f.Rows.Add(new[] { Fmt.Full(sg.Dps), sg.Name + " DPS" });
                if (bi > 0 && d.Stages[bi - 1].Dps > 0) f.Rows.Add(new[] { (sg.Dps / d.Stages[bi - 1].Dps).ToString("0.0", Inv) + "x", "Compared to " + d.Stages[bi - 1].Name });
                f.Note = "Highlighted on the graph.";
                d.Finds.Add(f);
            }

            var typeTot = new double[6];
            double all = 0;
            foreach (int i in d.Order) { var s = run.Sources[i]; for (int t = 0; t < 6; t++) typeTot[t] += s.Total * d.Mix[i][t]; all += s.Total; }
            int tt = 0;
            for (int t = 1; t < 6; t++) if (typeTot[t] > typeTot[tt]) tt = t;
            if (all > 0 && typeTot[tt] / all >= 0.25)
            {
                double dot = 0;
                int topSrc = -1;
                foreach (int i in d.Order)
                {
                    var s = run.Sources[i];
                    if (s.Kind == Kind.Dot && s.Type == tt) dot += s.Total;
                    if (topSrc < 0 && d.Mix[i][tt] > 0.5) topSrc = i;
                }
                double ratio = typeTot[tt] > 0 ? dot / typeTot[tt] : 0;
                string word = StatusWord(tt);
                var f = new Finding { Icon = (Ico)tt, Tint = Names.DamageColor[tt], Title = Names.Damage[tt] + " Build", Focus = topSrc,
                    Lead = Names.Damage[tt] + " did " + Fmt.Share(typeTot[tt] / all) + " of all damage" + (ratio >= 0.5 && word != null ? "," : "."),
                    Rest = ratio >= 0.5 && word != null ? "over half of it as " + word + " ticks." : "" };
                int shown = 0;
                foreach (int i in d.Order)
                {
                    var s = run.Sources[i];
                    if (d.Mix[i][tt] < 0.5 || shown >= 3) continue;
                    f.Rows.Add(new[] { Fmt.Full(s.Total), s.Name });
                    shown++;
                }
                if (word != null && dot > 0) f.Note = word + " ticks did " + Fmt.Share(ratio) + " of all " + Names.Damage[tt] + " damage.";
                d.Finds.Add(f);
            }

            if (d.Peak > 0 && d.K > 0)
            {
                int k = d.PeakK;
                var f = new Finding { Icon = Ico.Dps, Tint = Txt.Value, Lead = "DPS peaked at " + Fmt.Short(d.Peak) + " around " + Fmt.Time(d.T[k]) + ",", Rest = "with Threat at " + smp[k].Threat + ".",
                    Title = "Peak DPS", Span = true, A = Mathf.Max(0, d.T[k] - d.Window * d.Interval), B = d.T[k] };
                f.Rows.Add(new[] { Fmt.Full(d.Peak), "DPS Over 10 Seconds" });
                f.Rows.Add(new[] { smp[k].Threat.ToString(), "Threat at the Time" });
                f.Note = "Measured over 10 seconds, so very short spikes read a bit lower.";
                d.Finds.Add(f);
            }

            // Threat per depth, from the samples: the depth where it got highest, and how long that took from the start of
            // that depth. Whether it started over at each depth is read from the data, since that differs by mission type.
            StageInfo top = null;
            foreach (var sg in d.Stages)
                if (sg.Threat > 0 && (top == null || sg.Threat > top.Threat || (sg.Threat == top.Threat && sg.ReachT - sg.T0 < top.ReachT - top.T0))) top = sg;
            if (top != null)
            {
                var f = new Finding { Icon = Ico.Threat, Tint = Threat, Title = "Threat by Depth", Span = true, A = top.T0, B = Mathf.Max(top.ReachT, top.T0 + 1f),
                    Lead = "Threat reached " + top.Threat + " in " + top.Name + ",", Rest = Fmt.Time(top.ReachT - top.T0) + " after the Drop Pod landed." };
                foreach (var sg in d.Stages) f.Rows.Add(new[] { ThreatReach(sg), sg.Name + " Max Threat" });
                f.Note = ThreatNote(d);
                d.Finds.Add(f);
            }

            int sk = 0;
            for (int k = 1; k < Names.StatusEnd; k++) if (run.StatusGlobal[k] > (sk > 0 ? run.StatusGlobal[sk] : 0)) sk = k;
            if (sk > 0 && run.StatusGlobal[sk] > 0)
            {
                int best = -1;
                double credited = 0;
                foreach (int i in d.Order) { var s = run.Sources[i]; credited += s.Status[sk]; if (best < 0 || s.Status[sk] > run.Sources[best].Status[sk]) best = i; }
                double share = best >= 0 ? run.Sources[best].Status[sk] / run.StatusGlobal[sk] : 0;
                if (best >= 0 && share >= 0.15)
                {
                    var f = new Finding { Icon = sk == 2 ? Ico.Stun : sk == 6 ? Ico.Frozen : (Ico)Math.Max(0, Names.StatusType[sk]), Tint = Names.StatusColor[sk], Focus = best, Title = "Who Applied " + Names.Status[sk],
                        Lead = run.Sources[best].Name + " applied " + Fmt.Share(share) + " of all " + Names.Status[sk] + ".", Rest = "" };
                    var appliers = new List<int>(d.Order);
                    appliers.Sort((a, b) => run.Sources[b].Status[sk].CompareTo(run.Sources[a].Status[sk]));
                    for (int j = 0; j < Mathf.Min(3, appliers.Count); j++) if (run.Sources[appliers[j]].Status[sk] > 0) f.Rows.Add(new[] { Fmt.Full(run.Sources[appliers[j]].Status[sk]), run.Sources[appliers[j]].Name });
                    if (credited < run.StatusGlobal[sk] * 0.98) f.Note = "The rest of the " + Fmt.Short(run.StatusGlobal[sk]) + " spread to nearby enemies or has no known source.";
                    d.Finds.Add(f);
                }
            }

            if (d.Finds.Count < 5 && run.Rolls > 0)
            {
                var f = new Finding { Icon = Ico.Crit, Tint = Color.white, Title = "Critical Hit Luck", Lead = "Critical Hits landed on " + Fmt.Share(run.Crits / (double)run.Rolls) + " of weapon hits,",
                    Rest = "against an average Critical Chance of " + Fmt.Share(run.ChanceSum / run.Rolls) + "." };
                f.Rows.Add(new[] { Fmt.Full(run.Rolls), "Weapon Hits Rolled" });
                d.Finds.Add(f);
            }
        }

        // How threat behaved between depths in this run, read from the samples rather than assumed from the mission type.
        private static string ThreatNote(Data d)
        {
            var run = d.Run;
            if (run.Mission == null) return "Runs saved before 0.5.3 only kept the highest Threat of the whole run, so later Depths repeat it.";
            int resets = 0, carried = 0;
            for (int j = 1; j < d.Stages.Count; j++)
            {
                var prev = d.Stages[j - 1];
                int first = FirstThreat(d, d.Stages[j]);
                if (prev.Threat <= 0) continue;
                if (first < prev.Threat) resets++; else carried++;
            }
            string mode = string.IsNullOrEmpty(run.Mission) ? "" : Names.Mission(run.Mission) + ": ";
            if (resets > 0 && carried == 0) return mode + "Threat reset at every new Depth.";
            if (carried > 0 && resets == 0) return mode + "Threat carried over from Depth to Depth.";
            if (resets > 0) return mode + "Threat reset at " + resets + " of " + (resets + carried) + " new Depths.";
            return mode + "Threat only rose in one Depth.";
        }

        private static int FirstThreat(Data d, StageInfo sg)
        {
            foreach (var s in d.Run.Samples) if (s.T > sg.T0 && s.Depth == sg.Depth) return s.Threat;
            return 0;
        }

        // ---- events ----------------------------------------------------------------------------------------------

        private static Ico KindIcon(string k)
        {
            switch (k)
            {
                case "stage": return Ico.Depth;
                case "boss": return Ico.Boss;
                case "objective": return Ico.Objective;
                case "secondary": return Ico.Secondary;
                case "pod": return Ico.Pod;
                case "weapon": return Ico.Weapon;
                case "artifact": return Ico.Artifact;
                case "damagetype": return Ico.Swap;
                case "overclock": return Ico.Overclock;
                case "threat": return Ico.Threat;
                default: return Ico.Level;
            }
        }

        private static Color KindColor(string k)
        {
            switch (k)
            {
                case "stage": return Gfx.Amber;
                case "boss": return C(0xFF5A4E);
                case "objective": return C(0x5BE38A);
                case "secondary": return C(0x3ED1B8);
                case "pod": return C(0xDCE4E7);
                case "weapon": return C(0xFFD936);
                case "artifact": return C(0xC58BFF);
                case "damagetype": return C(0x7FD4FF);
                case "overclock": return C(0xFF8A3D);
                case "threat": return Threat;
                default: return C(0x8FA3AA);
            }
        }

        private static int Prio(string k)
        {
            switch (k)
            {
                case "stage": return 4;
                case "boss": case "objective": case "secondary": case "pod": return 3;
                case "weapon": case "artifact": case "damagetype": return 2;
                case "overclock": case "threat": return 1;
                default: return 0;
            }
        }

        private static string KindName(string k)
        {
            switch (k)
            {
                case "stage": return "New Depth";
                case "boss": return "Boss";
                case "objective": return "Objective Complete";
                case "secondary": return "Secondary Objective";
                case "pod": return "Pods";
                case "weapon": return "New Weapon";
                case "artifact": return "Artifact";
                case "damagetype": return "Damage Type Change";
                case "overclock": return "Overclock";
                case "threat": return "Threat Up";
                default: return "Level Up";
            }
        }

        // Event text as the timeline shows it. Run files keep the text from when they were saved, so both the old wording
        // ("New weapon: X", "X level 3", "Boss spawned") and the current one ("New Weapon: X", "X Level: 3") are read.
        private static string After(string t, params string[] marks)
        {
            foreach (var m in marks) { int k = t.IndexOf(m, StringComparison.Ordinal); if (k >= 0) return t.Substring(k + m.Length); }
            return null;
        }

        private static string Before(string t, params string[] marks)
        {
            foreach (var m in marks) { int k = t.LastIndexOf(m, StringComparison.Ordinal); if (k > 0) return t.Substring(0, k); }
            return null;
        }

        private static string EvLabel(Ev ev)
        {
            string t = ev.Text ?? "";
            switch (ev.Kind)
            {
                case "weapon": return After(t, "New Weapon: ", "New weapon: ") ?? t;
                case "artifact": return After(t, "Artifact: ") ?? t;
                case "stage": return t.StartsWith("Stage ") ? "Depth " + t.Substring(6) : t;
                case "objective": return "Main Objective Completed";
                case "secondary": return "Secondary Objective Completed";
                case "level": return Before(t, " Level: ", " level ") ?? t;
                case "overclock": return (Before(t, " Overclock: ", " overclock: ") ?? t) + " Overclock";
                case "damagetype":
                {
                    string w = Before(t, ": ");
                    string a = After(t, ": Changed from ", ": "), b = a != null ? After(a, " to ") : null;
                    if (w != null && a != null && b != null) return w + ": Changed from " + a.Substring(0, a.Length - b.Length - 4) + " to " + b;
                    return t;
                }
                case "boss": return t == "Boss spawned" ? "Boss Spawned" : t == "Boss killed" ? "Boss Killed" : t;
                case "pod":
                    if (t == "Entered the drop pod") return "Ended the Depth by entering the Drop Pod";
                    return t.EndsWith(" landed") ? t.Substring(0, t.Length - 7) + " Landed" : t;
            }
            return t;
        }

        // The kind of an event as its row in a tooltip names it. A level up names the level it reached.
        private static string EvKind(Ev ev)
        {
            if (ev.Kind == "level") { string n = After(ev.Text ?? "", " Level: ", " level "); return n != null ? "Level Up: " + n : KindName(ev.Kind); }
            if (ev.Kind == "overclock") return EvDetail(ev);
            return KindName(ev.Kind);
        }

        // An event as a tooltip row, "Label: value". Events with nothing to name (objectives, pods, bosses) are the label
        // alone.
        private static void EvRow(Ev ev, out string label, out string value)
        {
            string t = ev.Text ?? "";
            value = null;
            switch (ev.Kind)
            {
                case "weapon":
                case "artifact":
                case "stage":
                    label = KindName(ev.Kind); value = EvLabel(ev); return;
                case "level":
                    value = After(t, " Level: ", " level ");
                    label = value != null ? EvLabel(ev) + " Level" : EvLabel(ev);
                    return;
                case "overclock":
                    string w = Before(t, " Overclock: ", " overclock: ");
                    label = w != null ? w + " Overclock" : "Overclock"; value = EvDetail(ev); return;
                case "damagetype":
                {
                    string who = Before(t, ": ");
                    string a = After(t, ": Changed from ", ": "), b = a != null ? After(a, " to ") : null;
                    if (who != null && a != null && b != null) { label = who + " Damage Type"; value = a.Substring(0, a.Length - b.Length - 4) + " to " + b; return; }
                    label = t; return;
                }
                case "threat":
                    label = "Threat"; value = After(t, "Threat ") ?? t; return;
                default:
                    label = EvLabel(ev); return;
            }
        }

        // A Depth's highest Threat, and how far into the Depth it got there.
        private static string ThreatReach(StageInfo sg) => sg.Threat > 0 ? sg.Threat + ", " + Fmt.Time(sg.ReachT - sg.T0) + " into the Depth" : "0";

        // The overclock's name. Runs from 0.5.13 on save the name the game shows. Older runs saved the asset's name
        // ("B OverclockStatMod DroneCount"), which is made readable here ("Stat Mod: Drone Count").
        private static string EvDetail(Ev ev)
        {
            string t = ev.Text ?? "";
            if (ev.Kind != "overclock") return t;
            string raw = After(t, " Overclock: ", " overclock: ") ?? t;
            string code = raw.Length > 2 && raw[1] == ' ' ? raw.Substring(2) : raw;   // past the rarity letter
            var parts = code.Split(' ');
            string head = parts[0];
            if (!head.StartsWith("Overclock") && !head.StartsWith("OC")) return raw;
            foreach (var p in new[] { "Overclock", "OCPlayer", "OC" }) if (head.StartsWith(p)) { head = head.Substring(p.Length); break; }
            var sb = new System.Text.StringBuilder(Camel(head));
            for (int i = 1; i < parts.Length; i++) sb.Append(i == 1 ? ": " : " ").Append(Camel(parts[i]));
            return sb.ToString().Trim();
        }

        private static string Camel(string s)
        {
            var sb = new System.Text.StringBuilder();
            for (int i = 0; i < s.Length; i++)
            {
                if (i > 0 && char.IsUpper(s[i]) && char.IsLower(s[i - 1])) sb.Append(' ');
                sb.Append(s[i]);
            }
            return sb.ToString();
        }

        private static bool Named(Ev ev) => ev.Kind == "weapon" || ev.Kind == "artifact";

        // Events close together on screen share one icon. The most important event decides which icon it shows.
        private static void MakeClusters(IList<Ev> evs, Func<Ev, bool> keep, float x0, float pw, float gap)
        {
            clusters.Clear();
            float view = Mathf.Max(0.01f, v1 - v0);
            foreach (var ev in evs)
            {
                if (!keep(ev) || ev.T < v0 || ev.T > v1) continue;
                float x = x0 + pw * (ev.T - v0) / view;
                if (clusters.Count == 0 || x - clusters[clusters.Count - 1].X0 > gap) clusters.Add(new Cluster { X0 = x, Evs = new List<Ev>() });
                clusters[clusters.Count - 1].Evs.Add(ev);
            }
            for (int i = 0; i < clusters.Count; i++)
            {
                var c = clusters[i];
                Ev top = c.Evs[0], named = null;
                float sx = 0;
                int nn = 0;
                foreach (var ev in c.Evs)
                {
                    if (Prio(ev.Kind) > Prio(top.Kind)) top = ev;
                    if (Named(ev)) { if (named == null) named = ev; nn++; }
                    sx += x0 + pw * (ev.T - v0) / view;
                }
                c.Top = top; c.Named = named; c.NamedCount = nn; c.X = sx / c.Evs.Count;
                clusters[i] = c;
            }
        }

        private static TipData ClusterTip(Cluster c)
        {
            var t = new TipData { Title = Fmt.Time(c.Evs[0].T) + (c.Evs.Count > 1 ? "  ·  Events: " + c.Evs.Count : ""), Icon = Icons.Get(KindIcon(c.Top.Kind)), IconTint = KindColor(c.Top.Kind), Accent = KindColor(c.Top.Kind) };
            t.Sub = "Depth " + (DepthAt(c.Evs[0].T) + 1);
            int shown = 0;
            foreach (var ev in c.Evs)
            {
                if (shown++ >= 9) break;
                EvRow(ev, out string label, out string value);
                t.Row(value, label, Icons.Get(KindIcon(ev.Kind)), KindColor(ev.Kind));
            }
            if (c.Evs.Count > 9) t.Note = "There are " + (c.Evs.Count - 9) + " more here. Zoom in to separate them.";
            return t;
        }

        private static int DepthAt(float t)
        {
            var smp = D.Run.Samples;
            for (int k = 0; k < smp.Count; k++) if (smp[k].T >= t) return smp[k].Depth;
            return smp.Count > 0 ? smp[smp.Count - 1].Depth : 0;
        }

        private static int NearestK(float t)
        {
            int best = 0;
            float bd = float.MaxValue;
            for (int k = 0; k < D.K; k++) { float dd = Mathf.Abs(D.T[k] - t); if (dd < bd) { bd = dd; best = k; } }
            return best;
        }

        // ---- shared pieces ------------------------------------------------------------------------------------

        private static bool Button(Rect r, string label, bool active, float size = 14f)
        {
            bool hover = Hot(r);
            float n = 6f * u;
            if (active) Gfx.AmberBar(r, n);
            else
            {
                Gfx.NotchFill(r, n, hover ? C(0x2A2110) : C(0x0E171A));
                Gfx.NotchRim(r, n, A(Gfx.Amber, hover ? 0.95f : 0.5f));
            }
            T(r, label, size, active ? Gfx.Ink : Gfx.Amber, TextAnchor.MiddleCenter, Txt.Head);
            return Clicked(r);
        }

        // A small button on an amber header bar.
        private static bool HeaderTab(Rect r, string label, bool active)
        {
            bool hover = Hot(r);
            Gfx.Fill(r, active ? Gfx.Ink : A(Gfx.Ink, hover ? 0.22f : 0.08f));
            Gfx.Rim(r, A(Gfx.Ink, active ? 1f : 0.35f), 1f);
            T(r, label, 12, active ? Gfx.Amber : Gfx.Ink, TextAnchor.MiddleCenter, Txt.Head);
            return Clicked(r);
        }

        // Notched panel with the amber header bar. Returns the area under the header.
        private static Rect Panel(Rect r, string title, string note)
        {
            float n = 14f * u;
            Gfx.NotchFill(new Rect(r.x + 3 * u, r.y + 3 * u, r.width, r.height), n, new Color(0f, 0f, 0f, 0.35f));
            Gfx.NotchFill(r, n, PanelBg);
            Gfx.NotchRim(r, n, A(Gfx.Amber, 0.45f));
            if (title == null) return r;
            float hh = 30f * u;
            Gfx.AmberBar(new Rect(r.x + 1, r.y + 1, r.width - 2, hh), n - 1);
            T(new Rect(r.x + 20 * u, r.y + 1, r.width * 0.6f, hh), title, 16, Gfx.Ink, TextAnchor.MiddleLeft, Txt.Head);
            if (note != null) T(new Rect(r.x + r.width * 0.3f, r.y + 1, r.width * 0.7f - 12 * u, hh), note, 11, A(Gfx.Ink, 0.85f), TextAnchor.MiddleRight);
            return new Rect(r.x + 1, r.y + hh + 1, r.width - 2, r.height - hh - 2);
        }

        private static void IconBox(Rect r, Icon icon, Color tint, bool hot, Color hotRim)
        {
            Gfx.Fill(r, hot ? C(0x22343A) : PanelBg);
            Gfx.Rim(r, hot ? hotRim : new Color(1f, 1f, 1f, 0.12f), 1f);
            float s = r.height * 0.72f;
            Icons.Draw(new Rect(r.x + (r.width - s) / 2, r.y + (r.height - s) / 2, s, s), icon, tint, false);
        }

        private static void Chip(Rect r, SourceRec s, Color col)
        {
            Gfx.Fill(r, col);
            if (!Settings.ShowReviewIcons.Value) return;
            float p = r.height * 0.16f;
            Icons.Draw(new Rect(r.x + p, r.y + p, r.width - 2 * p, r.height - 2 * p), Hud.ChipIcon(s), Gfx.Ink, false);
        }

        private static void LineKey(Rect r, Color c, int sib, float w)
        {
            if (sib == 0) { Gfx.Fill(new Rect(r.x, r.center.y - w / 2, r.width, w), c); return; }
            float on = sib == 1 ? 7f * u : sib == 2 ? 2f * u : 10f * u, off = sib == 1 ? 4f * u : 3f * u;
            if (on + off < 0.5f) return;
            for (float x = r.x; x < r.xMax; x += on + off) Gfx.Fill(new Rect(x, r.center.y - w / 2, Mathf.Min(on, r.xMax - x), w), c);
        }

        private static void Dash(int sib, out float on, out float off)
        {
            on = sib == 0 ? 0 : sib == 1 ? 7f * u : sib == 2 ? 2.5f * u : 10f * u;
            off = sib == 0 ? 0 : sib == 1 ? 4f * u : 3f * u;
        }

        private static TipData SourceTip(int i)
        {
            var run = D.Run;
            var s = run.Sources[i];
            var t = new TipData { Title = s.Name, Icon = Hud.IconFor(s), IconTint = D.Col[i], Accent = D.Col[i] };
            t.Sub = (s.Type >= 0 ? Names.Damage[s.Type] + " damage  ·  " : "") + Hud.KindName(s.Kind);
            t.Row(Fmt.Full(s.Total), "Total Damage", Icons.Get(Ico.Dps), Txt.Value);
            t.Row(Fmt.Share(D.Total > 0 ? s.Total / D.Total : 0), Filtered ? "Share of Shown Damage" : "Share of the Run", Icons.Get(Ico.Dps), Txt.Value);
            t.Row(Fmt.Full(s.Dps), "Average DPS", Icons.Get(Ico.Dps), Txt.Value);
            if (s.Hits > 0) t.Row(Fmt.Share(s.Crits / (double)s.Hits) + " over " + Fmt.Num(s.Hits) + " hits", "Critical Hit Rate", Icons.Get(Ico.Crit));
            double mixSum = 0;
            int kinds = 0;
            for (int k = 0; k < 6; k++) { mixSum += s.Dmg[k]; if (s.Dmg[k] > 0) kinds++; }
            if (kinds >= 2) for (int k = 0; k < 6; k++) if (s.Dmg[k] / mixSum >= 0.01) t.Row(Fmt.Share(s.Dmg[k] / mixSum), Names.Damage[k] + " Damage", Icons.Type(k), Names.DamageColor[k]);
            foreach (int k in Names.Order) if (s.Status[k] > 0) t.Row(Fmt.Full(s.Status[k]), StatusLabel(k), Icons.Status(k), Names.StatusColor[k]);
            if (s.Kind == Kind.Dot) t.Note = Hud.DotNote(s.Type);
            else if (s.Kind == Kind.Hazard) Hud.EnvTip(t, s);
            else if (D.Sib[i] > 0) t.Note = "This source shares its color with a bigger one, so its line is dashed.";
            else if (pinned == i) t.Note = "Kept highlighted. Click it again to let go.";
            else t.Note = "Click to keep its line highlighted.";
            return t;
        }

        private static TipData StageTip(StageInfo sg)
        {
            var t = new TipData { Title = sg.Name, Sub = sg.Time, Icon = Icons.Get(Ico.Depth), IconTint = Gfx.Amber };
            t.Row(Fmt.Time(sg.T1 - sg.T0), "Length", Icons.Get(Ico.Clock), Txt.Dim);
            t.Row(Fmt.Full(sg.Dmg), "Total Damage", Icons.Get(Ico.Dps), Txt.Value);
            t.Row(sg.Share, "Share of the Run", Icons.Get(Ico.Dps), Txt.Value);
            t.Row(Fmt.Full(sg.Dps), "DPS", Icons.Get(Ico.Dps), Txt.Value);
            t.Row(sg.Threat.ToString(), "Highest Threat", Icons.Get(Ico.Threat), Threat);
            int best = -1;
            foreach (int i in D.Order) if (best < 0 || sg.Src[i] > sg.Src[best]) best = i;
            if (best >= 0 && sg.Dmg > 0) t.Row(D.Run.Sources[best].Name + " (" + Fmt.Share(sg.Src[best] / sg.Dmg) + ")", "Top Source", Hud.ChipIcon(D.Run.Sources[best]), D.Col[best]);
            t.Note = "Click to zoom the graph to this Depth. Home resets the zoom.";
            return t;
        }

        // ---- drawing ------------------------------------------------------------------------------------------

        private static void Draw()
        {
            mouse = Event.current.mousePosition;
            click = clicked;
            cp = clickPos;
            clicked = false;
            wh = wheel;
            wheel = 0;
            tip = null;
            focusNow = focusNext;
            focusNext = -1;
            spanNow = spanNext;
            spanA = spanNextA;
            spanB = spanNextB;
            spanNext = false;
            Array.Clear(Part, 0, Part.Length);
            lapAt = Stopwatch.GetTimestamp();
            float W = Screen.width, H = Screen.height;
            if (W < 64f || H < 64f) return; // minimized: nothing to draw, and a zero scale would break the layout math
            u = Mathf.Min(W / 1600f, H / 900f);
            ox = Mathf.Round((W - 1600f * u) / 2);
            oy = Mathf.Round((H - 900f * u) / 2);
            Gfx.Fill(new Rect(0, 0, W, H), A(PageBg, 1f));   // opaque: the game's end screen showed through the header
            // The game's holo map behind its post-game screens, scaled to cover the screen, once it has been found.
            var holo = Icons.DecoTex(Deco.Holo);
            if (holo != null)
            {
                float hs = Mathf.Max(W / holo.width, H / holo.height);
                Gfx.Tex(new Rect(Mathf.Round((W - holo.width * hs) / 2), Mathf.Round((H - holo.height * hs) / 2), holo.width * hs, holo.height * hs), holo);
            }

            if (runs.Count == 0)
            {
                Top(null);
                T(R(24, 120, 1552, 40), "No saved runs yet. Finish a dive and it will show up here.", 18, Txt.Main);
                return;
            }
            var run = runs[Mathf.Clamp(idx, 0, runs.Count - 1)];
            if (hideShown != Settings.HideEmptySources.Value) { hideShown = Settings.HideEmptySources.Value; shown = null; }
            if (shown != run)
            {
                shown = run;
                D = Build(run);
                pinned = -1;
                srcTop = laneTop = 0;
                v0 = v1 = 0;
            }
            Lap(0);
            if (v1 <= v0 || v1 > D.Dur + 0.01f) { v0 = 0; v1 = D.Dur; }
            Top(run);
            Lap(1);
            if (page == 0) Briefing();
            else if (page == 1) { Lanes(); Lap(7); }
            else { StatsPage(); Lap(7); }
            if (tip != null) TipBox.Draw(tip, tipAnchor, new Rect(0, 0, W, H), u);
            Lap(8);
        }

        private static void Top(Run run)
        {
            float hs = Fs(24);
            string title = "Run Review";
            float tw = Txt.Width(title, Txt.Head, (int)hs);
            var plate = new Rect(ox + 24 * u, oy + 14 * u, tw + 66 * u, 40 * u);
            Gfx.AmberBar(plate, 14 * u);
            Icons.Draw(new Rect(plate.x + 16 * u, plate.y + 10 * u, 20 * u, 20 * u), Ico.Depth, Gfx.Ink);
            T(new Rect(plate.x + 44 * u, plate.y, tw + 10 * u, plate.height), title, 24, Gfx.Ink, TextAnchor.MiddleLeft, Txt.Head);
            float mx = plate.xMax + 14 * u;
            float tabs = ox + 1008 * u;
            if (run != null)
            {
                // Start is UTC since 0.5.12; older files kept local time with its offset, and ToLocalTime handles both.
                var parts = new List<string> { run.Start.ToLocalTime().ToString("yyyy-MM-dd HH:mm", Inv) };
                if (!string.IsNullOrEmpty(run.Mission)) parts.Add(Names.Mission(run.Mission));
                if (run.Hazard >= 0) parts.Add(Names.HazardLevel(run.Hazard));
                if (!string.IsNullOrEmpty(run.Biome)) parts.Add(run.Biome);
                if (run.Resumed) parts.Add("Continued from a save");
                parts.Add(Fmt.Time(D.Dur));
                parts.Add("Total Damage: " + Fmt.Short(run.Total));
                if (D.Deepest > 0) parts.Add("Max Depth: " + D.Deepest);
                if (run.Result >= 0) parts.Add(Names.Result(run.Result));
                string meta = string.Join("  ·  ", parts);
                // shrinks to fit before the page buttons rather than running under them
                float room = tabs - mx - 24 * u, mw = Txt.Width(meta, Txt.Body, Fs(14)), size = mw > room ? Mathf.Max(9f, 14f * room / mw) : 14f;
                mw = Txt.Width(meta, Txt.Body, Fs(size));
                T(new Rect(mx, plate.y, mw + 4, plate.height), meta, size, Txt.Dim);
                mx += mw + 14 * u;
            }
            var stripe = new Rect(mx, oy + 28 * u, tabs - 6 * u - mx, 12 * u);
            if (stripe.width > 20) Gfx.Stripes(stripe, A(Gfx.Amber, 0.55f), new Color(0f, 0f, 0f, 0f));

            if (Button(R(1008, 16, 92, 32), "Briefing", page == 0)) page = 0;
            if (Button(R(1104, 16, 80, 32), "Lanes", page == 1)) page = 1;
            if (Button(R(1188, 16, 104, 32), "Dive Stats", page == 2)) page = 2;
            RunStepper();
            if (Button(R(1506, 16, 70, 32), "Close", false)) open = false;
        }

        // Runs are numbered oldest first, so the newest is "Run N / N". Newer sits on the left and Older on the right, the
        // way a list of runs reads newest first, and the Left and Right arrow keys step the same way. The list itself is
        // kept newest first (idx 0).
        private static int Older(int i, int count) => Mathf.Clamp(i + 1, 0, Mathf.Max(count - 1, 0));
        private static int Newer(int i) => Mathf.Max(i - 1, 0);
        private static string RunLabel(int i, int count) => count == 0 ? "No runs" : "Run " + (count - i) + " / " + count;

        private static void RunStepper()
        {
            var newer = R(1296, 16, 64, 32);
            var older = R(1436, 16, 64, 32);
            if (idx > 0 ? Button(newer, "< Newer", false, 13) : Inert(newer, "< Newer", 13)) { idx = Newer(idx); shown = null; }
            T(R(1362, 16, 72, 32), RunLabel(idx, runs.Count), 13, Gfx.Amber, TextAnchor.MiddleCenter, Txt.Head);
            if (idx < runs.Count - 1 ? Button(older, "Older >", false, 13) : Inert(older, "Older >", 13)) { idx = Older(idx, runs.Count); shown = null; }
        }

        // A button with nowhere to go: drawn faded and never clicked.
        private static bool Inert(Rect r, string label, float size)
        {
            float n = 6f * u;
            Gfx.NotchFill(r, n, C(0x0E171A));
            Gfx.NotchRim(r, n, A(Gfx.Amber, 0.18f));
            T(r, label, size, A(Gfx.Amber, 0.3f), TextAnchor.MiddleCenter, Txt.Head);
            return false;
        }

        // ---- Briefing -----------------------------------------------------------------------------------------

        private static void Briefing()
        {
            Headline();
            Lap(2);
            FindingsPanel();
            Lap(3);
            Sources();
            Lap(4);
            Graph();
            Lap(5);
            Depths();
            Lap(6);
        }

        private static void Headline()
        {
            var run = D.Run;
            Panel(R(24, 70, 456, 150), null, null);
            T(R(46, 82, 220, 18), Filtered ? "Total Damage, " + FilterLabel : "Total Damage", 13, Filtered ? Gfx.Amber : Txt.Dim);
            // the big number shrinks to fit in front of the sparkline
            string hero = Fmt.Num(D.Total);
            float hw = Txt.Width(hero, Txt.Head, Fs(52)), hs = hw > 215f * u ? 52f * 215f * u / hw : 52f;
            T(R(43, 98, 222, 60), hero, hs, Color.white, TextAnchor.MiddleLeft, Txt.Head);
            var sp = R(268, 88, 190, 62);
            int n = Spark(D.DpsAll, sp, D.Peak, bufA);
            if (n > 1)
            {
                Gfx.Area(bufA, n, sp.yMax, A(Gfx.Amber, 0.12f));
                Gfx.Lines(bufA, n, Gfx.Amber, 2f * u);
                float px = sp.x + sp.width * D.T[D.PeakK] / D.Dur, py = sp.yMax - sp.height * 0.92f;
                Gfx.Disc(new Vector2(px, py), 5f * u, PanelBg);
                Gfx.Disc(new Vector2(px, py), 3.5f * u, Gfx.Amber);
            }
            T(R(250, 152, 208, 16), "Peak DPS: " + Fmt.Short(D.Peak), 11, Txt.Dim, TextAnchor.MiddleRight);
            var heroArea = R(36, 80, 432, 92);
            if (Hot(heroArea))
            {
                var ht = new TipData { Title = "Total Damage", Icon = Icons.Get(Ico.Dps), IconTint = Txt.Value, Sub = Filtered ? "Sources shown: " + FilterLabel + "." : "Every source in the run." };
                ht.Row(Fmt.Full(D.Total), "Total Damage", Icons.Get(Ico.Dps), Txt.Value);
                if (Filtered) ht.Row(Fmt.Full(run.Total), "Whole Run", Icons.Get(Ico.Dps), Txt.Dim);
                ht.Row(Fmt.Full(D.Peak), "Peak DPS", Icons.Get(Ico.Dps), Txt.Value);
                ht.Row(Fmt.Full(run.Duration > 0 ? D.Total / run.Duration : 0), "Average DPS", Icons.Get(Ico.Dps), Txt.Value);
                ShowTip(ht, heroArea);
            }

            // Chips as wide as their text needs, with what is left shared out. When the four do not fit at full size, the text
            // gets smaller until they do. Up to 0.5.13 the chips were squeezed instead and long text ran past their edges.
            string[] text = { "Avg DPS: " + Fmt.Num(run.Duration > 0 ? D.Total / run.Duration : 0), Fmt.Time(D.Dur), "Max Threat: " + run.MaxThreat, run.Rolls > 0 ? "Crit Rate: " + Fmt.Share(run.Crits / (double)run.Rolls) : "No Crit Rolls" };
            Ico[] ic = { Ico.Dps, Ico.Clock, Ico.Threat, Ico.Crit };
            Color[] tint = { Txt.Value, Txt.Dim, Threat, Color.white };
            float avail = 428f - 18f, sum = 0f, cx = 38f, fs = 13f;
            var need = new float[4];
            for (int pass = 0; pass < 3; pass++)
            {
                sum = 0f;
                for (int j = 0; j < 4; j++) { need[j] = Txt.Width(text[j], Txt.Head, Fs(fs)) / u + 36f; sum += need[j]; }
                if (sum <= avail || fs <= 9f) break;
                fs = Mathf.Max(9f, fs * (avail - 4 * 36f) / (sum - 4 * 36f) - 0.5f);
            }
            for (int j = 0; j < 4; j++)
            {
                float cw = sum <= avail ? need[j] + (avail - sum) / 4f : need[j] * avail / sum;
                var r = R(cx, 184, cw, 30);
                cx += cw + 6f;
                bool hot = Hot(r);
                Gfx.Fill(r, hot ? RowHot : C(0x111C1F));
                Gfx.Rim(r, new Color(1f, 1f, 1f, hot ? 0.18f : 0.06f), 1f);
                Icons.Draw(new Rect(r.x + 7 * u, r.y + 7 * u, 16 * u, 16 * u), ic[j], tint[j]);
                T(new Rect(r.x + 28 * u, r.y, r.width - 30 * u, r.height), text[j], fs, Txt.Main, TextAnchor.MiddleLeft, Txt.Head);
                if (hot) ShowTip(KpiTip(j), r);
            }
        }

        private static TipData KpiTip(int j)
        {
            var run = D.Run;
            var t = new TipData();
            switch (j)
            {
                case 0: t.Title = "Average DPS"; t.Icon = Icons.Get(Ico.Dps); t.IconTint = Txt.Value; t.Sub = "Total damage divided by time spent."; t.Note = "The slow early Depths pull this down, so late game DPS runs a lot higher."; break;
                case 1: t.Title = "Time Spent"; t.Icon = Icons.Get(Ico.Clock); t.Sub = "From landing to the end screen."; t.Note = "Time spent paused does not count."; break;
                case 2:
                    t.Title = "Threat"; t.Icon = Icons.Get(Ico.Threat); t.IconTint = Threat; t.Accent = Threat; t.Sub = "Highest Threat level in each Depth.";
                    foreach (var sg in D.Stages) t.Row(ThreatReach(sg), sg.Name + " Max Threat", Icons.Get(Ico.Threat), Threat);
                    t.Note = ThreatNote(D) + " The orange bars under the graph show Threat over time.";
                    break;
                default:
                    t.Title = "Critical Hit Rate"; t.Icon = Icons.Get(Ico.Crit); t.Sub = "Share of weapon hits that were Critical Hits.";
                    if (run.Rolls > 0)
                    {
                        t.Row(Fmt.Share(run.Crits / (double)run.Rolls), "Critical Hit Rate", Icons.Get(Ico.Crit));
                        t.Row(Fmt.Share(run.ChanceSum / run.Rolls), "Average Critical Chance", Icons.Get(Ico.Crit), Txt.Dim);
                        t.Row(Fmt.Share(run.Supers / (double)run.Rolls), "Multi Crit Rate", Icons.Get(Ico.SuperCrit), Txt.Value);
                    }
                    t.Note = "Anything above your Critical Chance is just good luck. Congrats.";
                    break;
            }
            return t;
        }

        // Points for a sparkline across a rect, scaled to max. Returns how many were written.
        private static int Spark(float[] a, Rect r, float max, Vector2[] buf)
        {
            if (a == null || a.Length < 2 || max <= 0) return 0;
            int step = Mathf.Max(1, Mathf.CeilToInt(a.Length / Mathf.Max(8f, r.width / 2f)));
            int n = 0;
            for (int k = 0; k < a.Length && n < buf.Length - 1; k += step)
                buf[n++] = new Vector2(r.x + r.width * D.T[k] / D.Dur, r.yMax - r.height * 0.92f * a[k] / max);
            buf[n++] = new Vector2(r.x + r.width * D.T[a.Length - 1] / D.Dur, r.yMax - r.height * 0.92f * a[a.Length - 1] / max);
            return n;
        }

        private static void FindingsPanel()
        {
            var c = Panel(R(24, 232, 456, 232), "Findings", "Hover a finding to see it on the graph");
            float y = 268;
            for (int j = 0; j < D.Finds.Count && j < 5; j++)
            {
                var f = D.Finds[j];
                var r = R(32, y, 440, 36);
                bool hot = Hot(r);
                Gfx.Fill(r, hot ? A(Gfx.Amber, 0.14f) : new Color(1f, 1f, 1f, 0.025f));
                if (hot) Gfx.Fill(new Rect(r.x, r.y, 3 * u, r.height), Gfx.Amber);
                var box = new Rect(r.x + 5 * u, r.y + 5 * u, 26 * u, 26 * u);
                Gfx.Fill(box, new Color(1f, 1f, 1f, 0.04f));
                Icons.Draw(new Rect(box.x + 4 * u, box.y + 4 * u, 18 * u, 18 * u), f.Icon, f.Tint);
                float tx = box.xMax + 10 * u, lw = Txt.Width(f.Lead, Txt.Body, Fs(14));
                T(new Rect(tx, r.y, lw + 4, r.height), f.Lead, 14, Txt.Main);
                if (!string.IsNullOrEmpty(f.Rest)) T(new Rect(tx + lw + 5 * u, r.y, r.xMax - tx - lw - 8 * u, r.height), f.Rest, 14, Txt.Dim);
                if (hot)
                {
                    if (f.Focus >= 0) focusNext = f.Focus;
                    if (f.Span) { spanNext = true; spanNextA = f.A; spanNextB = f.B; }
                    var t = new TipData { Title = f.Title, Sub = "Finding", Icon = Icons.Get(f.Icon), IconTint = f.Tint, Note = f.Note };
                    foreach (var row in f.Rows) t.Row(row[0], row[1], Icons.Get(Ico.Dps), Txt.Value);
                    ShowTip(t, r);
                }
                y += 39;
            }
            if (D.Finds.Count == 0) T(R(40, 270, 420, 30), "Not enough happened in this run to say much.", 14, Txt.Dim);
        }

        private static void Sources()
        {
            var run = D.Run;
            var c = Panel(R(24, 476, 456, 410), "Sources", null);
            FilterTabs(472, 479);
            KindChips(32, 512, 440);
            int visible = 7;
            var listRect = R(24, 538, 456, visible * 37 + 6);
            if (Hot(listRect) && wh != 0) { srcTop = Mathf.Clamp(srcTop + (wh > 0 ? 1 : -1), 0, Mathf.Max(0, D.Order.Length - visible)); wh = 0; }
            srcTop = Mathf.Clamp(srcTop, 0, Mathf.Max(0, D.Order.Length - visible));
            double top = D.Order.Length > 0 ? Math.Max(1, run.Sources[D.Order[0]].Total) : 1;
            float y = 542;
            for (int j = srcTop; j < D.Order.Length && j < srcTop + visible; j++)
            {
                int i = D.Order[j];
                var s = run.Sources[i];
                var r = R(32, y, 440, 34);
                bool hot = Hot(r), on = Focus == i;
                Gfx.Fill(r, on ? RowHot : RowBg);
                Gfx.Fill(new Rect(r.x, r.y, r.width * (float)(s.Total / top), r.height), A(D.Col[i], on ? 0.28f : 0.13f));
                if (pinned == i) Gfx.Rim(r, Gfx.Amber, 1f);
                else if (on) Gfx.Rim(r, A(Gfx.Amber, 0.6f), 1f);
                Chip(new Rect(r.x + 6 * u, r.y + 6 * u, 22 * u, 22 * u), s, D.Col[i]);
                LineKey(new Rect(r.x + 36 * u, r.y, 22 * u, r.height), D.Col[i], D.Sib[i], 2.5f * u);
                float nx = r.x + 66 * u;
                T(new Rect(nx, r.y, r.xMax - nx - 80 * u, r.height), s.Name, 14, Txt.Main, TextAnchor.MiddleLeft, Txt.Head);
                T(new Rect(r.xMax - 74 * u, r.y, 66 * u, r.height), D.TotalText[i], 14, Txt.Value, TextAnchor.MiddleRight);
                if (hot)
                {
                    focusNext = i;
                    ShowTip(SourceTip(i), r);
                    if (Clicked(r)) pinned = pinned == i ? -1 : i;
                }
                y += 37;
            }
            if (D.Order.Length > visible) T(R(32, 806, 440, 14), "Showing " + (srcTop + 1) + " to " + Mathf.Min(D.Order.Length, srcTop + visible) + " of " + D.Order.Length + ", mouse wheel scrolls", 11, Txt.Faint, TextAnchor.MiddleRight);

            // status applied, whole run, as one segmented bar
            T(R(32, 822, 300, 18), "Status Applied", 12, Gfx.Amber, TextAnchor.MiddleLeft, Txt.Head);
            double sum = 0;
            for (int k = 1; k < Names.Shown; k++) sum += run.StatusGlobal[k];
            var bar = R(32, 844, 440, 30);
            if (sum <= 0) { T(bar, "No status applied", 12, Txt.Dim); return; }
            float x = bar.x;
            foreach (int k in Names.Order)
            {
                if (run.StatusGlobal[k] <= 0) continue;
                float w = Mathf.Max(6f * u, bar.width * (float)(run.StatusGlobal[k] / sum));
                // Slow runs straight into Freeze with no gap, since Slow is what builds up to a Freeze
                float gap = k == 1 && run.StatusGlobal[6] > 0 ? 0f : 2f;
                var seg = new Rect(x, bar.y, Mathf.Min(w, bar.xMax - x) - gap, bar.height);
                if (seg.width < 1) break;
                bool hot = Hot(seg);
                Gfx.Fill(seg, Names.StatusColor[k]);
                if (hot) Gfx.Rim(seg, Color.white, 2f);
                float is_ = 16 * u;
                if (seg.width > is_ + 6 * u) Icons.Draw(new Rect(seg.x + 5 * u, seg.y + (seg.height - is_) / 2, is_, is_), Icons.Status(k), Gfx.Ink, false);
                string label = Names.Status[k] + ": " + Fmt.Short(run.StatusGlobal[k]);
                if (seg.width > Txt.Width(label, Txt.Head, Fs(12)) + is_ + 16 * u) T(new Rect(seg.x + is_ + 9 * u, seg.y, seg.width - is_ - 10 * u, seg.height), label, 12, Gfx.Ink, TextAnchor.MiddleLeft, Txt.Head);
                if (hot)
                {
                    var t = new TipData { Title = Names.Status[k], Sub = StatusLabel(k) + ": " + Fmt.Full(run.StatusGlobal[k]), Icon = Icons.Status(k), IconTint = Names.StatusColor[k], Accent = Names.StatusColor[k] };
                    double credited = 0;
                    foreach (int i in D.Order) { var s = run.Sources[i]; if (s.Status[k] > 0) { t.Row(Fmt.Full(s.Status[k]), s.Name, Hud.ChipIcon(s), D.Col[i]); credited += s.Status[k]; } }
                    if ((k == 4 || k == 5) && run.Spread[k] > 0) t.Row(Fmt.Full(run.Spread[k]), "Spread to Nearby Enemies", Icons.Get(Ico.Spread), Txt.Dim);
                    double rest = run.StatusGlobal[k] - credited - (k == 4 || k == 5 ? run.Spread[k] : 0);
                    if (credited < run.StatusGlobal[k] * 0.98 && rest >= 1) t.Row(Fmt.Full(rest), "No Known Source", null, Txt.Dim);
                    if (k == 1 && run.StatusGlobal[6] > 0) t.Row(Fmt.Full(run.StatusGlobal[6]), StatusLabel(6), Icons.Status(6), Names.StatusColor[6]);
                    if (k == 6 && run.StatusGlobal[1] > 0) t.Row(Fmt.Full(run.StatusGlobal[1]), StatusLabel(1), Icons.Status(1), Names.StatusColor[1]);
                    if (k == 1) t.Note = (t.Note != null ? t.Note + " " : "") + "Slow counts each hit that applies it, enemies already slowed included.";
                    if (k == 1 || k == 6) t.Note = (t.Note != null ? t.Note + " " : "") + "Slow has a stacking chance to Freeze an enemy, so the two are shown side by side.";
                    ShowTip(t, seg);
                }
                x += w;
            }
        }

        // ---- Briefing graph -----------------------------------------------------------------------------------

        private const float PW = 852f, PH = 290f, CX = 558f, CY = 132f;

        private static void Graph()
        {
            var run = D.Run;
            string[] titles = { "Cumulative Damage", "DPS (10 Second Window)", "DPS by Damage Type" };
            var c = Panel(R(496, 70, 1080, 560), titles[metric], null);
            if (D.K < 2) { T(R(520, 120, 1000, 30), "No timeline was saved for this run.", 15, Txt.Dim); return; }
            if (HeaderTab(R(1330, 74, 98, 24), "Total Damage", metric == 0)) metric = 0;
            if (HeaderTab(R(1432, 74, 54, 24), "DPS", metric == 1)) metric = 1;
            if (HeaderTab(R(1490, 74, 78, 24), "By Type", metric == 2)) metric = 2;

            var plot = R(CX, CY + 110, PW, PH);
            var strip = R(CX, CY, PW, 86);
            var lane = R(CX, CY + 86, PW, 24);
            float view = Mathf.Max(0.01f, v1 - v0);
            Func<float, float> xOf = t => plot.x + plot.width * (t - v0) / view;

            if (wh != 0 && plot.Contains(mouse)) Zoom(plot);

            // which lines are colored: the hovered or kept source, else the four biggest
            int focus = Focus;
            var emph = new List<int>();
            if (focus >= 0 && focus < D.N) emph.Add(focus);
            else for (int j = 0; j < D.Order.Length && j < 4; j++) emph.Add(D.Order[j]);

            // legend: line keys for the colored lines, then the milestone icons that explain themselves on hover
            float lx = ox + 516 * u;
            if (metric < 2)
                foreach (int i in emph)
                {
                    var s = run.Sources[i];
                    LineKey(new Rect(lx, oy + 108 * u, 22 * u, 22 * u), D.Col[i], D.Sib[i], 2.5f * u);
                    float w = Txt.Width(s.Name, Txt.Body, Fs(12));
                    T(new Rect(lx + 28 * u, oy + 108 * u, w + 4, 22 * u), s.Name, 12, Txt.Main);
                    lx += w + 46 * u;
                }
            else
                for (int t = 0; t < 6; t++)
                {
                    double s = 0;
                    for (int k = 0; k < D.K; k++) s += D.TypeDps[t][k];
                    if (s <= 0) continue;
                    Gfx.Fill(new Rect(lx, oy + 116 * u, 12 * u, 8 * u), Names.DamageColor[t]);
                    float w = Txt.Width(Names.Damage[t], Txt.Body, Fs(12));
                    T(new Rect(lx + 16 * u, oy + 108 * u, w + 4, 22 * u), Names.Damage[t], 12, Txt.Main);
                    lx += w + 30 * u;
                }
            string[] keys = { "stage", "boss", "objective", "secondary", "pod", "weapon", "artifact", "overclock", "threat", "level" };
            float kx = ox + 1554 * u - keys.Length * 25 * u;
            T(new Rect(kx - 90 * u, oy + 108 * u, 84 * u, 22 * u), "Milestones", 12, Txt.Faint, TextAnchor.MiddleRight);
            for (int j = 0; j < keys.Length; j++)
            {
                var r = new Rect(kx + j * 25 * u, oy + 108 * u, 22 * u, 22 * u);
                bool hot = Hot(r);
                IconBox(r, Icons.Get(KindIcon(keys[j])), KindColor(keys[j]), hot, KindColor(keys[j]));
                if (hot)
                {
                    int cnt = 0;
                    foreach (var ev in D.Evs) if (ev.Kind == keys[j]) cnt++;
                    var t = new TipData { Title = KindName(keys[j]), Sub = "Milestone icon  ·  In This Run: " + cnt, Icon = Icons.Get(KindIcon(keys[j])), IconTint = KindColor(keys[j]), Accent = KindColor(keys[j]) };
                    t.Note = keys[j] == "stage" ? "Depths are the shaded bands and tags on the graph." : keys[j] == "threat" ? "Threat is shown by the orange bars under the graph." :
                        keys[j] == "level" ? "Level ups are the small grey ticks along the bottom of the icon lane." : "Events close together share one icon. The number on it says how many there are.";
                    ShowTip(t, r);
                }
            }

            // depth bands under everything in the plot
            int hoverStage = -1;
            for (int j = 0; j < D.Stages.Count; j++)
            {
                var sg = D.Stages[j];
                float xa = Mathf.Max(plot.x, xOf(sg.T0)), xb = Mathf.Min(plot.xMax, xOf(sg.T1));
                if (xb <= xa) continue;
                if (j % 2 == 1) Gfx.Fill(new Rect(xa, plot.y, xb - xa, plot.height), new Color(1f, 1f, 1f, 0.028f));
                if (j > 0 && xOf(sg.T0) >= plot.x) Gfx.Fill(new Rect(xOf(sg.T0), plot.y, 1, plot.height), A(Gfx.Amber, 0.28f));
            }

            // grid and y labels
            double ymax = 1;
            int i0 = Mathf.Max(0, NearestK(v0) - 1), i1 = Mathf.Min(D.K - 1, NearestK(v1) + 1);
            if (metric == 0) { foreach (int i in D.Order) for (int k = i0; k <= i1; k++) ymax = Math.Max(ymax, Cum(run.Samples[k], i)); }
            else if (metric == 1) { foreach (int i in D.Order) for (int k = i0; k <= i1; k++) ymax = Math.Max(ymax, D.Dps[i][k]); }
            else for (int k = i0; k <= i1; k++) ymax = Math.Max(ymax, D.DpsAll[k]);
            ymax = Nice(ymax);
            for (int g = 0; g <= 4; g++)
            {
                float yy = plot.yMax - plot.height * g / 4f;
                Gfx.Fill(new Rect(plot.x, yy, plot.width, 1), new Color(1f, 1f, 1f, g == 0 ? 0.18f : 0.06f));
                T(new Rect(plot.x - 62 * u, yy - 9 * u, 52 * u, 18 * u), Fmt.Short(ymax * g / 4), 12, Txt.Faint, TextAnchor.MiddleRight);
            }

            // highlighted span from a finding, a depth card or a depth tag
            if (spanNow)
            {
                float xa = Mathf.Max(plot.x, xOf(spanA)), xb = Mathf.Min(plot.xMax, xOf(spanB));
                if (xb - xa < 3) { xa -= 1.5f; xb += 1.5f; }
                Gfx.Fill(new Rect(xa, plot.y, xb - xa, plot.height), A(Gfx.Amber, 0.12f));
                Gfx.Fill(new Rect(xa, plot.y, 1, plot.height), Gfx.Amber);
                Gfx.Fill(new Rect(xb - 1, plot.y, 1, plot.height), Gfx.Amber);
            }

            // milestones: clusters on the lane, names slanted above them, level ups as ticks
            MakeClusters(D.Evs, ev => ev.Kind != "level" && ev.Kind != "stage" && ev.Kind != "threat", plot.x, plot.width, 16f * u);
            foreach (var ev in D.Evs)
            {
                if (ev.Kind != "level" || ev.T < v0 || ev.T > v1) continue;
                Gfx.Fill(new Rect(xOf(ev.T), lane.yMax - 5 * u, 1, 5 * u), A(KindColor("level"), 0.55f));
            }
            int hoverCl = -1;
            for (int j = 0; j < clusters.Count; j++)
            {
                var cl = clusters[j];
                var r = new Rect(cl.X - 10 * u, lane.y + 2 * u, 20 * u, 20 * u);
                if (Hot(r)) hoverCl = j;
            }
            float lastX = -999;
            for (int j = 0; j < clusters.Count; j++)
            {
                var cl = clusters[j];
                if (cl.Named == null || cl.X - lastX < 21f * u) continue;
                lastX = cl.X;
                string text = Txt.Clip(EvLabel(cl.Named), 22) + (cl.NamedCount > 1 ? "  +" + (cl.NamedCount - 1) : "");
                var piv = new Vector2(cl.X - 3 * u, lane.y - 4 * u);
                var saved = GUI.matrix;
                GuiXform.RotateAroundPivot(-35f, piv);
                T(new Rect(piv.x, piv.y - 16 * u, 260 * u, 16 * u), text, 12, j == hoverCl ? Color.white : Txt.Main);
                GUI.matrix = saved;
            }
            Gfx.Fill(new Rect(lane.x, lane.yMax, lane.width, 1), new Color(1f, 1f, 1f, 0.07f));
            for (int j = 0; j < clusters.Count; j++)
            {
                var cl = clusters[j];
                var r = new Rect(cl.X - 10 * u, lane.y + 2 * u, 20 * u, 20 * u);
                bool hot = j == hoverCl;
                IconBox(r, Icons.Get(KindIcon(cl.Top.Kind)), KindColor(cl.Top.Kind), hot, KindColor(cl.Top.Kind));
                if (cl.Evs.Count > 1)
                {
                    string num = cl.Evs.Count.ToString();
                    var b = new Rect(r.xMax - 6 * u, r.y - 6 * u, Mathf.Max(12 * u, (num.Length * 6 + 6) * u), 12 * u);
                    Gfx.Fill(b, Gfx.Amber);
                    T(b, num, 9, Gfx.Ink, TextAnchor.MiddleCenter, Txt.Head);
                }
                if (hot)
                {
                    Gfx.Fill(new Rect(cl.X, plot.y, 1, plot.height), A(KindColor(cl.Top.Kind), 0.8f));
                    ShowTip(ClusterTip(cl), r);
                }
            }

            // the data
            if (metric < 2)
            {
                var order = new List<int>();
                foreach (int i in D.Order) if (!emph.Contains(i)) order.Add(i);
                order.AddRange(emph);
                foreach (int i in order)
                {
                    bool e = emph.Contains(i);
                    int n = Series(i, i0, i1, plot, ymax, xOf);
                    float on = 0, off = 0;
                    if (e) Dash(D.Sib[i], out on, out off);
                    Gfx.Lines(bufA, n, e ? D.Col[i] : GreyLine, (e ? (focus >= 0 ? 3f : 2.25f) : 1.25f) * u, on, off);
                }
                if (metric == 0) EndLabels(emph, i1, plot, ymax);
            }
            else
            {
                int n = 0, step = Step(i0, i1, plot.width);
                for (int k = i0; k <= i1 && n < bufA.Length; k += step) { bufB[n] = new Vector2(xOf(D.T[k]), plot.yMax); n++; }
                var acc = new float[n];
                int[] stack = { 2, 0, 5, 3, 4, 1 };
                foreach (int t in stack)
                {
                    int m = 0;
                    float has = 0;
                    for (int k = i0; k <= i1 && m < n; k += step)
                    {
                        acc[m] += D.TypeDps[t][k];
                        has += D.TypeDps[t][k];
                        bufA[m] = new Vector2(bufB[m].x, plot.yMax - plot.height * (float)(acc[m] / ymax));
                        m++;
                    }
                    if (has <= 0) continue;
                    Gfx.Band(bufA, bufB, n, A(Names.DamageColor[t], 0.85f));
                    Gfx.Lines(bufA, n, PanelBg, 1.2f * u);
                    for (int q = 0; q < n; q++) bufB[q] = bufA[q];
                }
            }

            // depth tags over the plot
            for (int j = 0; j < D.Stages.Count; j++)
            {
                var sg = D.Stages[j];
                float xa = xOf(sg.T0);
                if (xa < plot.x - 1 || xa > plot.xMax - 20 * u) continue;
                bool wide = xOf(sg.T1) - xa > 70 * u;
                string label = wide ? sg.Name : (sg.Depth + 1).ToString();
                float w = Txt.Width(label, Txt.Head, Fs(11)) + 26 * u;
                var r = new Rect(xa + 4 * u, plot.y + 6 * u, w, 18 * u);
                bool hot = Hot(r);
                Gfx.NotchFill(r, 5 * u, hot ? C(0x2A2110) : A(PageBg, 0.9f));
                Gfx.NotchRim(r, 5 * u, A(Gfx.Amber, hot ? 1f : 0.45f));
                Icons.Draw(new Rect(r.x + 6 * u, r.y + 3.5f * u, 11 * u, 11 * u), Ico.Depth, Gfx.Amber);
                T(new Rect(r.x + 20 * u, r.y, w - 22 * u, r.height), label, 11, Gfx.Amber, TextAnchor.MiddleLeft, Txt.Head);
                if (hot)
                {
                    hoverStage = j;
                    spanNext = true; spanNextA = sg.T0; spanNextB = sg.T1;
                    ShowTip(StageTip(sg), r);
                    if (Clicked(r)) { v0 = sg.T0; v1 = Mathf.Max(sg.T1, sg.T0 + 10f); }
                }
            }

            // crosshair with every series at that moment
            if (plot.Contains(mouse) && hoverStage < 0 && D.K > 0)
            {
                int k = NearestK(v0 + view * (mouse.x - plot.x) / plot.width);
                float hx = xOf(D.T[k]);
                Gfx.Fill(new Rect(hx, plot.y, 1, plot.height), new Color(1f, 1f, 1f, 0.55f));
                var t = new TipData { Title = Fmt.Time(D.T[k]), Sub = "Depth " + (run.Samples[k].Depth + 1) + "  ·  Threat: " + run.Samples[k].Threat, Icon = Icons.Get(Ico.Clock), IconTint = Txt.Dim };
                var rows = new List<KeyValuePair<double, int>>();
                if (metric < 2)
                {
                    foreach (int i in D.Order)
                    {
                        double v = metric == 0 ? Cum(run.Samples[k], i) : D.Dps[i][k];
                        if (v > 0) rows.Add(new KeyValuePair<double, int>(v, i));
                    }
                    rows.Sort((a, b) => b.Key.CompareTo(a.Key));
                    for (int q = 0; q < rows.Count && q < 7; q++) t.Key(Fmt.Full(rows[q].Key), run.Sources[rows[q].Value].Name, D.Col[rows[q].Value], D.Sib[rows[q].Value] > 0);
                    foreach (int i in emph)
                    {
                        double v = metric == 0 ? Cum(run.Samples[k], i) : D.Dps[i][k];
                        var pt = new Vector2(hx, plot.yMax - plot.height * (float)(v / ymax));
                        Gfx.Disc(pt, 5.5f * u, PanelBg);
                        Gfx.Disc(pt, 4f * u, D.Col[i]);
                    }
                }
                else
                {
                    for (int ty = 0; ty < 6; ty++) if (D.TypeDps[ty][k] > 0) rows.Add(new KeyValuePair<double, int>(D.TypeDps[ty][k], ty));
                    rows.Sort((a, b) => b.Key.CompareTo(a.Key));
                    foreach (var kv in rows) t.Key(Fmt.Full(kv.Key), Names.Damage[kv.Value], Names.DamageColor[kv.Value], false);
                    t.Row(Fmt.Full(D.DpsAll[k]), Filtered ? "Shown Sources" : "All Sources", Icons.Get(Ico.Dps), Txt.Value);
                }
                if (t.Rows.Count == 0) t.Row("", "Nothing happened here", null, Txt.Dim);
                ShowTip(t, new Rect(hx, plot.y + 30 * u, 1, 1));
            }

            var rib = R(CX, CY + 404, PW, 16);
            ThreatSteps(rib, i0, i1, xOf, 0.75f);
            var tl = new Rect(rib.x - 62 * u, rib.y - 2 * u, 56 * u, 20 * u);
            Icons.Draw(new Rect(tl.x + 2 * u, tl.y + 4 * u, 12 * u, 12 * u), Ico.Threat, Threat);
            T(new Rect(tl.x + 17 * u, tl.y, 40 * u, tl.height), "Threat", 11, C(0xFF8F66), TextAnchor.MiddleLeft, Txt.Head);
            if (Hot(tl) || Hot(rib))
            {
                var t = new TipData { Title = "Threat", Sub = "Bar height is the Threat level, 0 to " + D.ThreatTop + ".", Icon = Icons.Get(Ico.Threat), IconTint = Threat, Accent = Threat };
                foreach (var sg in D.Stages) t.Row(ThreatReach(sg), sg.Name + " Max Threat", Icons.Get(Ico.Threat), Threat);
                t.Note = ThreatNote(D);
                ShowTip(t, Hot(tl) ? tl : new Rect(mouse.x, rib.y, 1, 1));
            }

            AxisTicks(R(CX, CY + 426, PW, 16), xOf, plot);
            T(R(516, 606, 1040, 16), "Hover the graph for exact values, or hover an icon or Depth tag to see what happened there. Mouse wheel zooms and Home resets.", 11, Txt.Faint);
        }

        private static double Nice(double v)
        {
            if (v <= 0) return 1;
            double p = Math.Pow(10, Math.Floor(Math.Log10(v))), m = v / p;
            double[] steps = { 1, 1.2, 1.5, 2, 2.5, 3, 4, 5, 6, 8, 10 };
            foreach (var s in steps) if (m <= s) return s * p;
            return 10 * p;
        }

        private static int Step(int i0, int i1, float width) => Mathf.Max(1, Mathf.CeilToInt((i1 - i0 + 1) / Mathf.Max(8f, width / 2f)));

        // Points of one source's series in the current view, into bufA.
        private static int Series(int i, int i0, int i1, Rect plot, double ymax, Func<float, float> xOf)
        {
            int step = Step(i0, i1, plot.width), n = 0;
            var smp = D.Run.Samples;
            for (int k = i0; k <= i1 && n < bufA.Length - 1; k += step)
            {
                double v = metric == 0 ? Cum(smp[k], i) : D.Dps[i][k];
                bufA[n++] = new Vector2(Mathf.Clamp(xOf(D.T[k]), plot.x, plot.xMax), plot.yMax - plot.height * (float)(v / ymax));
            }
            if (n > 0 && (i1 - i0) % step != 0)
            {
                double v = metric == 0 ? Cum(smp[i1], i) : D.Dps[i][i1];
                bufA[n++] = new Vector2(Mathf.Clamp(xOf(D.T[i1]), plot.x, plot.xMax), plot.yMax - plot.height * (float)(v / ymax));
            }
            return n;
        }

        // Names at the right end of the colored lines, kept 17 units apart and joined to their line by a short leader.
        private static void EndLabels(List<int> emph, int i1, Rect plot, double ymax)
        {
            var run = D.Run;
            var ends = new List<KeyValuePair<float, int>>();
            foreach (int i in emph) ends.Add(new KeyValuePair<float, int>(plot.yMax - plot.height * (float)(Cum(run.Samples[i1], i) / ymax), i));
            ends.Sort((a, b) => a.Key.CompareTo(b.Key));
            float gap = 17f * u;
            var pos = new float[ends.Count];
            for (int j = 0; j < ends.Count; j++) { pos[j] = Mathf.Max(ends[j].Key, plot.y + 8 * u); if (j > 0) pos[j] = Mathf.Max(pos[j], pos[j - 1] + gap); }
            for (int j = ends.Count - 1; j >= 0; j--) pos[j] = Mathf.Min(pos[j], plot.yMax - 8 * u - (ends.Count - 1 - j) * gap);
            for (int j = 0; j < ends.Count; j++)
            {
                int i = ends[j].Value;
                var s = run.Sources[i];
                bufB[0] = new Vector2(plot.xMax + 1, ends[j].Key);
                bufB[1] = new Vector2(plot.xMax + 9 * u, pos[j]);
                bufB[2] = new Vector2(plot.xMax + 15 * u, pos[j]);
                Gfx.Lines(bufB, 3, C(0x5C6E74), 1f);
                float x = plot.xMax + 18 * u;
                Icons.Draw(new Rect(x, pos[j] - 6 * u, 12 * u, 12 * u), Hud.ChipIcon(s), D.Col[i], false);
                string nm = Txt.Clip(s.Name, 16);
                float nw = Txt.Width(nm, Txt.Body, Fs(12));
                T(new Rect(x + 16 * u, pos[j] - 8 * u, nw + 4, 16 * u), nm, 12, Txt.Main);
                T(new Rect(x + 20 * u + nw, pos[j] - 8 * u, 80 * u, 16 * u), Fmt.Short(Cum(run.Samples[i1], i)), 12, Txt.Value, TextAnchor.MiddleLeft, Txt.Head);
            }
        }

        // Threat as steps standing on a floor line, scaled to the run's highest threat so a low threat still reads. Edges
        // are snapped to whole pixels: at a few pixels tall, fractional edges made equal steps look uneven.
        private static void ThreatSteps(Rect track, int i0, int i1, Func<float, float> xOf, float alpha)
        {
            var run = D.Run;
            float floor = Mathf.Round(track.yMax), top = Mathf.Round(track.y), room = floor - 1 - top;
            Gfx.Fill(new Rect(track.x, top, track.width, floor - top), A(Threat, 0.05f));
            Gfx.Fill(new Rect(track.x, floor - 1, track.width, 1), A(Threat, 0.4f));
            int ka = i0;
            for (int k = i0 + 1; k <= i1 + 1; k++)
            {
                if (k <= i1 && run.Samples[k].Threat == run.Samples[ka].Threat) continue;
                int lv = run.Samples[ka].Threat;
                if (lv > 0)
                {
                    float xa = Mathf.Round(Mathf.Max(track.x, xOf(ka > 0 ? D.T[ka - 1] : 0))), xb = Mathf.Round(Mathf.Min(track.xMax, xOf(D.T[Mathf.Min(k, i1)])));
                    float hh = Mathf.Max(2f, Mathf.Round(room * Mathf.Min(1f, lv / (float)D.ThreatTop)));
                    if (xb > xa) Gfx.Fill(new Rect(xa, floor - 1 - hh, xb - xa, hh), A(Threat, alpha));
                }
                ka = k;
            }
        }

        private static void AxisTicks(Rect axis, Func<float, float> xOf, Rect plot)
        {
            float view = v1 - v0;
            float[] steps = { 15, 30, 60, 120, 300, 600, 900, 1800 };
            float step = steps[steps.Length - 1];
            foreach (var s in steps) if (view / s <= 6) { step = s; break; }
            for (float t = Mathf.Ceil(v0 / step) * step; t <= v1; t += step)
            {
                float x = xOf(t);
                T(new Rect(x - 30 * u, axis.y, 60 * u, axis.height), Fmt.Time(t), 12, Txt.Faint, TextAnchor.MiddleCenter);
            }
        }

        private static void Zoom(Rect plot)
        {
            float t = Mathf.Lerp(v0, v1, (mouse.x - plot.x) / plot.width), a = (t - v0) / Mathf.Max(0.01f, v1 - v0);
            float span = Mathf.Clamp((v1 - v0) * (wh > 0 ? 1.25f : 0.8f), Mathf.Min(20f, D.Dur), D.Dur);
            v0 = Mathf.Clamp(t - span * a, 0, D.Dur - span);
            v1 = v0 + span;
            wh = 0;
        }

        // ---- Dive Stats -----------------------------------------------------------------------------------------
        // What happened to the player, and a few counts the game's end screen leaves out. Runs saved before 0.5.13 have none.

        private static readonly Color Hurt = C(0xFF5A4E), Heal = C(0x5BE38A), GoldTint = C(0xFFC83D), NitraTint = C(0xFF4A3D);

        // A card: icon and title, the number, and a few short lines beside it as "Label: value". The tooltip has the rest.
        private struct Line { public string Label, Value; public Line(string label, string value = null) { Label = label; Value = value; } }
        private sealed class Tile { public Ico Icon; public Color Tint; public string Label, Value; public readonly List<Line> Lines = new(4); public TipData Tip; }
        private static readonly List<Tile> tiles = new();

        private static Tile Card(Ico icon, Color tint, string label, string value, TipData tip)
        {
            var c = new Tile { Icon = icon, Tint = tint, Label = label, Value = value, Tip = tip };
            tiles.Add(c);
            return c;
        }

        private static string When(float t) => Fmt.Time(t) + ", Depth " + (DepthAt(t) + 1);

        private static void StatsPage()
        {
            var run = D.Run;
            var p = run.Stats;
            if (p == null)
            {
                Panel(R(24, 70, 1552, 110), "Dive Stats", null);
                T(R(44, 112, 1500, 50), "This run was saved before 0.5.13, so it has no Dive Stats. Runs saved from now on will have them.", 15, Txt.Dim);
                return;
            }
            string from = run.Resumed ? "Counted from where the save was continued" : null;

            tiles.Clear();
            var t = new TipData { Title = "Damage Taken", Sub = "Health lost to enemy and hazard hits.", Icon = Icons.Get(Ico.Hurt), IconTint = Hurt, Accent = Hurt };
            t.Row(Fmt.Full(p.Taken), "Health Lost", Icons.Get(Ico.Hurt), Hurt);
            t.Row(Fmt.Full(p.HitsTaken), "Hits Landed", Icons.Get(Ico.Hurt), Txt.Dim);
            if (p.HitsTaken > 0) t.Row(Fmt.Full(p.Taken / p.HitsTaken), "Average per Hit", Icons.Get(Ico.Hurt), Txt.Dim);
            t.Note = "Each hit counts the health it took. A hit bigger than the health you had left only counts what you had.";
            var c = Card(Ico.Hurt, Hurt, "Damage Taken", Fmt.Num(p.Taken), t);
            if (p.HitsTaken > 0) { c.Lines.Add(new Line("Hits Landed", Fmt.Num(p.HitsTaken))); c.Lines.Add(new Line("Average per Hit", Fmt.Num(p.Taken / p.HitsTaken))); }
            else c.Lines.Add(new Line("No hits landed"));

            t = new TipData { Title = "Healed", Sub = "Health gained back.", Icon = Icons.Get(Ico.Health), IconTint = Heal, Accent = Heal };
            t.Row(Fmt.Full(p.Healed), "Total Healed", Icons.Get(Ico.Health), Heal);
            t.Row(Fmt.Full(p.Regen), "Life Regen", Icons.Get(Ico.Regen), Heal);
            t.Row(Fmt.Full(p.Healed - p.Regen), "Everything Else", Icons.Get(Ico.Health), Txt.Dim);
            if (p.Overheal >= 1) t.Row(Fmt.Full(p.Overheal), "Wasted at Full Health", Icons.Get(Ico.Health), Txt.Faint);
            t.Note = "Only health you actually got back counts. Healing past full health is listed as wasted.";
            c = Card(Ico.Health, Heal, "Healed", Fmt.Num(p.Healed), t);
            c.Lines.Add(new Line("Life Regen", Fmt.Num(p.Regen)));
            c.Lines.Add(new Line("Everything Else", Fmt.Num(p.Healed - p.Regen)));
            if (p.Overheal >= 1) c.Lines.Add(new Line("Wasted at Full Health", Fmt.Num(p.Overheal)));

            double incoming = p.Taken + p.Mitigated;
            t = new TipData { Title = "Mitigated", Sub = "Damage you never took.", Icon = Icons.Get(Ico.Armor), IconTint = Txt.Main };
            t.Row(Fmt.Full(p.Armor), "Armor", Icons.Get(Ico.Armor), Txt.Main);
            t.Row(Fmt.Full(p.DodgedDmg), "Dodge", Icons.Get(Ico.Dodge), Txt.Main);
            if (incoming > 0) t.Row(Fmt.Share(p.Mitigated / incoming), "Share of Incoming Damage", Icons.Get(Ico.Armor), Txt.Value);
            t.Note = "Armor counts what it took off each hit that landed. Dodge counts what each dodged hit would have done after Armor.";
            c = Card(Ico.Armor, Txt.Main, "Mitigated", Fmt.Num(p.Mitigated), t);
            c.Lines.Add(new Line("Armor", Fmt.Num(p.Armor)));
            c.Lines.Add(new Line("Dodge", Fmt.Num(p.DodgedDmg)));
            if (incoming > 0) c.Lines.Add(new Line("Share of Incoming", Fmt.Share(p.Mitigated / incoming)));

            long tries = p.Dodged + p.HitsTaken;
            t = new TipData { Title = "Dodges", Sub = "Hits that Dodge negated completely.", Icon = Icons.Get(Ico.Dodge), IconTint = Txt.Main };
            t.Row(Fmt.Full(p.Dodged), "Hits Dodged", Icons.Get(Ico.Dodge), Txt.Main);
            t.Row(Fmt.Full(p.DodgedDmg), "Damage Avoided", Icons.Get(Ico.Dodge), Txt.Value);
            if (tries > 0) t.Row(Fmt.Share(p.Dodged / (double)tries), "Dodge Rate", Icons.Get(Ico.Dodge), Txt.Dim);
            t.Note = "Counted by the game's own dodge event. Dodge Rate is out of every hit that came in. Damage Avoided is what each dodged hit would have done after Armor.";
            c = Card(Ico.Dodge, Txt.Main, "Dodges", Fmt.Num(p.Dodged), t);
            if (tries > 0) c.Lines.Add(new Line("Dodge Rate", Fmt.Share(p.Dodged / (double)tries)));
            c.Lines.Add(new Line("Damage Avoided", Fmt.Num(p.DodgedDmg)));

            t = new TipData { Title = "Biggest Hit Taken", Sub = "The most health lost to one hit.", Icon = Icons.Get(Ico.Hurt), IconTint = Hurt, Accent = Hurt };
            c = Card(Ico.Hurt, Hurt, "Biggest Hit Taken", p.BigTaken > 0 ? Fmt.Num(p.BigTaken) : "None", t);
            if (p.BigTaken > 0)
            {
                t.Row(Fmt.Full(p.BigTaken), "Health Lost", Icons.Get(Ico.Hurt), Hurt);
                t.Row(p.BigTakenBy, "From", Icons.Get(Ico.Hurt), Txt.Dim);
                t.Row(When(p.BigTakenAt), "Time", Icons.Get(Ico.Depth), Gfx.Amber);
                c.Lines.Add(new Line("From", p.BigTakenBy));
                c.Lines.Add(new Line("Time", When(p.BigTakenAt)));
            }
            else { t.Row("", "No hits landed", null, Txt.Dim); c.Lines.Add(new Line("No hits landed")); }

            float below50 = 0, below25 = 0;
            for (int k = 1; k < D.K; k++)
            {
                float hp = run.Samples[k].Hp, dt = D.T[k] - D.T[k - 1];
                if (hp < 0) continue;
                if (hp < 0.5f) below50 += dt;
                if (hp < 0.25f) below25 += dt;
            }
            bool close = p.LowHp < 0.25f;
            t = new TipData { Title = "Lowest Health", Sub = "The lowest your health got.", Icon = Icons.Get(Ico.Health), IconTint = close ? Hurt : Heal, Accent = close ? Hurt : Heal };
            c = Card(Ico.Health, close ? Hurt : Heal, "Lowest Health", Fmt.Share(p.LowHp), t);
            if (p.LowHp < 1f)
            {
                t.Row(Fmt.Share(p.LowHp), "Lowest Health", Icons.Get(Ico.Health), close ? Hurt : Heal);
                t.Row(When(p.LowHpAt), "Time", Icons.Get(Ico.Depth), Gfx.Amber);
                t.Row(Fmt.Time(below50), "Time Under Half Health", Icons.Get(Ico.Clock), Txt.Dim);
                t.Row(Fmt.Time(below25), "Time Under a Quarter Health", Icons.Get(Ico.Clock), close ? Hurt : Txt.Dim);
                c.Lines.Add(new Line("Time", When(p.LowHpAt)));
                c.Lines.Add(new Line("Under Half Health", Fmt.Time(below50)));
                c.Lines.Add(new Line("Under a Quarter", Fmt.Time(below25)));
            }
            else { t.Row("", "Never took damage", null, Txt.Dim); c.Lines.Add(new Line("Never took damage")); }
            t.Note = "The Health graph below shows your health over the whole run.";
            Cards(Panel(R(24, 70, 1060, 266), "Survival", from));

            tiles.Clear();
            t = new TipData { Title = "Biggest Hit", Sub = "The biggest single damage number of the run.", Icon = Icons.Get(Ico.Crit), IconTint = Color.white };
            c = Card(Ico.Crit, Color.white, "Biggest Hit", Fmt.Num(p.BigHit), t);
            if (p.BigHit > 0)
            {
                string by = string.IsNullOrEmpty(p.BigHitBy) ? "Unknown Source" : p.BigHitBy;
                t.Row(Fmt.Full(p.BigHit), "Damage", Icons.Get(Ico.Crit), Txt.Value);
                t.Row(by, "Source", Icons.Get(Ico.Dps), Txt.Dim);
                t.Row(When(p.BigHitAt), "Time", Icons.Get(Ico.Depth), Gfx.Amber);
                c.Lines.Add(new Line("Source", by));
                c.Lines.Add(new Line("Time", When(p.BigHitAt)));
            }
            t.Note = "Status ticks count too.";

            t = new TipData { Title = "Overkill", Sub = "Damage past the health enemies had left.", Icon = Icons.Get(Ico.Crit), IconTint = Txt.Value };
            t.Row(Fmt.Full(p.Overkill), "Overkill Damage", Icons.Get(Ico.Crit), Txt.Value);
            if (run.Total > 0) t.Row(Fmt.Share(p.Overkill / run.Total), "Share of Total Damage", Icons.Get(Ico.Dps), Txt.Dim);
            t.Note = "Every killing blow that dealt more than the enemy's remaining health adds the extra here, as the game counts it.";
            c = Card(Ico.Crit, Txt.Value, "Overkill", Fmt.Num(p.Overkill), t);
            c.Lines.Add(new Line("Damage past the killing blow"));
            if (run.Total > 0) c.Lines.Add(new Line("Share of Total Damage", Fmt.Share(p.Overkill / run.Total)));

            var fb = p.Bosses.Count > 0 ? p.Bosses[p.Bosses.Count - 1] : null;
            t = new TipData { Title = "Final Boss", Sub = "Time from your first hit on the boss to its death.", Icon = Icons.Get(Ico.Boss), IconTint = KindColor("boss"), Accent = KindColor("boss") };
            foreach (var b in p.Bosses)
                t.Row(Fmt.Time(b.Length(D.Dur)) + (b.End < 0 ? ", not killed" : ""), "Depth " + (b.Depth + 1) + " Boss", Icons.Get(Ico.Boss), b == fb ? KindColor("boss") : Txt.Dim);
            t.Note = p.Bosses.Count == 0 ? "No boss spawned this dive." : "With more than one boss at once, the time runs until the last one dies.";
            c = Card(Ico.Boss, KindColor("boss"), "Final Boss", fb != null ? Fmt.Time(fb.Length(D.Dur)) : "None", t);
            if (fb == null) c.Lines.Add(new Line("No boss this dive"));
            else
            {
                c.Lines.Add(new Line("First Hit", Fmt.Time(fb.Start)));
                c.Lines.Add(fb.End >= 0 ? new Line("Killed", Fmt.Time(fb.End) + ", Depth " + (fb.Depth + 1)) : new Line("Not killed"));
            }

            t = new TipData { Title = "Lootbugs Killed", Icon = Icons.Get(Ico.Lootbug), IconTint = GoldTint, Accent = GoldTint };
            t.Row(Fmt.Full(p.Lootbugs - p.Golden), "Lootbugs", Icons.Get(Ico.Lootbug), Txt.Main);
            t.Row(Fmt.Full(p.Golden), "Golden Lootbugs", Icons.Get(Ico.Lootbug), GoldTint);
            t.Note = "Keep an eye out for Lootbugs! They are squishy and filled with Gold and Nitra.";
            c = Card(Ico.Lootbug, GoldTint, "Lootbugs Killed", Fmt.Num(p.Lootbugs), t);
            c.Lines.Add(new Line("Lootbugs", Fmt.Num(p.Lootbugs - p.Golden)));
            c.Lines.Add(new Line("Golden Lootbugs", Fmt.Num(p.Golden)));

            double blasts = 0;
            foreach (var src in run.Sources) if (src.Kind == Kind.Hazard && src.Name == "Exploders") blasts += src.Total;
            t = new TipData { Title = "Exploders Baited", Sub = "Exploders set off without taking damage.", Icon = Icons.Get(Ico.Blast), IconTint = Names.DamageColor[2], Accent = Names.DamageColor[2] };
            t.Row(Fmt.Full(p.Exploded), "Went Off", Icons.Get(Ico.Blast), Txt.Dim);
            t.Row(Fmt.Full(p.Baited), "Baited", Icons.Get(Ico.Blast), Names.DamageColor[2]);
            t.Row(Fmt.Full(Math.Max(0, p.Exploded - p.Baited)), "Caught You in the Blast", Icons.Get(Ico.Hurt), Hurt);
            if (blasts > 0) t.Row(Fmt.Full(blasts), "Blast Damage to Other Enemies", Icons.Get(Ico.Dps), Txt.Value);
            t.Note = "Baited means it went off without hurting you. Exploders you killed before they went off do not count. Their blast damage to other enemies is the Exploders row on the Briefing page.";
            c = Card(Ico.Blast, Names.DamageColor[2], "Exploders Baited", Fmt.Num(p.Baited), t);
            c.Lines.Add(new Line("Went Off", Fmt.Num(p.Exploded)));
            c.Lines.Add(new Line("Caught You in the Blast", Fmt.Num(Math.Max(0, p.Exploded - p.Baited))));
            if (blasts > 0) c.Lines.Add(new Line("Blast Damage to Enemies", Fmt.Short(blasts)));

            t = new TipData { Title = "Interest Earned", Sub = "Paid when you enter the Drop Pod.", Icon = Icons.Get(Ico.Gold), IconTint = GoldTint, Accent = GoldTint };
            t.Row(Fmt.Full(p.Gold), "Gold", Icons.Get(Ico.Gold), GoldTint);
            t.Row(Fmt.Full(p.Nitra), "Nitra", Icons.Get(Ico.Nitra), NitraTint);
            t.Note = "Only gear with an interest quirk pays this out.";
            c = Card(Ico.Gold, GoldTint, "Interest Earned", "Gold: " + Fmt.Num(p.Gold), t);
            c.Lines.Add(new Line("Nitra", Fmt.Num(p.Nitra)));
            c.Lines.Add(new Line("Paid at the Drop Pod"));
            Cards(Panel(R(24, 348, 1060, 264), "Highlights", null));

            TakenFrom(p);
            HealthGraph(p);
            WalletGraph();
        }

        // The cards in the style of the Depth cards on the Briefing page: three across, two rows. The amber title on top,
        // the number under it at the left, and the lines beside the number on the right as "Label: value".
        private static void Cards(Rect area)
        {
            int n = tiles.Count;
            if (n == 0) return;
            const int cols = 3;
            int rows = (n + cols - 1) / cols;
            float pad = 10f * u, gap = 8f * u;
            float w = (area.width - pad * 2 - gap * (cols - 1)) / cols, h = (area.height - pad * 2 - gap * (rows - 1)) / rows;
            for (int j = 0; j < n; j++)
            {
                var tl = tiles[j];
                var r = new Rect(Mathf.Round(area.x + pad + (j % cols) * (w + gap)), Mathf.Round(area.y + pad + (j / cols) * (h + gap)), Mathf.Round(w), Mathf.Round(h));
                bool hot = Hot(r);
                Gfx.Fill(r, hot ? C(0x15222A) : RowBg);
                Gfx.Rim(r, hot ? A(Gfx.Amber, 0.7f) : new Color(1f, 1f, 1f, 0.05f), 1f);
                float x = r.x + 12 * u, tw = r.width - 24 * u, y = r.y + 10 * u;
                Icons.Draw(new Rect(x, y + 1 * u, 16 * u, 16 * u), Icons.Get(tl.Icon), tl.Tint, false);
                T(new Rect(x + 22 * u, y, tw - 22 * u, 18 * u), tl.Label, 13, Gfx.Amber, TextAnchor.MiddleLeft, Txt.Head);

                // the number takes the left half, shrinking to fit; the lines get the rest
                float mid = r.y + (r.height + 28 * u) / 2, half = tw * 0.46f;
                float vs = 28f, vw = Txt.Width(tl.Value, Txt.Head, Fs(vs));
                if (vw > half) vs *= half / vw;
                T(new Rect(x, mid - 22 * u, half + 4, 44 * u), tl.Value, vs, Color.white, TextAnchor.MiddleLeft, Txt.Head);

                float lw = tw - half - 8 * u, lh = 17f * u, ly = mid - tl.Lines.Count * lh / 2, right = x + tw;
                foreach (var ln in tl.Lines)
                {
                    bool plain = string.IsNullOrEmpty(ln.Value);
                    string label = plain ? ln.Label : ln.Label + ": ";
                    float ls = 13f, labW = Txt.Width(label, Txt.Body, Fs(ls)), valW = plain ? 0f : Txt.Width(ln.Value, Txt.Body, Fs(ls));
                    if (labW + valW > lw) { ls = Mathf.Max(10f, ls * lw / (labW + valW)); labW = Txt.Width(label, Txt.Body, Fs(ls)); valW = plain ? 0f : Txt.Width(ln.Value, Txt.Body, Fs(ls)); }
                    if (!plain) T(new Rect(right - valW - 2, ly, valW + 2, lh), ln.Value, ls, Txt.Value, TextAnchor.MiddleRight);
                    T(new Rect(right - valW - labW - 2, ly, labW + 2, lh), label, ls, Txt.Dim, TextAnchor.MiddleRight);
                    ly += lh;
                }
                if (hot && tl.Tip != null) ShowTip(tl.Tip, r);
            }
        }

        // Who the damage came from, by enemy family, biggest first.
        private static void TakenFrom(RunStats p)
        {
            var c = Panel(R(1100, 70, 476, 542), "Damage Taken From", null);
            if (p.Taken <= 0) { T(R(1120, 112, 440, 30), "No hits landed this run.", 14, Txt.Dim); return; }
            var list = new List<KeyValuePair<string, double>>(p.TakenBy);
            list.Sort((a, b) => b.Value.CompareTo(a.Value));
            double top = list.Count > 0 ? Math.Max(1, list[0].Value) : 1;
            float y = 110;
            for (int j = 0; j < list.Count && j < 12; j++)
            {
                var kv = list[j];
                var r = R(1108, y, 460, 36);
                bool hot = Hot(r);
                Gfx.Fill(r, hot ? RowHot : RowBg);
                Gfx.Fill(new Rect(r.x, r.y, r.width * (float)(kv.Value / top), r.height), A(Hurt, hot ? 0.3f : 0.16f));
                T(new Rect(r.x + 12 * u, r.y, r.width - 150 * u, r.height), kv.Key, 14, Txt.Main, TextAnchor.MiddleLeft, Txt.Head);
                T(new Rect(r.xMax - 142 * u, r.y, 80 * u, r.height), Fmt.Num(kv.Value), 14, Txt.Value, TextAnchor.MiddleRight);
                T(new Rect(r.xMax - 56 * u, r.y, 48 * u, r.height), Fmt.Share(kv.Value / p.Taken), 13, Txt.Dim, TextAnchor.MiddleRight);
                if (hot)
                {
                    var t = new TipData { Title = kv.Key, Icon = Icons.Get(Ico.Hurt), IconTint = Hurt, Accent = Hurt };
                    t.Row(Fmt.Full(kv.Value), "Health Lost", Icons.Get(Ico.Hurt), Hurt);
                    t.Row(Fmt.Share(kv.Value / p.Taken), "Share of Damage Taken", Icons.Get(Ico.Hurt), Txt.Dim);
                    ShowTip(t, r);
                }
                y += 39;
            }
            if (list.Count > 12) T(R(1108, y + 2, 460, 16), "Not Shown: " + (list.Count - 12), 11, Txt.Faint, TextAnchor.MiddleRight);
        }

        // Health over the run, with the depths behind it and a line at a quarter health.
        private static void HealthGraph(RunStats p)
        {
            var run = D.Run;
            var c = Panel(R(24, 624, 1000, 262), "Health", "Hover the graph for the exact value");
            var plot = R(92, 668, 912, 168);
            int n = 0;
            for (int k = 0; k < D.K; k++) if (run.Samples[k].Hp >= 0) n++;
            if (n < 2) { T(R(44, 670, 1000, 30), "No health readings in this run.", 14, Txt.Dim); return; }
            Func<float, float> xOf = tt => plot.x + plot.width * tt / D.Dur;
            for (int j = 0; j < D.Stages.Count; j++)
            {
                var sg = D.Stages[j];
                float xa = xOf(sg.T0), xb = xOf(sg.T1);
                if (j % 2 == 1) Gfx.Fill(new Rect(xa, plot.y, xb - xa, plot.height), new Color(1f, 1f, 1f, 0.028f));
                if (j > 0) Gfx.Fill(new Rect(xa, plot.y, 1, plot.height), A(Gfx.Amber, 0.28f));
                T(new Rect(xa + 6 * u, plot.y + 2 * u, 120 * u, 16 * u), sg.Name, 11, A(Gfx.Amber, 0.8f), TextAnchor.MiddleLeft, Txt.Head);
            }
            for (int g = 0; g <= 4; g++)
            {
                float yy = Mathf.Round(plot.yMax - plot.height * g / 4f);
                Gfx.Fill(new Rect(plot.x, yy, plot.width, 1), new Color(1f, 1f, 1f, g == 0 ? 0.18f : g == 1 ? 0f : 0.06f));
                T(new Rect(plot.x - 60 * u, yy - 9 * u, 50 * u, 18 * u), (g * 25) + "%", 12, Txt.Faint, TextAnchor.MiddleRight);
            }
            float quarter = Mathf.Round(plot.yMax - plot.height * 0.25f);
            for (float x = plot.x; x < plot.xMax; x += 9 * u) Gfx.Fill(new Rect(x, quarter, Mathf.Min(5 * u, plot.xMax - x), 1), A(Hurt, 0.5f));

            int m = 0, step = Mathf.Max(1, Mathf.CeilToInt(D.K / Mathf.Max(8f, plot.width / 2f)));
            for (int k = 0; k < D.K && m < bufA.Length; k += step)
            {
                float hp = run.Samples[k].Hp;
                if (hp < 0) continue;
                bufA[m++] = new Vector2(xOf(D.T[k]), plot.yMax - plot.height * hp);
            }
            if (m > 1)
            {
                Gfx.Area(bufA, m, plot.yMax, A(Heal, 0.14f));
                Gfx.Lines(bufA, m, Heal, 2f * u);
            }
            if (p.LowHp < 1f)
            {
                var lo = new Vector2(xOf(p.LowHpAt), plot.yMax - plot.height * p.LowHp);
                Gfx.Disc(lo, 5f * u, PanelBg);
                Gfx.Disc(lo, 3.5f * u, Hurt);
            }
            AxisTicksFull(R(92, 842, 912, 16), xOf);

            if (Hot(plot))
            {
                float tt = Mathf.Clamp((mouse.x - plot.x) / plot.width * D.Dur, 0, D.Dur);
                int k = NearestK(tt);
                float hp = run.Samples[k].Hp;
                Gfx.Fill(new Rect(xOf(D.T[k]), plot.y, 1, plot.height), new Color(1f, 1f, 1f, 0.35f));
                var t = new TipData { Title = Fmt.Time(D.T[k]), Sub = "Depth " + (run.Samples[k].Depth + 1), Icon = Icons.Get(Ico.Health), IconTint = Heal };
                if (hp >= 0) t.Row(Fmt.Share(hp), "Health", Icons.Get(Ico.Health), hp < 0.25f ? Hurt : Heal);
                else t.Row("", "No reading here", null, Txt.Dim);
                ShowTip(t, new Rect(mouse.x, plot.y + 20 * u, 1, 1));
            }
        }

        // Gold and Nitra in the wallet over the run, read with the rest of the timeline. Each has its own small graph and
        // scale, since Gold runs far higher than Nitra. Spending happens in the shop between Depths, where the timeline
        // stops, so a drop at a Depth line is what the shop took.
        private static void WalletGraph()
        {
            var run = D.Run;
            Panel(R(1036, 624, 540, 262), "Gold and Nitra", "Hover the graph for the exact value");
            int n = 0, gMax = 0, nMax = 0;
            double gIn = 0, gOut = 0, nIn = 0, nOut = 0;
            Sample last = null;
            for (int k = 0; k < D.K; k++)
            {
                var sm = run.Samples[k];
                if (sm.Gold < 0) continue;
                n++;
                gMax = Mathf.Max(gMax, sm.Gold);
                nMax = Mathf.Max(nMax, sm.Nitra);
                if (last != null)
                {
                    int dg = sm.Gold - last.Gold, dn = sm.Nitra - last.Nitra;
                    if (dg > 0) gIn += dg; else gOut -= dg;
                    if (dn > 0) nIn += dn; else nOut -= dn;
                }
                last = sm;
            }
            if (n < 2)
            {
                T(R(1056, 668, 500, 20), "No Gold or Nitra readings in this run.", 14, Txt.Dim);
                T(R(1056, 690, 500, 20), "Runs saved before 0.5.14 do not have them.", 13, Txt.Faint);
                return;
            }
            var gp = R(1100, 668, 460, 66);
            var np = R(1100, 762, 460, 66);
            Func<float, float> xOf = tt => gp.x + gp.width * tt / D.Dur;
            for (int j = 0; j < D.Stages.Count; j++)
            {
                var sg = D.Stages[j];
                float xa = xOf(sg.T0), xb = xOf(sg.T1);
                if (j % 2 == 1) Gfx.Fill(new Rect(xa, gp.y, xb - xa, np.yMax - gp.y), new Color(1f, 1f, 1f, 0.028f));
                if (j > 0) Gfx.Fill(new Rect(xa, gp.y, 1, np.yMax - gp.y), A(Gfx.Amber, 0.28f));
            }
            double gTop = Nice(Math.Max(1, gMax)), nTop = Nice(Math.Max(1, nMax));
            MiniGraph(gp, true, gTop, GoldTint, "Gold", xOf);
            MiniGraph(np, false, nTop, NitraTint, "Nitra", xOf);
            AxisTicksFull(R(1100, 842, 460, 16), xOf);

            var area = new Rect(gp.x, gp.y, gp.width, np.yMax - gp.y);
            if (Hot(area))
            {
                float tt = Mathf.Clamp((mouse.x - gp.x) / gp.width * D.Dur, 0, D.Dur);
                int k = NearestK(tt);
                var sm = run.Samples[k];
                Gfx.Fill(new Rect(xOf(D.T[k]), area.y, 1, area.height), new Color(1f, 1f, 1f, 0.35f));
                var t = new TipData { Title = Fmt.Time(D.T[k]), Sub = "Depth " + (sm.Depth + 1), Icon = Icons.Get(Ico.Gold), IconTint = GoldTint, Accent = GoldTint };
                if (sm.Gold >= 0)
                {
                    t.Row(Fmt.Full(sm.Gold), "Gold", Icons.Get(Ico.Gold), GoldTint);
                    t.Row(Fmt.Full(sm.Nitra), "Nitra", Icons.Get(Ico.Nitra), NitraTint);
                }
                else t.Row("", "No reading here", null, Txt.Dim);
                t.Row(Fmt.Full(gIn), "Gold Collected in the Run", Icons.Get(Ico.Gold), Txt.Dim);
                t.Row(Fmt.Full(gOut), "Gold Spent in the Run", Icons.Get(Ico.Gold), Txt.Dim);
                t.Row(Fmt.Full(nIn), "Nitra Collected in the Run", Icons.Get(Ico.Nitra), Txt.Dim);
                t.Row(Fmt.Full(nOut), "Nitra Spent in the Run", Icons.Get(Ico.Nitra), Txt.Dim);
                t.Note = "Read every " + Settings.SampleSeconds.Value + " seconds with the rest of the timeline, so a pickup and a spend in between can cancel out.";
                ShowTip(t, new Rect(mouse.x, gp.y + 20 * u, 1, 1));
            }
        }

        // One of the two wallet graphs: its own scale from 0 to top, its name in its color at the top left.
        private static void MiniGraph(Rect plot, bool gold, double top, Color col, string name, Func<float, float> xOf)
        {
            var run = D.Run;
            Gfx.Fill(new Rect(plot.x, plot.yMax, plot.width, 1), new Color(1f, 1f, 1f, 0.18f));
            Gfx.Fill(new Rect(plot.x, plot.y, plot.width, 1), new Color(1f, 1f, 1f, 0.06f));
            T(new Rect(plot.x - 62 * u, plot.y - 9 * u, 54 * u, 18 * u), Fmt.Short(top), 12, Txt.Faint, TextAnchor.MiddleRight);
            T(new Rect(plot.x - 62 * u, plot.yMax - 9 * u, 54 * u, 18 * u), "0", 12, Txt.Faint, TextAnchor.MiddleRight);
            int m = 0, step = Mathf.Max(1, Mathf.CeilToInt(D.K / Mathf.Max(8f, plot.width / 2f)));
            for (int k = 0; k < D.K && m < bufA.Length; k += step)
            {
                var sm = run.Samples[k];
                int v = gold ? sm.Gold : sm.Nitra;
                if (v < 0) continue;
                bufA[m++] = new Vector2(xOf(D.T[k]), plot.yMax - plot.height * (float)(v / top));
            }
            if (m > 1)
            {
                Gfx.Area(bufA, m, plot.yMax, A(col, 0.14f));
                Gfx.Lines(bufA, m, col, 2f * u);
            }
            Icons.Draw(new Rect(plot.x + 6 * u, plot.y + 4 * u, 13 * u, 13 * u), gold ? Ico.Gold : Ico.Nitra, col);
            T(new Rect(plot.x + 23 * u, plot.y + 2 * u, 120 * u, 16 * u), name, 12, col, TextAnchor.MiddleLeft, Txt.Head);
        }

        // Time labels for a graph that always shows the whole run.
        private static void AxisTicksFull(Rect axis, Func<float, float> xOf)
        {
            float[] steps = { 15, 30, 60, 120, 300, 600, 900, 1800 };
            float step = steps[steps.Length - 1];
            foreach (var st in steps) if (D.Dur / st <= 8) { step = st; break; }
            for (float tt = 0; tt <= D.Dur; tt += step) T(new Rect(xOf(tt) - 30 * u, axis.y, 60 * u, axis.height), Fmt.Time(tt), 12, Txt.Faint, TextAnchor.MiddleCenter);
        }

        // ---- depth cards --------------------------------------------------------------------------------------

        private static void Depths()
        {
            var c = Panel(R(496, 642, 1080, 244), "Depths", "Damage mix, Threat and pickups for each Depth. Click one to zoom to it.");
            int n = D.Stages.Count;
            if (n == 0) return;
            float gap = 8f, cw = (1080f - 22f - gap * (n - 1)) / n;
            for (int j = 0; j < n; j++)
            {
                var sg = D.Stages[j];
                var r = R(507 + j * (cw + gap), 682, cw, 194);
                bool hot = Hot(r);
                Gfx.Fill(r, hot ? C(0x15222A) : RowBg);
                Gfx.Rim(r, hot ? A(Gfx.Amber, 0.7f) : new Color(1f, 1f, 1f, 0.05f), 1f);
                float x = r.x + 10 * u, w = r.width - 20 * u, y = r.y + 10 * u;
                Icons.Draw(new Rect(x, y + 2 * u, 13 * u, 13 * u), Ico.Depth, Gfx.Amber);
                T(new Rect(x + 18 * u, y, w * 0.5f, 18 * u), sg.Name, 13, Gfx.Amber, TextAnchor.MiddleLeft, Txt.Head);
                if (cw > 150) T(new Rect(x + w * 0.4f, y, w * 0.6f, 18 * u), sg.Time, 11, Txt.Faint, TextAnchor.MiddleRight);
                y += 24 * u;
                // "DPS:" in front of the number, the way the game's end screen labels its totals
                float kw = Txt.Width("DPS:", Txt.Body, Fs(12)), dw = Txt.Width(sg.DpsText, Txt.Head, Fs(26));
                T(new Rect(x, y + 6 * u, kw + 4, 24 * u), "DPS:", 12, Txt.Dim);
                T(new Rect(x + kw + 5 * u, y, dw + 4, 32 * u), sg.DpsText, 26, Color.white, TextAnchor.MiddleLeft, Txt.Head);
                if (cw > 170) T(new Rect(x + w * 0.45f, y + 6 * u, w * 0.55f, 24 * u), "Share: " + sg.Share, 12, Txt.Value, TextAnchor.MiddleRight);
                y += 38 * u;
                // damage type mix, a thin bar with gaps
                double sum = 0;
                for (int t = 0; t < 6; t++) sum += sg.Type[t];
                if (sum > 0)
                {
                    float bx = x;
                    int[] order = { 2, 0, 5, 3, 4, 1 };
                    foreach (int t in order)
                    {
                        float sw = (float)(w * sg.Type[t] / sum);
                        if (sw < 2) continue;
                        Gfx.Fill(new Rect(bx, y, sw - 2, 8 * u), Names.DamageColor[t]);
                        bx += sw;
                    }
                }
                y += 18 * u;
                // threat pips
                Icons.Draw(new Rect(x, y - 1 * u, 11 * u, 11 * u), Ico.Threat, Threat);
                float pw = Mathf.Min(6f * u, (w - 16 * u) / D.MaxThreat - 2 * u);
                for (int q = 0; q < D.MaxThreat; q++) Gfx.Fill(new Rect(x + 15 * u + q * (pw + 2 * u), y, pw, 9 * u), q < sg.Threat ? Threat : new Color(1f, 1f, 1f, 0.09f));
                y += 20 * u;
                // what was picked up here
                float lxx = x;
                int lootHot = -1;
                for (int q = 0; q < sg.Loot.Count; q++)
                {
                    var ev = sg.Loot[q];
                    var lr = new Rect(lxx, y, 24 * u, 24 * u);
                    if (lr.xMax > r.xMax - 6 * u) { lxx = x; y += 28 * u; lr = new Rect(lxx, y, 24 * u, 24 * u); }
                    if (lr.yMax > r.yMax - 4 * u) break;
                    bool lh = Hot(lr);
                    IconBox(lr, Icons.Get(KindIcon(ev.Kind)), KindColor(ev.Kind), lh, KindColor(ev.Kind));
                    if (lh) lootHot = q;
                    lxx += 28 * u;
                }
                if (lootHot >= 0)
                {
                    var ev = sg.Loot[lootHot];
                    var t = new TipData { Title = EvLabel(ev), Sub = (ev.Kind == "overclock" ? "Overclock" : EvKind(ev)) + " at " + Fmt.Time(ev.T), Icon = Icons.Get(KindIcon(ev.Kind)), IconTint = KindColor(ev.Kind), Accent = KindColor(ev.Kind) };
                    if (ev.Kind == "overclock") t.Row(EvDetail(ev), "Overclock", Icons.Get(Ico.Overclock), KindColor("overclock"));
                    ShowTip(t, r);
                }
                else if (hot) ShowTip(StageTip(sg), r);
                if (hot)
                {
                    spanNext = true; spanNextA = sg.T0; spanNextB = sg.T1;
                    if (Clicked(r)) { v0 = sg.T0; v1 = Mathf.Max(sg.T1, sg.T0 + 10f); }
                }
            }
        }

        // ---- Lanes ----------------------------------------------------------------------------------------------

        private const float LX = 348f, LW = 1100f, VX = 1460f;

        private static void Lanes()
        {
            var run = D.Run;
            Panel(R(24, 66, 1552, 820), "Timeline: One Lane per Source", null);
            if (D.K < 2) { T(R(44, 110, 1000, 30), "No timeline was saved for this run.", 15, Txt.Dim); return; }
            FilterTabs(1150, 70);
            T(R(1170, 70, 40, 24), "Show", 11, Gfx.Ink, TextAnchor.MiddleRight, Txt.Head);
            if (HeaderTab(R(1214, 70, 48, 24), "DPS", laneMetric == 0)) laneMetric = 0;
            if (HeaderTab(R(1266, 70, 56, 24), "Share", laneMetric == 1)) laneMetric = 1;
            T(R(1330, 70, 46, 24), "Scale", 11, Gfx.Ink, TextAnchor.MiddleRight, Txt.Head);
            if (HeaderTab(R(1380, 70, 66, 24), "Shared", laneScale == 0)) laneScale = 0;
            if (HeaderTab(R(1450, 70, 56, 24), "Own", laneScale == 1)) laneScale = 1;

            float view = Mathf.Max(0.01f, v1 - v0);
            var lanes = R(LX, 110, LW, 714);
            Func<float, float> xOf = t => lanes.x + lanes.width * (t - v0) / view;
            int i0 = Mathf.Max(0, NearestK(v0) - 1), i1 = Mathf.Min(D.K - 1, NearestK(v1) + 1);
            var hoverArea = R(LX, 164, LW, 660);
            if (wh != 0 && hoverArea.Contains(mouse)) Zoom(lanes);
            int hk = hoverArea.Contains(mouse) && D.K > 0 ? NearestK(v0 + view * (mouse.x - lanes.x) / lanes.width) : -1;

            // depth header and the bands through every lane
            T(R(36, 110, 300, 22), laneScale == 0 ? (laneMetric == 1 ? "Each lane shows its share of all DPS, 0 to 100%" : "Every lane uses the same scale") : "Each lane is scaled to its own peak", 12, Txt.Faint);
            for (int j = 0; j < D.Stages.Count; j++)
            {
                var sg = D.Stages[j];
                float xa = Mathf.Max(lanes.x, xOf(sg.T0)), xb = Mathf.Min(lanes.xMax, xOf(sg.T1));
                if (xb <= xa) continue;
                if (j % 2 == 1) Gfx.Fill(new Rect(xa, oy + 134 * u, xb - xa, 690 * u), new Color(1f, 1f, 1f, 0.022f));
                if (j > 0 && xOf(sg.T0) >= lanes.x) Gfx.Fill(new Rect(xOf(sg.T0), oy + 134 * u, 1, 690 * u), A(Gfx.Amber, 0.22f));
                var hr = new Rect(xa, oy + 110 * u, xb - xa - 2, 22 * u);
                bool hot = Hot(hr);
                Gfx.Fill(hr, hot ? C(0x2A2110) : (j % 2 == 1 ? C(0x132024) : RowBg));
                Gfx.Fill(new Rect(hr.x, hr.y, hr.width, 2 * u), A(Gfx.Amber, hot ? 1f : 0.45f));
                string label = hr.width > 140 * u ? sg.Name + "  ·  DPS: " + sg.DpsText : hr.width > 60 * u ? sg.Name : (sg.Depth + 1).ToString();
                if (hr.width > 24 * u)
                {
                    Icons.Draw(new Rect(hr.x + 6 * u, hr.y + 6 * u, 11 * u, 11 * u), Ico.Depth, Gfx.Amber);
                    T(new Rect(hr.x + 21 * u, hr.y + 1 * u, hr.width - 22 * u, hr.height), label, 11, Gfx.Amber, TextAnchor.MiddleLeft, Txt.Head);
                }
                if (hot)
                {
                    spanNext = true; spanNextA = sg.T0; spanNextB = sg.T1;
                    ShowTip(StageTip(sg), hr);
                    if (Clicked(hr)) { v0 = sg.T0; v1 = Mathf.Max(sg.T1, sg.T0 + 10f); }
                }
            }
            if (spanNow)
            {
                float xa = Mathf.Max(lanes.x, xOf(spanA)), xb = Mathf.Min(lanes.xMax, xOf(spanB));
                Gfx.Fill(new Rect(xa, oy + 134 * u, Mathf.Max(3, xb - xa), 690 * u), A(Gfx.Amber, 0.09f));
            }
            T(R(VX, 110, 104, 22), hk >= 0 ? "At " + Fmt.Time(D.T[hk]) : "Share", 12, Gfx.Amber, TextAnchor.MiddleRight, Txt.Head);
            AxisTicks(R(LX, 140, LW, 16), xOf, lanes);

            // event lanes
            EventLane(R(36, 164, 300, 26), R(LX, 164, LW, 26), "Objectives and Bosses", Ico.Boss, KindColor("boss"), ev => ev.Kind == "boss" || ev.Kind == "objective" || ev.Kind == "secondary" || ev.Kind == "pod", 15f, xOf);
            EventLane(R(36, 190, 300, 26), R(LX, 190, LW, 26), "Loadout", Ico.Weapon, KindColor("weapon"), ev => ev.Kind == "weapon" || ev.Kind == "artifact" || ev.Kind == "overclock" || ev.Kind == "damagetype", 15f, xOf);
            EventLane(R(36, 216, 300, 22), R(LX, 216, LW, 22), "Level Ups", Ico.Level, KindColor("level"), ev => ev.Kind == "level", 9f, xOf);

            // threat
            Icons.Draw(R(36, 248, 14, 14), Ico.Threat, Threat);
            T(R(56, 242, 280, 26), "Threat", 13, Txt.Main, TextAnchor.MiddleLeft, Txt.Head);
            ThreatSteps(R(LX, 243, LW, 24), i0, i1, xOf, 0.7f);
            T(R(VX, 242, 104, 26), hk >= 0 ? "Threat: " + run.Samples[hk].Threat : "Max Threat: " + run.MaxThreat, 13, Txt.Value, TextAnchor.MiddleRight);

            // source lanes
            int visible = 10;
            var labels = R(36, 272, 300, visible * 48);
            if (labels.Contains(mouse) && wh != 0) { laneTop = Mathf.Clamp(laneTop + (wh > 0 ? 1 : -1), 0, Mathf.Max(0, D.Order.Length - visible)); wh = 0; }
            laneTop = Mathf.Clamp(laneTop, 0, Mathf.Max(0, D.Order.Length - visible));
            double shared = 1;
            if (laneMetric == 1) shared = 100;
            else foreach (int i in D.Order) for (int k = i0; k <= i1; k++) shared = Math.Max(shared, D.Dps[i][k]);
            shared = laneMetric == 1 ? 100 : Nice(shared);
            int focus = Focus;
            for (int j = laneTop; j < D.Order.Length && j < laneTop + visible; j++)
            {
                int i = D.Order[j];
                var s = run.Sources[i];
                float y = 272 + (j - laneTop) * 48;
                var lr = R(36, y + 2, 300, 44);
                bool hot = Hot(lr), on = focus == i, dim = focus >= 0 && !on;
                Gfx.Fill(lr, on ? RowHot : (j % 2 == 1 ? C(0x0E191C) : PanelBg));
                if (on) Gfx.Fill(new Rect(lr.x, lr.y, 3 * u, lr.height), Gfx.Amber);
                if (pinned == i) Gfx.Rim(lr, Gfx.Amber, 1f);
                Chip(new Rect(lr.x + 8 * u, lr.y + 10 * u, 24 * u, 24 * u), s, D.Col[i]);
                T(new Rect(lr.x + 42 * u, lr.y + 3 * u, 190 * u, 20 * u), s.Name, 14, Txt.Main, TextAnchor.MiddleLeft, Txt.Head);
                T(new Rect(lr.x + 42 * u, lr.y + 23 * u, 210 * u, 16 * u), D.SubText[i], 11, Txt.Faint);
                T(new Rect(lr.xMax - 74 * u, lr.y, 66 * u, lr.height), D.TotalText[i], 14, Txt.Value, TextAnchor.MiddleRight);
                if (hot)
                {
                    focusNext = i;
                    ShowTip(SourceTip(i), lr);
                    if (Clicked(lr)) pinned = pinned == i ? -1 : i;
                }

                // the lane
                var lane = R(LX, y, LW, 48);
                double ymax = shared;
                int pk = i0;
                for (int k = i0; k <= i1; k++) if (LaneValue(i, k) > LaneValue(i, pk)) pk = k;
                if (laneScale == 1) ymax = Nice(Math.Max(1e-6, LaneValue(i, pk)));
                float H = 40 * u, baseY = lane.y + 44 * u;
                int step = Step(i0, i1, lane.width), n = 0;
                for (int k = i0; k <= i1 && n < bufA.Length - 1; k += step) bufA[n++] = new Vector2(Mathf.Clamp(xOf(D.T[k]), lane.x, lane.xMax), baseY - H * (float)(LaneValue(i, k) / ymax));
                var col = D.Col[i];
                float al = dim ? 0.3f : 1f;
                Gfx.Fill(new Rect(lane.x, baseY, lane.width, 1), new Color(1f, 1f, 1f, 0.08f));
                Gfx.Area(bufA, n, baseY, A(col, (on ? 0.22f : 0.12f) * al));
                Gfx.Lines(bufA, n, A(col, al), (on ? 2.5f : 2f) * u);
                float px = xOf(D.T[pk]), py = baseY - H * (float)(LaneValue(i, pk) / ymax);
                if (LaneValue(i, pk) > 0 && px >= lane.x && px <= lane.xMax)
                {
                    Gfx.Disc(new Vector2(px, py), 5f * u, A(PanelBg, al));
                    Gfx.Disc(new Vector2(px, py), 3.5f * u, A(col, al));
                    if (hk < 0 && !dim)
                    {
                        string pl = "Peak: " + LaneText(LaneValue(i, pk));
                        T(new Rect(Mathf.Min(px + 8 * u, lane.xMax - 70 * u), Mathf.Max(lane.y, py - 18 * u), 80 * u, 14 * u), pl, 11, Txt.Dim);
                    }
                }
                if (hk >= 0)
                {
                    float hy = baseY - H * (float)(LaneValue(i, hk) / ymax);
                    Gfx.Disc(new Vector2(xOf(D.T[hk]), hy), 4.5f * u, PanelBg);
                    Gfx.Disc(new Vector2(xOf(D.T[hk]), hy), 3.2f * u, col);
                }
                string val = hk >= 0 ? LaneText(LaneValue(i, hk)) : Fmt.Share(D.Total > 0 ? s.Total / D.Total : 0);
                T(R(VX, y, 104, 48), val, 14, hk >= 0 ? Color.white : Txt.Value, TextAnchor.MiddleRight, hk >= 0 ? Txt.Head : Txt.Body);
            }
            if (D.Order.Length > visible) T(R(36, 753, 300, 13), "Showing " + (laneTop + 1) + " to " + Mathf.Min(D.Order.Length, laneTop + visible) + " of " + D.Order.Length + ", mouse wheel over the names scrolls", 11, Txt.Faint);

            // all sources, stacked by damage type
            T(R(36, 770, 300, 20), Filtered ? "Shown Sources by Type" : "All Sources by Type", 14, Txt.Main, TextAnchor.MiddleLeft, Txt.Head);
            float kx = ox + 36 * u;
            for (int t = 0; t < 6; t++)
            {
                double has = 0;
                for (int k = 0; k < D.K; k++) has += D.TypeDps[t][k];
                if (has <= 0) continue;
                Gfx.Fill(new Rect(kx, oy + 800 * u, 8 * u, 8 * u), Names.DamageColor[t]);
                float w = Txt.Width(Names.Damage[t], Txt.Body, Fs(11));
                T(new Rect(kx + 11 * u, oy + 794 * u, w + 4, 20 * u), Names.Damage[t], 11, Txt.Dim);
                kx += w + 22 * u;
            }
            var tot = R(LX, 760, LW, 64);
            double tmax = 1;
            for (int k = i0; k <= i1; k++) tmax = Math.Max(tmax, D.DpsAll[k]);
            tmax = Nice(tmax);
            {
                int step = Step(i0, i1, tot.width), n = 0;
                for (int k = i0; k <= i1 && n < bufA.Length; k += step) { bufB[n] = new Vector2(Mathf.Clamp(xOf(D.T[k]), tot.x, tot.xMax), tot.yMax - 2 * u); n++; }
                var acc = new float[n];
                int[] stack = { 2, 0, 5, 3, 4, 1 };
                foreach (int t in stack)
                {
                    int m = 0;
                    float has = 0;
                    for (int k = i0; k <= i1 && m < n; k += step)
                    {
                        acc[m] += D.TypeDps[t][k];
                        has += D.TypeDps[t][k];
                        bufA[m] = new Vector2(bufB[m].x, tot.yMax - 2 * u - (tot.height - 6 * u) * (float)(acc[m] / tmax));
                        m++;
                    }
                    if (has <= 0) continue;
                    Gfx.Band(bufA, bufB, n, A(Names.DamageColor[t], 0.85f));
                    Gfx.Lines(bufA, n, PanelBg, 1.2f * u);
                    for (int q = 0; q < n; q++) bufB[q] = bufA[q];
                }
            }
            T(R(VX, 762, 104, 18), hk >= 0 ? "DPS Now:" : "Average DPS:", 11, Txt.Faint, TextAnchor.MiddleRight);
            T(R(VX, 780, 104, 30), hk >= 0 ? Fmt.Short(D.DpsAll[hk]) : Fmt.Num(run.Duration > 0 ? D.Total / run.Duration : 0), 14, hk >= 0 ? Color.white : Txt.Value, TextAnchor.MiddleRight, Txt.Head);

            // crosshair through every lane
            if (hk >= 0)
            {
                float hx = xOf(D.T[hk]);
                Gfx.Fill(new Rect(hx, oy + 134 * u, 1, 690 * u), new Color(1f, 1f, 1f, 0.55f));
                var b = new Rect(hx - 60 * u, oy + 826 * u, 120 * u, 20 * u);
                Gfx.Fill(b, Gfx.Amber);
                T(b, Fmt.Time(D.T[hk]) + "  ·  Depth " + (run.Samples[hk].Depth + 1), 11, Gfx.Ink, TextAnchor.MiddleCenter, Txt.Head);
            }
            else AxisTicks(R(LX, 828, LW, 16), xOf, lanes);
            T(R(44, 856, 1500, 16), "Every lane runs on the same clock, so a spike can be traced straight up to whatever caused it. Mouse wheel zooms and Home resets.", 11, Txt.Faint);
        }

        private static double LaneValue(int i, int k)
        {
            if (laneMetric == 0) return D.Dps[i][k];
            return D.DpsAll[k] > 0 ? D.Dps[i][k] / D.DpsAll[k] * 100.0 : 0;
        }

        private static string LaneText(double v) => laneMetric == 1 ? Mathf.RoundToInt((float)v) + "%" : Fmt.Short(v);

        private static void EventLane(Rect label, Rect track, string name, Ico icon, Color tint, Func<Ev, bool> keep, float gap, Func<float, float> xOf)
        {
            Icons.Draw(new Rect(label.x, label.y + (label.height - 14 * u) / 2, 14 * u, 14 * u), icon, tint);
            T(new Rect(label.x + 20 * u, label.y, label.width - 20 * u, label.height), name, 13, Txt.Main, TextAnchor.MiddleLeft, Txt.Head);
            Gfx.Fill(new Rect(track.x, track.yMax - 1, track.width, 1), new Color(1f, 1f, 1f, 0.05f));
            int total = 0;
            foreach (var ev in D.Evs) if (keep(ev)) total++;
            MakeClusters(D.Evs, keep, track.x, track.width, gap * u);
            bool small = track.height < 24 * u;
            float s = small ? 16 * u : 20 * u;
            for (int j = 0; j < clusters.Count; j++)
            {
                var cl = clusters[j];
                var r = new Rect(cl.X - s / 2, track.y + (track.height - s) / 2, s, s);
                bool hot = Hot(r);
                var ic = KindColor(cl.Top.Kind);
                if (cl.Top.Kind == "level")
                {
                    // level ups take the color of the weapon that leveled
                    string wn = EvLabel(cl.Top);
                    for (int q = 0; q < D.N; q++) if (D.Run.Sources[q].Name == wn) { ic = D.Col[q]; break; }
                    if (hot) Gfx.Fill(r, C(0x22343A));
                    float is_ = s * 0.8f;
                    Icons.Draw(new Rect(r.x + (s - is_) / 2, r.y + (s - is_) / 2, is_, is_), Ico.Level, ic);
                }
                else IconBox(r, Icons.Get(KindIcon(cl.Top.Kind)), ic, hot, ic);
                if (cl.Evs.Count > 1)
                {
                    string num = cl.Evs.Count.ToString();
                    var b = new Rect(r.xMax - 6 * u, r.y - 5 * u, Mathf.Max(11 * u, (num.Length * 6 + 5) * u), 11 * u);
                    Gfx.Fill(b, Gfx.Amber);
                    T(b, num, 8, Gfx.Ink, TextAnchor.MiddleCenter, Txt.Head);
                }
                if (hot) ShowTip(ClusterTip(cl), r);
            }
            T(new Rect(ox + VX * u, track.y, 104 * u, track.height), (name == "Loadout" ? "Picks: " : name == "Level Ups" ? "Level Ups: " : "Events: ") + total, 12, Txt.Faint, TextAnchor.MiddleRight);
        }
    }
}
