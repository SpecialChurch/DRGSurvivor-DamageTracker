// Author: Turtle-12
// Harmony patches. Each nested class is patched on its own so one game update breaking a hook
// does not take the others down. Read only: nothing here changes game state.

using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.InteropServices;
using Assets.Scripts;
using Assets.Scripts.SkillSystem;
using HarmonyLib;
using EGameState = GameController.EGameState;

namespace DamageTracker
{
    internal static class Hooks
    {
        private static Harmony harmony;
        private static bool zoneTickOn, enemyDeathOn;

        public static void Apply(string guid)
        {
            harmony = new Harmony(guid);
            foreach (var t in typeof(Hooks).GetNestedTypes(BindingFlags.NonPublic | BindingFlags.Public))
            {
                if (t.GetCustomAttributes(typeof(HarmonyPatch), false).Length == 0 || t == typeof(ZoneTick) || t == typeof(EnemyDeath)) continue;
                try { harmony.CreateClassProcessor(t).Patch(); }
                catch (Exception e) { Plugin.L.LogWarning("Hook " + t.Name + " failed: " + e.Message); }
            }
            if (Settings.DebugLog.Value) NativeCode.Report(harmony);
        }

        // The ground zone tick hook is only needed once an artifact has made a zone, so it is not applied before
        // that. The game updates hundreds of zones every frame and almost none of them matter here.
        public static void EnsureZoneTick()
        {
            if (zoneTickOn) return;
            zoneTickOn = true;
            try
            {
                harmony.CreateClassProcessor(typeof(ZoneTick)).Patch();
                Plugin.L.LogInfo("Ground zone tick hook applied");
                if (Settings.DebugLog.Value)
                {
                    var names = new List<string>();
                    foreach (var m in AccessTools.GetDeclaredMethods(typeof(GroundZone))) names.Add(m.Name);
                    Plugin.L.LogInfo("GroundZone methods: " + string.Join(", ", names));
                }
            }
            catch (Exception e) { Plugin.L.LogWarning("Hook ZoneTick failed: " + e.Message); }
        }

        // Enemy deaths are only watched once a boss has spawned, since every kill in the run would otherwise call it.
        public static void EnsureEnemyDeath()
        {
            if (enemyDeathOn) return;
            enemyDeathOn = true;
            try { harmony.CreateClassProcessor(typeof(EnemyDeath)).Patch(); }
            catch (Exception e) { Plugin.L.LogWarning("Hook EnemyDeath failed: " + e.Message); }
        }

        private static IEnumerable<MethodBase> Methods(Type type, params string[] names)
        {
            foreach (var m in AccessTools.GetDeclaredMethods(type))
                if (Array.IndexOf(names, m.Name) >= 0) yield return m;
        }

        // An artifact's display name, read from the game once per artifact. Each artifact hook enters its source with
        // Tracker.EnterArtifact and always pairs that with Tracker.Leave in a Finalizer. Some of these hooks run on every damage
        // event or enemy death, and reading the title converts a game string each time.
        private static readonly Dictionary<IntPtr, string> DataNames = new();

        private static string NameOf(ASkillData data, string fallback)
        {
            if (data == null) return fallback;
            if (DataNames.TryGetValue(data.Pointer, out var name)) return name;
            name = fallback;
            try
            {
                if (!string.IsNullOrEmpty(data.Title)) name = data.Title;
                Icons.Remember(name, data.Icon);
            }
            catch (Exception) { }
            DataNames[data.Pointer] = name;
            return name;
        }

        private static void H(Tracker.Hk h) => Tracker.Hit(h);

