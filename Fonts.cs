// Author: Turtle-12
// Borrows the game's own fonts. The game keeps Rift Soft Bold (its headline face) and Acumin Pro Condensed loaded
// as regular Unity fonts with their font data, so IMGUI can draw with them directly. Nothing is copied or bundled:
// the mod only holds a reference to fonts the game already loaded. Until they turn up, the Unity default is used.

using System;
using System.Text;
using Il2CppInterop.Runtime;
using UnityEngine;

namespace DamageTracker
{
    internal static class GameFonts
    {
        private const string HeadName = "Rift_Soft_Bold", BodyName = "AcuminProCondensed";
        private static Font head, body;
        private static float nextTry;
        private static int tries;
        private static bool listed;

        public static int Version;   // bumps when a font is found or lost, so text styles rebuild

        public static Font Head => Settings.UseGameFonts.Value ? head : null;
        public static Font Body => Settings.UseGameFonts.Value ? body : null;

        // Runs from Update. A few cheap searches, a few seconds apart, until both fonts are found.
        public static void Tick()
        {
            if (!Settings.UseGameFonts.Value) return;
            if (head != null && body != null)
            {
                if (Alive()) return;
                Lost();
            }
            if (tries >= 30 || Time.unscaledTime < nextTry) return;
            nextTry = Time.unscaledTime + 4f;
            tries++;
            try
            {
                var all = Resources.FindObjectsOfTypeAll<Font>();
                var names = new StringBuilder();
                for (int i = 0; i < all.Length; i++)
                {
                    var f = all[i];
                    if (f == null) continue;
                    string n = f.name;
                    names.Append(' ').Append(n);
                    if (head == null && n == HeadName) { Keep(f); head = f; Version++; Plugin.L.LogInfo("Using the game font " + n + " for headers"); }
                    if (body == null && n == BodyName) { Keep(f); body = f; Version++; Plugin.L.LogInfo("Using the game font " + n + " for text and numbers"); }
                }
                if (!listed && Settings.DebugLog.Value && (head != null || tries == 1)) { listed = true; Plugin.L.LogInfo("Loaded fonts:" + names); }
            }
            catch (Exception e)
            {
                tries = 99;
                Plugin.L.LogWarning("Could not look up the game fonts, using the Unity default: " + e.Message);
            }
        }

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
            tries = 0;
            Version++;
            Plugin.L.LogWarning("Game fonts were lost, using the Unity default until they are found again.");
        }
    }
}
