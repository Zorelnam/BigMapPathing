using System;
using System.Collections.Generic;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;
using Verse.AI.Group;

namespace BigMapPathing;

/// <summary>
/// v0.38 herd simulation (off by default). Off-screen wild animals of the same kind standing close
/// together form a herd: one leader is simulated normally, the others (followers) stand still and skip
/// their per-tick work and their job decisions. Their needs, age and health still advance, in bigger
/// steps (every <see cref="FollowerInterval"/> ticks, with the right amount of time).
///
/// A follower turns back into a normal animal at once when anything touches it or its herd: it comes
/// near the screen, gets selected, hurt, designated (hunt, tame...), targeted by any job (a hunter, a
/// predator, a colonist), goes into a mental state, gets hungry or tired, or its leader dies, leaves or
/// wanders off. Herds are rebuilt every 250 ticks per map; animals near any pawn that isn't a calm wild
/// animal (colonists, tame animals, visitors, raiders, hunting predators, manhunters) never join one.
/// Nothing is saved: after a load every animal starts as a normal animal.
/// </summary>
public static class HerdLod
{
    public const int FollowerInterval = 600;
    private const int RebuildInterval = 250, WakeCheckInterval = 30, ScreenMargin = 15;
    private static int MaxFollowers => Math.Max(2, S.herdMaxSize - 1);

    public static long FollowerTicks, Releases, HerdsFormed, WildJobsStarted;
    public static int LiveFollowers => leaderOf.Count;
    public static int OffTickList => off.Count;

    // v0.39: followers are taken off the game's tick list, so the game does not call them at all (each call
    // through Pawn.Tick and every mod's patch on it cost ~2 us even when we skipped the work). We drive them
    // from MapPostTick instead: wake check every 30 ticks, comps/rare tick on their 250 beat, health if hurt,
    // and the interval update (needs, age...) every FollowerInterval ticks with the real elapsed time.
    // off = pawns we deregistered; lastInterval = tick of their last interval update.
    private static readonly HashSet<Pawn> off = new();
    private static readonly Dictionary<Pawn, int> lastInterval = new();
    private static readonly List<Pawn> driveBuf = new();
    private static AccessTools.FieldRef<Thing, int>? tickDeltaRef;
    private static Action<Thing, int>? tickInterval;

    // follower -> leader, leader -> followers
    private static readonly Dictionary<Pawn, Pawn> leaderOf = new();
    private static readonly Dictionary<Pawn, List<Pawn>> herdOf = new();
    private static Game? game;

    private static BigMapPathingSettings S => BigMapPathingMod.Settings;

    // v0.49 resting loners: calm wild animals that are standing or lying still and are in no herd are taken off the
    // tick list for LonerNap ticks; then they come back with the missed time pending (one interval update catches up
    // needs, age, health and job expiry) and are paused again a few ticks later if they are still resting.
    private const int LonerNap = 600, LonerRecheck = 5;
    private static readonly Dictionary<Pawn, int> napUntil = new();
    private static readonly Dictionary<Pawn, int> napRecheck = new();
    private static readonly List<Pawn> napBuf = new();
    public static long LonerNaps;
    public static int LonersNow => napUntil.Count;
    private static bool Active => S.herdLod || S.lonerLod;

    public static bool Any => leaderOf.Count != 0 || napUntil.Count != 0;
    public static List<Pawn>? FollowersOf(Pawn leader) => herdOf.Count != 0 && herdOf.TryGetValue(leader, out var h) ? h : null;
    public static bool IsFollower(Pawn p) => leaderOf.Count != 0 && leaderOf.ContainsKey(p);

    // ---------------- herd forming (Map.MapPostTick) ----------------
    private static readonly List<Pawn> candidates = new();
    private static readonly List<IntVec3> busy = new();
    private static readonly HashSet<Pawn> assigned = new();
    private static readonly Dictionary<int, List<Pawn>> buckets = new(); // bugcheck: ok R1 grid cell numbers, rebuilt every time
    private static readonly List<List<Pawn>> bucketPool = new();