        // Hook targets for a map feature or exploder: the type's own methods whose names contain one of the parts, and the
        // body of a coroutine named after one. A coroutine runs later in its own class's MoveNext, which is where an
        // exploder's blast reaches other enemies (IEDelayedFriendlyFire), so the method that only builds it is skipped.
        //
        // Small compiled functions are left alone. The game's build merges functions that compile to the same bytes (a
        // method that only sets a field is the same few instructions as hundreds of others), so a hook on one runs for
        // all of them. 0.5.5 hooked the exploder's Explode(), a few instructions living a megabyte away from the rest of
        // its class's code, and the game sat on a black screen. Every target now has to pass NativeCode.Hookable, and the
        // compiler's closure classes (lambdas, which are often that small) are not searched. Property accessors are
        // skipped too (they are fields, not code).
        private static IEnumerable<MethodBase> Containing(Type type, params string[] parts)
        {
            var hooked = new List<string>();
            foreach (var m in AccessTools.GetDeclaredMethods(type))
            {
                if (!Matches(m.Name, parts) || m.IsSpecialName || m.IsAbstract || m.ContainsGenericParameters) continue;
                if (m.ReturnType.Name == "IEnumerator") continue;
                if (!NativeCode.Hookable(m, type.Name)) continue;
                hooked.Add(m.Name);
                yield return m;
            }
            foreach (var n in type.GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic))
            {
                if (n.ContainsGenericParameters || !n.Name.Contains("_d__") || !Matches(n.Name, parts)) continue;
                var mn = AccessTools.DeclaredMethod(n, "MoveNext");
                if (mn == null || !NativeCode.Hookable(mn, type.Name + "." + n.Name)) continue;
                hooked.Add(n.Name + ".MoveNext");
                yield return mn;
            }
            if (Settings.DebugLog.Value) Plugin.L.LogInfo("Map feature hooks on " + type.Name + ": " + (hooked.Count > 0 ? string.Join(", ", hooked) : "none"));
        }

        private static bool Matches(string name, string[] parts)
        {
            foreach (var p in parts) if (name.Contains(p)) return true;
            return false;
        }

        // Checks a game method's compiled code before it is hooked by name search. A leaf function (no stack frame, so it
        // calls nothing) has no unwind entry in the game's DLL and counts as 0 bytes. Anything under MinBytes is the kind
        // of code the build shares between unrelated methods.
        private static class NativeCode
        {
            private const int MinBytes = 64;

            [DllImport("kernel32.dll")]
            private static extern IntPtr RtlLookupFunctionEntry(ulong pc, out ulong imageBase, IntPtr history);

            // Debug log: every hooked method whose code is small enough to be shared, explicit hooks included. They have
            // run fine so far, but a hook there also runs wherever else the game uses the same code.
            public static void Report(Harmony h)
            {
                var small = new List<string>();
                foreach (var m in h.GetPatchedMethods())
                {
                    int size = Size(m, out _);
                    if (size >= 0 && size < MinBytes) small.Add(m.DeclaringType?.Name + "." + m.Name + " (" + (size == 0 ? "a few instructions" : size + " bytes") + ")");
                }
                Plugin.L.LogInfo("Hooked methods with code small enough to be shared: " + (small.Count > 0 ? string.Join(", ", small) : "none"));
            }

            public static bool Hookable(MethodBase m, string owner)
            {
                int size = Size(m, out string why);
                if (size >= MinBytes) return true;
                // Could not measure: a method the game's own code names is fine, a compiler made one is not risked.
                if (size < 0 && !m.Name.Contains("b__")) return true;
                Plugin.L.LogWarning("Not hooking " + owner + "." + m.Name + ": " + (size < 0 ? why : size == 0 ? "its code is a few instructions" : "its code is " + size + " bytes") + ", which the game can share with other methods");
                return false;
            }

            private static int Size(MethodBase m, out string why)
            {
                why = null;
                try
                {
                    var f = Il2CppInterop.Common.Il2CppInteropUtils.GetIl2CppMethodInfoPointerFieldForGeneratedMethod(m);
                    var info = f != null ? (IntPtr)f.GetValue(null) : IntPtr.Zero;
                    if (info == IntPtr.Zero) { why = "no native method found"; return -1; }
                    var code = Marshal.ReadIntPtr(info);   // an IL2CPP MethodInfo starts with the code pointer
                    if (code == IntPtr.Zero) { why = "no native code found"; return -1; }
                    var fn = RtlLookupFunctionEntry((ulong)code.ToInt64(), out _, IntPtr.Zero);
                    if (fn == IntPtr.Zero) return 0;
                    uint begin = (uint)Marshal.ReadInt32(fn), end = (uint)Marshal.ReadInt32(fn, 4);
                    return (int)(end - begin);
                }
                catch (Exception e) { why = "its code could not be checked (" + e.GetType().Name + ")"; return -1; }
            }
        }

