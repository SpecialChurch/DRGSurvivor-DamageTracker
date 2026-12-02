// Authors: Turtle-12 & SlyVitality
// Live run state. Everything the Harmony hooks feed lands here. No allocations on the hot paths.
//
// Attribution model:
//   Weapons      read from the game's own WeaponHandler tracked values (same numbers the game shows).
//   DoT          bucketed per damage type from the damage ledger (source STATUSEFFECT).
//   Hazards      bucketed per hazard source from the ledger.
//   Untracked    projectile + explosion + ground zone damage the weapon totals do not explain
//                (artifacts, class abilities and anything else not hooked yet).

using System;
using System.Collections.Generic;
using Assets.Scripts.SkillSystem;
using UnityEngine;
using EGameState = GameController.EGameState;

namespace DamageTracker
{
    // What the status context was before a weapon's apply method started, so nested calls restore it correctly.
    internal struct StatusFrame { public WeaponHandler Ctx; public bool Other; }

    internal static class Tracker
    {
        public static Run Run, Last;
        public static EGameState State = EGameState.SPLASH;
        public static GameController Gc;           // from the state hook, read every frame by PollState
        public static RunStateManager Rsm;
        public static MinionGrower Grower;          // the game's threat counter
        public static RunSettingsManager RunSettings;
        public static int CurThreat;                // threat right now, read from the game every frame
        private static bool growerBroken;
        public static float Clock;
        public static bool RollSuper, Boscoing;
        public static SourceRec Ctx; // the non weapon source whose code is running right now, if any
        public static WeaponHandler StatusCtx;
        public static bool StatusOther;       // true inside ApplyOtherStatusEffects, the extra statuses a build adds to hits
        public static int SpreadDepth;        // above zero while a status is jumping to nearby enemies
        private static readonly double[] Loose = new double[7], LooseRaw = new double[7];   // applications with no known source
        private static double LooseFrozen;

        // Counts how often each hook ran, so the log shows which ones never fire in a given run.
        public enum Hk { Bonk, Mine, Collision, Artifact, ZoneInit, ZoneTick, ProjFired, ProjHit, StatusCtx, BoscoEquip, ArtifactEquipped, Spread, Freeze }
        public static readonly int[] Hits = new int[Enum.GetValues(typeof(Hk)).Length];
        public static void Hit(Hk h) { Hits[(int)h]++; Perf.FrameHooks++; }
        private static readonly HashSet<(string, string, string)> Logged = new();
        private static int zoneCredit, projCredit;

        // True the first time a key is seen this session, with the debug log on. Hot paths call this before building
        // their message, so nothing is concatenated on the calls after the first.
        public static bool FirstTime(string a, string b = null, string c = null) => Settings.DebugLog.Value && Logged.Add((a, b, c));

        public static void LogOnce(string key, string text)
        {
            if (FirstTime(key)) Plugin.L.LogInfo(text);
        }

        private static readonly double[,] Cat = new double[10, 6];
        private static readonly double[] CatSum = new double[10];
        private static readonly SourceRec[] Dot = new SourceRec[6];
        private static SourceRec untracked;
        private static readonly SourceRec[] CtxStack = new SourceRec[8];
        private static readonly Dictionary<string, SourceRec> CtxByName = new();
        private static readonly Dictionary<IntPtr, SourceRec> ZoneOwner = new(), ProjOwner = new();
        private static int ctxDepth, meleeCalls;
        private static double ctxSum;
        private static int slowLogged;
        private static readonly Dictionary<string, SourceRec> Weapons = new();
        private static readonly Dictionary<IntPtr, SourceRec> ByPtr = new();
        private static readonly HashSet<IntPtr> Ignored = new();   // enemy weapons and handlers with no name
        private static readonly bool[] StatusSeen = new bool[14];
        private static SourceRec meleeSrc;
        private static int depth = -1, rollsLogged;
        private static float nextSample, nextCalib;

        public static void OnState(EGameState s)
        {
            if (s != State && Settings.DebugLog.Value) Plugin.L.LogInfo("Game state " + State + " to " + s + (Run != null ? " at " + Fmt.Time(Clock) : ""));
            State = s;
            switch (s)
            {
                case EGameState.CORE_INTRO:
                case EGameState.CORE:
                case EGameState.MUTATOR_RUN_START:
                    if (Run == null) Start();
                    break;
                case EGameState.MENU:
                case EGameState.ENDSCREEN:
                    if (Run != null) Finish();
                    break;
            }
        }

        public static void EnsureRun() { if (Run == null) Start(); }

        // The game's state, read every frame. The game does not change it through UpdateGameState every time: the shop
        // between Depths (SHOP) is set some other way, so up to 0.5.14 the mod never saw it, and the meter's ShowInShop
        // setting did nothing. Reading the state itself catches every change, however the game makes it.
        public static void PollState()
        {
            var gc = Gc;
            if (gc == null) return;
            EGameState s;
            try { s = gc.State; }
            catch (Exception) { Gc = null; return; }
            if (s != State) OnState(s);
        }

        // Gold and Nitra in the player's wallet right now, -1 when it cannot be read.
        private static bool walletBroken;

        private static void ReadWallet(out int gold, out int nitra)
        {
            gold = nitra = -1;
            if (walletBroken || Gc == null) return;
            try
            {
                var w = Gc.wallet;
                if (w == null) return;
                gold = w.Gold;
                nitra = w.Nitra;
            }
            catch (Exception e)
            {
                walletBroken = true;
                Plugin.L.LogInfo("Could not read Gold and Nitra from the wallet, the Run Review will not have them: " + e.GetType().Name);
            }
        }

        private static void Start()
        {
            // Start is kept in UTC, so a shared run file does not carry the player's time zone. Id stays local, for the file name.
            Run = new Run { Id = DateTime.Now.ToString("yyyyMMdd-HHmmss"), Start = DateTime.UtcNow, Stats = new RunStats() };
            Array.Clear(Cat, 0, Cat.Length);
            Array.Clear(CatSum, 0, CatSum.Length);
            Array.Clear(Dot, 0, Dot.Length);
            Array.Clear(HazLedger, 0, 6);
            Array.Clear(EnvOnly, 0, 6);
            EnvByName.Clear();
            EnvPending.Clear();
            AttackerName.Clear();
            hitDepth = 0;
            hitsPlayer = hitsNoAttackerPlayer = hitsEnv = envKills = strayKills = selfExploded = typedHits = hitsSource = hitsWeaponQuiet = 0;
            strayHp = dmgSource = dmgWeaponQuiet = 0;
            blast = default;
            lastOffAt = -99f;
            nearOffLogged = 0;
            rollSrc = null;
            EnvCtx = null;
            BlockCtx = null;
            Array.Clear(Loose, 0, Loose.Length);
            Array.Clear(LooseRaw, 0, LooseRaw.Length);
            Array.Clear(LooseSeen, 0, LooseSeen.Length);
            LooseFrozen = 0;
            Pending.Clear();
            Touched.Clear();
            pendFrame = -1;
            pairedByType = pairedExact = 0;
            CurThreat = 0;
            SpreadDepth = 0;
            bossLive.Clear();
            bossFight = null;
            bossHit = false;
            untracked = null;
            CtxByName.Clear();
            ZoneOwner.Clear();
            ProjOwner.Clear();
            Ctx = null;
            ctxDepth = 0;
            meleeCalls = 0;
            ctxSum = 0;
            Weapons.Clear();
            ByPtr.Clear();
            Carried.Clear();
            Ignored.Clear();
            meleeSrc = null;
            Hooks.NewRun();
            Perf.Note("run start");
            Clock = 0f;
            hpFrac = 1f;
            OffAt.Clear();
            BlastAt.Clear();
            playerHits = 0;
            dodgedInHit = haveArmor = false;
            armorKept = 1f;
            nextSample = 0f;
            nextCalib = 30f;
            depth = -1;
            rollsLogged = 0;
        }

        private static void Finish()
        {
            var r = Run;
            Settle();
            SettleEnv();
            Expire(true);
            Refresh(r);
            Run = null;
            MergeSplits(r);
            r.Duration = Clock;
            if (Settings.DebugLog.Value)
            {
                StatusReport(r);
                EnvReport(r);
                TypeReport(r);
                LogHooks("Run end hook counts");
                Plugin.L.LogInfo(Hooks.SharedReport());
                Plugin.L.LogInfo(Perf.Report());
                var errs = Guard.Report();
                if (errs.Length > 0) Plugin.L.LogInfo(errs);
            }
            if (r.Total <= 0 || Clock < 5f) return;
            Snapshot(r);
            Last = r;
            if (Settings.SaveRuns.Value) History.Save(r);
            Plugin.L.LogInfo("Run finished: " + Fmt.Num(r.Total) + " damage in " + Fmt.Time(Clock));
        }

        public static void Tick(float dt)
        {
            var r = Run;
            if (r == null || State != EGameState.CORE || dt <= 0f) return;
            NextFrame();
            PollThreat();
            Clock += dt;
            if (OffAt.Count > 0 || BlastAt.Count > 0) Expire();
            if (Clock >= nextSample)
            {
                nextSample = Clock + Settings.SampleSeconds.Value;
                Snapshot(r);
            }
            if (Settings.DebugLog.Value && Clock >= nextCalib)
            {
                nextCalib = Clock + 30f;
                Calibrate(r);
            }
        }

        // ---- damage ledger ------------------------------------------------------------------

        public static void Damage(PlayerDamageDoneArgs a)
        {
            var r = Run;
            if (r == null) return;
            double d = a.Damage;
            int s = Names.Src(a.DamageSource), t = Names.Dmg(a.DamageType);
            r.Total += d;
            Cat[s, t] += d;
            CatSum[s] += d;
            if (d > r.Stats.BigHit) { r.Stats.BigHit = d; r.Stats.BigHitBy = HitName(s, t, a.DamageSource); r.Stats.BigHitAt = Clock; }
            if (hitDepth > 0 && hitDepth <= HitStack.Length) HitStack[hitDepth - 1].Player = true;
            else if (EnvPending.Count > 0) CancelEnv(a);
            if (s == 1) Bump(ref Dot[t], Names.Damage[t] + " DoT", Kind.Dot, t, Names.DamageColor[t], d);
            else if (s >= 4)
            {
                // Not one of the four weapon sources (projectile, status, explosion, ground zone): the map, named from
                // the game's own damage source.
                EnvAdd(HazardName(a.DamageSource) ?? "Environment", d, t);
                HazLedger[t] += d;
            }
            else if (Ctx != null)
            {
                Use(Ctx);
                Ctx.Total += d;
                Ctx.Dmg[t] += d;   // the ledger knows the real type, so artifacts split exactly
                ctxSum += d;
            }
            else if (EnvCtx != null)
            {
                // reported as the player's, but dealt by a map feature's code (a plant the player set off, say)
                EnvAdd(EnvCtx, d, t);
                ctxSum += d;
            }
        }

