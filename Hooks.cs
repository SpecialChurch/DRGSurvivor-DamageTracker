// Authors: Turtle-12 & SlyVitality
// Harmony patches. Each nested class is patched on its own so one game update breaking a hook
// does not take the others down. Read only: nothing here changes game state.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using Assets.Scripts;
using Assets.Scripts.SkillSystem;
using HarmonyLib;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes;
using EGameState = GameController.EGameState;

namespace DamageTracker
{
    internal static class Hooks
    {
        private static Harmony harmony;
        private static bool zoneTickOn;

        public static void Apply(string guid)
        {
            harmony = new Harmony(guid);
            foreach (var t in typeof(Hooks).GetNestedTypes(BindingFlags.NonPublic | BindingFlags.Public))
            {
                if (t.GetCustomAttributes(typeof(HarmonyPatch), false).Length == 0 || t == typeof(ZoneTick)) continue;
                PatchClass(t);
            }
            PatchSearched("Artifact", nameof(ArtifactCode), Artifacts.Targets, typeof(ArtifactCode));
            PatchSearched("Map block", nameof(BlockCode), Blocks.Targets, typeof(BlockCode));
            PatchSearched("Pod landing", nameof(PodLanding), Missions.Landings, typeof(PodLanding));
            PatchSearched("Mission object", nameof(MissionCode), Missions.Targets, typeof(MissionCode));
            if (Settings.DebugLog.Value) NativeCode.Report(harmony);
        }

        // The ground zone tick hook is only needed once an artifact has made a zone, so it is not applied before
        // that. The game updates hundreds of zones every frame and almost none of them matter here.
        public static void EnsureZoneTick()
        {
            if (zoneTickOn) return;
            zoneTickOn = true;
            PatchClass(typeof(ZoneTick));
            Plugin.L.LogInfo("Ground zone tick hook applied");
        }

        // A hook class's targets are patched one by one rather than through Harmony's class processor, so each one goes
        // through NativeCode.Claim first, and one that cannot be patched does not take the others with it.
        private static void PatchClass(Type t)
        {
            List<MethodBase> targets;
            try { targets = TargetsOf(t); }
            catch (Exception e) { Plugin.L.LogWarning("Hook " + t.Name + " failed: " + e.Message); return; }
            var prefix = PatchMethod(t, "Prefix");
            var postfix = PatchMethod(t, "Postfix");
            var finalizer = PatchMethod(t, "Finalizer");
            foreach (var m in targets)
            {
                if (m == null || !NativeCode.Claim(m, t.Name)) continue;
                try { harmony.Patch(m, prefix: prefix, postfix: postfix, finalizer: finalizer); }
                catch (Exception e) { Plugin.L.LogWarning("Hook " + t.Name + " on " + m.DeclaringType?.Name + "." + m.Name + " failed: " + e.Message); }
            }
        }

        private static HarmonyMethod PatchMethod(Type t, string name)
        {
            var m = DeclaredMethod(t, name);
            return m != null ? new HarmonyMethod(m) : null;
        }

        // Lookups of members that may not be there. HarmonyX's AccessTools writes a warning to the log for every miss, which
        // put 100+ warning lines in every log (one per hook class without a Postfix, Finalizer or TargetMethods).
        private const BindingFlags AnyDeclared = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly;

        private static MethodInfo DeclaredMethod(Type t, string name)
        {
            foreach (var m in t.GetMethods(AnyDeclared)) if (m.Name == name) return m;
            return null;
        }

        private static PropertyInfo PropertyOf(Type t, string name)
        {
            try { return t.GetProperty(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance); }
            catch (AmbiguousMatchException) { return null; }
        }

        // TargetMethods() if the class has one, otherwise the method its HarmonyPatch attributes name.
        private static List<MethodBase> TargetsOf(Type t)
        {
            var tm = DeclaredMethod(t, "TargetMethods");
            if (tm != null) return new List<MethodBase>((IEnumerable<MethodBase>)tm.Invoke(null, null));
            Type decl = null;
            string name = null;
            Type[] args = null;
            foreach (HarmonyPatch a in t.GetCustomAttributes(typeof(HarmonyPatch), false))
            {
                decl ??= a.info.declaringType;
                name ??= a.info.methodName;
                args ??= a.info.argumentTypes;
            }
            var m = decl != null && name != null ? AccessTools.Method(decl, name, args) : null;
            if (m == null) throw new Exception("target " + decl?.Name + "." + name + " not found");
            return new List<MethodBase> { m };
        }

        private static IEnumerable<MethodBase> Methods(Type type, params string[] names)
        {
            foreach (var m in AccessTools.GetDeclaredMethods(type))
                if (Array.IndexOf(names, m.Name) >= 0) yield return m;
        }

        private static void H(Tracker.Hk h) => Tracker.Hit(h);

        // Safety skips that are expected: a method left unhooked because its code is shared with other methods, or a call
        // a class check turned away. Each one is the mod working as intended, so they go to the debug log only. Up to
        // 0.5.14 they were warnings and showed in yellow in the console on every launch.
        internal static void Note(string msg) { if (Settings.DebugLog.Value) Plugin.L.LogInfo(msg); }

        // For the run end log: hook calls that were ignored because the object was not the hooked class.
        public static string SharedReport() => Real.Report();

        // The game reuses objects between runs, so what was learned about one is dropped.
        public static void NewRun() => Artifacts.Forget();

        // ---- hooks on shared code -----------------------------------------------------------------
        // The game's build merges functions that compile to the same code, so a hook can be called from methods of other
        // classes. Every hook with an object checks it is the class it hooked (or a subclass) before doing anything, and
        // ignores the call otherwise. The first ignored call per hook is logged with the class it came from, and the run
        // end log counts them. A hook that runs code on the wrong object reads garbage: 0.5.4's nonsense hazard level and
        // missing biome most likely came from the threat counter's Inject hook being called for another class.
        //
        // Single target hooks check with Is<T>. Hooks with many targets register their classes through For(key, ...) in
        // TargetMethods and check with Is(obj, key).
        private static class Real
        {
            private sealed class Check
            {
                public string Name;
                public readonly List<IntPtr> Want = new();
                public readonly HashSet<IntPtr> Ok = new(), Bad = new();
                public long Ignored;
            }

            private static readonly Dictionary<string, Check> ByKey = new();
            private static readonly List<Check> All = new();

            private static class Of<T> where T : Il2CppObjectBase
            {
                public static readonly Check C = Make(typeof(T).Name, new[] { typeof(T) });
            }

            private static Check Make(string name, IEnumerable<Type> types)
            {
                var c = new Check { Name = name };
                foreach (var t in types)
                {
                    IntPtr k = IntPtr.Zero;
                    try { k = Il2CppClassPointerStore.GetNativeClassPointer(t); } catch (Exception) { }
                    if (k != IntPtr.Zero && !c.Ok.Contains(k)) { c.Want.Add(k); c.Ok.Add(k); }
                }
                lock (All) All.Add(c);
                return c;
            }

            public static IEnumerable<MethodBase> For(string key, IEnumerable<MethodBase> methods)
            {
                var list = new List<MethodBase>(methods);
                var types = new List<Type>();
                foreach (var m in list) if (m.DeclaringType != null && !types.Contains(m.DeclaringType)) types.Add(m.DeclaringType);
                ByKey[key] = Make(key, types);
                return list;
            }

            public static bool Is<T>(object o) where T : Il2CppObjectBase => Is(o, Of<T>.C);

            public static bool Is(object o, string key) => Is(o, ByKey.TryGetValue(key, out var c) ? c : null);

            private static bool Is(object o, Check c)
            {
                if (c == null || c.Want.Count == 0) return o != null;
                if (o is not Il2CppObjectBase b) return false;
                IntPtr k;
                try { k = Marshal.ReadIntPtr(b.Pointer); } catch (Exception) { return false; }   // an IL2CPP object starts with its class
                if (c.Ok.Contains(k)) return true;
                if (k != IntPtr.Zero && !c.Bad.Contains(k))
                {
                    foreach (var w in c.Want)
                        if (IL2CPP.il2cpp_class_is_assignable_from(w, k)) { c.Ok.Add(k); return true; }
                    c.Bad.Add(k);
                }
                if (c.Ignored++ == 0)
                    Hooks.Note("Hook on " + c.Name + " was called for a " + ClassName(k) + ": the game shares that code with other methods. Calls like this are ignored.");
                return false;
            }

