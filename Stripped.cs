// Authors: Turtle-12 & SlyVitality
// Stand-ins for Unity methods the game build no longer has. 2026-11-25, game 1.2.4p on Unity 6000.4.7f1.
//
// IL2CPP strips engine C# methods the game itself never calls, and the generated interop bindings only list what is
// left. A mod built against an older install then fails with MissingMethodException the first time it reaches one.
// Missing in 1.2.4p: the GUIStyle.font and .clipping setters, GL.PushMatrix / PopMatrix / LoadPixelMatrix(),
// GUI.BeginClip / EndClip, GUIUtility.RotateAroundPivot, Sprite.textureRect, the 2 and 4 argument GUI.DrawTexture,
// RenderTexture.GetTemporary(w, h, depth, format) and the Mathf constants.
//
// The native half of a stripped method still lives in UnityPlayer.dll, so the setters and GL matrix calls are looked up
// there by name. Each lookup can fail, so every caller has a fallback. The rest are rebuilt from methods that remain.

using System;
using System.Runtime.InteropServices;
using Il2CppInterop.Runtime;
using UnityEngine;

namespace DamageTracker
{
    internal static class MathC
    {
        public const float Pi = 3.14159265f;
        public const float Rad2Deg = 180f / Pi;
    }

    // Finds an engine internal call by its managed name, or null when the engine does not register it.
    internal static class ICall
    {
        public static T Find<T>(params string[] names) where T : Delegate
        {
            foreach (var name in names)
            {
                var fn = IL2CPP.il2cpp_resolve_icall(name);
                if (fn != IntPtr.Zero) return Marshal.GetDelegateForFunctionPointer<T>(fn);
            }
            return null;
        }
    }

    // GUIStyle setters stripped from the bindings. Each call is checked with the getter, which is still there; after one
    // failed check that setter is not used again and the style keeps Unity's default.
    internal static class StyleProps
    {
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void SetPtrFn(IntPtr self, IntPtr value);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void SetIntFn(IntPtr self, int value);

        private static readonly Lazy<SetPtrFn> SetFontFn = new(() =>
            ICall.Find<SetPtrFn>("UnityEngine.GUIStyle::set_font_Injected", "UnityEngine.GUIStyle::set_font"));
        private static readonly Lazy<SetIntFn> SetClippingFn = new(() =>
            ICall.Find<SetIntFn>("UnityEngine.GUIStyle::set_clipping_Injected", "UnityEngine.GUIStyle::set_clipping"));

        private static bool fontOff, clippingOff;

        public static void SetFont(GUIStyle s, Font f)
        {
            if (fontOff || f == null) return;
            var fn = SetFontFn.Value;
            if (fn != null)
            {
                fn(s.m_Ptr, f.m_CachedPtr);
                var now = s.font;
                if (now != null && now.GetInstanceID() == f.GetInstanceID()) return;
            }
            fontOff = true;
            Plugin.L.LogWarning("GUIStyle.font cannot be set in this game version, text uses Unity's default font");
        }

        public static void SetClipping(GUIStyle s, TextClipping c)
        {
            if (clippingOff) return;
            var fn = SetClippingFn.Value;
            if (fn != null)
            {
                fn(s.m_Ptr, (int)c);
                if (s.clipping == c) return;
            }
            clippingOff = true;
            Plugin.L.LogWarning("GUIStyle.clipping cannot be set in this game version, text keeps the default clipping");
        }
    }

    // GL.PushMatrix, PopMatrix and the no-argument LoadPixelMatrix, called on the engine directly.
    internal static class GlMatrix
    {
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void VoidFn();

        private static readonly Lazy<(VoidFn push, VoidFn pop, VoidFn pixel)> Fns = new(() => (
            ICall.Find<VoidFn>("UnityEngine.GL::PushMatrix"),
            ICall.Find<VoidFn>("UnityEngine.GL::PopMatrix"),
            ICall.Find<VoidFn>("UnityEngine.GL::LoadPixelMatrix")));

        public static bool Available => Fns.Value.push != null && Fns.Value.pop != null && Fns.Value.pixel != null;
        public static void Push() => Fns.Value.push();
        public static void Pop() => Fns.Value.pop();
        public static void LoadPixelMatrix() => Fns.Value.pixel();
    }

    internal static class GuiXform
    {
        // GUIUtility.RotateAroundPivot. The pivot is in screen GUI coordinates, before any clip group offset: Unity
        // converts it with GUIClip.Unclip, which is stripped too, so callers inside a group add the group's position.
        public static void RotateAroundPivot(float degrees, Vector2 pivot)
        {
            var p = new Vector3(pivot.x, pivot.y, 0f);
            var turn = Matrix4x4.TRS(p, Quaternion.Euler(0f, 0f, degrees), Vector3.one) * Matrix4x4.TRS(-p, Quaternion.identity, Vector3.one);
            GUI.matrix = turn * GUI.matrix;
        }

        // GUI.BeginClip / EndClip. A group with no content and no style clips the same way.
        public static void BeginClip(Rect r) => GUI.BeginGroup(r, GUIContent.none, GUIStyle.none);
        public static void EndClip() => GUI.EndGroup();
    }
}
