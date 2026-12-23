using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using HarmonyLib;
using RimWorld;
using RimWorld.Planet;
using Verse;

namespace BigMapPathing;

/// <summary>
/// v0.10 world: profile of World.WorldTick (scope "world" → profile_world.csv), a census of world
/// pawns (world_pawns.csv: how many are fully simulated vs mothballed, and what keeps them awake),
/// and the opt-in "aggressive mothballing".
///
/// Vanilla fully ticks every world pawn that has any non-permanent hediff (a scar-in-progress, a
/// cold, a bruise...). Mothballed pawns only age, once every 15000 ticks. Aggressive mothballing
/// also mothballs "free" off-map pawns (not faction leaders, kidnapped colonists, quest pawns,
/// caravan or transport-pod passengers, borrowed, teleporting, player-faction or pregnant pawns)
/// even with such hediffs. Their injuries and illnesses then stay as they are while they're off
/// the map, instead of healing or progressing.
/// </summary>
public static class WorldPawnTrims
{
    public static Profiler.Scope Scope = null!;
    public static string Status => Scope?.Status ?? "not applied";
    public static long ExtraMothballed;

    private static AccessTools.FieldRef<WorldPawns, HashSet<Pawn>> aliveRef = null!;
    private static AccessTools.FieldRef<WorldPawns, HashSet<Pawn>> mothballedRef = null!;
    private static AccessTools.FieldRef<WorldPawns, HashSet<Pawn>> deadRef = null!;
    private static Func<WorldPawns, Pawn, HediffDef?>? preventing;
    private static Func<WorldPawns, Pawn, bool>? shouldMothball;
    private static DateTime lastCensus = DateTime.MinValue;
    private static bool censusHeader;

    public static string CensusPath => Path.Combine(Path.GetDirectoryName(Stats.FilePath)!, "world_pawns.csv");

