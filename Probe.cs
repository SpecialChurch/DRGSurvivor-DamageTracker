// Author: Turtle-12
// One time measurements for deciding how text could be drawn without the game's fonts. Runs only with
// DebugLog on, once, in the menu, and writes its findings to the log:
//   which built in shaders exist,
//   whether AssetBundle calls work in this game build,
//   what the current text path costs per frame compared with drawing the same amount of text as one
//   batch of textured quads, which is what a glyph atlas renderer would do.
// A few dozen frames of test text show in the top left corner of the menu while it runs.

using System;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using Il2CppInterop.Runtime;
using UnityEngine;

namespace DamageTracker
{
    internal static class Probe
    {
        private const int Warm = 15, Measure = 90, Rows = 24, Quads = 800;

        private static readonly string[] ShaderNames =
        {
            "GUI/Text Shader", "Hidden/Internal-GUITexture", "Hidden/Internal-GUITextureClip", "UI/Default",
            "Sprites/Default", "Unlit/Transparent", "Unlit/Texture", "Hidden/Internal-Colored"
        };

        private static int frames;
        private static long oldTicks, glTicks;
        private static bool done, listed, glFailed;
        private static Material mat;
        private static string matName = "none";

        public static void Run()
        {
            if (done || !Settings.DebugLog.Value) return;
            if (Event.current.type != EventType.Repaint) return;
            if (!listed) { listed = true; Report(); }

            frames++;
            long a = Stopwatch.GetTimestamp();
            Hud.BenchText(Rows);
            long b = Stopwatch.GetTimestamp();
            if (!glFailed) TryBatch();
            long c = Stopwatch.GetTimestamp();
            if (frames > Warm) { oldTicks += b - a; glTicks += c - b; }

            if (frames >= Warm + Measure)
            {
                done = true;
                double f = 1000.0 / Stopwatch.Frequency, n = Measure;
                Plugin.L.LogInfo("Text benchmark over " + Measure + " frames: current text path, " + Rows + " rows with outline = " + (oldTicks * f / n).ToString("0.000") +
                                 " ms per frame; batched textured quads, " + Quads + " quads (about " + Rows + " rows of text) = " + (glFailed ? "not available" : (glTicks * f / n).ToString("0.000") + " ms per frame") +
                                 " using shader " + matName);
            }
        }

        private static void TryBatch()
        {
            bool began = false;
            try
            {
                if (!Begin()) { glFailed = true; return; }
                began = true;
                float h = Screen.height;
                for (int i = 0; i < Quads; i++) Quad(10 + (i % 80) * 9, 200 + (i / 80) * 14, 8, 12, h);
                End();
            }
            catch (Exception e)
            {
                glFailed = true;
                Plugin.L.LogInfo("Batched quad benchmark failed: " + e.Message);
                if (began) { try { GL.PopMatrix(); } catch (Exception) { } }
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool Begin()
        {
            if (mat == null)
            {
                foreach (var name in ShaderNames)
                {
                    var sh = Shader.Find(name);
                    if (sh == null) continue;
                    var m = new Material(sh);
                    m.hideFlags = HideFlags.HideAndDontSave;
                    m.mainTexture = Texture2D.whiteTexture;
                    IL2CPP.il2cpp_gchandle_new(m.Pointer, false);
                    mat = m;
                    matName = name;
                    break;
                }
                if (mat == null) return false;
            }
            mat.SetPass(0);
            GL.PushMatrix();
            GL.LoadPixelMatrix();
            GL.Begin(7);
            return true;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void Quad(float x, float y, float w, float h, float screenH)
        {
            float y0 = screenH - y - h, y1 = screenH - y;
            GL.Color(Color.white);
            GL.TexCoord2(0f, 0f); GL.Vertex3(x, y0, 0f);
            GL.TexCoord2(0f, 1f); GL.Vertex3(x, y1, 0f);
            GL.TexCoord2(1f, 1f); GL.Vertex3(x + w, y1, 0f);
            GL.TexCoord2(1f, 0f); GL.Vertex3(x + w, y0, 0f);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void End()
        {
            GL.End();
            GL.PopMatrix();
        }

        private static void Report()
        {
            var sb = new StringBuilder("Shaders found:");
            foreach (var name in ShaderNames)
            {
                try { sb.Append(' ').Append(name).Append(Shader.Find(name) != null ? "=yes" : "=no"); }
                catch (Exception e) { sb.Append(' ').Append(name).Append("=error(").Append(e.Message).Append(')'); }
            }
            Plugin.L.LogInfo(sb.ToString());
            Plugin.L.LogInfo(Bundles());
        }

        // Whether the asset bundle calls exist in the bindings and whether the engine side of one answers.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static string Bundles()
        {
            try
            {
                var names = new StringBuilder();
                foreach (var m in typeof(AssetBundle).GetMethods(BindingFlags.Public | BindingFlags.Static))
                    if (m.Name.StartsWith("LoadFrom")) names.Append(' ').Append(m.Name);
                var loaded = AssetBundle.GetAllLoadedAssetBundles();
                return "AssetBundle: static loaders in the bindings:" + names + "; a call into the engine worked, " + (loaded != null ? "a list came back" : "null came back");
            }
            catch (Exception e) { return "AssetBundle: a call into the engine failed: " + (e.InnerException?.Message ?? e.Message); }
        }
    }
}
