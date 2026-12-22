using System.Reflection.Emit;
using System.Reflection;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using Verse;

namespace BigMapPathing;

/// <summary>
/// v0.72 "Check only things near the view" (exact, on by default). Every frame the game prepares an on-screen check
/// for every live-drawn thing on the map (items, buildings with moving parts, pawns, projectiles, motes...), then
/// draws the ones whose drawing box touches the view. On a 1000x1000 map that's the largest frame cost left.
///
/// Here the map's live-drawn things are also kept in 16x16-cell buckets by position, together with their order in the
/// game's list. For the frame, the game's list is swapped for a short list of the same things in the same order:
/// those in buckets near the view (widened by the largest drawing size seen), plus every pawn and every thing marked
/// "draw even off screen". The game's own code then runs unchanged on that list; things left out are ones it would
/// not draw. The full list is put back before any other mod's code after the draw runs.
///
/// Off unless every other mod's hook on this drawing is a simple before/after hook. A self-check runs the game's
/// full version now and then and confirms nothing that it drew was missing from the short list.
/// </summary>
public static class NearThings
{
    private const int Shift = 4, MaxExt = 40;
    public static readonly Guard G = Guard.Add("Check only things near the view");
    private static AccessTools.FieldRef<DynamicDrawManager, List<Thing>>? listRef;
    private static AccessTools.FieldRef<DynamicDrawManager, Map>? mapRef;
    private static int safe = -1;
    public static string NotSafeReason = "";
    public static long ThingsLeftOut;

    private sealed class Info
    {
        public Thing thing = null!;
        public long seq;
        public int bucket = -1, slot = -1; // bucket == always: pawns, draw-offscreen and very large things
        public bool pending;
    }

    private sealed class State
    {
        public int bx, bz, always, pawns; // two extra buckets after the map's: always checked, and pawns (checked when near)
        public int pawnExt = 1, pawnExtFrame = -999999;
        public List<Info>[] buckets = null!;
        public readonly Dictionary<Thing, Info> infos = new Dictionary<Thing, Info>();
        public readonly List<Info> pending = new List<Info>();
        public long nextSeq;
        public int ext = 1;
        public List<Thing> real = null!, shortList = new List<Thing>();
        public long[] keys = new long[256];
        public Thing[] items = new Thing[256];
        public bool swapped, checking;
        public HashSet<Thing> included = new HashSet<Thing>();
        public CellRect view, shadow;
    }

    private static readonly ConditionalWeakTable<DynamicDrawManager, State> states = new ConditionalWeakTable<DynamicDrawManager, State>();
    private static State? current;
    internal static void ForgetMap(Map map) // v1.0.23 (B10); v1.0.48: only when it is the removed map's, or moves on other maps go unnoticed until the next frame
    {
        if (current == null || map?.dynamicDrawManager == null || (states.TryGetValue(map.dynamicDrawManager, out var st) && ReferenceEquals(st, current))) current = null;
    }

    public static string Status()
    {
        if (!BigMapPathingMod.Settings.fastThingCull) return "off in settings";
        if (!G.Active) return "turned itself off: " + G.Tripped;
        if (safe < 0) return "waiting for a map";
        if (safe == 0) return "off: " + NotSafeReason;
        return BigMapPathingMod.Settings.selfChecks ? $"on, {G.Checks} self-checks passed" : "on (self-checks off)";
    }