    public static void Apply(Harmony h)
    {
        aliveRef = AccessTools.FieldRefAccess<WorldPawns, HashSet<Pawn>>("pawnsAlive");
        mothballedRef = AccessTools.FieldRefAccess<WorldPawns, HashSet<Pawn>>("pawnsMothballed");
        deadRef = AccessTools.FieldRefAccess<WorldPawns, HashSet<Pawn>>("pawnsDead");
        try { preventing = AccessTools.MethodDelegate<Func<WorldPawns, Pawn, HediffDef?>>(AccessTools.Method(typeof(WorldPawns), "DefPreventingMothball")); }
        catch (Exception e) { Log.Warning($"[BigMapPathing] DefPreventingMothball not found: {e.Message}"); }
        var sm = AccessTools.Method(typeof(WorldPawns), "ShouldMothball");
        shouldMothball = AccessTools.MethodDelegate<Func<WorldPawns, Pawn, bool>>(sm);
        h.Patch(sm, postfix: new HarmonyMethod(typeof(WorldPawnTrims), nameof(ShouldMothball_Postfix)));
        // v0.40: early mothballing after big arrivals, and exact aging for pawns mothballed between the game's checks
        h.Patch(AccessTools.Method(typeof(WorldPawns), nameof(WorldPawns.WorldPawnsTick)),
            postfix: new HarmonyMethod(typeof(WorldPawnTrims), nameof(WorldPawnsTick_Postfix)));
        h.Patch(AccessTools.Method(typeof(Pawn), nameof(Pawn.TickMothballed)),
            prefix: new HarmonyMethod(typeof(WorldPawnTrims), nameof(TickMothballed_Prefix)));

        // Profile (only installed when enabled at startup)
        if (!BigMapPathingMod.Settings.profileWorld) return;
        var s = Scope = Profiler.NewScope("world", "profile_world.csv", () => BigMapPathingMod.Settings.profileWorld);
        Profiler.AddRoot(h, s, "World.WorldTick", AccessTools.Method(typeof(World), nameof(World.WorldTick)));
        Profiler.AddRoot(h, s, "World.WorldPostTick", AccessTools.Method(typeof(World), nameof(World.WorldPostTick)));
        Profiler.AddAll(h, s, 1, typeof(WorldPawns), nameof(WorldPawns.WorldPawnsTick), "WorldPawns.WorldPawnsTick");
        Profiler.AddAll(h, s, 2, typeof(WorldPawnGC), nameof(WorldPawnGC.WorldPawnGCTick), "  WorldPawnGC.WorldPawnGCTick");
        Profiler.AddAll(h, s, 1, typeof(FactionManager), nameof(FactionManager.FactionManagerTick), "FactionManager.FactionManagerTick");
        // v1.0.5: the faction manager cost 0.13 ms/tick in the end-game colony run; its parts (1.7 IL)
        Profiler.AddAll(h, s, 2, "GoodwillSituationManager", "GoodwillManagerTick", "  GoodwillSituationManager.GoodwillManagerTick");
        // v1.0.6: GoodwillManagerTick recalculates every faction every 1000 ticks (~105 ms each time on the end-game
        // colony, 78 factions): which goodwill situation worker costs it
        Profiler.AddAll(h, s, 3, "GoodwillSituationManager", "CheckHostilityChanged", "    GoodwillSituationManager.CheckHostilityChanged");
        var timed = new HashSet<System.Reflection.MethodBase>();
        foreach (Type t in typeof(GoodwillSituationWorker).AllSubclassesNonAbstract().Concat(new[] { typeof(GoodwillSituationWorker) }).OrderBy(t => t.FullName))
            foreach (var mn in new[] { "GetNaturalGoodwillOffset", "GetMaxGoodwill" })
            {
                var m = t.GetMethod(mn, System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.DeclaredOnly);
                if (m == null || m.IsAbstract) continue;
                Profiler.Add(h, s, 3, $"    {t.Name}.{mn} [{t.Assembly.GetName().Name}]", m);
                // v1.0.9: a mod's goodwill rule costs ~2 ms a call on the end-game colony: time what it calls, two levels down
                if (t.Assembly != typeof(GoodwillSituationWorker).Assembly) Callees(h, s, m, 4, timed);
            }
        Profiler.AddAll(h, s, 2, "SettlementProximityGoodwillUtility", "CheckSettlementProximityGoodwillChange", "  SettlementProximityGoodwillUtility.CheckSettlementProximityGoodwillChange");
        Profiler.AddAll(h, s, 2, typeof(Faction), nameof(Faction.FactionTick), "  Faction.FactionTick (all factions)");
        Profiler.AddAll(h, s, 3, typeof(Faction), "CheckReachNaturalGoodwill", "    Faction.CheckReachNaturalGoodwill");
        Profiler.AddAll(h, s, 3, "KidnappedPawnsTracker", "KidnappedPawnsTrackerTick", "    KidnappedPawnsTracker.KidnappedPawnsTrackerTick");
        Profiler.AddAll(h, s, 3, "NamePlayerFactionAndSettlementUtility", "CanNameFactionNow", "    NamePlayerFactionAndSettlementUtility.CanNameFactionNow");
        Profiler.AddAll(h, s, 3, "NamePlayerFactionAndSettlementUtility", "CanNameFactionSoon", "    NamePlayerFactionAndSettlementUtility.CanNameFactionSoon");
        Profiler.AddAll(h, s, 1, typeof(WorldObjectsHolder), nameof(WorldObjectsHolder.WorldObjectsHolderTick), "WorldObjectsHolder.WorldObjectsHolderTick");
        Profiler.AddAll(h, s, 1, typeof(WorldPathGrid), nameof(WorldPathGrid.WorldPathGridTick), "WorldPathGrid.WorldPathGridTick");
        Profiler.AddAll(h, s, 1, typeof(IdeoManager), nameof(IdeoManager.IdeoManagerTick), "IdeoManager.IdeoManagerTick");
        // v1.0.58: conditions that hold for the whole world tick here (0.022 ms/tick on 22 Dec, unnamed)
        Profiler.AddAll(h, s, 1, "GameConditionManager", "GameConditionManagerTick", "GameConditionManager.GameConditionManagerTick (conditions of the whole world)");
        foreach (Type t in typeof(GameCondition).AllSubclassesNonAbstract().OrderBy(t => t.FullName))
            if (AccessTools.DeclaredMethod(t, "GameConditionTick") is { } ct) Profiler.Add(h, s, 2, $"  {t.Name}.GameConditionTick [{t.Assembly.GetName().Name}]", ct);
        Profiler.AddAll(h, s, 1, "WorldComponentUtility", "WorldComponentTick", "WorldComponentUtility.WorldComponentTick (all world components)");
        foreach (Type t in typeof(WorldComponent).AllSubclassesNonAbstract().OrderBy(t => t.FullName))
        {
            System.Reflection.MethodInfo? m = null;
            try { m = t.GetMethod("WorldComponentTick", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.DeclaredOnly, null, Type.EmptyTypes, null); }
            catch { }
            if (m == null) continue;
            Profiler.Add(h, s, 2, $"  {t.Name}.WorldComponentTick [{t.Assembly.GetName().Name}]", m);
        }
        Profiler.Finish(s);
    }

