// Author: Turtle-12
// Icons come from sprites the game already has loaded. They are never drawn from the game's own textures:
// the game unloads those between scenes and drawing a dead one crashes the process. Each icon is copied once,
// on the main thread, into a white silhouette texture this mod owns, and drawn white over a slightly larger
// black copy, the same look as the outlined text. The work is spread over frames, one copy or one slice of
// the sprite search per frame, so nothing here shows up as a stutter. Nothing is bundled. If an icon is not
// found the row simply has none.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;
using EGameState = GameController.EGameState;

namespace DamageTracker
{
    internal sealed class Icon
    {
        public Texture2D Tex;
    }

    internal static class Icons
    {
        private const string Melee = "Default Melee";
        private const int MeleeSlot = 6;

        private sealed class Job { public string Name; public int Type; public Sprite Sprite; }

        private static readonly Dictionary<string, Icon> Named = new();
        private static readonly HashSet<string> Asked = new();
        private static readonly Queue<Job> Jobs = new();
        private static readonly Icon[] Types = new Icon[6];
        private static readonly bool[] Queued = new bool[7];     // slots 0-5 are damage types, 6 is the pickaxe
        private static readonly Sprite[] Best = new Sprite[7];
        private static readonly int[] Score = new int[7];
        private static readonly StringBuilder Seen = new();
        private static readonly string[][] Words =
        {
            new[] { "kinetic" }, new[] { "cold", "cryo", "frost" }, new[] { "fire" },
            new[] { "acid" }, new[] { "plasma" }, new[] { "electr" }
        };
        private static Il2CppArrayBase<Sprite> pool;
        private static int at, scans, shown, logged, failures;
        private static float nextScan;
        private static bool broken;

        // Called when a source first appears. Only queues; the copy happens in Pump.
        public static void Remember(string name, Sprite sprite)
        {
            if (string.IsNullOrEmpty(name) || !Asked.Add(name)) return;
            if (sprite == null) { Tracker.LogOnce("noicon:" + name, "No icon found for source " + name); return; }
            Jobs.Enqueue(new Job { Name = name, Type = -1, Sprite = sprite });
        }

        public static Icon ByName(string name) => name != null && Named.TryGetValue(name, out var i) ? i : null;

        public static Icon Type(int type) => type >= 0 && type <= 5 ? Types[type] : null;

        // Runs from Update, never from OnGUI. One unit of work per frame.
        public static void Pump()
        {
            if (broken) return;
            long t = Perf.T();
            try
            {
                if (Jobs.Count > 0) Copy(Jobs.Dequeue());
                else Scan();
            }
            catch (Exception e)
            {
                Guard.Fail("Icons", e);
                if (++failures >= 3) { broken = true; Plugin.L.LogWarning("Icons are off for this session after repeated errors."); }
            }
            Perf.Add(Sec.IconPump, t);
        }

        // After a texture error in drawing: forget everything and search again.
        public static void Drop()
        {
            Named.Clear();
            Jobs.Clear();
            Array.Clear(Types, 0, Types.Length);
            Array.Clear(Queued, 0, Queued.Length);
            Array.Clear(Best, 0, Best.Length);
            Array.Clear(Score, 0, Score.Length);
            pool = null;
            scans = 0;
            nextScan = 0;
            Plugin.L.LogWarning("Icon textures were lost, searching for them again.");
        }

        public static void Draw(Rect r, Icon i)
        {
            if (i == null) return;
            var tex = i.Tex;
            if (tex == null) return;
            var old = GUI.color;
            if (Settings.TextEffect.Value != "None")
            {
                float o = Mathf.Max(1f, Mathf.Round(r.height * 0.07f));
                GUI.color = new Color(0f, 0f, 0f, old.a);
                Gfx.Tex(new Rect(r.x - o, r.y - o, r.width + 2f * o, r.height + 2f * o), tex);
            }
            GUI.color = new Color(1f, 1f, 1f, old.a);
            Gfx.Tex(r, tex);
            GUI.color = old;
        }

        private static void Copy(Job j)
        {
            var icon = Bake(j.Sprite);
            if (icon == null) { Tracker.LogOnce("nobake:" + j.Name, "Could not copy the icon for " + j.Name); return; }
            if (j.Type >= 0) Types[j.Type] = icon;
            else Named[j.Name] = icon;
        }

        private static Icon Bake(Sprite sp)
        {
            if (sp == null) return null;
            var tex = sp.texture;
            if (tex == null) return null;
            var tr = SpriteRect(sp);
            int w = Mathf.RoundToInt(tr.width), h = Mathf.RoundToInt(tr.height);
            if (w <= 0 || h <= 0 || w > 1024 || h > 1024) return null;
            float tw = tex.width, th = tex.height;
            var prev = RenderTexture.active;
            var rt = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32);
            try
            {
                Graphics.Blit(tex, rt, new Vector2(tr.width / tw, tr.height / th), new Vector2(tr.x / tw, tr.y / th));
                RenderTexture.active = rt;
                var copy = new Texture2D(w, h, TextureFormat.RGBA32, false);
                copy.ReadPixels(new Rect(0, 0, w, h), 0, 0);
                Whiten(copy, w, h);
                copy.filterMode = FilterMode.Bilinear;
                copy.hideFlags = HideFlags.HideAndDontSave;
                IL2CPP.il2cpp_gchandle_new(copy.Pointer, false); // keeps the object alive on the game's side of the interop
                return new Icon { Tex = copy };
            }
            finally
            {
                RenderTexture.active = prev;
                RenderTexture.ReleaseTemporary(rt);
            }
        }

