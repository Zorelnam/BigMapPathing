using System.Collections.Generic;
using System.Linq;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace BigMapPathing;

/// <summary>
/// v1.0.34 (audit K6, ADR-0071): the colonist bar drawn a few times a second and shown again as it was in between. Drawn live while the mouse is
/// over the bar, while something is dragged or highlighted, and drawn anew at once when the selection, who is drafted, the map, the screen size or
/// the colonists change. Interface trim: other changes (mood bars, icons) show up to one interval late. Hooked in only while on (UiHooks).
/// v1.0.60 (ADR-0098): in between, the triangles of the last drawing are shown (KeptUi) instead of a texture. A texture had to wait for the graphics
/// card at every redraw and showed half-transparent parts paler than they are.
///
/// The game's own bar: a check at the top of the bar's code leaves it when the last drawing is shown, after redoing its bookkeeping (reorder groups and
/// click areas, the highlight list; ADR-0074). Every hook of another mod on the bar runs in every picture as always, and sees that the bar ran. Stands
/// aside when another mod rewrites the bar code (transpiler) or can replace a portrait or group frame (a prefix there that may skip it): such a mod
/// draws the bar its own way.
/// [LFS]'s bar (Compatibility tab, compatLfsBar): that mod draws it from a prefix and lets the game's code run after it. Only its drawing is kept; the
/// game's code and everybody's hooks run in every picture. Its bookkeeping isn't known, so its bar is also live while a mouse button is down (what
/// is dragged is counted by its place in the list of everything that can be dragged) and for two seconds after the last of these reasons, for its
/// fading and folding.
/// </summary>
public static class BarPicture
{
    private static readonly KeptUi kept = new();
    private static float drawnAt = -1f, liveUntil = -1f, retryAt;
    private static int lastSig, inPicture = -1, refused;
    public static long Captures, Times, Live;
    private static long barCalls, ourCalls; // v1.0.36: a mod whose prefix replaces the bar (it returns false first) means ours never runs
    private static bool theirs, drawingNow; // [LFS]'s bar (see above); the bar is being drawn and kept
    private static AccessTools.FieldRef<ColonistBar, List<Pawn>>? highlightRef;
    private static AccessTools.FieldRef<ColonistBar, List<int>>? groupsRef;
    private static AccessTools.FieldRef<List<ColonistBar.Entry>, int>? versionRef;
    private static System.Func<ColonistBar, bool>? visible;

    public static void Apply(Harmony h)
    {
        Prepare(h, false);
        var onGui = AccessTools.Method(typeof(ColonistBar), nameof(ColonistBar.ColonistBarOnGUI));
        CopyPins.Require("colonist bar picture", onGui); // its bookkeeping is redone here
        groupsRef = AccessTools.FieldRefAccess<ColonistBar, List<int>>("cachedReorderableGroups");
        h.Patch(onGui, transpiler: new HarmonyMethod(typeof(BarPicture), nameof(Bar_Transpiler)) { priority = Priority.Last },
            postfix: new HarmonyMethod(typeof(BarPicture), nameof(Bar_Postfix)) { priority = int.MaxValue }, // before other mods' postfixes: what they draw isn't part of what is kept
            finalizer: new HarmonyMethod(typeof(BarPicture), nameof(Bar_Finalizer)));
        CheckOthers();
        if (!lateAdded) { lateAdded = true; LateChecks.Add("colonist bar picture", CheckOthers); }
    }

    public static void ApplyTheirs(Harmony h)
    {
        Prepare(h, true);
        var type = AccessTools.TypeByName("UIRethemed.ColonistPortrait.BarDrawer");
        var draw = type == null ? null : AccessTools.Method(type, "OnGUI", new[] { typeof(ColonistBar) }); // read in its v1.8.2: everything it draws for its bar, and nothing else
        if (draw == null) { Aside = "[LFS]'s code differs from the version this was checked against"; Log.Warning("[BigMapPathing] Colonist bar: not kept, " + Aside + "."); return; }
        h.Patch(draw, prefix: new HarmonyMethod(typeof(BarPicture), nameof(Theirs_Prefix)), finalizer: new HarmonyMethod(typeof(BarPicture), nameof(Bar_Finalizer)));
    }

