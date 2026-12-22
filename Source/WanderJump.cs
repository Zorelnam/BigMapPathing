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
/// v0.41 off-screen wander trips in one jump (off by default). When an off-screen calm wild animal starts a
/// wander trip, no path is searched and it doesn't walk: it waits where it is for as long as the walk would
/// take (straight distance at the job's walking pace, with 1.25 for terrain), then appears at the destination and its job carries on as
/// if it had walked there. The game picks wander destinations inside the animal's reachable area, and the
/// trip is only skipped when the destination is reachable, so it never ends up somewhere it couldn't walk to.
/// If its herd has followers, they come along, keeping their places around the leader.
///
/// Anything that touches it mid-trip (the screen coming near, selection, damage, a designation, any job
/// targeting it, a mental state) places it at the matching point along the way, if that cell is standable
/// and reachable, otherwise at its start, and it walks the rest normally. If it starts another job mid-trip,
/// it simply stays where it was. Nothing is saved; after a load, any animal left waiting on a trip just
/// starts walking it.
/// </summary>
public static class WanderJump
{
    private const float TerrainFactor = 1.25f;
    private const int CheckInterval = 30, ScreenMargin = 15;
    private const float MaxJumpCells = 40f;

    private sealed class Trip { public Pawn pawn = null!; public Job job = null!; public int jobId; public IntVec3 start, dest; public PathEndMode peMode; public int startTick, arriveTick; }

    private static readonly Dictionary<Pawn, Trip> trips = new();
    private static readonly List<Trip> buf = new();
    private static AccessTools.FieldRef<Pawn_PathFollower, Pawn>? patherPawn;
    private static bool bypass;
    private static Game? game;
    private static bool healed;

    public static long Jumps, Interrupted, Abandoned, FollowersMoved;
    public static int Active => trips.Count;
    public static bool Any => trips.Count != 0;
    private static BigMapPathingSettings S => BigMapPathingMod.Settings;

    public static void Apply(Harmony h)
    {
        patherPawn = AccessTools.FieldRefAccess<Pawn_PathFollower, Pawn>("pawn");
        h.Patch(AccessTools.Method(typeof(Pawn_PathFollower), nameof(Pawn_PathFollower.StartPath)),
            prefix: new HarmonyMethod(typeof(WanderJump), nameof(StartPath_Prefix)));
    }

    // ---------------- starting a trip ----------------
    public static bool StartPath_Prefix(Pawn_PathFollower __instance, LocalTargetInfo dest, PathEndMode peMode, bool __runOriginal)
    {
        if (!__runOriginal) return false;
        // v0.94.4: another mod reroutes path starts (As Above So Below II, between levels): leave every trip to it
        if (bypass || !(S.wanderJump && SelfChecks.Wander.Active) || !HerdLod.HooksOk || patherPawn == null || Rewrites.StartPath) return true;
        Pawn p = patherPawn(__instance);
        if (p == null || p.Faction != null || !p.Spawned || !p.RaceProps.Animal) return true;
        if (HerdLod.Any && HerdLod.IsFollower(p)) return true; // followers don't travel on their own
        try
        {
            Job? job = p.CurJob;
            if (job == null || job.def != JobDefOf.GotoWander || job.exitMapOnArrival || dest.HasThing) return true;
            if (trips.ContainsKey(p)) Remove(p);
            Map map = p.Map;
            IntVec3 start = p.Position, cell = dest.Cell;
            if (!cell.IsValid || !cell.InBounds(map) || cell == start || !cell.Standable(map)) return true;
            if (p.Downed || p.Flying || p.InMentalState || p.IsBurning() || p.GetLord() != null) return true;
            if (p.roping != null && p.roping.IsRoped) return true;
            if (Near(map, start) || Near(map, cell) || Find.Selector.IsSelected(p) || map.designationManager.DesignationOn(p) != null) return true;
            if (!map.reachability.CanReach(start, cell, PathEndMode.OnCell, TraverseParms.For(p))) return true; // vanilla handles it
            float dist = (cell - start).LengthHorizontal;
            // v0.94.4: a wander trip is a short walk; a far destination means the walk isn't a straight line (True Levels
            // links levels that lie far apart on the map), so the straight-line wait would be wrong: let it walk
            if (dist > MaxJumpCells) return true;
            int now = Find.TickManager.TicksGame;
            int ticks = WalkTicks(p, job, cell - start);
            __instance.StopDead();
            trips[p] = new Trip { pawn = p, job = job, jobId = job.loadID, start = start, dest = cell, peMode = peMode, startTick = now, arriveTick = now + ticks };
            return false; // no path search, no walking
        }
        catch (Exception e)
        {
            Log.ErrorOnce($"[BigMapPathing] Wander jump setup failed for {p}: {e.Message}", 77140460);
            Remove(p);
            return true;
        }
    }