    /// <summary>Why a pawn may never be force-mothballed; null = allowed.</summary>
    public static string? Protection(Pawn p)
    {
        if (p.Dead || p.Destroyed) return "dead";
        if (p.Faction != null && p.Faction.IsPlayer) return "player faction";
        if (p.IsCaravanMember()) return "caravan";
        if (PawnUtility.IsTravelingInTransportPodWorldObject(p)) return "transport pod";
        if (p.teleporting) return "teleporting";
        var sit = Find.WorldPawns.GetSituation(p);
        if (sit != WorldPawnSituation.Free && sit != WorldPawnSituation.ForSaleBySettlement) return sit.ToString();
        var hediffs = p.health?.hediffSet?.hediffs;
        if (hediffs != null)
            foreach (var hd in hediffs)
            {
                string n = hd.def.defName;
                if (hd is Hediff_Pregnant || n.IndexOf("Pregnan", StringComparison.OrdinalIgnoreCase) >= 0 || n.IndexOf("Labor", StringComparison.Ordinal) >= 0)
                    return "pregnant";
            }
        return null;
    }

    public static void ShouldMothball_Postfix(WorldPawns __instance, Pawn p, ref bool __result)
    {
        if (__result || !BigMapPathingMod.Settings.aggressiveMothball || preventing == null) return;
        try
        {
            // v1.0.27 (audit D24): override only the hediff blocker; any other "no" (from the game or a mod) stands
            if (preventing(__instance, p) == null) return;
            if (Protection(p) != null) return;
            __result = true;
            ExtraMothballed++;
        }
        catch { }
    }

    /// <summary>Run the game's own mothball rule now instead of waiting up to 15000 ticks (settings button, early mothballing).</summary>
    public static int MothballNow()
    {
        var wp = Find.WorldPawns;
        if (wp == null || shouldMothball == null) return 0;
        ResetIfNewGame();
        var alive = aliveRef(wp);
        var moth = mothballedRef(wp);
        // pawns discarded before the game's next check; v1.0.27 (audit D26b): drop only those, not the ones still waiting
        if (mothballedAt.Count > 5000) foreach (var gone in mothballedAt.Keys.Where(k => !moth.Contains(k)).ToList()) mothballedAt.Remove(gone);
        int n = 0, now = Find.TickManager.TicksGame;
        foreach (var p in alive.ToList())
        {
            bool should;
            try { should = shouldMothball(wp, p); } catch { continue; }
            if (!should) continue;
            alive.Remove(p);
            moth.Add(p);
            mothballedAt[p] = now;
            n++;
        }
        return n;
    }

    // v0.40 early mothballing. The game only checks every 15000 ticks, so after a big arrival (a map generated,
    // a raid or caravan leaving) up to ~150 idle pawns were simulated at full rate for up to 15000 ticks
    // (0.75 ms per tick in the test). Every 250 ticks: if at least 10 more pawns are awake than after our last
    // pass, run the game's own mothball rule now. The game's next check then ages these pawns by 15000 ticks,
    // so the TickMothballed prefix gives them only the time that really passed since we mothballed them.
    private static readonly Dictionary<Pawn, int> mothballedAt = new(); // bugcheck: ok R1 cleared per game
    private static Game? mothGame;
    private static int lastAlive;
    public static long EarlyPasses;

