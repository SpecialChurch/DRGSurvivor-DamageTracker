// Author: Turtle-12
// In run HUD. Rows are rebuilt four times a second; every frame only draws cached strings.

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Il2CppInterop.Runtime;
using UnityEngine;
using EGameState = GameController.EGameState;

namespace DamageTracker
{
    internal static class Gfx
    {
        // GUI.DrawTexture has several overloads and which ones exist in the generated game bindings depends on
        // the install. A missing one throws MissingMethodException when the calling method is first compiled, so
        // each overload lives in its own method and the first one that works is remembered.
        private static int drawMode;

        [MethodImpl(MethodImplOptions.NoInlining)] private static void Draw2(Rect r, Texture t) => GUI.DrawTexture(r, t);
        [MethodImpl(MethodImplOptions.NoInlining)] private static void Draw4(Rect r, Texture t) => GUI.DrawTexture(r, t, ScaleMode.StretchToFill, true);
        [MethodImpl(MethodImplOptions.NoInlining)] private static void Draw5(Rect r, Texture t) => GUI.DrawTexture(r, t, ScaleMode.StretchToFill, true, 0f);

        public static void Tex(Rect r, Texture t)
        {
            for (; ; )
            {
                try
                {
                    switch (drawMode)
                    {
                        case 0: Draw2(r, t); return;
                        case 1: Draw4(r, t); return;
                        default: Draw5(r, t); return;
                    }
                }
                catch (System.MissingMethodException)
                {
                    if (drawMode >= 2) throw;
                    drawMode++;
                    Plugin.L.LogWarning("GUI.DrawTexture overload not available in this install, using alternative " + drawMode);
                }
            }
        }

        public static void Fill(Rect r, Color c)
        {
            var old = GUI.color;
            GUI.color = c;
            Tex(r, Texture2D.whiteTexture);
            GUI.color = old;
        }

        private static readonly float[] GradientParts = { 0.85f, 0.60f, 0.35f };

        // Vertical gradient in the game's report colors: top color fading to the bottom color. The bottom color
        // fills the whole bar and a few translucent layers of the top color, each shorter than the last, are laid
        // over it. The layers overlap, so there are no seams between them at any scale.
        public static void Gradient(Rect r, int type, float alpha)
        {
            Color bottom = Names.DamageColor[type], top = Names.DamageTop[type];
            var old = GUI.color;
            bottom.a = alpha;
            GUI.color = bottom;
            Tex(r, Texture2D.whiteTexture);
            top.a = alpha * 0.30f;
            GUI.color = top;
            for (int i = 0; i < GradientParts.Length; i++) Tex(new Rect(r.x, r.y, r.width, r.height * GradientParts[i]), Texture2D.whiteTexture);
            GUI.color = old;
        }

        // A bar colored by what the damage was made of: one segment per damage type, as wide as that type's share.
        // dmg holds the damage per type. With nothing recorded the bar is a single color from the fallback type.
        public static void TypedBar(Rect bar, double[] dmg, int fallbackType, Color fallback, float alpha)
        {
            double sum = 0;
            if (dmg != null) for (int t = 0; t < 6; t++) sum += dmg[t];
            int parts = 0, only = -1;
            if (sum > 0) for (int t = 0; t < 6; t++) if (dmg[t] > 0 && dmg[t] / sum >= 0.004) { parts++; only = t; }
            if (parts <= 1)
            {
                int ty = parts == 1 ? only : fallbackType;
                if (ty >= 0) Gradient(bar, ty, alpha);
                else { fallback.a = alpha * 0.8f; Fill(bar, fallback); }
                return;
            }
            float x = bar.x, end = bar.xMax;
            for (int t = 0; t < 6; t++)
            {
                if (dmg[t] <= 0 || dmg[t] / sum < 0.004) continue;
                float w = (float)(bar.width * dmg[t] / sum);
                float xe = Mathf.Min(end, x + w);
                if (xe - x >= 0.5f)
                {
                    Gradient(new Rect(x, bar.y, xe - x, bar.height), t, alpha);
                    if (x > bar.x + 0.5f) Fill(new Rect(x, bar.y, 1f, bar.height), new Color(0f, 0f, 0f, 0.55f));
                }
                x = xe;
            }
        }

        // ---- lines ------------------------------------------------------------------------------
        // Drawn with the GPU line batch when it is available, since a rotated one pixel texture breaks up at
        // shallow and steep angles. If the batch cannot be set up it falls back to rotated bars.