    public static void Apply(Harmony h)
    {
        G.StatusText = Status;
        listRef = AccessTools.FieldRefAccess<DynamicDrawManager, List<Thing>>("drawThings");
        mapRef = AccessTools.FieldRefAccess<DynamicDrawManager, Map>("map");
        var draw = AccessTools.Method(typeof(DynamicDrawManager), nameof(DynamicDrawManager.DrawDynamicThings));
        h.Patch(draw,
            prefix: new HarmonyMethod(typeof(NearThings), nameof(Draw_Prefix)) { priority = Priority.Last },
            postfix: new HarmonyMethod(typeof(NearThings), nameof(Draw_Postfix)) { priority = 1000 },
            finalizer: new HarmonyMethod(typeof(NearThings), nameof(Draw_Finalizer)));
        h.Patch(AccessTools.Method(typeof(DynamicDrawManager), nameof(DynamicDrawManager.RegisterDrawable)),
            prefix: new HarmonyMethod(typeof(NearThings), nameof(Register_Prefix)),
            postfix: new HarmonyMethod(typeof(NearThings), nameof(Register_Postfix)));
        h.Patch(AccessTools.Method(typeof(DynamicDrawManager), nameof(DynamicDrawManager.DeRegisterDrawable)),
            prefix: new HarmonyMethod(typeof(NearThings), nameof(DeRegister_Prefix)),
            postfix: new HarmonyMethod(typeof(NearThings), nameof(DeRegister_Postfix)));
        h.Patch(AccessTools.PropertySetter(typeof(Thing), nameof(Thing.Position)),
            postfix: new HarmonyMethod(typeof(NearThings), nameof(Position_Postfix)));
    }

    // v0.94.6: re-checked every 10 s while on. Some mods add their drawing rewrites while you play (Vehicle Framework's
    // SmashTools library rewrites the view checks when one of its extra camera views opens); our short list would then
    // leave out what that view shows. A re-check can only turn this off.
    // The full check reads the patched drawing code (expensive), so the re-check only compares how many patches of each
    // kind the watched methods have, and redoes the full check when that changed.
    private static int lastCheckMs;
    private static bool loggedOn;
    private static string lastSig = "";
    private static System.Reflection.MethodBase?[]? sigMethods;
    private static string Sig()
    {
        var t = typeof(DynamicDrawManager);
        sigMethods ??= new[] { nameof(DynamicDrawManager.DrawDynamicThings), "ComputeCulledThings", "PreDrawVisibleThings", "DrawSilhouettes" }
            .Select(n => (System.Reflection.MethodBase?)AccessTools.Method(t, n)).ToArray();
        var sb = new System.Text.StringBuilder();
        foreach (var m in sigMethods)
        {
            var i = m == null ? null : Harmony.GetPatchInfo(m);
            sb.Append(i == null ? "-" : $"{i.Prefixes.Count},{i.Postfixes.Count},{i.Finalizers.Count},{i.Transpilers.Count}").Append(';');
        }
        return sb.ToString();
    }
    private static bool Safe()
    {
        if (safe == 1 && unchecked(Environment.TickCount - lastCheckMs) > 10000)
        {
            lastCheckMs = Environment.TickCount;
            if (Sig() != lastSig) safe = -1;
        }
        if (safe >= 0) return safe == 1;
        lastCheckMs = Environment.TickCount;
        safe = 0;
        try
        {
            bool Foreign(System.Reflection.MethodBase? m, bool anyKind)
            {
                var i = m == null ? null : Harmony.GetPatchInfo(m);
                if (i == null) return false;
                var all = anyKind ? i.Prefixes.Concat(i.Postfixes).Concat(i.Finalizers).Concat(i.Transpilers) : i.Transpilers;
                return all.Any(p => !p.owner.StartsWith("gabri.bigmappathing"));
            }
            var t = typeof(DynamicDrawManager);
            var draw = AccessTools.Method(t, nameof(DynamicDrawManager.DrawDynamicThings));
            if (Foreign(draw, false) && !OnlySwapsDrawCall(draw!)) { NotSafeReason = "another mod rewrites the drawing of things: " + string.Join(", ", Harmony.GetPatchInfo(draw)!.Transpilers.Select(p => p.owner).Where(o => !o.StartsWith("gabri.bigmappathing")).Distinct()); return false; }
            foreach (var name in new[] { "ComputeCulledThings", "PreDrawVisibleThings", "DrawSilhouettes" })
            {
                var m = AccessTools.Method(t, name);
                if (m == null) { NotSafeReason = $"the game's {name} is missing"; return false; }
                if (Foreign(m, true)) { var i = Harmony.GetPatchInfo(m)!; NotSafeReason = $"another mod hooks into {name}: " + string.Join(", ", i.Owners.Where(o => !o.StartsWith("gabri.bigmappathing")).Distinct()); return false; }
            }
            safe = 1;
            lastSig = Sig();
            if (!loggedOn) { loggedOn = true; Log.Message("[BigMapPathing] Check only things near the view: on."); }
            return true;
        }
        catch (Exception e) { NotSafeReason = e.Message; return false; }
        finally { if (safe == 0) Log.Message($"[BigMapPathing] Check only things near the view: off ({NotSafeReason})."); }
    }

