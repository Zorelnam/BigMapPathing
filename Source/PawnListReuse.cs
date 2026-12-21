using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using RimWorld.Planet;
using Verse;

namespace BigMapPathing;

/// <summary>
/// v0.94 all-characters list reused while a pawn is generated (exact). Idea from WOWGAG's Performance Patch
/// ("Reuse the all-characters list while generating a character"), our own code.
///
/// PawnsFinder.AllMapsWorldAndTemporary_AliveOrDead rebuilds a list of every pawn (maps, world alive and dead,
/// caravans, transporters, temporary holders, the gravship) each time it's read, and pawn generation reads it
/// repeatedly (relations, names). While a pawn is being generated the list is now built once and handed out again,
/// until a pawn is added to or removed from the world or a map (WorldPawns.AddPawn/RemovePawn,
/// MapPawns.RegisterPawn/DeRegisterPawn) or a pawn dies (Pawn.Kill), which drops it. Same pawns, same order. Main thread only; checks itself
/// against a fresh list now and then; stands aside if another mod patches the getter.
/// </summary>
public static class PawnListReuse
{
    private static BigMapPathingSettings S => BigMapPathingMod.Settings;
    public static long Reused, Builds;
    public static bool Aside;
    public static string AsideWhy = "";
    public static readonly Guard Guard = MakeGuard();
    private static Guard MakeGuard()
    {
        var g = Guard.Add("New pawns: all-characters list reused");
        g.StatusText = () => !S.fastPawnListGen ? "off in settings" : Aside ? "off: " + AsideWhy
            : !g.Active ? "turned itself off: " + g.Tripped : S.selfChecks ? $"on, {g.Checks} self-checks passed" : "on (self-checks off)";
        return g;
    }

    private static int depth;
    private static bool valid, checking;
    // Never changed in place once handed out (a caller may still be going through it): a rebuild makes a new list.
    private static List<Pawn>? cached; // dropped when the outermost pawn generation ends (and by GameReset)

    public static void Apply(Harmony h)
    {
        var getter = AccessTools.PropertyGetter(typeof(PawnsFinder), nameof(PawnsFinder.AllMapsWorldAndTemporary_AliveOrDead));
        var gen = AccessTools.Method(typeof(PawnGenerator), nameof(PawnGenerator.GeneratePawn), new[] { typeof(PawnGenerationRequest) });
        if (getter == null || gen == null || getter.ReturnType != typeof(List<Pawn>))
        {
            Aside = true; AsideWhy = "the game's code looks different";
            return;
        }
        h.Patch(gen, prefix: new HarmonyMethod(typeof(PawnListReuse), nameof(Gen_Prefix)) { priority = Priority.First },
            finalizer: new HarmonyMethod(typeof(PawnListReuse), nameof(Gen_Finalizer)) { priority = Priority.Last });
        h.Patch(getter, prefix: new HarmonyMethod(typeof(PawnListReuse), nameof(Get_Prefix)) { priority = Priority.First },
            postfix: new HarmonyMethod(typeof(PawnListReuse), nameof(Get_Postfix)) { priority = Priority.Last });
        var drop = new HarmonyMethod(typeof(PawnListReuse), nameof(Drop_Postfix));
        foreach (var (ty, mn) in new[] { (typeof(WorldPawns), "AddPawn"), (typeof(WorldPawns), "RemovePawn"), (typeof(MapPawns), "RegisterPawn"), (typeof(MapPawns), "DeRegisterPawn"), (typeof(Pawn), "Kill") })
            if (AccessTools.Method(ty, mn) == null) { Aside = true; AsideWhy = $"{ty.Name}.{mn} not found"; return; }
        h.Patch(AccessTools.Method(typeof(WorldPawns), "AddPawn"), postfix: drop);
        h.Patch(AccessTools.Method(typeof(WorldPawns), "RemovePawn"), postfix: drop);
        h.Patch(AccessTools.Method(typeof(MapPawns), "RegisterPawn"), postfix: drop);
        h.Patch(AccessTools.Method(typeof(MapPawns), "DeRegisterPawn"), postfix: drop);
        // review 2026-12-08: a pawn dying moves from the alive part of the list to the dead part (order changes)
        h.Patch(AccessTools.Method(typeof(Pawn), nameof(Pawn.Kill)), postfix: drop);
        watched = getter;
        LongEventHandler.ExecuteWhenFinished(CheckOthers);
        LateChecks.Add("all-characters list reuse", CheckOthers); // again at game start: mods with startup classes patch after loading
    }

    private static MethodBase? watched;
    private static void CheckOthers()
    {
        var info = watched == null ? null : Harmony.GetPatchInfo(watched);
        var others = info == null ? new List<string>() : info.Owners.Where(o => !o.StartsWith("gabri.bigmappathing")).Distinct().ToList();
        if (others.Count > 0 && !Aside)
        {
            Aside = true; AsideWhy = "another mod patches the all-characters list (" + string.Join(", ", others) + ")";
            Log.Message("[BigMapPathing] New pawns, all-characters list reuse: stands aside, " + AsideWhy);
        }
    }

    public static void Gen_Prefix(bool __runOriginal, out bool __state)
    {
        __state = __runOriginal && UnityData.IsInMainThread;
        if (__state) depth++;
    }

    public static Exception? Gen_Finalizer(bool __state, Exception? __exception)
    {
        if (__state && --depth <= 0) { depth = 0; valid = false; cached = null; }
        return __exception;
    }

    public static void Drop_Postfix() { valid = false; }

    public static bool Get_Prefix(ref List<Pawn> __result, bool __runOriginal)
    {
        checking = false;
        if (!__runOriginal || depth <= 0 || !S.fastPawnListGen || Aside || !Guard.Active || !UnityData.IsInMainThread) return true;
        try
        {
            if (!valid || cached == null) return true; // the game builds it; the postfix keeps a copy
            if (Guard.Due()) { checking = true; return true; } // the game builds it again; the postfix compares
            Reused++;
            __result = cached;
            return false;
        }
        catch (System.Exception e) { checking = false; return Guard.Failed(e); } // v1.0.33 (K5): an error in our code switches it off; the game's code runs
    }

    public static void Get_Postfix(List<Pawn> __result, bool __runOriginal)
    {
        if (!__runOriginal || depth <= 0 || !S.fastPawnListGen || Aside || !Guard.Active || __result == null || !UnityData.IsInMainThread) { checking = false; return; }
        if (checking)
        {
            checking = false;
            var old = cached;
            bool same = old != null && __result.Count == old.Count;
            for (int i = 0; same && i < old!.Count; i++) same = ReferenceEquals(__result[i], old[i]);
            if (!same) { Guard.Trip($"the list changed during pawn generation without a world or map pawn being added or removed ({old?.Count ?? 0} vs {__result.Count})"); valid = false; cached = null; return; }
        }
        cached = new List<Pawn>(__result);
        valid = true;
        Builds++;
    }
}