    public static void MapTick(Map map)
    {
        if (!ReferenceEquals(game, Current.Game)) { leaderOf.Clear(); herdOf.Clear(); off.Clear(); lastInterval.Clear(); napUntil.Clear(); napRecheck.Clear(); mateOf.Clear(); game = Current.Game; }
        if (!Active || !HooksOk) { if (leaderOf.Count != 0 || off.Count != 0) ReleaseAll(); return; } // no herds without the wake-up hooks
        if (!(S.herdLod && SelfChecks.Herds.Active) && herdOf.Count != 0) { var ls = new List<Pawn>(herdOf.Keys); foreach (Pawn l in ls) ReleaseHerdOfLeader(l, count: true); }
        if (!S.lonerLod && napUntil.Count != 0) { napBuf.Clear(); napBuf.AddRange(napUntil.Keys); foreach (Pawn p in napBuf) WakeLoner(p); napBuf.Clear(); }
        if (off.Count != 0) Drive(map);
        if (napRecheck.Count != 0) Renap(map);
        if ((Find.TickManager.TicksGame + map.uniqueID * 37) % RebuildInterval != 0) return;
        Rebuild(map);
        SyncTickList(map);
        PruneMates(Find.TickManager.TicksGame);
    }

    // ---------------- tick list ----------------
    private static bool CanTakeOff => tickDeltaRef != null && tickInterval != null;

    private static void TakeOff(Pawn f, int now)
    {
        if (!CanTakeOff || !f.Spawned || f.Destroyed || !off.Add(f)) return;
        if (WanderJump.Any) WanderJump.Remove(f); // v0.47.1: a follower mid-trip stays where it is (its arrival would start a job and wake the herd)
        // A follower that was eating stops (and frees the food it reserved); it eats when its leader does.
        if (f.CurJobDef == JobDefOf.Ingest)
        {
            try { f.jobs.EndCurrentJob(JobCondition.InterruptForced, startNewJob: false); } catch { }
        }
        Find.TickManager.DeRegisterAllTickabilityFor(f);
        lastInterval[f] = now - tickDeltaRef!(f); // time it had already gathered towards its next interval update
        tickDeltaRef!(f) = 0;
    }

    private static void PutBack(Pawn f)
    {
        if (!off.Remove(f)) return;
        int pending = lastInterval.TryGetValue(f, out int t) ? Find.TickManager.TicksGame - t : 0;
        lastInterval.Remove(f);
        if (f.Destroyed || !f.Spawned) return; // despawning deregisters it anyway; spawning registers it again
        tickDeltaRef!(f) = Math.Max(0, pending); // its next normal tick does the interval update with the time it missed
        if (pending > 60) Beats.Mark(f); // v1.0.27 (audit D1): that one update also runs the need/hediff-giver beats it missed
        Find.TickManager.RegisterAllTickabilityFor(f);
        if (WanderJump.Stalled(f)) WanderJump.Resume(f); // v1.0.27 (audit D4): a teleported follower lost its wander path
    }

    // After a rebuild: followers go off the tick list, everything else we took off goes back.
    private static void SyncTickList(Map map)
    {
        int now = Find.TickManager.TicksGame;
        driveBuf.Clear(); driveBuf.AddRange(off);
        foreach (Pawn p in driveBuf) if (!leaderOf.ContainsKey(p) && !napUntil.ContainsKey(p)) PutBack(p);
        foreach (Pawn f in leaderOf.Keys) if (f.MapHeld == map) TakeOff(f, now);
        driveBuf.Clear();
    }