    /// <summary>v1.0.50: how long the walk takes, with the job's pace as in Pawn_PathFollower.CostToMoveIntoCell (1.7.5041):
    /// Walk is x2 and at least 50 ticks a cell, Amble x3 and at least 60. Wander jobs walk; without this animals arrived
    /// 1.6 to 4 times too early.</summary>
    private static int WalkTicks(Pawn p, Job job, IntVec3 d)
    {
        float Cell(float t)
        {
            t *= TerrainFactor;
            switch (job.locomotionUrgency)
            {
                case LocomotionUrgency.Amble: return Mathf.Max(60f, t * 3f);
                case LocomotionUrgency.Walk: return Mathf.Max(50f, t * 2f);
                case LocomotionUrgency.Sprint: return t * 0.75f;
                default: return t;
            }
        }
        int x = Math.Abs(d.x), z = Math.Abs(d.z), diagonal = Math.Min(x, z), straight = Math.Max(x, z) - diagonal;
        return Mathf.Max(1, Mathf.CeilToInt(straight * Cell(p.TicksPerMoveCardinal) + diagonal * Cell(p.TicksPerMoveDiagonal)));
    }

    // v1.0.27 (audit D3): the game reuses Job objects from a pool; the same object can come back as a different job.
    private static bool SameJob(Pawn p, Trip t) => ReferenceEquals(p.CurJob, t.job) && t.job.loadID == t.jobId;

    private static bool Near(Map map, IntVec3 c) => WildlifeLod.IsNearScreen(map, c, ScreenMargin);

    // ---------------- every tick (Map.MapPostTick) ----------------
    public static void MapTick(Map map)
    {
        if (!ReferenceEquals(game, Current.Game)) { trips.Clear(); game = Current.Game; healed = false; }
        if (!healed && (S.wanderJump || S.herdLod)) { healed = true; Heal(map); } // v1.0.27 (audit D18): never with both off
        if (trips.Count == 0) return;
        if (!(S.wanderJump && SelfChecks.Wander.Active)) { FinishAll(); return; }
        int now = Find.TickManager.TicksGame;
        buf.Clear();
        foreach (var t in trips.Values) if (t.pawn.MapHeld == map || !t.pawn.Spawned) buf.Add(t);
        for (int i = 0; i < buf.Count; i++)
        {
            Trip t = buf[i];
            Pawn p = t.pawn;
            if (!trips.TryGetValue(p, out var cur) || cur != t) continue;
            if (p.Destroyed || !p.Spawned || !SameJob(p, t) || p.Dead || p.Downed) { Remove(p); Abandoned++; continue; }
            if (now >= t.arriveTick) { Arrive(t); continue; }
            if ((now + p.thingIDNumber) % CheckInterval == 0 && ShouldInterrupt(t, now)) Interrupt(p);
        }
        buf.Clear();
    }

    private static bool ShouldInterrupt(Trip t, int now)
    {
        Pawn p = t.pawn;
        Map map = p.Map;
        if (p.InMentalState || p.Faction != null || Find.Selector.IsSelected(p) || map.designationManager.DesignationOn(p) != null) return true;
        return Near(map, Along(t, now)) || Near(map, t.dest);
    }

    private static IntVec3 Along(Trip t, int now)
    {
        float f = Mathf.Clamp01((now - t.startTick) / (float)Math.Max(1, t.arriveTick - t.startTick));
        return new IntVec3(Mathf.RoundToInt(Mathf.Lerp(t.start.x, t.dest.x, f)), 0, Mathf.RoundToInt(Mathf.Lerp(t.start.z, t.dest.z, f)));
    }

    private static void Arrive(Trip t)
    {
        Pawn p = t.pawn;
        trips.Remove(p);
        Map map = p.Map;
        IntVec3 from = p.Position;
        if (!t.dest.Standable(map) || !map.reachability.CanReach(from, t.dest, PathEndMode.OnCell, TraverseParms.For(p)))
        {
            Walk(p, t); // something changed on the way (a wall was built...): let the game walk it
            return;
        }
        Place(p, t.dest);
        Jumps++;
        if (Verify.Sample()) Check(p, t.dest);
        MoveHerd(p, from, t.dest);
        try { p.jobs.curDriver?.Notify_PatherArrived(); }
        catch (Exception e) { Log.ErrorOnce($"[BigMapPathing] Wander jump arrival failed for {p}: {e.Message}", 77140461); }
    }

    private static void Place(Pawn p, IntVec3 c)
    {
        if (p.Position == c) return;
        p.Position = c;
        p.Notify_Teleported(endCurrentJob: false, resetTweenedPos: true);
    }

