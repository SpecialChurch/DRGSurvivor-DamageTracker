// Author: Turtle-12
// Post run review, styled after the game's report screens. Only shown in the menu or on the end
// screen, so it costs nothing during a run. While it is open the game's own UI input is paused so
// clicks cannot reach the buttons behind it.
//
//   Click a source: inspect it          Click its colored box: hide or show its line
//   Hover a source: highlight its line and the milestones that mention it
//   Mouse wheel over the graph: zoom    Click the graph: pin a moment, click a stage: zoom to it
//   Left/Right: change run              Up/Down: change graph        1-9: toggle the nth source
//   Home: reset zoom                    Review key or Escape: close

using System;
using System.Collections.Generic;
using UnityEngine;
using EGameState = GameController.EGameState;

namespace DamageTracker
{
    internal static class Review
    {
        private struct Stage { public int Depth; public float T0, T1; public double Dmg; public int Threat; }
        private struct TipRow { public string Label, Value; public Color Swatch; public bool HasSwatch; }

        private sealed class Tip
        {
            public string Title, Sub, Foot;
            public Color Accent = new Color(0.96f, 0.64f, 0.12f);
            public Icon Icon;
            public readonly List<TipRow> Rows = new();

            public void Add(string label, string value) => Rows.Add(new TipRow { Label = label, Value = value });
            public void Add(string label, string value, Color swatch) => Rows.Add(new TipRow { Label = label, Value = value, Swatch = swatch, HasSwatch = true });
        }

        private static readonly string[] Metrics = { "Total Damage", "DPS (10 Second Window)", "Status Applied" };
        private static readonly TextStyles Styles = new();
        private static readonly bool[] Hidden = new bool[64];
        private static readonly List<Stage> Stages = new();
        private static Vector2[] pts = new Vector2[512];
        private static List<Run> runs = new();
        private static int idx, metric, sel = -1, pin = -1, listTop, hoverStage = -1, hoverSrc = -1, rowIndex;
        private static bool open, clicked, blocking, click, drawn;
        private static Vector2 clickPos, mouse, cp;
        private static float wheel, v0, v1;
        private static EGameState prev;
        private static string keyName = "";
        private static KeyCode key = KeyCode.F8;
        private static Run shown;
        private static int[] order = new int[0];
        private static UnityEngine.EventSystems.EventSystem blocked;
        private static Tip tip;
        private static Color[] lineCols = new Color[0];

        // One milestone on the timeline. Events within a moment of each other share a marker so their labels do not pile up.
        private sealed class Mark { public float T; public int Prio; public Color Col; public string Label; public readonly List<Ev> Evs = new(); }
        private static readonly List<Mark> Marks = new();
        private static readonly List<float> placedX = new();

        private static readonly Color Panelbg = new Color(0.03f, 0.05f, 0.06f, 0.96f);
        private static readonly Color Amber = new Color(0.96f, 0.64f, 0.12f);
        private static readonly Color Card = new Color(0.07f, 0.08f, 0.09f, 1f);
        private static readonly Color Zebra = new Color(1f, 1f, 1f, 0.035f);

        // ---- input ------------------------------------------------------------------------------