        // ---- environment: damage to enemies the player did not deal with a weapon --------------------------
        // Every hit on an enemy goes through Enemy.TakeDamage, which says who dealt it: the player, Bosco, another enemy, or
        // nobody (the map). The player's own hits are already in the ledger above (OnPlayerDamageDone), so a hit counts here
        // only when the game did not report it as the player's. It is measured as the health it took off the enemy, and named
        // by, in order: the map feature or exploder whose code is running (see Hooks), the kind of enemy that dealt it, the
        // game's own damage source (red vine, hot rock, wind), or plain "Environment", which is logged with what was going on
        // so the next unnamed cause can be found. An enemy killed outright while a feature's code runs (the supply pod landing
        // on it) counts its remaining health.
        //
        // The names are parts. Each part belongs to one row (EnvGroup): Exploders, Biome Hazards, Supply Pod, and the rare
        // Enemies, Mutators and Environment. A row keeps its parts' totals (Parts) for the tooltips and the run file.

        // Where a measured hit goes: an environment part, the source whose code was running (Credit), or only the run
        // total (a weapon's hit the game counted for the weapon but did not report as the player's).
        private enum Goes { Env, Source, TotalOnly }

        private struct HitFrame
        {
            public IntPtr Enemy; public long HpBefore; public string Name; public int Type; public bool Player, Env;
            public Goes To; public SourceRec Credit;
            public Enemy Who; public EDamageSource Src; public EDamageType DmgType;   // for the log only
        }
        private struct EnvHit { public IntPtr Enemy; public long Damage; public string Name; public int Type; public bool Kill; public Goes To; public SourceRec Credit; }
        private static readonly HitFrame[] HitStack = new HitFrame[16];
        private static int hitDepth;
        private static readonly List<EnvHit> EnvPending = new();
        private static readonly Dictionary<IntPtr, string> AttackerName = new();   // "" for the player side
        private static readonly Dictionary<string, SourceRec> EnvByName = new();
        private static readonly double[] HazLedger = new double[6], EnvOnly = new double[6];
        private static readonly HashSet<string> EnvTraced = new();
        private static long hitsPlayer, hitsNoAttackerPlayer, hitsEnv, envKills, strayKills, selfExploded, hitsSource, hitsWeaponQuiet;
        private static double strayHp, dmgSource, dmgWeaponQuiet;

        // The game's explosion code (ExplosionHandler) running, and the weapon it was handed, if any. Used only to name a
        // hit nobody else claims.
        public struct Blast { public int Depth; public SourceRec Weapon; }
        private static Blast blast;

        public static Blast EnterExplosion(WeaponHandler h)
        {
            var prev = blast;
            SourceRec w = null;
            try { if (h != null) w = Weapon(h); } catch (Exception) { }
            blast = new Blast { Depth = prev.Depth + 1, Weapon = w ?? prev.Weapon };
            return prev;
        }

        public static void LeaveExplosion(Blast prev) => blast = prev;
        public static Blast CurrentBlast() => blast;
        public static string EnvCtx;   // the map feature or exploder whose code is running, if any

        public static string EnterEnv(string name) { var prev = EnvCtx; EnvCtx = name; return prev; }
        public static void LeaveEnv(string prev) => EnvCtx = prev;

        // A map block's code running (see Hooks.Blocks). It names hits, statuses and freezes that are not the player's;
        // unlike EnvCtx it never takes damage the game reports as the player's, so a mining perk stays with the player.
        public static string BlockCtx;
        public static string EnterBlock(string name) { var prev = BlockCtx; BlockCtx = name; return prev; }
        public static void LeaveBlock(string prev) => BlockCtx = prev;

        // The row a part is shown on. Pods the player calls in (the supply pod, Brood Harvest's exchange pod, any later one)
        // share the Supply Pod row; the drop pod has its own. B0b-33's parts (B0b-33, B0b-33 TNT Zone) are one row.
        public static string EnvGroup(string part)
        {
            switch (part)
            {
                case "Supply Pod":
                case "Drop Pod":
                case "Exploders":
                case "Enemies":
                case "Environment":
                    return part;
                case "Mutator":
                    return "Mutators";
                case "Explosion":
                    return "Environment";
            }
            if (part.EndsWith(" Pod")) return "Supply Pod";
            if (part.StartsWith("B0b-33")) return "B0b-33";
            return "Biome Hazards";
        }

        // The row for a part, made the first time it is needed.
        public static SourceRec EnvSource(string part)
        {
            string name = EnvGroup(part);
            if (!EnvByName.TryGetValue(name, out var s))
            {
                s = Add(name, Kind.Hazard, new Color(0.7f, 0.7f, 0.7f));
                s.Parts = new Dictionary<string, double>();
                EnvByName[name] = s;
                if (Settings.DebugLog.Value) Plugin.L.LogInfo("Environment source: " + name + " (first part seen: " + part + ")");
            }
            return s;
        }

        private static SourceRec EnvAdd(string part, double d, int type)
        {
            var s = EnvSource(part);
            s.Total += d;
            if (type >= 0) s.Dmg[type] += d;
            s.Parts.TryGetValue(part, out var v);
            s.Parts[part] = v + d;
            return s;
        }

        // Enemy.TakeDamage, before the hit. The weapon that worked out this hit's damage just before (WeaponRoll) gets the
        // hit's damage type, so a weapon whose hits come in several types (the carrier drone's sub drones) is split by them.
        public static void HitStart(Enemy e, long dmg, EDamageType type, EDamageSource src, Entity by)
        {
            var ws = rollSrc;
            var wt = rollTarget;
            rollSrc = null;
            int i = hitDepth++;
            if (i >= HitStack.Length) return;
            HitStack[i] = default;
            if (Run == null || e == null) return;
            if (!bossHit && bossFight != null && bossLive.Contains(e.Pointer)) BossHit();
            string who = Attacker(by);
            if (who != null && who.Length == 0)
            {
                HitStack[i] = new HitFrame { Player = true, Who = e, Src = src, DmgType = type, Credit = ws != null && e.Pointer == wt ? ws : blast.Weapon };
                hitsPlayer++;
                if (ws != null && dmg > 0 && e.Pointer == wt)
                {
                    ws.HitType[Names.Dmg(type)] += dmg;
                    ws.HitTypeSum += dmg;
                    typedHits++;
                }
                return;
            }
            long hp;
            try { hp = e.CurrentHP; } catch (Exception) { return; }
            // Named by the map feature or block whose code runs, the enemy that dealt it, or the game's damage source.
            // Nobody named: a weapon that just worked out this hit's damage, or handed it to an explosion, dealt it (the
            // game counts it in the weapon's own total, so it only joins the run total); else the melee or artifact
            // whose code runs dealt it; else it is an explosion or plain Environment, and logged.
            string name = EnvCtx ?? BlockCtx ?? who ?? HazardName(src);
            var to = Goes.Env;
            SourceRec credit = null;
            if (name == null)
            {
                if ((ws != null && e.Pointer == wt) || blast.Weapon != null) { to = Goes.TotalOnly; credit = ws != null && e.Pointer == wt ? ws : blast.Weapon; }
                else if (Ctx != null) { to = Goes.Source; credit = Ctx; }
                else if (blast.Depth > 0) name = "Explosion";
            }
            HitStack[i] = new HitFrame { Enemy = e.Pointer, HpBefore = hp, Type = Names.Dmg(type), Env = true, Name = name ?? credit?.Name ?? "Environment", To = to, Credit = credit, Who = e, Src = src, DmgType = type };
            if (name == null && credit == null) EnvTrace(src, type, by);
        }

        // Enemy.TakeDamage, after the hit.
        public static void HitEnd(Enemy e)
        {
            if (hitDepth == 0) return;
            int i = --hitDepth;
            if (i >= HitStack.Length) return;
            var h = HitStack[i];
            HitStack[i].Who = null;
            if (h.Env && h.Player) hitsNoAttackerPlayer++;
            if (!h.Env || h.Player || e == null) return;
            long after;
            try { after = e.CurrentHP; } catch (Exception) { return; }
            long d = h.HpBefore - Math.Max(0L, after);
            if (d <= 0) return;
            NextFrame();
            EnvPending.Add(new EnvHit { Enemy = h.Enemy, Damage = d, Name = h.Name, Type = h.Type, To = h.To, Credit = h.Credit });
        }

        // Enemy.Die. Most deaths come from a hit and the enemy has no health left by now. One with health left was killed
        // outright: inside a map feature's code that is its damage, anywhere else it is only counted for the report. An
        // exploder dying with health left, unless a pod or other feature is landing on it, is the exploder going off, not
        // damage to it. That usually happens outside the exploder hooks: its Explode() is too small to hook (a few
        // instructions the game shares), and in 0.5.11 every "killed outright with no known cause" in a run was an exploder.
        public static void Killed(Enemy e, long overkill)
        {
            if (Run == null || e == null) return;
            CountKill(e);
            if (bossLive.Count > 0) BossDied(e);
            if (overkill > 0) Run.Stats.Overkill += overkill;
            long hp;
            try { hp = e.CurrentHP; } catch (Exception) { return; }
            if (hp <= 0) return;
            if ((EnvCtx == null || EnvCtx == "Exploders") && IsExploder(e)) { selfExploded++; WentOff(); return; }
            if (EnvCtx == null)
            {
                strayKills++;
                strayHp += hp;
                if (Settings.DebugLog.Value && strayKills <= 8)
                    Plugin.L.LogInfo("Enemy killed outright with no known cause at " + Fmt.Time(Clock) + ": " + EnemyName(e) + " with " + Fmt.Num(hp) + " health left, " + Where());
                return;
            }
            NextFrame();
            EnvPending.Add(new EnvHit { Enemy = e.Pointer, Damage = hp, Name = EnvCtx, Type = -1, Kill = true });
        }

