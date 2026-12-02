// Authors: Turtle-12 & SlyVitality
// Icons. Every icon is one of the game's own sprites, found by its exact name among the sprites the game has loaded.
// Where the game has no icon for the exact thing, a game icon that fits stands in: the swarm skulls for Lootbugs, the
// Impact icon for Stun and the Add Cryo icon for Freeze. Each slot also has a drawn fallback in the same style
// (bold rounded silhouette, light top, slightly darker bottom), shown only until the game's sprite turns up.
//
// Game sprites are never drawn from the game's own textures: the game unloads those between scenes and drawing a dead
// one crashes the process. Each one is copied once, on the main thread, into a texture this mod owns. The work is spread
// over frames (one copy, one fallback or one slice of the sprite search per frame), so nothing shows up as a stutter.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;
using EGameState = GameController.EGameState;

namespace DamageTracker
{
    // The first six follow the damage type order in Names.Damage.
    internal enum Ico
    {
        Kinetic, Cryo, Fire, Acid, Plasma, Electrical, Stun, Frozen, Depth, Boss, Objective, Secondary, Pod, Weapon, Artifact,
        Overclock, Level, Threat, Swap, Crit, SuperCrit, Dot, Spread, Dps, Melee, Clock,
        Hurt, Health, Regen, Armor, Dodge, Gold, Nitra, Lock, Blast, Lootbug, Count
    }

    // Game sprites used as decoration: the soft fade behind the game's HUD panels, its hazard stripe bracket, and the holo
    // map (contour lines on dark teal) behind its post-game screens, which the Run Review uses as its background.
    internal enum Deco { Fade, Bracket, Holo, Count }

    internal sealed class Icon
    {
        public Texture Tex;
        public bool Raw;   // keeps the game's own colors, so it is drawn untinted
    }

    internal static class Icons
    {
        private const int Slots = (int)Ico.Count;

        // Exact sprite names in the game, best first. One sprite can serve more than one slot.
        private static readonly string[][] GameNames =
        {
            new[] { "Icon_KineticDamage", "Icon_KinecticDamage" }, new[] { "Icon_DamageType_Cryo" }, new[] { "Icon_DamageType_Fire" },
            new[] { "Icon_DamageType_Acid" }, new[] { "Icon_PlasmaDamage" }, new[] { "Icon_DamageType_Electrical" },
            new[] { "Icon_Impact-vs-Potency" }, new[] { "Icon_AddCryo" }, new[] { "Icon_MiningSpeed" }, new[] { "Icon_EliteBoss", "Icon_HB_Boss" },
            new[] { "_Icon-gold_MissionGoal", "Icon_Check-Large" }, new[] { "Icon_Star-Large" }, new[] { "icon-gold_DropPod", "ActZone_Icon_DropPod" },
            new[] { "Icon_Gear_Weaponmod", "Icon-Modifier_Weapons" }, new[] { "Icon-Modifier_Artifacts" }, new[] { "Icon-Modifier_Overclocks" },
            new[] { "Icon_XPGain" }, new[] { "Icon_Alert" }, new[] { "Icon-Toggle_Shuffle" }, new[] { "Icon_CritChance" }, new[] { "Icon_CritDamage" },
            new[] { "Icon_DMGlifetime", "Icon_Duration" }, new[] { "Icon_8-directions" }, new[] { "Icon_FireRate" },
            new[] { "Icon_PickaxeExtender", "Icon_MeleeWeapon" }, new[] { "Icon_Duration" },
            new[] { "Icon_Damage" }, new[] { "Icon_HP" }, new[] { "Icon_HPRegen" }, new[] { "Icon_Armor" }, new[] { "Icon_Dodge" },
            new[] { "Icon_Gold_Grey" }, new[] { "Icon_Nitra_Grey" }, new[] { "Icon_Padlock-Large", "LockIcon" }, new[] { "Icon_ExplosiveDamage" }, new[] { "Icon_Swarm" }
        };
        private static readonly string[] DecoNames = { "Gradient_HUD", "Bracket_HazardStripes", "BG_PostgameRewards" };

        private sealed class Job { public string Name; public int Slot = -1, Rank, Deco = -1; public Sprite Sprite; }