    // v0.43: followers are driven per herd, not per animal. Every 30 ticks one wake check for the whole herd
    // (leader state, screen near the leader, followers still together); every 600 ticks the followers age (the
    // game's own cheap update for frozen pawns), get the leader's needs (hunger, rest... they eat and sleep when
    // the leader does) and, only if they have any illness or condition, a health update. No comps, no rare tick,
    // no per-follower checks: everything that touches a follower (damage, selection, designations, jobs
    // targeting it, despawning) wakes its herd through the hooks.
    private static readonly List<Pawn> leaderBuf = new();
    private static void Drive(Map map)
    {
        int now = Find.TickManager.TicksGame;
        leaderBuf.Clear();
        foreach (Pawn leader in herdOf.Keys) if (leader.MapHeld == map || !leader.Spawned) leaderBuf.Add(leader);
        for (int i = 0; i < leaderBuf.Count; i++)
        {
            Pawn leader = leaderBuf[i];
            if (!herdOf.TryGetValue(leader, out var herd)) continue;
            int beat = now + leader.thingIDNumber;
            if (beat % WakeCheckInterval == 0 && HerdShouldWake(leader, herd)) { ReleaseHerdOfLeader(leader, count: true); continue; }
            if (beat % FollowerInterval == 0) UpdateFollowers(leader, herd, now);
        }
        leaderBuf.Clear();
        if (napUntil.Count == 0) return;
        napBuf.Clear();
        foreach (var kv in napUntil)
        {
            Pawn p = kv.Key;
            if (p.MapHeld != map && p.Spawned) continue;
            if (now >= kv.Value || ((now + p.thingIDNumber) % WakeCheckInterval == 0 && LonerShouldWake(p))) napBuf.Add(p);
        }
        foreach (Pawn p in napBuf)
        {
            bool due = napUntil.TryGetValue(p, out int until) && now >= until;
            WakeLoner(p);
            if (due && S.lonerLod && p.Spawned) napRecheck[p] = now + LonerRecheck; // pause again soon if it is still resting
        }
        napBuf.Clear();
    }

    private static bool HerdShouldWake(Pawn leader, List<Pawn> herd)
    {
        if (!(S.herdLod && SelfChecks.Herds.Active) || leader.Destroyed || !leader.Spawned || leader.Dead || leader.Downed || leader.InMentalState || leader.Faction != null) return true;
        Map map = leader.Map;
        int r = Math.Max(3, S.herdRadius), r2 = 4 * r * r;
        if (WildlifeLod.IsNearScreen(map, leader.Position, ScreenMargin + 2 * r)) return true;
        IntVec3 lp = leader.Position;
        for (int i = 0; i < herd.Count; i++)
        {
            Pawn f = herd[i];
            if (f.Destroyed || !f.Spawned || f.Map != map || f.Dead || f.Faction != null || f.Downed || f.InMentalState) return true; // v1.0.27: audit D10
            int dx = f.Position.x - lp.x, dz = f.Position.z - lp.z;
            if (dx * dx + dz * dz > r2) return true; // the leader walked off: the herd wakes and follows normally
        }
        return false;
    }

    private static void UpdateFollowers(Pawn leader, List<Pawn> herd, int now)
    {
        for (int i = 0; i < herd.Count; i++)
        {
            Pawn f = herd[i];
            if (!off.Contains(f) || !lastInterval.TryGetValue(f, out int last)) continue;
            int delta = now - last;
            if (delta <= 0) continue;
            lastInterval[f] = now;
            try
            {
                f.TickMothballed(delta); // age (and its effects), records
                CopyNeeds(leader, f);
                f.health.HealthTickInterval(delta); // pregnancy, illness, and (v1.0.27, audit D12) hediff givers: cold, heat
                Beats.CatchUp(f, delta, needs: false, suspended: false); // the giver beats one call doesn't count (needs are copied)
                FollowerTicks++;
            }
            catch (Exception e)
            {
                Log.ErrorOnce($"[BigMapPathing] Herd follower update failed for {f}, releasing the herd: {e.Message}", 77140442);
                ReleaseHerdOfLeader(leader, count: true);
                return;
            }
        }
    }

    private static void CopyNeeds(Pawn leader, Pawn f)
    {
        var mine = f.needs?.AllNeeds;
        if (mine == null || leader.needs == null) return;
        for (int i = 0; i < mine.Count; i++)
        {
            Need n = mine[i];
            Need? l = leader.needs.TryGetNeed(n.def);
            if (l != null) n.CurLevelPercentage = l.CurLevelPercentage;
        }
    }

    private static bool RestingJob(Pawn p)
    {
        JobDef? j = p.CurJobDef;
        return j == JobDefOf.LayDown || j == JobDefOf.Wait_Wander || j == JobDefOf.Wait || j == JobDefOf.Wait_MaintainPosture;
    }

    private static bool LonerShouldWake(Pawn p)
    {
        if (!S.lonerLod || p.Destroyed || !p.Spawned || p.Dead || p.Downed || p.InMentalState || p.Faction != null) return true;
        if (NearScreen(p) || Find.Selector.IsSelected(p)) return true;
        if (p.Map.designationManager.DesignationOn(p) != null) return true;
        var hs = p.health.hediffSet;
        return hs.hediffs.Count != 0 && hs.BleedRateTotal > 0f;
    }