    // ---------------- index upkeep ----------------
    private static State Init(DynamicDrawManager dm)
    {
        var st = states.GetValue(dm, _ => new State());
        Map map = mapRef!(dm);
        st.real = listRef!(dm);
        st.bx = (map.Size.x >> Shift) + 1; st.bz = (map.Size.z >> Shift) + 1; st.always = st.bx * st.bz;
        st.pawns = st.always + 1;
        st.buckets = new List<Info>[st.always + 2];
        for (int i = 0; i < st.buckets.Length; i++) st.buckets[i] = new List<Info>();
        st.infos.Clear(); st.pending.Clear(); st.nextSeq = 0; st.ext = 1;
        foreach (Thing t in st.real)
        {
            if (st.infos.ContainsKey(t)) continue; // listed twice: the index can't keep the order; caught by the count check
            var info = new Info { thing = t, seq = st.nextSeq++ };
            st.infos[t] = info;
            Place(st, info);
        }
        return st;
    }

    private static void Place(State st, Info info)
    {
        Thing t = info.thing;
        int b;
        if (t.def.drawOffscreen) b = st.always;
        else if (t is Pawn)
        {
            // pawns move every frame: kept in one list, and each frame only those near the view are handed on
            int ext;
            try { Vector2Ext(t, out ext); } catch { ext = MaxExt; }
            b = ext > MaxExt ? st.always : st.pawns;
            if (b == st.pawns && ext > st.pawnExt) st.pawnExt = ext;
        }
        else
        {
            int ext;
            try { Vector2Ext(t, out ext); } catch { ext = int.MaxValue; }
            if (ext > MaxExt) b = st.always;
            else
            {
                if (ext > st.ext) st.ext = ext;
                IntVec3 c = t.Position;
                int x = c.x >> Shift, z = c.z >> Shift;
                b = x < 0 || z < 0 || x >= st.bx || z >= st.bz ? st.always : x + z * st.bx;
            }
        }
        if (b == info.bucket) return;
        Remove(st, info);
        var list = st.buckets[b];
        info.bucket = b; info.slot = list.Count; list.Add(info);
    }

    // how far the drawing box can reach from the thing's cell, in any direction and rotation
    private static void Vector2Ext(Thing t, out int ext)
    {
        var s = t.DrawSize;
        ext = Math.Max(UnityEngine.Mathf.CeilToInt(s.x), UnityEngine.Mathf.CeilToInt(s.y)) + 1;
        try { var r = t.def.size; ext = Math.Max(ext, Math.Max(r.x, r.z) + 1); } catch { }
    }

    private static void Remove(State st, Info info)
    {
        if (info.bucket < 0) return;
        var list = st.buckets[info.bucket];
        int last = list.Count - 1;
        if (info.slot != last) { var moved = list[last]; list[info.slot] = moved; moved.slot = info.slot; }
        list.RemoveAt(last);
        info.bucket = -1; info.slot = -1;
    }

    private static bool TryState(DynamicDrawManager dm, out State st)
    {
        if (!states.TryGetValue(dm, out st!) || st.buckets == null) return false;
        if (!BigMapPathingMod.Settings.fastThingCull || !G.Active) { Drop(st); return false; } // rebuilt when it's used again
        return true;
    }

    private static void Drop(State st) { st.buckets = null!; st.pending.Clear(); st.infos.Clear(); }