        // ---- the environment ----------------------------------------------------------------------
        // Every hit on an enemy, whoever dealt it, and every death. See Tracker.HitStart for how a hit that is not the
        // player's is measured and named.

        [HarmonyPatch(typeof(Enemy), "TakeDamage")]
        private static class EnemyHit
        {
            private static void Prefix(Enemy __instance, long __0, EDamageType __2, EDamageSource __4, Entity __5) { long t = Perf.T(); Tracker.HitStart(__instance, __0, __2, __4, __5); Perf.Add(Sec.Hit, t); }
            private static void Finalizer(Enemy __instance) { long t = Perf.T(); Tracker.HitEnd(__instance); Perf.Add(Sec.Hit, t); }
        }

        [HarmonyPatch(typeof(Enemy), "Die")]
        private static class EnemyDie { private static void Prefix(Enemy __instance) { long t = Perf.T(); Tracker.Killed(__instance); Perf.Add(Sec.Hit, t); } }

        // Map features that hurt enemies. While their code runs, damage, outright kills, statuses and freezes that are not the
        // player's go to the feature's name, a part of the Biome Hazards row (Supply Pod and Exploders have rows of their own,
        // see Tracker.EnvGroup). The names match the game's own damage source names where there is one (Falling Icicle, Hot
        // Rock, Red Vine), so both routes land on the same part. A feature missing from this list is still counted, as
        // "Environment", with what was going on at the time in the log.
        [HarmonyPatch]
        private static class EnvSupplyPod
        {
            private static IEnumerable<MethodBase> TargetMethods() => Containing(typeof(SupplyPod), "HandleLanding");
            private static void Prefix(out string __state) => __state = Tracker.EnterEnv("Supply Pod");
            private static void Finalizer(string __state) => Tracker.LeaveEnv(__state);
        }

        // Exploders blow up through their own weapon (ActivateWeapon), and the blast reaches other enemies a moment later
        // from a coroutine (IEDelayedFriendlyFire), so both are covered. Explode() itself compiles to a few instructions the
        // game shares with other code, and is left out by the size check: hooking it in 0.5.5 left the game on a black
        // screen. All exploder kinds (cryo ones too) share this weapon.
        [HarmonyPatch]
        private static class EnvExploder
        {
            private static IEnumerable<MethodBase> TargetMethods() => Containing(typeof(ExplosionWeaponHandler), "ActivateWeapon", "Explode", "FriendlyFire");
            private static void Prefix(out string __state) => __state = Tracker.EnterEnv("Exploders");
            private static void Finalizer(string __state) => Tracker.LeaveEnv(__state);
        }

        [HarmonyPatch]
        private static class EnvExplosivePlant
        {
            private static IEnumerable<MethodBase> TargetMethods() => Containing(typeof(ExplosivePlant), "Explode");
            private static void Prefix(out string __state) => __state = Tracker.EnterEnv("Explosive Plant");
            private static void Finalizer(string __state) => Tracker.LeaveEnv(__state);
        }

        [HarmonyPatch]
        private static class EnvExplosiveSpore
        {
            private static IEnumerable<MethodBase> TargetMethods() => Containing(typeof(Assets.Scripts.LevelGeneration.ExplosiveSpore), "Explode");
            private static void Prefix(out string __state) => __state = Tracker.EnterEnv("Explosive Spore");
            private static void Finalizer(string __state) => Tracker.LeaveEnv(__state);
        }

        [HarmonyPatch]
        private static class EnvFallingIcicle
        {
            private static IEnumerable<MethodBase> TargetMethods() => Containing(typeof(Assets.Scripts.LevelGeneration.GlacialStrataFallingIcicle), "OnLand");
            private static void Prefix(out string __state) => __state = Tracker.EnterEnv("Falling Icicle");
            private static void Finalizer(string __state) => Tracker.LeaveEnv(__state);
        }