    private static void Nap(Pawn p, int now)
    {
        if (off.Contains(p) || leaderOf.ContainsKey(p) || herdOf.ContainsKey(p)) return;
        TakeOff(p, now);
        if (!off.Contains(p)) return;
        napUntil[p] = now + LonerNap;
        LonerNaps++;
    }

    private static void WakeLoner(Pawn p)
    {
        if (!napUntil.Remove(p)) return;
        napRecheck.Remove(p);
        PutBack(p);
    }

    // A loner whose nap just ended gets a few normal ticks (its catch-up update runs, its job may end), then pauses again if still resting.
    private static void Renap(Map map)
    {
        int now = Find.TickManager.TicksGame;
        napBuf.Clear();
        foreach (var kv in napRecheck) if (now >= kv.Value && (kv.Key.MapHeld == map || !kv.Key.Spawned)) napBuf.Add(kv.Key);
        foreach (Pawn p in napBuf)
        {
            napRecheck.Remove(p);
            if (S.lonerLod && p.Spawned && p.Map == map && IsCalmWild(p) && RestingJob(p) && Eligible(p, map) && !NearBusy(p, map)) Nap(p, now);
        }
        napBuf.Clear();
    }

    private static bool NearBusy(Pawn p, Map map)
    {
        int wake = Math.Max(10, S.herdWakeRange), wake2 = wake * wake;
        IntVec3 a = p.Position;
        foreach (Pawn o in map.mapPawns.AllPawnsSpawned)
        {
            if (o == p || IsCalmWild(o)) continue;
            int dx = o.Position.x - a.x, dz = o.Position.z - a.z;
            if (dx * dx + dz * dz <= wake2) return true;
        }
        return false;
    }

    private static void Rebuild(Map map)
    {
        // Release this map's herds; the ones that still qualify are formed again right away.
        var toRelease = new List<Pawn>();
        foreach (var kv in herdOf) if (kv.Key.MapHeld == map || !kv.Key.Spawned) toRelease.Add(kv.Key);
        foreach (Pawn leader in toRelease) ReleaseHerdOfLeader(leader, count: false, putBack: false); // SyncTickList puts back the ones not re-formed

        candidates.Clear(); busy.Clear();
        foreach (Pawn p in map.mapPawns.AllPawnsSpawned)
        {
            if (IsCalmWild(p)) { if (!napUntil.ContainsKey(p) && Eligible(p, map)) candidates.Add(p); }
            else busy.Add(p.Position);
        }
        if (candidates.Count == 0) return; // v0.56.1: a single candidate can still nap as a loner

        int wake = Math.Max(10, S.herdWakeRange), wake2 = wake * wake;
        // drop candidates near anything that isn't a calm wild animal
        if (busy.Count > 0)
        {
            candidates.RemoveAll(c =>
            {
                IntVec3 a = c.Position;
                for (int i = 0; i < busy.Count; i++)
                {
                    int dx = busy[i].x - a.x, dz = busy[i].z - a.z;
                    if (dx * dx + dz * dz <= wake2) return true;
                }
                return false;
            });
        }
        if (!(S.herdLod && SelfChecks.Herds.Active)) { NapLoners(map); return; }
        if (candidates.Count < 2) { NapLoners(map); return; }

        int r = Math.Max(3, S.herdRadius), r2 = r * r;
        foreach (var l in buckets.Values) { l.Clear(); bucketPool.Add(l); }
        buckets.Clear();
        int cols = map.Size.x / r + 1;
        foreach (Pawn c in candidates)
        {
            int key = (c.Position.z / r) * cols + c.Position.x / r;
            if (!buckets.TryGetValue(key, out var l))
            {
                if (bucketPool.Count > 0) { l = bucketPool[bucketPool.Count - 1]; bucketPool.RemoveAt(bucketPool.Count - 1); }
                else l = new List<Pawn>();
                buckets[key] = l;
            }
            l.Add(c);
        }
        candidates.Sort((a, b) => a.thingIDNumber.CompareTo(b.thingIDNumber));
        assigned.Clear();
        foreach (Pawn lead in candidates)
        {
            if (assigned.Contains(lead)) continue;
            assigned.Add(lead);
            List<Pawn>? herd = null;
            int bx = lead.Position.x / r, bz = lead.Position.z / r;
            for (int dz = -1; dz <= 1 && (herd == null || herd.Count < MaxFollowers); dz++)
                for (int dx = -1; dx <= 1 && (herd == null || herd.Count < MaxFollowers); dx++)
                {
                    int x = bx + dx, z = bz + dz;
                    if (x < 0 || z < 0 || !buckets.TryGetValue(z * cols + x, out var l)) continue;
                    foreach (Pawn f in l)
                    {
                        if (assigned.Contains(f) || !SameHerd(lead, f)) continue;
                        int ddx = f.Position.x - lead.Position.x, ddz = f.Position.z - lead.Position.z;
                        if (ddx * ddx + ddz * ddz > r2) continue;
                        herd ??= new List<Pawn>();
                        herd.Add(f);
                        assigned.Add(f);
                        if (herd.Count >= MaxFollowers) break;
                    }
                }
            if (herd == null) continue;
            herdOf[lead] = herd;
            foreach (Pawn f in herd) leaderOf[f] = lead;
            HerdsFormed++;
            if (S.starvingScanMemo && S.starvingScanShareHerd) RememberMates(lead, herd, Find.TickManager.TicksGame);
        }
        NapLoners(map);
    }