    private static void Prepare(Harmony h, bool other)
    {
        theirs = other;
        Aside = "";
        highlightRef = AccessTools.FieldRefAccess<ColonistBar, List<Pawn>>("colonistsToHighlight");
        versionRef = AccessTools.FieldRefAccess<List<ColonistBar.Entry>, int>("_version");
        var vis = AccessTools.PropertyGetter(typeof(ColonistBar), "Visible");
        visible = vis == null ? null : AccessTools.MethodDelegate<System.Func<ColonistBar, bool>>(vis);
        KeptUi.Apply(h);
    }

    public static string Aside = "";
    private static bool lateAdded;
    private static void CheckOthers()
    {
        if (Aside.Length > 0 || theirs) return;
        var why = new List<string>();
        var onGui = AccessTools.Method(typeof(ColonistBar), nameof(ColonistBar.ColonistBarOnGUI));
        bool Other(string owner) => !owner.StartsWith("gabri.bigmappathing");
        foreach (var m in new System.Reflection.MethodBase?[] { onGui,
                     AccessTools.Method(typeof(ColonistBarColonistDrawer), nameof(ColonistBarColonistDrawer.DrawColonist)),
                     AccessTools.Method(typeof(ColonistBarColonistDrawer), nameof(ColonistBarColonistDrawer.DrawGroupFrame)) })
        {
            if (m == null) continue;
            var info = Harmony.GetPatchInfo(m);
            if (info == null) continue;
            foreach (var p in info.Transpilers)
                if (Other(p.owner)) why.Add(p.owner + " (rewrites " + m.Name + ")");
            if (m != onGui) // a prefix on the bar call itself runs before ours, live; if it skips the bar we never run
                foreach (var p in info.Prefixes)
                    if (Other(p.owner) && MaySkip(p.PatchMethod)) why.Add(p.owner + " (replaces " + m.Name + ")");
        }
        if (why.Count == 0) return;
        Aside = string.Join(", ", why);
        Release();
        Log.Message("[BigMapPathing] Colonist bar as a picture: stands aside, another mod draws the colonist bar its own way: " + Aside + ".");
    }

    /// <summary>Can this prefix return false (skip the method)? A void prefix can't; a bool one whose every return is a
    /// constant true (directly or through locals only ever set to true) can't either.</summary>
    private static bool MaySkip(System.Reflection.MethodInfo prefix)
    {
        if (prefix.ReturnType != typeof(bool)) return false;
        try
        {
            var code = PatchProcessor.GetOriginalInstructions(prefix);
            var trueLocals = new Dictionary<int, bool>();
            for (int i = 0; i < code.Count; i++)
                if (IsStore(code[i]))
                {
                    int l = Local(code[i]);
                    bool t = i > 0 && code[i - 1].opcode == OpCodes.Ldc_I4_1;
                    trueLocals[l] = (!trueLocals.TryGetValue(l, out bool was) || was) && t;
                }
            for (int i = 0; i < code.Count; i++)
            {
                if (code[i].opcode != OpCodes.Ret) continue;
                if (i == 0) return true;
                var prev = code[i - 1];
                if (prev.opcode == OpCodes.Ldc_I4_1) continue;
                if (IsLoad(prev) && trueLocals.TryGetValue(Local(prev), out bool onlyTrue) && onlyTrue) continue;
                return true;
            }
            return false;
        }
        catch { return true; } // bugcheck: ok R3 unreadable: assume it can skip, stand aside
    }