        // Sprite name to every slot that wants it, as slot * 16 + rank, or 1000 + deco. Up to 0.5.12 each name went to the
        // first slot that listed it only, so Icon_Duration, the second choice for Dot, never reached the clock.
        private static readonly Dictionary<string, List<int>> Wanted = new();
        private static readonly Icon[] Game = new Icon[Slots], Custom = new Icon[Slots];
        private static readonly int[] HaveRank = new int[Slots], QueuedRank = new int[Slots];
        private static readonly Texture[] Decos = new Texture[(int)Deco.Count];
        private static readonly bool[] DecoQueued = new bool[(int)Deco.Count];
        private static readonly Dictionary<string, Icon> Named = new();
        private static readonly HashSet<string> Asked = new();
        private static readonly Queue<Job> Jobs = new();
        private static Il2CppArrayBase<Sprite> pool;
        private static int at, scans, failures, customAt;
        private static float nextScan;
        private static EGameState scanState;
        private static bool broken;

        static Icons()
        {
            for (int s = 0; s < Slots; s++)
            {
                HaveRank[s] = QueuedRank[s] = 99;
                for (int r = 0; r < GameNames[s].Length; r++) Want(GameNames[s][r], s * 16 + r);
            }
            for (int d = 0; d < DecoNames.Length; d++) Want(DecoNames[d], 1000 + d);
        }

        private static void Want(string name, int v)
        {
            if (!Wanted.TryGetValue(name, out var l)) Wanted[name] = l = new List<int>(1);
            l.Add(v);
        }

        public static Icon Get(Ico i) => Game[(int)i] ?? Custom[(int)i];
        public static Icon Type(int type) => type >= 0 && type <= 5 ? Get((Ico)type) : null;

        // Statuses use the icon of the damage type they belong to. Stun and Freeze have their own.
        public static Icon Status(int s)
        {
            switch (s)
            {
                case 1: return Get(Ico.Cryo);
                case 2: return Get(Ico.Stun);
                case 3: return Get(Ico.Fire);
                case 4: return Get(Ico.Electrical);
                case 5: return Get(Ico.Acid);
                case 6: return Get(Ico.Frozen);
                default: return null;
            }
        }

        public static Texture DecoTex(Deco d) => Decos[(int)d];

        // A weapon or artifact icon from its own data. Called when a source first appears; the copy happens in Pump.
        public static void Remember(string name, Sprite sprite)
        {
            if (string.IsNullOrEmpty(name) || !Asked.Add(name)) return;
            if (sprite == null) { Tracker.LogOnce("noicon:" + name, "No icon found for source " + name); return; }
            Jobs.Enqueue(new Job { Name = name, Sprite = sprite });
        }

        public static Icon ByName(string name) => name != null && Named.TryGetValue(name, out var i) ? i : null;

        // Runs from Update, never from OnGUI. One unit of work per frame.
        public static void Pump()
        {
            if (broken) return;
            long t = Perf.T();
            try
            {
                if (customAt < Slots) { Custom[customAt] = BakeCustom((Ico)customAt); customAt++; }
                else if (Jobs.Count > 0) Copy(Jobs.Dequeue());
                else Scan();
            }
            catch (Exception e)
            {
                Guard.Fail("Icons", e);
                if (++failures >= 3) { broken = true; Plugin.L.LogWarning("Icons are off for this session after repeated errors."); }
            }
            Perf.Add(Sec.IconPump, t);
        }

        // After a texture error in drawing: forget the game copies and search again. The drawn fallbacks are rebuilt too.
        public static void Drop()
        {
            Named.Clear();
            Asked.Clear();
            Jobs.Clear();
            Array.Clear(Game, 0, Game.Length);
            Array.Clear(Custom, 0, Custom.Length);
            Array.Clear(Decos, 0, Decos.Length);
            Array.Clear(DecoQueued, 0, DecoQueued.Length);
            for (int s = 0; s < Slots; s++) HaveRank[s] = QueuedRank[s] = 99;
            customAt = 0;
            pool = null;
            scans = 0;
            nextScan = 0;
            Plugin.L.LogWarning("Icon textures were lost, rebuilding them.");
        }