    // While the short list is in place, registrations go to the game's full list (as they would without this).
    public static bool Register_Prefix(DynamicDrawManager __instance, Thing t, bool __runOriginal)
    {
        if (!__runOriginal) return false;
        if (!states.TryGetValue(__instance, out var st) || !st.swapped || t.def.drawerType == DrawerType.None) return true;
        Log.Warning($"Cannot register drawable {t} while drawing is in progress. Things shouldn't be spawned in Draw methods.");
        st.real.Add(t);
        Added(st, t);
        return false;
    }

    public static void Register_Postfix(DynamicDrawManager __instance, Thing t, bool __runOriginal)
    {
        if (!__runOriginal || t.def.drawerType == DrawerType.None || !TryState(__instance, out var st) || st.swapped) return;
        Added(st, t);
    }

    private static void Added(State st, Thing t)
    {
        if (st.infos.ContainsKey(t)) { Drop(st); return; } // listed twice: rebuild next frame
        var info = new Info { thing = t, seq = st.nextSeq++, pending = true };
        st.infos[t] = info;
        st.pending.Add(info); // placed on the next frame, on the main thread
        if (st.pending.Count > 20000 + st.infos.Count) Drop(st); // a map not drawn for a long time: rebuild when it is
    }

    public static bool DeRegister_Prefix(DynamicDrawManager __instance, Thing t, bool __runOriginal)
    {
        if (!__runOriginal) return false;
        if (!states.TryGetValue(__instance, out var st) || !st.swapped || t.def.drawerType == DrawerType.None) return true;
        Log.Warning($"Cannot deregister drawable {t} while drawing is in progress. Things shouldn't be despawned in Draw methods.");
        st.real.Remove(t);
        Removed(st, t);
        return false;
    }

    public static void DeRegister_Postfix(DynamicDrawManager __instance, Thing t, bool __runOriginal)
    {
        if (!__runOriginal || t.def.drawerType == DrawerType.None || !TryState(__instance, out var st) || st.swapped) return;
        Removed(st, t);
    }

    private static void Removed(State st, Thing t)
    {
        if (!st.infos.TryGetValue(t, out var info)) return;
        st.infos.Remove(t);
        Remove(st, info);
        info.pending = false;
    }

    public static void Position_Postfix(Thing __instance)
    {
        if (current == null || __instance is Pawn || !__instance.Spawned) return;
        var dm = __instance.Map?.dynamicDrawManager;
        // v1.0.23 (audit B9): moves made while the short list is swapped in are queued too; `pending` is read only in Prepare
        if (dm == null || !TryState(dm, out var st)) return;
        if (!st.infos.TryGetValue(__instance, out var info) || info.pending) return;
        info.pending = true;
        st.pending.Add(info);
    }

    // ---------------- the frame ----------------
    public static void Draw_Prefix(DynamicDrawManager __instance, bool __runOriginal)
    {
        try { Prepare(__instance, __runOriginal); }
        catch (Exception e)
        {
            // never leave the short list in place after an error, and let the game draw everything from now on
            if (states.TryGetValue(__instance, out var st) && st.swapped) { listRef!(__instance) = st.real; st.swapped = false; }
            G.Trip("error while preparing: " + e.Message);
        }
    }

