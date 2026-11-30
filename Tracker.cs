// Author: Turtle-12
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
        public static RunStateManager Rsm;
        public static float Clock;
        public static bool RollSuper, Boscoing;
        public static SourceRec Ctx; // the non weapon source whose code is running right now, if any
        public static WeaponHandler StatusCtx;
        public static bool StatusOther;       // true inside ApplyOtherStatusEffects, the extra statuses a build adds to hits
        public static int SpreadDepth;        // above zero while a status is jumping to nearby enemies
        private static readonly double[] Loose = new double[7];   // applications with no known source, logged only

        // Counts how often each hook ran, so the log shows which ones never fire in a given run.
        public enum Hk { Bonk, Mine, Collision, ShieldBelt, DodgeZone, DamageZone, StatusOnDamage, Shrapnel, Volley, ZoneInit, ZoneTick, ProjFired, ProjHit, StatusCtx, BoscoEquip, ArtifactEquipped, Spread, Freeze }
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
        private static readonly SourceRec[] Dot = new SourceRec[6], Haz = new SourceRec[10];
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

        private static void Start()
        {
            Run = new Run { Id = DateTime.Now.ToString("yyyyMMdd-HHmmss"), Start = DateTime.Now };
            Array.Clear(Cat, 0, Cat.Length);
            Array.Clear(CatSum, 0, CatSum.Length);
            Array.Clear(Dot, 0, Dot.Length);
            Array.Clear(Haz, 0, Haz.Length);
            Array.Clear(Loose, 0, Loose.Length);
            SpreadDepth = 0;
            bossPtr = IntPtr.Zero;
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
            Ignored.Clear();
            meleeSrc = null;
            Perf.Note("run start");
            Clock = 0f;
            nextSample = 0f;
            nextCalib = 30f;
            depth = -1;
            rollsLogged = 0;
        }

        private static void Finish()
        {
            var r = Run;
            Run = null;
            Refresh(r);
            MergeSplits(r);
            r.Duration = Clock;
            if (Settings.DebugLog.Value)
            {
                LogHooks("Run end hook counts");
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
            Clock += dt;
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
            if (s == 1) Bump(ref Dot[t], Names.Damage[t] + " DoT", Kind.Dot, t, Names.DamageColor[t], d);
            else if (s >= 4 && s <= 8) Bump(ref Haz[s], Names.Hazard[s], Kind.Hazard, -1, new Color(0.7f, 0.7f, 0.7f), d);
            else if (Ctx != null)
            {
                Ctx.Total += d;
                Ctx.Dmg[t] += d;   // the ledger knows the real type, so artifacts split exactly
                ctxSum += d;
            }
        }

        // ---- non weapon sources (melee, artifacts, class artifacts) ---------------------------
        // The game does not say who dealt damage. A hook enters a source before the game code that deals
        // it and leaves afterwards, and damage reported in between is credited to that source. Ground
        // zones and projectiles an artifact creates are remembered so their later damage is too.

        private static SourceRec CtxSource(string name, Kind kind, int type)
        {
            if (Run == null) return null;
            if (!CtxByName.TryGetValue(name, out var s))
            {
                s = Add(name, kind, type >= 0 ? Names.DamageColor[type] : new Color(0.7f, 0.6f, 0.85f), type);
                CtxByName[name] = s;
                if (Settings.DebugLog.Value) Plugin.L.LogInfo("Source hooked: " + name + " (" + kind + ")");
            }
            return s;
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

        private static IntPtr driverCheckedFor;
        private static bool driver;

        public static bool IsDriver(Player p)
        {
            if (p.Pointer != driverCheckedFor)
            {
                driverCheckedFor = p.Pointer;
                try { driver = p.GetComponent<DriverPlayerMovement>() != null; } catch (Exception) { driver = false; }
            }
            return driver;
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

        public static void Threat(int level)
        {
            var r = Run;
            if (r != null && level > r.MaxThreat) { r.MaxThreat = level; Event("threat", "Threat " + level); }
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
                    Event("weapon", "New weapon: " + name);
                }
                s.Live.Add(h);
                ByPtr[h.Pointer] = s;
                return s;
            }
            catch (Exception) { return null; }
        }

        public static void WeaponGone(WeaponHandler h)
        {
            if (Ignored.Count > 0) Ignored.Remove(h.Pointer); // the address can be reused by a later handler
            if (!ByPtr.TryGetValue(h.Pointer, out var s)) return;
            try
            {
                s.DeadTotal += h.TrackedTotalDamage;
                s.DeadStacks += h.TrackedStatusEffectStacks;
                s.DeadTime = Math.Max(s.DeadTime, h.TrackedTime);
            }
            catch (Exception) { }
            s.Live.Remove(h);
            ByPtr.Remove(h.Pointer);
        }

        public static void WeaponRoll(WeaponHandler h, bool crit)
        {
            var s = Weapon(h);
            if (s == null) return;
            s.Hits++;
            if (crit) { s.Crits++; if (RollSuper) s.Supers++; }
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

        // A status is credited only when the code that applied it is known: a weapon's own apply method, or an
        // artifact whose damage type can produce that status. Anything else, such as a status jumping from one
        // enemy to its neighbors or one applied by game code we do not hook, is not given to a source. Guessing
        // from the nearest weapon is what used to credit corrode to a fire belt.
        public static void StatusApplied(int type, int stacks)
        {
            var r = Run;
            if (r == null || type == 0) return;
            if (type == 6) return; // frozen is counted when an enemy really freezes, see FreezeStarted
            if (type == 1)
            {
                // Cold reports raw stack numbers that are not comparable to other statuses, so count each application once.
                if (slowLogged < 6 && Settings.DebugLog.Value) { slowLogged++; Plugin.L.LogInfo("Status " + Names.Status[type] + " raw=" + stacks); }
                stacks = 1;
            }
            if (SpreadDepth > 0) { r.Spread[type] += stacks; return; }
            // Weapon() and not a plain lookup: a weapon whose first act is applying a status is registered here.
            SourceRec s = StatusCtx != null ? Weapon(StatusCtx) : null;
            if (s != null)
            {
                r.StatusGlobal[type] += stacks;
                s.Status[type] += stacks;
                int k = type * 2 + (StatusOther ? 1 : 0);
                if (!StatusSeen[k] && Settings.DebugLog.Value)
                {
                    StatusSeen[k] = true;
                    Plugin.L.LogInfo("Status " + Names.Status[type] + " first applied through " + (StatusOther ? "ApplyOtherStatusEffects" : "ApplyStatusEffects") + " by " + s.Name);
                }
            }
            else if (Ctx != null && (Ctx.Type < 0 || Names.StatusType[type] == Ctx.Type))
            {
                r.StatusGlobal[type] += stacks;
                Ctx.Status[type] += stacks;
            }
            else
            {
                r.StatusGlobal[type] += stacks;
                Loose[type] += stacks;
                if (Ctx != null && FirstTime("mismatch", Ctx.Name, Names.Status[type]))
                    Plugin.L.LogInfo("Status " + Names.Status[type] + " arrived inside " + Ctx.Name + " (" + (Ctx.Type >= 0 ? Names.Damage[Ctx.Type] : "any") + ") and was not credited to it");
            }
        }

        // The game counts every status a weapon applies (TrackedStatusEffectStacks), including ones applied by code we do
        // not hook, such as the fire trail from a Fist Bomb overclock. Those arrive with no known source. When a weapon's own
        // count is ahead of what was placed on it, the gap comes out of the unplaced pool for the status its damage type
        // applies. Cold is left out: the game counts cold in raw stack units and the mod counts applications.
        private static void PlaceLooseStatus(Run r)
        {
            for (int i = 0; i < r.Sources.Count; i++)
            {
                var s = r.Sources[i];
                if (s.Kind != Kind.Weapon) continue;
                int st = StatusOf(s.Type);
                if (st <= 1 || Loose[st] < 1) continue;
                double placed = 0;
                for (int k = 1; k < Names.StatusEnd; k++) placed += s.Status[k];
                double gap = s.Stacks - placed;
                if (gap < 1) continue;
                double take = Math.Min(gap, Loose[st]);
                s.Status[st] += take;
                Loose[st] -= take;
                if (FirstTime("placed", s.Name, Names.Status[st]))
                    Plugin.L.LogInfo("Status " + Names.Status[st] + " with no known source placed on " + s.Name + " from the game's own count (" + Fmt.Num(take) + " so far)");
            }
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
            else if (Ctx != null) Ctx.Frozen++;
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

        // Boss tracking for the milestones: remember who spawned, then notice when it dies.
        private static IntPtr bossPtr;

        public static void BossSpawnedBy(Il2CppInterop.Runtime.InteropTypes.Il2CppObjectBase o)
        {
            if (o == null || Run == null) return;
            var en = o.TryCast<EnemySpawnArgs>()?.Enemy ?? o.TryCast<Enemy>();
            if (en == null) return;
            bossPtr = en.Pointer;
            Hooks.EnsureEnemyDeath();
        }

        public static void EnemyDied(EnemyDeathArgs a)
        {
            if (bossPtr == IntPtr.Zero) return;
            var en = a.Enemy;
            if (en == null || en.Pointer != bossPtr) return;
            bossPtr = IntPtr.Zero;
            Event("boss", "Boss killed");
        }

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

        public static void WeaponStatus(WeaponHandler h) => Weapon(h);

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
                            var h = s.Live[j];
                            t += h.TrackedTotalDamage;
                            d += h.TrackedDPS;
                            st += h.TrackedStatusEffectStacks;
                            time = Math.Max(time, h.TrackedTime);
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
                                if (s.Type >= 0) Event("damagetype", s.Name + ": " + Names.Damage[s.Type] + " to " + Names.Damage[ty]);
                                s.Type = ty;
                                s.Color = Names.DamageColor[ty];
                            }
                        }
                        catch (Exception) { }
                    }
                    // Typed split: what the weapon dealt since the last refresh goes to the type it has now. A weapon that
                    // swaps type (carrier drone) ends up as a mix, a fixed one stays one color. The game's TrackDamage was
                    // tried for this and only fired for explosion weapons, so most weapons read as untyped.
                    if (s.Type >= 0 && s.Type < 6)
                    {
                        double delta = t - s.TypedTotal;
                        if (delta > 0) s.Dmg[s.Type] += delta;
                        s.TypedTotal = t;
                    }
                    s.Total = t;
                    s.Dps = d;
                    s.Stacks = st;
                    s.StackRate = time > 1f ? st / time : 0;
                    weaponSum += t;
                }
                else if (s.Kind != Kind.Untracked)
                {
                    float age = Math.Max(1f, Clock - s.First);
                    s.Dps = s.Total / age;
                    if (s.Kind == Kind.Dot && s.Type >= 0) s.Dmg[s.Type] = s.Total;
                    if (s.Kind == Kind.Artifact || s.Kind == Kind.Direct)
                    {
                        double known = 0;
                        for (int k = 1; k < Names.StatusEnd; k++) known += s.Status[k];
                        s.Stacks = known;
                        s.StackRate = known / age;
                    }
                }
            }

            if (r == Run) PlaceLooseStatus(r);

            // Category 9 is damage the game reports with any other source. Context sources can claim it, so it belongs
            // in the pool too, or claimed damage would be taken off "Other sources" twice.
            double rest = CatSum[0] + CatSum[2] + CatSum[3] + CatSum[9] - weaponSum - ctxSum;
            if (rest > 1)
            {
                if (untracked == null) untracked = Add("Other sources", Kind.Untracked, new Color(0.65f, 0.55f, 0.8f));
                untracked.Total = rest;
                untracked.Dps = rest / Math.Max(1f, Clock - untracked.First);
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
            r.Samples.Add(new Sample { T = Clock, Depth = d, Threat = r.MaxThreat, Cum = cum, Stat = (double[])r.StatusGlobal.Clone() });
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
            sb.Append(" stage=").Append(depth).Append(" rawStage=").Append(stage);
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
                foreach (var s in r.Sources) if (s.Kind != Kind.Dot && s.Kind != Kind.Hazard) mine += s.Dmg[t];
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