    // ---------------- herd-mates (v0.90) ----------------
    // Animals that were in the same herd stay "herd-mates" for a day after the herd breaks up (one group per species
    // in the herd). A starving herd-mate's empty whole-map food search is shared with the others (StarvingFoodScan).
    public sealed class MateGroup { public readonly List<Pawn> members = new(); public ThingDef? race; public int until; }
    public const int MateMemory = 60000;
    private static readonly Dictionary<Pawn, MateGroup> mateOf = new();
    private static readonly List<Pawn> mateBuf = new();
    public static int MateGroupsLive => mateOf.Count;

    private static void RememberMates(Pawn lead, List<Pawn> herd, int now)
    {
        mateBuf.Clear();
        mateBuf.Add(lead); mateBuf.AddRange(herd);
        for (int i = 0; i < mateBuf.Count; i++)
        {
            ThingDef race = mateBuf[i].def;
            bool firstOfRace = true;
            for (int j = 0; j < i; j++) if (mateBuf[j].def == race) { firstOfRace = false; break; }
            if (!firstOfRace) continue;
            int count = 0;
            foreach (Pawn m in mateBuf) if (m.def == race) count++;
            if (count < 2) continue;
            // the same animals already share a group: keep it, remember it a day longer
            MateGroup? g = mateOf.TryGetValue(mateBuf[i], out var old) ? old : null;
            bool same = g != null && g.race == race && g.members.Count == count;
            if (same) foreach (Pawn m in mateBuf) if (m.def == race && (!mateOf.TryGetValue(m, out var o) || o != g)) { same = false; break; }
            if (!same)
            {
                g = new MateGroup { race = race };
                foreach (Pawn m in mateBuf) if (m.def == race) { g.members.Add(m); mateOf[m] = g; }
            }
            g!.until = now + MateMemory;
        }
        mateBuf.Clear();
    }

    /// <summary>This animal's herd-mates of its own species (itself included), if it was in a herd within the last day.</summary>
    public static List<Pawn>? MatesOf(Pawn p, int now)
    {
        if (mateOf.Count == 0 || !mateOf.TryGetValue(p, out var g)) return null;
        if (g.race != p.def || (uint)(g.until - now) > (uint)MateMemory) return null; // expired (or a save from another time)
        return g.members;
    }

    private static void PruneMates(int now)
    {
        if (mateOf.Count == 0) return;
        mateBuf.Clear();
        foreach (var kv in mateOf) if (kv.Key.Destroyed || (uint)(kv.Value.until - now) > (uint)MateMemory) mateBuf.Add(kv.Key);
        foreach (Pawn p in mateBuf) mateOf.Remove(p);
        mateBuf.Clear();
    }