        private static Material glMat;
        private static bool glBroken;

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool GlBegin()
        {
            if (glMat == null)
            {
                var sh = Shader.Find("Hidden/Internal-Colored");
                if (sh == null) return false;
                var m = new Material(sh);
                m.hideFlags = HideFlags.HideAndDontSave;
                m.SetInt("_SrcBlend", 5);
                m.SetInt("_DstBlend", 10);
                m.SetInt("_Cull", 0);
                m.SetInt("_ZWrite", 0);
                m.SetInt("_ZTest", 8);
                IL2CPP.il2cpp_gchandle_new(m.Pointer, false);
                glMat = m;
            }
            glMat.SetPass(0);
            GL.PushMatrix();
            GL.LoadPixelMatrix();
            GL.Begin(7); // quads
            return true;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        // The pixel matrix in OnGUI has its origin at the top left here, the same as the GUI, so points go in as they are.
        // (Flipping them with the screen height drew the whole graph upside down in 0.3.6.)
        private static void GlSegment(Vector2 a, Vector2 b, Color c, float w)
        {
            var d = b - a;
            float len = d.magnitude;
            if (len < 0.001f) return;
            var n = new Vector2(-d.y, d.x) * (w * 0.5f / len);
            GL.Color(c);
            GL.Vertex3(a.x + n.x, a.y + n.y, 0f);
            GL.Vertex3(a.x - n.x, a.y - n.y, 0f);
            GL.Vertex3(b.x - n.x, b.y - n.y, 0f);
            GL.Vertex3(b.x + n.x, b.y + n.y, 0f);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void GlEnd()
        {
            GL.End();
            GL.PopMatrix();
        }

        // A connected line through the first n points.
        public static void Lines(Vector2[] p, int n, Color c, float w)
        {
            if (n < 2) return;
            if (Settings.SmoothLines.Value && !glBroken)
            {
                bool began = false;
                try
                {
                    if (GlBegin())
                    {
                        began = true;
                        for (int i = 1; i < n; i++) GlSegment(p[i - 1], p[i], c, w);
                        GlEnd();
                        return;
                    }
                    glBroken = true;
                }
                catch (Exception e)
                {
                    glBroken = true;
                    Plugin.L.LogWarning("GPU line drawing is not available, using bars: " + e.Message);
                    if (began) { try { GL.PopMatrix(); } catch (Exception) { } }
                }
            }
            for (int i = 1; i < n; i++) Line(p[i - 1], p[i], c, w);
        }

        // Diagonal hazard stripes: flat bars, rotated, inside a clip.
        public static void Stripes(Rect r, Color a, Color b)
        {
            Fill(r, b);
            GUI.BeginClip(r);
            var saved = GUI.matrix;
            GUIUtility.RotateAroundPivot(-45f, Vector2.zero);
            float step = 14f, len = r.width + r.height;
            var old = GUI.color;
            GUI.color = a;
            for (float x = -r.height * 0.7072f - step; x < r.width * 0.7072f; x += step * 2f)
                Tex(new Rect(x, -len, step, len * 2f), Texture2D.whiteTexture);
            GUI.color = old;
            GUI.matrix = saved;
            GUI.EndClip();
        }

        // After a drawing error: put the GUI state back so the next frame starts clean.
        public static void Recover()
        {
            GUI.matrix = Matrix4x4.identity;
            GUI.color = Color.white;
        }

        public static void Rim(Rect r, Color c, float w)
        {
            Fill(new Rect(r.x, r.y, r.width, w), c);
            Fill(new Rect(r.x, r.yMax - w, r.width, w), c);
            Fill(new Rect(r.x, r.y, w, r.height), c);
            Fill(new Rect(r.xMax - w, r.y, w, r.height), c);
        }

        public static void Line(Vector2 a, Vector2 b, Color c, float w)
        {
            var d = b - a;
            float len = d.magnitude;
            if (len < 0.01f) return;
            var saved = GUI.matrix;
            GUIUtility.RotateAroundPivot(Mathf.Atan2(d.y, d.x) * Mathf.Rad2Deg, a);
            Fill(new Rect(a.x, a.y - w * 0.5f, len, w), c);
            GUI.matrix = saved;
        }
    }

    internal sealed class TextStyles
    {
        public GUIStyle Body, BodyD, Num, NumD, Head, HeadD, ColL, ColLD, ColR, ColRD, HeadK, Cen, CenK, Big, BigD;
        public int Effect, Thick;
        public Color BodyC, NumC, HeadC;
        private string key = "";
        private float checkAt;

        public bool Dirty()
        {
            if (Body != null && Time.unscaledTime < checkAt) return false;
            checkAt = Time.unscaledTime + 0.5f;
            var s = Fonts.Version + Settings.BodyFont.Value + Settings.NumberFont.Value + Settings.HeaderFont.Value + Settings.BodySize.Value + "," +
                    Settings.NumberSize.Value + "," + Settings.HeaderSize.Value + Settings.BodyColor.Value + Settings.NumberColor.Value + Settings.HeaderColor.Value;
            if (s == key && Body != null) return false;
            key = s;
            return true;
        }

        public void Build()
        {
            Effect = Settings.TextEffect.Value == "Shadow" ? 1 : Settings.TextEffect.Value == "Outline" ? 2 : 0;
            Thick = Settings.EffectThickness.Value;
            BodyC = Settings.Parse(Settings.BodyColor, Color.white);
            NumC = Settings.Parse(Settings.NumberColor, new Color(1f, 0.88f, 0.54f));
            HeadC = Settings.Parse(Settings.HeaderColor, new Color(1f, 0.69f, 0f));
            var body = Fonts.Get(Settings.BodyFont.Value);
            var num = Fonts.Get(Settings.NumberFont.Value);
            var head = Fonts.Get(Settings.HeaderFont.Value);
            int small = Mathf.Max(8, Settings.NumberSize.Value * 4 / 5);
            Body = Make(body, Settings.BodySize.Value, TextAnchor.MiddleLeft, BodyC);
            BodyD = Make(body, Settings.BodySize.Value, TextAnchor.MiddleLeft, Color.black);
            Num = Make(num, Settings.NumberSize.Value, TextAnchor.MiddleRight, NumC);
            NumD = Make(num, Settings.NumberSize.Value, TextAnchor.MiddleRight, Color.black);
            Head = Make(head, Settings.HeaderSize.Value, TextAnchor.MiddleLeft, HeadC);
            HeadD = Make(head, Settings.HeaderSize.Value, TextAnchor.MiddleLeft, Color.black);
            var dark = new Color(0.10f, 0.07f, 0.02f);
            HeadK = Make(head, Settings.HeaderSize.Value, TextAnchor.MiddleLeft, dark);
            Cen = Make(head, Settings.HeaderSize.Value - 2, TextAnchor.MiddleCenter, HeadC);
            CenK = Make(head, Settings.HeaderSize.Value - 2, TextAnchor.MiddleCenter, dark);
            Big = Make(head, Settings.HeaderSize.Value * 2, TextAnchor.MiddleCenter, BodyC);
            BigD = Make(head, Settings.HeaderSize.Value * 2, TextAnchor.MiddleCenter, Color.black);
            ColL = Make(num, small, TextAnchor.MiddleLeft, HeadC);
            ColLD = Make(num, small, TextAnchor.MiddleLeft, Color.black);
            ColR = Make(num, small, TextAnchor.MiddleRight, HeadC);
            ColRD = Make(num, small, TextAnchor.MiddleRight, Color.black);
        }

        private static GUIStyle Make(Font f, int size, TextAnchor a, Color c)
        {
            var s = new GUIStyle(GUI.skin.label) { fontSize = size, alignment = a, wordWrap = false, clipping = TextClipping.Clip };
            if (f != null) s.font = f;
            s.normal.textColor = c;
            return s;
        }

        // Passing a C# string to GUI.Label converts it to a game string on every call, and an outlined line is five
        // calls. The HUD has around 400 of them a frame, so that was hundreds of small allocations per frame and a
        // good share of the draw time. A GUIContent is converted once and reused: the same text comes back to the
        // same object, and the table is emptied when it gets large so it cannot grow over a long run.
        private static readonly Dictionary<string, GUIContent> Content = new();
        private static string lastText;
        private static GUIContent lastContent;
        private static bool contentBroken;

        [MethodImpl(MethodImplOptions.NoInlining)] private static void LabelC(Rect r, GUIContent c, GUIStyle s) => GUI.Label(r, c, s);
        [MethodImpl(MethodImplOptions.NoInlining)] private static GUIContent NewContent(string t) => new GUIContent(t);

        private static GUIContent ContentFor(string text)
        {
            if (contentBroken) return null;
            if (ReferenceEquals(text, lastText)) return lastContent;
            if (!Content.TryGetValue(text, out var c))
            {
                if (Content.Count >= 600) Content.Clear();
                try { c = NewContent(text); }
                catch (MissingMethodException) { contentBroken = true; return null; }
                Content[text] = c;
            }
            lastText = text;
            lastContent = c;
            return c;
        }

        private static void Lbl(Rect r, string text, GUIContent c, GUIStyle s)
        {
            if (c != null && !contentBroken)
            {
                try { LabelC(r, c, s); return; }
                catch (MissingMethodException) { contentBroken = true; Plugin.L.LogWarning("GUI.Label with GUIContent is not available in this install, using strings"); }
            }
            GUI.Label(r, text, s);
        }

        public void Draw(Rect r, string text, GUIStyle main, GUIStyle dark)
        {
            if (string.IsNullOrEmpty(text)) return;
            long t0 = Perf.T();
            var c = ContentFor(text);
            if (Effect == 1) Lbl(new Rect(r.x + Thick, r.y + Thick, r.width, r.height), text, c, dark);
            else if (Effect == 2)
            {
                float t = Thick;
                Lbl(new Rect(r.x - t, r.y - t, r.width, r.height), text, c, dark);
                Lbl(new Rect(r.x + t, r.y - t, r.width, r.height), text, c, dark);
                Lbl(new Rect(r.x - t, r.y + t, r.width, r.height), text, c, dark);
                Lbl(new Rect(r.x + t, r.y + t, r.width, r.height), text, c, dark);
            }
            Lbl(r, text, c, main);
            Perf.Sub(Sec.HudText, t0);
        }
    }

    internal static class Hud
    {
        private struct Row { public string Name, Total, Dps, Pct, Crit; public float Fill; public Color Col; public int Type; public Icon Icon; public double[] Mix; }
        private struct StatRow { public string Name, Stacks, Rate; public float[] Seg; public Icon Icon; }

        private static readonly Row[] Rows = new Row[24];
        private static readonly StatRow[] SRows = new StatRow[12];
        private static readonly List<SourceRec> Sorted = new(), StatList = new();
        private static readonly TextStyles Styles = new();
        private static int nRows, nStat;
        private static string title = "", sub = "", statLine = "";
        private static float nextBuild;

        public static void OnGUI()
        {
            if (!Settings.Enabled.Value || Tracker.Run == null || Tracker.State != EGameState.CORE) return;
            if (Event.current.type != EventType.Repaint) return;
            if (Settings.HideWhenPaused.Value && Time.timeScale <= 0f) return;
            long t = Perf.T();
            if (Time.unscaledTime >= nextBuild)
            {
                nextBuild = Time.unscaledTime + 0.25f;
                Rebuild();
                Perf.Add(Sec.Rebuild, t);
                t = Perf.T();
            }
            Draw();
            Perf.Add(Sec.HudDraw, t);
        }

        // Builds the text styles ahead of the first run, so fonts are looked up in the menu and not at run start.
        public static void Warm() { if (Styles.Dirty()) Styles.Build(); }

        private static void Rebuild()
        {
            if (Styles.Dirty()) Styles.Build();
            Tracker.Refresh();
            var run = Tracker.Run;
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
                    Mix = mix, Name = s.Name, Col = s.Color, Type = s.Type, Icon = IconFor(s), Total = Fmt.Num(s.Total), Dps = Fmt.Num(s.Dps), Pct = Fmt.Pct(pct),
                    Fill = share ? (float)(pct / 100) : top > 0 ? (float)(v / top) : 0,
                    Crit = s.Kind == Kind.Weapon && s.Hits > 0 ? Fmt.Pct(s.Crits * 100.0 / s.Hits) + (s.Supers > 0 ? " (" + Fmt.Pct(s.Supers * 100.0 / s.Hits) + ")" : "") : ""
                };
            }
            float clock = Mathf.Max(1f, Tracker.Clock);
            title = "DAMAGE";
            sub = Fmt.Num(total) + " total   " + Fmt.Num(total / clock) + " dps";
            statLine = run.Rolls > 0
                ? "Crit " + Fmt.Pct(run.Crits * 100.0 / run.Rolls) + " (base chance " + Fmt.Pct(run.ChanceSum * 100.0 / run.Rolls) + ")   Super " + Fmt.Pct(run.Supers * 100.0 / run.Rolls)
                : "";
            BuildStatus(run);
        }