        public static void OnGUI()
        {
            var e = Event.current;
            bool menu = Tracker.State == EGameState.MENU || Tracker.State == EGameState.ENDSCREEN;
            if (Tracker.State != prev)
            {
                prev = Tracker.State;
                if (prev == EGameState.ENDSCREEN && Settings.AutoOpenReview.Value) Open();
            }
            if (e.type == EventType.KeyDown && Keys(e, menu)) e.Use();
            if (open && drawn && e.type == EventType.MouseDown && e.button == 0) { clicked = true; clickPos = e.mousePosition; e.Use(); }
            else if (open && drawn && e.type == EventType.ScrollWheel) { wheel += e.delta.y; e.Use(); }
            if (!menu) open = false;
            if (open && e.type == EventType.Repaint)
            {
                long t = Perf.T();
                if (Styles.Dirty()) Styles.Build();
                Draw();
                drawn = true;
                Perf.Add(Sec.ReviewDraw, t);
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

        // Disables the event system that was current when the review opened, and later enables that same one,
        // even if another has become current in between.
        private static void Block(bool on)
        {
            if (on == blocking) return;
            blocking = on;
            try
            {
                if (on)
                {
                    var es = UnityEngine.EventSystems.EventSystem.current;
                    if (es != null && es.enabled) { es.enabled = false; blocked = es; }
                    Tracker.LogOnce("evsys" + on, "Game UI input paused (event system " + (es != null ? "found" : "not found") + ")");
                }
                else
                {
                    if (blocked != null) blocked.enabled = true;
                    blocked = null;
                    var cur = UnityEngine.EventSystems.EventSystem.current;
                    if (cur != null && !cur.enabled) cur.enabled = true;
                    Tracker.LogOnce("evsys" + on, "Game UI input restored");
                }
            }
            catch (Exception ex) { blocked = null; Plugin.L.LogWarning("Could not change game UI input: " + ex.Message); }
        }

        private static void Open()
        {
            long t = Perf.T();
            runs = History.LoadAll();
            idx = 0;
            open = true;
            shown = null;
            Perf.Add(Sec.ReviewOpen, t);
        }

        private static bool Keys(Event e, bool menu)
        {
            if (keyName != Settings.ReviewKey.Value)
            {
                keyName = Settings.ReviewKey.Value;
                if (!Enum.TryParse(keyName, out key)) key = KeyCode.F8;
            }
            if (e.keyCode == key && menu)
            {
                if (open) open = false; else Open();
                return true;
            }
            if (!open) return false;
            switch (e.keyCode)
            {
                case KeyCode.Escape: open = false; return true;
                case KeyCode.LeftArrow: idx = Mathf.Min(idx + 1, runs.Count - 1); shown = null; return true;
                case KeyCode.RightArrow: idx = Mathf.Max(idx - 1, 0); shown = null; return true;
                case KeyCode.UpArrow: metric = (metric + Metrics.Length - 1) % Metrics.Length; return true;
                case KeyCode.DownArrow: metric = (metric + 1) % Metrics.Length; return true;
                case KeyCode.Home: v0 = v1 = 0; return true;
            }
            int n = (int)e.keyCode - (int)KeyCode.Alpha1;
            if (n >= 0 && n < 9 && n < order.Length && order[n] < Hidden.Length) { Hidden[order[n]] = !Hidden[order[n]]; return true; }
            return false;
        }

        private static bool hideShown = true;

        private static bool Used(SourceRec s) => !Settings.HideEmptySources.Value || s.Total > 0 || s.Stacks > 0;

        private static void Prepare(Run run)
        {
            shown = run;
            sel = pin = -1;
            listTop = 0;
            v0 = v1 = 0;
            var list = new List<int>();
            for (int i = 0; i < run.Sources.Count; i++) if (Used(run.Sources[i])) list.Add(i); // a source that did nothing is not listed
            order = list.ToArray();
            Array.Sort(order, (a, b) => run.Sources[b].Total.CompareTo(run.Sources[a].Total));
            Array.Clear(Hidden, 0, Hidden.Length);
            BuildLineColors(run);
            BuildMarks(run);

            Stages.Clear();
            var smp = run.Samples;
            int start = 0;
            for (int i = 1; i <= smp.Count; i++)
            {
                if (i < smp.Count && smp[i].Depth == smp[start].Depth) continue;
                var a = start > 0 ? smp[start - 1] : null;
                var b = smp[i - 1];
                Stages.Add(new Stage { Depth = smp[start].Depth, T0 = a != null ? a.T : 0f, T1 = b.T, Dmg = Sum(b) - (a != null ? Sum(a) : 0), Threat = b.Threat });
                start = i;
            }
        }

        // Sources of the same damage type would all draw in one color, so the biggest keeps it and the next ones
        // get lighter and darker variants. The box beside each source and its line use the same color.
        private static void BuildLineColors(Run run)
        {
            lineCols = new Color[run.Sources.Count];
            var byTotal = new List<int>();
            for (int i = 0; i < lineCols.Length; i++) byTotal.Add(i);
            byTotal.Sort((a, b) => run.Sources[b].Total.CompareTo(run.Sources[a].Total));
            var seen = new Dictionary<int, int>();
            foreach (int i in byTotal)
            {
                var c = run.Sources[i].Color;
                int rgb = (Mathf.RoundToInt(c.r * 255) << 16) | (Mathf.RoundToInt(c.g * 255) << 8) | Mathf.RoundToInt(c.b * 255);
                seen.TryGetValue(rgb, out int n);
                seen[rgb] = n + 1;
                Color v;
                switch (n)
                {
                    case 0: v = c; break;
                    case 1: v = Color.Lerp(c, Color.white, 0.50f); break;
                    case 2: v = Color.Lerp(c, Color.black, 0.40f); break;
                    case 3: v = Color.Lerp(c, Color.black, 0.65f); break;
                    default: v = Color.Lerp(c, Color.white, 0.78f); break;
                }
                v.a = 1f;
                lineCols[i] = v;
            }
        }

        private static Color LineColor(Run run, int s) => s >= 0 && s < lineCols.Length ? lineCols[s] : run.Sources[s].Color;

        private static int Prio(string kind)
        {
            switch (kind)
            {
                case "boss": case "objective": case "secondary": case "pod": case "stage": return 3;
                case "artifact": case "weapon": case "damagetype": return 2;
                case "overclock": case "threat": return 1;
                default: return 0;
            }
        }

        private static void BuildMarks(Run run)
        {
            Marks.Clear();
            foreach (var ev in run.Events)
            {
                if (!Milestone(ev)) continue;
                Mark m = Marks.Count > 0 ? Marks[Marks.Count - 1] : null;
                if (m == null || ev.T - m.T > 0.6f) { m = new Mark { T = ev.T, Prio = -1 }; Marks.Add(m); }
                m.Evs.Add(ev);
            }
            foreach (var m in Marks)
            {
                var sb = new System.Text.StringBuilder();
                foreach (var ev in m.Evs)
                {
                    int p = Prio(ev.Kind);
                    if (p > m.Prio) { m.Prio = p; m.Col = EventColor(ev); }
                    if (sb.Length > 0) sb.Append(", ");
                    sb.Append(EventLabel(ev));
                }
                m.Label = sb.ToString();
            }
        }

        // ---- layout helpers -----------------------------------------------------------------------

        private static bool Clicked(Rect r) => click && r.Contains(cp);

        private static Color A(Color c, float a) { c.a = a; return c; }

        private static bool Button(Rect r, string label, bool active)
        {
            var st = Styles;
            bool hover = r.Contains(mouse);
            if (active) Gfx.Gradient(r, 2, 1f);
            else Gfx.Fill(r, hover ? new Color(0.20f, 0.15f, 0.07f) : new Color(0.08f, 0.09f, 0.10f));
            Gfx.Fill(new Rect(r.x, r.y, r.width, 1), new Color(1f, 1f, 1f, active ? 0.35f : hover ? 0.18f : 0.08f));       // top highlight
            Gfx.Fill(new Rect(r.x, r.yMax - 2, r.width, 2), new Color(0f, 0f, 0f, active ? 0.30f : 0.45f));                // bottom shade
            Gfx.Rim(r, A(Amber, hover || active ? 0.95f : 0.35f), 1f);
            Gfx.Fill(new Rect(r.x, r.y, 4, 4), new Color(0.03f, 0.04f, 0.05f));                                            // cut corner
            GUI.Label(r, label, active ? st.CenK : st.Cen);
            return Clicked(r);
        }

        // Panel with the game's amber header bar. Returns the content area.
        private static Rect Panel(Rect r, string title)
        {
            var st = Styles;
            Gfx.Fill(new Rect(r.x + 3, r.y + 3, r.width, r.height), new Color(0f, 0f, 0f, 0.35f));
            Gfx.Fill(r, Panelbg);
            Gfx.Rim(r, A(Amber, 0.35f), 1f);
            float hh = Settings.HeaderSize.Value + 8;
            var bar = new Rect(r.x, r.y, r.width, hh);
            Gfx.Gradient(bar, 2, 1f);
            Gfx.Fill(new Rect(r.x, r.y, 10, 10), new Color(0.10f, 0.07f, 0.02f)); // the notch in the corner
            Gfx.Fill(new Rect(r.x, bar.yMax, r.width, 2), new Color(0f, 0f, 0f, 0.35f));
            GUI.Label(new Rect(r.x + 16, r.y, r.width - 24, hh), title, st.HeadK);
            return new Rect(r.x + 1, r.y + hh + 2, r.width - 2, r.height - hh - 3);
        }

        // Small boxed number: caption above, value below, colored edge on top.
        private static void KpiCard(Rect r, string caption, string value, Color accent)
        {
            var st = Styles;
            Gfx.Fill(r, Card);
            Gfx.Fill(new Rect(r.x, r.y, r.width, 2), accent);
            Gfx.Rim(r, new Color(1f, 1f, 1f, 0.06f), 1f);
            GUI.Label(new Rect(r.x + 8, r.y + 4, r.width - 12, 18), caption, st.ColL);
            st.Draw(new Rect(r.x + 6, r.y + 20, r.width - 12, r.height - 22), value, st.Num, st.NumD);
        }

        private static void ShowTip(Tip t) { if (tip == null) tip = t; }

        private static void DrawTip(Tip t, Vector2 at, Rect bounds)
        {
            var st = Styles;
            float lh = Settings.BodySize.Value + 5, w = 340, pad = 10;
            float head = lh + 12 + (t.Sub != null ? lh - 4 : 0);
            float h = head + t.Rows.Count * lh + (t.Foot != null ? lh + 4 : 0) + 6;
            float x = at.x + 20 + w > bounds.xMax ? at.x - 20 - w : at.x + 20;
            float y = Mathf.Clamp(at.y + 14, bounds.y, Mathf.Max(bounds.y, bounds.yMax - h));
            var r = new Rect(x, y, w, h);
            Gfx.Fill(new Rect(r.x + 4, r.y + 4, r.width, r.height), new Color(0f, 0f, 0f, 0.5f));
            Gfx.Fill(r, new Color(0.02f, 0.03f, 0.04f, 0.98f));
            Gfx.Rim(r, A(t.Accent, 0.9f), 1f);
            Gfx.Fill(new Rect(r.x, r.y, r.width, head), new Color(t.Accent.r * 0.25f, t.Accent.g * 0.25f, t.Accent.b * 0.25f, 1f));
            Gfx.Fill(new Rect(r.x, r.y, 4, r.height), t.Accent);
            Gfx.Fill(new Rect(r.x + 4, r.y + head, r.width - 4, 1), A(t.Accent, 0.6f));

            float tx = r.x + pad + 4;
            if (t.Icon != null && Settings.ShowReviewIcons.Value) { Icons.Draw(new Rect(tx, r.y + 6, lh + 2, lh + 2), t.Icon); tx += lh + 10; }
            GUI.Label(new Rect(tx, r.y + 4, r.xMax - tx - pad, lh + 4), t.Title, st.Head);
            if (t.Sub != null) GUI.Label(new Rect(tx, r.y + 6 + lh, r.xMax - tx - pad, lh - 4), t.Sub, st.ColL);

            float yy = r.y + head + 4;
            for (int i = 0; i < t.Rows.Count; i++)
            {
                var row = t.Rows[i];
                if (i % 2 == 0) Gfx.Fill(new Rect(r.x + 5, yy, r.width - 6, lh), Zebra);
                float lx = r.x + pad + 4;
                if (row.HasSwatch) { Gfx.Fill(new Rect(lx, yy + lh / 2 - 4, 8, 8), row.Swatch); lx += 14; }
                if (row.Value == null) GUI.Label(new Rect(lx, yy, r.xMax - lx - pad, lh), row.Label, st.Body);
                else
                {
                    GUI.Label(new Rect(lx, yy, w * 0.55f, lh), row.Label, st.Body);
                    st.Draw(new Rect(r.x + w * 0.45f, yy, w * 0.55f - pad, lh), row.Value, st.Num, st.NumD);
                }
                yy += lh;
            }
            if (t.Foot != null) GUI.Label(new Rect(r.x + pad + 4, yy + 2, w - 2 * pad, lh), t.Foot, st.ColL);
        }

        private static double Sum(Sample s)
        {
            double t = 0;
            for (int i = 0; i < s.Cum.Length; i++) t += s.Cum[i];
            return t;
        }

        // ---- drawing --------------------------------------------------------------------------------

        private static void Draw()
        {
            var st = Styles;
            mouse = Event.current.mousePosition;
            click = clicked;
            cp = clickPos;
            clicked = false;
            tip = null;
            hoverSrc = -1;
            float wh = wheel;
            wheel = 0;
            float W = Screen.width, H = Screen.height;
            Gfx.Fill(new Rect(0, 0, W, H), new Color(0.01f, 0.03f, 0.04f, 0.97f));

            float m = Mathf.Round(W * 0.02f), by = 10, bh = Mathf.Round(st.Big.fontSize * 1.4f);
            var dark = new Color(0.05f, 0.05f, 0.04f);
            Gfx.Stripes(new Rect(m, by, W * 0.22f, bh), Amber, dark);
            Gfx.Stripes(new Rect(W - m - W * 0.22f, by, W * 0.22f, bh), Amber, dark);
            st.Draw(new Rect(W * 0.25f, by, W * 0.5f, bh), "Run Review", st.Big, st.BigD);
            float y = by + bh + 8, ch = Settings.HeaderSize.Value + 10;

            if (Button(new Rect(W - m - 110, y, 110, ch), "Close", false)) open = false;
            if (runs.Count == 0)
            {
                st.Draw(new Rect(m, y + ch + 20, W - 2 * m, 30), "No saved runs yet. Finish a run and it will appear here.", st.Body, st.BodyD);
                return;
            }
            var run = runs[Mathf.Clamp(idx, 0, runs.Count - 1)];
            if (hideShown != Settings.HideEmptySources.Value) { hideShown = Settings.HideEmptySources.Value; shown = null; }
            if (shown != run) Prepare(run);

            float x = m;
            if (Button(new Rect(x, y, 44, ch), "<", false)) { idx = Mathf.Min(idx + 1, runs.Count - 1); shown = null; }
            x += 48;
            GUI.Label(new Rect(x, y, 120, ch), "Run " + (idx + 1) + " of " + runs.Count, st.Cen);
            x += 124;
            if (Button(new Rect(x, y, 44, ch), ">", false)) { idx = Mathf.Max(idx - 1, 0); shown = null; }
            x += 70;
            for (int i = 0; i < Metrics.Length; i++)
            {
                float bw = Mathf.Ceil(Metrics[i].Length * st.Cen.fontSize * 0.62f) + 34f;
                if (Button(new Rect(x, y, bw, ch), Metrics[i], metric == i)) metric = i;
                x += bw + 4f;
            }
            if (Button(new Rect(x + 16, y, 130, ch), "Reset Zoom", false)) v0 = v1 = 0;

            double dps = run.Duration > 0 ? run.Total / run.Duration : 0;
            st.Draw(new Rect(m, y + ch + 4, W - 2 * m, ch), run.Start.ToString("yyyy-MM-dd HH:mm") + "   " + Fmt.Time(run.Duration) + "   " + Fmt.Num(run.Total) +
                " total   " + Fmt.Num(dps) + " dps   max threat " + run.MaxThreat, st.Num, st.NumD);

            float top = y + ch * 2 + 12, contentH = H - top - 34, leftW = Mathf.Round((W - 2 * m) * 0.34f), gap = 10;
            float srcH = Mathf.Round(contentH * 0.52f), graphH = Mathf.Round(contentH * 0.70f);
            var srcRect = new Rect(m, top, leftW, srcH);
            var detRect = new Rect(m, top + srcH + gap, leftW, contentH - srcH - gap);
            var graphRect = new Rect(m + leftW + gap, top, W - 2 * m - leftW - gap, graphH);
            var stageRect = new Rect(graphRect.x, top + graphH + gap, graphRect.width, contentH - graphH - gap);

            if (srcRect.Contains(mouse) && wh != 0) { listTop = Mathf.Max(0, listTop + (wh > 0 ? 1 : -1)); wh = 0; }
            DrawStages(run, stageRect);
            DrawSources(run, srcRect);
            DrawGraph(run, graphRect, wh);
            DrawDetails(run, detRect);
            DrawHints(m, H - 28, W - 2 * m);
            if (tip != null) DrawTip(tip, mouse, new Rect(0, 0, W, H));
        }

        // Key caps and what they do.
        private static void DrawHints(float x, float y, float w)
        {
            var st = Styles;
            string[,] h =
            {
                { "Click", "inspect a source" }, { "Box", "hide its line" }, { "Hover", "highlight" }, { "Wheel", "zoom graph" },
                { "Click graph", "pin a moment" }, { "< >", "change run" }, { "Up Down", "change graph" }, { Settings.ReviewKey.Value, "close" }
            };
            float cw = st.ColL.fontSize * 0.55f, end = x + w;
            for (int i = 0; i < h.GetLength(0); i++)
            {
                string k = h[i, 0], d = h[i, 1];
                float kw = k.Length * cw + 12, dw = d.Length * cw + 10;
                if (x + kw + dw > end) break; // hints that would run off the screen are left out
                var cap = new Rect(x, y + 2, kw, 20);
                Gfx.Fill(cap, new Color(0.12f, 0.12f, 0.13f));
                Gfx.Rim(cap, A(Amber, 0.5f), 1f);
                GUI.Label(cap, k, st.Cen);
                GUI.Label(new Rect(x + kw + 4, y + 2, dw, 20), d, st.ColL);
                x += kw + dw + 14;
            }
        }

        private static void DrawSources(Run run, Rect panel)
        {
            var st = Styles;
            var c = Panel(panel, "Sources");
            float chh = 22, rh = Mathf.Max(26, Settings.BodySize.Value + 10);
            float right = c.xMax - 6;
            float cShare = 54, cDps = 84, cTotal = 96;
            GUI.Label(new Rect(right - cShare, c.y, cShare, chh), "Share", st.ColR);
            GUI.Label(new Rect(right - cShare - cDps, c.y, cDps, chh), "DPS", st.ColR);
            GUI.Label(new Rect(right - cShare - cDps - cTotal, c.y, cTotal, chh), "Total", st.ColR);
            GUI.Label(new Rect(c.x + 30, c.y, 100, chh), "Source", st.ColL);
            Gfx.Fill(new Rect(c.x + 4, c.y + chh - 1, c.width - 8, 1), A(Amber, 0.4f));

            float y = c.y + chh + 2;
            int visible = Mathf.Max(1, (int)((c.yMax - y) / (rh + 2)));
            listTop = Mathf.Clamp(listTop, 0, Mathf.Max(0, order.Length - visible));
            double top = order.Length > 0 ? Math.Max(1, run.Sources[order[0]].Total) : 1;
            for (int r = listTop; r < order.Length && r < listTop + visible; r++)
            {
                int src = order[r];
                var s = run.Sources[src];
                bool off = src < 64 && Hidden[src];
                var row = new Rect(c.x + 4, y, c.width - 8, rh);
                bool hover = row.Contains(mouse);
                Gfx.Fill(row, hover ? new Color(0.14f, 0.11f, 0.05f, 1f) : new Color(0.06f, 0.07f, 0.08f, 1f));
                var bar = new Rect(row.x, row.y, Mathf.Max(2f, row.width * (float)(s.Total / top)), row.height);
                Gfx.TypedBar(bar, s.Dmg, s.Type, s.Color, off ? 0.18f : 0.8f);
                if (src == sel) Gfx.Rim(row, Amber, 2f);
                else if (hover) Gfx.Rim(row, A(Amber, 0.6f), 1f);

                var box = new Rect(row.x + 6, y + rh / 2 - 7, 14, 14);
                var boxCol = LineColor(run, src);
                if (off) Gfx.Rim(box, boxCol, 2f); else Gfx.Fill(box, boxCol);
                float nx = row.x + 28;
                var icon = Hud.IconFor(s);
                if (icon != null && Settings.ShowReviewIcons.Value) { Icons.Draw(new Rect(nx, y + 3, rh - 6, rh - 6), icon); nx += rh - 2; }
                st.Draw(new Rect(nx, y, row.xMax - nx - cShare - cDps - cTotal - 10, rh), s.Name, st.Body, st.BodyD);
                double pct = run.Total > 0 ? s.Total * 100 / run.Total : 0;
                st.Draw(new Rect(right - cShare, y, cShare, rh), Fmt.Pct(pct), st.Num, st.NumD);
                st.Draw(new Rect(right - cShare - cDps, y, cDps, rh), Fmt.Num(s.Dps), st.Num, st.NumD);
                st.Draw(new Rect(right - cShare - cDps - cTotal, y, cTotal, rh), Fmt.Num(s.Total), st.Num, st.NumD);

                if (Clicked(box)) { if (src < 64) Hidden[src] = !Hidden[src]; }
                else if (Clicked(row)) sel = sel == src ? -1 : src;
                if (hover) { hoverSrc = src; ShowTip(SourceTip(run, s)); }
                y += rh + 2;
            }
            if (order.Length > visible)
                GUI.Label(new Rect(c.x, c.yMax - 18, c.width - 8, 18), (listTop + 1) + "-" + Mathf.Min(order.Length, listTop + visible) + " of " + order.Length + "  (wheel scrolls)", st.ColR);
        }

        private static string KindName(SourceRec s)
        {
            switch (s.Kind)
            {
                case Kind.Weapon: return "Weapon";
                case Kind.Dot: return "Damage over time";
                case Kind.Hazard: return "Hazard";
                case Kind.Untracked: return "Not attributed";
                case Kind.Direct: return "Direct";
                case Kind.Artifact: return "Artifact";
            }
            return "";
        }

        private static Tip SourceTip(Run run, SourceRec s)
        {
            var t = new Tip { Title = s.Name, Accent = s.Color, Icon = Hud.IconFor(s) };
            t.Sub = KindName(s) + (s.Type >= 0 ? "  -  " + Names.Damage[s.Type] : "");
            t.Add("Total", Fmt.Full(s.Total));
            t.Add("Share of run", Fmt.Pct(run.Total > 0 ? s.Total * 100 / run.Total : 0));
            t.Add("DPS (average)", Fmt.Num(s.Dps));
            double mix = 0;
            for (int k = 0; k < 6; k++) mix += s.Dmg[k];
            if (mix > 0)
                for (int k = 0; k < 6; k++)
                    if (s.Dmg[k] / mix >= 0.01) t.Add(Names.Damage[k] + " damage", Fmt.Pct(s.Dmg[k] * 100 / mix), Names.DamageColor[k]);
            if (s.Hits > 0)
            {
                t.Add("Crit rate", Fmt.Pct(s.Crits * 100.0 / s.Hits));
                t.Add("Super crit rate", Fmt.Pct(s.Supers * 100.0 / s.Hits));
            }
            if (s.Stacks > 0) t.Add("Status applied", Fmt.Full(s.Stacks));
            t.Foot = "Click for details";
            return t;
        }

        private static bool Live(Run run, int s) => metric == 2 || (s < run.Sources.Count && Used(run.Sources[s]));

        private static double Value(Run run, int i, int series, int window)
        {
            var s = run.Samples[i];
            if (metric == 2) return s.Stat[series + 1];
            double now = series < s.Cum.Length ? s.Cum[series] : 0;
            if (metric == 0) return now;
            int j = Mathf.Max(0, i - window);
            var p = run.Samples[j];
            double before = series < p.Cum.Length ? p.Cum[series] : 0;
            float dt = s.T - p.T;
            return dt > 0.1f ? (now - before) / dt : 0;
        }

        private static bool Visible(Run run, int series)
        {
            if (metric == 2) return run.StatusGlobal[series + 1] > 0;
            return Live(run, series) && (series >= 64 || !Hidden[series]);
        }

        private static Color SeriesColor(Run run, int series) => metric == 2 ? Names.StatusColor[series + 1] : LineColor(run, series);

        private static string SeriesName(Run run, int series) => metric == 2 ? Names.Status[series + 1] : run.Sources[series].Name;

        // Every tracked event is a milestone. The one exception is "upgrade", saved by runs before 0.4.0: each one is an
        // exact copy of a level up at the same moment for the same weapon, so the level up marker already shows it.
        private static bool Milestone(Ev ev) => ev.Kind != "upgrade";

        private static readonly Color StageCol = new Color(0.96f, 0.64f, 0.12f), ThreatCol = new Color(1f, 0.42f, 0.22f);

        private static Color EventColor(Ev ev)
        {
            switch (ev.Kind)
            {
                case "stage": return StageCol;
                case "threat": return ThreatCol;
                case "damagetype":
                {
                    // "Carrier Drone: Fire to Electrical" takes the color of the type it changed to
                    string t = ev.Text ?? "";
                    for (int i = 0; i < Names.Damage.Length; i++) if (t.EndsWith(" to " + Names.Damage[i], StringComparison.Ordinal)) return Names.DamageColor[i];
                    return new Color(0.5f, 0.9f, 1f);
                }
                case "weapon": return new Color(1f, 0.85f, 0.2f);
                case "artifact": return new Color(0.8f, 0.5f, 1f);
                case "overclock": return new Color(1f, 0.55f, 0.2f);
                case "objective": return new Color(0.45f, 1f, 0.55f);
                case "secondary": return new Color(0.35f, 0.85f, 0.75f);
                case "boss": return new Color(1f, 0.3f, 0.3f);
                case "pod": return new Color(1f, 1f, 1f);
                default: return new Color(0.5f, 0.9f, 1f);
            }
        }

        // The words shown beside a milestone line.
        private static string EventLabel(Ev ev)
        {
            string t = ev.Text ?? "";
            if (ev.Kind == "weapon" && t.StartsWith("New weapon: ")) return "+ " + t.Substring(12);
            if (ev.Kind == "artifact" && t.StartsWith("Artifact: ")) return t.Substring(10);
            if (ev.Kind == "level")
            {
                int k = t.LastIndexOf(" level ");
                if (k > 0) return t.Substring(0, k) + " Lv " + t.Substring(k + 7);
            }
            if (ev.Kind == "overclock") { int k = t.IndexOf(" overclock: "); if (k > 0) return t.Substring(0, k) + " OC"; }
            if (ev.Kind == "stage" && t.StartsWith("Stage ")) return "Depth " + t.Substring(6);
            if (ev.Kind == "damagetype")
            {
                int c = t.IndexOf(": "), k = t.LastIndexOf(" to ");
                if (c > 0 && k > c) return t.Substring(0, c) + " now " + t.Substring(k + 4);
            }
            return t;
        }

        private static bool Mentions(Ev ev, SourceRec s) => ev.Text != null && s != null && ev.Text.IndexOf(s.Name, StringComparison.Ordinal) >= 0;

        private static void DrawGraph(Run run, Rect panel, float wh)
        {
            var st = Styles;
            var c = Panel(panel, Metrics[metric]);
            var smp = run.Samples;
            if (smp.Count < 2) { st.Draw(c, "Not enough samples in this run", st.Body, st.BodyD); return; }

            float tMax = smp[smp.Count - 1].T, interval = Mathf.Max(0.5f, smp[1].T - smp[0].T);
            int window = Mathf.Max(1, Mathf.RoundToInt(10f / interval));
            if (v1 <= v0 || v1 > tMax + 0.01f) { v0 = 0; v1 = tMax; }
            float strip = Mathf.Clamp(c.height * 0.30f, 90f, 170f);
            var plot = new Rect(c.x + 72, c.y + strip + 4, c.width - 92, c.height - strip - 34);

            if (wh != 0 && plot.Contains(mouse))
            {
                float t = Mathf.Lerp(v0, v1, (mouse.x - plot.x) / plot.width), a = (t - v0) / (v1 - v0);
                float span = Mathf.Clamp((v1 - v0) * (wh > 0 ? 1.25f : 0.8f), Mathf.Min(10f, tMax), tMax);
                v0 = Mathf.Clamp(t - span * a, 0, tMax - span);
                v1 = v0 + span;
            }
            float view = v1 - v0;

            int i0 = Mathf.Max(0, Mathf.FloorToInt((v0 - smp[0].T) / interval) - 1), i1 = Mathf.Min(smp.Count - 1, Mathf.CeilToInt((v1 - smp[0].T) / interval) + 1);
            int n = metric == 2 ? Names.StatusEnd - 1 : run.Sources.Count;
            double yMax = 1;
            for (int i = i0; i <= i1; i++)
                for (int s = 0; s < n; s++)
                    if (Visible(run, s)) yMax = Math.Max(yMax, Value(run, i, s, window));

            int focus = metric == 2 ? -1 : hoverSrc >= 0 ? hoverSrc : sel;
            var focusSrc = focus >= 0 && focus < run.Sources.Count ? run.Sources[focus] : null;

            // grid and axis labels
            for (int t = 0; t <= 4; t++)
            {
                float yy = plot.yMax - plot.height * t / 4f;
                Gfx.Fill(new Rect(plot.x, yy, plot.width, 1), new Color(1f, 1f, 1f, 0.10f));
                GUI.Label(new Rect(c.x + 2, yy - 10, 66, 20), Fmt.Num(yMax * t / 4), st.ColR);
            }
            for (int t = 0; t <= 5; t++)
            {
                float xx = plot.x + plot.width * t / 5f;
                GUI.Label(new Rect(Mathf.Min(xx - 34, c.xMax - 68), plot.yMax + 4, 68, 20), Fmt.Time(v0 + view * t / 5f), st.Cen);
            }

            // stage bands and dividers
            for (int k = 0; k < Stages.Count; k++)
            {
                var sg = Stages[k];
                float xa = plot.x + plot.width * (sg.T0 - v0) / view, xb = plot.x + plot.width * (sg.T1 - v0) / view;
                if (k == hoverStage)
                {
                    float ca = Mathf.Max(plot.x, xa), cb = Mathf.Min(plot.xMax, xb);
                    if (cb > ca) Gfx.Fill(new Rect(ca, plot.y, cb - ca, plot.height), A(Amber, 0.12f));
                }
                if (xa < plot.x || xa > plot.xMax) continue;
                if (k > 0) Gfx.Fill(new Rect(xa, plot.y, 1, plot.height), new Color(1f, 1f, 1f, 0.28f));
            }

            // Milestones: a thin line from the label strip down through the plot. Boss, objective and drop pod lines are
            // stronger than level ups, so the busy stretches stay readable. Labels are placed by importance and a label
            // is skipped when it would sit on top of one already placed.
            var stripRect = new Rect(plot.x, c.y + 2, plot.width, strip - 22);
            float labelH = st.ColL.fontSize + 5;
            float labelLen = stripRect.height - 12f;
            int maxChars = Mathf.Max(6, (int)(labelLen / (st.ColL.fontSize * 0.60f)));
            float bandTop = plot.y - 25f; // stage tags live between the label strip and the plot, so lines skip that band
            bool onMarker = false;
            Tip evTip = null;
            foreach (var m in Marks)
            {
                if (m.T < v0 || m.T > v1) continue;
                float xx = plot.x + plot.width * (m.T - v0) / view;
                bool match = false;
                if (focusSrc != null) foreach (var ev in m.Evs) if (Mentions(ev, focusSrc)) { match = true; break; }
                float alpha = m.Prio >= 3 ? 0.55f : m.Prio == 2 ? 0.34f : m.Prio == 1 ? 0.24f : 0.13f;
                if (focusSrc != null) alpha = match ? 0.95f : alpha * 0.3f;
                float lw = match ? 2f : m.Prio >= 3 ? 1.5f : 1f;
                Gfx.Fill(new Rect(xx - lw * 0.5f, stripRect.yMax, lw, Mathf.Max(1f, bandTop - stripRect.yMax)), A(m.Col, alpha));
                Gfx.Fill(new Rect(xx - lw * 0.5f, plot.y, lw, plot.yMax - plot.y), A(m.Col, alpha));
                Gfx.Fill(new Rect(xx - 2.5f, stripRect.yMax - 2.5f, 5, 5), A(m.Col, Mathf.Min(1f, alpha + 0.4f)));

                if (Mathf.Abs(mouse.x - xx) < 5f && mouse.y > stripRect.y && mouse.y < plot.y + 8)
                {
                    onMarker = true;
                    if (evTip == null)
                    {
                        evTip = new Tip { Title = Fmt.Time(m.T), Sub = "Milestone", Accent = m.Col };
                        foreach (var ev in m.Evs) evTip.Add(ev.Text, null);
                    }
                    if (click && Mathf.Abs(cp.x - xx) < 5f) pin = Mathf.Clamp(Mathf.RoundToInt((m.T - smp[0].T) / interval), 0, smp.Count - 1);
                }
            }
            if (evTip != null) ShowTip(evTip);

            placedX.Clear();
            for (int level = 4; level >= 0; level--)
            {
                foreach (var m in Marks)
                {
                    if (m.T < v0 || m.T > v1) continue;
                    bool match = false;
                    if (focusSrc != null) foreach (var ev in m.Evs) if (Mentions(ev, focusSrc)) { match = true; break; }
                    if ((match ? 4 : m.Prio) != level) continue;
                    float xx = plot.x + plot.width * (m.T - v0) / view;
                    bool free = true;
                    for (int q = 0; q < placedX.Count; q++) if (Mathf.Abs(placedX[q] - xx) < labelH) { free = false; break; }
                    if (!free) continue;
                    placedX.Add(xx);
                    string text = m.Label.Length > maxChars ? m.Label.Substring(0, maxChars - 2) + ".." : m.Label;
                    var saved = GUI.matrix;
                    float py = stripRect.yMax - 8f;
                    GUIUtility.RotateAroundPivot(-90f, new Vector2(xx, py));
                    var old = GUI.color;
                    GUI.color = new Color(1f, 1f, 1f, focusSrc != null && !match ? 0.3f : 1f);
                    GUI.Label(new Rect(xx, py - labelH * 0.5f, labelLen, labelH), text, st.ColL);
                    GUI.color = old;
                    GUI.matrix = saved;
                }
            }

            // Stage names sit above the plot on a dark tag, so the milestone lines do not run through the text.
            for (int k = 0; k < Stages.Count; k++)
            {
                var sg = Stages[k];
                float xa = plot.x + plot.width * (sg.T0 - v0) / view;
                if (xa < plot.x - 1 || xa > plot.xMax) continue;
                var label = new Rect(xa + 3, plot.y - 22, 84, 19);
                Gfx.Fill(label, new Color(0.03f, 0.05f, 0.06f, 0.92f));
                Gfx.Rim(label, A(Amber, k == hoverStage ? 0.9f : 0.35f), 1f);
                GUI.Label(label, "Depth " + (sg.Depth + 1), st.Cen);
                if (Clicked(label)) { v0 = sg.T0; v1 = Mathf.Max(sg.T1, sg.T0 + 10f); }
            }

            // lines
            if (pts.Length < i1 - i0 + 2) pts = new Vector2[(i1 - i0 + 2) * 2];
            for (int s = 0; s < n; s++)
            {
                if (!Visible(run, s)) continue;
                var col = SeriesColor(run, s);
                bool isFocus = metric != 2 && s == focus;
                if (metric != 2 && focus >= 0 && !isFocus) col.a = 0.28f;
                int count = 0;
                for (int i = i0; i <= i1; i++)
                {
                    float px = Mathf.Clamp(plot.x + plot.width * (smp[i].T - v0) / view, plot.x, plot.xMax);
                    pts[count++] = new Vector2(px, plot.yMax - plot.height * (float)(Value(run, i, s, window) / yMax));
                }
                Gfx.Lines(pts, count, col, isFocus ? 4f : 2f);
            }

            // pin and hover
            if (pin >= smp.Count) pin = -1;
            if (pin >= 0)
            {
                float xx = plot.x + plot.width * (smp[pin].T - v0) / view;
                if (xx >= plot.x && xx <= plot.xMax) Gfx.Fill(new Rect(xx - 1, plot.y, 2, plot.height), Amber);
            }
            if (plot.Contains(mouse) && !onMarker)
            {
                int i = Mathf.Clamp(Mathf.RoundToInt((v0 + view * (mouse.x - plot.x) / plot.width - smp[0].T) / interval), 0, smp.Count - 1);
                float xx = plot.x + plot.width * (smp[i].T - v0) / view;
                Gfx.Fill(new Rect(xx, plot.y, 1, plot.height), new Color(1f, 1f, 1f, 0.6f));
                ShowTip(MomentTip(run, i, window, false));
                if (Clicked(plot)) pin = pin == i ? -1 : i;
            }
            if (pin >= 0)
            {
                var pt = MomentTip(run, pin, window, true);
                DrawTip(pt, new Vector2(plot.x + 20, plot.y + 20), new Rect(plot.x, plot.y, plot.width, plot.height));
            }
        }

        private static Tip MomentTip(Run run, int i, int window, bool pinned)
        {
            var s = run.Samples[i];
            var t = new Tip { Title = (pinned ? "Pinned  " : "") + Fmt.Time(s.T), Sub = "Depth " + (s.Depth + 1) + "   Threat " + s.Threat };
            var vals = new List<KeyValuePair<double, int>>();
            int n = metric == 2 ? Names.StatusEnd - 1 : run.Sources.Count;
            for (int k = 0; k < n; k++)
            {
                if (!Visible(run, k)) continue;
                double v = Value(run, i, k, window);
                if (v > 0) vals.Add(new KeyValuePair<double, int>(v, k));
            }
            vals.Sort((a, b) => b.Key.CompareTo(a.Key));
            for (int k = 0; k < Mathf.Min(9, vals.Count); k++) t.Add(SeriesName(run, vals[k].Value), Fmt.Num(vals[k].Key), SeriesColor(run, vals[k].Value));
            if (vals.Count == 0) t.Add("Nothing happening", null);
            return t;
        }

        private static void DrawStages(Run run, Rect panel)
        {
            var st = Styles;
            var c = Panel(panel, "Stages");
            hoverStage = -1;
            float rh = Mathf.Max(24, Settings.BodySize.Value + 8), x = c.x + 8, w = c.width - 16;
            float[] col = { 0f, 0.16f, 0.40f, 0.62f, 0.82f };
            string[] head = { "Stage", "Time", "Damage", "DPS", "Threat" };
            for (int k = 0; k < head.Length; k++) GUI.Label(new Rect(x + w * col[k], c.y, w * 0.2f, 22), head[k], st.ColL);
            Gfx.Fill(new Rect(c.x + 4, c.y + 21, c.width - 8, 1), A(Amber, 0.4f));
            float y = c.y + 24;
            for (int k = 0; k < Stages.Count && y + rh <= c.yMax; k++)
            {
                var sg = Stages[k];
                var row = new Rect(c.x + 4, y, c.width - 8, rh);
                bool hover = row.Contains(mouse);
                Gfx.Fill(row, hover ? new Color(0.14f, 0.11f, 0.05f) : new Color(0.06f, 0.07f, 0.08f));
                if (hover) { hoverStage = k; Gfx.Rim(row, A(Amber, 0.6f), 1f); }
                float dt = Mathf.Max(1f, sg.T1 - sg.T0);
                st.Draw(new Rect(x + w * col[0], y, w * 0.16f, rh), "Stage " + (sg.Depth + 1), st.Body, st.BodyD);
                GUI.Label(new Rect(x + w * col[1], y, w * 0.24f, rh), Fmt.Time(sg.T0) + " - " + Fmt.Time(sg.T1), Styles.Body);
                GUI.Label(new Rect(x + w * col[2], y, w * 0.2f, rh), Fmt.Num(sg.Dmg), Styles.Body);
                GUI.Label(new Rect(x + w * col[3], y, w * 0.2f, rh), Fmt.Num(sg.Dmg / dt), Styles.Body);
                GUI.Label(new Rect(x + w * col[4], y, w * 0.18f, rh), sg.Threat.ToString(), Styles.Body);
                if (Clicked(row)) { v0 = sg.T0; v1 = Mathf.Max(sg.T1, sg.T0 + 10f); }
                y += rh + 2;
            }
        }

        private static void DrawDetails(Run run, Rect panel)
        {
            var st = Styles;
            bool one = sel >= 0 && sel < run.Sources.Count;
            var c = Panel(panel, one ? "Details" : "Run Summary");
            float x = c.x + 10, y = c.y + 6, w = c.width - 20, lh = Settings.BodySize.Value + 6;
            float limit = c.yMax - lh;
            rowIndex = 0;
            float cardH = Mathf.Max(46, Settings.NumberSize.Value + 28), cw = (w - 12) / 3f;

            if (!one)
            {
                double avg = run.Duration > 0 ? run.Total / run.Duration : 0;
                KpiCard(new Rect(x, y, cw, cardH), "Total Damage", Fmt.Num(run.Total), Names.DamageColor[2]);
                KpiCard(new Rect(x + cw + 6, y, cw, cardH), "Average DPS", Fmt.Num(avg), Names.DamageColor[0]);
                KpiCard(new Rect(x + 2 * (cw + 6), y, cw, cardH), "Duration", Fmt.Time(run.Duration), Names.DamageColor[1]);
                y += cardH + 8;
                if (run.Rolls > 0)
                {
                    Row(ref y, x, w, lh, "Crit rate", Fmt.Pct(run.Crits * 100.0 / run.Rolls) + "  (base chance " + Fmt.Pct(run.ChanceSum * 100.0 / run.Rolls) + ")", limit);
                    Row(ref y, x, w, lh, "Super crit rate", Fmt.Pct(run.Supers * 100.0 / run.Rolls), limit);
                }
                Row(ref y, x, w, lh, "Total damage (exact)", Fmt.Full(run.Total), limit);
                bool any = false;
                for (int k = 1; k < Names.StatusEnd; k++) if (run.StatusGlobal[k] > 0) any = true;
                if (any && y < limit) { GUI.Label(new Rect(x, y + 4, w, lh), "Status Applied", st.ColL); y += lh + 2; }
                for (int k = 1; k < Names.StatusEnd; k++)
                    if (run.StatusGlobal[k] > 0) StatusBar(ref y, x, w, lh, k, run.StatusGlobal[k], run.StatusGlobal, limit);
                if (run.Frozen > 0)
                {
                    string rate = run.Duration > 0 ? "  (" + (run.Frozen / run.Duration).ToString("0.00", System.Globalization.CultureInfo.InvariantCulture) + " per second)" : "";
                    Row(ref y, x, w, lh, "Enemies frozen", Fmt.Full(run.Frozen) + rate, limit);
                }
                if (run.Spread[4] > 0 || run.Spread[5] > 0)
                    Row(ref y, x, w, lh, "Spread to nearby", "Electrocute " + Fmt.Num(run.Spread[4]) + "   Corrode " + Fmt.Num(run.Spread[5]), limit);
                if (y < limit) GUI.Label(new Rect(x, y + 6, w, lh), "Click a source to inspect it.", st.ColL);
                return;
            }

            var s = run.Sources[sel];
            float ih = lh + 8;
            var icon = Hud.IconFor(s);
            Gfx.Fill(new Rect(x, y, 4, ih), s.Color);
            float nx = x + 10;
            if (icon != null && Settings.ShowReviewIcons.Value) { Icons.Draw(new Rect(nx, y + 2, ih - 4, ih - 4), icon); nx += ih + 2; }
            GUI.Label(new Rect(nx, y, w - nx + x - ih - 4, ih), s.Name, st.Head);
            var ti = Icons.Type(s.Type);
            if (ti != null && Settings.ShowReviewIcons.Value) Icons.Draw(new Rect(x + w - ih, y + 2, ih - 4, ih - 4), ti);
            y += ih + 4;
            GUI.Label(new Rect(x, y, w, lh - 2), KindName(s) + (s.Type >= 0 ? "  -  " + Names.Damage[s.Type] + " damage" : ""), st.ColL);
            y += lh;

            KpiCard(new Rect(x, y, cw, cardH), "Total", Fmt.Num(s.Total), s.Color);
            KpiCard(new Rect(x + cw + 6, y, cw, cardH), "Share", Fmt.Pct(run.Total > 0 ? s.Total * 100 / run.Total : 0), s.Color);
            KpiCard(new Rect(x + 2 * (cw + 6), y, cw, cardH), "Average DPS", Fmt.Num(s.Dps), s.Color);
            y += cardH + 8;

            var smp = run.Samples;
            float interval = smp.Count > 1 ? Mathf.Max(0.5f, smp[1].T - smp[0].T) : 2f;
            int window = Mathf.Max(1, Mathf.RoundToInt(10f / interval));
            float first = -1, peakT = 0;
            double peak = 0;
            for (int i = 0; i < smp.Count; i++)
            {
                double now = sel < smp[i].Cum.Length ? smp[i].Cum[sel] : 0;
                if (first < 0 && now > 0) first = smp[i].T;
                int j = Mathf.Max(0, i - window);
                double before = sel < smp[j].Cum.Length ? smp[j].Cum[sel] : 0;
                float dt = smp[i].T - smp[j].T;
                if (dt > 0.1f && (now - before) / dt > peak) { peak = (now - before) / dt; peakT = smp[i].T; }
            }
            Row(ref y, x, w, lh, "Total damage (exact)", Fmt.Full(s.Total), limit);
            if (first >= 0) Row(ref y, x, w, lh, "First damage", Fmt.Time(first), limit);
            if (peak > 0) Row(ref y, x, w, lh, "Peak DPS (10 s)", Fmt.Num(peak) + "  at " + Fmt.Time(peakT), limit);
            if (s.Hits > 0)
            {
                Row(ref y, x, w, lh, "Hits", Fmt.Full(s.Hits), limit);
                Row(ref y, x, w, lh, "Crit rate", Fmt.Pct(s.Crits * 100.0 / s.Hits), limit);
                Row(ref y, x, w, lh, "Super crit rate", Fmt.Pct(s.Supers * 100.0 / s.Hits), limit);
            }
            double mix = 0;
            int kinds = 0;
            for (int k = 0; k < 6; k++) { mix += s.Dmg[k]; if (s.Dmg[k] > 0) kinds++; }
            if (kinds >= 2 && y < limit)
            {
                GUI.Label(new Rect(x, y + 4, w, lh), "Damage by Type", st.ColL);
                y += lh + 2;
                for (int k = 0; k < 6; k++)
                    if (s.Dmg[k] / mix >= 0.01) TypeBar(ref y, x, w, lh, k, s.Dmg[k], mix, limit);
            }
            if (s.Stacks > 0) Row(ref y, x, w, lh, "Status applied", Fmt.Full(s.Stacks), limit);
            for (int k = 1; k < Names.StatusEnd; k++)
                if (s.Status[k] > 0) StatusBar(ref y, x, w, lh, k, s.Status[k], s.Status, limit);
            if (s.Frozen > 0) Row(ref y, x, w, lh, "Enemies frozen", Fmt.Full(s.Frozen), limit);
        }

        private static void Row(ref float y, float x, float w, float lh, string label, string value, float limit)
        {
            if (y > limit) return;
            if ((rowIndex++ & 1) == 0) Gfx.Fill(new Rect(x - 4, y, w + 8, lh), Zebra);
            GUI.Label(new Rect(x, y, w * 0.5f, lh), label, Styles.Body);
            Styles.Draw(new Rect(x + w * 0.4f, y, w * 0.6f, lh), value, Styles.Num, Styles.NumD);
            y += lh;
        }

        // One damage type's share of a source, as a bar in that type's colors with the percentage on the right.
        private static void TypeBar(ref float y, float x, float w, float lh, int type, double value, double sum, float limit)
        {
            if (y > limit) return;
            var bar = new Rect(x, y + 2, w, lh - 4);
            Gfx.Fill(bar, new Color(0f, 0f, 0f, 0.35f));
            Gfx.Gradient(new Rect(x, y + 2, Mathf.Max(2f, w * (float)(value / sum)), lh - 4), type, 0.85f);
            Gfx.Rim(bar, new Color(1f, 1f, 1f, 0.08f), 1f);
            GUI.Label(new Rect(x + 6, y, w * 0.5f, lh), Names.Damage[type], Styles.Body);
            Styles.Draw(new Rect(x + w * 0.4f, y, w * 0.6f - 6, lh), Fmt.Num(value) + "  " + Fmt.Pct(value * 100 / sum), Styles.Num, Styles.NumD);
            y += lh;
        }

        private static void StatusBar(ref float y, float x, float w, float lh, int status, double value, double[] all, float limit)
        {
            if (y > limit) return;
            double max = 1;
            for (int k = 1; k < Names.StatusEnd; k++) max = Math.Max(max, all[k]);
            var bar = new Rect(x, y + 2, w, lh - 4);
            Gfx.Fill(bar, new Color(0f, 0f, 0f, 0.35f));
            int type = Names.StatusType[status];
            var fill = new Rect(x, y + 2, Mathf.Max(2f, w * (float)(value / max)), lh - 4);
            if (type >= 0) Gfx.Gradient(fill, type, 0.85f); else Gfx.Fill(fill, new Color(0.5f, 0.5f, 0.5f, 0.6f));
            Gfx.Rim(bar, new Color(1f, 1f, 1f, 0.08f), 1f);
            GUI.Label(new Rect(x + 6, y, w * 0.5f, lh), Names.Status[status], Styles.Body);
            Styles.Draw(new Rect(x + w * 0.4f, y, w * 0.6f - 6, lh), Fmt.Num(value), Styles.Num, Styles.NumD);
            y += lh;
        }
    }
}