            private static string ClassName(IntPtr k)
            {
                try { return k == IntPtr.Zero ? "null object" : Marshal.PtrToStringAnsi(IL2CPP.il2cpp_class_get_name(k)); } catch (Exception) { return "other class"; }
            }

            public static string Report()
            {
                var sb = new System.Text.StringBuilder();
                lock (All)
                    foreach (var c in All)
                        if (c.Ignored > 0) sb.Append(sb.Length > 0 ? ", " : "").Append(c.Name).Append(' ').Append(c.Ignored);
                return "Hook calls ignored as not the hooked class (shared code): " + (sb.Length > 0 ? sb.ToString() : "none");
            }
        }

        // ---- picking hook targets by name -----------------------------------------------------------
        // Hook targets for a map feature or exploder: the type's own methods whose names contain one of the parts, and the
        // body of a coroutine named after one. A coroutine runs later in its own class's MoveNext, which is where an
        // exploder's blast reaches other enemies (IEDelayedFriendlyFire), so the method that only builds it is skipped.
        //
        // Small compiled functions are left alone. The game's build merges functions that compile to the same bytes (a
        // method that only sets a field is the same few instructions as hundreds of others), so a hook on one runs for
        // all of them. 0.5.5 hooked the exploder's Explode(), a few instructions living a megabyte away from the rest of
        // its class's code, and the game sat on a black screen. Every target has to pass NativeCode.Hookable, and the
        // compiler's closure classes (lambdas, which are often that small) are not searched. Property accessors are
        // skipped too (they are fields, not code).
        private static IEnumerable<MethodBase> Containing(Type type, params string[] parts)
        {
            var hooked = new List<string>();
            var list = new List<MethodBase>();
            foreach (var m in AccessTools.GetDeclaredMethods(type))
            {
                if (!Matches(m.Name, parts) || !Plain(m)) continue;
                if (!NativeCode.Hookable(m, type.Name)) continue;
                hooked.Add(m.Name);
                list.Add(m);
            }
            foreach (var mn in Coroutines(type, parts))
            {
                if (!NativeCode.Hookable(mn, type.Name + "." + mn.DeclaringType.Name)) continue;
                hooked.Add(mn.DeclaringType.Name + ".MoveNext");
                list.Add(mn);
            }
            if (Settings.DebugLog.Value) Plugin.L.LogInfo("Map feature hooks on " + type.Name + ": " + (hooked.Count > 0 ? string.Join(", ", hooked) : "none"));
            return list;
        }

        // A method that is real code of an object: not static (the hooks check the object), a property accessor,
        // constructor, abstract or generic method, or one that only builds a coroutine.
        private static bool Plain(MethodInfo m) =>
            !m.IsStatic && !m.IsSpecialName && !m.IsAbstract && !m.ContainsGenericParameters && !m.IsConstructor && m.ReturnType.Name != "IEnumerator";

        // The MoveNext of each coroutine the type declares (the compiler's _Name_d__N classes), all of them when no parts
        // are given.
        private static IEnumerable<MethodInfo> Coroutines(Type type, string[] parts)
        {
            foreach (var n in type.GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic))
            {
                if (n.ContainsGenericParameters || !n.Name.Contains("_d__")) continue;
                if (parts != null && parts.Length > 0 && !Matches(n.Name, parts)) continue;
                var mn = DeclaredMethod(n, "MoveNext");
                if (mn != null) yield return mn;
            }
        }

        private static bool Matches(string name, string[] parts)
        {
            foreach (var p in parts) if (name.Contains(p)) return true;
            return false;
        }

        // Checks a game method's compiled code before it is hooked by search. Two signs that the build merged it with
        // other methods (identical code folding, where one copy serves every method that compiled to the same bytes):
        //   - it is tiny: under MinBytes, or a leaf (no stack frame, so it calls nothing; no unwind entry in the DLL),
        //   - it sits far from the rest of its class's code. The game's code is laid out class by class, and the one
        //     copy of a merged function stays wherever the linker kept it, usually in some other class's stretch. The
        //     exploder's Explode() that caused 0.5.5's black screen was a megabyte away from its class.
        private static class NativeCode
        {
            private const int MinBytes = 64;
            private const long MaxDistance = 256 * 1024;

            [DllImport("kernel32.dll")]
            private static extern IntPtr RtlLookupFunctionEntry(ulong pc, out ulong imageBase, IntPtr history);

            private static readonly Dictionary<Type, long> Centers = new();
            private static readonly Dictionary<IntPtr, string> Claimed = new(), ClaimedBy = new();

            // Every hook goes through here before it is patched. The game's build merges methods that compile to the same
            // code into one function, and two hooks on one function break the hooking library: in 0.5.8 the falling
            // rock's Inject and another block's Inject were one function, both got hooked, and the game crashed when a
            // Salt Pits column dropped rocks. So a method whose function is already hooked is left alone; the hook that
            // is there runs for it too (and its class check decides whether the call is its own).
            public static bool Claim(MethodBase m, string owner)
            {
                IntPtr code = Code(m, out _);
                if (code == IntPtr.Zero) return true;   // no native function to share (a field accessor, say)
                string name = m.DeclaringType?.Name + "." + m.Name;
                if (Claimed.TryGetValue(code, out var first))
                {
                    // The same hook (one hook class, or one search) already sits on that function and runs for this
                    // method too, so nothing is lost: only the debug log mentions it. A different hook there means this
                    // method's own handling is missing, which is worth a warning.
                    string msg = "Not hooking " + name + " (" + owner + "): the game compiled it into the same function as " + first + ", which is already hooked";
                    if (ClaimedBy[code] == owner) Hooks.Note(msg + " by the same hook, so it is covered");
                    else Plugin.L.LogWarning(msg + " by " + ClaimedBy[code]);
                    return false;
                }
                Claimed[code] = name;
                ClaimedBy[code] = owner;
                return true;
            }

            // Debug log: every hooked method whose code is small enough to be shared, explicit hooks included. Those are
            // still protected by the class check (Real), this says where it may matter.
            public static void Report(Harmony h)
            {
                var small = new List<string>();
                foreach (var m in h.GetPatchedMethods())
                {
                    int size = Size(Code(m, out _));
                    if (size >= 0 && size < MinBytes) small.Add(m.DeclaringType?.Name + "." + m.Name + " (" + (size == 0 ? "a few instructions" : size + " bytes") + ")");
                }
                Plugin.L.LogInfo("Hooked methods with code small enough to be shared: " + (small.Count > 0 ? string.Join(", ", small) : "none"));
            }

            // quiet: no warning per skipped method, for searches that skip many small helpers on purpose.
            public static bool Hookable(MethodBase m, string owner, bool quiet = false)
            {
                IntPtr code = Code(m, out string why);
                if (code == IntPtr.Zero)
                {
                    // Could not measure: a method the game's own code names is fine, a compiler made one is not risked.
                    if (!m.Name.Contains("b__")) return true;
                    if (!quiet) Hooks.Note("Not hooking " + owner + "." + m.Name + ": " + why);
                    return false;
                }
                int size = Size(code);
                if (size < MinBytes)
                {
                    if (!quiet) Hooks.Note("Not hooking " + owner + "." + m.Name + ": " + (size == 0 ? "its code is a few instructions" : "its code is " + size + " bytes") + ", which the game can share with other methods");
                    return false;
                }
                // A coroutine's MoveNext is placed next to the class that runs it.
                var home = m.DeclaringType != null && m.DeclaringType.IsNested && m.DeclaringType.Name.Contains("_d__") ? m.DeclaringType.DeclaringType : m.DeclaringType;
                long center = home != null ? Center(home) : 0;
                long away = center != 0 ? Math.Abs(code.ToInt64() - center) : 0;
                if (away > MaxDistance)
                {
                    if (!quiet) Hooks.Note("Not hooking " + owner + "." + m.Name + ": its code is " + away / 1024 + " KB from the rest of " + home.Name + "'s, which is where the game keeps code it shares between classes");
                    return false;
                }
                return true;
            }