    private static void Prepare(DynamicDrawManager __instance, bool __runOriginal)
    {
        if (!__runOriginal || !BigMapPathingMod.Settings.fastThingCull || !G.Active || listRef == null || !Safe()) return;
        if (!DebugViewSettings.drawThingsDynamic) return;
        Map map = mapRef!(__instance);
        if (map == null || map.Disposed) return;
        if (!TryState(__instance, out var st) || !ReferenceEquals(st.real, listRef(__instance))) st = Init(__instance);
        current = st;
        for (int i = 0; i < st.pending.Count; i++)
        {
            var info = st.pending[i];
            if (!info.pending) continue; // removed meanwhile
            info.pending = false;
            Place(st, info);
        }
        st.pending.Clear();
        if (st.infos.Count != st.real.Count)
        {
            st = Init(__instance); // someone changed the list another way: start over
            if (st.infos.Count != st.real.Count) { G.Trip("the game's list holds the same thing twice, so its order can't be kept"); return; }
        }
        current = st;

        CellRect view = Find.CameraDriver.CurrentViewRect.ExpandedBy(1);
        if (WorldComponent_GravshipController.GravshipRenderInProgess)
            view = view.Encapsulate(WorldComponent_GravshipController.GravshipRenderBounds);
        st.view = view;
        CellRect near = view.ExpandedBy(st.ext + 1);
        int x0 = Math.Max(0, near.minX >> Shift), x1 = Math.Min(st.bx - 1, Math.Max(0, near.maxX) >> Shift);
        int z0 = Math.Max(0, near.minZ >> Shift), z1 = Math.Min(st.bz - 1, Math.Max(0, near.maxZ) >> Shift);
        int n = 0;
        void AddAll(List<Info> list)
        {
            if (n + list.Count > st.keys.Length)
            {
                int size = Math.Max(st.keys.Length * 2, n + list.Count);
                Array.Resize(ref st.keys, size); Array.Resize(ref st.items, size);
            }
            for (int i = 0; i < list.Count; i++) { st.keys[n] = list[i].seq; st.items[n] = list[i].thing; n++; }
        }
        if (near.minX <= near.maxX && near.minZ <= near.maxZ)
            for (int z = z0; z <= z1; z++)
                for (int x = x0; x <= x1; x++) AddAll(st.buckets[x + z * st.bx]);
        AddAll(st.buckets[st.always]);
        // v0.75 pawns: the game draws a pawn when its drawing box (around its cell) touches the view, or its shadow when its
        // drawn position is inside the sun-shadow view; pawns further than that (plus 8 cells of slack) are left out
        RefreshPawnExt(st);
        CellRect pawnNear = view.ExpandedBy(st.pawnExt + PawnSlack);
        st.shadow = ShadowRect(map, view); // v1.0.23 (B9): once per frame, not twice
        CellRect pawnShadow = st.shadow.ExpandedBy(PawnSlack);
        var pl = st.buckets[st.pawns];
        if (n + pl.Count > st.keys.Length)
        {
            int size = Math.Max(st.keys.Length * 2, n + pl.Count);
            Array.Resize(ref st.keys, size); Array.Resize(ref st.items, size);
        }
        for (int i = 0; i < pl.Count; i++)
        {
            Thing p = pl[i].thing;
            IntVec3 c = p.Position;
            if (!pawnNear.Contains(c) && !pawnShadow.Contains(c)) continue;
            st.keys[n] = pl[i].seq; st.items[n] = p; n++;
        }
        Array.Sort(st.keys, st.items, 0, n); // the game's order
        var shortList = st.shortList;
        shortList.Clear();
        if (shortList.Capacity < n) shortList.Capacity = n;
        for (int i = 0; i < n; i++) shortList.Add(st.items[i]);
        Array.Clear(st.items, 0, n);

        if (G.Due())
        {
            // this frame: the game's full version, then confirm everything it could draw was in the short list
            st.checking = true;
            st.included.Clear();
            for (int i = 0; i < shortList.Count; i++) st.included.Add(shortList[i]);
            return;
        }
        ThingsLeftOut += st.real.Count - n;
        listRef(__instance) = shortList;
        st.swapped = true;
    }

    private static void PutBack(DynamicDrawManager dm)
    {
        if (!states.TryGetValue(dm, out var st)) return; // not TryState: the full list must go back even if the speed-up just turned off
        if (st.swapped) { listRef!(dm) = st.real; st.swapped = false; st.shortList.Clear(); }
        if (st.checking) { st.checking = false; Check(st); }
    }

    public static void Draw_Postfix(DynamicDrawManager __instance) => PutBack(__instance);

    public static Exception? Draw_Finalizer(DynamicDrawManager __instance, Exception? __exception)
    {
        try { PutBack(__instance); } catch { }
        return __exception;
    }