    private static void ResetIfNewGame()
    {
        if (ReferenceEquals(mothGame, Current.Game)) return;
        mothGame = Current.Game; mothballedAt.Clear(); lastAlive = 0;
    }

    public static void WorldPawnsTick_Postfix(WorldPawns __instance)
    {
        if (!BigMapPathingMod.Settings.earlyMothball || shouldMothball == null) return;
        int now = Find.TickManager.TicksGame;
        if (now % 250 != 0 || now % 15000 < 250) return; // right after the game's own check there's nothing to do
        ResetIfNewGame();
        int alive = aliveRef(__instance).Count;
        if (alive < lastAlive) lastAlive = alive;
        if (alive < lastAlive + 10) return;
        try { MothballNow(); EarlyPasses++; } catch (Exception e) { Log.ErrorOnce($"[BigMapPathing] early mothballing: {e.Message}", 77140450); }
        lastAlive = aliveRef(__instance).Count;
    }

    public static void TickMothballed_Prefix(Pawn __instance, ref int interval)
    {
        if (mothballedAt.Count == 0 || !mothballedAt.TryGetValue(__instance, out int at)) return;
        mothballedAt.Remove(__instance);
        int real = Find.TickManager.TicksGame - at;
        if (real >= 0 && real < interval) interval = Math.Max(1, real);
    }

    // Called from Stats.MaybeFlush (main thread). Writes at most once a minute.
    public static void MaybeCensus(int gameTick)
    {
        if (!BigMapPathingMod.Settings.profileWorld) return;
        if ((DateTime.Now - lastCensus).TotalSeconds < 60) return;
        lastCensus = DateTime.Now;
        var wp = Find.WorldPawns;
        if (wp == null) return;
        try
        {
            var alive = aliveRef(wp);
            int moth = mothballedRef(wp).Count, dead = deadRef(wp).Count;
            var why = new Dictionary<string, int>();
            var blockers = new Dictionary<string, int>();
            var ages = new Dictionary<string, (int lo, int hi)>();
            var lefts = new Dictionary<string, (int lo, int hi)>();
            static void Widen(Dictionary<string, (int lo, int hi)> d, string k, int v) =>
                d[k] = d.TryGetValue(k, out var r) ? (Math.Min(r.lo, v), Math.Max(r.hi, v)) : (v, v);
            int wouldAggressive = 0;
            foreach (var p in alive)
            {
                string? prot = null;
                try { prot = Protection(p); } catch { prot = "err"; }
                string reason;
                if (p.IsCaravanMember()) reason = "caravan";
                else if (PawnUtility.IsTravelingInTransportPodWorldObject(p)) reason = "transport pod";
                else
                {
                    HediffDef? def = null;
                    try { def = preventing?.Invoke(wp, p); } catch { }
                    reason = def != null ? "hediff" : "not yet checked (mothball runs every 15000 ticks)";
                    if (def != null)
                    {
                        blockers[def.defName] = blockers.TryGetValue(def.defName, out int c) ? c + 1 : 1;
                        // v0.99.12: is the blocking condition ticking down (its age grows, its time left shrinks) or kept
                        // fresh by something? Range over the pawns it keeps awake.
                        try
                        {
                            var hd = p.health.hediffSet.GetFirstHediffOfDef(def);
                            if (hd != null)
                            {
                                var dis = (hd as HediffWithComps)?.TryGetComp<HediffComp_Disappears>();
                                Widen(ages, def.defName, hd.ageTicks);
                                if (dis != null) Widen(lefts, def.defName, dis.ticksToDisappear);
                            }
                        }
                        catch { } // bugcheck: ok R3 diagnostics only
                    }
                }
                why[reason] = why.TryGetValue(reason, out int c2) ? c2 + 1 : 1;
                if (prot == null) wouldAggressive++;
                else if (reason == "hediff") why["  hediff + protected: " + prot] = why.TryGetValue("  hediff + protected: " + prot, out int c3) ? c3 + 1 : 1;
            }
            string Top(Dictionary<string, int> d) => string.Join("; ", d.OrderByDescending(kv => kv.Value).Take(12).Select(kv => $"{kv.Key} x{kv.Value}"));
            string Blockers() => string.Join("; ", blockers.OrderByDescending(kv => kv.Value).Take(12).Select(kv =>
                $"{kv.Key} x{kv.Value}" + (ages.TryGetValue(kv.Key, out var a) ? $" (age {a.lo}-{a.hi} ticks" + (lefts.TryGetValue(kv.Key, out var l) ? $", gone in {l.lo}-{l.hi}" : "") + ")" : "")));
            var sb = new StringBuilder();
            if (!censusHeader)
            {
                censusHeader = true;
                if (!File.Exists(CensusPath)) sb.Append("time,gameTicks,alive,mothballed,dead,aliveAllowedForAggressive,extraMothballedSoFar,whyAlive,topHediffsKeepingAwake\n");
            }
            sb.Append(string.Format(CultureInfo.InvariantCulture, "{0:yyyy-MM-dd HH:mm:ss},{1},{2},{3},{4},{5},{6},\"{7}\",\"{8}\"\n",
                DateTime.Now, gameTick, alive.Count, moth, dead, wouldAggressive, ExtraMothballed, Top(why), Blockers()));
            Stats.CreateDir();
            File.AppendAllText(CensusPath, sb.ToString());
        }
        catch (Exception e) { Log.ErrorOnce($"[BigMapPathing] world pawn census failed: {e.Message}", 77140403); }
    }

