// Authors: Turtle-12 & SlyVitality
// Drawing pieces shared by the HUD and the run review: fills, notched panels, gradients, typed bars, lines and areas,
// text styles on the game's fonts, and the tooltip box.

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Il2CppInterop.Runtime;
using UnityEngine;

namespace DamageTracker
{
    // Pauses the game's own UI input while the mod's UI has the mouse, so a click on the review or the HUD cannot reach a
    // game button behind it. The review and the HUD ask for it on their own; input comes back once neither wants it. The
    // event system that was turned off is the one turned back on, even if another has become current in between.
    internal static class UiBlock
    {
        public const int Review = 0, Hud = 1;
        private static int want;
        private static UnityEngine.EventSystems.EventSystem blocked;

        public static void Set(int who, bool on)
        {
            int was = want;
            want = on ? want | (1 << who) : want & ~(1 << who);
            if ((was != 0) == (want != 0)) return;
            try
            {
                if (want != 0)
                {
                    var es = UnityEngine.EventSystems.EventSystem.current;
                    if (es != null && es.enabled) { es.enabled = false; blocked = es; }
                    Tracker.LogOnce("evsys-off", "Game UI input paused (event system " + (es != null ? "found" : "not found") + ")");
                }
                else
                {
                    if (blocked != null) blocked.enabled = true;
                    blocked = null;
                    var cur = UnityEngine.EventSystems.EventSystem.current;
                    if (cur != null && !cur.enabled) cur.enabled = true;
                    Tracker.LogOnce("evsys-on", "Game UI input restored");
                }
            }
            catch (Exception ex) { blocked = null; Plugin.L.LogWarning("Could not change game UI input: " + ex.Message); }
        }
    }

    internal static class Gfx
    {
        public static readonly Color Amber = new Color(0.96f, 0.64f, 0.12f), AmberTop = new Color(0.97f, 0.70f, 0.24f), AmberLow = new Color(0.85f, 0.53f, 0.06f);
        public static readonly Color Ink = new Color(0.10f, 0.07f, 0.02f);

        // The 5 argument GUI.DrawTexture is the one the shorter overloads call into, so stripping keeps it. The 2 and 4
        // argument versions are gone from game 1.2.4p.
        public static void Tex(Rect r, Texture t) => GUI.DrawTexture(r, t, ScaleMode.StretchToFill, true, 0f);

        // The whole meter's Opacity setting while the meter draws, 1 everywhere else. Colored fills and GL shapes take it
        // from here; plain textures, icons and text take it from GUI.color, which the meter sets to the same alpha.
        public static float Alpha = 1f;

        public static void Tex(Rect r, Texture t, Color c)
        {
            var old = GUI.color;
            c.a *= Alpha;
            GUI.color = c;
            Tex(r, t);
            GUI.color = old;
        }

        public static void Fill(Rect r, Color c)
        {
            var old = GUI.color;
            c.a *= Alpha;
            GUI.color = c;
            Tex(r, Texture2D.whiteTexture);
            GUI.color = old;
        }

        // ---- small masks the mod draws itself ---------------------------------------------------------------

        private static Texture2D triTex, diagTex, discTex;

        private static Texture2D Mask(int s, Func<float, float, float> cover)
        {
            var px = new Color32[s * s];
            for (int y = 0; y < s; y++)
                for (int x = 0; x < s; x++)
                    px[y * s + x] = new Color32(255, 255, 255, (byte)(Mathf.Clamp01(cover(x + 0.5f, y + 0.5f)) * 255));
            var t = new Texture2D(s, s, TextureFormat.RGBA32, false);
            t.SetPixels32(px);
            t.Apply();
            t.filterMode = FilterMode.Bilinear;
            t.wrapMode = TextureWrapMode.Clamp;
            t.hideFlags = HideFlags.HideAndDontSave;
            IL2CPP.il2cpp_gchandle_new(t.Pointer, false);
            return t;
        }

        // Texture rows go up, so the lower right half of the corner square on screen is where x >= y here.
        private static Texture2D Tri => triTex ??= Mask(32, (x, y) => 0.5f + (x - y) / 1.4142f);
        private static Texture2D Diag => diagTex ??= Mask(16, (x, y) => 1.1f - Mathf.Abs(x - y) / 1.4142f);
        private static Texture2D DiscTex => discTex ??= Mask(32, (x, y) => 15.5f - Mathf.Sqrt((x - 16) * (x - 16) + (y - 16) * (y - 16)));

        public static void Disc(Vector2 c, float r, Color col) => Tex(new Rect(c.x - r, c.y - r, r * 2, r * 2), DiscTex, col);

