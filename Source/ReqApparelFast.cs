using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorld;
using Verse;

namespace BigMapPathing;

/// <summary>
/// v0.94 required clothes for new pawns, narrowed first (exact). Idea from WOWGAG's Performance Patch
/// ("Pre-filter required apparel candidates"), our own code.
///
/// PawnApparelGenerator.GenerateSpecificRequiredApparel picks each item a pawn kind must wear from
/// allApparelPairs (every apparel x material pair in the game; tens of thousands with big mod lists) with
/// Where(check).TryRandomElementByWeight(...), and it does that on every outfit attempt. The check starts with two
/// tests that depend only on the requirement and the apparel def (ApparelRequirementTagsMatch,
/// ApparelRequirementHandlesThing). Here the list handed to Where is, per requirement, only the pairs passing those
/// two tests, in the same order, so Where yields exactly the same pairs and the weighted pick draws exactly the same
/// random numbers: same outfit, bit for bit. The narrowed lists are rebuilt when the pair list changes.
/// v1.0.5 fix: a requirement with alternate tag choices is left to the game. For those, ApparelRequirementTagsMatch
/// rolls Rand.Value against each choice's chance (IL: the TagChance lambda), so the test is random: narrowing cached one
/// roll and changed the random numbers drawn. Found by the self-check in the 2026-12-15 end-game run (0 vs 1 pairs).
/// Stands aside if another mod patches that method, its check or the two tests; checks itself now and then.
/// </summary>
public static class ReqApparelFast
{
    private static BigMapPathingSettings S => BigMapPathingMod.Settings;
    public static long Narrowed, Built, LeftToGame;
    public static bool Aside;
    public static string AsideWhy = "";
    public static readonly Guard Guard = MakeGuard();
    private static Guard MakeGuard()
    {
        var g = Guard.Add("Required clothes for new pawns: narrowed first");
        g.StatusText = () => !S.fastReqApparel ? "off in settings" : Aside ? "off: " + AsideWhy
            : !g.Active ? "turned itself off: " + g.Tripped : S.selfChecks ? $"on, {g.Checks} self-checks passed" : "on (self-checks off)";
        return g;
    }

    private static FieldInfo? pairsField;
    private static Type? closureType;
    private static AccessTools.FieldRef<object, List<SpecificApparelRequirement>>? attOf;
    private static AccessTools.FieldRef<object, int>? iOf;
    private static AccessTools.FieldRef<List<ThingStuffPair>, int>? versionOf;
    private static Func<SpecificApparelRequirement, ThingDef, bool>? tagsMatch, handles;
    private static readonly Dictionary<SpecificApparelRequirement, List<ThingStuffPair>> cache = new(); // bugcheck: ok R8 def data only (requirements and pairs), rebuilt when the pair list changes
    private static List<ThingStuffPair>? cacheFor; // bugcheck: ok R8 the game's static pair list
    private static int cacheCount = -1, cacheVersion = -1;

    public static void Apply(Harmony h)
    {
        var t = typeof(PawnApparelGenerator);
        var m = AccessTools.DeclaredMethod(t, "GenerateSpecificRequiredApparel");
        pairsField = AccessTools.Field(t, "allApparelPairs");
        var dc = t.GetNestedTypes(BindingFlags.NonPublic | BindingFlags.Public).FirstOrDefault(x =>
            x.GetField("att", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic) != null
            && x.GetField("i", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic) != null
            && x.GetMethods(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.DeclaredOnly).Any(y => y.Name.Contains("GenerateSpecificRequiredApparel")));
        var tm = AccessTools.Method(t, "ApparelRequirementTagsMatch");
        var hm = AccessTools.Method(t, "ApparelRequirementHandlesThing");
        if (m == null || pairsField == null || dc == null || tm == null || hm == null || pairsField.FieldType != typeof(List<ThingStuffPair>))
        {
            Aside = true; AsideWhy = "the game's code looks different";
            Log.Message("[BigMapPathing] Required clothes narrowed first: " + AsideWhy);
            return;
        }
        closureType = dc;
        attOf = AccessTools.FieldRefAccess<object, List<SpecificApparelRequirement>>(AccessTools.Field(dc, "att"));
        iOf = AccessTools.FieldRefAccess<object, int>(AccessTools.Field(dc, "i"));
        try { versionOf = AccessTools.FieldRefAccess<List<ThingStuffPair>, int>("_version"); } catch { versionOf = null; }
        tagsMatch = AccessTools.MethodDelegate<Func<SpecificApparelRequirement, ThingDef, bool>>(tm);
        handles = AccessTools.MethodDelegate<Func<SpecificApparelRequirement, ThingDef, bool>>(hm);
        h.Patch(m, transpiler: new HarmonyMethod(typeof(ReqApparelFast), nameof(Transpiler)));
        var check = dc.GetMethods(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.DeclaredOnly).FirstOrDefault(y => y.Name.Contains("GenerateSpecificRequiredApparel") && y.ReturnType == typeof(bool));
        watched = new MethodBase?[] { m, check, tm, hm };
        LongEventHandler.ExecuteWhenFinished(CheckOthers);
        LateChecks.Add("required clothes narrowed first", CheckOthers); // again at game start: mods with startup classes patch after loading
    }

