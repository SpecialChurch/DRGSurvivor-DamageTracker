// Authors: Turtle-12 & SlyVitality
// In run HUD, styled to sit with the game's own HUD: its soft dark fade, its hazard bracket, its amber and its fonts.
// Rows are rebuilt four times a second; every frame only draws cached strings. While the game is paused the rows and
// header chips answer the mouse with tooltips, so the icons can be learned without a manual.
//
// Damage and status work the same way: a chip with the damage type icon on the left, a bar that is as long as the
// source's DPS (or rate of status applications) against the top source, split by damage type or status, and the
// numbers on the right.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using UnityEngine;
using EGameState = GameController.EGameState;

namespace DamageTracker
{
    internal static class Hud
    {
        private struct Row
        {
            public string Name, Total, Dps, Pct, Crit;
            public float Fill;
            public Color Col;
            public int Type;
            public double[] Mix;
            public Icon Chip;
            public SourceRec Src;
        }

        private struct StatRow
        {
            public string Name, Stacks, Rate, Pct;
            public float Fill;
            public Color Col;
            public int Type;
            public double[] Mix;
            public Icon Chip;
            public SourceRec Src;
        }

        private struct Chip { public Ico Icon; public Color Tint; public string Text; public int Id; }

        private static readonly Row[] Rows = new Row[24];
        private static readonly StatRow[] SRows = new StatRow[12];
        private static readonly Chip[] Chips = new Chip[4];
        private static readonly List<SourceRec> Sorted = new(), StatList = new();
        private static readonly TextStyles Styles = new();
        private static int nRows, nStat, nChips;
        private static string sub = "";
        private static float nextBuild;
        private static Run tipRun, drawnRun;

        public static void OnGUI()
        {
            if (!Settings.Enabled.Value || Tracker.Run == null || Tracker.State != EGameState.CORE) return;
            if (Event.current.type != EventType.Repaint) return;
            bool paused = Time.timeScale <= 0f;
            if (Settings.HideWhenPaused.Value && paused) return;
            long t = Perf.T(), first = drawnRun != Tracker.Run ? Stopwatch.GetTimestamp() : 0;
            if (Time.unscaledTime >= nextBuild)
            {
                nextBuild = Time.unscaledTime + 0.25f;
                Rebuild();
                Perf.Add(Sec.Rebuild, t);
                t = Perf.T();
            }
            Draw(paused);
            Perf.Add(Sec.HudDraw, t);
            if (first != 0)
            {
                drawnRun = Tracker.Run;
                if (Settings.DebugLog.Value) Plugin.L.LogInfo("First HUD frame of the run took " + ((Stopwatch.GetTimestamp() - first) * Perf.Ms).ToString("0.0") + " ms");
            }
        }

        // Builds the text styles and draws every piece once off screen while in the menu, so the first frame of a run does
        // not pay for first use. In 0.5.1 that first frame took 1.9 seconds. The log line says where the time went.
        private static readonly double[] WarmMix = { 1, 1, 1, 1, 1, 1 };
        private static readonly Vector2[] WarmPts = { new Vector2(-4000f, -4000f), new Vector2(-3900f, -3950f), new Vector2(-3800f, -3990f) };

