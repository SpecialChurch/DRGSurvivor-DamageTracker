// Author: Turtle-12
// In run HUD, styled to sit with the game's own HUD: its soft dark fade, its hazard bracket, its amber and its fonts.
// Rows are rebuilt four times a second; every frame only draws cached strings. While the game is paused the rows and
// header chips answer the mouse with tooltips, so the icons can be learned without a manual.

using System;
using System.Collections.Generic;
using UnityEngine;
using EGameState = GameController.EGameState;

namespace DamageTracker
{
    internal static class Hud
    {
        private struct Row
        {
            public string Name, Total, Dps, Pct, Crit;
            public float Fill, NameW;
            public Color Col;
            public int Type, Marks;
            public double[] Mix;
            public Icon Chip;
            public SourceRec Src;
        }

        private struct StatRow { public string Name, Stacks, Rate; public float[] Seg; public Color Col; public Icon Chip; public SourceRec Src; }

        private struct Chip { public Ico Icon; public Color Tint; public string Text; public int Id; }

        private static readonly Row[] Rows = new Row[24];
        private static readonly StatRow[] SRows = new StatRow[12];
        private static readonly Chip[] Chips = new Chip[4];
        private static readonly List<SourceRec> Sorted = new(), StatList = new();
        private static readonly TextStyles Styles = new();
        private static int nRows, nStat, nChips;
        private static string sub = "";
        private static float nextBuild;
        private static Run tipRun;

        public static void OnGUI()
        {
            if (!Settings.Enabled.Value || Tracker.Run == null || Tracker.State != EGameState.CORE) return;
            if (Event.current.type != EventType.Repaint) return;
            bool paused = Time.timeScale <= 0f;
            if (Settings.HideWhenPaused.Value && paused) return;
            long t = Perf.T();
            if (Time.unscaledTime >= nextBuild)
            {
                nextBuild = Time.unscaledTime + 0.25f;
                Rebuild();
                Perf.Add(Sec.Rebuild, t);
                t = Perf.T();
            }
            Draw(paused);
            Perf.Add(Sec.HudDraw, t);
        }

        // Builds the text styles ahead of the first run, in the menu and not at run start.
        public static void Warm() { if (Styles.Dirty()) Styles.Build(); }