    private static MethodBase?[] watched = new MethodBase?[0];
    private static void CheckOthers()
    {
        var others = watched.Where(x => x != null).Select(x => Harmony.GetPatchInfo(x!)).Where(i => i != null)
            .SelectMany(i => i!.Owners).Where(o => !o.StartsWith("gabri.bigmappathing")).Distinct().ToList();
        if (others.Count > 0 && !Aside)
        {
            Aside = true; AsideWhy = "another mod patches the required-clothes code (" + string.Join(", ", others) + ")";
            Log.Message("[BigMapPathing] Required clothes narrowed first: stands aside, " + AsideWhy);
        }
    }

    // Every `ldsfld allApparelPairs` becomes `ldloc <closure>; call Narrow(object)` (the closure holds the requirement
    // list and index). v1.0.25 (audit C2-16): the closure's local is found (newobj of its class, then stloc), not
    // assumed to be local 0. v1.0.25 (audit C2-2): no throw on a different shape (Harmony re-runs transpilers whenever
    // any mod patches the method; a throw would fail that mod's patch): stand aside and leave the code unchanged.
    public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
    {
        var list = instructions.ToList();
        var orig = list.Select(c => c.Clone()).ToList();
        Type? dc = closureType;
        CodeInstruction? loadClosure = null;
        for (int k = 0; k + 1 < list.Count && loadClosure == null; k++)
            if (list[k].opcode == OpCodes.Newobj && list[k].operand is ConstructorInfo ci && ci.DeclaringType == dc && list[k + 1].IsStloc())
                loadClosure = StoreToLoad(list[k + 1]);
        int n = 0;
        if (loadClosure != null)
            for (int k = 0; k < list.Count; k++)
            {
                if (list[k].opcode == OpCodes.Ldsfld && list[k].operand is FieldInfo f && f == pairsField)
                {
                    var ld = new CodeInstruction(loadClosure.opcode, loadClosure.operand) { labels = list[k].labels, blocks = list[k].blocks };
                    list[k] = new CodeInstruction(OpCodes.Call, AccessTools.Method(typeof(ReqApparelFast), nameof(Narrow)));
                    list.Insert(k, ld);
                    k++; n++;
                }
            }
        if (n != 1)
        {
            if (!Aside) { Aside = true; AsideWhy = loadClosure == null ? "the requirement closure wasn't found" : $"expected one read of the pair list, found {n}"; Log.Message("[BigMapPathing] Required clothes narrowed first: stands aside, " + AsideWhy); }
            return orig;
        }
        return list;
    }

    private static CodeInstruction? StoreToLoad(CodeInstruction st)
    {
        if (st.opcode == OpCodes.Stloc_0) return new CodeInstruction(OpCodes.Ldloc_0);
        if (st.opcode == OpCodes.Stloc_1) return new CodeInstruction(OpCodes.Ldloc_1);
        if (st.opcode == OpCodes.Stloc_2) return new CodeInstruction(OpCodes.Ldloc_2);
        if (st.opcode == OpCodes.Stloc_3) return new CodeInstruction(OpCodes.Ldloc_3);
        if (st.opcode == OpCodes.Stloc_S) return new CodeInstruction(OpCodes.Ldloc_S, st.operand);
        if (st.opcode == OpCodes.Stloc) return new CodeInstruction(OpCodes.Ldloc, st.operand);
        return null;
    }

    public static List<ThingStuffPair> Narrow(object state)
    {
        var full = pairsField!.GetValue(null) as List<ThingStuffPair>;
        if (full == null) return null!; // the game's own null (it would fail the same way)
        if (!S.fastReqApparel || Aside || !Guard.Active || state == null || !UnityData.IsInMainThread) return full;
        try
        {
            var att = attOf!(state);
            int i = iOf!(state);
            if (att == null || i < 0 || i >= att.Count || att[i] == null) return full;
            var req = att[i];
            if (!req.AlternateTagChoices.NullOrEmpty()) { LeftToGame++; return full; } // random test: the game's full list
            int ver = versionOf != null ? versionOf(full) : 0;
            if (!ReferenceEquals(full, cacheFor) || full.Count != cacheCount || ver != cacheVersion)
            {
                cache.Clear(); cacheFor = full; cacheCount = full.Count; cacheVersion = ver; // bugcheck: ok R6 rebuilt only when the game's pair list changed
            }
            if (!cache.TryGetValue(req, out var narrow)) { cache[req] = narrow = Build(full, req); Built++; }
            if (Guard.Due())
            {
                var fresh = Build(full, req);
                bool same = fresh.Count == narrow.Count;
                for (int k = 0; same && k < fresh.Count; k++)
                    same = fresh[k].thing == narrow[k].thing && fresh[k].stuff == narrow[k].stuff;
                if (!same)
                {
                    var a = fresh.Select(p => p.thing?.defName).ToList(); var b = narrow.Select(p => p.thing?.defName).ToList();
                    Guard.Trip($"narrowed list for a {req.RequiredTag ?? req.ApparelDef?.defName ?? "requirement"} changed without the pair list changing ({narrow.Count} vs {fresh.Count}; apparel {string.Join(", ", a.Except(b).Concat(b.Except(a)).Distinct().Take(5))})");
                    return full;
                }
            }
            Narrowed++;
            return narrow;
        }
        catch (Exception e) { Guard.Trip("error: " + e.Message); return full; }
    }

    private static List<ThingStuffPair> Build(List<ThingStuffPair> full, SpecificApparelRequirement req)
    {
        var r = new List<ThingStuffPair>();
        foreach (var p in full)
            if (tagsMatch!(req, p.thing) && handles!(req, p.thing)) r.Add(p);
        return r;
    }
}