        public static void Warm()
        {
            long t0 = Stopwatch.GetTimestamp();
            if (Styles.Dirty()) Styles.Build();
            long t1 = Stopwatch.GetTimestamp();

            var r = new Rect(-4000f, -4000f, 240f, 24f);
            Gfx.Fill(r, Color.black);
            Gfx.AmberBar(r, 8f);
            Gfx.NotchRim(r, 8f, Gfx.Amber);
            Gfx.TypedBar(r, WarmMix, 0, Color.white, 0.8f);
            Gfx.Disc(r.center, 4f, Color.white);
            var fade = Icons.DecoTex(Deco.Fade);
            if (fade != null) Gfx.Tex(r, fade, Color.black);
            Bracket(r.x, r.y, r.height);
            long t2 = Stopwatch.GetTimestamp();

            // Each text call is timed on its own: the text step grew from 126 ms (0.5.4) to 2.1 s (0.5.8), and the
            // breakdown says whether one font, the effect copies, or the first use of the text path is the cost.
            const string sample = "Warm up 0123456789 %.,";
            var parts = new System.Text.StringBuilder();
            long tp = Stopwatch.GetTimestamp();
            void Lap(string what)
            {
                long now = Stopwatch.GetTimestamp();
                parts.Append(parts.Length > 0 ? ", " : "").Append(what).Append(' ').Append(((now - tp) * Perf.Ms).ToString("0.0"));
                tp = now;
            }
            // The string overload of GUIStyle.Draw is stripped from some installs; the GUIContent one is not.
            try { Styles.Body.Draw(r, new GUIContent(sample), false, false, false, false); } catch (Exception) { }
            Lap("first plain label");
            Styles.Draw(r, sample, Styles.Body, Styles.BodyD); Lap("body");
            Styles.Draw(r, sample, Styles.Num, Styles.NumD); Lap("numbers");
            Styles.Draw(r, sample, Styles.Head, Styles.HeadD); Lap("header");
            Styles.Draw(r, sample, Styles.ColL, Styles.ColLD);
            Styles.Draw(r, sample, Styles.ColR, Styles.ColRD); Lap("columns");
            Styles.Draw(r, sample, Styles.Small, Styles.SmallD); Lap("small");
            TextStyles.Lbl(r, sample, Styles.HeadK);
            TextStyles.Lbl(r, sample, Styles.NumK); Lap("ink");
            Txt.Width(sample, Txt.Body, 14);
            Txt.Draw(r, sample, Txt.Head, 14, Color.white); Lap("review text");
            long t3 = Stopwatch.GetTimestamp();

            for (int i = 0; i < (int)Ico.Count; i++) Icons.Draw(r, Icons.Get((Ico)i), Color.white, true);
            long t4 = Stopwatch.GetTimestamp();

            Gfx.Lines(WarmPts, 3, Color.white, 2f, 4f, 3f);
            Gfx.Area(WarmPts, 3, -3900f, Color.white);
            long t5 = Stopwatch.GetTimestamp();

            var tip = new TipData { Title = "Warm up", Sub = sample, Note = sample, Icon = Icons.Get(Ico.Info) };
            tip.Row("1", "warm up", Icons.Get(Ico.Dps));
            TipBox.Draw(tip, r, new Rect(-6000f, -6000f, 3000f, 3000f), 1f);
            long t6 = Stopwatch.GetTimestamp();

            if (Settings.DebugLog.Value)
                Plugin.L.LogInfo("Warm up took " + ((t6 - t0) * Perf.Ms).ToString("0.0") + " ms (styles " + ((t1 - t0) * Perf.Ms).ToString("0.0") +
                    ", shapes " + ((t2 - t1) * Perf.Ms).ToString("0.0") + ", text " + ((t3 - t2) * Perf.Ms).ToString("0.0") +
                    ", icons " + ((t4 - t3) * Perf.Ms).ToString("0.0") + ", lines " + ((t5 - t4) * Perf.Ms).ToString("0.0") +
                    ", tooltip " + ((t6 - t5) * Perf.Ms).ToString("0.0") + "); text: " + parts + "; fonts " + Styles.Body.font?.name + " / " + Styles.Head.font?.name);
        }

        // The chip on the left of a row: the damage type's icon, or the melee, hazard or untracked symbol.
        public static Icon ChipIcon(SourceRec s)
        {
            if (s.Kind == Kind.Direct) return Icons.Get(Ico.Melee);
            if (s.Kind == Kind.Hazard) return Icons.Get(Ico.Threat);
            if (s.Kind == Kind.Untracked) return Icons.Get(Ico.Info);
            return Icons.Type(s.Type) ?? Icons.Get(Ico.Info);
        }

