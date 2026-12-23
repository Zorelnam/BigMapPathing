using System.Collections.Generic;
using HarmonyLib;
using RimWorld;
using RimWorld.Planet;
using Verse;

namespace BigMapPathing;

/// <summary>
/// v0.27 idle ideologies. Every tick each ideology ticks all its
/// precepts: roles recheck whether they are active, rituals check their obligations. For the dozens of
/// ideologies that belong only to far-away factions and have nobody on any of our maps that work changes
/// nothing we can see (measured 0.044 ms per tick for all ideologies).
///
/// An ideology keeps ticking every tick if the player's faction has it, or any pawn on a map, in a
/// caravan or in a travelling shuttle/pod believes in it (rechecked every 250 ticks). The rest tick once
/// every 2000 ticks so their role and ritual state never goes far out of date.
/// v1.0.60: the game's loop is handed only the ones that tick (asking each of 52 whether to skip it still cost 0.016 ms).
/// </summary>
public static class IdeoTrims
{
    public static long Skipped;
    private static readonly List<Ideo> live = new();
    private static readonly HashSet<Ideo> used = new();
    private static List<Ideo>? builtFor; // the game's own list: another one after another save is loaded
    private static int builtAt = -99999, builtCount;
    private static string aside = "";

    public static void Apply(Harmony h)
    {
        h.Patch(AccessTools.Method(typeof(IdeoManager), nameof(IdeoManager.IdeoManagerTick)), transpiler: new HarmonyMethod(typeof(IdeoTrims), nameof(Transpiler)));
        void Others() => aside = string.Join(", ", LateChecks.Others(AccessTools.Method(typeof(Ideo), nameof(Ideo.IdeoTick))));
        Others();
        LateChecks.Add("idle ideologies", Others);
    }

    public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> code) => WorldTurns.After(code, typeof(IdeoTrims), "ideos", nameof(Now), 2);

    /// <summary>The ideologies that tick now, in the game's order. Asked by the loop's condition and its body.</summary>
    public static List<Ideo> Now(List<Ideo> all)
    {
        int now = Find.TickManager.TicksGame;
        if (now % 2000 == 0 || aside.Length > 0) return all;
        if (now - builtAt >= 250 || now < builtAt // bugcheck: ok R2 guarded by now < builtAt
             || all.Count != builtCount || !ReferenceEquals(builtFor, all)) Rebuild(all, now);
        return live;
    }

    private static void Rebuild(List<Ideo> all, int now)
    {
        if (ReferenceEquals(builtFor, all) && now > builtAt) Skipped += (long)(now - builtAt) * (builtCount - live.Count);
        builtAt = now;
        builtFor = all;
        builtCount = all.Count;
        used.Clear();
        var player = Faction.OfPlayerSilentFail;
        if (player?.ideos != null) foreach (var i in player.ideos.AllIdeos) used.Add(i);
        foreach (Map map in Find.Maps)
            foreach (Pawn p in map.mapPawns.AllPawnsSpawned)
                if (p.Ideo != null) used.Add(p.Ideo);
        foreach (Pawn p in PawnsFinder.AllCaravansAndTravellingTransporters_Alive)
            if (p.Ideo != null) used.Add(p.Ideo);
        live.Clear();
        foreach (var i in all) if (used.Contains(i)) live.Add(i);
        used.Clear();
    }
}
