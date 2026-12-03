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
/// </summary>
public static class IdeoTrims
{
    public static long Skipped;
    private static readonly HashSet<Ideo> live = new();
    private static int builtAt = -99999;
    private static Game? builtFor; // v0.35.3: rebuild at once after another save is loaded

    public static void Apply(Harmony h)
    {
        h.Patch(AccessTools.Method(typeof(Ideo), nameof(Ideo.IdeoTick)), prefix: new HarmonyMethod(typeof(IdeoTrims), nameof(Prefix)));
    }

    public static bool Prefix(Ideo __instance, bool __runOriginal)
    {
        if (!__runOriginal) return false;
        if (!BigMapPathingMod.Settings.idleIdeoSkip || !UnityData.IsInMainThread) return true;
        int now = Find.TickManager.TicksGame;
        if (now % 2000 == 0) return true;
        if (now - builtAt >= 250 || now < builtAt // bugcheck: ok R2 guarded by now < builtAt
             || !ReferenceEquals(builtFor, Current.Game)) Rebuild(now);
        if (live.Contains(__instance)) return true;
        Skipped++;
        return false;
    }

    private static void Rebuild(int now)
    {
        builtAt = now;
        builtFor = Current.Game;
        live.Clear();
        var player = Faction.OfPlayerSilentFail;
        if (player?.ideos != null) foreach (var i in player.ideos.AllIdeos) live.Add(i);
        foreach (Map map in Find.Maps)
            foreach (Pawn p in map.mapPawns.AllPawnsSpawned)
                if (p.Ideo != null) live.Add(p.Ideo);
        foreach (Pawn p in PawnsFinder.AllCaravansAndTravellingTransporters_Alive)
            if (p.Ideo != null) live.Add(p.Ideo);
    }
}
