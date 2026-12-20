using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;

namespace BigMapPathing;

/// <summary>
/// v0.99.11 path search buffers sized to the path, not the map (exact, on; ADR-0043).
///
/// Found by the out-of-memory recorder (test 2026-12-10 09:22): the moment the test unpaused the freshly loaded
/// 1000x1000 map, the game process grew from 23.8 to 32.9 GB within 10 s (managed heap unchanged at ~10 GB), the PC's
/// commit charge reached its limit (48.9 of 49.1 GB), and the allocation that failed was in the game's
/// PathJobOutput.Initialize. RimWorld 1.7 gives every path search scheduled in a tick its own output, taken from a
/// pool and created when the pool is empty: a list for the finished path with room for one entry per map cell
/// (1,000,000 cells x 12 bytes = 12 MB), plus per-search state of ~3 MB (cost and blocked arrays, one entry per cell).
/// Right after loading, hundreds of pawns ask for a path in the same tick, so ~600 of these were created at once (~9 GB),
/// and the pool keeps them for the rest of the session.
///
/// 1. The path list starts with room for 1,024 cells instead of one per map cell. It is only ever filled with Add
///    (the game's FinalizePath and our search) and read by its length and items (EmitPath -> PawnPath.Initialize, the
///    "no nodes" warning); its spare room is never read. A longer path grows the list on the search thread (the
///    engine's native allocator takes a lock). Same paths. 12 MB -> 12 KB per output.
/// 2. Spare search states and outputs left in the pools are cut down to 64 each, every 250 ticks, on the main thread
///    after the tick's searches were scheduled (the pools then hold only unused ones). The game creates new ones
///    whenever the pool is empty, so this only changes when memory is allocated, not what is searched.
/// Stands aside if another mod patches PathJobOutput.Initialize, or if its code doesn't look as checked.
/// </summary>
public static class PathBuffers
{
    public const int PathCapacity = 1024, KeepSpare = 64;
    public static bool Aside;
    public static string AsideBy = "";
    public static long Trimmed;
    private static bool applied;
    private static FieldInfo? statesField, outputsField;
    private static MethodInfo? stateDispose, outputDispose;

    public static string Status => !BigMapPathingMod.Settings.smallPathBuffers ? "off in settings"
        : Aside ? "off: " + AsideBy : applied ? $"on; {Trimmed:N0} spare path search buffers freed" : "restart needed (applied at startup)"; // v1.0.23 (B17)

    public static void Apply(Harmony h)
    {
        if (!BigMapPathingMod.Settings.smallPathBuffers) return;
        var outType = AccessTools.Inner(typeof(PathFinder), "PathJobOutput");
        var stateType = AccessTools.Inner(typeof(PathFinder), "PathUniqueState");
        var init = outType == null ? null : AccessTools.Method(outType, "Initialize");
        statesField = AccessTools.Field(typeof(PathFinder), "pathUniqueStates");
        outputsField = AccessTools.Field(typeof(PathFinder), "pathJobOutputs");
        stateDispose = stateType == null ? null : AccessTools.Method(stateType, "Dispose");
        outputDispose = outType == null ? null : AccessTools.Method(outType, "Dispose");
        if (init == null || statesField == null || outputsField == null || stateDispose == null || outputDispose == null)
        { Aside = true; AsideBy = "the game's code wasn't found"; return; }
        var others = LateChecks.Others(init);
        if (others.Count > 0) { Aside = true; AsideBy = "another mod patches it (" + string.Join(", ", others) + ")"; Log.Message("[BigMapPathing] Small path buffers stand aside: " + AsideBy); return; }
        h.Patch(init, transpiler: new HarmonyMethod(typeof(PathBuffers), nameof(Init_Transpiler)));
        if (!Aside) applied = true;
        LateChecks.Add("small path buffers", () =>
        {
            if (Aside) return;
            var late = LateChecks.Others(init);
            if (late.Count == 0) return;
            // the transpiler is already in; another mod's patch on the same method is only reported (the list is
            // still filled by Add, whatever its starting room)
            Log.Message("[BigMapPathing] Small path buffers: another mod also patches PathJobOutput.Initialize (" + string.Join(", ", late) + "); our change only sets the starting room of the path list.");
        });
    }