        public static Color ChipColor(SourceRec s) => s.Type >= 0 && s.Type < 6 ? Names.DamageColor[s.Type] : new Color(0.55f, 0.62f, 0.65f);

        // Kept for the review's tooltips: the source's own art from the game when there is one.
        public static Icon IconFor(SourceRec s) => s.Kind == Kind.Dot ? Icons.Type(s.Type) : Icons.ByName(s.Name) ?? ChipIcon(s);

        private static void Rebuild()
        {
            if (Styles.Dirty()) Styles.Build();
            Tracker.Refresh();
            var run = Tracker.Run;
            tipRun = run;
            Sorted.Clear();
            bool byDps = Settings.SortBy.Value == "DPS";
            double total = run.Total, top = 0;
            float min = Settings.MinPercent.Value;
            foreach (var s in run.Sources)
            {
                if (s.Total <= 0 || (total > 0 && s.Total / total * 100 < min)) continue;
                double key = byDps ? s.Dps : s.Total;
                int i = Sorted.Count;
                Sorted.Add(s);
                while (i > 0 && (byDps ? Sorted[i - 1].Dps : Sorted[i - 1].Total) < key) { Sorted[i] = Sorted[i - 1]; i--; }
                Sorted[i] = s;
            }
            nRows = Mathf.Min(Sorted.Count, Mathf.Min(Settings.MaxRows.Value, Rows.Length));
            bool share = Settings.BarBasis.Value == "Share of total";
            if (nRows > 0) top = byDps ? Sorted[0].Dps : Sorted[0].Total;
            for (int i = 0; i < nRows; i++)
            {
                var s = Sorted[i];
                double v = byDps ? s.Dps : s.Total;
                double pct = total > 0 ? s.Total / total * 100 : 0;
                var mix = Rows[i].Mix ?? new double[6];
                Array.Copy(s.Dmg, mix, 6);
                Rows[i] = new Row
                {
                    Mix = mix, Name = s.Name, Col = ChipColor(s), Type = s.Type, Chip = ChipIcon(s), Src = s,
                    Total = Fmt.Num(s.Total), Dps = Fmt.Num(s.Dps), Pct = Fmt.Pct(pct),
                    Fill = share ? (float)(pct / 100) : top > 0 ? (float)(v / top) : 0,
                    Crit = s.Kind == Kind.Weapon && s.Hits > 0 ? Fmt.Pct(s.Crits * 100.0 / s.Hits) : ""
                };
            }
            float clock = Mathf.Max(1f, Tracker.Clock);
            sub = Fmt.Num(total) + "  ·  " + Fmt.Num(total / clock) + " dps";
            nChips = 0;
            if (run.Rolls > 0)
            {
                Chips[nChips++] = new Chip { Icon = Ico.Crit, Tint = Color.white, Text = Fmt.Pct(run.Crits * 100.0 / run.Rolls), Id = 0 };
                Chips[nChips++] = new Chip { Icon = Ico.SuperCrit, Tint = Txt.Value, Text = Fmt.Pct(run.Supers * 100.0 / run.Rolls), Id = 1 };
            }
            Chips[nChips++] = new Chip { Icon = Ico.Threat, Tint = new Color(1f, 0.42f, 0.22f), Text = Tracker.CurThreat.ToString(), Id = 2 };
            if (Tracker.Depth >= 0) Chips[nChips++] = new Chip { Icon = Ico.Depth, Tint = Gfx.Amber, Text = "Depth " + (Tracker.Depth + 1), Id = 3 };
            BuildStatus(run);
        }