        // The source for a status or freeze that is not a weapon's: the map feature or block whose code runs, or the source
        // the hit in progress goes to when it is not the player's. A weapon's hit with no attacker returns nothing, since
        // the weapon's own status count covers it.
        private static SourceRec OtherSource()
        {
            if (EnvCtx != null) return EnvSource(EnvCtx);
            if (BlockCtx != null) return EnvSource(BlockCtx);
            if (hitDepth <= 0 || hitDepth > HitStack.Length) return null;
            var h = HitStack[hitDepth - 1];
            if (!h.Env || h.Player) return null;
            if (h.To == Goes.Env) return EnvSource(h.Name);
            if (h.To == Goes.Source) return h.Credit;
            return null;
        }

        private static bool IsExploder(Enemy e)
        {
            try { return e.BehaviourType.ToString() == "EXPLODER"; } catch (Exception) { return false; }
        }

        // The game reported a hit as the player's after the hit was over: it is not environment damage after all.
        private static void CancelEnv(PlayerDamageDoneArgs a)
        {
            IntPtr p;
            try { var en = a.Enemy; if (en == null) return; p = en.Pointer; } catch (Exception) { return; }
            for (int i = EnvPending.Count - 1; i >= 0; i--)
                if (EnvPending[i].Enemy == p && !EnvPending[i].Kill) { EnvPending.RemoveAt(i); return; }
        }

        private static void SettleEnv()
        {
            var r = Run;
            if (r == null) { EnvPending.Clear(); return; }
            for (int i = 0; i < EnvPending.Count; i++)
            {
                var h = EnvPending[i];
                if (h.To == Goes.TotalOnly)
                {
                    r.Total += h.Damage;
                    hitsWeaponQuiet++;
                    dmgWeaponQuiet += h.Damage;
                    continue;
                }
                if (h.To == Goes.Source && h.Credit != null)
                {
                    Use(h.Credit);
                    h.Credit.Total += h.Damage;
                    if (h.Type >= 0) h.Credit.Dmg[h.Type] += h.Damage;
                    r.Total += h.Damage;
                    hitsSource++;
                    dmgSource += h.Damage;
                    continue;
                }
                EnvAdd(h.Name, h.Damage, h.Type);
                if (h.Type >= 0) EnvOnly[h.Type] += h.Damage;
                r.Total += h.Damage;
                r.EnvTotal += h.Damage;
                hitsEnv++;
                if (h.Kill) envKills++;
            }
            EnvPending.Clear();
        }

        // "" for the player and Bosco, "Exploders" or "Enemies" for an enemy, null for nobody. Cached per attacker.
        private static string Attacker(Entity by)
        {
            if (by == null) return null;
            IntPtr p = by.Pointer;
            if (AttackerName.TryGetValue(p, out var name)) return name;
            name = null;
            Enemy en = null;
            try
            {
                if (by.TryCast<Player>() != null || by.TryCast<Assets.Scripts.Bosco>() != null) name = "";
                else
                {
                    en = by.TryCast<Enemy>();
                    if (en != null) name = IsExploder(en) ? "Exploders" : "Enemies";
                }
            }
            catch (Exception) { }
            if (AttackerName.Count > 4000) AttackerName.Clear();
            AttackerName[p] = name;
            if (!string.IsNullOrEmpty(name) && FirstTime("attacker", name))
                Plugin.L.LogInfo("Enemies damaging enemies: " + name + " (first one seen: " + EnemyName(en) + ")");
            return name;
        }

        // The game's own name for damage that comes from the map itself: any damage source that is not one of the four
        // weapon ones. Known ones have a fixed name (so both routes match the feature hooks' names); any other is named
        // from the game's value, so a source a later update adds still gets a row of its own.
        private static readonly Dictionary<EDamageSource, string> SourceNames = new();

        private static string HazardName(EDamageSource s)
        {
            int i = Names.Src(s);
            if (i < 4) return null;
            if (i < Names.Hazard.Length && Names.Hazard[i].Length > 0) return Names.Hazard[i];
            if (!SourceNames.TryGetValue(s, out var n))
            {
                // A two letter biome code in front ("HB_", "GS_") is dropped: "WIND" to "Wind", "XY_SAND_STORM" to "Sand Storm".
                string raw = s.ToString();
                if (raw.Length > 3 && raw[2] == '_') raw = raw.Substring(3);
                SourceNames[s] = n = Title(raw);
            }
            return n;
        }

        // "SANDBLASTED_CORRIDORS" to "Sandblasted Corridors".
        private static string Title(string s)
        {
            var sb = new System.Text.StringBuilder(s.Length);
            bool up = true;
            foreach (char c in s)
            {
                if (c == '_') { sb.Append(' '); up = true; continue; }
                sb.Append(up ? char.ToUpperInvariant(c) : char.ToLowerInvariant(c));
                up = false;
            }
            return sb.ToString();
        }

        private static string EnemyName(Enemy e)
        {
            if (e == null) return "an enemy";
            try { return e.ID.ToString(); } catch (Exception) { return "an enemy"; }
        }

        // What was going on when something with no known source happened, for the log. A call stack would say more, but
        // Unity returns an empty one in this game build, so this is the mod's own view: the hit in progress and whose code
        // is running.
        private static string Where()
        {
            var sb = new System.Text.StringBuilder();
            if (hitDepth > 0 && hitDepth <= HitStack.Length && HitStack[hitDepth - 1].Who != null)
            {
                var h = HitStack[hitDepth - 1];
                sb.Append("inside a hit on ").Append(EnemyName(h.Who)).Append(" (source ").Append(h.Src).Append(", ").Append(Names.Damage[Names.Dmg(h.DmgType)])
                  .Append(h.Player ? ", dealt by the player" : h.Env ? ", counted as " + h.Name : "").Append(')');
            }
            else sb.Append("outside any hit");
            if (EnvCtx != null) sb.Append(", inside ").Append(EnvCtx).Append(" code");
            if (Ctx != null) sb.Append(", inside ").Append(Ctx.Name);
            if (StatusCtx != null) sb.Append(", inside a weapon's status call");
            return sb.ToString();
        }

        // The attacker's class is part of the line: an attacker that is not the player, Bosco or an enemy (a mission object
        // that is an Entity, say) is counted as nobody, and its class says what to hook.
        private static void EnvTrace(EDamageSource src, EDamageType type, Entity by)
        {
            if (!Settings.DebugLog.Value || EnvTraced.Count >= 12 || !EnvTraced.Add(src + "/" + type)) return;
            string att = "no attacker";
            if (by != null) { try { att = "attacker " + by.GetIl2CppType().Name; } catch (Exception) { att = "an attacker"; } }
            Plugin.L.LogInfo("Environment damage with no known cause at " + Fmt.Time(Clock) + ": " + Where() + ", " + att);
        }

        private static void EnvReport(Run r)
        {
            // hitsNoAttackerPlayer: hits with no attacker that the game still reported as the player's. If that is most of the
            // player's hits, the attacker check is not doing the filtering and the hit hook costs more than it needs to.
            var sb = new System.Text.StringBuilder("Environment report: hits by the player side=").Append(hitsPlayer).Append(" player hits with no attacker=").Append(hitsNoAttackerPlayer)
                .Append(" environment hits=").Append(hitsEnv)
                .Append(" outright kills=").Append(envKills).Append(" total=").Append(Fmt.Num(r.EnvTotal));
            foreach (var kv in EnvByName)
            {
                sb.Append(" | ").Append(kv.Key).Append(' ').Append(Fmt.Num(kv.Value.Total));
                if (kv.Value.Parts.Count > 1 || (kv.Value.Parts.Count == 1 && !kv.Value.Parts.ContainsKey(kv.Key)))
                {
                    sb.Append(" (");
                    bool first = true;
                    foreach (var p in kv.Value.Parts) { if (!first) sb.Append(", "); first = false; sb.Append(p.Key).Append(' ').Append(Fmt.Num(p.Value)); }
                    sb.Append(')');
                }
            }
            if (selfExploded > 0) sb.Append(" | exploders that went off: ").Append(selfExploded);
            if (hitsSource > 0) sb.Append(" | hits with no attacker inside melee or artifact code, credited to it: ").Append(hitsSource).Append(" (").Append(Fmt.Num(dmgSource)).Append(')');
            if (hitsWeaponQuiet > 0) sb.Append(" | weapon hits with no attacker (in the weapon's own total, added to the run total only): ").Append(hitsWeaponQuiet).Append(" (").Append(Fmt.Num(dmgWeaponQuiet)).Append(')');
            if (strayKills > 0) sb.Append(" | enemies killed outright with no known cause: ").Append(strayKills).Append(" (").Append(Fmt.Num(strayHp)).Append(" health)");
            Plugin.L.LogInfo(sb.ToString());
        }

        // How each weapon's damage splits by damage type, from the hits paired with the weapon's own damage call, and how
        // much of the weapon's total those hits cover. Low coverage means the split leans on the weapon's listed type.
        private static void TypeReport(Run r)
        {
            var sb = new System.Text.StringBuilder("Damage types by weapon (hits paired with the weapon's damage call: ").Append(typedHits).Append("):");
            foreach (var s in r.Sources)
            {
                if (s.Kind != Kind.Weapon || s.Total <= 0) continue;
                sb.Append(" | ").Append(s.Name).Append(" seen ").Append(Fmt.Share(Math.Min(1.0, s.HitTypeSum / s.Total))).Append(" of ").Append(Fmt.Num(s.Total));
                if (s.HitTypeSum <= 0) continue;
                for (int k = 0; k < 6; k++) if (s.HitType[k] > 0) sb.Append(", ").Append(Names.Damage[k]).Append(' ').Append(Fmt.Share(s.HitType[k] / s.HitTypeSum));
            }
            Plugin.L.LogInfo(sb.ToString());
        }

        // ---- the player's side: hits taken, healing, interest, kills the end screen does not list -----------------

        // The name for the run's biggest hit: the weapon whose hit it was, the status ticking, or whose code was running.
        private static string HitName(int src, int type, EDamageSource raw)
        {
            if (src == 1) return Names.Damage[type] + " DoT";
            if (src >= 4) return HazardName(raw) ?? "Environment";
            if (hitDepth > 0 && hitDepth <= HitStack.Length && HitStack[hitDepth - 1].Player && HitStack[hitDepth - 1].Credit != null) return HitStack[hitDepth - 1].Credit.Name;
            return Ctx?.Name ?? EnvCtx ?? blast.Weapon?.Name ?? "";
        }