            // The middle of a class's code: the median address of its methods. 0 when it has too few to tell.
            private static long Center(Type t)
            {
                if (Centers.TryGetValue(t, out long c)) return c;
                var at = new List<long>();
                foreach (var m in AccessTools.GetDeclaredMethods(t))
                {
                    if (m.IsSpecialName || m.IsAbstract || m.ContainsGenericParameters) continue;
                    var p = Code(m, out _);
                    if (p != IntPtr.Zero) at.Add(p.ToInt64());
                }
                at.Sort();
                c = at.Count >= 3 ? at[at.Count / 2] : 0;
                Centers[t] = c;
                return c;
            }

            private static IntPtr Code(MethodBase m, out string why)
            {
                why = null;
                try
                {
                    var f = Il2CppInterop.Common.Il2CppInteropUtils.GetIl2CppMethodInfoPointerFieldForGeneratedMethod(m);
                    var info = f != null ? (IntPtr)f.GetValue(null) : IntPtr.Zero;
                    if (info == IntPtr.Zero) { why = "no native method found"; return IntPtr.Zero; }
                    var code = Marshal.ReadIntPtr(info);   // an IL2CPP MethodInfo starts with the code pointer
                    if (code == IntPtr.Zero) why = "no native code found";
                    return code;
                }
                catch (Exception e) { why = "its code could not be checked (" + e.GetType().Name + ")"; return IntPtr.Zero; }
            }

            // The length of the function at code, from the DLL's unwind table; 0 for a leaf, -1 for no code.
            private static int Size(IntPtr code)
            {
                if (code == IntPtr.Zero) return -1;
                try
                {
                    var fn = RtlLookupFunctionEntry((ulong)code.ToInt64(), out _, IntPtr.Zero);
                    if (fn == IntPtr.Zero) return 0;
                    uint begin = (uint)Marshal.ReadInt32(fn), end = (uint)Marshal.ReadInt32(fn, 4);
                    return (int)(end - begin);
                }
                catch (Exception) { return -1; }
            }
        }

        // ---- the environment ----------------------------------------------------------------------
        // Every hit on an enemy, whoever dealt it, and every death. See Tracker.HitStart for how a hit that is not the
        // player's is measured and named.

        [HarmonyPatch(typeof(Enemy), "TakeDamage")]
        private static class EnemyHit
        {
            private static void Prefix(Enemy __instance, long __0, EDamageType __2, EDamageSource __4, Entity __5, out bool __state)
            {
                long t = Perf.T();
                __state = Real.Is<Enemy>(__instance);
                if (__state) Tracker.HitStart(__instance, __0, __2, __4, __5);
                Perf.Add(Sec.Hit, t);
            }

            private static void Finalizer(Enemy __instance, bool __state)
            {
                if (!__state) return;
                long t = Perf.T();
                Tracker.HitEnd(__instance);
                Perf.Add(Sec.Hit, t);
            }
        }

        [HarmonyPatch(typeof(Enemy), "Die")]
        private static class EnemyDie
        {
            private static void Prefix(Enemy __instance, long __1)
            {
                long t = Perf.T();
                if (Real.Is<Enemy>(__instance)) Tracker.Killed(__instance, __1);
                Perf.Add(Sec.Hit, t);
            }
        }

        // ---- the player ---------------------------------------------------------------------------
        // Hits on the player and healing, measured as health lost and gained, and the interest some gear pays at the drop
        // pod, read off the wallet around the payout. See Tracker.PlayerHitEnd for how a hit is split up.

        [HarmonyPatch(typeof(Player), "TakeDamage")]
        private static class PlayerHurt
        {
            private static void Prefix(Player __instance, long __0, EDamageType __2, EDamageSource __4, Entity __5, bool __6, out Tracker.PlayerHit __state) =>
                __state = Real.Is<Player>(__instance) ? Tracker.PlayerHitStart(__instance, __0, __2, __4, __5, __6) : default;

            private static void Postfix(Player __instance, bool __result, Tracker.PlayerHit __state) { if (__state.Ok) Tracker.PlayerHitEnd(__instance, __state, __result); }
            private static void Finalizer(Tracker.PlayerHit __state) => Tracker.PlayerHitDone(__state);
        }

        [HarmonyPatch(typeof(CoreGameEvents), "TriggerPlayerDodge")]
        private static class PlayerDodge { private static void Postfix() => Tracker.Dodged(); }

        [HarmonyPatch(typeof(CoreGameEvents), "TriggerCoreRunEnd")]
        private static class RunEnd { private static void Postfix(ECoreRunEndCondition __0) => Tracker.RunEnded(__0); }

        // The outro and the end screen each get the end condition too, and the end screen decides between its win and fail
        // titles itself (isWin). A run where the game reported a win at the run's end but the end screen said Mission
        // Failed is the reason these are read as well; the end screen's own call is what the review shows.
        [HarmonyPatch(typeof(CoreGameEvents), "TriggerCoreRunOutro")]
        private static class RunOutro { private static void Postfix(ECoreRunEndCondition __0) => Tracker.RunOutro(__0); }

        [HarmonyPatch(typeof(DRS.UI.UIEndScreen), "Setup")]
        private static class EndScreen
        {
            private static void Postfix(DRS.UI.UIEndScreen __instance, ECoreRunEndCondition __0)
            {
                if (!Real.Is<DRS.UI.UIEndScreen>(__instance)) return;
                try { Tracker.EndScreenShown(__0, __instance.isWin); } catch (Exception e) { Tracker.LogOnce("endscreen", "Could not read the end screen: " + e.Message); }
            }
        }

        [HarmonyPatch(typeof(Player), "Heal")]
        private static class PlayerHeal
        {
            private static void Prefix(Player __instance, out long __state) => __state = Real.Is<Player>(__instance) ? Tracker.HpOf(__instance) : -1;
            private static void Postfix(Player __instance, long __0, EHealType __1, long __state) { if (__state >= 0) Tracker.Healed(__instance, __state, __0, __1); }
        }

        [HarmonyPatch(typeof(QHandlerCurrencyInterest), "OnDropPodEnter")]
        private static class Interest
        {
            private static void Prefix(QHandlerCurrencyInterest __instance, out Tracker.Purse __state)
            {
                __state = default;
                if (!Real.Is<QHandlerCurrencyInterest>(__instance)) return;
                try { __state = Tracker.PurseOf(__instance.wallet); } catch (Exception) { }
            }

            private static void Finalizer(QHandlerCurrencyInterest __instance, Tracker.Purse __state)
            {
                if (!__state.Ok) return;
                try { Tracker.InterestPaid(__instance.wallet, __state); } catch (Exception) { }
            }
        }

        // Map features that hurt enemies. While their code runs, damage, outright kills, statuses and freezes that are not the
        // player's go to the feature's name, a part of the Biome Hazards row (Exploders have a row of their own, see
        // Tracker.EnvGroup). The names match the game's own damage source names where there is one (Falling Icicle, Hot
        // Rock, Red Vine), so both routes land on the same part. A feature missing from this list is still counted, by the
        // hit hook above, under the game's damage source name or as "Environment", with what was going on in the log.
        // Pods and other mission objects are found by search further down (Missions).
        private static string EnterEnv(object o, string key, string name) => Real.Is(o, key) ? Tracker.EnterEnv(name) : Tracker.EnvCtx;

        // Exploders blow up through their own weapon (ActivateWeapon), and the blast reaches other enemies a moment later
        // from a coroutine (IEDelayedFriendlyFire), so both are covered. Explode() itself compiles to a few instructions the
        // game shares with other code, and is left out by the size check: hooking it in 0.5.5 left the game on a black
        // screen. All exploder kinds (cryo ones too) share this weapon.
        [HarmonyPatch]
        private static class EnvExploder
        {
            private static IEnumerable<MethodBase> TargetMethods() => Real.For(nameof(EnvExploder), Containing(typeof(ExplosionWeaponHandler), "ActivateWeapon", "Explode", "FriendlyFire"));
            private static void Prefix(object __instance, out string __state) => __state = EnterEnv(__instance, nameof(EnvExploder), "Exploders");
            private static void Finalizer(string __state) => Tracker.LeaveEnv(__state);
        }