        // Damage over time rows get their damage type icon, everything else its own icon if the game gave one.
        public static Icon IconFor(SourceRec s) => s.Kind == Kind.Dot ? Icons.Type(s.Type) : Icons.ByName(s.Name);

        private static void BuildStatus(Run run)
        {
            nStat = 0;
            if (!Settings.ShowStatus.Value) return;
            var list = StatList;
            list.Clear();
            foreach (var s in run.Sources) if (s.Stacks > 0) list.Add(s);
            list.Sort((a, b) => b.StackRate.CompareTo(a.StackRate));
            nStat = Mathf.Min(list.Count, Mathf.Min(Settings.StatusRows.Value, SRows.Length));
            double top = nStat > 0 && list[0].StackRate > 0 ? list[0].StackRate : 1;
            for (int i = 0; i < nStat; i++)
            {
                var s = list[i];
                // The bar length is the weapon's rate. Its colors are the mix of statuses we could type, scaled to the
                // game's own total. Grey is used only when none of its applications could be typed at all.
                double known = 0;
                for (int k = 1; k < Names.StatusEnd; k++) known += s.Status[k];
                double len = System.Math.Min(1.0, s.StackRate / top);
                var seg = SRows[i].Seg ?? new float[7];
                System.Array.Clear(seg, 0, 7);
                if (known > 0) for (int k = 1; k < Names.StatusEnd; k++) seg[k] = (float)(s.Status[k] / known * len);
                else seg[0] = (float)len;
                SRows[i] = new StatRow { Name = s.Name, Stacks = Fmt.Num(s.Stacks), Rate = Fmt.Num(s.StackRate), Seg = seg, Icon = IconFor(s) };
            }
        }