        private static void CountKill(Enemy e)
        {
            EKillScoreFamily f;
            try { f = e.KillScoreFamily; } catch (Exception) { return; }
            if (f == EKillScoreFamily.LOOTBUG) Run.Stats.Lootbugs++;
            else if (f == EKillScoreFamily.LOOTBUG_GOLDEN) { Run.Stats.Lootbugs++; Run.Stats.Golden++; }
        }

        // Exploders baited: ones that went off without hurting the player. An exploder going off and an exploder's blast
        // taking health off the player within BlastWindow of each other pair up, whichever comes first, and that exploder
        // is not counted. One left unpaired after the window was baited.
        private const float BlastWindow = 0.75f;
        private static readonly List<float> OffAt = new(), BlastAt = new();

        private static float lastOffAt = -99f;
        private static int nearOffLogged;

        private static void WentOff()
        {
            lastOffAt = Clock;
            Run.Stats.Exploded++;
            Expire();
            if (BlastAt.Count > 0) BlastAt.RemoveAt(0); else OffAt.Add(Clock);
        }

        private static void BlastHit()
        {
            Expire();
            if (OffAt.Count > 0) OffAt.RemoveAt(0); else BlastAt.Add(Clock);
        }

        // Called every frame of a run, and with all set to settle what is left when it ends.
        private static void Expire(bool all = false)
        {
            while (OffAt.Count > 0 && (all || Clock - OffAt[0] > BlastWindow)) { OffAt.RemoveAt(0); if (Run != null) Run.Stats.Baited++; }
            while (BlastAt.Count > 0 && (all || Clock - BlastAt[0] > BlastWindow)) BlastAt.RemoveAt(0);
        }

        // An exploder's blast: a hit that lands while an exploder's own code runs (its ActivateWeapon, which sets it off),
        // or the exploder as the attacker. An explosion with no attacker is handled where this is called. 0.5.13 only
        // knew the last two, and in a run where blasts did hit the player, none of them came in that way: Caught You in
        // the Blast read 0.
        private static bool IsBlast(PlayerHit h)
        {
            if (h.Env == "Exploders") return true;
            if (h.By == null) return false;
            try { var en = h.By.TryCast<Enemy>(); return en != null && IsExploder(en); } catch (Exception) { return false; }
        }

        // Debug log: how hits on the player reach the game, once for every kind (damage source, type, attacker's class and
        // whose code was running), and every hit within a second of an exploder going off, for the first 20. That shows
        // what an exploder's blast looks like if one is still missed.
        private static readonly HashSet<string> HitKinds = new();

        private static void LogPlayerHit(PlayerHit h, long lost, bool blast)
        {
            string by = h.By == null ? "none" : ClassOf(h.By);
            string kind = h.Src + "/" + h.Type + "/" + by + "/" + (h.Env ?? "-");
            float since = Clock - lastOffAt;
            bool near = since >= 0f && since <= 1f && nearOffLogged < 20;
            if (!near && (HitKinds.Count >= 40 || !HitKinds.Add(kind))) return;
            if (near) nearOffLogged++;
            Plugin.L.LogInfo((near ? "Player hit " + since.ToString("0.00") + " s after an exploder went off" : "Player hit, first of its kind") +
                ": source " + h.Src + ", type " + h.Type + ", attacker " + by + (h.Env != null ? ", inside " + h.Env + " code" : "") +
                ", health lost " + lost + ", counted as " + (blast ? "an exploder blast" : HurtBy(h.By, h.Src, h.Type)) + " at " + Fmt.Time(Clock));
        }

        private static string ClassOf(Il2CppInterop.Runtime.InteropTypes.Il2CppObjectBase o)
        {
            try
            {
                IntPtr k = System.Runtime.InteropServices.Marshal.ReadIntPtr(o.Pointer);
                return System.Runtime.InteropServices.Marshal.PtrToStringAnsi(Il2CppInterop.Runtime.IL2CPP.il2cpp_class_get_name(k)) ?? "unknown";
            }
            catch (Exception) { return "unknown"; }
        }

        // A hit on the player, from just before the game handles it. Ok is false when there is nothing to measure.
        public struct PlayerHit { public bool Ok, Raw; public long Hp, Dmg; public EDamageSource Src; public EDamageType Type; public Entity By; public string Env; }

        public static PlayerHit PlayerHitStart(Player p, long dmg, EDamageType type, EDamageSource src, Entity by, bool ignoreReduction)
        {
            var h = new PlayerHit();
            if (Run == null || p == null) return h;
            try { h.Hp = p.CurrentHP; } catch (Exception) { return h; }
            h.Ok = true;
            playerHits++;
            h.Dmg = dmg;
            h.Src = src;
            h.Type = type;
            h.By = by;
            h.Raw = ignoreReduction;
            h.Env = EnvCtx;   // whose code is running: "Exploders" while an exploder's own code runs
            return h;
        }

        // Health lost is damage taken. Whatever the hit would have done past that, with the player still alive, is what
        // armor took off. A hit the game reports as dodged (see Dodged) counts as dodge damage instead. Hits that take no
        // health and were not dodged (the grace period after a hit, or the game making the player invulnerable) count for
        // nothing.
        public static void PlayerHitEnd(Player p, PlayerHit h, bool result)
        {
            var st = Run?.Stats;
            if (!h.Ok || st == null || h.Dmg <= 0) return;
            long after;
            try { after = p.CurrentHP; } catch (Exception) { return; }
            long lost = h.Hp - Math.Max(0L, after);
            if (dodgedInHit)
            {
                dodgedInHit = false;
                st.DodgedDmg += h.Raw ? h.Dmg : h.Dmg * armorKept;
                if (lost <= 0) return;
            }
            if (lost > 0)
            {
                ReadHp(p);
                if (hpFrac < st.LowHp) { st.LowHp = hpFrac; st.LowHpAt = Clock; }
                st.HitsTaken++;
                st.Taken += lost;
                string who = HurtBy(h.By, h.Src, h.Type);
                bool isBlast = IsBlast(h);
                // An explosion with no attacker may be an exploder's blast: it pairs with one going off either way, and is
                // named after the exploders when one just did.
                bool loose = !isBlast && h.By == null && h.Src == EDamageSource.EXPLOSION;
                if (loose) { Expire(); if (OffAt.Count > 0) isBlast = true; }
                if (isBlast) who = "Exploders";
                if (Settings.DebugLog.Value) LogPlayerHit(h, lost, isBlast);
                st.TakenBy.TryGetValue(who, out var v);
                st.TakenBy[who] = v + lost;
                if (lost > st.BigTaken) { st.BigTaken = lost; st.BigTakenBy = who; st.BigTakenAt = Clock; }
                if (isBlast || loose) BlastHit();
                if (!h.Raw && after > 0)
                {
                    float kept = Mathf.Clamp01(lost / (float)h.Dmg);
                    armorKept = haveArmor ? Mathf.Lerp(armorKept, kept, 0.25f) : kept;
                    haveArmor = true;
                    if (h.Dmg > lost) st.Armor += h.Dmg - lost;
                }
                return;
            }
        }

        // The game's own dodge event. Inside a hit on the player, that hit is what was dodged; its damage counts at what got
        // through armor lately (armorKept), since armor never got to work on it. A dodge outside any hit counts as the
        // average health a landed hit took.
        private static int playerHits;
        private static bool dodgedInHit, haveArmor;
        private static float armorKept = 1f;

        public static void Dodged()
        {
            var st = Run?.Stats;
            if (st == null) return;
            st.Dodged++;
            if (playerHits > 0) { dodgedInHit = true; LogOnce("dodge-in", "Dodge seen inside a hit on the player"); return; }
            LogOnce("dodge-out", "Dodge seen outside any hit on the player, its damage is the average landed hit");
            if (st.HitsTaken > 0) st.DodgedDmg += st.Taken / st.HitsTaken;
        }

        public static void PlayerHitDone(PlayerHit h)
        {
            if (h.Ok && playerHits > 0) playerHits--;
            if (playerHits == 0) dodgedInHit = false;
        }

        // Who a hit on the player came from: the enemy family, as the game's kill counts name it, or the map. A hit with
        // no attacker named by the game is named by what it was: an enemy projectile, an explosion, a Ground Zone or a
        // status effect. Up to 0.5.12 those all went under "Other".
        private static string HurtBy(Entity by, EDamageSource src, EDamageType type)
        {
            if (by != null)
            {
                try
                {
                    var en = by.TryCast<Enemy>();
                    if (en != null) return Names.Family(en.KillScoreFamily) ?? Title(en.ID.ToString());
                }
                catch (Exception) { }
            }
            var n = HazardName(src);
            if (n != null) return n;
            switch (src)
            {
                case EDamageSource.PROJECTILE: return "Enemy Projectiles";
                case EDamageSource.EXPLOSION: return "Explosions";
                case EDamageSource.GROUNDZONE: return "Ground Zones";
                case EDamageSource.STATUSEFFECT:
                    switch (Names.Dmg(type))
                    {
                        case 2: return Names.Status[3];   // Burn
                        case 3: return Names.Status[5];   // Corrode
                        case 5: return Names.Status[4];   // Shock
                        default: return "Status Effects";
                    }
            }
            return "Other";
        }

        // The player's health as a share of max, as of the last hit or heal, for the timeline samples.
        private static float hpFrac = 1f;

        private static void ReadHp(Player p)
        {
            try { hpFrac = Mathf.Clamp01(p.CurrentHealthFraction); } catch (Exception) { }
        }

        public static long HpOf(Player p)
        {
            try { return p.CurrentHP; } catch (Exception) { return -1; }
        }

        // Health actually gained. What the heal would have added past full health is kept apart, as overheal.
        public static void Healed(Player p, long before, long amount, EHealType type)
        {
            var st = Run?.Stats;
            if (st == null || before < 0) return;
            long gain = HpOf(p) - before;
            ReadHp(p);
            if (gain < 0) return;
            st.Healed += gain;
            if (type == EHealType.REGEN) st.Regen += gain;
            if (amount > gain && type != EHealType.MAX_HP) st.Overheal += amount - gain;
        }

        // Interest the game pays at the drop pod, read off the wallet around the payout.
        public struct Purse { public bool Ok; public int Gold, Nitra; }