        // Same rules as the damage bars: sorted by rate or total, small sources left out, bar length against the top
        // source or as a share of everything applied. The bar is split by status, each in its damage type's color.
        private static void BuildStatus(Run run)
        {
            nStat = 0;
            if (!Settings.ShowStatus.Value) return;
            var list = StatList;
            list.Clear();
            double all = 0;
            foreach (var s in run.Sources) if (s.Stacks > 0) all += s.Stacks;
            if (all <= 0) return;
            bool byRate = Settings.StatusSortBy.Value != "Total";
            float min = Settings.StatusMinPercent.Value;
            foreach (var s in run.Sources)
            {
                if (s.Stacks <= 0 || s.Stacks / all * 100 < min) continue;
                double key = byRate ? s.StackRate : s.Stacks;
                int i = list.Count;
                list.Add(s);
                while (i > 0 && (byRate ? list[i - 1].StackRate : list[i - 1].Stacks) < key) { list[i] = list[i - 1]; i--; }
                list[i] = s;
            }
            nStat = Mathf.Min(list.Count, Mathf.Min(Settings.StatusRows.Value, SRows.Length));
            double top = nStat > 0 ? (byRate ? list[0].StackRate : list[0].Stacks) : 0;
            bool share = Settings.StatusBarBasis.Value == "Share of total";
            for (int i = 0; i < nStat; i++)
            {
                var s = list[i];
                var mix = SRows[i].Mix ?? new double[6];
                Array.Clear(mix, 0, 6);
                for (int k = 1; k < Names.StatusEnd; k++)
                {
                    int ty = Names.StatusType[k];
                    if (ty >= 0) mix[ty] += s.Status[k];
                }
                double pct = s.Stacks / all * 100, v = byRate ? s.StackRate : s.Stacks;
                SRows[i] = new StatRow
                {
                    Name = s.Name, Stacks = Fmt.Num(s.Stacks), Rate = Fmt.Num(s.StackRate), Pct = Fmt.Pct(pct),
                    Fill = share ? (float)(pct / 100) : top > 0 ? (float)(v / top) : 0,
                    Mix = mix, Type = s.Type, Col = ChipColor(s), Chip = ChipIcon(s), Src = s
                };
            }
        }