        // Where the sprite sits in its texture. textureRect is missing from some installs' bindings, so each
        // property is read in its own method and the plain rect is the fallback.
        private static bool noTextureRect;

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static Rect TextureRectOf(Sprite sp) => sp.textureRect;

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static Rect PlainRectOf(Sprite sp) => sp.rect;

        private static Rect SpriteRect(Sprite sp)
        {
            if (!noTextureRect)
            {
                try { return TextureRectOf(sp); }
                catch (MissingMethodException) { noTextureRect = true; Plugin.L.LogInfo("Sprite.textureRect is not available here, using Sprite.rect"); }
            }
            return PlainRectOf(sp);
        }

        // Pure white with the sprite's own alpha. A sprite with an opaque backdrop keeps its brightness instead,
        // so it comes out gray and not as a white square.
        private static void Whiten(Texture2D t, int w, int h)
        {
            var px = t.GetPixels32();
            int n = px.Length;
            bool backdrop = px[0].a > 240 && px[w - 1].a > 240 && px[(h - 1) * w].a > 240 && px[n - 1].a > 240;
            for (int i = 0; i < n; i++)
            {
                var p = px[i];
                byte v = backdrop ? (byte)((p.r * 30 + p.g * 59 + p.b * 11) / 100) : (byte)255;
                px[i] = new Color32(v, v, v, p.a);
            }
            t.SetPixels32(px);
            t.Apply();
        }

        // ---- finding the damage type icons and the pickaxe among the loaded sprites ---------------

        private static bool Done()
        {
            for (int i = 0; i < Queued.Length; i++) if (!Queued[i]) return false;
            return true;
        }

        // Looks at a slice of the loaded sprites each frame, starting a few seconds into a run.
        private static void Scan()
        {
            if (Done() || (pool == null && scans >= 8)) return;
            if (pool == null)
            {
                if (Time.unscaledTime < nextScan || Tracker.State != EGameState.CORE || Tracker.Clock < 5f) return;
                nextScan = Time.unscaledTime + 30f;
                scans++;
                pool = Resources.FindObjectsOfTypeAll<Sprite>();
                at = 0;
                Perf.Note("sprite search " + scans + " of " + pool.Length + " sprites");
                return;
            }
            long end = Stopwatch.GetTimestamp() + Stopwatch.Frequency / 2000; // about half a millisecond a frame
            try
            {
                while (at < pool.Length && Stopwatch.GetTimestamp() < end)
                {
                    var sp = pool[at++];
                    if (sp != null) Consider(sp);
                }
            }
            catch (Exception e)
            {
                Plugin.L.LogWarning("Icon search stopped: " + e.Message);
                pool = null;
                return;
            }
            if (at < pool.Length) return;
            int count = pool.Length;
            pool = null;
            Finish(count);
        }

        private static void Consider(Sprite sp)
        {
            string name = sp.name, n = Norm(name);
            if (n.Length == 0) return;
            for (int t = 0; t < 6; t++)
            {
                if (Queued[t]) continue;
                bool hit = false;
                foreach (var w in Words[t]) if (n.Contains(w)) { hit = true; break; }
                if (!hit) continue;
                if (shown < 80) { Seen.Append(" [").Append(name).Append(']'); shown++; }
                int raw = Raw(n);
                if (raw >= 4 && raw * 100 - n.Length > Score[t]) { Score[t] = raw * 100 - n.Length; Best[t] = sp; }
            }
            if (n.Contains("pickaxe") || n.Contains("melee") || n.Contains("punch"))
            {
                if (shown < 80) { Seen.Append(" [").Append(name).Append(']'); shown++; }
                if (!Queued[MeleeSlot] && n.Contains("pickaxe"))
                {
                    int raw = 3 + Raw(n);
                    if (raw >= 1 && raw * 100 - n.Length > Score[MeleeSlot]) { Score[MeleeSlot] = raw * 100 - n.Length; Best[MeleeSlot] = sp; }
                }
            }
        }

        private static int Raw(string n)
        {
            int sc = 0;
            if (n.Contains("icon")) sc += 4;
            if (n.Contains("dmg") || n.Contains("damage")) sc += 3;
            if (n.Contains("type")) sc += 1;
            if (n.Contains("vfx") || n.Contains("particle") || n.Contains("glow") || n.Contains("flame") || n.Contains("spark") || n.Contains("bullet") ||
                n.Contains("beam") || n.Contains("projectile") || n.Contains("background") || n.Contains("frame") || n.Contains("trail") ||
                n.Contains("slash") || n.Contains("swing") || n.Contains("effect")) sc -= 6;
            return sc;
        }

        private static void Finish(int count)
        {
            for (int t = 0; t < 7; t++)
            {
                if (Queued[t] || Best[t] == null) continue;
                Queued[t] = true;
                string label = t < 6 ? Names.Damage[t] : Melee;
                Jobs.Enqueue(new Job { Name = label, Type = t < 6 ? t : -1, Sprite = Best[t] });
                Plugin.L.LogInfo((t < 6 ? "Damage type icon " : "Melee icon for ") + label + " = sprite " + Best[t].name);
            }
            Array.Clear(Best, 0, Best.Length);
            Array.Clear(Score, 0, Score.Length);
            if (!Done() && Seen.Length > 0 && logged < 2)
            {
                logged++;
                Plugin.L.LogInfo("Icon search " + scans + " looked at " + count + " sprites, names matching damage type, pickaxe, melee or punch:" + Seen);
            }
            Seen.Clear();
            shown = 0;
        }

        private static string Norm(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            var c = new char[s.Length];
            int n = 0;
            foreach (char ch in s) if (char.IsLetterOrDigit(ch)) c[n++] = char.ToLowerInvariant(ch);
            return new string(c, 0, n);
        }
    }
}