    // What the game's check draws (fog and snow only take things away): a thing whose drawing box touches the view.
    /// <summary>v0.77: another mod's rewrite of DrawDynamicThings that only replaces the per-thing draw call
    /// (Thing.DynamicDrawPhase) with its own static method taking the same thing and phase (Field Tents does this to hide
    /// things inside closed tents) still draws from whatever list the game walks, so the short list works with it. The
    /// rewritten code is compared with the game's, instruction by instruction; any other difference turns the speed-up off.</summary>
    private static bool OnlySwapsDrawCall(MethodBase draw)
    {
        try
        {
            var orig = PatchProcessor.GetOriginalInstructions(draw);
            var cur = PatchProcessor.GetCurrentInstructions(draw);
            if (orig.Count != cur.Count) return false;
            var phase = AccessTools.Method(typeof(Thing), nameof(Thing.DynamicDrawPhase));
            int swapped = 0;
            for (int i = 0; i < orig.Count; i++)
            {
                var a = orig[i]; var b = cur[i];
                if (a.operand is MethodInfo am && am == phase && b.operand is MethodInfo bm && bm != phase)
                {
                    var ps = bm.GetParameters();
                    if (!bm.IsStatic || bm.ReturnType != typeof(void) || ps.Length != 2 || !ps[0].ParameterType.IsAssignableFrom(typeof(Thing)) || ps[1].ParameterType != typeof(DrawPhase)) return false;
                    swapped++;
                    continue;
                }
                if (a.opcode != b.opcode) return false;
                if (a.operand is Label || b.operand is Label || a.operand is Label[] || b.operand is Label[]) { if ((a.operand == null) != (b.operand == null)) return false; continue; }
                if (a.operand is LocalBuilder la && b.operand is LocalBuilder lb) { if (la.LocalIndex != lb.LocalIndex) return false; continue; }
                if (!Equals(a.operand, b.operand)) return false;
            }
            if (swapped == 0) return false;
            Log.Message($"[BigMapPathing] Check only things near the view: another mod's change to thing drawing only replaces the per-thing draw call ({swapped} place(s)); it works the same with the short list, so the speed-up stays on.");
            return true;
        }
        catch { return false; }
    }

    private const int PawnSlack = 8;

    // The game's sun-shadow view: the view stretched away from the sun (as SectionLayer_SunShadows does it, uncached).
    private static CellRect ShadowRect(Map map, CellRect r)
    {
        UnityEngine.Vector2 v = GenCelestial.GetLightSourceInfo(map, (GenCelestial.LightType)0).vector;
        if (v.x < 0f) r.maxX -= UnityEngine.Mathf.FloorToInt(v.x); else r.minX -= UnityEngine.Mathf.CeilToInt(v.x);
        if (v.y < 0f) r.maxZ -= UnityEngine.Mathf.FloorToInt(v.y); else r.minZ -= UnityEngine.Mathf.CeilToInt(v.y);
        return r;
    }

    // a pawn's drawing size changes as it grows or changes gear: re-measured every 250 frames
    private static void RefreshPawnExt(State st)
    {
        int frame = UnityEngine.Time.frameCount;
        if (frame - st.pawnExtFrame < 250 && frame >= st.pawnExtFrame) return;
        st.pawnExtFrame = frame;
        int e = 1;
        var pl = st.buckets[st.pawns];
        for (int i = 0; i < pl.Count; i++)
        {
            int x;
            try { Vector2Ext(pl[i].thing, out x); } catch { x = MaxExt; }
            if (x > e) e = x;
        }
        st.pawnExt = Math.Min(e, MaxExt);
    }

    private static void Check(State st)
    {
        var real = st.real;
        for (int i = 0; i < real.Count; i++)
        {
            Thing t = real[i];
            if (st.included.Contains(t)) continue;
            bool shadow = t is Pawn && t.def.HasSunShadows && st.shadow.ExpandedBy(2).Contains(t.DrawPos.ToIntVec3());
            if (t.def.drawOffscreen || shadow || st.view.Overlaps(t.OccupiedDrawRect()))
            {
                G.Trip($"{t.def.defName} at {t.Position} is on screen but wasn't in the short list ({t.GetType().Assembly.GetName().Name})");
                Drop(st); // rebuild if it is ever turned back on
                break;
            }
        }
        st.included.Clear();
    }
}
