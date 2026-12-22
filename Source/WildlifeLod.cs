using HarmonyLib;
using RimWorld;
using Verse;

namespace BigMapPathing;

/// <summary>
/// Wildlife level-of-detail for Pawn.Tick (v2, "light ticks").
///
/// In 1.7 every pawn runs Pawn.Tick() every game tick (only TickInterval is throttled).
/// On a 1000x1000 map that's ~750 wild animals, mostly standing, grazing in place or sleeping off-screen.
///
/// A wild animal is "dormant" when it is: spawned, alive, not downed, factionless, an animal,
/// off-screen, not selected, not moving, in a plain Stance_Mobile (not attacking, stunned or
/// staggered), completely healthy (no hediffs), not in a mental state, not burning, not flying.
/// With "walking animals too" on, moving animals also qualify; their light ticks additionally run
/// the path follower every tick, so movement is exactly vanilla.
///
/// Dormant animals get a full Tick() once every N ticks. On the other ticks they get a
/// "light tick": the job tracker still ticks (so the current job/toil runs exactly as vanilla:
/// countdowns, sleep, end/fail checks, tick actions), the 250-tick rare tick still runs on its
/// exact tick, and blood rain is still checked. What's skipped on light ticks is the rest of
/// Pawn.Tick: path follower (not moving), verbs/stance (not fighting), health (no hediffs),
/// equipment/inventory/abilities/genes, sounds and visual effecters (off-screen). Comps tick on the pawn's
/// 250-tick beat, and wool/milk comps on every light tick (v0.35.4).
/// TickInterval (needs, mind state, job expiry, fleeing/think checks) is never touched.
/// Eligibility is re-checked every tick: any change makes the animal tick normally again at once.
/// </summary>
public static class WildlifeLod
{
    // v1.0.33 (audit K13): hooked in only while a light-update option is on (UiHooks)
    public static void ApplyTick(Harmony h) => h.Patch(AccessTools.Method(typeof(Pawn), "Tick"),
        prefix: new HarmonyMethod(typeof(WildlifeLod), nameof(Prefix)) { priority = 1000 });

    public static long LightTicks, LightTicksMoving, FullTicks, HostileLightTicks, DownedLightTicks, PrisonerLightTicks;
    public const int PrisonerQuietCells = 12;
    public const int HostileFarCells = 50;

    // Positions of spawned player-faction pawns on each map, refreshed once per tick (hostile LOD).
    // v1.0.27 (audit D13): each map's list is kept and refilled once per tick instead of a new list per map per tick.
    private static readonly System.Collections.Generic.Dictionary<Map, System.Collections.Generic.List<IntVec3>> playerPos = new();
    private static readonly System.Collections.Generic.Dictionary<Map, int> playerPosAt = new();

    private static bool NearPlayer(Pawn p) => NearPlayer(p, HostileFarCells);

    private static bool NearPlayer(Pawn p, int cells)
    {
        int now = Find.TickManager.TicksGame;
        Map map = p.Map;
        if (!playerPos.TryGetValue(map, out var list)) playerPos[map] = list = new System.Collections.Generic.List<IntVec3>();
        if (!playerPosAt.TryGetValue(map, out int at) || at != now)
        {
            playerPosAt[map] = now;
            list.Clear();
            var mine = map.mapPawns.SpawnedPawnsInFaction(Faction.OfPlayer);
            for (int i = 0; i < mine.Count; i++) list.Add(mine[i].Position);
        }
        IntVec3 c = p.Position;
        int r2 = cells * cells;
        for (int i = 0; i < list.Count; i++)
        {
            int dx = list[i].x - c.x, dz = list[i].z - c.z;
            if (dx * dx + dz * dz <= r2) return true;
        }
        return false;
    }