        [HarmonyPatch]
        private static class EnvExplosivePlant
        {
            private static IEnumerable<MethodBase> TargetMethods() => Real.For(nameof(EnvExplosivePlant), Containing(typeof(ExplosivePlant), "Explode"));
            private static void Prefix(object __instance, out string __state) => __state = EnterEnv(__instance, nameof(EnvExplosivePlant), "Explosive Plant");
            private static void Finalizer(string __state) => Tracker.LeaveEnv(__state);
        }

        [HarmonyPatch]
        private static class EnvExplosiveSpore
        {
            private static IEnumerable<MethodBase> TargetMethods() => Real.For(nameof(EnvExplosiveSpore), Containing(typeof(Assets.Scripts.LevelGeneration.ExplosiveSpore), "Explode"));
            private static void Prefix(object __instance, out string __state) => __state = EnterEnv(__instance, nameof(EnvExplosiveSpore), "Explosive Spore");
            private static void Finalizer(string __state) => Tracker.LeaveEnv(__state);
        }

        [HarmonyPatch]
        private static class EnvFallingIcicle
        {
            private static IEnumerable<MethodBase> TargetMethods() => Real.For(nameof(EnvFallingIcicle), Containing(typeof(Assets.Scripts.LevelGeneration.GlacialStrataFallingIcicle), "OnLand"));
            private static void Prefix(object __instance, out string __state) => __state = EnterEnv(__instance, nameof(EnvFallingIcicle), "Falling Icicle");
            private static void Finalizer(string __state) => Tracker.LeaveEnv(__state);
        }

        [HarmonyPatch]
        private static class EnvDesertTwister
        {
            private static IEnumerable<MethodBase> TargetMethods() => Real.For(nameof(EnvDesertTwister), Containing(typeof(Assets.Scripts.LevelGeneration.DesertTwisterSystem), "TickDamage"));
            private static void Prefix(object __instance, out string __state) => __state = EnterEnv(__instance, nameof(EnvDesertTwister), "Desert Twister");
            private static void Finalizer(string __state) => Tracker.LeaveEnv(__state);
        }

        [HarmonyPatch]
        private static class EnvHotRock
        {
            private static IEnumerable<MethodBase> TargetMethods() => Real.For(nameof(EnvHotRock), Containing(typeof(Assets.Scripts.LevelGeneration.HotRockSystem), "Tick"));
            private static void Prefix(object __instance, out string __state) => __state = EnterEnv(__instance, nameof(EnvHotRock), "Hot Rock");
            private static void Finalizer(string __state) => Tracker.LeaveEnv(__state);
        }

        [HarmonyPatch]
        private static class EnvRedVine
        {
            private static IEnumerable<MethodBase> TargetMethods() => Real.For(nameof(EnvRedVine), Containing(typeof(Assets.Scripts.LevelGeneration.RedVineSystem), "Tick"));
            private static void Prefix(object __instance, out string __state) => __state = EnterEnv(__instance, nameof(EnvRedVine), "Red Vine");
            private static void Finalizer(string __state) => Tracker.LeaveEnv(__state);
        }

        // ---- map blocks ------------------------------------------------------------------------
        // Every block the map is built from (subclasses of the game's MineableBlock): TNT detonators, Ommoran crystals,
        // ground spikes, the Salt Pits falling rocks and the columns that drop them, glacial columns, and whatever a later
        // update adds. While one's code runs, hits on enemies that are not the player's, and statuses and freezes, go to
        // Biome Hazards under the block's own name (Tracker.BlockCtx). Being hit (TakeDamage, DamageTweening: where
        // weapons and the pickaxe reach a block) is left out. 0.5.7 found falling rocks this way: mining a Salt Pits
        // column dropped rocks that hit 21 enemies for 6,870 under plain "Environment".
        private static class Blocks
        {
            // Keyed by the game's class, read from the object itself: a base class method (MineableBlock.Die) running for
            // a falling rock is named after the rock.
            private static readonly Dictionary<IntPtr, string> NameOf = new();

            public static List<MethodBase> Targets()
            {
                var sw = Stopwatch.StartNew();
                var list = new List<MethodBase>();
                int blocks = 0, skipped = 0;
                var biomes = BiomePrefixes();
                Type[] all;
                try { all = typeof(Assets.Scripts.LevelGeneration.MineableBlock).Assembly.GetTypes(); }
                catch (ReflectionTypeLoadException e) { all = Array.FindAll(e.Types, x => x != null); }
                foreach (var t in all)
                {
                    if (!t.IsClass || t.ContainsGenericParameters || !typeof(Assets.Scripts.LevelGeneration.MineableBlock).IsAssignableFrom(t)) continue;
                    string name = Name(t.Name, biomes);
                    Remember(NameOf, t, name);
                    blocks++;
                    foreach (var m in AccessTools.GetDeclaredMethods(t))
                    {
                        if (!Plain(m) || m.Name == "TakeDamage" || m.Name == "DamageTweening") continue;
                        if (NativeCode.Hookable(m, t.Name, true)) list.Add(m); else skipped++;
                    }
                    foreach (var mn in Coroutines(t, null))
                    {
                        if (!NativeCode.Hookable(mn, t.Name, true)) { skipped++; continue; }
                        Remember(NameOf, mn.DeclaringType, name);
                        list.Add(mn);
                    }
                }
                Plugin.L.LogInfo("Map block hooks: " + list.Count + " methods on " + blocks + " kinds of block (" + skipped + " left out as code the game may share), found in " + sw.ElapsedMilliseconds + " ms");
                return list;
            }

            public static string Of(object o) => NameFrom(NameOf, o);

            // The biome names the game's code uses in class names ("SaltPits", from BiomeDataSaltPits), longest first.
            private static List<string> BiomePrefixes()
            {
                var list = new List<string>();
                try
                {
                    foreach (var t in typeof(BiomeData).Assembly.GetTypes())
                        if (t.IsSubclassOf(typeof(BiomeData)) && t.Name.StartsWith("BiomeData") && t.Name.Length > 9) list.Add(t.Name.Substring(9));
                }
                catch (Exception) { }
                list.Sort((a, b) => b.Length.CompareTo(a.Length));
                return list;
            }

            // "SaltPitsFallingRock" to "Falling Rock" (the biome is dropped when a name is left), "TNTDetonator" to
            // "TNT Detonator".
            private static string Name(string cls, List<string> biomes)
            {
                foreach (var b in biomes)
                    if (cls.StartsWith(b) && cls.Length > b.Length && Words(cls.Substring(b.Length)).Contains(" ")) { cls = cls.Substring(b.Length); break; }
                return Words(cls);
            }
        }

