using System;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;

namespace BigMapPathing;

/// <summary>
/// v0.79 Compatibility: Dubs Bad Hygiene. Its map tick visits ~600 cells per tick on a 1000x1000 map (like the game's
/// ground weather) and calls spreadSewage(c, cIndex, ...) for each. That method first creates a small helper object
/// (a closure) and only then checks the cell's sewage: if it is zero or less, it sets it to 0 and returns. On a
/// map with little sewage that is ~600 throwaway objects per tick, several MB per second at high speed, which feeds
/// the garbage collector. Here the same check runs first, without the object: same result, nothing allocated.
/// Only installed when the method's start looks exactly like that (checked in its code at startup).
/// </summary>
public static class DbhCompat
{
    private static Func<object, float[]?>? sewageGrid;
    public static long Skipped;
    public static string Status = "Dubs Bad Hygiene not loaded";

    public static void Apply(Harmony h)
    {
        var comp = AccessTools.TypeByName("DubsBadHygiene.MapComponent_Hygiene");
        if (comp == null) return;
        var m = AccessTools.Method(comp, "spreadSewage");
        var gridField = AccessTools.Field(comp, "SewageGrid");
        var arrField = gridField == null ? null : AccessTools.Field(gridField.FieldType, "Grid");
        if (m == null || arrField == null || arrField.FieldType != typeof(float[]) || m.GetParameters().Length < 2 || m.GetParameters()[1].ParameterType != typeof(int))
        { Status = "off: Dubs Bad Hygiene's code looks different"; return; }
        if (!StartsWithEmptyCheck(m, gridField!, arrField)) { Status = "off: Dubs Bad Hygiene's sewage code looks different"; return; }
        var o = Expression.Parameter(typeof(object), "o");
        var g = Expression.Field(Expression.Convert(o, comp), gridField!);
        sewageGrid = Expression.Lambda<Func<object, float[]?>>(
            Expression.Condition(Expression.Equal(g, Expression.Constant(null, gridField!.FieldType)), Expression.Constant(null, typeof(float[])), Expression.Field(g, arrField)), o).Compile();
        h.Patch(m, prefix: new HarmonyMethod(typeof(DbhCompat), nameof(Prefix)) { priority = Priority.First });
        Status = "on";
    }

    // The method must open with: [helper object setup] ... SewageGrid.Grid[cInt] ... ldc.r4 0 ; bgt.un ; then
    // SewageGrid.Grid[cInt] = 0 ; ret — i.e. "if (!(sewage > 0)) { sewage = 0; return; }" before anything else happens.
    private static bool StartsWithEmptyCheck(MethodInfo m, FieldInfo grid, FieldInfo arr)
    {
        try
        {
            var code = PatchProcessor.GetOriginalInstructions(m).Where(c => c.opcode != OpCodes.Nop).ToList();
            int b = code.FindIndex(c => c.opcode == OpCodes.Bgt_Un || c.opcode == OpCodes.Bgt_Un_S);
            if (b < 3 || b > 25) return false;
            if (!(code[b - 1].opcode == OpCodes.Ldc_R4 && Convert.ToSingle(code[b - 1].operand) == 0f && code[b - 2].opcode == OpCodes.Ldelem_R4)) return false;
            // before the check: only the helper object being made and filled (no calls, no other stores)
            for (int i = 0; i < b; i++)
            {
                var op = code[i].opcode;
                if (op == OpCodes.Call || op == OpCodes.Callvirt || op == OpCodes.Stsfld || op.Name.StartsWith("stelem") || op.Name.StartsWith("starg")) return false;
                if (op == OpCodes.Ldfld && code[i].operand is FieldInfo f && f.DeclaringType == m.DeclaringType && f != grid) return false;
            }
            // the "not more than zero" branch: grid[cInt] = 0; return
            int k = b + 1;
            int ret = code.FindIndex(k, c => c.opcode == OpCodes.Ret);
            if (ret < 0 || ret - k > 8) return false;
            var tail = code.GetRange(k, ret - k);
            return tail.Any(c => c.opcode == OpCodes.Ldfld && Equals(c.operand, grid)) && tail.Any(c => c.opcode == OpCodes.Ldfld && Equals(c.operand, arr))
                && tail.Count(c => c.opcode == OpCodes.Ldc_R4 && Convert.ToSingle(c.operand) == 0f) == 1 && tail.Last().opcode == OpCodes.Stelem_R4
                && !tail.Any(c => c.opcode == OpCodes.Call || c.opcode == OpCodes.Callvirt);
        }
        catch { return false; }
    }

    public static bool Prefix(object __instance, int __1, bool __runOriginal)
    {
        if (!__runOriginal) return false;
        if (!BigMapPathingMod.Settings.compatDbhSewage || sewageGrid == null) return true;
        float[]? a = sewageGrid(__instance);
        if (a == null || (uint)__1 >= (uint)a.Length) return true;
        float v = a[__1];
        if (v > 0f || float.IsNaN(v)) return true; // sewage here: the game's code spreads it
        a[__1] = 0f;                              // exactly what that code does for an empty cell
        Skipped++;
        return false;
    }
}