        public static Purse PurseOf(Wallet w)
        {
            if (Run == null || w == null) return default;
            try { return new Purse { Ok = true, Gold = w.GetAmount(ECurrency.GOLD), Nitra = w.GetAmount(ECurrency.NITRA) }; }
            catch (Exception) { return default; }
        }

        public static void InterestPaid(Wallet w, Purse before)
        {
            var now = PurseOf(w);
            if (!now.Ok || !before.Ok) return;
            if (now.Gold > before.Gold) Run.Stats.Gold += now.Gold - before.Gold;
            if (now.Nitra > before.Nitra) Run.Stats.Nitra += now.Nitra - before.Nitra;
            if (Settings.DebugLog.Value) Plugin.L.LogInfo("Interest at the drop pod: " + (now.Gold - before.Gold) + " gold, " + (now.Nitra - before.Nitra) + " nitra");
        }

        // ---- non weapon sources (melee, artifacts, class artifacts) ---------------------------
        // The game does not say who dealt damage. A hook enters a source before the game code that deals
        // it and leaves afterwards, and damage reported in between is credited to that source. Ground
        // zones and projectiles an artifact creates are remembered so their later damage is too.

        // A source entered around code (melee, an artifact). It joins the run's list the first time something is credited
        // to it (Use), so an artifact that only buffs or heals never shows up as an empty row.
        private static SourceRec CtxSource(string name, Kind kind, int type)
        {
            if (Run == null) return null;
            if (!CtxByName.TryGetValue(name, out var s))
            {
                s = new SourceRec { Name = name, Kind = kind, Color = type >= 0 ? Names.DamageColor[type] : new Color(0.7f, 0.6f, 0.85f), Type = type, Unlisted = true };
                CtxByName[name] = s;
            }
            return s;
        }

        private static void Use(SourceRec s)
        {
            if (!s.Unlisted || Run == null) return;
            s.Unlisted = false;
            s.First = Clock;
            Run.Sources.Add(s);
            if (Settings.DebugLog.Value) Plugin.L.LogInfo("Source credited: " + s.Name + " (" + s.Kind + ")");
        }

        public static void Enter(SourceRec s)
        {
            if (ctxDepth < CtxStack.Length) CtxStack[ctxDepth] = Ctx;
            ctxDepth++;
            Ctx = s;
        }

        public static void Leave()
        {
            if (ctxDepth <= 0) return;
            ctxDepth--;
            Ctx = ctxDepth < CtxStack.Length ? CtxStack[ctxDepth] : null;
        }

        public static void EnterMelee() { meleeCalls++; Enter(meleeSrc ??= CtxSource("Default Melee", Kind.Direct, 0)); }

        public static void EnterArtifact(string name, int type) => Enter(CtxSource(name, Kind.Artifact, type));

        public static void OwnZone(GroundZone z)
        {
            if (Ctx != null && Ctx.Kind == Kind.Artifact)
            {
                ZoneOwner[z.Pointer] = Ctx;
                Hooks.EnsureZoneTick();
                if (FirstTime("zone", Ctx.Name)) Plugin.L.LogInfo("Ground zone created inside artifact " + Ctx.Name + "; its ticks will be credited to it");
            }
        }

        // Runs for every ground zone every frame, so it does the least it can: only a zone an artifact made
        // changes the current source, and for any other zone nothing is entered and nothing needs leaving.
        public static bool EnterZone(GroundZone z)
        {
            if (ZoneOwner.Count == 0 || !ZoneOwner.TryGetValue(z.Pointer, out var s)) return false;
            zoneCredit++;
            Enter(s);
            return true;
        }

        public static void OwnProjectile(Projectile p)
        {
            if (Ctx != null && Ctx.Kind == Kind.Artifact)
            {
                ProjOwner[p.Pointer] = Ctx;
                if (FirstTime("proj", Ctx.Name)) Plugin.L.LogInfo("Projectile fired inside artifact " + Ctx.Name + "; its hits will be credited to it");
            }
        }

        public static void EnterProjectile(Projectile p)
        {
            SourceRec s = null;
            if (ProjOwner.Count > 0 && ProjOwner.TryGetValue(p.Pointer, out s)) projCredit++;
            Enter(s ?? Ctx);
        }

        private static void Bump(ref SourceRec slot, string name, Kind kind, int type, Color color, double d)
        {
            if (slot == null) slot = Add(name, kind, color, type);
            slot.Total += d;
        }

        private static SourceRec Add(string name, Kind kind, Color color, int type = -1)
        {
            var s = new SourceRec { Name = name, Kind = kind, Color = color, Type = type, First = Clock };
            if (kind == Kind.Weapon) s.Live = new List<WeaponHandler>(2);
            Run.Sources.Add(s);
            return s;
        }

        // Threat. 0.5.2 and earlier kept only the highest threat of the whole run, so after depth 1 reached 3 every later sample
        // said 3, even though elimination missions start threat over at each depth. The game's own counter
        // (MinionGrower.CurrentTick) is now read every frame, so every mission type's rules come through as they are, resets
        // included, without the mod having to know them. CoreStatTracker.OnThreatLevel is only used if the counter cannot be read.
        public static void Threat(int level)
        {
            if (Grower == null || growerBroken) SetThreat(level);
        }

        private static void PollThreat()
        {
            if (Grower == null || growerBroken) return;
            int t;
            try { t = Grower.CurrentTick; }
            catch (Exception e) { growerBroken = true; Plugin.L.LogWarning("Could not read the game's threat counter, using its threat events instead: " + e.Message); return; }
            if (t != CurThreat) SetThreat(t);
        }

        private static void SetThreat(int level)
        {
            var r = Run;
            if (r == null || level == CurThreat) return;
            int was = CurThreat;
            CurThreat = level;
            if (level > r.MaxThreat) r.MaxThreat = level;
            Event("threat", "Threat " + level);
            if (Settings.DebugLog.Value) Plugin.L.LogInfo("Threat " + was + " to " + level + " in depth " + (depth + 1) + " at " + Fmt.Time(Clock));
        }

        // Mission type, biome and hazard level, read once per run so the review and the log can be read with the right rules.
        private static void ReadRunInfo(Run r)
        {
            if (r.Mission != null) return;
            // The run state manager's own reference first: it is the object the stage index is already read from. The one
            // handed to the threat counter's Inject gave a nonsense hazard level in 0.5.4.
            RunSettingsManager rs = null;
            try { if (Rsm != null) rs = Rsm.runSettingsManager; } catch (Exception) { }
            try { if (rs == null && Grower != null) rs = Grower.runSettingsManager; } catch (Exception) { }
            rs ??= RunSettings;
            if (rs == null) { r.Mission = ""; LogOnce("norunsettings", "Run settings not found, mission type unknown"); return; }
            try { r.Mission = rs.MainMissionType.ToString(); } catch (Exception) { r.Mission = ""; }
            try { if (rs.IsEndless) r.Mission += " (endless)"; } catch (Exception) { }
            try
            {
                var b = rs.BiomeData;
                if (b != null)
                {
                    string name = null;
                    try { name = b.DisplayName; } catch (Exception) { }
                    if (string.IsNullOrEmpty(name)) try { name = b.RefName; } catch (Exception) { }
                    if (string.IsNullOrEmpty(name)) try { name = Title(b.BiomeType.ToString()); } catch (Exception) { }
                    r.Biome = name;
                }
            }
            catch (Exception) { }
            int hz = -1;
            try { hz = rs.HazardLevelIndex; } catch (Exception) { }
            r.Hazard = hz >= 0 && hz < 50 ? hz : -1;
            if (Settings.DebugLog.Value)
                Plugin.L.LogInfo("Run: mission " + r.Mission + ", biome " + (r.Biome ?? "?") + ", hazard level index " + hz + (r.Hazard < 0 ? " (not kept)" : "") + ", threat counter " + (Grower != null ? "found" : "not found"));
        }

        // The game's run end, with how it went. It can come after the run is already saved, so that copy is saved again.
        public static void RunEnded(ECoreRunEndCondition c)
        {
            var r = Run ?? Last;
            if (r == null) return;
            if (Settings.DebugLog.Value) Plugin.L.LogInfo("Run ended: " + c);
            // a fail the outro or the end screen already reported is not undone by a win here
            if (r.Result > 0 && c == ECoreRunEndCondition.WIN) return;
            SetResult(r, Names.Result(c));
        }

        public static void RunOutro(ECoreRunEndCondition c)
        {
            if (Settings.DebugLog.Value) Plugin.L.LogInfo("Run outro: " + c);
            var r = Run ?? Last;
            if (r != null && c != ECoreRunEndCondition.WIN) SetResult(r, Names.Result(c));
        }

        // The end screen's own win or fail call. A fail with a win as the end condition is shown as Mission Failed.
        public static void EndScreenShown(ECoreRunEndCondition c, bool isWin)
        {
            if (Settings.DebugLog.Value) Plugin.L.LogInfo("End screen: " + c + ", " + (isWin ? "win" : "not a win"));
            var r = Run ?? Last;
            if (r == null) return;
            int res = isWin ? Names.Result(ECoreRunEndCondition.WIN) : c == ECoreRunEndCondition.WIN ? Names.Result(ECoreRunEndCondition.DIE) : Names.Result(c);
            if (res != r.Result) Plugin.L.LogInfo("The end screen says " + Names.Result(res) + ", the run end said " + (r.Result >= 0 ? Names.Result(r.Result) : "nothing"));
            SetResult(r, res);
        }

        private static void SetResult(Run r, int res)
        {
            if (res < 0 || res == r.Result) return;
            r.Result = res;
            if (r != Run && Settings.SaveRuns.Value) History.Save(r);
        }

        public static void Event(string kind, string text)
        {
            var r = Run;
            if (r == null) return;
            // The game can report one objective twice, as an objective and as a secondary one. Keep a single entry.
            if ((kind == "objective" || kind == "secondary") && r.Events.Count > 0)
            {
                var last = r.Events[r.Events.Count - 1];
                if ((last.Kind == "objective" || last.Kind == "secondary") && Clock - last.T < 1.5f)
                {
                    if (kind == "secondary") { last.Kind = kind; last.Text = text; }
                    return;
                }
            }
            // The same event twice within a few seconds is kept once.
            for (int i = r.Events.Count - 1; i >= 0 && Clock - r.Events[i].T < 3f; i--)
                if (r.Events[i].Kind == kind && r.Events[i].Text == text) return;
            r.Events.Add(new Ev { T = Clock, Kind = kind, Text = text });
        }