    /// <summary>
    /// v0.19 hostile LOD: hostile pawns (shamblers, raiders, entities) that are off-screen, not
    /// fighting, not targeting anyone, not bleeding and more than 50 cells from every player pawn
    /// get the same light ticks as dormant wildlife. They always count as "moving" (their path
    /// follower runs every tick, so walking is exact). Anything that starts a fight (an attack
    /// stance, a target, a melee threat, damage that makes them bleed) gives full ticks at once.
    /// </summary>
    private static bool HostileDormant(Pawn p)
    {
        if (!p.Spawned || p.Dead || p.Downed) return false;
        Faction f = p.Faction;
        if (f == null || f == Faction.OfPlayer || !p.HostileTo(Faction.OfPlayer)) return false;
        if (p.pather == null || p.mindState == null) return false;
        if (p.mindState.enemyTarget != null || p.mindState.meleeThreat != null) return false;
        var stances = p.stances;
        if (stances == null || stances.curStance == null || stances.curStance.GetType() != typeof(Stance_Mobile)
            || stances.stunner.Stunned || stances.stagger.Staggered) return false;
        if (p.health.hediffSet.hediffs.Count != 0 && p.health.hediffSet.BleedRateTotal > 0f) return false;
        if (p.InMentalState || p.Flying || p.IsBurning()) return false;
        if (InvisibilityUtility.IsHiddenFromPlayer(p)) return false;
        if (Find.Selector.IsSelected(p) || OnScreen(p)) return false;
        return !NearPlayer(p);
    }
    /// <summary>
    /// v0.84 idle prisoners (idea from Hard RimWorld Optimization, our own code): your prisoners that are off-screen,
    /// not selected, standing still (or walking, with "walking animals" on), in a plain mobile stance, not bleeding,
    /// not downed, not in a mental state or prison break, not burning, and with none of your pawns within 12 cells
    /// (so a warden's visit, recruiting or feeding brings full updates) get the same light ticks as dormant wildlife.
    /// Needs, mood, guest/prison-break checks and the rest of TickInterval are never touched.
    /// </summary>
    private static bool PrisonerDormant(Pawn p, out bool moving)
    {
        moving = false;
        if (!p.Spawned || p.Dead || p.Downed || !p.IsPrisonerOfColony) return false;
        if (p.pather == null || p.mindState == null || p.jobs == null) return false;
        if (p.pather.Moving) { if (!BigMapPathingMod.Settings.lodMoving) return false; moving = true; }
        var stances = p.stances;
        if (stances == null || stances.curStance == null || stances.curStance.GetType() != typeof(Stance_Mobile)
            || stances.stunner.Stunned || stances.stagger.Staggered) return false;
        if (p.health.hediffSet.hediffs.Count != 0 && p.health.hediffSet.BleedRateTotal > 0f) return false;
        if (p.InMentalState || p.Flying || p.IsBurning() || PrisonBreakUtility.IsPrisonBreaking(p)) return false;
        if (Find.Selector.IsSelected(p) || OnScreen(p)) return false;
        return !NearPlayer(p, PrisonerQuietCells);
    }

    public static Profiler.Slot? SlotLight, SlotLightMoving, SlotHostile;

    // Why animals were not dormant (diagnostics, counted only for wild animals).
    public enum Reject { OnScreen, Moving, Stance, Hurt, MentalState, Selected, NotSpawnedOrDowned, Flying, Burning, Downed }
    public static readonly Profiler.Slot?[] RejectSlots = new Profiler.Slot?[System.Enum.GetValues(typeof(Reject)).Length];

    private static int viewRectTick = -1;
    private static Map? viewMap;
    internal static void ForgetMap(Map map) { playerPos.Remove(map); playerPosAt.Remove(map); if (ReferenceEquals(viewMap, map)) viewMap = null; } // v1.0.23 (B10)
    private static CellRect viewRect;

    /// <summary>Is this cell inside the camera view (+4 cells) of the map the player is looking at? Cached per tick.</summary>
    public static bool IsOnScreen(Map? map, IntVec3 c)
    {
        int now = Find.TickManager.TicksGame;
        if (now != viewRectTick)
        {
            viewRectTick = now;
            viewMap = Find.CurrentMap;
            viewRect = viewMap != null ? Find.CameraDriver.CurrentViewRect.ExpandedBy(4) : default;
        }
        return map != null && map == viewMap && viewRect.Contains(c);
    }

    public static bool IsOnScreen(Pawn p) => IsOnScreen(p.Map, p.Position);

    /// <summary>On screen or within extra cells of it (v0.38, herds).</summary>
    public static bool IsNearScreen(Map? map, IntVec3 c, int extra)
    {
        IsOnScreen(map, c); // refreshes the cached view for this tick
        if (map == null || map != viewMap) return false;
        return c.x >= viewRect.minX - extra && c.x <= viewRect.maxX + extra && c.z >= viewRect.minZ - extra && c.z <= viewRect.maxZ + extra;
    }

    private static bool OnScreen(Pawn p) => IsOnScreen(p);