        // A rectangle with its top left corner cut off at 45 degrees, the shape of the game's report panels.
        public static void NotchFill(Rect r, float n, Color c)
        {
            n = Mathf.Min(n, Mathf.Min(r.width, r.height));
            if (n < 1f) { Fill(r, c); return; }
            Fill(new Rect(r.x + n, r.y, r.width - n, n), c);
            Fill(new Rect(r.x, r.y + n, r.width, r.height - n), c);
            Tex(new Rect(r.x, r.y, n, n), Tri, c);
        }

        // The outline of the same shape: four edges that stop short of the corner, and the diagonal.
        public static void NotchRim(Rect r, float n, Color c, float w = 1f)
        {
            n = Mathf.Min(n, Mathf.Min(r.width, r.height));
            Fill(new Rect(r.x + n, r.y, r.width - n, w), c);
            Fill(new Rect(r.x, r.y + n, w, r.height - n), c);
            Fill(new Rect(r.xMax - w, r.y, w, r.height), c);
            Fill(new Rect(r.x, r.yMax - w, r.width, w), c);
            if (n >= 1f) Tex(new Rect(r.x, r.y, n, n), Diag, c);
        }

        // The amber header bar: a darker base with two lighter layers from the top, notched like its panel.
        public static void AmberBar(Rect r, float n)
        {
            NotchFill(r, n, AmberLow);
            var top = AmberTop;
            top.a = 0.55f;
            float h1 = Mathf.Max(n, r.height * 0.8f), h2 = Mathf.Max(n, r.height * 0.5f);
            NotchFill(new Rect(r.x, r.y, r.width, h1), n, top);
            NotchFill(new Rect(r.x, r.y, r.width, h2), n, top);
        }

        private static readonly Texture2D[] GradTex = new Texture2D[6];

        // Vertical gradient in the game's report colors, top color fading to the bottom color. Baked once per damage type
        // into a small texture, so a bar is one draw instead of four. The steps match the layered look of earlier versions:
        // the bottom color with up to three layers of the top color at 30% over the upper parts of the bar.
        private static Texture2D GradientTex(int type)
        {
            if (GradTex[type] != null) return GradTex[type];
            Color bottom = Names.DamageColor[type], top = Names.DamageTop[type];
            const int h = 32;
            var px = new Color32[h];
            for (int y = 0; y < h; y++)
            {
                float f = 1f - (y + 0.5f) / h; // 0 at the top of the bar
                int layers = (f < 0.35f ? 1 : 0) + (f < 0.60f ? 1 : 0) + (f < 0.85f ? 1 : 0);
                var c = bottom;
                for (int l = 0; l < layers; l++) c = new Color(c.r + (top.r - c.r) * 0.3f, c.g + (top.g - c.g) * 0.3f, c.b + (top.b - c.b) * 0.3f, 1f);
                px[y] = new Color32((byte)(Mathf.Clamp01(c.r) * 255f), (byte)(Mathf.Clamp01(c.g) * 255f), (byte)(Mathf.Clamp01(c.b) * 255f), 255);
            }
            var t = new Texture2D(1, h, TextureFormat.RGBA32, false);
            t.SetPixels32(px);
            t.Apply();
            t.filterMode = FilterMode.Point;
            t.wrapMode = TextureWrapMode.Clamp;
            t.hideFlags = HideFlags.HideAndDontSave;
            IL2CPP.il2cpp_gchandle_new(t.Pointer, false);
            return GradTex[type] = t;
        }

        public static void Gradient(Rect r, int type, float alpha) => Tex(r, GradientTex(type), new Color(1f, 1f, 1f, alpha));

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

        // ---- lines and areas ---------------------------------------------------------------------------
        // Drawn with the GPU line batch when it is available, since a rotated one pixel texture breaks up at
        // shallow and steep angles. If the batch cannot be set up, lines fall back to rotated bars and areas are skipped.

        private static Material glMat;
        private static bool glBroken;

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool GlBegin()
        {
            if (!GlMatrix.Available)
            {
                Plugin.L.LogWarning("GPU line drawing is not available (GL matrix calls are missing), using bars");
                return false;
            }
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
            GlMatrix.Push();
            GlMatrix.LoadPixelMatrix();
            GL.Begin(7); // quads
            return true;
        }