        private static void Draw(bool paused)
        {
            var st = Styles;
            float sc = Settings.Scale.Value;
            float w = Settings.PanelWidth.Value, bh = Settings.BarHeight.Value, gap = Settings.RowGap.Value;
            float hh = Settings.HeaderSize.Value + 10, ch = Settings.NumberSize.Value * 0.8f + 8, kh = Mathf.Max(18f, Settings.NumberSize.Value + 4);
            bool head = Settings.ShowHeader.Value, chips = Settings.ShowSummary.Value && nChips > 0, sHead = Settings.ShowStatusHeader.Value;
            float x = Mathf.Min(Screen.width * Settings.AnchorX.Value / sc, Screen.width / sc - w);
            float y = Screen.height * Settings.AnchorY.Value / sc;
            float n = Mathf.Round(hh * 0.42f);
            var mouse = Event.current.mousePosition / sc;   // read before the matrix changes, then moved into panel space

            var saved = GUI.matrix;
            GUI.matrix = Matrix4x4.Scale(new Vector3(sc, sc, 1f));
            st.Begin();   // text is collected here and drawn in screen pixels at the end, see TextStyles

            float sh = Mathf.Round(hh * 0.8f);
            float h = hh + (chips ? kh + 8 : 4) + (head ? ch : 0) + nRows * (bh + gap) + 4;
            if (nStat > 0) h += 6 + sh + 4 + (sHead ? ch : 0) + nStat * (bh + gap) + 2;
            if (paused) h += 20;

            // the game's HUD fade behind everything under the header, or a flat dark fill until the sprite is found
            var fade = Icons.DecoTex(Deco.Fade);
            float a = Mathf.Clamp01(Settings.BackgroundOpacity.Value * 1.8f);
            if (fade != null) Gfx.Tex(new Rect(x - 4, y + hh, w * 1.35f, h - hh + 4), fade, new Color(0f, 0f, 0f, a));
            else Gfx.Fill(new Rect(x - 4, y + hh, w + 8, h - hh + 4), new Color(0f, 0f, 0f, Settings.BackgroundOpacity.Value));

            Bracket(x, y, hh);
            Gfx.AmberBar(new Rect(x, y, w, hh), n);
            st.Plain(new Rect(x + n + 2, y, w * 0.45f, hh), "Damage", st.HeadK);
            st.Plain(new Rect(x + w * 0.35f, y, w * 0.65f - 8, hh), sub, st.NumK);
            y += hh + 4;

            int tipKind = -1, tipId = -1;
            Rect tipAnchor = default;
            if (chips)
            {
                float cx = x;
                for (int i = 0; i < nChips; i++)
                {
                    var c = Chips[i];
                    float cw = kh + 10 + c.Text.Length * Settings.NumberSize.Value * 0.55f;
                    var r = new Rect(cx, y, cw, kh);
                    Gfx.Fill(r, new Color(0f, 0f, 0f, 0.45f));
                    Gfx.Fill(new Rect(r.x, r.yMax - 1, r.width, 1), new Color(1f, 1f, 1f, 0.08f));
                    Icons.Draw(new Rect(r.x + 4, r.y + 3, kh - 6, kh - 6), Icons.Get(c.Icon), c.Tint, true);
                    st.Draw(new Rect(r.x + kh + 2, r.y, cw - kh - 4, kh), c.Text, st.Small, st.SmallD);
                    if (paused && r.Contains(mouse)) { tipKind = 0; tipId = c.Id; tipAnchor = r; }
                    cx += cw + 5;
                }
                y += kh + 4;
            }

            float cTotal = Settings.ShowTotal.Value ? 70 : 0, cDps = Settings.ShowDps.Value ? 62 : 0;
            float cPct = Settings.ShowPercent.Value ? 44 : 0, cCrit = Settings.ShowCrit.Value ? 50 : 0;
            bool icons = Settings.ShowIcons.Value;
            float chipW = icons ? bh : 0;
            if (head)
            {
                float right = x + w - 4;
                if (cCrit > 0) { st.Draw(new Rect(right - cCrit, y, cCrit, ch), "Crit", st.ColR, st.ColRD); right -= cCrit; }
                if (cPct > 0) { st.Draw(new Rect(right - cPct, y, cPct, ch), "Share", st.ColR, st.ColRD); right -= cPct; }
                if (cTotal > 0) { st.Draw(new Rect(right - cTotal, y, cTotal, ch), "Total", st.ColR, st.ColRD); right -= cTotal; }
                if (cDps > 0) { st.Draw(new Rect(right - cDps, y, cDps, ch), "DPS", st.ColR, st.ColRD); right -= cDps; }
                st.Draw(new Rect(x + chipW + 6, y, right - x - chipW - 8, ch), "Source", st.ColL, st.ColLD);
                y += ch;
            }

            for (int i = 0; i < nRows; i++)
            {
                var r = Rows[i];
                var rowRect = new Rect(x, y, w, bh);
                bool hot = paused && rowRect.Contains(mouse);
                Gfx.Fill(new Rect(x + chipW, y, w - chipW, bh), new Color(0f, 0f, 0f, hot ? 0.45f : 0.25f));
                Gfx.TypedBar(new Rect(x + chipW, y, (w - chipW) * Mathf.Clamp01(r.Fill), bh), r.Mix, r.Type, r.Col, 0.8f);
                if (icons)
                {
                    Gfx.Fill(new Rect(x, y, bh, bh), r.Col);
                    Icons.Draw(new Rect(x + 3, y + 3, bh - 6, bh - 6), r.Chip, Gfx.Ink, false);
                }
                float right = x + w - 4;
                if (cCrit > 0) { st.Draw(new Rect(right - cCrit, y, cCrit, bh), r.Crit, st.Num, st.NumD); right -= cCrit; }
                if (cPct > 0) { st.Draw(new Rect(right - cPct, y, cPct, bh), r.Pct, st.Num, st.NumD); right -= cPct; }
                if (cTotal > 0) { st.Draw(new Rect(right - cTotal, y, cTotal, bh), r.Total, st.Num, st.NumD); right -= cTotal; }
                if (cDps > 0) { st.Draw(new Rect(right - cDps, y, cDps, bh), r.Dps, st.Num, st.NumD); right -= cDps; }
                st.Draw(new Rect(x + chipW + 6, y, right - x - chipW - 10, bh), r.Name, st.Body, st.BodyD);
                if (hot) { tipKind = 1; tipId = i; tipAnchor = rowRect; }
                y += bh + gap;
            }

            if (nStat > 0)
            {
                y += 6;
                var hr = new Rect(x, y, w, sh);
                Bracket(x, y, sh);
                Gfx.NotchFill(hr, n * 0.7f, new Color(Gfx.Amber.r, Gfx.Amber.g, Gfx.Amber.b, 0.12f));
                Gfx.NotchRim(hr, n * 0.7f, new Color(Gfx.Amber.r, Gfx.Amber.g, Gfx.Amber.b, 0.65f));
                st.Draw(new Rect(x + n * 0.7f + 4, y, w * 0.5f, sh), "Status", st.Head, st.HeadD);
                y += sh + 4;

                float sRate = Settings.ShowStatusRate.Value ? 58 : 0, sTotal = Settings.ShowStatusTotal.Value ? 66 : 0, sPct = Settings.ShowStatusPercent.Value ? 44 : 0;
                float schip = Settings.ShowStatusIcons.Value ? bh : 0;
                if (sHead)
                {
                    float right = x + w - 4;
                    if (sPct > 0) { st.Draw(new Rect(right - sPct, y, sPct, ch), "Share", st.ColR, st.ColRD); right -= sPct; }
                    if (sTotal > 0) { st.Draw(new Rect(right - sTotal, y, sTotal, ch), "Total", st.ColR, st.ColRD); right -= sTotal; }
                    if (sRate > 0) { st.Draw(new Rect(right - sRate, y, sRate, ch), "APS", st.ColR, st.ColRD); right -= sRate; }
                    st.Draw(new Rect(x + schip + 6, y, right - x - schip - 8, ch), "Source", st.ColL, st.ColLD);
                    y += ch;
                }
                for (int i = 0; i < nStat; i++)
                {
                    var r = SRows[i];
                    var rowRect = new Rect(x, y, w, bh);
                    bool hot = paused && rowRect.Contains(mouse);
                    Gfx.Fill(new Rect(x + schip, y, w - schip, bh), new Color(0f, 0f, 0f, hot ? 0.45f : 0.25f));
                    Gfx.TypedBar(new Rect(x + schip, y, (w - schip) * Mathf.Clamp01(r.Fill), bh), r.Mix, r.Type, r.Col, 0.8f);
                    if (schip > 0)
                    {
                        Gfx.Fill(new Rect(x, y, bh, bh), r.Col);
                        Icons.Draw(new Rect(x + 3, y + 3, bh - 6, bh - 6), r.Chip, Gfx.Ink, false);
                    }
                    float right = x + w - 4;
                    if (sPct > 0) { st.Draw(new Rect(right - sPct, y, sPct, bh), r.Pct, st.Num, st.NumD); right -= sPct; }
                    if (sTotal > 0) { st.Draw(new Rect(right - sTotal, y, sTotal, bh), r.Stacks, st.Num, st.NumD); right -= sTotal; }
                    if (sRate > 0) { st.Draw(new Rect(right - sRate, y, sRate, bh), r.Rate, st.Num, st.NumD); right -= sRate; }
                    st.Draw(new Rect(x + schip + 6, y, right - x - schip - 10, bh), r.Name, st.Body, st.BodyD);
                    if (hot) { tipKind = 2; tipId = i; tipAnchor = rowRect; }
                    y += bh + gap;
                }
            }

            if (paused)
            {
                float hs = Mathf.Round(Settings.NumberSize.Value * 0.8f);
                Icons.Draw(new Rect(x + 2, y + 4, hs, hs), Icons.Get(Ico.Info), Txt.Dim, true);
                st.Draw(new Rect(x + hs + 8, y, w - hs - 10, 20), "Hover a row or icon for what it means", st.Small, st.SmallD);
            }

            GUI.matrix = saved;
            st.Flush();
            if (tipKind >= 0)
            {
                var ta = new Rect(tipAnchor.x * sc, tipAnchor.y * sc, tipAnchor.width * sc, tipAnchor.height * sc);
                TipBox.Draw(MakeTip(tipKind, tipId), ta, new Rect(0, 0, Screen.width, Screen.height), Settings.NumberSize.Value / 14f * sc);
            }
        }