        // White icon with a dark copy behind it when the text effect is on, the same look as the outlined text.
        public static void Draw(Rect r, Icon i) => Draw(r, i, Color.white, Settings.TextEffect.Value != "None");

        public static void Draw(Rect r, Icon i, Color tint, bool outline)
        {
            if (i == null) return;
            var tex = i.Tex;
            if (tex == null) return;
            if (i.Raw) tint = new Color(1f, 1f, 1f, tint.a);
            var old = GUI.color;
            if (outline)
            {
                float o = Mathf.Max(1f, Mathf.Round(r.height * 0.07f));
                GUI.color = new Color(0f, 0f, 0f, tint.a * old.a * 0.9f);
                Gfx.Tex(new Rect(r.x - o, r.y - o, r.width + 2f * o, r.height + 2f * o), tex);
            }
            GUI.color = new Color(tint.r, tint.g, tint.b, tint.a * old.a);
            Gfx.Tex(r, tex);
            GUI.color = old;
        }

        public static void Draw(Rect r, Ico i, Color tint, bool outline = false) => Draw(r, Get(i), tint, outline);

        // ---- copying game sprites ---------------------------------------------------------------

        private static void Copy(Job j)
        {
            if (j.Deco >= 0)
            {
                // The holo map is a full 1920 x 1080 picture: copied on the card, at its own size.
                Texture tex = j.Deco == (int)Deco.Holo ? BakeOnCard(j.Sprite, 2048) : Bake(j.Sprite, true);
                if (tex != null) { Decos[j.Deco] = tex; Plugin.L.LogInfo("HUD decoration " + (Deco)j.Deco + " = sprite " + j.Sprite.name); }
                return;
            }
            if (j.Slot < 0)
            {
                var rt = BakeOnCard(j.Sprite);
                if (rt == null) { Tracker.LogOnce("nobake:" + j.Name, "Could not copy the icon for " + j.Name); return; }
                Named[j.Name] = new Icon { Tex = rt, Raw = true };
                return;
            }
            var t = Bake(j.Sprite, false);
            if (t == null) { Tracker.LogOnce("nobake:slot" + j.Slot, "Could not copy the icon for " + (Ico)j.Slot); return; }
            if (j.Rank < HaveRank[j.Slot]) { Game[j.Slot] = new Icon { Tex = t }; HaveRank[j.Slot] = j.Rank; }
            Plugin.L.LogInfo("Icon " + (Ico)j.Slot + " = game sprite " + j.Sprite.name);
        }

        // A weapon or artifact icon, picked up during a run. It is copied on the graphics card only, into a render texture
        // the mod keeps, and stays in the game's colors. Reading the pixels back to make a grey copy, as Bake does, waits for
        // the card to catch up: that showed in 0.5.1 as a 20 to 25 ms hitch every time a weapon or artifact was picked up.
        private static Texture BakeOnCard(Sprite sp, int limit = 1024)
        {
            if (sp == null) return null;
            var tex = sp.texture;
            if (tex == null) return null;
            float tw = tex.width, th = tex.height;
            var tr = SpriteRect(sp, tw, th);
            int w = Mathf.RoundToInt(tr.width), h = Mathf.RoundToInt(tr.height);
            if (w <= 0 || h <= 0 || w > limit || h > limit) return null;
            var prev = RenderTexture.active;
            // Never released, so it stays this mod's texture and not part of Unity's temporary pool.
            var rt = RenderTexture.GetTemporary(new RenderTextureDescriptor(w, h, RenderTextureFormat.ARGB32, 0, 1, RenderTextureReadWrite.Default));
            try { Graphics.Blit(tex, rt, new Vector2(tr.width / tw, tr.height / th), new Vector2(tr.x / tw, tr.y / th)); }
            finally { RenderTexture.active = prev; }
            rt.filterMode = FilterMode.Bilinear;
            rt.wrapMode = TextureWrapMode.Clamp;
            IL2CPP.il2cpp_gchandle_new(rt.Pointer, false);
            return rt;
        }