        [HarmonyPatch]
        private static class EnvDesertTwister
        {
            private static IEnumerable<MethodBase> TargetMethods() => Containing(typeof(Assets.Scripts.LevelGeneration.DesertTwisterSystem), "TickDamage");
            private static void Prefix(out string __state) => __state = Tracker.EnterEnv("Desert Twister");
            private static void Finalizer(string __state) => Tracker.LeaveEnv(__state);
        }

        [HarmonyPatch]
        private static class EnvHotRock
        {
            private static IEnumerable<MethodBase> TargetMethods() => Containing(typeof(Assets.Scripts.LevelGeneration.HotRockSystem), "Tick");
            private static void Prefix(out string __state) => __state = Tracker.EnterEnv("Hot Rock");
            private static void Finalizer(string __state) => Tracker.LeaveEnv(__state);
        }

        [HarmonyPatch]
        private static class EnvRedVine
        {
            private static IEnumerable<MethodBase> TargetMethods() => Containing(typeof(Assets.Scripts.LevelGeneration.RedVineSystem), "Tick");
            private static void Prefix(out string __state) => __state = Tracker.EnterEnv("Red Vine");
            private static void Finalizer(string __state) => Tracker.LeaveEnv(__state);
        }

        // ---- run state, damage ledger, crits ------------------------------------------------

        [HarmonyPatch(typeof(GameController), "UpdateGameState")]
        private static class State { private static void Postfix(EGameState __0) => Tracker.OnState(__0); }

        [HarmonyPatch(typeof(CoreStatTracker), "OnPlayerDamageDone")]
        private static class DamageDone
        {
            private static void Prefix(PlayerDamageDoneArgs __0) { long t = Perf.T(); Tracker.Damage(__0); Perf.Add(Sec.Damage, t); }
        }

        // ---- milestones on the review timeline ------------------------------------------------

        [HarmonyPatch(typeof(CoreGameEvents), "TriggerSecondaryObjectiveCompleted")]
        private static class SecondaryDone { private static void Postfix() => Tracker.Event("secondary", "Secondary objective complete"); }

        [HarmonyPatch]
        private static class ObjectiveDone
        {
            private static IEnumerable<MethodBase> TargetMethods() => Methods(typeof(LevelObjectiveTracker), "OnObjectiveCompleted");
            private static void Postfix() => Tracker.Event("objective", "Objective complete");
        }

        [HarmonyPatch(typeof(CoreGameEvents), "TriggerStageBossSpawned")]
        private static class BossSpawned
        {
            private static void Postfix(Il2CppInterop.Runtime.InteropTypes.Il2CppObjectBase __0)
            {
                Tracker.Event("boss", "Boss spawned");
                try { Tracker.BossSpawnedBy(__0); } catch (Exception) { }
            }
        }

        [HarmonyPatch(typeof(CoreGameEvents), "TriggerEnemyDeath")]
        private static class EnemyDeath { private static void Postfix(EnemyDeathArgs __0) => Tracker.EnemyDied(__0); }

        [HarmonyPatch(typeof(CoreGameEvents), "TriggerDropPodLanded")]
        private static class PodLanded { private static void Postfix() => Tracker.Event("pod", "Drop pod landed"); }

        [HarmonyPatch(typeof(CoreGameEvents), "TriggerPlayerEnteredDropPod")]
        private static class PodEntered { private static void Postfix() => Tracker.Event("pod", "Entered the drop pod"); }

        [HarmonyPatch(typeof(CoreStatTracker), "OnThreatLevel")]
        private static class ThreatLevel { private static void Prefix(int __0) => Tracker.Threat(__0); }

        // The game's threat counter, read every frame, and the run settings it is given, read once per run for the mission
        // type, biome and hazard level. Awake covers a counter that is created without being injected.
        [HarmonyPatch(typeof(MinionGrower), "Inject")]
        private static class GrowerInject
        {
            private static void Postfix(MinionGrower __instance, RunSettingsManager __2)
            {
                Tracker.Grower = __instance;
                if (__2 != null) Tracker.RunSettings = __2;
            }
        }

        [HarmonyPatch(typeof(MinionGrower), "Awake")]
        private static class GrowerAwake { private static void Postfix(MinionGrower __instance) => Tracker.Grower = __instance; }