    // v1.0.9: timers on the mod methods m calls, and on what those call (two levels), skipping the game's, the
    // runtime's, Unity's, generic and body-less methods. Used for slow goodwill rules; labels carry the assembly name.
    // v1.0.29 (audit F17): only the outermost mod-tagged row of a tree carries the [assembly] tag that cost-per-mod adds
    // up; rows below a tagged parent say "(in assembly)", so a mod's time isn't counted two or three times.
    internal static void Callees(Harmony h, Profiler.Scope s, System.Reflection.MethodBase m, int depth, HashSet<System.Reflection.MethodBase> timed, int maxDepth = 5, bool tag = false)
    {
        List<CodeInstruction> code;
        try { code = PatchProcessor.GetOriginalInstructions(m); } catch { return; }
        foreach (var c in code)
        {
            if ((c.opcode != System.Reflection.Emit.OpCodes.Call && c.opcode != System.Reflection.Emit.OpCodes.Callvirt) || c.operand is not System.Reflection.MethodInfo callee) continue;
            var dt = callee.DeclaringType;
            if (dt == null || callee.IsAbstract || callee.ContainsGenericParameters || callee.IsGenericMethod || dt.ContainsGenericParameters || callee.GetMethodBody() == null) continue;
            var ns = dt.Namespace ?? "";
            // the mod's own code only: the game's small getters are called everywhere and a timer on them would cost
            if (ns.StartsWith("System") || ns.StartsWith("Unity") || dt.Assembly == typeof(object).Assembly || dt.Assembly == typeof(Thing).Assembly || !timed.Add(callee)) continue;
            string asm = dt.Assembly.GetName().Name ?? "?";
            Profiler.Add(h, s, depth, $"{new string(' ', 2 * (depth - 1))}{dt.Name}.{callee.Name} " + (tag ? $"[{asm}]" : $"(in {asm})"), callee);
            if (depth < maxDepth) Callees(h, s, callee, depth + 1, timed, maxDepth, false);
        }
    }
}