        // The pixel matrix in OnGUI has its origin at the top left here, the same as the GUI, so points go in as they are.
        // (Flipping them with the screen height drew the whole graph upside down in 0.3.6.)
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void GlSegment(Vector2 a, Vector2 b, Color c, float w)
        {
            var d = b - a;
            float len = d.magnitude;
            if (len < 0.001f) return;
            var n = new Vector2(-d.y, d.x) * (w * 0.5f / len);
            c.a *= Alpha;
            GL.Color(c);
            GL.Vertex3(a.x + n.x, a.y + n.y, 0f);
            GL.Vertex3(a.x - n.x, a.y - n.y, 0f);
            GL.Vertex3(b.x - n.x, b.y - n.y, 0f);
            GL.Vertex3(b.x + n.x, b.y + n.y, 0f);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void GlQuad(Vector2 a, Vector2 b, Vector2 c, Vector2 d, Color col)
        {
            col.a *= Alpha;
            GL.Color(col);
            GL.Vertex3(a.x, a.y, 0f);
            GL.Vertex3(b.x, b.y, 0f);
            GL.Vertex3(c.x, c.y, 0f);
            GL.Vertex3(d.x, d.y, 0f);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void GlEnd()
        {
            GL.End();
            GlMatrix.Pop();
        }

        private static bool UseGl => Settings.SmoothLines.Value && !glBroken;

        private static void GlFailed(Exception e, bool began)
        {
            glBroken = true;
            Plugin.L.LogWarning("GPU line drawing is not available, using bars: " + e.Message);
            if (began) { try { GlMatrix.Pop(); } catch (Exception) { } }
        }

        // A connected line through the first n points. on/off above zero make it dashed, with the pattern running on
        // across corners so a dashed line through many points still looks evenly dashed.
        public static void Lines(Vector2[] p, int n, Color c, float w, float on = 0f, float off = 0f)
        {
            if (n < 2) return;
            if (UseGl)
            {
                bool began = false;
                try
                {
                    if (GlBegin())
                    {
                        began = true;
                        Walk(p, n, c, w, on, off, true);
                        GlEnd();
                        return;
                    }
                    glBroken = true;
                }
                catch (Exception e) { GlFailed(e, began); }
            }
            Walk(p, n, c, w, on, off, false);
        }

        private static void Walk(Vector2[] p, int n, Color c, float w, float on, float off, bool gl)
        {
            if (on <= 0f || off <= 0f)
            {
                for (int i = 1; i < n; i++) { if (gl) GlSegment(p[i - 1], p[i], c, w); else Line(p[i - 1], p[i], c, w); }
                return;
            }
            // The place in the dash pattern is kept between 0 and one cycle, in doubles, and every step either moves along
            // the segment or flips between dash and gap. 0.5.1 kept a running float total instead: late in a long line it
            // stopped advancing on rounding, drew millions of slivers, and froze the game for minutes on the end screen.
            double cycle = on + off, ph = 0;
            for (int i = 1; i < n; i++)
            {
                Vector2 a = p[i - 1], b = p[i];
                double len = (b - a).magnitude;
                if (len < 0.001) continue;
                var dir = (b - a) / (float)len;
                double s = 0;
                for (int guard = 0; s < len && guard < 4096; guard++)
                {
                    bool dash = ph < on;
                    double step = (dash ? on : cycle) - ph;
                    if (step < 0.01) { ph = dash ? on : 0; continue; }
                    double e = Math.Min(len, s + step);
                    if (dash)
                    {
                        Vector2 pa = a + dir * (float)s, pb = a + dir * (float)e;
                        if (gl) GlSegment(pa, pb, c, w); else Line(pa, pb, c, w);
                    }
                    ph += e - s;
                    if (ph >= cycle - 0.01) ph = 0;
                    s = e;
                }
            }
        }

        // The area between a line and a flat baseline, filled. Skipped when the GPU batch is not available.
        public static void Area(Vector2[] top, int n, float baseY, Color c)
        {
            if (n < 2 || !UseGl) return;
            bool began = false;
            try
            {
                if (!GlBegin()) { glBroken = true; return; }
                began = true;
                for (int i = 1; i < n; i++)
                    GlQuad(new Vector2(top[i - 1].x, baseY), top[i - 1], top[i], new Vector2(top[i].x, baseY), c);
                GlEnd();
            }
            catch (Exception e) { GlFailed(e, began); }
        }

        // The area between two lines over the same x positions, for stacked areas.
        public static void Band(Vector2[] top, Vector2[] bottom, int n, Color c)
        {
            if (n < 2 || !UseGl) return;
            bool began = false;
            try
            {
                if (!GlBegin()) { glBroken = true; return; }
                began = true;
                for (int i = 1; i < n; i++) GlQuad(bottom[i - 1], top[i - 1], top[i], bottom[i], c);
                GlEnd();
            }
            catch (Exception e) { GlFailed(e, began); }
        }

        // Diagonal hazard stripes, as slanted quads on the GPU. Only whole stripes are drawn, so nothing reaches outside r.
        // (Rotated bars inside a clip, the old way, are not clipped correctly by IMGUI and spilled above the header in 0.5.4.)
        public static void Stripes(Rect r, Color a, Color b)
        {
            Fill(r, b);
            if (!UseGl || r.height < 2f) return;
            float h = r.height, step = Mathf.Max(6f, h * 0.6f);
            bool began = false;
            try
            {
                if (!GlBegin()) { glBroken = true; return; }
                began = true;
                for (float x = r.x; x + h + step <= r.xMax; x += step * 2f)
                    GlQuad(new Vector2(x, r.yMax), new Vector2(x + h, r.y), new Vector2(x + h + step, r.y), new Vector2(x + step, r.yMax), a);
                GlEnd();
            }
            catch (Exception e) { GlFailed(e, began); }
        }

        // After a drawing error: put the GUI state back so the next frame starts clean.
        public static void Recover()
        {
            GUI.matrix = Matrix4x4.identity;
            Alpha = 1f;
            GUI.color = Color.white;
            GUI.contentColor = Color.white;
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
            GuiXform.RotateAroundPivot(Mathf.Atan2(d.y, d.x) * MathC.Rad2Deg, a);
            Fill(new Rect(a.x, a.y - w * 0.5f, len, w), c);
            GUI.matrix = saved;
        }
    }

    // The HUD's text styles, built from the size and color settings at the HUD's scale. Text is drawn with an optional
    // shadow or outline.
    //
    // The HUD lays itself out in panel units under a scale matrix. Text drawn under that matrix is rasterized at the
    // unscaled size and then stretched, which blurs it, and an effect offset of one unit lands between pixels. So while the
    // HUD draws, text is only collected (Begin), and Flush draws it after the matrix is reset: in screen pixels, with fonts
    // built at the scaled size and every copy on whole pixels.
    internal sealed class TextStyles
    {
        public GUIStyle Body, BodyD, Num, NumD, Head, HeadD, ColL, ColLD, ColR, ColRD, HeadK, NumK, Cen, CenK, Big, BigD, Small, SmallD;
        public int Effect, Thick;
        public float Sc = 1f;   // the HUD scale the font sizes were built for
        public Color BodyC, NumC, HeadC;
        private string key = "";
        private float checkAt;

        public bool Dirty()
        {
            if (Body != null && Time.unscaledTime < checkAt) return false;
            checkAt = Time.unscaledTime + 0.5f;
            var s = Settings.BodySize.Value + "," + Settings.NumberSize.Value + "," + Settings.HeaderSize.Value + Settings.BodyColor.Value +
                    Settings.NumberColor.Value + Settings.HeaderColor.Value + Settings.TextEffect.Value + Settings.EffectThickness.Value + "," +
                    GameFonts.Version + Settings.UseGameFonts.Value + "," + Settings.Scale.Value;
            if (s == key && Body != null) return false;
            key = s;
            return true;
        }

        public void Build()
        {
            Effect = Settings.TextEffect.Value == "Shadow" ? 1 : Settings.TextEffect.Value == "Outline" ? 2 : 0;
            Thick = Mathf.Clamp(Settings.EffectThickness.Value, 1, 3);
            Sc = Mathf.Max(0.1f, Settings.Scale.Value);
            BodyC = Settings.Parse(Settings.BodyColor, Color.white);
            NumC = Settings.Parse(Settings.NumberColor, new Color(1f, 0.88f, 0.54f));
            HeadC = Settings.Parse(Settings.HeaderColor, new Color(1f, 0.69f, 0f));
            Font body = GameFonts.Body, head = GameFonts.Head;
            int small = S(Mathf.Max(8, Settings.NumberSize.Value * 4 / 5)), bs = S(Settings.BodySize.Value), ns = S(Settings.NumberSize.Value), hs = S(Settings.HeaderSize.Value);
            Body = Make(body, bs, TextAnchor.MiddleLeft, BodyC);
            BodyD = Make(body, bs, TextAnchor.MiddleLeft, Color.black);
            Num = Make(body, ns, TextAnchor.MiddleRight, NumC);
            NumD = Make(body, ns, TextAnchor.MiddleRight, Color.black);
            Head = Make(head, hs, TextAnchor.MiddleLeft, HeadC);
            HeadD = Make(head, hs, TextAnchor.MiddleLeft, Color.black);
            HeadK = Make(head, hs, TextAnchor.MiddleLeft, Gfx.Ink);
            NumK = Make(body, ns, TextAnchor.MiddleRight, Gfx.Ink);
            Cen = Make(head, S(Settings.HeaderSize.Value - 2), TextAnchor.MiddleCenter, HeadC);
            CenK = Make(head, S(Settings.HeaderSize.Value - 2), TextAnchor.MiddleCenter, Gfx.Ink);
            Big = Make(head, S(Settings.HeaderSize.Value * 2), TextAnchor.MiddleCenter, BodyC);
            BigD = Make(head, S(Settings.HeaderSize.Value * 2), TextAnchor.MiddleCenter, Color.black);
            ColL = Make(body, small, TextAnchor.MiddleLeft, HeadC);
            ColLD = Make(body, small, TextAnchor.MiddleLeft, Color.black);
            ColR = Make(body, small, TextAnchor.MiddleRight, HeadC);
            ColRD = Make(body, small, TextAnchor.MiddleRight, Color.black);
            Small = Make(body, small, TextAnchor.MiddleLeft, BodyC);
            SmallD = Make(body, small, TextAnchor.MiddleLeft, Color.black);
        }

        private int S(int size) => Mathf.Max(6, Mathf.RoundToInt(size * Sc));

        private static GUIStyle Make(Font f, int size, TextAnchor a, Color c)
        {
            var s = new GUIStyle(GUI.skin.label) { fontSize = size, alignment = a, wordWrap = false };
            StyleProps.SetClipping(s, TextClipping.Clip);
            StyleProps.SetFont(s, f);
            s.normal.textColor = c;
            return s;
        }

        // Passing a C# string to GUI.Label converts it to a game string on every call, and an outlined line is five
        // calls. A GUIContent is converted once and reused: the same text comes back to the same object, and the
        // table is emptied when it gets large so it cannot grow over a long run.
        private static readonly Dictionary<string, GUIContent> Contents = new();
        private static string lastText;
        private static GUIContent lastContent;
        private static bool contentBroken;

        // GUIStyle.Draw is what GUI.Label ends in. Called directly it skips the label's checks (that it is inside OnGUI,
        // which event it is, the tooltip text), which matters with nine copies per outlined line. Everything that draws
        // text here runs on the repaint event only, which Draw requires.
        private static bool drawBroken;

        private static void LabelC(Rect r, GUIContent c, GUIStyle s)
        {
            if (!drawBroken)
            {
                try { StyleDraw(r, c, s); return; }
                catch (MissingMethodException) { drawBroken = true; }
            }
            GuiLabel(r, c, s);
        }

        [MethodImpl(MethodImplOptions.NoInlining)] private static void StyleDraw(Rect r, GUIContent c, GUIStyle s) => s.Draw(r, c, false, false, false, false);
        [MethodImpl(MethodImplOptions.NoInlining)] private static void GuiLabel(Rect r, GUIContent c, GUIStyle s) => GUI.Label(r, c, s);
        [MethodImpl(MethodImplOptions.NoInlining)] private static GUIContent NewContent(string t) => new GUIContent(t);

        public static GUIContent Content(string text)
        {
            if (contentBroken) return null;
            if (ReferenceEquals(text, lastText)) return lastContent;
            if (!Contents.TryGetValue(text, out var c))
            {
                if (Contents.Count >= 2000) Contents.Clear();
                try { c = NewContent(text); }
                catch (MissingMethodException) { contentBroken = true; return null; }
                Contents[text] = c;
            }
            lastText = text;
            lastContent = c;
            return c;
        }

        public static void Lbl(Rect r, string text, GUIStyle s)
        {
            var c = Content(text);
            if (c != null && !contentBroken)
            {
                try { LabelC(r, c, s); return; }
                catch (MissingMethodException) { contentBroken = true; Plugin.L.LogWarning("GUI.Label with GUIContent is not available in this install, using strings"); }
            }
            GUI.Label(r, text, s);
        }

        private struct Cmd { public Rect R; public string Text; public GUIStyle Main, Dark; }
        private readonly List<Cmd> queue = new();
        private bool queuing;

        public void Begin() { queue.Clear(); queuing = true; }

        // Draws what was collected since Begin, in screen pixels. Call with the GUI matrix back at identity.
        public void Flush()
        {
            queuing = false;
            for (int i = 0; i < queue.Count; i++)
            {
                var c = queue[i];
                var r = c.R;
                float x0 = Mathf.Round(r.x * Sc), y0 = Mathf.Round(r.y * Sc);
                DrawNow(new Rect(x0, y0, Mathf.Round(r.xMax * Sc) - x0, Mathf.Round(r.yMax * Sc) - y0), c.Text, c.Main, c.Dark);
            }
            queue.Clear();
        }

        // Text with the shadow or outline setting, in panel units while collecting.
        public void Draw(Rect r, string text, GUIStyle main, GUIStyle dark)
        {
            if (string.IsNullOrEmpty(text)) return;
            if (queuing) { queue.Add(new Cmd { R = r, Text = text, Main = main, Dark = dark }); return; }
            DrawNow(r, text, main, dark);
        }

        // Text with no effect, for dark text on the amber header.
        public void Plain(Rect r, string text, GUIStyle style) => Draw(r, text, style, null);

        // The effect is eight dark copies one ring of whole pixels out (diagonals a little closer, so the ring is round),
        // under the text. Shadow is faint copies, a soft edge centered on the letters; outline is near opaque.
        private void DrawNow(Rect r, string text, GUIStyle main, GUIStyle dark)
        {
            long t0 = Perf.T();
            if (Effect != 0 && dark != null)
            {
                int t = Thick, d = Mathf.Max(1, Mathf.RoundToInt(t * 0.71f));
                var old = GUI.contentColor;
                GUI.contentColor = new Color(1f, 1f, 1f, Effect == 1 ? 0.4f : 0.95f);
                Lbl(new Rect(r.x - t, r.y, r.width, r.height), text, dark);
                Lbl(new Rect(r.x + t, r.y, r.width, r.height), text, dark);
                Lbl(new Rect(r.x, r.y - t, r.width, r.height), text, dark);
                Lbl(new Rect(r.x, r.y + t, r.width, r.height), text, dark);
                Lbl(new Rect(r.x - d, r.y - d, r.width, r.height), text, dark);
                Lbl(new Rect(r.x + d, r.y - d, r.width, r.height), text, dark);
                Lbl(new Rect(r.x - d, r.y + d, r.width, r.height), text, dark);
                Lbl(new Rect(r.x + d, r.y + d, r.width, r.height), text, dark);
                GUI.contentColor = old;
            }
            Lbl(r, text, main);
            Perf.Sub(Sec.HudText, t0);
        }
    }

    // Text for the run review and tooltips: white styles by face, size and alignment, colored per call.
    internal static class Txt
    {
        public const int Body = 0, Head = 1;
        public static readonly Color Main = new Color(0.91f, 0.93f, 0.94f), Dim = new Color(0.62f, 0.69f, 0.71f), Faint = new Color(0.44f, 0.51f, 0.53f), Value = new Color(1f, 0.88f, 0.54f);
        private static readonly Dictionary<int, GUIStyle> Cache = new();
        private static int ver = -1;

        public static GUIStyle Get(int face, int size, TextAnchor a, bool wrap = false)
        {
            int v = GameFonts.Version * 2 + (Settings.UseGameFonts.Value ? 1 : 0);
            if (v != ver) { Cache.Clear(); ver = v; }
            size = Mathf.Clamp(size, 6, 200);
            int key = (face << 28) | ((int)a << 20) | ((wrap ? 1 : 0) << 19) | size;
            if (Cache.TryGetValue(key, out var s)) return s;
            s = new GUIStyle(GUI.skin.label) { fontSize = size, alignment = a, wordWrap = wrap };
            StyleProps.SetClipping(s, TextClipping.Overflow);
            StyleProps.SetFont(s, face == Head ? GameFonts.Head : GameFonts.Body);
            s.normal.textColor = Color.white;
            s.padding.left = 0; s.padding.right = 0; s.padding.top = 0; s.padding.bottom = 0;
            Cache[key] = s;
            return s;
        }

        public static void Draw(Rect r, string text, int face, int size, Color c, TextAnchor a = TextAnchor.MiddleLeft, bool shadow = false)
        {
            if (string.IsNullOrEmpty(text)) return;
            var st = Get(face, size, a);
            var old = GUI.contentColor;
            if (shadow)
            {
                GUI.contentColor = new Color(0f, 0f, 0f, c.a * 0.85f);
                TextStyles.Lbl(new Rect(r.x + 1, r.y + 1, r.width, r.height), text, st);
            }
            GUI.contentColor = c;
            TextStyles.Lbl(r, text, st);
            GUI.contentColor = old;
        }

        public static void Wrapped(Rect r, string text, int size, Color c)
        {
            if (string.IsNullOrEmpty(text)) return;
            var old = GUI.contentColor;
            GUI.contentColor = c;
            TextStyles.Lbl(r, text, Get(Body, size, TextAnchor.UpperLeft, true));
            GUI.contentColor = old;
        }

        [MethodImpl(MethodImplOptions.NoInlining)] private static float CalcW(GUIStyle s, GUIContent c) => s.CalcSize(c).x;
        [MethodImpl(MethodImplOptions.NoInlining)] private static float CalcH(GUIStyle s, GUIContent c, float w) => s.CalcHeight(c, w);
        private static bool noCalc;

        public static float Width(string text, int face, int size)
        {
            if (string.IsNullOrEmpty(text)) return 0f;
            if (!noCalc)
            {
                try { var c = TextStyles.Content(text); if (c != null) return CalcW(Get(face, size, TextAnchor.MiddleLeft), c); }
                catch (Exception) { noCalc = true; }
            }
            return text.Length * size * (face == Head ? 0.55f : 0.48f);
        }

        public static float Height(string text, int size, float width)
        {
            if (string.IsNullOrEmpty(text)) return 0f;
            if (!noCalc)
            {
                try { var c = TextStyles.Content(text); if (c != null) return CalcH(Get(Body, size, TextAnchor.UpperLeft, true), c, width); }
                catch (Exception) { noCalc = true; }
            }
            float perLine = Mathf.Max(1f, width / (size * 0.5f));
            return Mathf.Ceil(text.Length / perLine) * size * 1.3f;
        }

        public static string Clip(string s, int max) => s == null || s.Length <= max ? s : s.Substring(0, Mathf.Max(1, max - 2)) + "..";
    }

    // ---- tooltips ---------------------------------------------------------------------------------

    internal sealed class TipRow
    {
        public string Value, Label;
        public Icon Icon;
        public Color Tint = Color.white;
        public bool LineKey, Dashed;
    }

    internal sealed class TipData
    {
        public string Title, Sub, Note;
        public Icon Icon;
        public Color IconTint = Color.white, Accent = Gfx.Amber;
        public readonly List<TipRow> Rows = new();

        public TipData Row(string value, string label, Icon icon = null, Color? tint = null)
        {
            Rows.Add(new TipRow { Value = value, Label = label, Icon = icon, Tint = tint ?? Color.white });
            return this;
        }

        public TipData Key(string value, string label, Color c, bool dashed)
        {
            Rows.Add(new TipRow { Value = value, Label = label, Tint = c, LineKey = true, Dashed = dashed });
            return this;
        }
    }

    // Tooltip box: icon, title and subtitle on a header strip, rows as "Label: value", and an optional note. The labels are
    // in the dim color and the values line up in one column after the widest label. A row with only a label, or only a
    // value, is that text alone. The box is as wide as its longest line needs, within limits. A label or value that still
    // does not fit wraps inside its column, and its row grows to match.
    internal static class TipBox
    {
        private const int MaxRows = 64;
        private static readonly float[] RowH = new float[MaxRows], LabW = new float[MaxRows], ValW = new float[MaxRows];
        private static readonly string[] LabText = new string[MaxRows];

        public static void Draw(TipData t, Rect anchor, Rect bounds, float u)
        {
            if (t == null) return;
            float pad = 10f * u, rh = 21f * u, kw = 15f * u, gap = 8f * u, head = (t.Sub != null ? 44f : 32f) * u;
            int fs = Mathf.RoundToInt(13f * u), fsSmall = Mathf.RoundToInt(12f * u), fsHead = Mathf.RoundToInt(15f * u);
            float iconW = t.Icon != null ? 26f * u : 0f;
            int n = Mathf.Min(t.Rows.Count, MaxRows);

            float titleW = Txt.Width(t.Title, Txt.Head, fsHead), subW = t.Sub != null ? Txt.Width(t.Sub, Txt.Body, fsSmall) : 0f;
            float w = Mathf.Max(titleW, subW) + iconW + pad * 2, col = 0f;
            for (int i = 0; i < n; i++)
            {
                var row = t.Rows[i];
                bool hasL = !string.IsNullOrEmpty(row.Label), hasV = !string.IsNullOrEmpty(row.Value);
                LabText[i] = hasL && hasV ? row.Label + ":" : (hasL ? row.Label : null);
                LabW[i] = LabText[i] != null ? Txt.Width(LabText[i], Txt.Body, fs) : 0f;
                ValW[i] = hasV ? Txt.Width(row.Value, Txt.Body, fs) : 0f;
                if (hasL && hasV) col = Mathf.Max(col, LabW[i]);
            }
            for (int i = 0; i < n; i++)
            {
                bool both = LabW[i] > 0 && ValW[i] > 0;
                w = Mathf.Max(w, pad * 2 + kw + gap + (both ? col + gap + ValW[i] : LabW[i] + ValW[i]) + 2f * u);
            }
            w = Mathf.Clamp(w, 260f * u, Mathf.Max(200f * u, Mathf.Min(420f * u, bounds.width - 8f)));

            float lineH = fs * 1.25f, h = head + 8f * u, inner = w - pad * 2 - kw - gap;
            col = Mathf.Min(col, inner * 0.62f);
            float valCol = inner - col - gap;
            for (int i = 0; i < n; i++)
            {
                bool both = LabW[i] > 0 && ValW[i] > 0;
                float lh = rh, vh = rh;
                if (both)
                {
                    if (LabW[i] > col) lh = Txt.Height(LabText[i], fs, col) + (rh - lineH);
                    if (ValW[i] > valCol) vh = Txt.Height(t.Rows[i].Value, fs, valCol) + (rh - lineH);
                }
                else if (LabW[i] + ValW[i] > inner) lh = Txt.Height(LabText[i] ?? t.Rows[i].Value, fs, inner) + (rh - lineH);
                RowH[i] = Mathf.Max(rh, Mathf.Max(lh, vh));
                h += RowH[i];
            }
            float noteH = t.Note != null ? Txt.Height(t.Note, fsSmall, w - pad * 2) + 12f * u : 0f;
            h += noteH + 4f * u;

            float x = anchor.xMax + 12f * u;
            if (x + w > bounds.xMax) x = anchor.x - 12f * u - w;
            x = Mathf.Max(bounds.x + 4f, x);
            float y = Mathf.Clamp(anchor.y - 4f * u, bounds.y + 4f, Mathf.Max(bounds.y + 4f, bounds.yMax - h - 4f));
            var r = new Rect(x, y, w, h);
            Gfx.Fill(new Rect(r.x + 5f * u, r.y + 5f * u, r.width, r.height), new Color(0f, 0f, 0f, 0.5f));
            Gfx.Fill(r, new Color(0.024f, 0.047f, 0.055f, 0.98f));
            Gfx.Fill(new Rect(r.x, r.y, r.width, head), new Color(0.075f, 0.125f, 0.118f, 1f));
            Gfx.Rim(r, t.Accent, 1f);
            float tx = r.x + pad;
            if (t.Icon != null) { float s = 18f * u; Icons.Draw(new Rect(tx, r.y + (head - s) / 2, s, s), t.Icon, t.IconTint, false); tx += iconW; }
            // A title or subtitle wider than the widest box shrinks to fit rather than running past the edge.
            float room = r.xMax - tx - pad;
            int fsT = Fit(titleW, room, fsHead), fsS = Fit(subW, room, fsSmall);
            if (t.Sub != null)
            {
                Txt.Draw(new Rect(tx, r.y + 5f * u, room, 20f * u), t.Title, Txt.Head, fsT, Color.white);
                Txt.Draw(new Rect(tx, r.y + 24f * u, room, 16f * u), t.Sub, Txt.Body, fsS, Txt.Dim);
            }
            else Txt.Draw(new Rect(tx, r.y, room, head), t.Title, Txt.Head, fsT, Color.white);
            float yy = r.y + head + 5f * u;
            for (int i = 0; i < n; i++)
            {
                var row = t.Rows[i];
                float lx = r.x + pad;
                if (row.LineKey)
                {
                    var c = row.Tint;
                    if (row.Dashed) { Gfx.Fill(new Rect(lx, yy + rh / 2 - 1, kw * 0.4f, 2.5f * u), c); Gfx.Fill(new Rect(lx + kw * 0.6f, yy + rh / 2 - 1, kw * 0.4f, 2.5f * u), c); }
                    else Gfx.Fill(new Rect(lx, yy + rh / 2 - 1, kw, 2.5f * u), c);
                }
                else if (row.Icon != null) Icons.Draw(new Rect(lx, yy + (rh - 14f * u) / 2, 14f * u, 14f * u), row.Icon, row.Tint, false);
                lx += kw + gap;
                bool both = LabW[i] > 0 && ValW[i] > 0;
                if (both)
                {
                    Cell(new Rect(lx, yy, col, RowH[i]), LabText[i], LabW[i], fs, Txt.Dim, rh, lineH);
                    Cell(new Rect(lx + col + gap, yy, valCol, RowH[i]), row.Value, ValW[i], fs, Color.white, rh, lineH);
                }
                else if (LabText[i] != null) Cell(new Rect(lx, yy, inner, RowH[i]), LabText[i], LabW[i], fs, Txt.Dim, rh, lineH);
                else Cell(new Rect(lx, yy, inner, RowH[i]), row.Value, ValW[i], fs, Color.white, rh, lineH);
                yy += RowH[i];
            }
            if (t.Note != null)
            {
                Gfx.Fill(new Rect(r.x + pad, yy + 4f * u, w - pad * 2, 1f), new Color(1f, 1f, 1f, 0.08f));
                Txt.Wrapped(new Rect(r.x + pad, yy + 9f * u, w - pad * 2, noteH), t.Note, fsSmall, Txt.Dim);
            }
        }

        // One line when it fits, wrapped from the top of the row when it does not.
        private static void Cell(Rect r, string text, float width, int fs, Color c, float rh, float lineH)
        {
            if (width <= r.width) Txt.Draw(new Rect(r.x, r.y, r.width, rh), text, Txt.Body, fs, c);
            else Txt.Wrapped(new Rect(r.x, r.y + (rh - lineH) / 2, r.width, r.height), text, fs, c);
        }

        private static int Fit(float width, float room, int size) => width > room && width > 0 ? Mathf.Max(8, Mathf.FloorToInt(size * room / width)) : size;
    }
}