    // Candidates left alone (no herd, not leading one) that are resting take a nap.
    private static void NapLoners(Map map)
    {
        if (!S.lonerLod) return;
        int now = Find.TickManager.TicksGame;
        foreach (Pawn p in candidates)
            if (!leaderOf.ContainsKey(p) && !herdOf.ContainsKey(p) && RestingJob(p)) Nap(p, now);
    }

    // v0.47: optionally any calm wild animals of the same kind of eater (predator or not) and similar size can share a herd,
    // not only the same species: on a mixed-species map most animals have no same-species neighbour close by.
    private static bool SameHerd(Pawn lead, Pawn f)
    {
        if (f.def == lead.def) return true;
        if (!S.herdMixedSpecies) return false;
        var a = lead.RaceProps; var b = f.RaceProps;
        if (a.predator != b.predator) return false;
        float ra = a.baseBodySize, rb = b.baseBodySize;
        return ra > 0f && rb > 0f && Math.Max(ra, rb) / Math.Min(ra, rb) <= 3f;
    }

    /// <summary>A wild animal (no faction) that isn't fighting, fleeing, hunting or in a mental state.</summary>
    private static bool IsCalmWild(Pawn p)
    {
        if (p.Faction != null || p.RaceProps == null || !p.RaceProps.Animal) return false;
        if (p.InMentalState) return false;
        JobDef? j = p.CurJobDef;
        if (j == JobDefOf.PredatorHunt || j == JobDefOf.Flee || j == JobDefOf.FleeAndCower || j == JobDefOf.AttackMelee) return false;
        return true;
    }

    private static bool CalmJob(Pawn p)
    {
        JobDef? j = p.CurJobDef;
        // v0.43.1: grazing/eating and resting animals may join too (a follower shares the leader's needs)
        if (j == JobDefOf.LayDown || j == JobDefOf.Ingest) return true;
        if (j == null && off.Contains(p)) return true; // v1.0.27 (audit D11): a follower whose meal we ended has no job; it stays in its herd
        return j == JobDefOf.GotoWander || j == JobDefOf.Wait_Wander || j == JobDefOf.Wait || j == JobDefOf.Wait_MaintainPosture;
    }

    private static bool Eligible(Pawn p, Map map)
    {
        if (!p.Spawned || p.Dead || p.Downed || p.Flying || p.IsBurning()) return false;
        if (!CalmJob(p)) return false;
        if (NearScreen(p)) return false;
        if (Find.Selector.IsSelected(p)) return false;
        if (map.designationManager.DesignationOn(p) != null) return false;
        if (p.GetLord() != null) return false;
        var hs = p.health?.hediffSet;
        if (hs == null || (hs.hediffs.Count != 0 && (hs.BleedRateTotal > 0f || p.health.HasHediffsNeedingTend()))) return false;
        if (Starving(p)) return false; // v0.43.1: hungry animals may join (followers share the leader's needs)
        if (p.roping != null && p.roping.IsRoped) return false;
        return true;
    }

    private static bool Starving(Pawn p) => p.needs?.food != null && p.needs.food.CurLevelPercentage < 0.05f;

    private static bool NeedsLow(Pawn p)
    {
        var food = p.needs?.food;
        if (food != null && food.CurLevelPercentage < 0.35f) return true;
        var rest = p.needs?.rest;
        if (rest != null && rest.CurLevelPercentage < 0.3f) return true;
        return false;
    }

    private static bool NearScreen(Pawn p) => WildlifeLod.IsNearScreen(p.Map, p.Position, ScreenMargin);

    // ---------------- follower ticks (from WildlifeLod.Prefix on Pawn.Tick) ----------------

    /// <summary>True: the tick was handled (the follower stays frozen). False: it was released; tick normally.</summary>
    public static bool FollowerTick(Pawn p)
    {
        int now = Find.TickManager.TicksGame;
        if ((now + p.thingIDNumber) % WakeCheckInterval == 0 && ShouldWake(p))
        {
            ReleaseHerdOf(p);
            return false;
        }
        try
        {
            // Same beat as a full tick: comps and the rare tick run on the pawn's own 250-tick beat.
            if (p.IsHashIntervalTick(250))
            {
                var comps = p.AllComps;
                for (int i = 0; i < comps.Count; i++) comps[i].CompTick();
                if (p.Destroyed) return true;
                p.TickRare();
            }
            if (p.health.hediffSet.hediffs.Count != 0) p.health.HealthTick();
        }
        catch (Exception e)
        {
            Log.ErrorOnce($"[BigMapPathing] Herd follower tick failed for {p}, releasing it: {e.Message}", 77140440);
            ReleaseHerdOf(p);
            return false;
        }
        FollowerTicks++;
        return true;
    }