/// <summary>
/// v1.0.13 pawns held in containers: walked again only after a change (exact by design, self-checked). Asking a map for
/// "all its pawns" includes the pawns held in containers (carried, in pods and caskets, in mod buildings), and the game
/// finds those by walking every container on the map, every time (~2.9 ms on the end-game colony; a leveling mod asks
/// it for every colonist on every rare tick, a goodwill rule once per faction: ~0.28 ms per tick in all). That list only
/// changes when a pawn or a container goes into or out of a container, a container is spawned or despawned, or a pawn
/// dies or comes back, or a trade ship arrives or leaves; each of those counts as a change, and until the next one the
/// last walk's list is handed back.
/// v1.0.61 (audit of 23 Dec): a change is counted when it ends, also when it fails half-way: a question asked in between kept the list of before under the
/// number of after. And whether somebody died or lives again is looked at directly: for everybody on the list, and for the dead the walk met outside a
/// body. Those are deaths in progress, and a mod that stops one doesn't use the game's own way back.
/// v1.0.62 (audit of v1.0.61): while a change is under way every question walks, as in the game. So a difference the check finds is never a change met
/// half-way, and one is enough: until now it was forgiven, without a word, if any change at all followed before the next question.
/// Checks itself against a fresh walk now and then; stands aside if another mod patches the list.
/// Replaces v1.0.10's goodwill-only reuse (same getter; that was the special case of "nothing changes meanwhile").
/// </summary>
public static class HeldPawnsCache
{
    private static BigMapPathingSettings S => BigMapPathingMod.Settings;
    public static readonly Guard Guard = MakeGuard();
    public static bool Aside;
    public static string AsideWhy = "";
    public static long Reused, Walks, Changes;
    private static int version;
    private static bool checking;
    private sealed class Entry { public int version = -1; public readonly List<Pawn> snap = new(), dead = new(); } // dead: met by the walk outside a body, and left out
    private static readonly List<Pawn> dead = new(); // bugcheck: ok R8 emptied after each walk
    private static bool walking;
    [System.ThreadStatic] private static int inside; // changes under way on this thread
    private static readonly Dictionary<MapPawns, Entry> walked = new(); // bugcheck: ok R1 keyed by map pawn trackers; GameReset empties it
    internal static void ForgetMap(Map map) { if (map.mapPawns != null) walked.Remove(map.mapPawns); } // v1.0.23 (audit C2-1/D5): a removed map stayed alive here
    private static AccessTools.FieldRef<MapPawns, List<Pawn>>? resultOf;

    private static Guard MakeGuard()
    {
        var g = Guard.Add("Pawns held in containers: walked again only after a change");
        g.StatusText = () => !S.fastHeldPawns ? "off in settings" : Aside ? "off: " + AsideWhy
            : !g.Active ? "turned itself off: " + g.Tripped : (S.selfChecks ? $"on, {g.Checks} self-checks passed" : "on (self-checks off)") + $", {Reused:N0} walks saved of {Reused + Walks:N0} ({Changes:N0} changes seen)";
        return g;
    }

