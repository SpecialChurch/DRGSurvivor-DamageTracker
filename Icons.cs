// Author: Turtle-12
// Icons come from sprites the game already has loaded, but they are never drawn straight from the game's textures:
// the game unloads those between scenes and drawing a dead one crashes the process. Each icon is copied once
// into a texture this mod owns (on the main thread, in Update), and only that copy is ever drawn.
// Nothing is bundled. If an icon is not found or cannot be copied the row simply has none.

using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace DamageTracker
{
    internal sealed class Icon
    {
        public Texture2D Tex;
    }

    internal static class Icons
    {
        private static readonly Dictionary<string, Icon> Named = new();
        private static readonly HashSet<string> Asked = new();
        private static readonly List<KeyValuePair<string, Sprite>> Pending = new();
        private static readonly Icon[] Types = new Icon[6];
        private static readonly string[][] Words =
        {
            new[] { "kinetic" }, new[] { "cold", "cryo", "frost" }, new[] { "fire" },
            new[] { "acid" }, new[] { "plasma" }, new[] { "electr" }
        };
        private static float nextScan;
        private static int scans;
        private static bool bakeBroken;

        // Called from hooks when a source first appears. Only queues; the copy happens in Pump.
        public static void Remember(string name, Sprite sprite)
        {
            if (string.IsNullOrEmpty(name) || !Asked.Add(name)) return;
            if (sprite == null) { Tracker.LogOnce("noicon:" + name, "No icon found for source " + name); return; }
            Pending.Add(new KeyValuePair<string, Sprite>(name, sprite));
        }

        public static Icon ByName(string name) => name != null && Named.TryGetValue(name, out var i) ? i : null;

        public static Icon Type(int type) => type >= 0 && type <= 5 ? Types[type] : null;

        // Runs from Update, never from OnGUI.
        public static void Pump()
        {
            if (bakeBroken) return;
            if (Pending.Count > 0)
            {
                var list = Pending.ToArray();
                Pending.Clear();
                foreach (var p in list)
                {
                    var icon = Bake(p.Value);
                    if (icon != null) Named[p.Key] = icon;
                    else Tracker.LogOnce("nobake:" + p.Key, "Could not copy the icon for " + p.Key);
                }
            }
            if (Time.unscaledTime >= nextScan && scans < 6) Scan();
        }

        public static void Draw(Rect r, Icon i)
        {
            if (i == null || i.Tex == null) return;
            GUI.DrawTexture(r, i.Tex, ScaleMode.StretchToFill, true);
        }

        private static Icon Bake(Sprite sp)
        {
            RenderTexture rt = null;
            var prev = RenderTexture.active;
            try
            {
                if (sp == null) return null;
                var tex = sp.texture;
                if (tex == null) return null;
                var tr = sp.textureRect;
                int w = Mathf.RoundToInt(tr.width), h = Mathf.RoundToInt(tr.height);
                if (w <= 0 || h <= 0 || w > 1024 || h > 1024) return null;
                float tw = tex.width, th = tex.height;
                rt = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32);
                Graphics.Blit(tex, rt, new Vector2(tr.width / tw, tr.height / th), new Vector2(tr.x / tw, tr.y / th));
                RenderTexture.active = rt;
                var copy = new Texture2D(w, h, TextureFormat.RGBA32, false);
                copy.ReadPixels(new Rect(0, 0, w, h), 0, 0);
                copy.Apply();
                copy.filterMode = FilterMode.Bilinear;
                copy.hideFlags = HideFlags.HideAndDontSave;
                return new Icon { Tex = copy };
            }
            catch (Exception e)
            {
                Plugin.L.LogWarning("Icon copy failed, icons are off for this session: " + e.Message);
                bakeBroken = true;
                return null;
            }
            finally
            {
                try { RenderTexture.active = prev; if (rt != null) RenderTexture.ReleaseTemporary(rt); } catch { }
            }
        }

        // Looks through the loaded sprites, a few times at most, and logs what it saw so the match can be improved.
        private static void Scan()
        {
            nextScan = Time.unscaledTime + 20f;
            scans++;
            try
            {
                var all = Resources.FindObjectsOfTypeAll<Sprite>();
                var seen = new StringBuilder();
                int shown = 0;
                var best = new Sprite[6];
                var score = new int[6];
                foreach (var sp in all)
                {
                    if (sp == null) continue;
                    string n = Norm(sp.name);
                    for (int t = 0; t < 6; t++)
                    {
                        if (Types[t] != null) continue;
                        bool hit = false;
                        foreach (var w in Words[t]) if (n.Contains(w)) { hit = true; break; }
                        if (!hit) continue;
                        if (shown < 80 && scans == 1) { seen.Append(" [").Append(sp.name).Append(']'); shown++; }
                        int sc = 0;
                        if (n.Contains("icon")) sc += 4;
                        if (n.Contains("dmg") || n.Contains("damage")) sc += 3;
                        if (n.Contains("type")) sc += 1;
                        if (n.Contains("vfx") || n.Contains("particle") || n.Contains("glow") || n.Contains("flame") || n.Contains("spark") ||
                            n.Contains("bullet") || n.Contains("beam") || n.Contains("projectile") || n.Contains("background") || n.Contains("frame")) sc -= 6;
                        sc = sc * 100 - n.Length;
                        if (sc > score[t] && sc >= 300) { score[t] = sc; best[t] = sp; }
                    }
                }
                for (int t = 0; t < 6; t++)
                {
                    if (best[t] == null) continue;
                    var icon = Bake(best[t]);
                    if (icon == null) continue;
                    Types[t] = icon;
                    Plugin.L.LogInfo("Damage type icon " + Names.Damage[t] + " = sprite " + best[t].name);
                }
                if (scans == 1) Plugin.L.LogInfo("Sprites matching damage type words (" + all.Length + " sprites loaded):" + seen);
            }
            catch (Exception e) { Plugin.L.LogWarning("Icon scan failed: " + e.Message); }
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