        // Copies the sprite's pixels into a texture this mod owns. Icons are turned grey by brightness, which keeps the
        // game's bevel shading and dark outlines but lets them be tinted. Decorations keep their colors.
        private static Texture2D Bake(Sprite sp, bool raw)
        {
            if (sp == null) return null;
            var tex = sp.texture;
            if (tex == null) return null;
            float tw = tex.width, th = tex.height;
            var tr = SpriteRect(sp, tw, th);
            int w = Mathf.RoundToInt(tr.width), h = Mathf.RoundToInt(tr.height);
            if (w <= 0 || h <= 0 || w > 1024 || h > 1024) return null;
            var prev = RenderTexture.active;
            // GetTemporary(w, h, depth, format) is stripped; this descriptor asks for the same texture.
            var rt = RenderTexture.GetTemporary(new RenderTextureDescriptor(w, h, RenderTextureFormat.ARGB32, 0, 1, RenderTextureReadWrite.Default));
            try
            {
                Graphics.Blit(tex, rt, new Vector2(tr.width / tw, tr.height / th), new Vector2(tr.x / tw, tr.y / th));
                RenderTexture.active = rt;
                var copy = new Texture2D(w, h, TextureFormat.RGBA32, false);
                copy.ReadPixels(new Rect(0, 0, w, h), 0, 0);
                if (!raw) Gray(copy);
                else copy.Apply();
                copy.filterMode = FilterMode.Bilinear;
                copy.wrapMode = TextureWrapMode.Clamp;
                copy.hideFlags = HideFlags.HideAndDontSave;
                IL2CPP.il2cpp_gchandle_new(copy.Pointer, false); // keeps the object alive on the game's side of the interop
                return copy;
            }
            finally
            {
                RenderTexture.active = prev;
                RenderTexture.ReleaseTemporary(rt);
            }
        }

        // Grey by brightness, stretched so the brightest part of the icon is white.
        private static void Gray(Texture2D t)
        {
            var px = t.GetPixels32();
            int n = px.Length, max = 1;
            for (int i = 0; i < n; i++) { var p = px[i]; if (p.a > 40) { int l = (p.r * 30 + p.g * 59 + p.b * 11) / 100; if (l > max) max = l; } }
            for (int i = 0; i < n; i++)
            {
                var p = px[i];
                int l = (p.r * 30 + p.g * 59 + p.b * 11) / 100;
                byte v = (byte)Math.Min(255, l * 255 / max);
                px[i] = new Color32(v, v, v, p.a);
            }
            t.SetPixels32(px);
            t.Apply();
        }

        // Where the sprite sits in its texture, in pixels. Sprite.textureRect is stripped from game 1.2.4p; the outer UVs
        // cover the same area (they are how Unity computes it), scaled by the texture size. The plain rect is the fallback.
        private static Rect SpriteRect(Sprite sp, float texW, float texH)
        {
            var uv = sp.GetOuterUVs(); // x, y = min corner; z, w = max corner
            var r = new Rect(uv.x * texW, uv.y * texH, (uv.z - uv.x) * texW, (uv.w - uv.y) * texH);
            return r.width >= 1f && r.height >= 1f ? r : sp.rect;
        }

        // ---- finding the game sprites by name ------------------------------------------------------

        private static bool Done()
        {
            for (int s = 0; s < Slots; s++) if (GameNames[s].Length > 0 && QueuedRank[s] > 0) return false;
            // The holo map is only loaded around the game's menus and end screen, so a run never searches for it.
            var st = Tracker.State;
            bool menus = st == EGameState.MENU || st == EGameState.ENDSCREEN;
            for (int d = 0; d < DecoQueued.Length; d++) if (!DecoQueued[d] && (d != (int)Deco.Holo || menus)) return false;
            return true;
        }