        // ---- weapons ------------------------------------------------------------------------

        public static SourceRec Weapon(WeaponHandler h)
        {
            var r = Run;
            if (r == null) return null;
            if (ByPtr.TryGetValue(h.Pointer, out var s)) return s;
            if (Ignored.Count > 0 && Ignored.Contains(h.Pointer)) return null;
            try
            {
                if (h.EnemyOwner != null) { Ignored.Add(h.Pointer); return null; }
                // Everything Bosco shoots is one source, whatever weapon data his chip swapped in.
                bool bosco = Boscoing || (h.Data != null && h.Data.IsBoscoSkill);
                string name = bosco ? "Bosco" : (h.Data?.Title ?? "Weapon");
                if (string.IsNullOrWhiteSpace(name)) { Ignored.Add(h.Pointer); return null; }
                if (!Weapons.TryGetValue(name, out s))
                {
                    int ty = Names.Dmg(h.DamageType);
                    s = Add(name, Kind.Weapon, Names.DamageColor[ty], ty);
                    Weapons[name] = s;
                    Icons.Remember(name, h.Data?.Icon);
                    Event("weapon", "New Weapon: " + name);
                }
                s.Live.Add(h);
                ByPtr[h.Pointer] = s;
                return s;
            }
            catch (Exception) { return null; }
        }

        // A run continued from the game's mid-run save: its weapons come back carrying the damage, statuses and active time
        // they had before the save, while the mod's run starts from nothing. What a handler carried in is set aside the
        // first time its active time is longer than the mod's run has lasted (plus a few seconds), which a weapon in a
        // fresh run never is. Without this, a continued run in 0.5.11 showed a weapon at 6,018 DPS against the game's 583.
        private struct CarriedIn { public double Total, Stacks; public float Time; }
        private static readonly Dictionary<IntPtr, CarriedIn> Carried = new();

        private static void Measure(WeaponHandler h, out double total, out double dps, out double stacks, out float time)
        {
            total = h.TrackedTotalDamage;
            dps = h.TrackedDPS;
            stacks = h.TrackedStatusEffectStacks;
            time = h.TrackedTime;
            if (!Carried.TryGetValue(h.Pointer, out var c))
            {
                if (Run == null || time <= Clock + 5f) return;
                c = new CarriedIn { Total = total, Stacks = stacks, Time = time };
                Carried[h.Pointer] = c;
                if (!Run.Resumed)
                {
                    Run.Resumed = true;
                    Plugin.L.LogInfo("Run continued from a save: a weapon came back with " + time.ToString("0") + " s of active time at " + Fmt.Time(Clock) + ". What weapons carried in from before the save is left out of this run.");
                }
            }
            total -= c.Total;
            stacks -= c.Stacks;
            time -= c.Time;
            dps = time > 1f ? total / time : 0;
        }

        public static void WeaponGone(WeaponHandler h)
        {
            if (Ignored.Count > 0) Ignored.Remove(h.Pointer); // the address can be reused by a later handler
            if (!ByPtr.TryGetValue(h.Pointer, out var s)) return;
            try
            {
                Measure(h, out double total, out _, out double stacks, out float time);
                s.DeadTotal += total;
                s.DeadStacks += stacks;
                s.DeadTime = Math.Max(s.DeadTime, time);
            }
            catch (Exception) { }
            Carried.Remove(h.Pointer);
            s.Live.Remove(h);
            ByPtr.Remove(h.Pointer);
        }

        // WeaponHandler.GetTotalDamage: a weapon working out the damage of one hit. With a target, the hit on that enemy
        // usually follows right away, and HitStart pairs the two for the damage type split.
        private static SourceRec rollSrc;
        private static IntPtr rollTarget;
        private static long typedHits;

        public static void WeaponRoll(WeaponHandler h, bool crit, Enemy target)
        {
            var s = Weapon(h);
            rollSrc = null;
            if (s == null) return;
            s.Hits++;
            if (crit) { s.Crits++; if (RollSuper) s.Supers++; }
            if (target == null) return;
            try { rollTarget = target.Pointer; rollSrc = s; } catch (Exception) { }
        }

        public static void Roll(bool crit, float chance, double critDamage, double result)
        {
            var r = Run;
            if (r == null) return;
            r.Rolls++;
            r.ChanceSum += chance;
            RollSuper = false;
            if (!crit) return;
            r.Crits++;
            if (chance > 1f && result > critDamage * 1.0001)
            {
                RollSuper = true;
                r.Supers++;
            }
            if (Settings.DebugLog.Value && chance > 1f && rollsLogged < 6)
            {
                rollsLogged++;
                Plugin.L.LogInfo("GetIsCrit sample chance=" + chance + " in=" + critDamage + " out=" + result + " super=" + RollSuper);
            }
        }

        // ---- status effects -----------------------------------------------------------------

        // How a status gets its source, in order:
        //   1. Inside a weapon's own apply method (ApplyStatusEffects / ApplyOtherStatusEffects): that weapon.
        //   2. Inside an artifact or other context source whose damage type can produce it: that source.
        //   3. Otherwise it waits in this frame's unplaced list. The game credits every weapon's statuses through one call,
        //      WeaponHandler.TrackStatusEffects(stacks), whatever applied them: the weapon, its projectiles, its drones,
        //      trails or zones. When the frame is over, a weapon the game credited with more stacks than the hooks placed
        //      on it takes the frame's unplaced applications (Settle). That gives the right status type for things the
        //      hooks cannot see, and needs no list of special cases.
        //   4. Whatever no weapon claims is shown as "Other Sources": the environment (ice biome freezes, for one) and code
        //      the mod does not know yet. With the debug log on, where those come from is logged (Trace).
        // Statuses that jump to nearby enemies are counted apart as spread, since the game does not credit them to a weapon.
        public static void StatusApplied(int type, int stacks)
        {
            var r = Run;
            if (r == null || type == 0) return;
            if (type == 6) return; // frozen is counted when an enemy really freezes, see FreezeStarted
            NextFrame();
            // The game marks "freeze at once" with a million cold stacks and does not count those toward any weapon, so they
            // stay out of the raw count used to match the game. Cold is shown per application, since its stack numbers are
            // not comparable to the other statuses.
            double raw = stacks >= 1000000 ? 0 : stacks, disp = type == 1 ? 1 : stacks;
            if (type == 1 && slowLogged < 6 && Settings.DebugLog.Value) { slowLogged++; Plugin.L.LogInfo("Status Cold raw=" + stacks); }
            if (SpreadDepth > 0) { r.Spread[type] += disp; return; }
            r.StatusGlobal[type] += disp;
            // Weapon() and not a plain lookup: a weapon whose first act is applying a status is registered here.
            SourceRec s = StatusCtx != null ? Weapon(StatusCtx) : null;
            if (s != null)
            {
                Place(s, type, disp, raw);
                int k = type * 2 + (StatusOther ? 1 : 0);
                if (!StatusSeen[k] && Settings.DebugLog.Value)
                {
                    StatusSeen[k] = true;
                    Plugin.L.LogInfo("Status " + Names.Status[type] + " first applied through " + (StatusOther ? "ApplyOtherStatusEffects" : "ApplyStatusEffects") + " by " + s.Name);
                }
                return;
            }
            if (Ctx != null && (Ctx.Type < 0 || Names.StatusType[type] == Ctx.Type)) { Use(Ctx); Place(Ctx, type, disp, raw); return; }
            // A map feature's or block's code, or a hit that is not the player's (an exploder blowing up), applying it.
            var other = OtherSource();
            if (other != null) { Use(other); Place(other, type, disp, raw); return; }
            Loose[type] += disp;
            LooseRaw[type] += raw;
            Pending.Add(new Unplaced { Type = type, Disp = disp, Raw = raw });
            if (Ctx != null && FirstTime("mismatch", Ctx.Name, Names.Status[type]))
                Plugin.L.LogInfo("Status " + Names.Status[type] + " arrived inside " + Ctx.Name + " (" + (Ctx.Type >= 0 ? Names.Damage[Ctx.Type] : "any") + ") and was not credited to it");
            Trace(type, stacks);
        }

        private static void Place(SourceRec s, int type, double disp, double raw)
        {
            s.Status[type] += disp;
            s.StatusRaw[type] += raw;
            if (s.Kind == Kind.Weapon) { s.FramePlaced += raw; Touch(s); }
        }

        private static void Touch(SourceRec s)
        {
            if (s.InFrame) return;
            s.InFrame = true;
            Touched.Add(s);
        }

        // WeaponHandler.TrackStatusEffects(stacks): the game adding status stacks to a weapon's total.
        public static void WeaponTracked(WeaponHandler h, int stacks)
        {
            if (Run == null || stacks <= 0) return;
            var s = Weapon(h);
            if (s == null) return;
            NextFrame();
            s.FrameTracked += stacks;
            Touch(s);
        }

        private struct Unplaced { public int Type; public double Disp, Raw; }
        private static readonly List<Unplaced> Pending = new();
        private static readonly List<SourceRec> Touched = new();
        private static int pendFrame = -1;
        private static long pairedByType, pairedExact;

        private static void NextFrame()
        {
            int f = Time.frameCount;
            if (f == pendFrame) return;
            Settle();
            SettleEnv();
            pendFrame = f;
        }