    private static bool ShouldWake(Pawn p)
    {
        if (!(S.herdLod && SelfChecks.Herds.Active) || !p.Spawned || p.Dead || p.Downed || p.InMentalState || p.Faction != null) return true;
        if (!leaderOf.TryGetValue(p, out Pawn leader)) return true;
        if (leader.Dead || !leader.Spawned || leader.Map != p.Map || leader.Downed || leader.InMentalState) return true;
        int r = Math.Max(3, S.herdRadius) * 2;
        int dx = leader.Position.x - p.Position.x, dz = leader.Position.z - p.Position.z;
        if (dx * dx + dz * dz > r * r) return true;
        if (NearScreen(p) || Find.Selector.IsSelected(p)) return true;
        if (p.Map.designationManager.DesignationOn(p) != null) return true;
        var hs = p.health.hediffSet;
        if (hs.hediffs.Count != 0 && hs.BleedRateTotal > 0f) return true;
        return NeedsLow(p);
    }

    // ---------------- releasing ----------------
    public static void ReleaseHerdOf(Pawn p)
    {
        if (leaderOf.TryGetValue(p, out Pawn leader)) ReleaseHerdOfLeader(leader, count: true);
        else if (herdOf.ContainsKey(p)) ReleaseHerdOfLeader(p, count: true);
    }

    private static void ReleaseHerdOfLeader(Pawn leader, bool count, bool putBack = true)
    {
        if (!herdOf.TryGetValue(leader, out var herd)) return;
        herdOf.Remove(leader);
        foreach (Pawn f in herd)
        {
            leaderOf.Remove(f);
            if (putBack) PutBack(f);
            if (count) Releases++;
            if (Verify.Sample()) CheckReleased(f);
        }
    }

    public static void ReleaseAll()
    {
        leaderOf.Clear();
        herdOf.Clear();
        driveBuf.Clear(); driveBuf.AddRange(off);
        foreach (Pawn p in driveBuf) PutBack(p);
        driveBuf.Clear();
        off.Clear(); lastInterval.Clear(); napUntil.Clear(); napRecheck.Clear();
    }

    // Paranoid mode: a released follower must be a normal, valid animal.
    private static void CheckReleased(Pawn f)
    {
        if (f.Destroyed || !f.Spawned) { Verify.Ok("herd release"); return; }
        string? problem = null;
        if (!f.Position.InBounds(f.Map)) problem = "out of bounds";
        else if (!f.Position.Walkable(f.Map)) problem = "standing on an unwalkable cell";
        else if (f.jobs == null) problem = "no job tracker";
        if (problem != null) Verify.Bad("herd release", $"{f} at {f.Position}: {problem}");
        else Verify.Ok("herd release");
    }

    // ---------------- hooks: anything touching a herd wakes it ----------------
    public static bool HooksOk;
    private static AccessTools.FieldRef<MentalStateHandler, Pawn>? mentalPawn;
    private static AccessTools.FieldRef<Pawn_JobTracker, Pawn>? jobsPawn;