        // The menu and a run load different sprites, so each game state gets a few searches, 30 seconds apart.
        private static void Scan()
        {
            if (Done()) return;
            var state = Tracker.State;
            if (state != scanState) { scanState = state; scans = 0; nextScan = Time.unscaledTime + 4f; pool = null; }
            if (pool == null)
            {
                if (scans >= 3 || Time.unscaledTime < nextScan) return;
                if (state == EGameState.CORE && Tracker.Clock < 5f) return;
                if (state != EGameState.CORE && state != EGameState.MENU && state != EGameState.ENDSCREEN) return;
                nextScan = Time.unscaledTime + 30f;
                scans++;
                pool = Resources.FindObjectsOfTypeAll<Sprite>();
                at = 0;
                Perf.Note("sprite search " + scans + " of " + pool.Length + " sprites in " + state);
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
            pool = null;
        }

        private static void Consider(Sprite sp)
        {
            if (!Wanted.TryGetValue(sp.name, out var list)) return;
            foreach (int v in list)
            {
                if (v >= 1000)
                {
                    int d = v - 1000;
                    if (DecoQueued[d]) continue;
                    DecoQueued[d] = true;
                    Jobs.Enqueue(new Job { Deco = d, Sprite = sp });
                    continue;
                }
                int slot = v / 16, rank = v % 16;
                if (rank >= QueuedRank[slot]) continue;
                QueuedRank[slot] = rank;
                Jobs.Enqueue(new Job { Slot = slot, Rank = rank, Sprite = sp });
            }
        }

        // ---- drawn fallbacks -------------------------------------------------------------------------
        // Shapes on a 16 x 16 grid, y down: segments and rings with a width, filled discs and polygons, and cut outs.
        // Rasterized once at 48 px with soft edges and a light top to darker bottom fill, like the game's icons.

        private struct Prim { public int K; public float[] P; public float W; public bool Cut; }

        private static Prim Seg(float x1, float y1, float x2, float y2, float w, bool cut = false) => new Prim { K = 0, P = new[] { x1, y1, x2, y2 }, W = w, Cut = cut };
        private static Prim Ring(float x, float y, float r, float w, bool cut = false) => new Prim { K = 1, P = new[] { x, y, r }, W = w, Cut = cut };
        private static Prim Disc(float x, float y, float r, bool cut = false) => new Prim { K = 2, P = new[] { x, y, r }, Cut = cut };
        private static Prim Poly(bool cut, params float[] p) => new Prim { K = 3, P = p, Cut = cut };

        private static Prim[] Star(float cx, float cy, float ro, float ri, int n)
        {
            var p = new float[n * 4];
            for (int i = 0; i < n * 2; i++)
            {
                float a = -MathC.Pi / 2 + i * MathC.Pi / n, r = i % 2 == 0 ? ro : ri;
                p[i * 2] = cx + Mathf.Cos(a) * r; p[i * 2 + 1] = cy + Mathf.Sin(a) * r;
            }
            return new[] { Poly(false, p) };
        }

        private static Prim[] Rays(float cx, float cy, float r0, float r1, int n, float w, float phase)
        {
            var list = new Prim[n];
            for (int i = 0; i < n; i++)
            {
                float a = phase + i * MathC.Pi * 2 / n;
                list[i] = Seg(cx + Mathf.Cos(a) * r0, cy + Mathf.Sin(a) * r0, cx + Mathf.Cos(a) * r1, cy + Mathf.Sin(a) * r1, w);
            }
            return list;
        }

        private static Prim[] Join(params Prim[][] parts)
        {
            var l = new List<Prim>();
            foreach (var p in parts) l.AddRange(p);
            return l.ToArray();
        }

        private static Prim[] Shape(Ico i)
        {
            switch (i)
            {
                case Ico.Kinetic: return new[] { Poly(false, 5.2f, 14.5f, 5.2f, 7f, 8f, 1.6f, 10.8f, 7f, 10.8f, 14.5f), Seg(4.5f, 10.6f, 11.5f, 10.6f, 1.2f, true) };
                case Ico.Cryo: return new[] { Seg(8, 1.4f, 8, 14.6f, 2.4f), Seg(2.3f, 4.7f, 13.7f, 11.3f, 2.4f), Seg(2.3f, 11.3f, 13.7f, 4.7f, 2.4f) };
                case Ico.Fire: return new[] { Poly(false, 8, 15, 4.1f, 13.1f, 2.9f, 9.8f, 4.5f, 6.6f, 5.5f, 3f, 7.6f, 5.9f, 8.8f, 1.2f, 11.3f, 5.4f, 13f, 9.3f, 12.1f, 13.1f) };
                case Ico.Acid: return new[] { Poly(false, 8, 1.3f, 11.3f, 6.4f, 12.7f, 9.8f, 11.7f, 12.9f, 9.6f, 14.6f, 6.4f, 14.6f, 4.3f, 12.9f, 3.3f, 9.8f, 4.7f, 6.4f), Ring(8, 10.2f, 2.4f, 1f, true) };
                case Ico.Plasma: return new[] { Poly(false, 8, 1.2f, 14, 4.6f, 14, 11.4f, 8, 14.8f, 2, 11.4f, 2, 4.6f), Disc(8, 8, 3.1f, true), Disc(8, 8, 1.7f) };
                case Ico.Electrical: return new[] { Poly(false, 10, 0.8f, 3.2f, 9.3f, 7.5f, 9.3f, 6, 15.2f, 12.8f, 6.7f, 8.4f, 6.7f) };
                case Ico.Stun: return Join(Star(8, 8.4f, 7f, 3f, 5));
                case Ico.Frozen: return new[] { Poly(false, 8, 1.2f, 14, 4.6f, 14, 11.4f, 8, 14.8f, 2, 11.4f, 2, 4.6f), Seg(8, 8, 8, 14.5f, 1f, true), Seg(2.4f, 4.9f, 8, 8, 1f, true), Seg(13.6f, 4.9f, 8, 8, 1f, true) };
                case Ico.Depth: return new[] { Seg(2.8f, 3.4f, 8, 7.6f, 2.4f), Seg(8, 7.6f, 13.2f, 3.4f, 2.4f), Seg(2.8f, 8.6f, 8, 12.8f, 2.4f), Seg(8, 12.8f, 13.2f, 8.6f, 2.4f) };
                case Ico.Boss: return new[] { Disc(8, 7f, 5.8f), Poly(false, 4.8f, 9.5f, 11.2f, 9.5f, 11.2f, 14.4f, 4.8f, 14.4f), Disc(5.8f, 7.4f, 1.6f, true), Disc(10.2f, 7.4f, 1.6f, true), Seg(6.6f, 14.6f, 6.6f, 12.4f, 0.8f, true), Seg(9.4f, 14.6f, 9.4f, 12.4f, 0.8f, true) };
                case Ico.Objective: return new[] { Seg(3.8f, 15, 3.8f, 1.6f, 1.8f), Poly(false, 4.4f, 1.8f, 13.2f, 1.8f, 10.9f, 5.2f, 13.2f, 8.6f, 4.4f, 8.6f) };
                case Ico.Secondary: return Join(Star(8, 8.4f, 7.2f, 3.2f, 5));
                case Ico.Pod: return new[] { Poly(false, 4.8f, 13.6f, 4.8f, 7f, 5.8f, 3.8f, 8, 2.2f, 10.2f, 3.8f, 11.2f, 7f, 11.2f, 13.6f), Seg(3.2f, 15.2f, 5.2f, 13.4f, 1.5f), Seg(12.8f, 15.2f, 10.8f, 13.4f, 1.5f), Seg(4.2f, 10.2f, 11.8f, 10.2f, 1f, true) };
                case Ico.Weapon: return Join(new[] { Ring(8, 8, 4.4f, 2f), Disc(8, 8, 1.3f) }, Rays(8, 8, 4.6f, 7.6f, 4, 2f, 0f));
                case Ico.Artifact: return new[] { Poly(false, 4.4f, 2.3f, 11.6f, 2.3f, 14.4f, 6f, 8, 14.2f, 1.6f, 6f), Seg(1.8f, 6f, 14.2f, 6f, 0.8f, true), Seg(5.6f, 6f, 8, 13.6f, 0.8f, true), Seg(10.4f, 6f, 8, 13.6f, 0.8f, true) };
                case Ico.Overclock: return Join(new[] { Ring(8, 8, 4.2f, 2.6f), Disc(8, 8, 1.2f) }, Rays(8, 8, 5f, 7.4f, 8, 2.2f, 0f));
                case Ico.Level: return new[] { Seg(3.2f, 9.6f, 8, 4.8f, 2.4f), Seg(8, 4.8f, 12.8f, 9.6f, 2.4f), Seg(3.2f, 13.6f, 8, 8.8f, 2.4f), Seg(8, 8.8f, 12.8f, 13.6f, 2.4f) };
                case Ico.Threat: return new[] { Poly(false, 8, 1.2f, 15.2f, 14.4f, 0.8f, 14.4f), Seg(8, 5.8f, 8, 9.8f, 1.7f, true), Disc(8, 12.1f, 1f, true) };
                case Ico.Swap: return new[] { Seg(2.4f, 5.2f, 12.6f, 5.2f, 2f), Seg(9.8f, 2.4f, 12.8f, 5.2f, 2f), Seg(9.8f, 8f, 12.8f, 5.2f, 2f), Seg(13.6f, 10.8f, 3.4f, 10.8f, 2f), Seg(6.2f, 8f, 3.2f, 10.8f, 2f), Seg(6.2f, 13.6f, 3.2f, 10.8f, 2f) };
                case Ico.Crit: return Join(new[] { Disc(8, 8, 1.9f) }, Rays(8, 8, 3.2f, 7.4f, 8, 1.9f, MathC.Pi / 8));
                case Ico.SuperCrit: return Join(new[] { Ring(8, 8, 6.2f, 1.9f), Disc(8, 8, 1.6f) }, Rays(8, 8, 2.8f, 4.6f, 4, 1.8f, 0f));
                case Ico.Dot: return new[] { Ring(8, 8.6f, 5.8f, 2f), Seg(8, 8.6f, 8, 5.2f, 1.7f), Seg(8, 8.6f, 10.6f, 10.2f, 1.7f), Seg(6.4f, 1.6f, 9.6f, 1.6f, 1.8f) };
                case Ico.Spread: return new[] { Seg(8, 8, 2.8f, 2.8f, 1.8f), Seg(8, 8, 13.2f, 2.8f, 1.8f), Seg(8, 8, 2.8f, 13.2f, 1.8f), Seg(8, 8, 13.2f, 13.2f, 1.8f), Seg(2.4f, 6, 2.4f, 2.4f, 1.8f), Seg(2.4f, 2.4f, 6, 2.4f, 1.8f), Seg(13.6f, 10, 13.6f, 13.6f, 1.8f), Seg(13.6f, 13.6f, 10, 13.6f, 1.8f) };
                case Ico.Dps: return new[] { Poly(false, 2.2f, 14.4f, 5, 14.4f, 5, 9, 2.2f, 9), Poly(false, 6.6f, 14.4f, 9.4f, 14.4f, 9.4f, 3.4f, 6.6f, 3.4f), Poly(false, 11, 14.4f, 13.8f, 14.4f, 13.8f, 6.6f, 11, 6.6f) };
                case Ico.Melee: return new[] { Seg(3.6f, 14.2f, 10.6f, 4.4f, 2f), Poly(false, 2.6f, 5.6f, 6.8f, 2.2f, 11.6f, 2.1f, 14.4f, 5.9f, 11.9f, 4.7f, 9.3f, 4.2f, 6.5f, 4.4f, 3.8f, 6.2f) };
                case Ico.Clock: return new[] { Ring(8, 8.8f, 5.6f, 2f), Seg(8, 8.8f, 8, 5.6f, 1.7f), Seg(8, 8.8f, 10.6f, 8.8f, 1.7f), Seg(6.4f, 1.6f, 9.6f, 1.6f, 1.8f) };
                case Ico.Hurt: return new[] { Poly(false, 8, 1.2f, 15.2f, 14.4f, 0.8f, 14.4f), Seg(5.4f, 7.6f, 10.6f, 12.6f, 1.4f, true), Seg(10.6f, 7.6f, 5.4f, 12.6f, 1.4f, true) };
                case Ico.Health:
                case Ico.Regen: return new[] { Poly(false, 8, 0.8f, 15.2f, 8, 8, 15.2f, 0.8f, 8), Seg(8, 4.6f, 8, 11.4f, 2f, true), Seg(4.6f, 8, 11.4f, 8, 2f, true) };
                case Ico.Armor: return new[] { Poly(false, 8, 1.4f, 14, 3.4f, 13.2f, 9.8f, 8, 14.8f, 2.8f, 9.8f, 2, 3.4f) };
                case Ico.Dodge: return new[] { Disc(8, 4, 2.2f), Poly(false, 5.4f, 7, 10.6f, 7, 11.4f, 14.6f, 4.6f, 14.6f), Seg(1.4f, 6, 3.4f, 10, 1.4f), Seg(14.6f, 6, 12.6f, 10, 1.4f) };
                case Ico.Gold:
                case Ico.Nitra:
                case Ico.Lootbug: return new[] { Poly(false, 8, 1.4f, 13.4f, 6, 11, 14.6f, 5, 14.6f, 2.6f, 6), Seg(8, 1.4f, 8, 14.6f, 0.8f, true), Seg(2.6f, 6, 13.4f, 6, 0.8f, true) };
                case Ico.Lock: return new[] { Ring(8, 6.4f, 3.4f, 1.8f), Poly(false, 3.2f, 7.4f, 12.8f, 7.4f, 12.8f, 14.8f, 3.2f, 14.8f), Disc(8, 10.4f, 1.3f, true), Seg(8, 10.4f, 8, 13, 1.1f, true) };
                case Ico.Blast: return Join(Star(8, 8, 7.6f, 3.2f, 8));
                default: return new[] { Ring(8, 8, 6.2f, 1.8f), Seg(8, 7.2f, 8, 11.6f, 2f), Disc(8, 4.9f, 1.2f) };
            }
        }

        private static Icon BakeCustom(Ico which)
        {
            const int S = 48;
            var prims = Shape(which);
            float u = 16f / S;
            var px = new Color32[S * S];
            for (int ty = 0; ty < S; ty++)
            {
                float y = 16f - (ty + 0.5f) * u;   // texture rows go up, the shapes are drawn with y down
                byte shade = (byte)(255 - (int)(36 * (y / 16f)));
                for (int tx = 0; tx < S; tx++)
                {
                    float x = (tx + 0.5f) * u, a = 0f;
                    for (int k = 0; k < prims.Length; k++)
                    {
                        float c = Mathf.Clamp01(0.5f - Dist(prims[k], x, y) / u);
                        a = prims[k].Cut ? Mathf.Min(a, 1f - c) : Mathf.Max(a, c);
                    }
                    px[ty * S + tx] = new Color32(shade, shade, shade, (byte)(a * 255));
                }
            }
            var t = new Texture2D(S, S, TextureFormat.RGBA32, false);
            t.SetPixels32(px);
            t.Apply();
            t.filterMode = FilterMode.Bilinear;
            t.wrapMode = TextureWrapMode.Clamp;
            t.hideFlags = HideFlags.HideAndDontSave;
            IL2CPP.il2cpp_gchandle_new(t.Pointer, false);
            return new Icon { Tex = t };
        }

        // Signed distance in grid units: negative inside.
        private static float Dist(Prim p, float x, float y)
        {
            var q = p.P;
            switch (p.K)
            {
                case 0: return SegDist(x, y, q[0], q[1], q[2], q[3]) - p.W * 0.5f;
                case 1: return Mathf.Abs(Len(x - q[0], y - q[1]) - q[2]) - p.W * 0.5f;
                case 2: return Len(x - q[0], y - q[1]) - q[2];
                default:
                {
                    int n = q.Length / 2;
                    bool inside = false;
                    float best = 1e9f;
                    for (int i = 0, j = n - 1; i < n; j = i++)
                    {
                        float xi = q[i * 2], yi = q[i * 2 + 1], xj = q[j * 2], yj = q[j * 2 + 1];
                        if ((yi > y) != (yj > y) && x < (xj - xi) * (y - yi) / (yj - yi) + xi) inside = !inside;
                        best = Mathf.Min(best, SegDist(x, y, xi, yi, xj, yj));
                    }
                    return inside ? -best : best;
                }
            }
        }

        private static float Len(float x, float y) => Mathf.Sqrt(x * x + y * y);

        private static float SegDist(float px, float py, float ax, float ay, float bx, float by)
        {
            float dx = bx - ax, dy = by - ay, l = dx * dx + dy * dy;
            float t = l > 0 ? Mathf.Clamp01(((px - ax) * dx + (py - ay) * dy) / l) : 0f;
            return Len(px - (ax + t * dx), py - (ay + t * dy));
        }
    }
}