    /// <summary>Returns null if dormant, otherwise why not. Non-wild-animals return NotSpawnedOrDowned without counting.</summary>
    private static Reject? Check(Pawn p, out bool isWildAnimal, out bool moving)
    {
        isWildAnimal = false;
        moving = false;
        if (p.Faction != null) return Reject.NotSpawnedOrDowned;
        var race = p.RaceProps;
        if (race == null || !race.Animal) return Reject.NotSpawnedOrDowned;
        isWildAnimal = true;
        if (!p.Spawned || p.Dead) return Reject.NotSpawnedOrDowned;
        if (p.Downed)
        {
            // v0.22: downed wild animals (on a glacier: mostly collapsed from hypothermia) lie still,
            // so they get light ticks too. HealthTick still runs every tick in the light tick, so
            // freezing, healing and dying stay exact; only bleeding ones get full ticks.
            if (!BigMapPathingMod.Settings.lodDowned) return Reject.Downed;
            if (p.health.hediffSet.BleedRateTotal > 0f) return Reject.Hurt;
            if (p.IsBurning()) return Reject.Burning;
            if (Find.Selector.IsSelected(p)) return Reject.Selected;
            if (OnScreen(p)) return Reject.OnScreen;
            DownedLightTicks++;
            return null;
        }
        if (p.pather == null) return Reject.Moving;
        if (p.pather.Moving)
        {
            if (!BigMapPathingMod.Settings.lodMoving) return Reject.Moving;
            moving = true;
        }
        var stances = p.stances;
        if (stances == null || stances.curStance == null || stances.curStance.GetType() != typeof(Stance_Mobile)
            || stances.stunner.Stunned || stances.stagger.Staggered) return Reject.Stance;
        // v0.16: hediffs no longer block light ticks (winter gives most wild animals hypothermia or
        // frostbite, which turned the LOD off for nearly all of them). Their hediffs still tick every
        // tick (HealthTick runs in the light tick too); only bleeding animals get full ticks.
        if (p.health.hediffSet.hediffs.Count != 0 && p.health.hediffSet.BleedRateTotal > 0f) return Reject.Hurt;
        if (p.InMentalState) return Reject.MentalState;
        if (p.Flying) return Reject.Flying;
        if (p.IsBurning()) return Reject.Burning;
        if (Find.Selector.IsSelected(p)) return Reject.Selected;
        if (OnScreen(p)) return Reject.OnScreen;
        return null;
    }

    private static readonly AccessTools.FieldRef<Pawn_FlightTracker, int> flightCooldown = AccessTools.FieldRefAccess<Pawn_FlightTracker, int>("flightCooldownTicks");

    /// <summary>v1.0.50: things the game counts per call, not by the clock, which ran 4 to 16 times too slowly in light ticks:
    /// a bird's rest between flights, and for hostiles and prisoners the stun handler (getting used to EMP). For those two
    /// every comp ticks too (mech power, launch cooldowns, turrets, shields, other mods' comps): there are few of them.</summary>
    private static void Counters(Pawn p, bool wild)
    {
        if (!p.Spawned) return;
        if (p.flight != null && flightCooldown(p.flight) > 0) p.flight.FlightTick();
        if (!wild) p.stances?.StanceTrackerTick();
    }

    /// <summary>v0.88: the light tick with each step timed, so the hitch log can name a slow step of an animal that
    /// isn't inside Pawn.Tick's own timer (light ticks skip Pawn.Tick). Same steps, same order as LightTick.</summary>
    private static bool LightTickTimed(Pawn p, bool beat, bool moving, bool wild)
    {
        string who = p.def.defName; // a def's name: no allocation
        var comps = p.AllComps;
        for (int i = 0; i < comps.Count; i++)
            if (beat || !wild || comps[i] is CompHasGatherableBodyResource)
            {
                long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
                comps[i].CompTick();
                long dt = System.Diagnostics.Stopwatch.GetTimestamp() - t0;
                if (TickPhases.IsSlow(dt)) // v0.89.1: the name is built only for a slow step (no garbage per light tick)
                    TickPhases.NoteSlow($"light tick: {comps[i].GetType().Name}.CompTick [{comps[i].GetType().Assembly.GetName().Name}] ({who})", dt);
            }
        if (p.Destroyed) return false;
        long t = System.Diagnostics.Stopwatch.GetTimestamp();
        if (beat) { p.TickRare(); t = Lap(t, "light tick: TickRare", who); }
        if (moving) { p.pather.PatherTick(); t = Lap(t, "light tick: path follower", who); }
        Counters(p, wild);
        p.jobs?.JobTrackerTick(); t = Lap(t, "light tick: job tracker", who);
        if (p.health.hediffSet.hediffs.Count != 0) { p.health.HealthTick(); t = Lap(t, "light tick: health", who); }
        if (p.Spawned && !p.Dead) { BloodRainUtility.BloodRainTick(p); Lap(t, "light tick: blood rain", who); }
        return true;
    }