        // Once a frame is over, order inside it no longer matters. Each weapon the game credited with more stacks than the
        // hooks placed on it takes that frame's unplaced applications: first of statuses it is known to apply, then any single
        // one whose stack count is exactly what is still missing. What stays missing is noted on the weapon (Unmatched) and
        // the regular reconcile below can still fill it from the pools.
        private static void Settle()
        {
            for (int w = 0; w < Touched.Count; w++)
            {
                var s = Touched[w];
                // If the game credits a weapon a frame after the hit, the hooks are ahead in one frame and the game in the
                // next. A shortfall from a frame where the hooks placed something carries over for one frame only, so it can
                // cancel that lag but never builds up and swallows real gaps later.
                double carry = s.CarryFrame == pendFrame - 1 ? s.Carry : 0;
                double missing = carry + s.FrameTracked - s.FramePlaced;
                s.Carry = 0;
                if (missing < -0.5 && s.FramePlaced > 0) { s.Carry = missing; s.CarryFrame = pendFrame; }
                s.FrameTracked = s.FramePlaced = 0;
                s.InFrame = false;
                if (missing < 0.5) continue;
                for (int i = Pending.Count - 1; i >= 0 && missing >= 0.5; i--)
                {
                    var u = Pending[i];
                    if (u.Raw <= 0 || !Applies(s, u.Type)) continue;
                    missing -= Take(s, ref u, missing);
                    Pending[i] = u;
                    pairedByType++;
                }
                for (int i = Pending.Count - 1; i >= 0 && missing >= 0.5; i--)
                {
                    var u = Pending[i];
                    if (u.Raw <= 0 || Math.Abs(u.Raw - missing) > 0.5) continue;
                    missing -= Take(s, ref u, missing);
                    Pending[i] = u;
                    pairedExact++;
                }
                if (missing >= 0.5) s.Unmatched += missing;
            }
            Touched.Clear();
            Pending.Clear();
        }

        // Moves up to want raw stacks of one unplaced application onto a source.
        private static double Take(SourceRec s, ref Unplaced u, double want)
        {
            double take = Math.Min(u.Raw, want), disp = u.Disp * take / u.Raw;
            Loose[u.Type] -= disp;
            LooseRaw[u.Type] -= take;
            s.Status[u.Type] += disp;
            s.StatusRaw[u.Type] += take;
            u.Raw -= take;
            u.Disp -= disp;
            return take;
        }

        // A status the source is known to apply: one it has applied through the hooks, or the one its damage type applies.
        private static bool Applies(SourceRec s, int status) => s.StatusRaw[status] > 0 || s.Status[status] > 0 || StatusOf(s.Type) == status;

        // The safety net, run with every refresh. A weapon whose game total is still ahead of what was placed on it takes from
        // the unplaced pools of the statuses it applies, shared out between weapons by how much each one is missing. A weapon
        // the hooks credited with more than the game counts keeps it: the hooks saw those applications happen inside its own
        // apply call, so both numbers are lower bounds. That case is listed in the run end report.
        private static readonly double[] Want = new double[64];

        private static void PlaceLooseStatus(Run r)
        {
            int n = Math.Min(r.Sources.Count, Want.Length);
            for (int k = 1; k < Names.StatusEnd; k++)
            {
                if (LooseRaw[k] < 1) continue;
                double want = 0;
                for (int i = 0; i < n; i++)
                {
                    var s = r.Sources[i];
                    double gap = s.Kind == Kind.Weapon && Applies(s, k) ? Gap(s) : 0;
                    Want[i] = gap >= 1 ? gap : 0;
                    want += Want[i];
                }
                if (want < 1) continue;
                double give = Math.Min(LooseRaw[k], want), perRaw = Loose[k] / LooseRaw[k];
                for (int i = 0; i < n; i++)
                {
                    if (Want[i] <= 0) continue;
                    var s = r.Sources[i];
                    double raw = give * Want[i] / want, disp = raw * perRaw;
                    s.StatusRaw[k] += raw;
                    s.Status[k] += disp;
                    LooseRaw[k] -= raw;
                    Loose[k] -= disp;
                    if (FirstTime("pooled", s.Name, Names.Status[k]))
                        Plugin.L.LogInfo("Status " + Names.Status[k] + " with no known source placed on " + s.Name + " from the game's own count, by the reconcile");
                }
            }
        }

        // How far the game's own count for a weapon is ahead of what has been placed on it, in game stack units.
        private static double Gap(SourceRec s)
        {
            double placed = 0;
            for (int k = 1; k < Names.StatusEnd; k++) placed += s.StatusRaw[k];
            return s.Stacks - placed;
        }

        // Where statuses with no known source come from, so the code that applies them can be tracked down. A few samples
        // per status (the 1st, 10th, 100th and so on), and each distinct situation is logged once. Debug log only.
        private static readonly int[] LooseSeen = new int[7];
        private static readonly HashSet<string> Traces = new();

        private static void Trace(int type, int stacks)
        {
            if (!Settings.DebugLog.Value || Traces.Count >= 40) return;
            int n = ++LooseSeen[type];
            if (n != 1 && n != 10 && n != 100 && n != 1000 && n != 10000 && n != 100000) return;
            string where = Where();
            if (Traces.Add(type + where))
                Plugin.L.LogInfo((type == 6 ? "Freeze" : "Status " + Names.Status[type] + " (" + stacks + " stacks)") + " with no known source at " + Fmt.Time(Clock) + ": " + where);
        }

        // The run end report: for every source, what the game counted against what was placed and how, and what is left
        // with no source. A gap that keeps showing up here is the next thing to track down.
        private static void StatusReport(Run r)
        {
            var sb = new System.Text.StringBuilder("Status report:");
            foreach (var s in r.Sources)
            {
                double raw = 0;
                for (int k = 1; k < Names.StatusEnd; k++) raw += s.StatusRaw[k];
                if (raw <= 0 && s.Stacks <= 0) continue;
                sb.Append(" | ").Append(s.Name).Append(": game=").Append(Fmt.Num(s.Stacks)).Append(" placed=").Append(Fmt.Num(raw));
                if (s.Kind == Kind.Weapon && Math.Abs(s.Stacks - raw) >= 1) sb.Append(s.Stacks > raw ? " short=" : " over=").Append(Fmt.Num(Math.Abs(s.Stacks - raw)));
                if (s.Unmatched >= 1) sb.Append(" unmatchedInFrame=").Append(Fmt.Num(s.Unmatched));
            }
            sb.Append(" | no source:");
            for (int k = 1; k < Names.StatusEnd; k++) if (Loose[k] >= 1) sb.Append(' ').Append(Names.Status[k]).Append('=').Append(Fmt.Num(Loose[k]));
            if (LooseFrozen > 0) sb.Append(" Freeze=").Append(Fmt.Num(LooseFrozen));
            sb.Append(" | spread:");
            for (int k = 1; k < Names.StatusEnd; k++) if (r.Spread[k] >= 1) sb.Append(' ').Append(Names.Status[k]).Append('=').Append(Fmt.Num(r.Spread[k]));
            sb.Append(" | matched in frame by type=").Append(pairedByType).Append(" exact=").Append(pairedExact);
            Plugin.L.LogInfo(sb.ToString());
        }

        // The status a damage type applies: Kinetic stuns, Cryo chills, Fire burns, Acid corrodes, Electrical electrocutes.
        private static int StatusOf(int type)
        {
            switch (type)
            {
                case 0: return 2;
                case 1: return 1;
                case 2: return 3;
                case 3: return 5;
                case 5: return 4;
                default: return 0;
            }
        }

        public static void SpreadEnter() { Hit(Hk.Spread); SpreadDepth++; }
        public static void SpreadLeave() { if (SpreadDepth > 0) SpreadDepth--; }

        // An enemy froze. The hooks only call this on the change from not frozen to frozen, since the apply call also
        // fires for enemies that are already frozen, and cold build up freezes enemies without an apply call of its own.
        public static void FreezeStarted()
        {
            var r = Run;
            if (r == null) return;
            Hit(Hk.Freeze);
            r.Frozen++;
            var s = StatusCtx != null ? Weapon(StatusCtx) : null;
            if (s != null) s.Frozen++;
            else if (Ctx != null) { Use(Ctx); Ctx.Frozen++; }
            else if (OtherSource() is SourceRec other) { Use(other); other.Frozen++; }
            else { LooseFrozen++; Trace(6, 0); }
        }

        // Some weapons are two handlers: one carries the damage and the other does the crit rolls. The second shows
        // up with rolls and no damage, created at the same moment as the first. Its rolls are moved onto the first
        // and it then has nothing to show, so the review leaves it out.
        private static void MergeSplits(Run r)
        {
            foreach (var z in r.Sources)
            {
                if (z.Kind != Kind.Weapon || z.Total > 0 || z.Hits <= 0) continue;
                SourceRec best = null;
                foreach (var c in r.Sources)
                {
                    if (c == z || c.Kind != Kind.Weapon || c.Total <= 0 || c.Hits != 0 || Math.Abs(c.First - z.First) > 1f) continue;
                    if (best == null || Math.Abs(c.First - z.First) < Math.Abs(best.First - z.First)) best = c;
                }
                if (best == null) continue;
                best.Hits += z.Hits;
                best.Crits += z.Crits;
                best.Supers += z.Supers;
                Plugin.L.LogInfo("Merged " + z.Name + " (" + z.Hits + " rolls, no damage) into " + best.Name);
                z.Hits = z.Crits = z.Supers = 0;
            }
        }

        // Boss fights for Dive Stats and the timeline. The game names every boss of a stage in one spawn event (the
        // Dreadnought Twins come as two), so a fight ends when the last of them dies (seen in Killed, from Enemy.Die). The
        // spawn comes the moment the Depth starts, so the time runs from the first hit on any of them, or from the spawn
        // when none landed. Up to 0.5.12 the spawn event was read as a single enemy, which it never is, so no fight was
        // ever recorded.
        private static readonly HashSet<IntPtr> bossLive = new();
        private static BossFight bossFight;
        private static bool bossHit;

        public static void BossesSpawned(StageBossSpawnArgs a)
        {
            if (Run == null || a == null) return;
            var list = a.Bosses;
            if (list == null) return;
            int added = 0;
            for (int i = 0; i < list.Count; i++)
            {
                var en = list[i];
                if (en != null && bossLive.Add(en.Pointer)) added++;
            }
            if (added == 0) return;
            if (bossFight == null || bossFight.End >= 0)
            {
                bossFight = new BossFight { Depth = Math.Max(0, depth), Start = Clock };
                bossHit = false;
                Run.Stats.Bosses.Add(bossFight);
            }
            LogOnce("boss-spawn", "Boss spawned: " + added + " in the spawn event");
        }

        private static void BossHit()
        {
            bossHit = true;
            bossFight.Start = Clock;
            bossFight.Depth = Math.Max(0, depth);
        }

        private static void BossDied(Enemy e)
        {
            if (!bossLive.Remove(e.Pointer) || bossLive.Count > 0 || bossFight == null) return;
            bossFight.End = Clock;
            bossFight.Depth = Math.Max(0, depth);
            Event("boss", "Boss Killed");
        }

        public static StatusFrame CurrentStatus() => new StatusFrame { Ctx = StatusCtx, Other = StatusOther };

