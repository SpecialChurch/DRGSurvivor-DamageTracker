// Author: Turtle-12
// Font lookup. A name is first matched against fonts the game has already loaded (Unity Font objects
// plus the source font of any TextMeshPro asset), then against .ttf and .otf files shipped in the
// plugin's fonts folder. Loading a font from a file is not offered directly by this game's Unity
// build, so several routes are tried and each result is logged. If nothing works the Unity default
// is used and the lookup is retried every few seconds.

using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using BepInEx;
using UnityEngine;

namespace DamageTracker
{
    internal static class Fonts
    {
        private static readonly Dictionary<string, Font> Found = new();
        private static readonly HashSet<string> Missing = new();
        private static readonly Dictionary<string, Font> FileFonts = new();
        private static readonly HashSet<string> FileFailed = new();
        private static string[] files;
        private static bool listed;

        public static int Version;                    // bumps when a font is found, so styles rebuild
        public static bool HasMissing => Missing.Count > 0;

        public static Font Get(string wanted)
        {
            string key = Norm(wanted);
            if (key.Length == 0) return null;
            if (Found.TryGetValue(key, out var f)) return f;
            f = Find(key, wanted);
            if (f != null) { Found[key] = f; Missing.Remove(key); Version++; }
            else Missing.Add(key);
            return f;
        }

        public static void RetryMissing()
        {
            if (Missing.Count == 0) return;
            var keys = new List<string>(Missing);
            foreach (var k in keys) Get(k);
        }

        private static Font Find(string key, string wanted)
        {
            var pool = new List<KeyValuePair<string, Font>>();
            try
            {
                foreach (var f in Resources.FindObjectsOfTypeAll<Font>())
                    if (f != null) pool.Add(new KeyValuePair<string, Font>(f.name, f));
            }
            catch (Exception e) { Plugin.L.LogWarning("Font scan failed: " + e.Message); }
            try
            {
                foreach (var a in Resources.FindObjectsOfTypeAll<TMPro.TMP_FontAsset>())
                    if (a != null && a.sourceFontFile != null) pool.Add(new KeyValuePair<string, Font>(a.name, a.sourceFontFile));
            }
            catch (Exception e) { Plugin.L.LogWarning("TMP font scan failed: " + e.Message); }

            if (!listed)
            {
                listed = true;
                var sb = new StringBuilder("Fonts the game has loaded:");
                foreach (var p in pool) sb.Append(" [").Append(p.Key).Append(']');
                Plugin.L.LogInfo(sb.ToString());
            }

            foreach (var p in pool)
                if (Norm(p.Key).Contains(key)) { Plugin.L.LogInfo("Font '" + wanted + "' using game font " + p.Key); return p.Value; }

            return FromFile(key, wanted);
        }

        private static Font FromFile(string key, string wanted)
        {
            files ??= FindFiles();
            foreach (var path in files)
            {
                if (!Norm(Path.GetFileNameWithoutExtension(path)).Contains(key)) continue;
                if (FileFonts.TryGetValue(path, out var cached)) return cached;
                if (FileFailed.Contains(path)) return null;
                var f = Load(path);
                if (f != null) { FileFonts[path] = f; Plugin.L.LogInfo("Font '" + wanted + "' using file " + Path.GetFileName(path)); return f; }
                FileFailed.Add(path);
                Plugin.L.LogWarning("Font '" + wanted + "': no route could load " + Path.GetFileName(path) + ", using the Unity default");
                return null;
            }
            return null;
        }

        // The usual constructor that takes a path is not in this game's interop, so try the alternatives.
        private static Font Load(string path)
        {
            try
            {
                var f = Font.CreateDynamicFontFromOSFont(path, 16);
                if (f != null) { Plugin.L.LogInfo("Font file route 1 (OS font by path) worked"); return f; }
            }
            catch (Exception e) { Plugin.L.LogInfo("Font file route 1 failed: " + e.Message); }
            try
            {
                var f = new Font();
                var m = typeof(Font).GetMethod("Internal_CreateFont", BindingFlags.NonPublic | BindingFlags.Static);
                if (m != null)
                {
                    m.Invoke(null, new object[] { f, path });
                    Plugin.L.LogInfo("Font file route 2 (Internal_CreateFont) worked");
                    return f;
                }
                Plugin.L.LogInfo("Font file route 2: method not present");
            }
            catch (Exception e) { Plugin.L.LogInfo("Font file route 2 failed: " + (e.InnerException?.Message ?? e.Message)); }
            return null;
        }

        private static string[] FindFiles()
        {
            var list = new List<string>();
            try
            {
                foreach (var ext in new[] { "*.ttf", "*.otf" })
                    list.AddRange(Directory.GetFiles(Paths.PluginPath, ext, SearchOption.AllDirectories));
            }
            catch (Exception) { }
            Plugin.L.LogInfo("Font files found in plugins: " + list.Count);
            return list.ToArray();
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