        // A class name split into words: "ExchangePod" to "Exchange Pod", "TNTDetonator" to "TNT Detonator".
        private static string Words(string s)
        {
            var sb = new System.Text.StringBuilder();
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                bool up = char.IsUpper(c);
                if (i > 0 && up && (char.IsLower(s[i - 1]) || (i + 1 < s.Length && char.IsLower(s[i + 1]) && char.IsUpper(s[i - 1])))) sb.Append(' ');
                sb.Append(c);
            }
            return sb.ToString();
        }

        // The name a search gave an object's class, read from the object itself (an IL2CPP object starts with its class).
        private static string NameFrom(Dictionary<IntPtr, string> names, object o)
        {
            if (o is not Il2CppObjectBase b) return null;
            try { return names.TryGetValue(Marshal.ReadIntPtr(b.Pointer), out var n) ? n : null; } catch (Exception) { return null; }
        }

        private static void Remember(Dictionary<IntPtr, string> names, Type t, string name)
        {
            try { var k = Il2CppClassPointerStore.GetNativeClassPointer(t); if (k != IntPtr.Zero) names[k] = name; } catch (Exception) { }
        }

        private static class BlockCode
        {
            private static void Prefix(object __instance, out string __state)
            {
                string name = Real.Is(__instance, nameof(BlockCode)) ? Blocks.Of(__instance) : null;
                __state = name != null ? Tracker.EnterBlock(name) : Tracker.BlockCtx;
            }

            private static void Finalizer(string __state) => Tracker.LeaveBlock(__state);
        }

        // ---- mission objects ----------------------------------------------------------------------
        // Things a mission brings in that can hurt enemies, found by search so new ones are picked up too:
        //   - every pod that lands: any MonoBehaviour whose class name ends in "Pod" (the supply pod, the exchange pod Brood
        //     Harvest calls in, the drop pod, and whatever a later update adds), through its methods with "Land" in the name,
        //   - B0b-33, Escort Duty's drilldozer (Bobby in the game's class names): everything its classes run, and the
        //     mission handlers' coroutines named after it (its explosion at the end).
        // While one's code runs, hits on enemies that are not the player's and enemies killed outright go to a part named
        // after its class, on the row Tracker.EnvGroup picks. 0.5.9 only hooked the supply pod: a Brood Harvest run had
        // 416,813 damage on plain Environment, in jumps a few seconds after each objective (the drop pod landing, most
        // likely), and 152 enemies killed outright with no known cause (2.28M health).
        private static class Missions
        {
            private static readonly Dictionary<IntPtr, string> NameOf = new();
            private static List<MethodBase> landings, rest;

            // A pod's own landing method (HandleLanding, OnLand) also puts the landing on the review's timeline; the
            // callbacks it sets up (the compiler's b__ methods) and B0b-33's code only name damage.
            public static List<MethodBase> Landings() { Search(); return landings; }
            public static List<MethodBase> Targets() { Search(); return rest; }
            public static string Of(object o) => NameFrom(NameOf, o);

            private static void Search()
            {
                if (landings != null) return;
                landings = new List<MethodBase>();
                rest = new List<MethodBase>();
                var sw = Stopwatch.StartNew();
                int skipped = 0;
                Type[] all;
                try { all = typeof(SupplyPod).Assembly.GetTypes(); }
                catch (ReflectionTypeLoadException e) { all = Array.FindAll(e.Types, x => x != null); }
                var families = new List<string>();
                foreach (var t in all)
                {
                    if (!t.IsClass || t.IsNested || t.ContainsGenericParameters || !typeof(UnityEngine.MonoBehaviour).IsAssignableFrom(t)) continue;
                    if (t.Name.EndsWith("Pod"))
                    {
                        string name = Words(t.Name);
                        foreach (var m in Containing(t, "Land"))
                        {
                            Remember(NameOf, m.DeclaringType, name);
                            (m.Name.Contains("b__") || m.Name == "MoveNext" ? rest : landings).Add(m);
                        }
                    }
                    else if (t.Name.StartsWith("Bobby"))
                    {
                        string name = Names.Game(Words(t.Name));
                        if (!families.Contains("Bobby")) families.Add("Bobby");
                        foreach (var m in AccessTools.GetDeclaredMethods(t))
                        {
                            if (!Plain(m)) continue;
                            if (NativeCode.Hookable(m, t.Name, true)) { Remember(NameOf, t, name); rest.Add(m); } else skipped++;
                        }
                        foreach (var mn in Coroutines(t, null))
                        {
                            if (NativeCode.Hookable(mn, t.Name, true)) { Remember(NameOf, mn.DeclaringType, name); rest.Add(mn); } else skipped++;
                        }
                    }
                }
                // A mission handler's coroutines named after one of the objects above (EscortMissionHandler.IEBobbyExplosionSequence).
                foreach (var t in all)
                {
                    if (!t.IsClass || t.IsNested || !t.Name.EndsWith("MissionHandler")) continue;
                    foreach (var f in families)
                        foreach (var mn in Coroutines(t, new[] { f }))
                        {
                            if (NativeCode.Hookable(mn, t.Name, true)) { Remember(NameOf, mn.DeclaringType, Names.Game(f)); rest.Add(mn); } else skipped++;
                        }
                }
                Plugin.L.LogInfo("Mission object hooks: " + landings.Count + " pod landings and " + rest.Count + " other methods (" + skipped + " left out as code the game may share), found in " + sw.ElapsedMilliseconds + " ms");
            }
        }

        private static class MissionCode
        {
            private static void Prefix(object __instance, out string __state)
            {
                string name = Real.Is(__instance, nameof(MissionCode)) ? Missions.Of(__instance) : null;
                __state = name != null ? Tracker.EnterEnv(name) : Tracker.EnvCtx;
            }

            private static void Finalizer(string __state) => Tracker.LeaveEnv(__state);
        }

        private static class PodLanding
        {
            private static void Prefix(object __instance, out string __state)
            {
                string name = Real.Is(__instance, nameof(PodLanding)) ? Missions.Of(__instance) : null;
                __state = name != null ? Tracker.EnterEnv(name) : Tracker.EnvCtx;
                if (name != null) Tracker.Event("pod", name + " Landed");
            }

            private static void Finalizer(string __state) => Tracker.LeaveEnv(__state);
        }

        // The game's explosion code, used by weapons, exploders, TNT and the like. It only names a hit nobody else
        // claims: "Explosion", or the weapon it was handed (see Tracker.HitStart).
        [HarmonyPatch]
        private static class Explosions
        {
            private static IEnumerable<MethodBase> TargetMethods() => Methods(typeof(ExplosionHandler), "Explode", "ExplodeShrapnel");

            private static void Prefix(ExplosionHandler __instance, WeaponHandler __0, out Tracker.Blast __state)
            {
                __state = Real.Is<ExplosionHandler>(__instance) ? Tracker.EnterExplosion(__0) : Tracker.CurrentBlast();
            }

            private static void Finalizer(Tracker.Blast __state) => Tracker.LeaveExplosion(__state);
        }

        [HarmonyPatch(typeof(ExplosionHandler), "DoMiningKillDamage")]
        private static class MiningExplosion
        {
            private static void Prefix(ExplosionHandler __instance, out Tracker.Blast __state)
            {
                __state = Real.Is<ExplosionHandler>(__instance) ? Tracker.EnterExplosion(null) : Tracker.CurrentBlast();
            }

            private static void Finalizer(Tracker.Blast __state) => Tracker.LeaveExplosion(__state);
        }

        // ---- run state, damage ledger, crits ------------------------------------------------
        // The static event triggers below take no object (or only plain values) and cannot be checked by class. They are
        // sizeable functions that read their own event fields, which is not code the build merges.

        [HarmonyPatch(typeof(GameController), "UpdateGameState")]
        private static class State
        {
            private static void Postfix(GameController __instance, EGameState __0)
            {
                if (!Real.Is<GameController>(__instance)) return;
                Tracker.Gc = __instance;
                Tracker.OnState(__0);
            }
        }

        [HarmonyPatch(typeof(CoreStatTracker), "OnPlayerDamageDone")]
        private static class DamageDone
        {
            private static void Prefix(CoreStatTracker __instance, PlayerDamageDoneArgs __0)
            {
                long t = Perf.T();
                if (Real.Is<CoreStatTracker>(__instance)) Tracker.Damage(__0);
                Perf.Add(Sec.Damage, t);
            }
        }

        // ---- milestones on the review timeline ------------------------------------------------

        [HarmonyPatch(typeof(CoreGameEvents), "TriggerSecondaryObjectiveCompleted")]
        private static class SecondaryDone { private static void Postfix() => Tracker.Event("secondary", "Secondary Objective Completed"); }

        [HarmonyPatch]
        private static class ObjectiveDone
        {
            private static IEnumerable<MethodBase> TargetMethods() => Methods(typeof(LevelObjectiveTracker), "OnObjectiveCompleted");
            private static void Postfix(object __instance) { if (Real.Is<LevelObjectiveTracker>(__instance)) Tracker.Event("objective", "Main Objective Completed"); }
        }

        [HarmonyPatch(typeof(CoreGameEvents), "TriggerStageBossSpawned")]
        private static class BossSpawned
        {
            private static void Postfix(StageBossSpawnArgs __0)
            {
                Tracker.Event("boss", "Boss Spawned");
                if (!Real.Is<StageBossSpawnArgs>(__0)) return;
                try { Tracker.BossesSpawned(__0); } catch (Exception e) { Tracker.LogOnce("boss-args", "Could not read the boss spawn: " + e.Message); }
            }
        }

        // The drop pod landing is put on the timeline by the pod search (Missions): the game's TriggerDropPodLanded, hooked here
        // up to 0.5.10, never fired in any saved run.

        [HarmonyPatch(typeof(CoreGameEvents), "TriggerPlayerEnteredDropPod")]
        private static class PodEntered { private static void Postfix() => Tracker.Event("pod", "Ended the Depth by entering the Drop Pod"); }

        [HarmonyPatch(typeof(CoreStatTracker), "OnThreatLevel")]
        private static class ThreatLevel
        {
            private static void Prefix(CoreStatTracker __instance, int __0) { if (Real.Is<CoreStatTracker>(__instance)) Tracker.Threat(__0); }
        }

        // The game's threat counter, read every frame, and the run settings it is given, read once per run for the mission
        // type, biome and hazard level. Awake covers a counter that is created without being injected.
        [HarmonyPatch(typeof(MinionGrower), "Inject")]
        private static class GrowerInject
        {
            private static void Postfix(MinionGrower __instance, RunSettingsManager __2)
            {
                if (!Real.Is<MinionGrower>(__instance)) return;
                Tracker.Grower = __instance;
                if (Real.Is<RunSettingsManager>(__2)) Tracker.RunSettings = __2;
            }
        }

        [HarmonyPatch(typeof(MinionGrower), "Awake")]
        private static class GrowerAwake
        {
            private static void Postfix(MinionGrower __instance) { if (Real.Is<MinionGrower>(__instance)) Tracker.Grower = __instance; }
        }

        [HarmonyPatch(typeof(CoreStatTracker), "OnCoreRunStarted")]
        private static class CoreStarted
        {
            private static void Postfix(CoreStatTracker __instance) { if (Real.Is<CoreStatTracker>(__instance)) Tracker.EnsureRun(); }
        }

        [HarmonyPatch(typeof(CoreStatTracker), "OnArtifactEquipped")]
        private static class ArtifactEquipped
        {
            private static void Prefix(CoreStatTracker __instance, PlayerArtifactEquippedArgs __0)
            {
                if (!Real.Is<CoreStatTracker>(__instance)) return;
                H(Tracker.Hk.ArtifactEquipped);
                try { Tracker.Event("artifact", "Artifact: " + __0.ArtifactSkillData.Title); } catch (Exception) { }
            }
        }

        [HarmonyPatch(typeof(RunStateManager), "Inject")]
        private static class RsmInject
        {
            private static void Postfix(RunStateManager __instance) { if (Real.Is<RunStateManager>(__instance)) Tracker.Rsm = __instance; }
        }

        [HarmonyPatch(typeof(RunStateManager), "OnCoreRunStarted")]
        private static class RsmStarted
        {
            private static void Postfix(RunStateManager __instance) { if (Real.Is<RunStateManager>(__instance)) Tracker.Rsm = __instance; }
        }

        [HarmonyPatch(typeof(CombatUtils), "GetIsCrit")]
        private static class IsCrit
        {
            private static void Postfix(bool __result, float __0, double __1, double __2) { long t = Perf.T(); Tracker.Roll(__result, __0, __1, __2); Perf.Add(Sec.Roll, t); }
        }

        // ---- weapons ------------------------------------------------------------------------

        [HarmonyPatch(typeof(WeaponHandler), "GetTotalDamage")]
        private static class TotalDamage
        {
            private static void Prefix() => Tracker.RollSuper = false;
            private static void Postfix(WeaponHandler __instance, bool __0, Enemy __1)
            {
                long t = Perf.T();
                if (Real.Is<WeaponHandler>(__instance)) Tracker.WeaponRoll(__instance, __0, __1);
                Perf.Add(Sec.Roll, t);
            }
        }

        [HarmonyPatch(typeof(WeaponHandler), "Init")]
        private static class WeaponInit
        {
            private static void Postfix(WeaponHandler __instance) { if (Real.Is<WeaponHandler>(__instance)) Tracker.Weapon(__instance); }
        }

        [HarmonyPatch(typeof(WeaponHandler), "OnDestroy")]
        private static class WeaponDestroy
        {
            private static void Prefix(WeaponHandler __instance) { if (Real.Is<WeaponHandler>(__instance)) Tracker.WeaponGone(__instance); }
        }

        // The game adding status stacks to a weapon's own total, whatever applied them. See Tracker.StatusApplied.
        [HarmonyPatch(typeof(WeaponHandler), "TrackStatusEffects")]
        private static class WeaponStatus
        {
            private static void Postfix(WeaponHandler __instance, int __0)
            {
                long t = Perf.T();
                if (Real.Is<WeaponHandler>(__instance)) Tracker.WeaponTracked(__instance, __0);
                Perf.Add(Sec.Status, t);
            }
        }

        // ---- statuses and freezes -------------------------------------------------------------

        // Every status application. Also one of the calls a freeze can start in, see Freezes.
        [HarmonyPatch(typeof(StatusEffectHandler), "Apply", new[] { typeof(EStatusEffect), typeof(int) })]
        private static class StatusApply
        {
            private static void Prefix(StatusEffectHandler __instance, out bool __state)
            {
                __state = Real.Is<StatusEffectHandler>(__instance);
                if (__state) Freezes.Enter(__instance);
            }

            private static void Postfix(EStatusEffect __0, int __1, bool __state)
            {
                if (!__state) return;
                long t = Perf.T();
                Tracker.StatusApplied(Names.Stat(__0), __1);
                Perf.Add(Sec.Status, t);
            }

            private static void Finalizer(StatusEffectHandler __instance, bool __state) { if (__state) Freezes.Leave(__instance, "Apply"); }
        }

        // Electrocute and corrode jump from an enemy to its neighbors. Those applications happen inside the apply
        // call of whatever hit the first enemy, so they are marked and not credited to that weapon. Every spread method
        // the game has is covered by name.
        [HarmonyPatch]
        private static class StatusSpread
        {
            private static IEnumerable<MethodBase> TargetMethods()
            {
                foreach (var m in AccessTools.GetDeclaredMethods(typeof(StatusEffectHandler)))
                    if (m.Name.Contains("Spread") && Plain(m)) yield return m;
            }

            private static void Prefix(StatusEffectHandler __instance, out bool __state)
            {
                __state = Real.Is<StatusEffectHandler>(__instance);
                if (__state) Tracker.SpreadEnter();
            }

            private static void Finalizer(bool __state) { if (__state) Tracker.SpreadLeave(); }
        }

        // Freezes. The game compiled DoFreeze into its callers, so a freeze can start inside Apply (cold or frozen stacks),
        // AttemptFreeze or DoFreeze, and those calls nest. The outermost call on an enemy notes whether it was frozen when
        // it began, and when it ends a freeze is counted if the enemy is frozen now and was not then. The coroutine the
        // frozen state runs in (IEFrozen) starting outside all of those counts too, for a freeze that comes another way.
        // No time window: an enemy that thaws and freezes again is counted again.
        private static class Freezes
        {
            private struct Frame { public IntPtr Enemy; public int Depth; public bool Was; }
            private static readonly Frame[] Open = new Frame[16];
            private static int open;

            public static void Enter(StatusEffectHandler h)
            {
                IntPtr p;
                try { p = h.Pointer; } catch (Exception) { return; }
                for (int i = open - 1; i >= 0; i--) if (Open[i].Enemy == p) { Open[i].Depth++; return; }
                if (open >= Open.Length) return;
                bool was = true;
                try { was = h.IsFrozen; } catch (Exception) { }
                Open[open++] = new Frame { Enemy = p, Depth = 1, Was = was };
            }

            public static void Leave(StatusEffectHandler h, string path)
            {
                IntPtr p;
                try { p = h.Pointer; } catch (Exception) { return; }
                for (int i = open - 1; i >= 0; i--)
                {
                    if (Open[i].Enemy != p) continue;
                    if (--Open[i].Depth > 0) return;
                    bool was = Open[i].Was;
                    for (int j = i; j < open - 1; j++) Open[j] = Open[j + 1];
                    open--;
                    if (was) return;
                    bool now = false;
                    try { now = h.IsFrozen; } catch (Exception) { }
                    if (now) Count(path);
                    return;
                }
            }

            public static bool Inside(StatusEffectHandler h)
            {
                IntPtr p;
                try { p = h.Pointer; } catch (Exception) { return false; }
                for (int i = 0; i < open; i++) if (Open[i].Enemy == p) return true;
                return false;
            }

            public static void Count(string path)
            {
                if (Tracker.FirstTime("freeze", path)) Plugin.L.LogInfo("Freeze seen through " + path);
                Tracker.FreezeStarted();
            }
        }

        [HarmonyPatch(typeof(StatusEffectHandler), "AttemptFreeze")]
        private static class FreezeAttempt
        {
            private static void Prefix(StatusEffectHandler __instance, out bool __state)
            {
                __state = Real.Is<StatusEffectHandler>(__instance);
                if (__state) Freezes.Enter(__instance);
            }

            private static void Finalizer(StatusEffectHandler __instance, bool __state) { if (__state) Freezes.Leave(__instance, "AttemptFreeze"); }
        }

        [HarmonyPatch(typeof(StatusEffectHandler), "DoFreeze")]
        private static class FreezeDo
        {
            private static void Prefix(StatusEffectHandler __instance, out bool __state)
            {
                __state = Real.Is<StatusEffectHandler>(__instance);
                if (__state) Freezes.Enter(__instance);
            }

            private static void Finalizer(StatusEffectHandler __instance, bool __state) { if (__state) Freezes.Leave(__instance, "DoFreeze"); }
        }

        [HarmonyPatch]
        private static class FrozenStarts
        {
            private static IEnumerable<MethodBase> TargetMethods() => Methods(typeof(StatusEffectHandler), "IEFrozen");

            private static void Postfix(StatusEffectHandler __instance)
            {
                if (Real.Is<StatusEffectHandler>(__instance) && !Freezes.Inside(__instance)) Freezes.Count("IEFrozen");
            }
        }

        // Statuses applied while a weapon's apply method runs are credited to that weapon, per type. The extra
        // statuses a build adds to hits come through the second method and are told apart in the log.
        [HarmonyPatch]
        private static class StatusContext
        {
            private static IEnumerable<MethodBase> TargetMethods() => Methods(typeof(WeaponHandler), "ApplyStatusEffects");

            private static void Prefix(WeaponHandler __instance, out StatusFrame __state)
            {
                if (!Real.Is<WeaponHandler>(__instance)) { __state = Tracker.CurrentStatus(); return; }
                H(Tracker.Hk.StatusCtx);
                __state = Tracker.PushStatus(__instance, false);
            }

            private static void Finalizer(StatusFrame __state) => Tracker.PopStatus(__state);
        }

        [HarmonyPatch]
        private static class StatusExtraContext
        {
            private static IEnumerable<MethodBase> TargetMethods() => Methods(typeof(WeaponHandler), "ApplyOtherStatusEffects");

            private static void Prefix(WeaponHandler __instance, out StatusFrame __state)
            {
                if (!Real.Is<WeaponHandler>(__instance)) { __state = Tracker.CurrentStatus(); return; }
                H(Tracker.Hk.StatusCtx);
                __state = Tracker.PushStatus(__instance, true);
            }

            private static void Finalizer(StatusFrame __state) => Tracker.PopStatus(__state);
        }

        [HarmonyPatch(typeof(WeaponHandler), "AddWeaponLevel")]
        private static class WeaponLevel
        {
            private static void Postfix(WeaponHandler __instance)
            {
                if (!Real.Is<WeaponHandler>(__instance)) return;
                try { Tracker.Event("level", __instance.Data.Title + " Level: " + __instance.WeaponLevel); } catch (Exception) { }
            }
        }

        [HarmonyPatch(typeof(WeaponHandler), "AddOverclock")]
        private static class Overclock
        {
            private static void Postfix(WeaponHandler __instance, AOverclockData __0)
            {
                if (!Real.Is<WeaponHandler>(__instance)) return;
                try { Tracker.Event("overclock", __instance.Data.Title + " Overclock: " + OverclockTitle(__0)); } catch (Exception) { }
            }

            // The overclock's name as the game shows it. Up to 0.5.12 this was the asset's name ("U OverclockStatMod FistOfFury").
            private static string OverclockTitle(AOverclockData oc)
            {
                string t = null;
                try { t = oc.Title; } catch (Exception) { }
                return string.IsNullOrWhiteSpace(t) ? oc.name.Replace('_', ' ') : t.Trim();
            }
        }

        // Weapons created while Bosco is being equipped belong to Bosco.
        [HarmonyPatch(typeof(Player), "EquipBoscoWeapon")]
        private static class BoscoEquip
        {
            private static void Prefix(Player __instance, out bool __state)
            {
                __state = Real.Is<Player>(__instance);
                if (!__state) return;
                H(Tracker.Hk.BoscoEquip);
                Tracker.Boscoing = true;
            }

            private static void Finalizer(bool __state) { if (__state) Tracker.Boscoing = false; }
        }

        [HarmonyPatch(typeof(Player), "EquipBoscoStarterWeapon")]
        private static class BoscoStarter
        {
            private static void Prefix(Player __instance, out bool __state)
            {
                __state = Real.Is<Player>(__instance);
                if (__state) Tracker.Boscoing = true;
            }

            private static void Finalizer(bool __state) { if (__state) Tracker.Boscoing = false; }
        }

        // ---- default melee: punch, pickaxe swing, body collisions ------------------------------------
        // Damage the game reports while the player's own bonk, mine or collision code runs is the player's body hitting
        // something, for every class (the Driver's ram is the one that deals damage today). An artifact that acts inside
        // one of these enters its own source on top, so its damage stays its own.

        private static bool EnterMelee(Player p, Tracker.Hk h)
        {
            if (!Real.Is<Player>(p)) return false;
            long t = Perf.T();
            H(h);
            Tracker.EnterMelee();
            Perf.Add(Sec.Melee, t);
            return true;
        }

        [HarmonyPatch(typeof(Player), "TryBonk")]
        private static class Bonk
        {
            private static void Prefix(Player __instance, out bool __state) => __state = EnterMelee(__instance, Tracker.Hk.Bonk);
            private static void Finalizer(bool __state) { if (__state) Tracker.Leave(); }
        }

        [HarmonyPatch(typeof(Player), "TryMine")]
        private static class Mine
        {
            private static void Prefix(Player __instance, out bool __state) => __state = EnterMelee(__instance, Tracker.Hk.Mine);
            private static void Finalizer(bool __state) { if (__state) Tracker.Leave(); }
        }

        [HarmonyPatch(typeof(Player), "OnCollisionEnter")]
        private static class Collision
        {
            private static void Prefix(Player __instance, out bool __state) => __state = EnterMelee(__instance, Tracker.Hk.Collision);
            private static void Finalizer(bool __state) { if (__state) Tracker.Leave(); }
        }

        // ---- artifacts -----------------------------------------------------------------------------
        // Every artifact the game can give is hooked the same way: the trigger artifacts (subclasses of the game's
        // AbstractArtifactTrigger) and the class artifacts (whose data is a ClassArtifactData). All of their code is
        // hooked, as long as it passes the size check, plus any coroutine they run. While one of them runs, damage,
        // statuses, freezes, and the ground zones and projectiles it creates belong to it, under the title in its own data
        // and the damage type the data lists, if any. A new artifact needs nothing added here.
        private static class Artifacts
        {
            private sealed class Info { public string Name; public int Type = -1; }

            private static readonly Dictionary<Type, PropertyInfo> DataOf = new();      // artifact class: its data property
            private static readonly Dictionary<Type, PropertyInfo> OwnerOf = new();     // coroutine class: the artifact running it
            private static readonly Dictionary<IntPtr, Info> Known = new();             // artifact object: name and type
            private static readonly Dictionary<Type, PropertyInfo> TypeOf = new();      // data class: its DamageType property

            public static List<MethodBase> Targets()
            {
                var sw = Stopwatch.StartNew();
                var list = new List<MethodBase>();
                int artifacts = 0, skipped = 0;
                Type[] all;
                try { all = typeof(AbstractArtifactTrigger).Assembly.GetTypes(); }
                catch (ReflectionTypeLoadException e) { all = Array.FindAll(e.Types, x => x != null); }
                foreach (var t in all)
                {
                    // The name test only keeps the search short; the data property decides.
                    if (!t.IsClass || t.IsAbstract || t.ContainsGenericParameters || !t.Name.Contains("Artifact")) continue;
                    var data = DataProperty(t);
                    if (data == null) continue;
                    // A trigger artifact, or a class artifact: one whose data is a ClassArtifactData and that the game sets up
                    // on the player with it (a method taking that data and the Player). The class select button holds the
                    // same data but is set up with click handlers, so it does not count.
                    bool trigger = typeof(AbstractArtifactTrigger).IsAssignableFrom(t);
                    if (!trigger && !(typeof(ClassArtifactData).IsAssignableFrom(data.PropertyType) && SetUpOnPlayer(t, data.PropertyType))) continue;
                    DataOf[t] = data;
                    artifacts++;
                    foreach (var m in AccessTools.GetDeclaredMethods(t))
                    {
                        if (!Plain(m)) continue;
                        if (NativeCode.Hookable(m, t.Name, true)) list.Add(m); else skipped++;
                    }
                    foreach (var mn in Coroutines(t, null))
                    {
                        var owner = PropertyOf(mn.DeclaringType, "__4__this");
                        if (owner == null) continue;
                        if (!NativeCode.Hookable(mn, t.Name, true)) { skipped++; continue; }
                        OwnerOf[mn.DeclaringType] = owner;
                        list.Add(mn);
                    }
                }
                Plugin.L.LogInfo("Artifact hooks: " + list.Count + " methods on " + artifacts + " artifacts (" + skipped + " left out as code the game may share), found in " + sw.ElapsedMilliseconds + " ms");
                return list;
            }

            public static void Forget() => Known.Clear();

            private static bool SetUpOnPlayer(Type t, Type data)
            {
                foreach (var m in AccessTools.GetDeclaredMethods(t))
                {
                    bool d = false, p = false;
                    foreach (var a in m.GetParameters())
                    {
                        if (a.ParameterType == data) d = true;
                        else if (a.ParameterType == typeof(Player)) p = true;
                    }
                    if (d && p) return true;
                }
                return false;
            }

            private static PropertyInfo DataProperty(Type t)
            {
                foreach (var p in t.GetProperties(BindingFlags.Public | BindingFlags.Instance))
                    if (p.GetIndexParameters().Length == 0 && typeof(ArtifactSkillData).IsAssignableFrom(p.PropertyType)) return p;
                return null;
            }

            // The artifact a hooked call belongs to: the object itself, or the artifact running the coroutine.
            public static bool Enter(object o)
            {
                if (o is not Il2CppObjectBase b) return false;
                var t = o.GetType();
                if (OwnerOf.TryGetValue(t, out var owner))
                {
                    try { b = owner.GetValue(o) as Il2CppObjectBase; } catch (Exception) { return false; }
                    if (b == null) return false;
                    t = b.GetType();
                }
                IntPtr p;
                try { p = b.Pointer; } catch (Exception) { return false; }
                if (!Known.TryGetValue(p, out var a))
                {
                    // Not remembered until its data says who it is: an artifact's first call can come before the game
                    // has given it its data.
                    a = Read(b, t);
                    if (a.Name == null) return false;
                    if (Known.Count > 500) Known.Clear();
                    Known[p] = a;
                }
                H(Tracker.Hk.Artifact);
                Tracker.EnterArtifact(a.Name, a.Type);
                return true;
            }

            private static Info Read(Il2CppObjectBase b, Type t)
            {
                var a = new Info();
                if (!DataOf.TryGetValue(t, out var prop)) return a;
                try
                {
                    var d = prop.GetValue(b) as ASkillData;
                    if (d == null) return a;
                    a.Name = string.IsNullOrEmpty(d.Title) ? t.Name : d.Title;
                    try { Icons.Remember(a.Name, d.Icon); } catch (Exception) { }
                    var dt = d.GetType();
                    if (!TypeOf.TryGetValue(dt, out var tp)) TypeOf[dt] = tp = PropertyOf(dt, "DamageType");
                    if (tp != null && tp.PropertyType == typeof(EDamageType)) a.Type = Names.Dmg((EDamageType)tp.GetValue(d));
                    if (Tracker.FirstTime("artifact", a.Name)) Plugin.L.LogInfo("Artifact " + a.Name + " (" + t.Name + ")" + (a.Type >= 0 ? ", " + Names.Damage[a.Type] : ""));
                }
                catch (Exception) { }
                return a;
            }
        }

        // Hooks found by a search (artifacts, map blocks) are patched one method at a time, so one the patcher cannot
        // handle does not take the rest with it.
        private static void PatchSearched(string what, string key, Func<List<MethodBase>> search, Type patch)
        {
            List<MethodBase> targets;
            try { targets = new List<MethodBase>(Real.For(key, search())); }
            catch (Exception e) { Plugin.L.LogWarning(what + " hooks failed: " + e.Message); return; }
            var prefix = new HarmonyMethod(AccessTools.Method(patch, "Prefix"));
            var finalizer = new HarmonyMethod(AccessTools.Method(patch, "Finalizer"));
            int failed = 0;
            foreach (var m in targets)
            {
                if (!NativeCode.Claim(m, what + " search")) continue;
                try { harmony.Patch(m, prefix: prefix, finalizer: finalizer); }
                catch (Exception e)
                {
                    if (failed++ < 5) Plugin.L.LogWarning(what + " hook " + m.DeclaringType?.Name + "." + m.Name + " failed: " + e.Message);
                }
            }
            if (failed > 0) Plugin.L.LogWarning(what + " hooks: " + failed + " of " + targets.Count + " could not be applied");
        }

        private static class ArtifactCode
        {
            private static void Prefix(object __instance, out bool __state)
            {
                __state = Real.Is(__instance, nameof(ArtifactCode)) && Artifacts.Enter(__instance);
            }

            private static void Finalizer(bool __state) { if (__state) Tracker.Leave(); }
        }

        // Ground zones and projectiles created inside an artifact are remembered, and their later
        // damage ticks are credited to that artifact.
        [HarmonyPatch]
        private static class ZoneCreated
        {
            private static IEnumerable<MethodBase> TargetMethods() => Methods(typeof(GroundZone), "Init");

            private static void Postfix(GroundZone __instance)
            {
                if (!Real.Is<GroundZone>(__instance)) return;
                H(Tracker.Hk.ZoneInit);
                Tracker.OwnZone(__instance);
            }
        }

        [HarmonyPatch]
        private static class ZoneTick
        {
            private static IEnumerable<MethodBase> TargetMethods() => Methods(typeof(GroundZone), "Update");
            private static void Prefix(GroundZone __instance, out bool __state) => __state = Real.Is<GroundZone>(__instance) && Tracker.EnterZone(__instance);
            private static void Finalizer(bool __state) { if (__state) Tracker.Leave(); }
        }

        [HarmonyPatch]
        private static class ProjectileFired
        {
            private static IEnumerable<MethodBase> TargetMethods() => Methods(typeof(Projectile), "Shoot");

            private static void Postfix(Projectile __instance)
            {
                if (!Real.Is<Projectile>(__instance)) return;
                H(Tracker.Hk.ProjFired);
                Tracker.OwnProjectile(__instance);
            }
        }

        [HarmonyPatch]
        private static class ProjectileHitting
        {
            private static IEnumerable<MethodBase> TargetMethods() => Methods(typeof(Projectile), "ProjectileHit");

            private static void Prefix(Projectile __instance, out bool __state)
            {
                __state = Real.Is<Projectile>(__instance);
                if (!__state) return;
                H(Tracker.Hk.ProjHit);
                Tracker.EnterProjectile(__instance);
            }

            private static void Finalizer(bool __state) { if (__state) Tracker.Leave(); }
        }
    }
}