    public static void Apply(Harmony h)
    {
        var getter = AccessTools.PropertyGetter(typeof(MapPawns), "AllPawnsUnspawned");
        resultOf = AccessTools.FieldRefAccess<MapPawns, List<Pawn>>("allPawnsUnspawnedResult");
        var added = AccessTools.Method(typeof(ThingOwner), "NotifyAdded");
        var removed = AccessTools.Method(typeof(ThingOwner), "NotifyRemoved");
        var spawn = AccessTools.Method(typeof(Thing), nameof(Thing.SpawnSetup));
        var despawn = AccessTools.Method(typeof(Thing), nameof(Thing.DeSpawn));
        var back = AccessTools.Method(typeof(Pawn_HealthTracker), "Notify_Resurrected");
        // review 2026-12-16: trade ships are containers of the map too (slaves for sale are pawns in them); a ship that
        // leaves takes its contents along without removing them one by one
        var shipAdd = AccessTools.Method(typeof(PassingShipManager), nameof(PassingShipManager.AddShip));
        var shipRemove = AccessTools.Method(typeof(PassingShipManager), nameof(PassingShipManager.RemoveShip));
        var shipsGone = AccessTools.Method(typeof(PassingShipManager), nameof(PassingShipManager.RemoveAllShipsOfFaction));
        if (getter == null || added == null || removed == null || spawn == null || despawn == null || back == null || shipAdd == null || shipRemove == null || shipsGone == null) { Aside = true; AsideWhy = "the game's code looks different"; return; }
        h.Patch(getter, prefix: new HarmonyMethod(typeof(HeldPawnsCache), nameof(Get_Prefix)) { priority = Priority.Last }, postfix: new HarmonyMethod(typeof(HeldPawnsCache), nameof(Get_Postfix)) { priority = Priority.First },
            transpiler: new HarmonyMethod(typeof(HeldPawnsCache), nameof(Get_Transpiler)));
        // these two come after the change itself
        var item = new HarmonyMethod(typeof(HeldPawnsCache), nameof(Item_Prefix));
        h.Patch(added, prefix: new HarmonyMethod(typeof(HeldPawnsCache), nameof(Added_Prefix)));
        CountsAdded = true;
        h.Patch(removed, prefix: item);
        // the others are counted at their end, also after an error
        var holder = new HarmonyMethod(typeof(HeldPawnsCache), nameof(Holder));
        var begin = new HarmonyMethod(typeof(HeldPawnsCache), nameof(Begin));
        var end = new HarmonyMethod(typeof(HeldPawnsCache), nameof(End));
        h.Patch(spawn, prefix: holder, finalizer: end);
        h.Patch(despawn, prefix: holder, finalizer: end);
        h.Patch(back, prefix: begin, finalizer: end);
        h.Patch(shipAdd, prefix: begin, finalizer: end);
        h.Patch(shipRemove, prefix: begin, finalizer: end);
        h.Patch(shipsGone, prefix: begin, finalizer: end);
        void Check()
        {
            var others = LateChecks.Others(getter);
            if (others.Count > 0 && !Aside)
            {
                Aside = true; AsideWhy = "another mod patches it (" + string.Join(", ", others) + ")";
                Log.Message("[BigMapPathing] Pawns held in containers, walked again only after a change: stands aside, " + AsideWhy);
            }
        }
        LongEventHandler.ExecuteWhenFinished(Check);
        LateChecks.Add("pawns held in containers", Check);
    }

    public static void Changed() { System.Threading.Interlocked.Increment(ref version); Changes++; }
    // v1.0.25 (audit C2-7/D21): the game's walk also goes into things whose comp holds things (transport pods,
    // shuttles, CompThingContainer buildings): ThingRequestGroup.ThingHolder = def.ThisOrAnyCompIsThingHolder()
    public static void Item_Prefix(Thing item) { if (item is Pawn || item is IThingHolder || HolderDef(item.def)) Changed(); }
    public static void Holder(Thing __instance, out bool __state) { if (__instance is IThingHolder || HolderDef(__instance.def)) Begin(out __state); else __state = false; }
    public static void Begin(out bool __state) { inside++; __state = true; }
    public static void End(ref bool __state) { if (!__state) return; __state = false; inside--; Changed(); }

    // v1.0.55: also counts every thing that goes into a container, for BillScan's list of held things
    public static int ItemsAdded;
    public static bool CountsAdded;
    public static void Added_Prefix(Thing item) { System.Threading.Interlocked.Increment(ref ItemsAdded); Item_Prefix(item); }

    private static sbyte[] holderByDef = System.Array.Empty<sbyte>(); // per ThingDef.index: 1 holder, -1 not, 0 unknown
    private static bool HolderDef(ThingDef? d)
    {
        if (d == null) return false;
        int i = d.index;
        if (i >= holderByDef.Length) System.Array.Resize(ref holderByDef, System.Math.Max(i + 1, DefDatabase<ThingDef>.DefCount));
        if (holderByDef[i] == 0) holderByDef[i] = (sbyte)(d.ThisOrAnyCompIsThingHolder() ? 1 : -1);
        return holderByDef[i] > 0;
    }