        private static void Draw()
        {
            var st = Styles;
            float sc = Settings.Scale.Value;
            float w = Settings.PanelWidth.Value, bh = Settings.BarHeight.Value, gap = Settings.RowGap.Value;
            float hh = Settings.HeaderSize.Value + 8, ch = Settings.NumberSize.Value * 0.8f + 8;
            bool head = Settings.ShowHeader.Value;
            float x = Mathf.Min(Screen.width * Settings.AnchorX.Value / sc, Screen.width / sc - w);
            float y = Screen.height * Settings.AnchorY.Value / sc;

            var saved = GUI.matrix;
            GUI.matrix = Matrix4x4.Scale(new Vector3(sc, sc, 1f));

            float h = hh + (Settings.ShowSummary.Value ? bh * 0.8f : 0) + (head ? ch : 0) + nRows * (bh + gap) + 4;
            if (nStat > 0) h += hh + (head ? ch : 0) + nStat * (bh + gap) + 4;
            Gfx.Fill(new Rect(x - 4, y - 2, w + 8, h + 4), new Color(0f, 0f, 0f, Settings.BackgroundOpacity.Value));

            st.Draw(new Rect(x + 4, y, w * 0.4f, hh), title, st.Head, st.HeadD);
            st.Draw(new Rect(x + w * 0.3f, y, w * 0.7f - 4, hh), sub, st.Num, st.NumD);
            y += hh;
            if (Settings.ShowSummary.Value)
            {
                st.Draw(new Rect(x + 4, y, w - 8, bh * 0.8f), statLine, st.Body, st.BodyD);
                y += bh * 0.8f;
            }

            float cTotal = Settings.ShowTotal.Value ? 70 : 0, cDps = Settings.ShowDps.Value ? 62 : 0;
            float cPct = Settings.ShowPercent.Value ? 44 : 0, cCrit = Settings.ShowCrit.Value ? 78 : 0;
            float sTotal = Settings.ShowStatusTotal.Value ? 66 : 0, sRate = Settings.ShowStatusRate.Value ? 66 : 0;
            if (head)
            {
                float right = x + w - 4;
                if (cCrit > 0) { st.Draw(new Rect(right - cCrit, y, cCrit, ch), "CRIT", st.ColR, st.ColRD); right -= cCrit; }
                if (cPct > 0) { st.Draw(new Rect(right - cPct, y, cPct, ch), "SHARE", st.ColR, st.ColRD); right -= cPct; }
                if (cTotal > 0) { st.Draw(new Rect(right - cTotal, y, cTotal, ch), "TOTAL", st.ColR, st.ColRD); right -= cTotal; }
                if (cDps > 0) { st.Draw(new Rect(right - cDps, y, cDps, ch), "DPS", st.ColR, st.ColRD); right -= cDps; }
                st.Draw(new Rect(x + 6, y, right - x - 8, ch), "SOURCE", st.ColL, st.ColLD);
                y += ch;
            }
            for (int i = 0; i < nRows; i++)
            {
                var r = Rows[i];
                Gfx.Fill(new Rect(x, y, w, bh), new Color(0f, 0f, 0f, 0.25f));
                Gfx.TypedBar(new Rect(x, y, w * Mathf.Clamp01(r.Fill), bh), r.Mix, r.Type, r.Col, 0.85f);
                float right = x + w - 4;
                if (cCrit > 0) { st.Draw(new Rect(right - cCrit, y, cCrit, bh), r.Crit, st.Num, st.NumD); right -= cCrit; }
                if (cPct > 0) { st.Draw(new Rect(right - cPct, y, cPct, bh), r.Pct, st.Num, st.NumD); right -= cPct; }
                if (cTotal > 0) { st.Draw(new Rect(right - cTotal, y, cTotal, bh), r.Total, st.Num, st.NumD); right -= cTotal; }
                if (cDps > 0) { st.Draw(new Rect(right - cDps, y, cDps, bh), r.Dps, st.Num, st.NumD); right -= cDps; }
                float nx = x + 6;
                if (r.Icon != null && Settings.ShowIcons.Value)
                {
                    Icons.Draw(new Rect(x + 3, y + 2, bh - 4, bh - 4), r.Icon);
                    nx += bh - 2;
                }
                st.Draw(new Rect(nx, y, right - nx - 2, bh), r.Name, st.Body, st.BodyD);
                y += bh + gap;
            }

            if (nStat > 0)
            {
                y += 4;
                st.Draw(new Rect(x + 4, y, w * 0.5f, hh), "STATUS", st.Head, st.HeadD);
                y += hh;
                if (head)
                {
                    float rr = x + w - 4;
                    if (sTotal > 0) { st.Draw(new Rect(rr - sTotal, y, sTotal, ch), "TOTAL", st.ColR, st.ColRD); rr -= sTotal; }
                    if (sRate > 0) { st.Draw(new Rect(rr - sRate, y, sRate, ch), "APS", st.ColR, st.ColRD); rr -= sRate; }
                    st.Draw(new Rect(x + 6, y, rr - x - 8, ch), "WEAPON", st.ColL, st.ColLD);
                    y += ch;
                }
                for (int i = 0; i < nStat; i++)
                {
                    var r = SRows[i];
                    Gfx.Fill(new Rect(x, y, w, bh), new Color(0f, 0f, 0f, 0.25f));
                    float sx = x;
                    for (int k = 0; k < 7; k++)
                    {
                        float sw = w * r.Seg[k];
                        if (sw < 0.5f) continue;
                        var seg = new Rect(sx, y, sw, bh);
                        int type = Names.StatusType[k];
                        if (type >= 0) Gfx.Gradient(seg, type, 0.85f);
                        else { var c = Names.StatusColor[0]; c.a = 0.6f; Gfx.Fill(seg, c); }
                        if (sx > x) Gfx.Fill(new Rect(sx, y, 1, bh), new Color(0f, 0f, 0f, 0.6f));
                        sx += sw;
                    }
                    float rr = x + w - 4;
                    if (sTotal > 0) { st.Draw(new Rect(rr - sTotal, y, sTotal, bh), r.Stacks, st.Num, st.NumD); rr -= sTotal; }
                    if (sRate > 0) { st.Draw(new Rect(rr - sRate, y, sRate, bh), r.Rate, st.Num, st.NumD); rr -= sRate; }
                    float sn = x + 6;
                    if (r.Icon != null && Settings.ShowStatusIcons.Value)
                    {
                        Icons.Draw(new Rect(x + 3, y + 2, bh - 4, bh - 4), r.Icon);
                        sn += bh - 2;
                    }
                    st.Draw(new Rect(sn, y, rr - sn - 2, bh), r.Name, st.Body, st.BodyD);
                    y += bh + gap;
                }
            }
            GUI.matrix = saved;
        }
    }
}