        // The chip on the left of a row: the damage type's icon, or the melee, hazard or untracked symbol.
        public static Icon ChipIcon(SourceRec s)
        {
            if (s.Name == "Default Melee") return Icons.Get(Ico.Melee);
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
                int marks = s.Kind == Kind.Dot ? 1 : 0;
                for (int k = 1; k < Names.StatusEnd; k++) if (s.Status[k] > 0) marks |= 1 << k;
                string name = s.Name;
                float nameW = Rows[i].Src == s && Rows[i].Name == name ? Rows[i].NameW : Txt.Width(name, Txt.Body, Settings.BodySize.Value);
                Rows[i] = new Row
                {
                    Mix = mix, Name = name, NameW = nameW, Col = ChipColor(s), Type = s.Type, Chip = ChipIcon(s), Src = s, Marks = marks,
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
            Chips[nChips++] = new Chip { Icon = Ico.Threat, Tint = new Color(1f, 0.42f, 0.22f), Text = run.MaxThreat.ToString(), Id = 2 };
            if (Tracker.Depth >= 0) Chips[nChips++] = new Chip { Icon = Ico.Depth, Tint = Gfx.Amber, Text = "Depth " + (Tracker.Depth + 1), Id = 3 };
            BuildStatus(run);
        }

        private static void BuildStatus(Run run)
        {
            nStat = 0;
            if (!Settings.ShowStatus.Value) return;
            var list = StatList;
            list.Clear();
            foreach (var s in run.Sources) if (s.Stacks > 0) list.Add(s);
            list.Sort((a, b) => b.StackRate.CompareTo(a.StackRate));
            nStat = Mathf.Min(list.Count, Mathf.Min(Settings.StatusRows.Value, SRows.Length));
            for (int i = 0; i < nStat; i++)
            {
                var s = list[i];
                // The bar is split by the statuses we could type. Grey only when none of its applications could be typed.
                double known = 0;
                for (int k = 1; k < Names.StatusEnd; k++) known += s.Status[k];
                var seg = SRows[i].Seg ?? new float[7];
                Array.Clear(seg, 0, 7);
                if (known > 0) for (int k = 1; k < Names.StatusEnd; k++) seg[k] = (float)(s.Status[k] / known);
                else seg[0] = 1f;
                SRows[i] = new StatRow { Name = s.Name, Stacks = Fmt.Num(s.Stacks), Rate = Fmt.Num(s.StackRate), Seg = seg, Col = ChipColor(s), Chip = ChipIcon(s), Src = s };
            }
        }

        private static void Draw(bool paused)
        {
            var st = Styles;
            float sc = Settings.Scale.Value;
            float w = Settings.PanelWidth.Value, bh = Settings.BarHeight.Value, gap = Settings.RowGap.Value;
            float hh = Settings.HeaderSize.Value + 10, ch = Settings.NumberSize.Value * 0.8f + 8, kh = Mathf.Max(18f, Settings.NumberSize.Value + 4);
            bool head = Settings.ShowHeader.Value, chips = Settings.ShowSummary.Value && nChips > 0;
            float x = Mathf.Min(Screen.width * Settings.AnchorX.Value / sc, Screen.width / sc - w);
            float y = Screen.height * Settings.AnchorY.Value / sc;
            float n = Mathf.Round(hh * 0.42f);
            var mouse = Event.current.mousePosition / sc;   // read before the matrix changes, then moved into panel space

            var saved = GUI.matrix;
            GUI.matrix = Matrix4x4.Scale(new Vector3(sc, sc, 1f));

            float sh = Mathf.Round(hh * 0.8f);
            float h = hh + (chips ? kh + 8 : 4) + (head ? ch : 0) + nRows * (bh + gap) + 4;
            if (nStat > 0) h += 6 + sh + 4 + nStat * (bh + gap) + 2;
            if (paused) h += 20;

            // the game's HUD fade behind everything under the header, or a flat dark fill until the sprite is found
            var fade = Icons.DecoTex(Deco.Fade);
            float a = Mathf.Clamp01(Settings.BackgroundOpacity.Value * 1.8f);
            if (fade != null) Gfx.Tex(new Rect(x - 4, y + hh, w * 1.35f, h - hh + 4), fade, new Color(0f, 0f, 0f, a));
            else Gfx.Fill(new Rect(x - 4, y + hh, w + 8, h - hh + 4), new Color(0f, 0f, 0f, Settings.BackgroundOpacity.Value));

            Bracket(x, y, hh);
            Gfx.AmberBar(new Rect(x, y, w, hh), n);
            TextStyles.Lbl(new Rect(x + n + 2, y, w * 0.45f, hh), "Damage", st.HeadK);
            TextStyles.Lbl(new Rect(x + w * 0.35f, y, w * 0.65f - 8, hh), sub, st.NumK);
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
            if (head)
            {
                float right = x + w - 4;
                if (cCrit > 0) { st.Draw(new Rect(right - cCrit, y, cCrit, ch), "Crit", st.ColR, st.ColRD); right -= cCrit; }
                if (cPct > 0) { st.Draw(new Rect(right - cPct, y, cPct, ch), "Share", st.ColR, st.ColRD); right -= cPct; }
                if (cTotal > 0) { st.Draw(new Rect(right - cTotal, y, cTotal, ch), "Total", st.ColR, st.ColRD); right -= cTotal; }
                if (cDps > 0) { st.Draw(new Rect(right - cDps, y, cDps, ch), "DPS", st.ColR, st.ColRD); right -= cDps; }
                st.Draw(new Rect(x + bh + 6, y, right - x - bh - 8, ch), "Source", st.ColL, st.ColLD);
                y += ch;
            }

            bool icons = Settings.ShowIcons.Value;
            float chipW = icons ? bh : 0;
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
                float nx = x + chipW + 6, room = right - nx - 4;
                st.Draw(new Rect(nx, y, room, bh), r.Name, st.Body, st.BodyD);
                if (r.Marks != 0 && icons)
                {
                    // small marks after the name: the clock for damage over time, then each status this source applies
                    float mx = nx + Mathf.Min(r.NameW, room) + 5, ms = Mathf.Round(bh * 0.55f);
                    for (int k = 0; k < Names.StatusEnd && mx + ms < right; k++)
                    {
                        if ((r.Marks & (1 << k)) == 0) continue;
                        var ic = k == 0 ? Icons.Get(Ico.Dot) : Icons.Status(k);
                        var tint = k == 0 ? Txt.Main : Names.StatusColor[k];
                        Icons.Draw(new Rect(mx, y + (bh - ms) / 2, ms, ms), ic, tint, true);
                        mx += ms + 3;
                    }
                }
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
                st.Draw(new Rect(x + w * 0.4f, y, w * 0.6f - 6, sh), Settings.ShowStatusRate.Value ? "per second" : "applied", st.ColR, st.ColRD);
                y += sh + 4;
                float sRate = Settings.ShowStatusRate.Value ? 58 : 0, sTotal = Settings.ShowStatusTotal.Value ? 66 : 0;
                bool sIcons = Settings.ShowStatusIcons.Value;
                float schip = sIcons ? bh : 0;
                for (int i = 0; i < nStat; i++)
                {
                    var r = SRows[i];
                    var rowRect = new Rect(x, y, w, bh);
                    bool hot = paused && rowRect.Contains(mouse);
                    Gfx.Fill(new Rect(x + schip, y, w - schip, bh), new Color(0f, 0f, 0f, hot ? 0.45f : 0.25f));
                    if (sIcons)
                    {
                        Gfx.Fill(new Rect(x, y, bh, bh), r.Col);
                        Icons.Draw(new Rect(x + 3, y + 3, bh - 6, bh - 6), r.Chip, Gfx.Ink, false);
                    }
                    float rr = x + w - 4;
                    if (sTotal > 0) { st.Draw(new Rect(rr - sTotal, y, sTotal, bh), r.Stacks, st.Num, st.NumD); rr -= sTotal; }
                    if (sRate > 0) { st.Draw(new Rect(rr - sRate, y, sRate, bh), r.Rate, st.Num, st.NumD); rr -= sRate; }
                    float nameW = Mathf.Round(w * 0.36f), sx = x + schip + 6;
                    st.Draw(new Rect(sx, y, nameW, bh), r.Name, st.Body, st.BodyD);
                    float bx = sx + nameW + 4, bw = rr - bx - 6, segH = Mathf.Round(bh * 0.62f), by = y + (bh - segH) / 2;
                    for (int k = 0; k < 7 && bw > 4; k++)
                    {
                        float sw = bw * r.Seg[k];
                        if (sw < 1f) continue;
                        var seg = new Rect(bx, by, sw - 2, segH);
                        int type = Names.StatusType[k];
                        if (type >= 0) Gfx.Fill(seg, Names.DamageColor[type]); else Gfx.Fill(seg, new Color(0.5f, 0.5f, 0.5f, 0.6f));
                        if (k > 0 && sw >= segH + 4) Icons.Draw(new Rect(bx + (sw - 2 - segH * 0.8f) / 2, by + segH * 0.1f, segH * 0.8f, segH * 0.8f), Icons.Status(k), Gfx.Ink, false);
                        bx += sw;
                    }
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

            if (tipKind >= 0) TipBox.Draw(MakeTip(tipKind, tipId), tipAnchor, new Rect(0, 0, Screen.width / sc, Screen.height / sc), Settings.NumberSize.Value / 14f);
            GUI.matrix = saved;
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
            if (kind == 0)
            {
                var run = tipRun;
                switch (id)
                {
                    case 0:
                        t.Title = "Crit rate"; t.Icon = Icons.Get(Ico.Crit); t.Sub = Chips[0].Text + " of weapon hits crit";
                        if (run != null && run.Rolls > 0) t.Note = "The base chance the game rolled with averages " + Fmt.Pct(run.ChanceSum * 100.0 / run.Rolls) + ", so this shows whether your crits are running hot or cold.";
                        break;
                    case 1: t.Title = "Super crit rate"; t.Icon = Icons.Get(Ico.SuperCrit); t.IconTint = Txt.Value; t.Sub = "Crits past 100% chance"; t.Note = "Once crit chance passes 100%, a crit can roll again into a super crit for extra damage."; break;
                    case 2: t.Title = "Threat"; t.Icon = Icons.Get(Ico.Threat); t.IconTint = new Color(1f, 0.42f, 0.22f); t.Sub = "Highest threat this run"; t.Note = "Threat rises late in a run and makes enemies tougher."; break;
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
                var run = tipRun;
                t.Row(Fmt.Num(s.Total), "total, " + Fmt.Pct(run != null && run.Total > 0 ? s.Total * 100 / run.Total : 0) + " of all damage", Icons.Get(Ico.Dps), Txt.Value);
                t.Row(Fmt.Num(s.Dps), "DPS on average", Icons.Get(Ico.Dps), Txt.Value);
                if (s.Hits > 0) t.Row(Fmt.Pct(s.Crits * 100.0 / s.Hits), "crit rate over " + Fmt.Num(s.Hits) + " hits", Icons.Get(Ico.Crit));
                for (int k = 1; k < Names.StatusEnd; k++) if (s.Status[k] > 0) t.Row(Fmt.Num(s.Status[k]), Names.Status[k] + " applied", Icons.Status(k), Names.StatusColor[k]);
                t.Note = s.Kind == Kind.Dot
                    ? "The clock mark means damage over time: ticks of a status, grouped by damage type. The status counts on each weapon show who applied them."
                    : r.Marks != 0 ? "The small icons after the name are the statuses it applies." : null;
                return t;
            }
            var sr = SRows[id];
            t.Title = sr.Name; t.Icon = sr.Chip; t.IconTint = sr.Col; t.Accent = sr.Col; t.Sub = sr.Stacks + " status applications";
            for (int k = 1; k < Names.StatusEnd; k++) if (sr.Src.Status[k] > 0) t.Row(Fmt.Num(sr.Src.Status[k]), Names.Status[k], Icons.Status(k), Names.StatusColor[k]);
            if (sr.Src.Frozen > 0) t.Row(Fmt.Num(sr.Src.Frozen), "enemies frozen", Icons.Get(Ico.Frozen), Names.DamageColor[1]);
            t.Note = "The bar splits by status. Each status uses its damage type's color and icon.";
            return t;
        }

        public static string KindName(Kind k)
        {
            switch (k)
            {
                case Kind.Weapon: return "Weapon";
                case Kind.Dot: return "Damage over time";
                case Kind.Hazard: return "Hazard";
                case Kind.Untracked: return "Not attributed";
                case Kind.Direct: return "Melee";
                case Kind.Artifact: return "Artifact";
            }
            return "";
        }
    }
}
