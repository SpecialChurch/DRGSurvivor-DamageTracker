// Authors: Turtle-12 & SlyVitality
// Borrows the game's own fonts for the IMGUI text: Rift Soft Bold (its headline face) and Acumin Pro Condensed. Both
// sit in the game's Resources as "Fonts & Materials/Rift_Soft_Bold" and "Fonts & Materials/AcuminProCondensed", Unity
// fonts with their font data inside (game 1.2.4p), so they are loaded from there once, on the first Update.
//
// Before 0.5.14 the mod only searched for them among loaded objects, and the game never loads them itself (it draws its
// text with TextMeshPro assets that keep no source font), so UseGameFonts did nothing. That search still runs when the
// direct load fails: each game state (menu, run, end screen) gets three, 3, 15 and 45 seconds after it starts. With the
// debug log on, the first search in each state lists every font and TextMeshPro font asset that is loaded.

using System;
using System.Runtime.CompilerServices;
using System.Text;
using Il2CppInterop.Runtime;
using UnityEngine;
using EGameState = GameController.EGameState;

namespace DamageTracker
{
    internal static class GameFonts
    {
        private static readonly float[] Delays = { 3f, 15f, 45f };
        private static Font head, body;
        private static EGameState state;
        private static float stateAt;
        private static int searches;
        private static bool tmpBroken, sourceBroken, loadTried;

        private const string HeadPath = "Fonts & Materials/Rift_Soft_Bold", BodyPath = "Fonts & Materials/AcuminProCondensed";

        public static int Version;   // bumps when a font is found or lost, so text styles rebuild

        public static Font Head => Settings.UseGameFonts.Value ? head : null;
        public static Font Body => Settings.UseGameFonts.Value ? body : null;

        // Runs from Update. Cheap until a search is due.
        public static void Tick()
        {
            if (!Settings.UseGameFonts.Value) return;
            if (!loadTried) { loadTried = true; LoadDirect(); }
            if (head != null && body != null)
            {
                if (Alive()) return;
                Lost();
            }
            var s = Tracker.State;
            if (s != state) { state = s; stateAt = Time.unscaledTime; searches = 0; }
            if (searches >= Delays.Length || Time.unscaledTime - stateAt < Delays[searches]) return;
            searches++;
            try { Search(searches == 1 && Settings.DebugLog.Value); }
            catch (Exception e)
            {
                searches = Delays.Length;
                Plugin.L.LogWarning("Could not look up the game fonts in " + s + ": " + e.Message);
            }
        }

        private static void LoadDirect()
        {
            try { LoadInner(); }
            catch (Exception e) { Plugin.L.LogInfo("Could not load the game fonts from Resources, searching for them instead: " + e.GetType().Name + ": " + e.Message); }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void LoadInner()
        {
            var type = Il2CppType.Of<Font>();
            var h = Resources.Load(HeadPath, type);
            if (h != null) Consider(h.TryCast<Font>(), h.name, "Resources");
            var b = Resources.Load(BodyPath, type);
            if (b != null) Consider(b.TryCast<Font>(), b.name, "Resources");
            if (h == null || b == null) Plugin.L.LogInfo("Game fonts missing from Resources:" + (h == null ? " " + HeadPath : "") + (b == null ? " " + BodyPath : ""));
        }

        // "Rift_Soft_Bold", "RiftSoft-Bold" and the like all count.
        private static string Key(string n)
        {
            var sb = new StringBuilder(n.Length);
            foreach (char c in n) if (char.IsLetter(c)) sb.Append(char.ToLowerInvariant(c));
            return sb.ToString();
        }

        private static bool IsHead(string k) => k.Contains("riftsoft");
        private static bool IsBody(string k) => k.Contains("acumin");

        private static void Search(bool list)
        {
            var names = list ? new StringBuilder() : null;
            var fonts = Resources.FindObjectsOfTypeAll<Font>();
            for (int i = 0; i < fonts.Length; i++)
            {
                var f = fonts[i];
                if (f == null) continue;
                string n = f.name;
                names?.Append(' ').Append(n);
                Consider(f, n, "font");
            }
            if (names != null) Plugin.L.LogInfo("Fonts loaded in " + state + " (" + fonts.Length + "):" + names);
            if (head != null && body != null) return;
            SearchTmp(list);
        }

        private static void Consider(Font f, string n, string via)
        {
            if (f == null || string.IsNullOrEmpty(n)) return;
            string k = Key(n);
            // Prefer the bold cut for headers when there are several weights.
            if (IsHead(k) && (head == null || (!Key(head.name).Contains("bold") && k.Contains("bold"))))
            {
                Keep(f);
                head = f;
                Version++;
                Plugin.L.LogInfo("Using the game font " + n + " for headers (" + via + ")");
            }
            else if (IsBody(k) && body == null)
            {
                Keep(f);
                body = f;
                Version++;
                Plugin.L.LogInfo("Using the game font " + n + " for text and numbers (" + via + ")");
            }
        }

        // TextMeshPro font assets, and the source font each one keeps a reference to, when it keeps one.
        private static void SearchTmp(bool list)
        {
            if (tmpBroken) return;
            try { SearchTmpInner(list); }
            catch (Exception e)
            {
                tmpBroken = true;
                Plugin.L.LogInfo("TextMeshPro font assets cannot be read here: " + e.GetType().Name + ": " + e.Message);
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void SearchTmpInner(bool list)
        {
            var names = list ? new StringBuilder() : null;
            var assets = Resources.FindObjectsOfTypeAll<TMPro.TMP_FontAsset>();
            for (int i = 0; i < assets.Length; i++)
            {
                var a = assets[i];
                if (a == null) continue;
                var src = SourceOf(a);
                string srcName = src != null ? src.name : null;
                names?.Append(' ').Append(a.name).Append(" (").Append(srcName ?? "no source").Append(')');
                if (src != null) Consider(src, srcName, "TextMeshPro asset " + a.name);
            }
            if (names != null) Plugin.L.LogInfo("TextMeshPro font assets in " + state + " (" + assets.Length + "):" + names);
        }

        private static Font SourceOf(TMPro.TMP_FontAsset a)
        {
            if (sourceBroken) return null;
            try { return SourceOfInner(a); }
            catch (Exception e)
            {
                sourceBroken = true;
                Plugin.L.LogInfo("TMP_FontAsset.sourceFontFile is not available here: " + e.GetType().Name);
                return null;
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static Font SourceOfInner(TMPro.TMP_FontAsset a) => a.sourceFontFile;

        // The reference keeps the font alive on the game's side of the interop, the same as the icon textures.
        private static void Keep(Font f) => IL2CPP.il2cpp_gchandle_new(f.Pointer, false);

        private static bool Alive()
        {
            try { return head != null && body != null && head.Pointer != IntPtr.Zero && body.Pointer != IntPtr.Zero; }
            catch (Exception) { return false; }
        }

        // After a drawing error that points at a dead object: forget the fonts and look again.
        public static void Lost()
        {
            if (head == null && body == null) return;
            head = body = null;
            searches = 0;
            loadTried = false;
            stateAt = Time.unscaledTime;
            Version++;
            Plugin.L.LogWarning("Game fonts were lost, using the Unity default until they are found again.");
        }
    }
}