        public static StatusFrame PushStatus(WeaponHandler h, bool other)
        {
            var f = new StatusFrame { Ctx = StatusCtx, Other = StatusOther };
            StatusCtx = h;
            StatusOther = other;
            return f;
        }

        public static void PopStatus(StatusFrame f)
        {
            StatusCtx = f.Ctx;
            StatusOther = f.Other;
        }

        // ---- refresh and snapshots ------------------------------------------------------------

        public static void Refresh() { if (Run != null) Refresh(Run); }

        private static void Refresh(Run r)
        {
            double weaponSum = 0;
            for (int i = 0; i < r.Sources.Count; i++)
            {
                var s = r.Sources[i];
                if (s.Kind == Kind.Weapon)
                {
                    double t = s.DeadTotal, d = 0, st = s.DeadStacks;
                    float time = s.DeadTime;
                    for (int j = 0; j < s.Live.Count; j++)
                    {
                        try
                        {
                            Measure(s.Live[j], out double ht, out double hd, out double hs, out float hm);
                            t += ht;
                            d += hd;
                            st += hs;
                            time = Math.Max(time, hm);
                        }
                        catch (Exception) { }
                    }
                    if (s.Live.Count > 0 && r == Run)
                    {
                        // An overclock can change the damage type. Same source, new color, noted on the timeline.
                        try
                        {
                            int ty = Names.Dmg(s.Live[0].DamageType);
                            if (ty != s.Type)
                            {
                                if (s.Type >= 0) Event("damagetype", s.Name + ": Changed from " + Names.Damage[s.Type] + " to " + Names.Damage[ty]);
                                s.Type = ty;
                                s.Color = Names.DamageColor[ty];
                            }
                        }
                        catch (Exception) { }
                    }
                    // Typed split. The weapon's own hits (paired in HitStart) carry their type, so a weapon whose hits come in
                    // several types (the carrier drone's sub drones) gets a mixed bar. Any part of the total no paired hit
                    // covers goes to the type the handler lists, so a weapon whose main hits do not pair is not painted
                    // with the type of the few that do. Before the first pair, what the weapon dealt since the last refresh
                    // goes to the type it has right then.
                    if (s.HitTypeSum > 0)
                    {
                        double paired = Math.Min(s.HitTypeSum, t);
                        for (int k = 0; k < 6; k++) s.Dmg[k] = paired * s.HitType[k] / s.HitTypeSum;
                        if (s.Type >= 0 && s.Type < 6) s.Dmg[s.Type] += t - paired;
                        s.TypedTotal = t;
                    }
                    else if (s.Type >= 0 && s.Type < 6)
                    {
                        double delta = t - s.TypedTotal;
                        if (delta > 0) s.Dmg[s.Type] += delta;
                        s.TypedTotal = t;
                    }
                    s.Total = t;
                    s.Dps = d;
                    s.Stacks = st;
                    s.StackRate = time > 1f ? s.Applied / time : 0;
                    weaponSum += t;
                }
                else if (s.Kind != Kind.Untracked)
                {
                    float age = Math.Max(1f, Clock - s.First);
                    s.Dps = s.Total / age;
                    if (s.Kind == Kind.Dot && s.Type >= 0) s.Dmg[s.Type] = s.Total;
                    if (s.Kind == Kind.Artifact || s.Kind == Kind.Direct || s.Kind == Kind.Hazard)
                    {
                        double known = 0;
                        for (int k = 1; k < Names.StatusEnd; k++) known += s.Status[k];
                        s.Stacks = known;
                        s.StackRate = s.Applied / age;
                    }
                }
            }

            if (r == Run) PlaceLooseStatus(r);

            // Category 9 is damage the game reports with any other source. Context sources can claim it, so it belongs
            // in the pool too, or claimed damage would be taken off "Other Sources" twice.
            double rest = CatSum[0] + CatSum[2] + CatSum[3] + CatSum[9] - weaponSum - ctxSum;
            // Statuses and freezes no source claimed sit on the same "Other Sources" row as unclaimed damage.
            double looseSum = 0;
            for (int k = 1; k < Names.StatusEnd; k++) looseSum += Math.Max(0, Loose[k]);
            if (rest > 1 || looseSum >= 1 || LooseFrozen > 0)
            {
                if (untracked == null) untracked = Add("Other Sources", Kind.Untracked, new Color(0.65f, 0.55f, 0.8f));
                float age = Math.Max(1f, Clock - untracked.First);
                if (rest > 1) { untracked.Total = rest; untracked.Dps = rest / age; }
                for (int k = 1; k < Names.StatusEnd; k++) untracked.Status[k] = Math.Max(0, Loose[k]);
                untracked.Stacks = looseSum;
                untracked.Frozen = LooseFrozen;
                untracked.StackRate = untracked.Applied / age;
            }
        }

        private static void Snapshot(Run r)
        {
            Refresh(r);
            int d = 0;
            try { if (Rsm != null) d = Rsm.CurrentStageIndex; } catch (Exception) { }
            if (d != depth)
            {
                depth = d;
                Event("stage", "Stage " + (d + 1));
            }
            var cum = new double[r.Sources.Count];
            for (int i = 0; i < cum.Length; i++) cum[i] = r.Sources[i].Total;
            if (r.Mission == null && Clock > 1f) ReadRunInfo(r);
            ReadWallet(out int gold, out int nitra);
            r.Samples.Add(new Sample { T = Clock, Depth = d, Threat = CurThreat, Hp = hpFrac, Gold = gold, Nitra = nitra, Cum = cum, Stat = (double[])r.StatusGlobal.Clone() });
        }

        public static int Depth => depth;

        private static void Calibrate(Run r)
        {
            Refresh(r);
            var sb = new System.Text.StringBuilder("Calibration t=").Append(Clock.ToString("0")).Append(" total=").Append(Fmt.Num(r.Total));
            sb.Append(" proj=").Append(Fmt.Num(CatSum[0])).Append(" dot=").Append(Fmt.Num(CatSum[1]));
            sb.Append(" expl=").Append(Fmt.Num(CatSum[2])).Append(" gz=").Append(Fmt.Num(CatSum[3]));
            int stage = -1;
            try { if (Rsm != null) stage = Rsm.GetRawStageIndex(); } catch (Exception) { }
            sb.Append(" meleeCalls=").Append(meleeCalls).Append(" ctxDamage=").Append(Fmt.Num(ctxSum)).Append(" zones=").Append(ZoneOwner.Count).Append(" projectiles=").Append(ProjOwner.Count);
            if (r.Rolls > 0) sb.Append(" crit=").Append((r.Crits * 100.0 / r.Rolls).ToString("0.0")).Append("% avgChance=").Append((r.ChanceSum * 100.0 / r.Rolls).ToString("0.0"));
            sb.Append(" stage=").Append(depth).Append(" rawStage=").Append(stage).Append(" threat=").Append(CurThreat).Append('/').Append(r.MaxThreat);
            foreach (var s in r.Sources)
            {
                if (s.Kind == Kind.Artifact || s.Kind == Kind.Direct)
                    sb.Append(" | [").Append(s.Name).Append("] total=").Append(Fmt.Num(s.Total)).Append(" dps=").Append(Fmt.Num(s.Dps)).Append(" statuses=").Append(Fmt.Num(s.Stacks));
                if (s.Kind != Kind.Weapon) continue;
                float time = 0;
                double dps = 0;
                foreach (var h in s.Live) { try { time = Math.Max(time, h.TrackedTime); dps += h.TrackedDPS; } catch (Exception) { } }
                sb.Append(" | ").Append(s.Name).Append(" total=").Append(Fmt.Num(s.Total)).Append(" gameDps=").Append(Fmt.Num(dps))
                  .Append(" gameTime=").Append(time.ToString("0")).Append(" ourDps=").Append(Fmt.Num(s.Total / Math.Max(1f, Clock - s.First)));
            }
            sb.Append(" | zoneDamageCredits=").Append(zoneCredit).Append(" projectileDamageCredits=").Append(projCredit);
            // Damage by type according to the ledger, against what the per source split adds up to.
            for (int t = 0; t < 6; t++)
            {
                double led = Cat[0, t] + Cat[2, t] + Cat[3, t] + Cat[9, t], mine = 0;
                foreach (var s in r.Sources) if (s.Kind != Kind.Dot) mine += s.Dmg[t];
                mine -= HazLedger[t] + EnvOnly[t];   // hazards from the ledger and environment hits are not in the ledger total compared here
                if (led > 0 || mine > 0) sb.Append(" | typeCheck ").Append(Names.Damage[t]).Append(" ledger=").Append(Fmt.Num(led)).Append(" sources=").Append(Fmt.Num(mine));
            }
            sb.Append(" | spread=").Append(Fmt.Num(r.Spread[4])).Append('/').Append(Fmt.Num(r.Spread[5])).Append(" noSource=").Append(Fmt.Num(Loose[1] + Loose[2] + Loose[3] + Loose[4] + Loose[5])).Append(" frozen=").Append(Fmt.Num(r.Frozen));
            foreach (var s in r.Sources)
            {
                if (s.Kind != Kind.Weapon || s.Stacks <= 0) continue;
                double ours = 0;
                for (int k = 1; k < Names.StatusEnd; k++) ours += s.Status[k];
                sb.Append(" | statusCheck ").Append(s.Name).Append(" game=").Append(Fmt.Num(s.Stacks)).Append(" typed=").Append(Fmt.Num(ours));
            }
            Plugin.L.LogInfo(sb.ToString());
            LogHooks("Hook counts");
            Plugin.L.LogInfo(Perf.Report());
            var errors = Guard.Report();
            if (errors.Length > 0) Plugin.L.LogInfo(errors);
        }

        private static void LogHooks(string label)
        {
            var sb = new System.Text.StringBuilder(label).Append(':');
            var never = new System.Text.StringBuilder();
            for (int i = 0; i < Hits.Length; i++)
            {
                string n = ((Hk)i).ToString();
                sb.Append(' ').Append(n).Append('=').Append(Hits[i]);
                if (Hits[i] == 0) never.Append(' ').Append(n);
            }
            Plugin.L.LogInfo(sb.ToString());
            if (never.Length > 0 && label.StartsWith("Run end")) Plugin.L.LogInfo("Not seen yet this session (may just need the item or situation):" + never);
        }
    }
}
