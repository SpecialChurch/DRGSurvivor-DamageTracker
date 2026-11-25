// Author: Turtle-12
// Font lookup. A name is matched against the .ttf and .otf files in the plugins folder. Loading a font
// from a file is not offered directly by this game's Unity build, so several routes are tried and each
// result is logged. If nothing works the Unity default is used. A font that is not found is remembered,
// so the search never runs twice for it. The game's own fonts are not used.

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
        private static readonly HashSet<string> Failed = new();
        private static readonly Dictionary<string, Font> FileFonts = new();
        private static readonly HashSet<string> FileFailed = new();
        private static string[] files;

        public static int Version;                    // bumps when a font is found, so styles rebuild

        public static Font Get(string wanted)
        {
            string key = Norm(wanted);
            if (key.Length == 0 || Failed.Contains(key)) return null;
            if (Found.TryGetValue(key, out var f)) return f;
            f = FromFile(key, wanted);
            if (f != null) { Found[key] = f; Version++; }
            else Failed.Add(key);
            return f;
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
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static Font Route1(string path) => Font.CreateDynamicFontFromOSFont(path, 16);

        private static Font Load(string path)
        {
            try
            {
                var f = Route1(path); // in its own method: a missing method is thrown when the caller is compiled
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