        // The game's hazard stripe bracket on the left edge of a header, once the sprite has been found.
        private static void Bracket(float x, float y, float h)
        {
            var b = Icons.DecoTex(Deco.Bracket);
            if (b == null) return;
            float bw = h * 16f / 62f;
            Gfx.Tex(new Rect(x - bw - 3, y, bw, h), b);
        }

        private static TipData MakeTip(int kind, int id)
        {
            var t = new TipData();
            var run = tipRun;
            if (kind == 0)
            {
                switch (id)
                {
                    case 0:
                        t.Title = "Crit rate"; t.Icon = Icons.Get(Ico.Crit); t.Sub = Chips[0].Text + " of weapon hits crit";
                        if (run != null && run.Rolls > 0) t.Note = "The base chance the game rolled with averages " + Fmt.Pct(run.ChanceSum * 100.0 / run.Rolls) + ", so this shows whether your crits are running hot or cold.";
                        break;
                    case 1: t.Title = "Super crit rate"; t.Icon = Icons.Get(Ico.SuperCrit); t.IconTint = Txt.Value; t.Sub = "Crits past 100% chance"; t.Note = "Once crit chance passes 100%, a crit can roll again into a super crit for extra damage."; break;
                    case 2:
                        t.Title = "Threat"; t.Icon = Icons.Get(Ico.Threat); t.IconTint = new Color(1f, 0.42f, 0.22f); t.Sub = "Threat right now, read from the game";
                        if (run != null) t.Row(run.MaxThreat.ToString(), "highest this run", Icons.Get(Ico.Threat), new Color(1f, 0.42f, 0.22f));
                        t.Note = "Threat makes enemies tougher as it rises. How it resets depends on the mission type; the review shows it per depth.";
                        break;
                    default: t.Title = "Depth"; t.Icon = Icons.Get(Ico.Depth); t.IconTint = Gfx.Amber; t.Sub = "The depth you are on"; t.Note = "The review splits the run by depth, so you can see which one carried it."; break;
                }
                return t;
            }
            if (kind == 1)
            {
                var r = Rows[id];
                var s = r.Src;
                t.Title = s.Name; t.Icon = r.Chip; t.IconTint = r.Col; t.Accent = r.Col;
                t.Sub = (s.Type >= 0 ? Names.Damage[s.Type] + " damage  ·  " : "") + KindName(s.Kind);
                t.Row(Fmt.Num(s.Total), "total, " + Fmt.Pct(run != null && run.Total > 0 ? s.Total * 100 / run.Total : 0) + " of all damage", Icons.Get(Ico.Dps), Txt.Value);
                t.Row(Fmt.Num(s.Dps), "DPS on average", Icons.Get(Ico.Dps), Txt.Value);
                if (s.Hits > 0) t.Row(Fmt.Pct(s.Crits * 100.0 / s.Hits), "crit rate over " + Fmt.Num(s.Hits) + " hits", Icons.Get(Ico.Crit));
                for (int k = 1; k < Names.StatusEnd; k++) if (s.Status[k] > 0) t.Row(Fmt.Num(s.Status[k]), Names.Status[k] + " applied", Icons.Status(k), Names.StatusColor[k]);
                if (s.Kind == Kind.Dot) t.Note = "Damage over time: the ticks of a status, grouped by damage type. The status panel shows who applied them.";
                else if (s.Kind == Kind.Hazard) EnvTip(t, s);
                return t;
            }
            var sr = SRows[id];
            var src = sr.Src;
            bool byRate = Settings.StatusSortBy.Value != "Total";
            t.Title = src.Name; t.Icon = sr.Chip; t.IconTint = sr.Col; t.Accent = sr.Col; t.Sub = "Status applications  ·  " + KindName(src.Kind);
            t.Row(sr.Rate, "applications per second on average", Icons.Get(Ico.Dps), Txt.Value);
            t.Row(sr.Stacks, "applied in total, " + sr.Pct + " of all", Icons.Get(Ico.Dps), Txt.Value);
            for (int k = 1; k < Names.StatusEnd; k++) if (src.Status[k] > 0) t.Row(Fmt.Num(src.Status[k]), Names.Status[k], Icons.Status(k), Names.StatusColor[k]);
            if (src.Frozen > 0) t.Row(Fmt.Num(src.Frozen), "enemies frozen", Icons.Get(Ico.Frozen), Names.DamageColor[1]);
            t.Note = "Bar length follows " + (byRate ? "applications per second" : "total applications") + ". Its colors split it by status, each in its damage type's color.";
            return t;
        }