    private static bool IsStore(CodeInstruction c) => c.opcode == OpCodes.Stloc || c.opcode == OpCodes.Stloc_S || c.opcode == OpCodes.Stloc_0 || c.opcode == OpCodes.Stloc_1 || c.opcode == OpCodes.Stloc_2 || c.opcode == OpCodes.Stloc_3;
    private static bool IsLoad(CodeInstruction c) => c.opcode == OpCodes.Ldloc || c.opcode == OpCodes.Ldloc_S || c.opcode == OpCodes.Ldloc_0 || c.opcode == OpCodes.Ldloc_1 || c.opcode == OpCodes.Ldloc_2 || c.opcode == OpCodes.Ldloc_3;
    private static int Local(CodeInstruction c) =>
        c.opcode == OpCodes.Stloc_0 || c.opcode == OpCodes.Ldloc_0 ? 0 : c.opcode == OpCodes.Stloc_1 || c.opcode == OpCodes.Ldloc_1 ? 1 :
        c.opcode == OpCodes.Stloc_2 || c.opcode == OpCodes.Ldloc_2 ? 2 : c.opcode == OpCodes.Stloc_3 || c.opcode == OpCodes.Ldloc_3 ? 3 :
        c.operand is LocalBuilder lb ? lb.LocalIndex : c.operand is int n ? n : c.operand is byte b ? b : -1;

    public static void Release() { drawnAt = liveUntil = -1f; ourCalls = barCalls = 0; drawingNow = false; }

    /// <summary>Another mod draws the colonist bar instead of the game (our hook never gets a turn): nothing to do.</summary>
    public static bool Replaced => barCalls > 300 && ourCalls == 0;

    public static string Status => !ErrorGuards.BarPicture.Active ? "turned itself off after an error: " + ErrorGuards.BarPicture.Tripped
        : !KeptUi.Watch.Active ? "turned itself off after an error: " + KeptUi.Watch.Tripped
        : $"{Captures:N0} drawings kept, shown again {Times:N0} times, drawn live {Live:N0} times" + (refused >= 20 ? "; now drawn every time: " + kept.Why : "");

    /// <summary>At the top of the bar's code: if (Shown(this)) return;</summary>
    public static IEnumerable<CodeInstruction> Bar_Transpiler(IEnumerable<CodeInstruction> code, ILGenerator il)
    {
        var list = code.ToList();
        var go = il.DefineLabel();
        list[0].labels.Add(go);
        list.InsertRange(0, new[] { new CodeInstruction(OpCodes.Ldarg_0), new CodeInstruction(OpCodes.Call, AccessTools.Method(typeof(BarPicture), nameof(Shown))), new CodeInstruction(OpCodes.Brfalse, go), new CodeInstruction(OpCodes.Ret) });
        return list;
    }

    public static bool Theirs_Prefix(ColonistBar __0, bool __runOriginal) => __runOriginal && !Shown(__0);

    /// <summary>True: the last drawing is shown, there is nothing to draw. False: the bar draws itself now (and is kept, when drawingNow).</summary>
    public static bool Shown(ColonistBar bar)
    {
        ourCalls++;
        // theirs has warnings that pulse; and the game reuses a portrait that nobody asked for in a second (older settings files hold up to 1000)
        int ms = Mathf.Min(BigMapPathingMod.Settings.barPictureMs, theirs ? 250 : 700);
        if (ms <= 0 || Aside.Length > 0 || !ErrorGuards.BarPicture.Active || Event.current.type != EventType.Repaint || visible?.Invoke(bar) == false) return false;
        try
        {
            float now = Time.realtimeSinceStartup;
            if (inPicture == Time.frameCount) return false; // the bar a second time in one picture
            inPicture = Time.frameCount;
            if (DrawLive(bar)) liveUntil = now + (theirs ? 2f : 0f);
            if (now <= liveUntil || now < retryAt) { drawnAt = -1f; Live++; return false; } // bugcheck: ok R2 real time
            int sig = Signature(bar);
            if (sig == lastSig && drawnAt >= 0f && now - drawnAt < ms / 1000f && kept.Show()) // bugcheck: ok R2 real time
            {
                refused = 0;
                Times++;
                if (!theirs) Bookkeeping(bar);
                return true;
            }
            if (drawnAt >= 0f && !kept.Valid && ++refused >= 20) { retryAt = now + 5f; drawnAt = -1f; return false; } // a bar that can't be kept (or hides itself): look again later
            lastSig = sig; drawnAt = now; Captures++; drawingNow = true;
            kept.Begin();
        }
        catch (System.Exception e) { drawingNow = false; ErrorGuards.BarPicture.Failed(e); }
        return false;
    }