    // Followers keep their offset from the leader, on a standable cell the leader can reach; else they stay.
    private static void MoveHerd(Pawn leader, IntVec3 from, IntVec3 to)
    {
        var herd = HerdLod.FollowersOf(leader);
        if (herd == null) return;
        Map map = leader.Map;
        for (int i = 0; i < herd.Count; i++)
        {
            Pawn f = herd[i];
            if (f.Destroyed || !f.Spawned || f.Map != map) continue;
            IntVec3 c = to + (f.Position - from);
            if (!c.InBounds(map) || !c.Standable(map) || !map.reachability.CanReach(to, c, PathEndMode.OnCell, TraverseParms.For(f)))
            {
                if (!CellFinder.TryFindRandomReachableNearbyCell(to, map, 4, TraverseParms.For(f), x => x.Standable(map), null, out c)) continue;
            }
            Place(f, c);
            FollowersMoved++;
        }
    }

    // ---------------- interrupts ----------------
    /// <summary>Something touched this pawn: put it where it would be now and let it walk the rest normally.</summary>
    public static void Touch(Thing? t)
    {
        if (t is Pawn p && trips.Count != 0 && trips.ContainsKey(p)) Interrupt(p);
    }

    private static void Interrupt(Pawn p)
    {
        if (!trips.TryGetValue(p, out var t)) return;
        trips.Remove(p);
        Interrupted++;
        if (!p.Spawned || p.Destroyed || !SameJob(p, t)) return;
        Map map = p.Map;
        IntVec3 c = Along(t, Find.TickManager.TicksGame);
        if (c != p.Position && c.InBounds(map) && c.Standable(map) && map.reachability.CanReach(p.Position, c, PathEndMode.OnCell, TraverseParms.For(p)))
        {
            IntVec3 from = p.Position;
            Place(p, c);
            MoveHerd(p, from, c);
        }
        Walk(p, t);
    }

    private static void Walk(Pawn p, Trip t)
    {
        bypass = true;
        try { p.pather.StartPath(t.dest, t.peMode); }
        catch (Exception e) { Log.ErrorOnce($"[BigMapPathing] Wander jump hand-back failed for {p}: {e.Message}", 77140462); }
        finally { bypass = false; }
    }

    /// <summary>The pawn started another job (or is leaving the map): drop the trip, it stays where it is.</summary>
    public static void JobChanged(Pawn p, Job newJob)
    {
        if (trips.TryGetValue(p, out var t) && (!ReferenceEquals(t.job, newJob) || newJob.loadID != t.jobId)) { trips.Remove(p); Abandoned++; }
    }

    public static void Remove(Pawn p) => trips.Remove(p);

    /// <summary>Setting turned off: everyone walks the rest of their trip normally.</summary>
    public static void FinishAll()
    {
        buf.Clear(); buf.AddRange(trips.Values);
        foreach (var t in buf) Interrupt(t.pawn);
        buf.Clear();
        trips.Clear();
    }

    // After a load nothing about trips is known: an animal saved while waiting on a trip has a wander job and
    // no path. Give it its path (off-screen it simply starts a new trip).
    private static void Heal(Map map)
    {
        foreach (Map m in Find.Maps)
        {
            var pawns = m.mapPawns.AllPawnsSpawned;
            for (int i = 0; i < pawns.Count; i++)
            {
                Pawn p = pawns[i];
                try
                {
                    if (p.Faction != null || !p.RaceProps.Animal || !Stalled(p)) continue;
                    p.pather.StartPath(p.CurJob!.targetA.Cell, PathEndMode.OnCell);
                }
                catch { }
            }
        }
    }

    /// <summary>A wild animal on a wander job whose path is gone (teleported by a herd jump, or saved mid-trip).</summary>
    public static bool Stalled(Pawn p)
    {
        if (!p.Spawned || p.Dead || p.pather == null || p.pather.Moving || p.CurJob?.def != JobDefOf.GotoWander) return false;
        if (trips.Count != 0 && trips.ContainsKey(p)) return false; // waiting on its own trip
        IntVec3 c = p.CurJob.targetA.Cell;
        return c.IsValid && c != p.Position;
    }

    /// <summary>v1.0.27 (audit D4): give a stalled animal its path again (off-screen this simply starts a new trip).</summary>
    public static void Resume(Pawn p)
    {
        try { p.pather.StartPath(p.CurJob!.targetA.Cell, PathEndMode.OnCell); }
        catch (Exception e) { Log.ErrorOnce($"[BigMapPathing] Wander path restart failed for {p}: {e.Message}", 77140464); }
    }

    // Paranoid mode: an animal that jumped must stand on a valid, standable cell.
    private static void Check(Pawn p, IntVec3 c)
    {
        string? problem = null;
        if (!c.InBounds(p.Map)) problem = "out of bounds";
        else if (!c.Standable(p.Map)) problem = "not standable";
        else if (p.Position != c) problem = "not at the destination";
        if (problem != null) Verify.Bad("wander jump", $"{p} at {c}: {problem}");
        else Verify.Ok("wander jump");
    }
}