        [HarmonyPatch(typeof(CoreStatTracker), "OnCoreRunStarted")]
        private static class CoreStarted { private static void Postfix() => Tracker.EnsureRun(); }

        [HarmonyPatch(typeof(CoreStatTracker), "OnArtifactEquipped")]
        private static class ArtifactEquipped
        {
            private static void Prefix(PlayerArtifactEquippedArgs __0)
            {
                H(Tracker.Hk.ArtifactEquipped);
                try { Tracker.Event("artifact", "Artifact: " + __0.ArtifactSkillData.Title); } catch (Exception) { }
            }
        }

        [HarmonyPatch(typeof(RunStateManager), "Inject")]
        private static class RsmInject { private static void Postfix(RunStateManager __instance) => Tracker.Rsm = __instance; }

        [HarmonyPatch(typeof(RunStateManager), "OnCoreRunStarted")]
        private static class RsmStarted { private static void Postfix(RunStateManager __instance) => Tracker.Rsm = __instance; }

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
            private static void Postfix(WeaponHandler __instance, bool __0, Enemy __1) { long t = Perf.T(); Tracker.WeaponRoll(__instance, __0, __1); Perf.Add(Sec.Roll, t); }
        }

        [HarmonyPatch(typeof(WeaponHandler), "Init")]
        private static class WeaponInit { private static void Postfix(WeaponHandler __instance) => Tracker.Weapon(__instance); }

        [HarmonyPatch(typeof(WeaponHandler), "OnDestroy")]
        private static class WeaponDestroy { private static void Prefix(WeaponHandler __instance) => Tracker.WeaponGone(__instance); }

        // The game adding status stacks to a weapon's own total, whatever applied them. See Tracker.StatusApplied.
        [HarmonyPatch(typeof(WeaponHandler), "TrackStatusEffects")]
        private static class WeaponStatus
        {
            private static void Postfix(WeaponHandler __instance, int __0) { long t = Perf.T(); Tracker.WeaponTracked(__instance, __0); Perf.Add(Sec.Status, t); }
        }

        // Also one of the three places a freeze can start: the frozen state is read before and after, for that type only.
        [HarmonyPatch(typeof(StatusEffectHandler), "Apply", new[] { typeof(EStatusEffect), typeof(int) })]
        private static class StatusApply
        {
            private static void Prefix(StatusEffectHandler __instance, EStatusEffect __0, out bool __state)
            {
                __state = true;
                if (__0 != EStatusEffect.FROZEN) return;
                try { __state = __instance.IsFrozen; } catch (Exception) { }
            }

            private static void Postfix(StatusEffectHandler __instance, EStatusEffect __0, int __1, bool __state)
            {
                long t = Perf.T();
                Tracker.StatusApplied(Names.Stat(__0), __1);
                if (!__state) { try { if (__instance.IsFrozen) FreezeSeen(__instance, "Apply(FROZEN)"); } catch (Exception) { } }
                Perf.Add(Sec.Status, t);
            }
        }

        // Electrocute and corrode jump from an enemy to its neighbors. Those applications happen inside the apply
        // call of whatever hit the first enemy, so they are marked and not credited to that weapon.
        [HarmonyPatch]
        private static class StatusSpread
        {
            private static IEnumerable<MethodBase> TargetMethods() => Methods(typeof(StatusEffectHandler), "AttemptElectroSpread", "AttemptCorrodeSpread");
            private static void Prefix() => Tracker.SpreadEnter();
            private static void Finalizer() => Tracker.SpreadLeave();
        }

        // An enemy starts to freeze. DoFreeze alone never fired in a full run (the game probably compiled it into its
        // caller), so three entry points watch for the same event and a short per-enemy window stops double counting.
        private static readonly Dictionary<IntPtr, float> frozenAt = new();

        private static void FreezeSeen(StatusEffectHandler h, string path)
        {
            try
            {
                float now = UnityEngine.Time.unscaledTime;
                if (frozenAt.Count > 4000) frozenAt.Clear();
                if (frozenAt.TryGetValue(h.Pointer, out float last) && now - last < 1.5f) return;
                frozenAt[h.Pointer] = now;
                if (Tracker.FirstTime("freeze", path)) Plugin.L.LogInfo("Freeze seen through " + path);
                Tracker.FreezeStarted();
            }
            catch (Exception) { }
        }

        [HarmonyPatch]
        private static class Freeze
        {
            private static IEnumerable<MethodBase> TargetMethods() => Methods(typeof(StatusEffectHandler), "DoFreeze");
            private static void Prefix(StatusEffectHandler __instance)
            {
                bool already = false;
                try { already = __instance.IsFrozen; } catch (Exception) { }
                if (!already) FreezeSeen(__instance, "DoFreeze");
            }
        }

        [HarmonyPatch]
        private static class FreezeAttempt
        {
            private static IEnumerable<MethodBase> TargetMethods() => Methods(typeof(StatusEffectHandler), "AttemptFreeze");
            private static void Prefix(StatusEffectHandler __instance, out bool __state)
            {
                __state = false;
                try { __state = __instance.IsFrozen; } catch (Exception) { }
            }
            private static void Postfix(StatusEffectHandler __instance, bool __state)
            {
                try { if (!__state && __instance.IsFrozen) FreezeSeen(__instance, "AttemptFreeze"); } catch (Exception) { }
            }
        }

        // Statuses applied while a weapon's apply method runs are credited to that weapon, per type. The extra
        // statuses a build adds to hits come through the second method and are told apart in the log.
        [HarmonyPatch]
        private static class StatusContext
        {
            private static IEnumerable<MethodBase> TargetMethods() => Methods(typeof(WeaponHandler), "ApplyStatusEffects");
            private static void Prefix(WeaponHandler __instance, out StatusFrame __state) { H(Tracker.Hk.StatusCtx); __state = Tracker.PushStatus(__instance, false); }
            private static void Finalizer(StatusFrame __state) => Tracker.PopStatus(__state);
        }

        [HarmonyPatch]
        private static class StatusExtraContext
        {
            private static IEnumerable<MethodBase> TargetMethods() => Methods(typeof(WeaponHandler), "ApplyOtherStatusEffects");
            private static void Prefix(WeaponHandler __instance, out StatusFrame __state) { H(Tracker.Hk.StatusCtx); __state = Tracker.PushStatus(__instance, true); }
            private static void Finalizer(StatusFrame __state) => Tracker.PopStatus(__state);
        }

        [HarmonyPatch(typeof(WeaponHandler), "AddWeaponLevel")]
        private static class WeaponLevel
        {
            private static void Postfix(WeaponHandler __instance)
            {
                try { Tracker.Event("level", __instance.Data.Title + " level " + __instance.WeaponLevel); } catch (Exception) { }
            }
        }

        [HarmonyPatch(typeof(WeaponHandler), "AddOverclock")]
        private static class Overclock
        {
            private static void Postfix(WeaponHandler __instance, AOverclockData __0)
            {
                try { Tracker.Event("overclock", __instance.Data.Title + " overclock: " + __0.name.Replace('_', ' ')); } catch (Exception) { }
            }
        }

        // Weapons created while Bosco is being equipped belong to Bosco.
        [HarmonyPatch(typeof(Player), "EquipBoscoWeapon")]
        private static class BoscoEquip
        {
            private static void Prefix() { H(Tracker.Hk.BoscoEquip); Tracker.Boscoing = true; }
            private static void Postfix() => Tracker.Boscoing = false;
        }

        [HarmonyPatch(typeof(Player), "EquipBoscoStarterWeapon")]
        private static class BoscoStarter
        {
            private static void Prefix() => Tracker.Boscoing = true;
            private static void Postfix() => Tracker.Boscoing = false;
        }

        // ---- default melee: punch, pickaxe swing, driver ram --------------------------------

        [HarmonyPatch(typeof(Player), "TryBonk")]
        private static class Bonk
        {
            private static void Prefix() { long t = Perf.T(); H(Tracker.Hk.Bonk); Tracker.EnterMelee(); Perf.Add(Sec.Melee, t); }
            private static void Finalizer() => Tracker.Leave();
        }

        [HarmonyPatch(typeof(Player), "TryMine")]
        private static class Mine
        {
            private static void Prefix() { long t = Perf.T(); H(Tracker.Hk.Mine); Tracker.EnterMelee(); Perf.Add(Sec.Melee, t); }
            private static void Finalizer() => Tracker.Leave();
        }

        // Only counted for the driver class, so collisions for other classes never add to melee.
        [HarmonyPatch(typeof(Player), "OnCollisionEnter")]
        private static class Collision
        {
            private static void Prefix(Player __instance)
            {
                bool driver = Tracker.IsDriver(__instance);
                if (Tracker.FirstTime("driver")) Plugin.L.LogInfo("Driver class check: " + driver);
                if (driver) { H(Tracker.Hk.Collision); Tracker.EnterMelee(); } else Tracker.Enter(Tracker.Ctx);
            }

            private static void Finalizer() => Tracker.Leave();
        }

        // ---- artifacts that deal damage -----------------------------------------------------

        // Shield belts: area damage and status when the player is hit.
        [HarmonyPatch(typeof(DamageShieldArtifact), "OnPlayerDamageTaken")]
        private static class ShieldBelt
        {
            private static void Prefix(DamageShieldArtifact __instance)
            {
                H(Tracker.Hk.ShieldBelt);
                try
                {
                    var d = __instance.data;
                    string name = NameOf(d, "Shield belt");
                    if (Tracker.FirstTime("belt", name))
                        Plugin.L.LogInfo("Shield belt data " + name + ": baseDamage=" + d.BaseDamage + " radius=" + d.Radius + " cooldown=" + d.Cooldown + " statusStacks=" + d.StatusEffectStacks + " type=" + d.DamageType);
                    Tracker.EnterArtifact(name, Names.Dmg(d.DamageType));
                }
                catch (Exception) { Tracker.Enter(Tracker.Ctx); }
            }

            private static void Finalizer() => Tracker.Leave();
        }

        // Ground zone on dodge.
        [HarmonyPatch]
        private static class DodgeZone
        {
            private static IEnumerable<MethodBase> TargetMethods() => Methods(typeof(DmgZoneOnDodgeArtifact), "OnPlayerDodge", "Setup", "SetupGroundZone");

            private static void Prefix(DmgZoneOnDodgeArtifact __instance)
            {
                H(Tracker.Hk.DodgeZone);
                try
                {
                    var d = __instance.data;
                    string name = NameOf(d, "Dodge zone");
                    if (Tracker.FirstTime("dodge", name))
                        Plugin.L.LogInfo("Dodge zone data " + name + ": baseDamage=" + d.BaseDamage + " statusStacks=" + d.StatusEffectStacks + " type=" + d.DamageType);
                    Tracker.EnterArtifact(name, Names.Dmg(d.DamageType));
                }
                catch (Exception) { Tracker.Enter(Tracker.Ctx); }
            }

            private static void Finalizer() => Tracker.Leave();
        }

        // Ground zones left behind when the player takes damage.
        [HarmonyPatch]
        private static class DamageTakenZone
        {
            private static IEnumerable<MethodBase> TargetMethods() =>
                Methods(typeof(GroundZonesOnDmgTakenArtifact), "OnPlayerDamageTaken", "PlaceGroundZone", "Setup", "SetupGroundZone");

            private static void Prefix(GroundZonesOnDmgTakenArtifact __instance)
            {
                H(Tracker.Hk.DamageZone);
                try
                {
                    var d = __instance.data;
                    string name = NameOf(d, "Damage taken zone");
                    if (Tracker.FirstTime("dmgzone", name))
                        Plugin.L.LogInfo("Damage taken zone data " + name + ": baseDamage=" + d.BaseDamage + " statusStacks=" + d.StatusEffectStacks + " cooldown=" + d.Cooldown + " type=" + d.DamageType);
                    Tracker.EnterArtifact(name, Names.Dmg(d.DamageType));
                }
                catch (Exception) { Tracker.Enter(Tracker.Ctx); }
            }

            private static void Finalizer() => Tracker.Leave();
        }

        // Applies a status when the player deals damage. Counts applications only, since the damage
        // it causes arrives later as damage over time.
        [HarmonyPatch(typeof(StatusEffectOnDmgDoneArtifact), "OnPlayerDamageDone")]
        private static class StatusOnDamage
        {
            private static void Prefix(StatusEffectOnDmgDoneArtifact __instance)
            {
                H(Tracker.Hk.StatusOnDamage);
                try
                {
                    string name = NameOf(__instance.data, "Status on damage");
                    if (Tracker.FirstTime("statusondmg")) Plugin.L.LogInfo("Status on damage artifact title: " + name);
                    Tracker.EnterArtifact(name, -1);
                }
                catch (Exception) { Tracker.Enter(Tracker.Ctx); }
            }

            private static void Finalizer() => Tracker.Leave();
        }

        // Class artifact: shrapnel when an enemy dies.
        [HarmonyPatch]
        private static class Shrapnel
        {
            private static IEnumerable<MethodBase> TargetMethods() => Methods(typeof(ClassArtifact_SharpShooter), "OnEnemyDeath", "ExplodeShrapnel");

            private static void Prefix(ClassArtifact_SharpShooter __instance)
            {
                H(Tracker.Hk.Shrapnel);
                try
                {
                    string name = NameOf(__instance.data, "Shrapnel");
                    if (Tracker.FirstTime("shrapnel")) Plugin.L.LogInfo("Shrapnel class artifact title: " + name);
                    Tracker.EnterArtifact(name, 0);
                }
                catch (Exception) { Tracker.EnterArtifact("Shrapnel", 0); }
            }

            private static void Finalizer() => Tracker.Leave();
        }

        // Class artifact: the extra volley of bullets after a number of shots.
        [HarmonyPatch]
        private static class Volley
        {
            private static IEnumerable<MethodBase> TargetMethods() => Methods(typeof(ClassArtifact_WeaponSpecialist), "TriggerEffect");

            private static void Prefix(ClassArtifact_WeaponSpecialist __instance)
            {
                H(Tracker.Hk.Volley);
                try
                {
                    string name = NameOf(__instance.data, "Volley");
                    if (Tracker.FirstTime("volley"))
                        Plugin.L.LogInfo("Volley class artifact title: " + name + " damage=" + __instance.damage + " shotCount=" + __instance.shotCount + " critChance=" + __instance.critChance + " critDamage=" + __instance.critDamage);
                    Tracker.EnterArtifact(name, 0);
                }
                catch (Exception) { Tracker.EnterArtifact("Volley", 0); }
            }

            private static void Finalizer() => Tracker.Leave();
        }

        // Ground zones and projectiles created inside an artifact are remembered, and their later
        // damage ticks are credited to that artifact.
        [HarmonyPatch]
        private static class ZoneCreated
        {
            private static IEnumerable<MethodBase> TargetMethods() => Methods(typeof(GroundZone), "Init");
            private static void Postfix(GroundZone __instance) { H(Tracker.Hk.ZoneInit); Tracker.OwnZone(__instance); }
        }

        [HarmonyPatch]
        private static class ZoneTick
        {
            private static IEnumerable<MethodBase> TargetMethods() => Methods(typeof(GroundZone), "Update");
            private static void Prefix(GroundZone __instance, out bool __state) => __state = Tracker.EnterZone(__instance);
            private static void Finalizer(bool __state) { if (__state) Tracker.Leave(); }
        }

        [HarmonyPatch]
        private static class ProjectileFired
        {
            private static IEnumerable<MethodBase> TargetMethods() => Methods(typeof(Projectile), "Shoot");
            private static void Postfix(Projectile __instance) { H(Tracker.Hk.ProjFired); Tracker.OwnProjectile(__instance); }
        }

        [HarmonyPatch]
        private static class ProjectileHitting
        {
            private static IEnumerable<MethodBase> TargetMethods() => Methods(typeof(Projectile), "ProjectileHit");
            private static void Prefix(Projectile __instance) { H(Tracker.Hk.ProjHit); Tracker.EnterProjectile(__instance); }
            private static void Finalizer() => Tracker.Leave();
        }
    }
}