    public static void Bar_Postfix() => End();

    public static System.Exception? Bar_Finalizer(System.Exception? __exception)
    {
        barCalls++;
        if (__exception != null && drawingNow) drawnAt = -1f; // half a bar isn't shown again
        End();
        return __exception;
    }

    private static void End() { if (drawingNow) { drawingNow = false; kept.End(); } }

    // The game's bar code on a repaint, without its drawing (1.7.5041 ColonistBar.ColonistBarOnGUI, pinned by CopyPins):
    // reorder groups and the click areas registered every repaint, then the highlight list cleared.
    private static void Bookkeeping(ColonistBar bar)
    {
        var entries = bar.Entries;
        var locs = bar.DrawLocs;
        var groups = groupsRef!(bar);
        Vector2 size = bar.Size;
        int last = -1, value = -1;
        for (int i = 0; i < locs.Count && i < entries.Count && i < groups.Count; i++)
        {
            var entry = entries[i];
            if (last != entry.group)
                value = ReorderableWidget.NewGroup(entry.reorderAction, ReorderableDirection.Horizontal, new Rect(0f, 0f, UI.screenWidth, UI.screenHeight), bar.SpaceBetweenColonistsHorizontal, entry.extraDraggedItemOnGUI);
            last = entry.group;
            groups[i] = value;
            if (entry.pawn != null) bar.drawer.HandleClicks(new Rect(locs[i].x, locs[i].y, size.x, size.y), entry.pawn, groups[i], out _);
        }
        highlightRef!(bar).Clear();
    }

    // Live while the player is pointing at or dragging in the bar, or a pawn is highlighted in it
    private static bool DrawLive(ColonistBar bar)
    {
        if (ReorderableWidget.Dragging || highlightRef!(bar).Count > 0 || kept.Under(Event.current.mousePosition, 14f)) return true;
        if (!theirs) return false;
        for (int b = 0; b < 3; b++) if (Input.GetMouseButton(b) || Input.GetMouseButtonDown(b) || Input.GetMouseButtonUp(b)) return true;
        return false;
    }

    // What must show at once: who is in the bar and where, who is drafted, what is selected, the map, the screen
    private static int Signature(ColonistBar bar)
    {
        unchecked
        {
            int h = Screen.width * 31 + Screen.height;
            var entries = bar.Entries; // made anew here when the game or a mod asked for a fresh bar ([LFS] in every picture of a fold-out's movement)
            h = h * 31 + versionRef!(entries); // so whoever asked first, it is seen
            foreach (var e in entries) h = h * 31 + (e.pawn == null ? e.group : (System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(e.pawn) * 2 + (e.pawn.Drafted ? 1 : 0))); // bugcheck: ok R7 same launch only
            foreach (var at in bar.DrawLocs) h = h * 31 + (int)at.x * 7 + (int)at.y;
            h = h * 31 + (Find.CurrentMap?.uniqueID ?? -1);
            h = h * 31 + (RimWorld.Planet.WorldRendererUtility.WorldSelected ? 1 : 0);
            var sel = Find.Selector?.SelectedObjectsListForReading;
            if (sel != null)
            {
                h = h * 31 + sel.Count;
                for (int i = 0; i < sel.Count && i < 40; i++) h = h * 31 + System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(sel[i]); // bugcheck: ok R7 same launch only
            }
            return h;
        }
    }
}
