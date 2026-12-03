using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;

namespace BigMapPathing;

/// <summary>
/// v0.35 lighter timers. Harmony can tell a patch which method it is on (__originalMethod), but on this runtime
/// that costs ~96 bytes of garbage on every call, even on calls that don't time anything; our timer on
/// ThingWithComps.Tick alone paid it for every building, every tick. Profiling sessions ran at ~410 TPS instead of
/// ~720 and made ~3x more garbage.
///
/// Instead, each timed method gets a tiny generated forwarder that passes a fixed number (the method's id) to the
/// shared handler: Handler(int id, ...the usual Harmony arguments...). Same parameter names, so Harmony injects
/// __state / __instance / __exception as before. No allocation, one extra (inlinable) call.
/// </summary>
public static class Stubs
{
    private static ModuleBuilder? module;
    private static int typeCount;
    private static readonly Dictionary<MethodBase, int> ids = new();
    public static readonly List<MethodBase> Methods = new();
    private static readonly Dictionary<(MethodInfo, int), MethodInfo> made = new();

    public static int IdOf(MethodBase m)
    {
        if (ids.TryGetValue(m, out int id)) return id;
        id = Methods.Count;
        Methods.Add(m);
        ids[m] = id;
        return id;
    }

    /// <summary>
    /// v0.38.2: Harmony shares __state only between patches declared in the same class. A prefix in one class and a
    /// finalizer in a generated stub class never saw each other's state (the finalizer always got an empty one), so
    /// since v0.35 the tick-phase timers recorded nonsense and the inner/category timers recorded nothing.
    /// Pair builds the prefix and finalizer forwarders in ONE generated class, so they share __state again.
    /// A handler whose first parameter is "int id" receives the id; any other handler is forwarded unchanged.
    /// </summary>
    public static (MethodInfo pre, MethodInfo fin) Pair(MethodInfo prefix, MethodInfo finalizer, int id)
    {
        if (pairs.TryGetValue((prefix, finalizer, id), out var done)) return done;
        module ??= AssemblyBuilder.DefineDynamicAssembly(new AssemblyName("BigMapPathing.TimerStubs"), AssemblyBuilderAccess.Run)
            .DefineDynamicModule("BigMapPathing.TimerStubs");
        var tb = module.DefineType("Stub" + (typeCount++), TypeAttributes.Public | TypeAttributes.Abstract | TypeAttributes.Sealed | TypeAttributes.Class);
        Forward(tb, "Prefix", prefix, id);
        Forward(tb, "Finalizer", finalizer, id);
        var t = tb.CreateType()!;
        var r = (t.GetMethod("Prefix", BindingFlags.Public | BindingFlags.Static)!, t.GetMethod("Finalizer", BindingFlags.Public | BindingFlags.Static)!);
        pairs[(prefix, finalizer, id)] = r;
        return r;
    }

    private static readonly Dictionary<(MethodInfo, MethodInfo, int), (MethodInfo, MethodInfo)> pairs = new();

    private static void Forward(TypeBuilder tb, string name, MethodInfo handler, int id)
    {
        var hp = handler.GetParameters();
        bool takesId = hp.Length > 0 && hp[0].ParameterType == typeof(int) && hp[0].Name == "id";
        var ps = takesId ? hp.Skip(1).ToArray() : hp;
        var mb = tb.DefineMethod(name, MethodAttributes.Public | MethodAttributes.Static, handler.ReturnType, ps.Select(p => p.ParameterType).ToArray());
        for (int i = 0; i < ps.Length; i++)
            mb.DefineParameter(i + 1, ps[i].IsOut ? ParameterAttributes.Out : ParameterAttributes.None, ps[i].Name);
        var il = mb.GetILGenerator();
        if (takesId) il.Emit(OpCodes.Ldc_I4, id);
        for (int i = 0; i < ps.Length; i++)
        {
            if (i == 0) il.Emit(OpCodes.Ldarg_0);
            else if (i == 1) il.Emit(OpCodes.Ldarg_1);
            else if (i == 2) il.Emit(OpCodes.Ldarg_2);
            else if (i == 3) il.Emit(OpCodes.Ldarg_3);
            else il.Emit(OpCodes.Ldarg_S, (byte)i);
        }
        il.Emit(OpCodes.Call, handler);
        il.Emit(OpCodes.Ret);
    }
}