    /// <summary>Initialize(int cells): path = new NativeList&lt;IntVec3&gt;(cells, Persistent); data = ...
    /// Exactly one "ldarg.1" directly before the allocator and the NativeList constructor stored into "path".</summary>
    public static IEnumerable<CodeInstruction> Init_Transpiler(IEnumerable<CodeInstruction> code)
    {
        var list = code.ToList();
        int hit = -1, hits = 0;
        for (int i = 0; i + 3 < list.Count; i++)
        {
            if (list[i].opcode != OpCodes.Ldarg_1) continue;
            int ctor = list.FindIndex(i + 1, c => c.opcode == OpCodes.Newobj);
            if (ctor < 0 || ctor > i + 3) continue;
            var ci = list[ctor].operand as ConstructorInfo;
            if (ci?.DeclaringType == null || !ci.DeclaringType.Name.StartsWith("NativeList")) continue;
            if (ctor + 1 >= list.Count || list[ctor + 1].opcode != OpCodes.Stfld || (list[ctor + 1].operand as FieldInfo)?.Name != "path") continue;
            hit = i; hits++;
        }
        if (hits != 1)
        {
            Aside = true; AsideBy = "the game's path output code doesn't look as checked";
            Log.Warning("[BigMapPathing] Small path buffers stand aside: " + AsideBy);
            return list;
        }
        list.InsertRange(hit + 1, new[]
        {
            new CodeInstruction(OpCodes.Ldc_I4, PathCapacity),
            new CodeInstruction(OpCodes.Call, AccessTools.Method(typeof(Math), nameof(Math.Min), new[] { typeof(int), typeof(int) })),
        });
        return list;
    }

    // v1.0.23 (audit B4): the pools (readonly fields: the same objects for the PathFinder's life) and the fewest spares
    // seen after scheduling during the current 250-tick window
    private sealed class Next { public int tick; public ICollection? states, outputs; public int minStates = int.MaxValue, minOutputs = int.MaxValue; }
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<PathFinder, Next> nextTrim = new();

    /// <summary>Main thread, from Patches.Tick_Postfix (after PathFinderTick scheduled its searches).</summary>
    public static void AfterTick(PathFinder pf)
    {
        if (!applied || Aside || !BigMapPathingMod.Settings.smallPathBuffers) return;
        int now = Find.TickManager.TicksGame;
        var next = nextTrim.GetOrCreateValue(pf);
        try
        {
            next.states ??= statesField!.GetValue(pf) as ICollection;
            next.outputs ??= outputsField!.GetValue(pf) as ICollection;
            if (next.states != null && next.states.Count < next.minStates) next.minStates = next.states.Count;
            if (next.outputs != null && next.outputs.Count < next.minOutputs) next.minOutputs = next.outputs.Count;
            if (now < next.tick && next.tick - now <= 250) return;
            next.tick = now + 250;
            // v1.0.23 (audit B4): free only spares that stayed unused for the whole window, beyond 64. Before, every
            // spare beyond 64 was freed, so a map that steadily schedules more than 64 searches per tick freed ~3 MB
            // states that the game made again a tick later. The post-load burst is still freed, one or two windows later.
            Trim(next.states, stateDispose!, next.minStates);
            Trim(next.outputs, outputDispose!, next.minOutputs);
            next.minStates = next.minOutputs = int.MaxValue;
        }
        catch (Exception e) { Aside = true; AsideBy = "freeing spare buffers failed: " + e.Message; Log.Warning("[BigMapPathing] Small path buffers: " + AsideBy); }
    }

    private static readonly Dictionary<Type, MethodInfo> dequeue = new();

    private static void Trim(ICollection? c, MethodInfo dispose, int unusedAllWindow)
    {
        if (c == null) return;
        int extra = Math.Min(c.Count, unusedAllWindow) - KeepSpare;
        if (extra <= 0) return;
        var qt = c.GetType();
        if (!dequeue.TryGetValue(qt, out var dq)) dequeue[qt] = dq = qt.GetMethod("Dequeue")!;
        object queue = c;
        for (int i = 0; i < extra; i++)
        {
            object item = dq.Invoke(queue, null)!;
            dispose.Invoke(item, null); // a boxed copy: frees the same native memory
            Trimmed++;
        }
    }
}
