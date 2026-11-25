// Author: Turtle-12
// Post run review, styled after the game's report screens. Only shown in the menu or on the end
// screen, so it costs nothing during a run. While it is open the game's own UI input is paused so
// clicks cannot reach the buttons behind it.
//
//   Click a source: inspect it          Click its colored box: hide or show its line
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

        private static readonly string[] Metrics = { "TOTAL DAMAGE", "DPS (10 SECOND WINDOW)", "STATUS APPLIED" };
        private static readonly TextStyles Styles = new();
        private static readonly bool[] Hidden = new bool[64];
        private static readonly List<Stage> Stages = new();
        private static List<Run> runs = new();
        private static int idx, metric, sel = -1, pin = -1, listTop, hoverStage = -1;
        private static bool open, clicked, blocking, click, drawn;
        private static Vector2 clickPos, mouse, cp;
        private static float wheel, v0, v1;
        private static EGameState prev;
        private static string keyName = "";
        private static KeyCode key = KeyCode.F8;
        private static Run shown;
        private static int[] order = new int[0];
        private static UnityEngine.EventSystems.EventSystem blocked;

        private static readonly Color Panelbg = new Color(0.03f, 0.05f, 0.06f, 0.96f);
        private static readonly Color Amber = new Color(0.96f, 0.64f, 0.12f);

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
            if (n >= 0 && n < 9 && n < order.Length) { Hidden[order[n]] = !Hidden[order[n]]; return true; }
            return false;
        }

        private static void Prepare(Run run)
        {
            shown = run;
            sel = pin = -1;
            listTop = 0;
            v0 = v1 = 0;
            order = new int[run.Sources.Count];
            for (int i = 0; i < order.Length; i++) order[i] = i;
            Array.Sort(order, (a, b) => run.Sources[b].Total.CompareTo(run.Sources[a].Total));
            Array.Clear(Hidden, 0, Hidden.Length);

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

        // ---- layout helpers -----------------------------------------------------------------------

        private static bool Clicked(Rect r) => click && r.Contains(cp);

        private static bool Button(Rect r, string label, bool active)
        {
            var st = Styles;
            bool hover = r.Contains(mouse);
            if (active) Gfx.Gradient(r, 2, 1f);
            else Gfx.Fill(r, hover ? new Color(0.20f, 0.17f, 0.10f) : new Color(0.08f, 0.09f, 0.10f));
            Gfx.Rim(r, new Color(Amber.r, Amber.g, Amber.b, hover || active ? 0.9f : 0.4f), 1f);
            GUI.Label(r, label, active ? st.CenK : st.Cen);
            return Clicked(r);
        }

        // Panel with the game's amber header bar. Returns the content area.
        private static Rect Panel(Rect r, string title)
        {
            var st = Styles;
            Gfx.Fill(r, Panelbg);
            Gfx.Rim(r, new Color(Amber.r, Amber.g, Amber.b, 0.35f), 1f);
            float hh = Settings.HeaderSize.Value + 8;
            var bar = new Rect(r.x, r.y, r.width, hh);
            Gfx.Gradient(bar, 2, 1f);
            Gfx.Fill(new Rect(r.x, r.y, 10, 10), new Color(0.10f, 0.07f, 0.02f)); // the notch in the corner
            GUI.Label(new Rect(r.x + 16, r.y, r.width - 24, hh), title, st.HeadK);
            return new Rect(r.x + 1, r.y + hh + 1, r.width - 2, r.height - hh - 2);
        }

        private static void Tooltip(List<string> lines, Vector2 at, Rect bounds)
        {
            if (lines.Count == 0) return;
            var st = Styles;
            float lh = Settings.BodySize.Value + 4, w = 330, h = lines.Count * lh + 10;
            float x = at.x + 18 + w > bounds.xMax ? at.x - 18 - w : at.x + 18;
            float y = Mathf.Clamp(at.y + 12, bounds.y, bounds.yMax - h);
            var r = new Rect(x, y, w, h);
            Gfx.Fill(r, new Color(0.02f, 0.03f, 0.04f, 0.97f));
            Gfx.Rim(r, new Color(Amber.r, Amber.g, Amber.b, 0.8f), 1f);
            for (int i = 0; i < lines.Count; i++) GUI.Label(new Rect(x + 8, y + 5 + i * lh, w - 16, lh), lines[i], i == 0 ? st.Head : st.Body);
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
            float wh = wheel;
            wheel = 0;
            float W = Screen.width, H = Screen.height;
            Gfx.Fill(new Rect(0, 0, W, H), new Color(0.01f, 0.03f, 0.04f, 0.97f));

            float m = Mathf.Round(W * 0.02f), by = 10, bh = Mathf.Round(st.Big.fontSize * 1.4f);
            var dark = new Color(0.05f, 0.05f, 0.04f);
            Gfx.Stripes(new Rect(m, by, W * 0.22f, bh), Amber, dark);
            Gfx.Stripes(new Rect(W - m - W * 0.22f, by, W * 0.22f, bh), Amber, dark);
            st.Draw(new Rect(W * 0.25f, by, W * 0.5f, bh), "RUN REVIEW", st.Big, st.BigD);
            float y = by + bh + 8, ch = Settings.HeaderSize.Value + 10;

            if (Button(new Rect(W - m - 110, y, 110, ch), "CLOSE", false)) open = false;
            if (runs.Count == 0)
            {
                st.Draw(new Rect(m, y + ch + 20, W - 2 * m, 30), "No saved runs yet. Finish a run and it will appear here.", st.Body, st.BodyD);
                return;
            }
            var run = runs[Mathf.Clamp(idx, 0, runs.Count - 1)];
            if (shown != run) Prepare(run);

            float x = m;
            if (Button(new Rect(x, y, 44, ch), "<", false)) { idx = Mathf.Min(idx + 1, runs.Count - 1); shown = null; }
            x += 48;
            GUI.Label(new Rect(x, y, 120, ch), "RUN " + (idx + 1) + " OF " + runs.Count, st.Cen);
            x += 124;
            if (Button(new Rect(x, y, 44, ch), ">", false)) { idx = Mathf.Max(idx - 1, 0); shown = null; }
            x += 70;
            for (int i = 0; i < Metrics.Length; i++)
            {
                if (Button(new Rect(x, y, 210, ch), Metrics[i], metric == i)) metric = i;
                x += 214;
            }
            if (Button(new Rect(x + 16, y, 130, ch), "RESET ZOOM", false)) v0 = v1 = 0;

            double dps = run.Duration > 0 ? run.Total / run.Duration : 0;
            st.Draw(new Rect(m, y + ch + 4, W - 2 * m, ch), run.Start.ToString("yyyy-MM-dd HH:mm") + "   " + Fmt.Time(run.Duration) + "   " + Fmt.Num(run.Total) +
                " total   " + Fmt.Num(dps) + " dps   max threat " + run.MaxThreat, st.Num, st.NumD);

            float top = y + ch * 2 + 12, contentH = H - top - 34, leftW = Mathf.Round((W - 2 * m) * 0.34f), gap = 10;
            float srcH = Mathf.Round(contentH * 0.56f), graphH = Mathf.Round(contentH * 0.66f);
            var srcRect = new Rect(m, top, leftW, srcH);
            var detRect = new Rect(m, top + srcH + gap, leftW, contentH - srcH - gap);
            var graphRect = new Rect(m + leftW + gap, top, W - 2 * m - leftW - gap, graphH);
            var stageRect = new Rect(graphRect.x, top + graphH + gap, graphRect.width, contentH - graphH - gap);

            var tips = new List<string>();
            if (srcRect.Contains(mouse) && wh != 0) { listTop = Mathf.Max(0, listTop + (wh > 0 ? 1 : -1)); wh = 0; }
            DrawStages(run, stageRect);
            DrawSources(run, srcRect, tips);
            DrawGraph(run, graphRect, wh, tips);
            DrawDetails(run, detRect);

            string hint = "Click a source to inspect it    Click its box to hide it    Wheel: zoom the graph    Click the graph to pin a moment    Left/Right: run    Up/Down: graph    " +
                          Settings.ReviewKey.Value + ": close";
            st.Draw(new Rect(m, H - 30, W - 2 * m, 24), hint, st.ColL, st.ColLD);
            Tooltip(tips, mouse, new Rect(0, 0, W, H));
        }

        private static void DrawSources(Run run, Rect panel, List<string> tips)
        {
            var st = Styles;
            var c = Panel(panel, "SOURCES");
            float chh = 22, rh = Mathf.Max(26, Settings.BodySize.Value + 10);
            float right = c.xMax - 6;
            float cShare = 54, cDps = 84, cTotal = 96;
            GUI.Label(new Rect(right - cShare, c.y, cShare, chh), "SHARE", st.ColR);
            GUI.Label(new Rect(right - cShare - cDps, c.y, cDps, chh), "DPS", st.ColR);
            GUI.Label(new Rect(right - cShare - cDps - cTotal, c.y, cTotal, chh), "TOTAL", st.ColR);
            GUI.Label(new Rect(c.x + 30, c.y, 100, chh), "SOURCE", st.ColL);

            float y = c.y + chh;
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
                var bar = new Rect(row.x, row.y, row.width * (float)(s.Total / top), row.height);
                if (s.Type >= 0) Gfx.Gradient(bar, s.Type, off ? 0.18f : 0.8f);
                else { var col = s.Color; col.a = off ? 0.15f : 0.65f; Gfx.Fill(bar, col); }
                if (src == sel) Gfx.Rim(row, Amber, 2f);

                var box = new Rect(row.x + 6, y + rh / 2 - 7, 14, 14);
                if (off) Gfx.Rim(box, s.Color, 2f); else Gfx.Fill(box, s.Color);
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
                if (hover && tips.Count == 0) SourceTip(run, s, tips);
                y += rh + 2;
            }
            if (order.Length > visible)
                GUI.Label(new Rect(c.x, c.yMax - 18, c.width - 8, 18), (listTop + 1) + "-" + Mathf.Min(order.Length, listTop + visible) + " of " + order.Length + "  (wheel scrolls)", st.ColR);
        }

        private static void SourceTip(Run run, SourceRec s, List<string> tips)
        {
            tips.Add(s.Name);
            tips.Add("Total " + Fmt.Full(s.Total) + "   Share " + Fmt.Pct(run.Total > 0 ? s.Total * 100 / run.Total : 0));
            tips.Add("DPS " + Fmt.Num(s.Dps));
            if (s.Hits > 0) tips.Add("Crit " + Fmt.Pct(s.Crits * 100.0 / s.Hits) + "   Super " + Fmt.Pct(s.Supers * 100.0 / s.Hits));
            if (s.Stacks > 0) tips.Add("Status applied " + Fmt.Full(s.Stacks));
            tips.Add("Click for details");
        }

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
            return series >= 64 || !Hidden[series];
        }

        private static Color SeriesColor(Run run, int series) => metric == 2 ? Names.StatusColor[series + 1] : run.Sources[series].Color;

        private static string SeriesName(Run run, int series) => metric == 2 ? Names.Status[series + 1] : run.Sources[series].Name;

        private static void DrawGraph(Run run, Rect panel, float wh, List<string> tips)
        {
            var st = Styles;
            var c = Panel(panel, Metrics[metric]);
            var smp = run.Samples;
            if (smp.Count < 2) { st.Draw(c, "Not enough samples in this run", st.Body, st.BodyD); return; }

            float tMax = smp[smp.Count - 1].T, interval = Mathf.Max(0.5f, smp[1].T - smp[0].T);
            int window = Mathf.Max(1, Mathf.RoundToInt(10f / interval));
            if (v1 <= v0 || v1 > tMax + 0.01f) { v0 = 0; v1 = tMax; }
            var plot = new Rect(c.x + 72, c.y + 26, c.width - 92, c.height - 58);

            if (wh != 0 && plot.Contains(mouse))
            {
                float t = Mathf.Lerp(v0, v1, (mouse.x - plot.x) / plot.width), a = (t - v0) / (v1 - v0);
                float span = Mathf.Clamp((v1 - v0) * (wh > 0 ? 1.25f : 0.8f), Mathf.Min(10f, tMax), tMax);
                v0 = Mathf.Clamp(t - span * a, 0, tMax - span);
                v1 = v0 + span;
            }
            float view = v1 - v0;

            int i0 = Mathf.Max(0, Mathf.FloorToInt((v0 - smp[0].T) / interval) - 1), i1 = Mathf.Min(smp.Count - 1, Mathf.CeilToInt((v1 - smp[0].T) / interval) + 1);
            int n = metric == 2 ? 6 : run.Sources.Count;
            double yMax = 1;
            for (int i = i0; i <= i1; i++)
                for (int s = 0; s < n; s++)
                    if (Visible(run, s)) yMax = Math.Max(yMax, Value(run, i, s, window));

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
                GUI.Label(new Rect(xx - 34, plot.yMax + 4, 68, 20), Fmt.Time(v0 + view * t / 5f), st.Cen);
            }

            // stage bands and dividers
            for (int k = 0; k < Stages.Count; k++)
            {
                var sg = Stages[k];
                float xa = plot.x + plot.width * (sg.T0 - v0) / view, xb = plot.x + plot.width * (sg.T1 - v0) / view;
                if (k == hoverStage)
                {
                    float ca = Mathf.Max(plot.x, xa), cb = Mathf.Min(plot.xMax, xb);
                    if (cb > ca) Gfx.Fill(new Rect(ca, plot.y, cb - ca, plot.height), new Color(Amber.r, Amber.g, Amber.b, 0.12f));
                }
                if (xa < plot.x || xa > plot.xMax) continue;
                if (k > 0) Gfx.Fill(new Rect(xa, plot.y, 1, plot.height), new Color(1f, 1f, 1f, 0.28f));
                var label = new Rect(xa + 3, plot.y - 22, 90, 20);
                GUI.Label(label, "DEPTH " + (sg.Depth + 1), st.Cen);
                if (Clicked(label)) { v0 = sg.T0; v1 = Mathf.Max(sg.T1, sg.T0 + 10f); }
            }

            // lines
            for (int s = 0; s < n; s++)
            {
                if (!Visible(run, s)) continue;
                var col = SeriesColor(run, s);
                bool focus = metric != 2 && s == sel;
                if (metric != 2 && sel >= 0 && !focus) col.a = 0.35f;
                Vector2 prev = default;
                for (int i = i0; i <= i1; i++)
                {
                    var p = new Vector2(plot.x + plot.width * (smp[i].T - v0) / view, plot.yMax - plot.height * (float)(Value(run, i, s, window) / yMax));
                    p.x = Mathf.Clamp(p.x, plot.x, plot.xMax);
                    if (i > i0) Gfx.Line(prev, p, col, focus ? 4f : 2f);
                    prev = p;
                }
            }

            // event markers along the bottom
            bool onMarker = false;
            foreach (var ev in run.Events)
            {
                if (ev.Kind == "threat" || ev.Kind == "stage" || ev.T < v0 || ev.T > v1) continue;
                float xx = plot.x + plot.width * (ev.T - v0) / view;
                var col = ev.Kind == "weapon" ? new Color(1f, 0.85f, 0.2f) : ev.Kind == "artifact" ? new Color(0.8f, 0.5f, 1f) : ev.Kind == "damagetype" ? new Color(1f, 0.45f, 0.3f) : new Color(0.5f, 0.9f, 1f);
                Gfx.Fill(new Rect(xx - 2, plot.yMax - 14, 4, 14), col);
                if (Mathf.Abs(mouse.x - xx) < 5 && mouse.y > plot.yMax - 28 && mouse.y < plot.yMax + 2)
                {
                    onMarker = true;
                    if (tips.Count == 0) tips.Add(Fmt.Time(ev.T));
                    tips.Add(ev.Text);
                    if (click && Mathf.Abs(cp.x - xx) < 5) pin = Mathf.Clamp(Mathf.RoundToInt((ev.T - smp[0].T) / interval), 0, smp.Count - 1);
                }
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
                if (tips.Count == 0) MomentTip(run, i, window, tips);
                if (Clicked(plot)) pin = pin == i ? -1 : i;
            }
            if (pin >= 0)
            {
                var pt = new List<string>();
                MomentTip(run, pin, window, pt);
                pt[0] = "PINNED  " + pt[0];
                Tooltip(pt, new Vector2(plot.x + 20, plot.y + 20), new Rect(plot.x, plot.y, plot.width, plot.height));
            }
        }

        private static void MomentTip(Run run, int i, int window, List<string> tips)
        {
            var s = run.Samples[i];
            tips.Add(Fmt.Time(s.T) + "   depth " + (s.Depth + 1) + "   threat " + s.Threat);
            var vals = new List<KeyValuePair<double, string>>();
            int n = metric == 2 ? 6 : run.Sources.Count;
            for (int k = 0; k < n; k++)
            {
                if (!Visible(run, k)) continue;
                double v = Value(run, i, k, window);
                if (v > 0) vals.Add(new KeyValuePair<double, string>(v, SeriesName(run, k) + "   " + Fmt.Num(v)));
            }
            vals.Sort((a, b) => b.Key.CompareTo(a.Key));
            for (int k = 0; k < Mathf.Min(9, vals.Count); k++) tips.Add(vals[k].Value);
        }

        private static void DrawStages(Run run, Rect panel)
        {
            var st = Styles;
            var c = Panel(panel, "STAGES");
            hoverStage = -1;
            float rh = Mathf.Max(24, Settings.BodySize.Value + 8), x = c.x + 8, w = c.width - 16;
            float[] col = { 0f, 0.16f, 0.40f, 0.62f, 0.82f };
            string[] head = { "STAGE", "TIME", "DAMAGE", "DPS", "THREAT" };
            for (int k = 0; k < head.Length; k++) GUI.Label(new Rect(x + w * col[k], c.y, w * 0.2f, 22), head[k], st.ColL);
            float y = c.y + 22;
            for (int k = 0; k < Stages.Count && y + rh <= c.yMax; k++)
            {
                var sg = Stages[k];
                var row = new Rect(c.x + 4, y, c.width - 8, rh);
                bool hover = row.Contains(mouse);
                Gfx.Fill(row, hover ? new Color(0.14f, 0.11f, 0.05f) : new Color(0.06f, 0.07f, 0.08f));
                if (hover) hoverStage = k;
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
            var c = Panel(panel, one ? "DETAILS" : "RUN SUMMARY");
            float x = c.x + 10, y = c.y + 6, w = c.width - 20, lh = Settings.BodySize.Value + 6;
            float limit = c.yMax - lh;

            if (!one)
            {
                Row(ref y, x, w, lh, "Total damage", Fmt.Full(run.Total), limit);
                Row(ref y, x, w, lh, "Duration", Fmt.Time(run.Duration), limit);
                Row(ref y, x, w, lh, "Average DPS", Fmt.Num(run.Duration > 0 ? run.Total / run.Duration : 0), limit);
                if (run.Rolls > 0)
                {
                    Row(ref y, x, w, lh, "Crit rate", Fmt.Pct(run.Crits * 100.0 / run.Rolls) + "  (base chance " + Fmt.Pct(run.ChanceSum * 100.0 / run.Rolls) + ")", limit);
                    Row(ref y, x, w, lh, "Super crit rate", Fmt.Pct(run.Supers * 100.0 / run.Rolls), limit);
                }
                for (int k = 1; k < 7; k++)
                    if (run.StatusGlobal[k] > 0) StatusBar(ref y, x, w, lh, k, run.StatusGlobal[k], run.StatusGlobal, limit);
                if (y < limit) GUI.Label(new Rect(x, y + 4, w, lh), "Click a source to inspect it.", st.Body);
                return;
            }

            var s = run.Sources[sel];
            float ih = lh + 6;
            var icon = Hud.IconFor(s);
            float nx = x;
            if (icon != null && Settings.ShowReviewIcons.Value) { Icons.Draw(new Rect(x, y, ih, ih), icon); nx += ih + 6; }
            GUI.Label(new Rect(nx, y, w - nx + x - 70, ih), s.Name, st.Head);
            var ti = Icons.Type(s.Type);
            if (ti != null && Settings.ShowReviewIcons.Value) Icons.Draw(new Rect(x + w - ih, y, ih, ih), ti);
            y += ih + 4;

            Row(ref y, x, w, lh, "Total damage", Fmt.Full(s.Total), limit);
            Row(ref y, x, w, lh, "Share of run", Fmt.Pct(run.Total > 0 ? s.Total * 100 / run.Total : 0), limit);
            Row(ref y, x, w, lh, "DPS (average)", Fmt.Num(s.Dps), limit);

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
            if (first >= 0) Row(ref y, x, w, lh, "First damage", Fmt.Time(first), limit);
            if (peak > 0) Row(ref y, x, w, lh, "Peak DPS (10 s)", Fmt.Num(peak) + "  at " + Fmt.Time(peakT), limit);
            if (s.Hits > 0)
            {
                Row(ref y, x, w, lh, "Hits", Fmt.Full(s.Hits), limit);
                Row(ref y, x, w, lh, "Crit rate", Fmt.Pct(s.Crits * 100.0 / s.Hits), limit);
                Row(ref y, x, w, lh, "Super crit rate", Fmt.Pct(s.Supers * 100.0 / s.Hits), limit);
            }
            if (s.Stacks > 0) Row(ref y, x, w, lh, "Status applied", Fmt.Full(s.Stacks), limit);
            for (int k = 1; k < 7; k++)
                if (s.Status[k] > 0) StatusBar(ref y, x, w, lh, k, s.Status[k], s.Status, limit);
        }

        private static void Row(ref float y, float x, float w, float lh, string label, string value, float limit)
        {
            if (y > limit) return;
            GUI.Label(new Rect(x, y, w * 0.5f, lh), label, Styles.Body);
            Styles.Draw(new Rect(x + w * 0.4f, y, w * 0.6f, lh), value, Styles.Num, Styles.NumD);
            y += lh;
        }

        private static void StatusBar(ref float y, float x, float w, float lh, int status, double value, double[] all, float limit)
        {
            if (y > limit) return;
            double max = 1;
            for (int k = 1; k < 7; k++) max = Math.Max(max, all[k]);
            var bar = new Rect(x, y + 2, w, lh - 4);
            Gfx.Fill(bar, new Color(0f, 0f, 0f, 0.3f));
            int type = Names.StatusType[status];
            var fill = new Rect(x, y + 2, w * (float)(value / max), lh - 4);
            if (type >= 0) Gfx.Gradient(fill, type, 0.85f); else Gfx.Fill(fill, new Color(0.5f, 0.5f, 0.5f, 0.6f));
            GUI.Label(new Rect(x + 6, y, w * 0.5f, lh), Names.Status[status], Styles.Body);
            Styles.Draw(new Rect(x + w * 0.4f, y, w * 0.6f - 6, lh), Fmt.Num(value), Styles.Num, Styles.NumD);
            y += lh;
        }
    }
}
