using System;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using Verse;
using Verse.AI;

namespace BigMapPathing;

/// <summary>
/// v1.0.43 (ADR-0078) trim, off by default. A meditating colonist runs the game's "stop meditating?" check every tick:
/// "can I still meditate" (rest, food, ...) and "is it still safe here" (fallout, haze, temperature danger, vacuum).
/// The safety part works out the colonist's safe temperature range from two stats each tick (measured 21 Dec: about
/// 49 us per meditator per tick, half the cost of meditating). With this on the check runs every N ticks, spread over
/// pawns. A meditator can notice danger, hunger or exhaustion up to N ticks later. Everything else about meditating
/// (psyfocus, joy, learning, the job's own length) is untouched.
/// </summary>
public static class MeditateTrim
{
    public static long Skipped;
    public static string Status = "not hooked";

    public static void Apply(Harmony h)
    {
        // The check is a lambda the game builds in JobDriver_Meditate.MakeNewToils. It is found by what it calls,
        // not by its compiler name, and only an instance method of the driver itself is used (it needs the pawn).
        MethodBase? target = null;
        var can = AccessTools.Method(typeof(MeditationUtility), nameof(MeditationUtility.CanMeditateNow));
        var safe = AccessTools.Method(typeof(MeditationUtility), nameof(MeditationUtility.SafeEnvironmentalConditions));
        foreach (var m in LateChecks.HelpersOf(typeof(JobDriver_Meditate), "MakeNewToils"))
        {
            if (m.IsStatic || m.DeclaringType != typeof(JobDriver_Meditate) || m.GetParameters().Length != 0
                || (m as MethodInfo)?.ReturnType != typeof(bool)) continue;
            var calls = PatchProcessor.GetOriginalInstructions(m).Select(i => i.operand).OfType<MethodBase>().ToList();
            if (calls.Contains(can) && calls.Contains(safe)) { target = m; break; }
        }
        if (target == null) { Status = "not used: the game's meditation check wasn't found"; Log.Warning("[BigMapPathing] Meditation check trim: " + Status); return; }
        h.Patch(target, prefix: new HarmonyMethod(typeof(MeditateTrim), nameof(Prefix)));
        Status = "hooked";
    }

    public static bool Prefix(JobDriver __instance, ref bool __result, bool __runOriginal)
    {
        if (!__runOriginal) return false;
        try
        {
            int n = BigMapPathingMod.Settings.meditateCheckTicks;
            var p = __instance.pawn;
            if (n <= 1 || p == null || !UnityData.IsInMainThread || p.IsHashIntervalTick(n)) return true;
            Skipped++;
            __result = false; // "don't stop": the check runs on this pawn's next interval tick
            return false;
        }
        catch (Exception e) { Log.ErrorOnce("[BigMapPathing] Meditation check trim: " + e, 0x5eed78); return true; }
    }
}