    public static void Apply(Harmony h)
    {
        mentalPawn = AccessTools.FieldRefAccess<MentalStateHandler, Pawn>("pawn");
        jobsPawn = AccessTools.FieldRefAccess<Pawn_JobTracker, Pawn>("pawn");
        try
        {
            tickDeltaRef = AccessTools.FieldRefAccess<Thing, int>("tickDelta");
            tickInterval = AccessTools.MethodDelegate<Action<Thing, int>>(AccessTools.Method(typeof(Thing), "TickInterval", new[] { typeof(int) }), null, virtualCall: true);
        }
        catch (Exception e) { tickDeltaRef = null; tickInterval = null; Log.Warning($"[BigMapPathing] Herds: can't take followers off the tick list ({e.Message}); they stay on it."); }
        h.Patch(AccessTools.Method(typeof(Pawn_JobTracker), nameof(Pawn_JobTracker.StartJob)),
            postfix: new HarmonyMethod(typeof(HerdLod), nameof(StartJob_Postfix)));
        h.Patch(AccessTools.Method(typeof(Pawn_JobTracker), nameof(Pawn_JobTracker.JobTrackerTickInterval)),
            prefix: new HarmonyMethod(typeof(HerdLod), nameof(JobInterval_Prefix)));
        h.Patch(AccessTools.Method(typeof(Thing), nameof(Thing.TakeDamage)),
            postfix: new HarmonyMethod(typeof(HerdLod), nameof(Touched_Postfix)));
        h.Patch(AccessTools.Method(typeof(DesignationManager), nameof(DesignationManager.AddDesignation)),
            postfix: new HarmonyMethod(typeof(HerdLod), nameof(Designation_Postfix)));
        h.Patch(AccessTools.Method(typeof(Selector), nameof(Selector.Select)),
            postfix: new HarmonyMethod(typeof(HerdLod), nameof(Select_Postfix)));
        h.Patch(AccessTools.Method(typeof(MentalStateHandler), nameof(MentalStateHandler.TryStartMentalState)),
            postfix: new HarmonyMethod(typeof(HerdLod), nameof(Mental_Postfix)));
        h.Patch(AccessTools.Method(typeof(Pawn), nameof(Pawn.DeSpawn)),
            prefix: new HarmonyMethod(typeof(HerdLod), nameof(DeSpawn_Prefix)));
        HooksOk = true;
    }

    private static void Touch(Thing? t)
    {
        if (WanderJump.Any) WanderJump.Touch(t);
        if (t is Pawn p)
        {
            if (leaderOf.ContainsKey(p) || herdOf.ContainsKey(p)) ReleaseHerdOf(p);
            if (napUntil.ContainsKey(p)) WakeLoner(p);
            napRecheck.Remove(p);
        }
    }

    public static void StartJob_Postfix(Pawn_JobTracker __instance, Job newJob, bool __runOriginal)
    {
        if (newJob == null || !__runOriginal) return; // v1.0.19: a job start another mod blocked (e.g. a loop guard) started nothing
        if (BigMapPathingMod.Settings.profileDiag && jobsPawn != null) { Pawn w = jobsPawn(__instance); if (w != null && w.Faction == null && w.RaceProps.Animal) WildJobsStarted++; }
        if (WanderJump.Any && jobsPawn != null) { Pawn self = jobsPawn(__instance); if (self != null) WanderJump.JobChanged(self, newJob); }
        if (leaderOf.Count == 0 && napUntil.Count == 0 && !WanderJump.Any) return;
        Touch(newJob.targetA.Thing); Touch(newJob.targetB.Thing); Touch(newJob.targetC.Thing);
        if (jobsPawn != null) { Pawn self = jobsPawn(__instance); if (self != null) { if (leaderOf.ContainsKey(self)) ReleaseHerdOf(self); if (napUntil.ContainsKey(self)) WakeLoner(self); } }
    }

    // Followers make no job decisions (their job only resumes when the herd wakes).
    public static bool JobInterval_Prefix(Pawn_JobTracker __instance, bool __runOriginal)
    {
        if (!__runOriginal) return false;
        if (leaderOf.Count == 0 || jobsPawn == null) return true;
        return !leaderOf.ContainsKey(jobsPawn(__instance));
    }

    public static void Touched_Postfix(Thing __instance) { if (Any || WanderJump.Any) Touch(__instance); }
    public static void Designation_Postfix(Designation newDes) { if ((Any || WanderJump.Any) && newDes != null) Touch(newDes.target.Thing); }
    public static void Select_Postfix(object obj) { if (Any || WanderJump.Any) Touch(obj as Thing); }
    public static void Mental_Postfix(MentalStateHandler __instance, bool __result)
    {
        if (__result && (Any || WanderJump.Any) && mentalPawn != null) Touch(mentalPawn(__instance));
    }
    public static void DeSpawn_Prefix(Pawn __instance) { if (WanderJump.Any) WanderJump.Remove(__instance); if (leaderOf.Count != 0 || herdOf.Count != 0 || napUntil.Count != 0 || napRecheck.Count != 0) Touch(__instance); }
}