    private static long Lap(long t0, string what, string who)
    {
        long now = System.Diagnostics.Stopwatch.GetTimestamp();
        if (TickPhases.IsSlow(now - t0)) TickPhases.NoteSlow(what + " (" + who + ")", now - t0);
        return now;
    }

    // Harmony prefix on Pawn.Tick, runs before the profiler (priority 1000).
    public static bool Prefix(Pawn __instance, bool __runOriginal)
    {
        if (!__runOriginal) return false; // another mod already replaced this call
        Pawn p = __instance;
        if (HerdLod.Any && HerdLod.IsFollower(p) && HerdLod.FollowerTick(p)) return false; // v0.38 herd follower
        var set = BigMapPathingMod.Settings;
        if (!set.wildlifeLod && !set.lodPrisoners) return true;

        Reject? reject;
        bool wild = false, moving = false;
        if (set.wildlifeLod)
        {
            try { reject = Check(p, out wild, out moving); }
            catch { return true; }
        }
        else reject = Reject.NotSpawnedOrDowned;

        bool hostile = false, prisoner = false;
        if (reject == Reject.NotSpawnedOrDowned && !wild && set.wildlifeLod && set.hostileLod)
        {
            try { hostile = HostileDormant(p); }
            catch { hostile = false; }
            if (hostile) { reject = null; moving = p.pather.Moving; }
        }
        if (reject == Reject.NotSpawnedOrDowned && !wild && !hostile && set.lodPrisoners && p.guest != null)
        {
            try { prisoner = PrisonerDormant(p, out moving); }
            catch { prisoner = false; }
            if (prisoner) reject = null;
        }

        if (reject != null)
        {
            if (wild)
            {
                var slot = RejectSlots[(int)reject.Value];
                if (slot != null) Profiler.Record(slot, 0);
            }
            return true;
        }

        int n = BigMapPathingMod.Settings.lodInterval;
        if (n < 2) n = 2;
        n *= Adaptive.LodFactor; // v0.24: stretched while the game is clearly behind its speed target
        if ((Find.TickManager.TicksGame + p.thingIDNumber) % n == 0)
        {
            FullTicks++;
            return true;
        }

        // Light tick: same order as in Pawn.Tick for the parts we keep.
        try
        {
            // v0.35.4: comps. On the pawn's 250-tick beat every comp ticks, as on a full tick (comps that act
            // on a 250/2500-tick beat, like egg laying, then never miss it). Wool and milk grow a little
            // every tick, so those comps tick on every light tick too.
            bool beat = p.IsHashIntervalTick(250);
            var comps = p.AllComps;
            if (TickPhases.Collecting)
            {
                if (!LightTickTimed(p, beat, moving, wild)) return false; // v0.88: same steps, each timed
            }
            else
            {
                for (int i = 0; i < comps.Count; i++)
                    if (beat || !wild || comps[i] is CompHasGatherableBodyResource) comps[i].CompTick();
                if (p.Destroyed) return false; // a comp destroyed it (vanilla also stops there)
                if (beat) p.TickRare();
                if (moving) p.pather.PatherTick(); // walking stays exact: movement still advances every tick
                Counters(p, wild);
                p.jobs?.JobTrackerTick();
                if (p.health.hediffSet.hediffs.Count != 0) p.health.HealthTick();
                if (p.Spawned && !p.Dead) BloodRainUtility.BloodRainTick(p);
            }
        }
        catch (System.Exception e)
        {
            Log.ErrorOnce($"[BigMapPathing] Wildlife LOD light tick failed for {p}: {e}", p.thingIDNumber ^ 0x51D);
        }
        if (prisoner) PrisonerLightTicks++;
        else if (hostile)
        {
            HostileLightTicks++;
            if (SlotHostile != null) Profiler.Record(SlotHostile, 0);
        }
        else if (moving)
        {
            LightTicksMoving++;
            if (SlotLightMoving != null) Profiler.Record(SlotLightMoving, 0);
        }
        else
        {
            LightTicks++;
            if (SlotLight != null) Profiler.Record(SlotLight, 0);
        }
        return false;
    }
}
