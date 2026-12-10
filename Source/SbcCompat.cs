using System;
using System.Collections.Generic;
using RimWorld;

namespace BigMapPathing;

/// <summary>
/// v0.99.5 Compatibility tab, Simple Baby Carry (b4ttl3m3ds.simplebabycarry): the work search pawn filter (ADR-0036)
/// runs alongside its patches on breastfeeding and tending (exact, Auto). Read from its 1.7 DLL (2026-12-09):
///  - WorkGiver_Tend.HasJobOnThing postfix (AllowBabyInCrib): can turn a "no" into "yes" only for a baby for whom
///    HealthAIUtility.ShouldBeTendedNowByPlayer is true, which is the test the filter keeps; otherwise it only says no.
///  - WorkGiver_Breastfeed JobOnThing / HasJobOnThing prefixes and postfix (SkipCustomCarried): they only ever set the
///    result to null/false (skip a baby carried by their system, or claimed by another feeder).
/// Not included: bottle feeding (their PreferMother postfix can redirect the job), which keeps standing aside. The
/// filter's self-check compares with the job check including their patches, so a mismatch still turns it off.
/// </summary>
public static class SbcCompat
{
    public const string Owner = "b4ttl3m3ds.simplebabycarry";
    private static readonly Type[] Types = { typeof(WorkGiver_Breastfeed), typeof(WorkGiver_TendOther), typeof(WorkGiver_TendOtherUrgent),
        typeof(WorkGiver_TendOther_Humanlike), typeof(WorkGiver_TendOther_Animal) };

    /// <summary>Before WorkScanFilter.Apply's stand-aside check (both run when loading finishes; this one is queued first).</summary>
    public static void Register()
    {
        if (!BigMapPathingMod.Settings.compatSbcWorkScan) return;
        foreach (var t in Types)
        {
            if (!WorkScanFilter.ReviewedOwners.TryGetValue(t, out var set)) WorkScanFilter.ReviewedOwners[t] = set = new HashSet<string>();
            set.Add(Owner);
        }
    }
}
