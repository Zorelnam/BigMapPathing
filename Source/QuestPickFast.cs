using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using RimWorld;
using Verse;

namespace BigMapPathing;

/// <summary>
/// v0.84 faster random quest pick (idea from Hard RimWorld Optimization, our own code). To pick a random quest the
/// game first test-runs EVERY randomly selectable quest (QuestScriptDef.CanRun: a dry run of the quest generator,
/// which may search the map), keeps the ones that could run, then picks one of those by weight. Only one is used.
///
/// Here a quest is picked by weight first and only that one is test-run; if it can't run, it is dropped and the pick
/// is repeated among the rest, until one runs or none are left. This gives every quest exactly the same chance as the
/// game's way (picking by weight among the quests that can run), with usually one or two test runs instead of all of
/// them. The random numbers drawn differ, so a given save won't roll the same quest as in vanilla. Same structure as
/// the game: first with the population-increasing coin flip, then (if that found nothing) without.
/// Stands aside if another mod patches the chooser.
/// </summary>
public static class QuestPickFast
{
    private static BigMapPathingSettings S => BigMapPathingMod.Settings;
    public static bool Aside;
    public static long Picks, TestRuns, TestRunsSaved;
    public static string AsideBy = "";

    public static void Apply(Harmony h) => LongEventHandler.ExecuteWhenFinished(() =>
    {
        try
        {
            var choose = AccessTools.Method(typeof(NaturalRandomQuestChooser), nameof(NaturalRandomQuestChooser.ChooseNaturalRandomQuest));
            if (choose == null) { Aside = true; return; }
            var methods = new List<System.Reflection.MethodBase> { choose };
            // the game's local function and lambdas live in compiler-made nested classes
            foreach (var nested in typeof(NaturalRandomQuestChooser).GetNestedTypes(AccessTools.all))
                methods.AddRange(nested.GetMethods(AccessTools.allDeclared).Where(m => m.Name.Contains("ChooseNaturalRandomQuest")));
            var others = methods.SelectMany(m => Harmony.GetPatchInfo(m)?.Owners ?? Enumerable.Empty<string>())
                .Where(o => !o.StartsWith("gabri.bigmappathing")).Distinct().ToList();
            if (others.Count > 0)
            {
                Aside = true; AsideBy = string.Join(", ", others);
                Log.Message("[BigMapPathing] Faster random quest pick stands aside: the chooser is patched by " + AsideBy);
                return;
            }
            // just below Priority.First, so the storyteller profiler's timer (Priority.First) starts before our pick runs
            h.Patch(choose, prefix: new HarmonyMethod(typeof(QuestPickFast), nameof(Prefix)) { priority = Priority.First - 1 });
            // v0.94.4: again at game start, for mods that patch from startup classes (only turns it off)
            LateChecks.Add("faster random quest pick", () =>
            {
                if (Aside) return;
                var late = methods.SelectMany(m => Harmony.GetPatchInfo(m)?.Owners ?? Enumerable.Empty<string>())
                    .Where(o => !o.StartsWith("gabri.bigmappathing")).Distinct().ToList();
                if (late.Count == 0) return;
                Aside = true; AsideBy = string.Join(", ", late);
                Log.Message("[BigMapPathing] Faster random quest pick stands aside (seen at game start): the chooser is patched by " + AsideBy);
            });
        }
        catch (Exception e) { Aside = true; Log.Warning($"[BigMapPathing] Faster random quest pick off: {e.Message}"); }
    });

    public static string Status => !S.fastQuestPick ? "off in settings" : Aside ? "off: another mod patches the quest chooser (" + AsideBy + ")"
        : $"on: {Picks:N0} picks, {TestRuns:N0} test runs, {TestRunsSaved:N0} test runs saved";


    public static bool Prefix(float points, IIncidentTarget target, ref QuestScriptDef? __result, bool __runOriginal)
    {
        if (!__runOriginal || !S.fastQuestPick || Aside || !UnityData.IsInMainThread) return true;
        try
        {
            bool incPop = Rand.Chance(NaturalRandomQuestChooser.PopulationIncreasingQuestChance());
            Picks++;
            if (TryGet(incPop, points, target, out var q) || (incPop && TryGet(false, points, target, out q))) { __result = q; return false; }
            __result = null;
            return false;
        }
        catch (Exception e)
        {
            Log.ErrorOnce($"[BigMapPathing] Faster random quest pick failed, using the game's: {e}", 0x7E57C4);
            Aside = true;
            return true;
        }
    }

    private static bool TryGet(bool incPop, float points, IIncidentTarget target, out QuestScriptDef? result)
    {
        result = null;
        // local lists: a quest's test run could, in principle, pick a random quest itself (re-entry)
        var cand = new List<QuestScriptDef>();
        var weights = new List<float>();
        var story = target.StoryState;
        float total = 0f;
        foreach (var def in DefDatabase<QuestScriptDef>.AllDefs)
        {
            if (!def.IsRootRandomSelected || def.rootIncreasesPopulation != incPop) continue;
            float w = NaturalRandomQuestChooser.GetNaturalRandomSelectionWeight(def, points, story);
            if (!(w > 0f)) continue; // zero (or bad) weight: the game could never pick it either
            cand.Add(def); weights.Add(w); total += w;
        }
        int n = cand.Count, tested = 0;
        try
        {
            while (cand.Count > 0 && total > 0f)
            {
                // the game's weighted pick: a random point along the summed weights
                float r = Rand.Value * total;
                int i = 0;
                for (; i < cand.Count - 1; i++)
                {
                    r -= weights[i];
                    if (r <= 0f) break;
                }
                var def = cand[i];
                tested++;
                if (def.CanRun(points, target)) { result = def; return true; }
                total -= weights[i];
                cand.RemoveAt(i); weights.RemoveAt(i);
                if (cand.Count > 0 && total <= 0f) total = weights.Sum(); // rounding drift
            }
            return false;
        }
        finally
        {
            TestRuns += tested;
            TestRunsSaved += n - tested;
        }
    }
}
