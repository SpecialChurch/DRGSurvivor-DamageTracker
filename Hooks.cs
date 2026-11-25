// Author: Turtle-12
// Harmony patches. Each nested class is patched on its own so one game update breaking a hook
// does not take the others down. Read only: nothing here changes game state.

using System;
using System.Collections.Generic;
using System.Reflection;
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

        // Enters a named artifact source. Always pairs with Tracker.Leave in a Finalizer.
        private static void Enter(ASkillData data, int type, string fallback)
        {
            string name = fallback;
            try
            {
                if (data != null && !string.IsNullOrEmpty(data.Title)) name = data.Title;
                if (data != null) Icons.Remember(name, data.Icon);
            }
            catch (Exception) { }
            Tracker.EnterArtifact(name, type);
        }

        private static void H(Tracker.Hk h) => Tracker.Hit(h);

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
        private static class BossSpawned { private static void Postfix() => Tracker.Event("boss", "Boss spawned"); }

        [HarmonyPatch(typeof(CoreGameEvents), "TriggerStageBossSpawned")]
        private static class BossSpawnedBy
        {
            private static void Postfix(Il2CppInterop.Runtime.InteropTypes.Il2CppObjectBase __0) { try { Tracker.BossSpawnedBy(__0); } catch (Exception) { } }
        }

        [HarmonyPatch(typeof(CoreGameEvents), "TriggerEnemyDeath")]
        private static class EnemyDeath { private static void Postfix(EnemyDeathArgs __0) => Tracker.EnemyDied(__0); }

        [HarmonyPatch(typeof(CoreGameEvents), "TriggerDropPodLanded")]
        private static class PodLanded { private static void Postfix() => Tracker.Event("pod", "Drop pod landed"); }

        [HarmonyPatch(typeof(CoreGameEvents), "TriggerPlayerEnteredDropPod")]
        private static class PodEntered { private static void Postfix() => Tracker.Event("pod", "Entered the drop pod"); }

        [HarmonyPatch(typeof(CoreStatTracker), "OnThreatLevel")]
        private static class ThreatLevel { private static void Prefix(int __0) => Tracker.Threat(__0); }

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
            private static void Postfix(WeaponHandler __instance, bool __0) { long t = Perf.T(); Tracker.WeaponRoll(__instance, __0); Perf.Add(Sec.Roll, t); }
        }

        [HarmonyPatch(typeof(WeaponHandler), "Init")]
        private static class WeaponInit { private static void Postfix(WeaponHandler __instance) => Tracker.Weapon(__instance); }

        [HarmonyPatch(typeof(WeaponHandler), "OnDestroy")]
        private static class WeaponDestroy { private static void Prefix(WeaponHandler __instance) => Tracker.WeaponGone(__instance); }

        [HarmonyPatch(typeof(WeaponHandler), "TrackStatusEffects")]
        private static class WeaponStatus { private static void Postfix(WeaponHandler __instance) => Tracker.WeaponStatus(__instance); }

        [HarmonyPatch(typeof(StatusEffectHandler), "Apply", new[] { typeof(EStatusEffect), typeof(int) })]
        private static class StatusApply
        {
            private static void Postfix(EStatusEffect __0, int __1) { long t = Perf.T(); Tracker.StatusApplied(Names.Stat(__0), __1); Perf.Add(Sec.Status, t); }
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
                Tracker.LogOnce("freeze:" + path, "Freeze seen through " + path);
                Tracker.FreezeStarted(false);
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

        [HarmonyPatch(typeof(StatusEffectHandler), "Apply", new[] { typeof(EStatusEffect), typeof(int) })]
        private static class FreezeApply
        {
            private static void Prefix(StatusEffectHandler __instance, EStatusEffect __0, out bool __state)
            {
                __state = true;
                if (__0 != EStatusEffect.FROZEN) return;
                try { __state = __instance.IsFrozen; } catch (Exception) { }
            }
            private static void Postfix(StatusEffectHandler __instance, EStatusEffect __0, bool __state)
            {
                if (__0 != EStatusEffect.FROZEN || __state) return;
                try { if (__instance.IsFrozen) FreezeSeen(__instance, "Apply(FROZEN)"); } catch (Exception) { }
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

        [HarmonyPatch(typeof(WeaponHandler), "TrackUpgrade")]
        private static class Upgrade
        {
            private static void Postfix(WeaponHandler __instance)
            {
                try { Tracker.Event("upgrade", "Upgrade: " + __instance.Data.Title); } catch (Exception) { }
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
                Tracker.LogOnce("driver", "Driver class check: " + driver);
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
                    Tracker.LogOnce("belt:" + d.Title, "Shield belt data " + d.Title + ": baseDamage=" + d.BaseDamage + " radius=" + d.Radius + " cooldown=" + d.Cooldown + " statusStacks=" + d.StatusEffectStacks + " type=" + d.DamageType);
                    Enter(d, Names.Dmg(d.DamageType), "Shield belt");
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
                    Tracker.LogOnce("dodge:" + d.Title, "Dodge zone data " + d.Title + ": baseDamage=" + d.BaseDamage + " statusStacks=" + d.StatusEffectStacks + " type=" + d.DamageType);
                    Enter(d, Names.Dmg(d.DamageType), "Dodge zone");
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
                    Tracker.LogOnce("dmgzone:" + d.Title, "Damage taken zone data " + d.Title + ": baseDamage=" + d.BaseDamage + " statusStacks=" + d.StatusEffectStacks + " cooldown=" + d.Cooldown + " type=" + d.DamageType);
                    Enter(d, Names.Dmg(d.DamageType), "Damage taken zone");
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
                    Tracker.LogOnce("statusondmg", "Status on damage artifact title: " + __instance.data.Title);
                    Enter(__instance.data, -1, "Status on damage");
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
                    Tracker.LogOnce("shrapnel", "Shrapnel class artifact title: " + __instance.data.Title);
                    Enter(__instance.data, 0, "Shrapnel");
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
                    Tracker.LogOnce("volley", "Volley class artifact title: " + __instance.data.Title + " damage=" + __instance.damage + " shotCount=" + __instance.shotCount + " critChance=" + __instance.critChance + " critDamage=" + __instance.critDamage);
                    Enter(__instance.data, 0, "Volley");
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