        // An environment row's parts (Biome Hazards: plant, icicle and so on) and what the row counts.
        private static readonly List<KeyValuePair<string, double>> PartList = new();

        public static void EnvTip(TipData t, SourceRec s)
        {
            if (s.Parts != null && (s.Parts.Count > 1 || (s.Parts.Count == 1 && !s.Parts.ContainsKey(s.Name))))
            {
                PartList.Clear();
                foreach (var p in s.Parts) if (p.Value >= 1) PartList.Add(p);
                PartList.Sort((a, b) => b.Value.CompareTo(a.Value));
                foreach (var p in PartList) t.Row(Fmt.Num(p.Value), p.Key, ChipIcon(s), Txt.Dim);
            }
            switch (s.Name)
            {
                case "Exploders": t.Note = "What exploders did to other enemies when they blew up, as the health it took off them. An exploder going off is not counted as damage to itself."; break;
                case "Biome Hazards": t.Note = "Map hazards hurting enemies: explosive plants and spores, falling icicles, twisters, hot rocks, red vines. Counted as the health they took off."; break;
                case "Supply Pod": t.Note = "Enemies hit by a supply pod landing, Brood Harvest's exchange pods included. An enemy it kills outright counts the health it had left."; break;
                case "Drop Pod": t.Note = "Enemies hit by the drop pod landing. An enemy it kills outright counts the health it had left."; break;
                case "Bobby": t.Note = "Enemies Bobby hurt or killed in an Escort mission. An enemy it kills outright counts the health it had left."; break;
                default: t.Note = "Damage to enemies the game did not credit to a weapon, counted as the health it took off them. The debug log says what was going on when it happened."; break;
            }
            t.Note += " Part of the run total here, which the game's own end screen leaves out.";
        }

        public static string KindName(Kind k)
        {
            switch (k)
            {
                case Kind.Weapon: return "Weapon";
                case Kind.Dot: return "Damage over time";
                case Kind.Hazard: return "Environment";
                case Kind.Untracked: return "Not attributed";
                case Kind.Direct: return "Melee";
                case Kind.Artifact: return "Artifact";
            }
            return "";
        }
    }
}