    // v1.0.54: names what the walk found, for the log line (22 Dec: 5 → 6 once, in a raid with Kindred deaths; cause not known)
    private static string Diff(List<Pawn> was, List<Pawn> now)
    {
        static string Where(Pawn p)
        {
            var parts = new List<string>();
            for (IThingHolder? h = p.ParentHolder; h != null && parts.Count < 6; h = h.ParentHolder) parts.Add(h is Thing t ? t.ToString() : h.GetType().Name);
            return $"{p} ({p.kindDef?.defName}{(p.Dead ? ", dead" : "")}) in {(parts.Count == 0 ? "nothing" : string.Join(" < ", parts))}";
        }
        try
        {
            var added = now.Where(p => !was.Contains(p)).Take(3).Select(Where).ToList();
            var gone = was.Where(p => !now.Contains(p)).Take(3).Select(Where).ToList();
            return $"new: {(added.Count == 0 ? "none (order or repeats)" : string.Join("; ", added))}, gone: {(gone.Count == 0 ? "none" : string.Join("; ", gone))}";
        }
        catch (Exception e) { return "details not readable: " + e.Message; }
    }

    private static bool SameList(List<Pawn> a, List<Pawn> b) // v1.0.25 (Kaj review #18): no enumerator allocation
    {
        if (a.Count != b.Count) return false;
        for (int i = 0; i < a.Count; i++) if (!ReferenceEquals(a[i], b[i])) return false;
        return true;
    }

    public static IEnumerable<CodeInstruction> Get_Transpiler(IEnumerable<CodeInstruction> code)
    {
        var list = code.ToList();
        var asks = list.Where(c => Equals(c.operand, AccessTools.PropertyGetter(typeof(Pawn), nameof(Pawn.Dead)))).ToList();
        if (asks.Count != 1) { Aside = true; AsideWhy = "the list leaves out the dead in another way"; return list; }
        asks[0].opcode = System.Reflection.Emit.OpCodes.Call; asks[0].operand = AccessTools.Method(typeof(HeldPawnsCache), nameof(IsDead));
        return list;
    }

    public static bool IsDead(Pawn p) { bool d = p.Dead; if (d && walking && p.ParentHolder is not Corpse) dead.Add(p); return d; }

    private static bool StillSo(Entry e)
    {
        foreach (var p in e.snap) if (p.Dead) return false;
        foreach (var p in e.dead) if (!p.Dead) return false;
        return true;
    }

    private static bool Applies => S.fastHeldPawns && !Aside && Guard.Active;

    public static bool Get_Prefix(MapPawns __instance, ref List<Pawn> __result, bool __runOriginal)
    {
        if (!UnityData.IsInMainThread) return true;
        checking = walking = false; dead.Clear(); // bugcheck: ok R6 what a walk that failed left behind
        if (!__runOriginal || !Applies) return true;
        try
        {
            if (inside > 0 || !walked.TryGetValue(__instance, out var e) || e.version != version) return walking = true;
            if (!StillSo(e)) { Changes++; return walking = true; }
            if (Guard.Due()) return checking = walking = true; // walk and compare in the postfix
            var list = resultOf!(__instance);
            if (list == null) return true;
            if (!SameList(list, e.snap)) { list.Clear(); list.AddRange(e.snap); } // a caller changed the shared list
            __result = list;
            Reused++;
            return false;
        }
        catch (Exception ex) { Guard.Trip("error: " + ex.Message); return true; }
    }

    public static void Get_Postfix(MapPawns __instance, List<Pawn> __result, bool __runOriginal)
    {
        if (!UnityData.IsInMainThread) return;
        bool check = checking; checking = walking = false;
        if (!__runOriginal || !Applies || __result == null) return;
        try
        {
            if (!walked.TryGetValue(__instance, out var e)) walked[__instance] = e = new Entry();
            if (check && e.version == version && !SameList(e.snap, __result)) { Guard.Trip($"the pawns held in containers changed without a container change being seen ({e.snap.Count} → {__result.Count}); {Diff(e.snap, __result)}"); return; }
            Walks++;
            e.version = version;
            e.snap.Clear(); e.snap.AddRange(__result);
            e.dead.Clear(); e.dead.AddRange(dead); dead.Clear();
        }
        catch (Exception ex) { Guard.Trip("error: " + ex.Message); }
    }
}
