using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using HarmonyLib;
using RimWorld;
using RimWorld.Planet;
using UnityEngine;
using Verse;
using Verse.Sound;

namespace BigMapPathing;

/// <summary>
/// v0.46 colonist bar groups (off by default). Colonists can be put in named groups; each group gets its own
/// section on the game's own colonist bar, with a small header under it: click it to select the whole group,
/// right-click it for rename / collapse / add selected / disband. Right-click a portrait to move that colonist
/// (or all selected ones) to a group or into a new one. A collapsed group takes one slot.
///
/// Performance: the game's bar is kept as it is (cached portraits, cached layout, rebuilt only when it's marked
/// dirty). This only re-splits its entries into the groups when the bar rebuilds, and per frame draws one small
/// label per group; mouse handling runs only on mouse events.
///
/// Nothing goes into the save: groups are kept in BigMapPathing/groups/&lt;world id&gt;.txt (by pawn id) and
/// loaded again for the same world.
/// </summary>
public static class GroupBar
{
    private sealed class Group { public string name = "Group"; public bool collapsed; public int color; public readonly List<string> ids = new(); }
    // One drawn group box: the first member as the group's icon at full size, the others as small portraits.
    private sealed class Box { public Group group = null!; public readonly List<Pawn> pawns = new(); public readonly List<Map?> maps = new(); public Rect rect, header, icon; public readonly List<Rect> minis = new(); public string? title, titleName; public bool titleCollapsed; }

    private static readonly Color[] Palette =
    {
        new Color(0.95f, 0.35f, 0.35f), new Color(0.45f, 0.85f, 0.4f), new Color(0.4f, 0.65f, 1f), new Color(1f, 0.85f, 0.3f),
        new Color(0.8f, 0.5f, 1f), new Color(1f, 0.6f, 0.25f), new Color(0.35f, 0.9f, 0.9f), new Color(1f, 0.5f, 0.8f),
    };
    private static readonly string[] PaletteNames = { "Red", "Green", "Blue", "Yellow", "Purple", "Orange", "Cyan", "Pink" };
    private static Color ColorOf(Group g) => Palette[((g.color % Palette.Length) + Palette.Length) % Palette.Length];
    private static object? deadTex; // Texture2D, loaded lazily on the main thread (typed object so the game's startup check doesn't warn)
    private static float layoutScreenW = -1f;

    private static readonly List<Group> groups = new();
    private static readonly Dictionary<string, Group> groupOf = new(); // pawn ThingID -> group
    private static readonly List<Box> boxes = new();
    private static readonly List<(int entry, int hidden)> collapsedRows = new();
    private static ColonistBar? barRef;
    private static Game? loadedFor;
    private static string? filePath;

    private static AccessTools.FieldRef<ColonistBar, List<ColonistBar.Entry>>? entriesRef;
    private static AccessTools.FieldRef<ColonistBar, List<Vector2>>? locsRef;
    private static AccessTools.FieldRef<ColonistBar, List<int>>? reorderRef;
    private static AccessTools.FieldRef<ColonistBar, float>? scaleRef;
    private static AccessTools.FieldRef<ColonistBar, bool>? dirtyRef;
    private static AccessTools.FieldRef<ColonistBar, ColonistBarDrawLocsFinder>? finderRef;

    private static bool On => BigMapPathingMod.Settings.groupedBar;

    public static void Apply(Harmony h)
    {
        entriesRef = AccessTools.FieldRefAccess<ColonistBar, List<ColonistBar.Entry>>("cachedEntries");
        locsRef = AccessTools.FieldRefAccess<ColonistBar, List<Vector2>>("cachedDrawLocs");
        reorderRef = AccessTools.FieldRefAccess<ColonistBar, List<int>>("cachedReorderableGroups");
        scaleRef = AccessTools.FieldRefAccess<ColonistBar, float>("cachedScale");
        dirtyRef = AccessTools.FieldRefAccess<ColonistBar, bool>("entriesDirty");
        finderRef = AccessTools.FieldRefAccess<ColonistBar, ColonistBarDrawLocsFinder>("drawLocsFinder");
        var t = typeof(ColonistBar);
        h.Patch(AccessTools.Method(t, "CheckRecacheEntries"),
            prefix: new HarmonyMethod(typeof(GroupBar), nameof(Recache_Prefix)),
            postfix: new HarmonyMethod(typeof(GroupBar), nameof(Recache_Postfix)));
        h.Patch(AccessTools.Method(t, nameof(ColonistBar.GetColonistsInOrder)),
            postfix: new HarmonyMethod(typeof(GroupBar), nameof(InOrder_Postfix)));
        h.Patch(AccessTools.Method(t, nameof(ColonistBar.TryGetEntryAt)),
            postfix: new HarmonyMethod(typeof(GroupBar), nameof(TryGetEntryAt_Postfix)));
        h.Patch(AccessTools.Method(t, nameof(ColonistBar.ColonistsOrCorpsesInScreenRect)),
            postfix: new HarmonyMethod(typeof(GroupBar), nameof(InScreenRect_Postfix)));
        h.Patch(AccessTools.Method(t, nameof(ColonistBar.ColonistBarOnGUI)),
            prefix: new HarmonyMethod(typeof(GroupBar), nameof(OnGUI_Prefix)) { priority = Priority.High },
            postfix: new HarmonyMethod(typeof(GroupBar), nameof(OnGUI_Postfix)));
    }

    public static void Relayout() => layoutScreenW = -1f;

    public static void MarkDirty() { try { Find.ColonistBar?.MarkColonistsDirty(); } catch { } }

    // ---------------- taking grouped colonists out of the bar ----------------
    public static void Recache_Prefix(ColonistBar __instance, out bool __state) => __state = dirtyRef != null && dirtyRef(__instance);

    private static readonly List<Pawn> hiddenInOrder = new();

    public static void InOrder_Postfix(List<Pawn> __result)
    {
        if (hiddenInOrder.Count == 0 || !On || __result == null) return;
        for (int i = 0; i < hiddenInOrder.Count; i++) { var p = hiddenInOrder[i]; if (!p.Destroyed && !__result.Contains(p)) __result.Add(p); }
    }

    public static void Recache_Postfix(ColonistBar __instance, bool __state)
    {
        if (!__state) return;
        boxes.Clear();
        collapsedRows.Clear();
        hiddenInOrder.Clear();
        layoutScreenW = -1f;
        if (!On || entriesRef == null) return;
        try
        {
            EnsureLoaded();
            barRef = __instance;
            collapsedRows.Clear();
            bool collapseRow = BigMapPathingMod.Settings.colonyRowCollapsed;
            if (groups.Count == 0 && !collapseRow) return;
            var entries = entriesRef(__instance);
            var byGroup = new Dictionary<Group, Box>();
            var kept = new List<ColonistBar.Entry>(entries.Count);
            int i = 0, g = 0;
            while (i < entries.Count)
            {
                int vg = entries[i].group, start = i;
                while (i < entries.Count && entries[i].group == vg) i++;
                Map? map = entries[start].map;
                int before = kept.Count;
                for (int k = start; k < i; k++)
                {
                    var e = entries[k];
                    // grouped colonists on a map are drawn in their group's box instead (caravans stay as they are)
                    if (map != null && e.pawn != null && groupOf.TryGetValue(e.pawn.ThingID, out var grp))
                    {
                        if (!byGroup.TryGetValue(grp, out var box)) byGroup[grp] = box = new Box { group = grp };
                        box.pawns.Add(e.pawn); box.maps.Add(map);
                    }
                    else if (e.pawn != null)
                    {
                        kept.Add(new ColonistBar.Entry(e.pawn, e.map, g));
                    }
                }
                // a map whose colonists are all in groups keeps no empty slot; a map with no colonists at all keeps vanilla's
                if (kept.Count == before && (i - start == 1 && entries[start].pawn == null)) kept.Add(new ColonistBar.Entry(null, map, g));
                if (kept.Count > before) g++;
            }
            if (collapseRow)
            {
                // the whole bar collapsed: only the first colonist is shown (from the normal row, else the first group)
                int total = kept.Count(e => e.pawn != null) + byGroup.Values.Sum(b => b.pawns.Count) + collapsedRows.Sum(c => c.hidden);
                Pawn? first = kept.FirstOrDefault(e => e.pawn != null).pawn;
                Map? firstMap = kept.FirstOrDefault(e => e.pawn != null).map;
                if (first == null) foreach (var grp in groups) if (byGroup.TryGetValue(grp, out var bx) && bx.pawns.Count > 0) { first = bx.pawns[0]; firstMap = bx.maps[0]; break; }
                kept.Clear(); collapsedRows.Clear(); byGroup.Clear();
                g = 0;
                if (first != null)
                {
                    kept.Add(new ColonistBar.Entry(first, firstMap, 0));
                    g = 1;
                    if (total > 1) collapsedRows.Add((0, total - 1));
                }
            }
            foreach (var grp in groups)
            {
                if (!byGroup.TryGetValue(grp, out var box)) continue;
                // members in the group's own order (drag to reorder; the first one is the group's icon)
                var order = new Dictionary<string, int>();
                for (int k = 0; k < grp.ids.Count; k++) order[grp.ids[k]] = k;
                var idx = Enumerable.Range(0, box.pawns.Count).OrderBy(k => order.TryGetValue(box.pawns[k].ThingID, out int o) ? o : int.MaxValue).ToList();
                var ps = idx.Select(k => box.pawns[k]).ToList(); var ms = idx.Select(k => box.maps[k]).ToList();
                box.pawns.Clear(); box.pawns.AddRange(ps); box.maps.Clear(); box.maps.AddRange(ms);
                boxes.Add(box);
            }
            // v1.0.28 (audit E14): colonists taken off the bar's entries (in groups or a collapsed row) are remembered in
            // the bar's own order, so "next/previous colonist" and other users of GetColonistsInOrder still see them
            var shown = new HashSet<Pawn>();
            foreach (var e in kept) if (e.pawn != null) shown.Add(e.pawn);
            foreach (var e in entries) if (e.pawn != null && !shown.Contains(e.pawn)) hiddenInOrder.Add(e.pawn);
            entries.Clear();
            entries.AddRange(kept);
            var reorder = reorderRef!(__instance);
            reorder.Clear();
            for (int k = 0; k < entries.Count; k++) reorder.Add(-1);
            float scale;
            finderRef!(__instance).CalculateDrawLocs(locsRef!(__instance), out scale, g);
            scaleRef!(__instance) = scale;
        }
        catch (Exception e)
        {
            Log.ErrorOnce($"[BigMapPathing] Colonist bar groups failed, showing the normal bar: {e.Message}", 77140480);
            boxes.Clear();
            BigMapPathingMod.Settings.groupedBar = false;
            MarkDirty();
        }
    }

    // Boxes go to the right of the bar (or to its left, or on a second row if the screen is too narrow).
    private static void Layout()
    {
        layoutScreenW = UI.screenWidth;
        if (boxes.Count == 0 || barRef == null) return;
        var locs = locsRef!(barRef);
        float scale = Mathf.Max(0.5f, scaleRef!(barRef));
        Vector2 S = ColonistBar.BaseSize * scale;
        var st = BigMapPathingMod.Settings;
        int rows = Mathf.Clamp(st.barMiniRows, 1, 4);
        float m = Mathf.Round(S.x * st.barMiniPct / 100f), gap = st.barMiniGap, header = 18f, pad = st.barBoxPad, spacing = st.barBoxSpacing * scale;
        float wm = st.barShowWeapons ? Mathf.Round(m * st.barMiniWeaponPct / 100f) : 0f, ws = st.barShowWeapons ? Mathf.Round(S.x * st.barIconWeaponPct / 100f) : 0f; // weapon icons under small portraits / under the icon
        float top = 2f;
        float minX = float.MaxValue, maxX = float.MinValue;
        foreach (var v in locs) { minX = Mathf.Min(minX, v.x); maxX = Mathf.Max(maxX, v.x + S.x); }
        float total = 0f;
        foreach (var b in boxes) total += BoxWidth(b, S.x, m, gap, pad) + spacing;
        float x;
        if (locs.Count == 0) x = (UI.screenWidth - total) / 2f;
        else if (maxX + spacing + total <= UI.screenWidth - 8f) x = maxX + spacing;
        else if (minX - spacing - total >= 8f) x = minX - spacing - total + spacing;
        else x = 8f;
        float y = top;
        float contentH = Mathf.Max(S.y + 12f + ws, rows * (m + wm) + (rows - 1) * gap);
        float rowH = header + contentH + pad;
        foreach (var b in boxes)
        {
            float w = BoxWidth(b, S.x, m, gap, pad);
            if (x + w > UI.screenWidth - 8f) { x = 8f; y += rowH + 6f; } // wrap to a second row
            b.rect = new Rect(x, y, w, rowH);
            b.header = new Rect(x, y, w, header);
            b.icon = new Rect(x + pad, y + header, S.x, S.y);
            b.minis.Clear();
            if (!b.group.collapsed)
                for (int k = 1; k < b.pawns.Count; k++)
                {
                    int col = (k - 1) / rows, row = (k - 1) % rows;
                    b.minis.Add(new Rect(b.icon.xMax + gap + col * (m + gap), b.icon.y + row * (m + wm + gap), m, m));
                }
            x += w + spacing;
        }
    }

    private static float BoxWidth(Box b, float s, float m, float gap, float pad)
    {
        int extra = b.group.collapsed ? 0 : b.pawns.Count - 1;
        int rows = Mathf.Clamp(BigMapPathingMod.Settings.barMiniRows, 1, 4);
        int cols = (extra + rows - 1) / rows;
        float w = pad + s + (cols > 0 ? gap + cols * (m + gap) : 0f) + pad;
        Text.Font = GameFont.Tiny;
        float nameW = Text.CalcSize(Title(b)).x + 2 * pad;
        Text.Font = GameFont.Small;
        return Mathf.Max(w, Mathf.Min(nameW, 160f));
    }

    // v1.0.28 (audit E15): made once per box (and again after a rename or a collapse), not every frame
    private static string Title(Box b)
    {
        if (b.title == null || b.titleCollapsed != b.group.collapsed || !ReferenceEquals(b.titleName, b.group.name))
        {
            b.titleCollapsed = b.group.collapsed; b.titleName = b.group.name;
            b.title = b.group.collapsed ? $"{b.group.name} (+{b.pawns.Count - 1})" : b.group.name;
        }
        return b.title;
    }

    // The game's selection asks the bar "which colonist is at this point?": answer for the group boxes too,
    // so clicking, shift-clicking and double-clicking work exactly like on the normal bar.
    public static void TryGetEntryAt_Postfix(Vector2 pos, ref ColonistBar.Entry entry, ref bool __result)
    {
        if (__result || !On || boxes.Count == 0 || !BarVisible) return;
        Pawn? p = PawnAtBoxes(pos, out Map? map);
        if (p == null) return;
        entry = new ColonistBar.Entry(p, map, -1);
        __result = true;
    }

    // Drag-box selection over the group boxes.
    public static void InScreenRect_Postfix(Rect rect, List<Thing> __result)
    {
        if (!On || boxes.Count == 0 || __result == null || WorldRendererUtility.WorldSelected) return;
        bool added = false;
        foreach (var b in boxes)
        {
            if (!b.rect.Overlaps(rect)) continue;
            for (int k = 0; k < b.pawns.Count; k++)
            {
                Rect r = k == 0 ? b.icon : (k - 1 < b.minis.Count ? b.minis[k - 1] : Rect.zero);
                if (r.width <= 0f || !r.Overlaps(rect) || b.maps[k] != Find.CurrentMap) continue;
                Pawn p = b.pawns[k];
                Thing t = p.Dead && p.Corpse != null && p.Corpse.SpawnedOrAnyParentSpawned ? p.Corpse : p;
                if (!__result.Contains(t)) { __result.Add(t); added = true; }
            }
        }
        if (added) __result.RemoveAll(t => t.MapHeld != Find.CurrentMap); // like the game: only the current map when it has any
    }

    private static Pawn? PawnAtBoxes(Vector2 pos, out Map? map)
    {
        map = null;
        foreach (var b in boxes)
        {
            if (!b.rect.Contains(pos) || b.pawns.Count == 0) continue;
            if (b.icon.Contains(pos)) { map = b.maps[0]; return b.pawns[0]; }
            for (int k = 0; k < b.minis.Count; k++)
                if (b.minis[k].Contains(pos)) { map = b.maps[k + 1]; return b.pawns[k + 1]; }
        }
        return null;
    }

    // ---------------- dragging members: reorder inside a group, or drop on another group ----------------
    private static Pawn? dragPawn;
    private static Group? dragFrom;
    private static Vector2 dragStart;
    private static bool dragging;

    private static bool SlotAt(Vector2 pos, out Box? box, out int index)
    {
        box = null; index = -1;
        foreach (var b in boxes)
        {
            if (!b.rect.Contains(pos)) continue;
            box = b;
            if (b.icon.Contains(pos)) { index = 0; return true; }
            for (int k = 0; k < b.minis.Count; k++) if (b.minis[k].Contains(pos)) { index = k + 1; return true; }
            index = b.pawns.Count; // empty part of a box: the end of that group
            return true;
        }
        return false;
    }

    private static bool HandleDrag(Event ev, Vector2 mouse)
    {
        if (ev.type == EventType.MouseDown && ev.button == 0 && ev.clickCount == 1 && SlotAt(mouse, out var b0, out int i0) && b0 != null && i0 < b0.pawns.Count && !b0.header.Contains(mouse))
        {
            dragPawn = b0.pawns[i0]; dragFrom = b0.group; dragStart = mouse; dragging = false;
            return false; // let the click select as usual
        }
        if (dragPawn == null) return false;
        if (ev.type == EventType.MouseDrag)
        {
            if (!dragging && (mouse - dragStart).sqrMagnitude > 64f) dragging = true;
            if (dragging) { Find.Selector.dragBox.active = false; ev.Use(); return true; }
            return false;
        }
        if (ev.type == EventType.MouseUp && ev.button == 0)
        {
            Pawn p = dragPawn; Group? from = dragFrom; bool was = dragging;
            dragPawn = null; dragFrom = null; dragging = false;
            if (!was) return false;
            if (SlotAt(mouse, out var b1, out int i1) && b1 != null) DropOn(p, from, b1, i1);
            else if (PawnAtBar(mouse) != null || BarArea(mouse)) { Unassign(p); Changed(); } // dropped on the normal bar: leave the group
            ev.Use();
            return true;
        }
        return false;
    }

    private static bool BarArea(Vector2 mouse)
    {
        var bar = Find.ColonistBar;
        if (bar == null || bar.DrawLocs.Count == 0) return false;
        float minX = float.MaxValue, maxX = float.MinValue, maxY = 0f;
        foreach (var v in bar.DrawLocs) { minX = Mathf.Min(minX, v.x); maxX = Mathf.Max(maxX, v.x + bar.Size.x); maxY = Mathf.Max(maxY, v.y + bar.Size.y); }
        return new Rect(minX, 0f, maxX - minX, maxY + 12f).Contains(mouse);
    }

    private static void DropOn(Pawn p, Group? from, Box target, int index)
    {
        var g = target.group;
        string id = p.ThingID;
        // position in the group's id list that matches the drop slot
        string? beforeId = index < target.pawns.Count ? target.pawns[index].ThingID : null;
        if (beforeId == id) return;
        if (from != g) Unassign(p);
        else g.ids.Remove(id);
        if (!groups.Contains(g)) groups.Add(g); // the old group may have been removed if it emptied (not this one)
        int at = beforeId != null ? g.ids.IndexOf(beforeId) : -1;
        if (at < 0) g.ids.Add(id); else g.ids.Insert(at, id);
        groupOf[id] = g;
        Changed();
    }

    // ---------------- clicks ----------------
    private static int lastDrawnFrame = -100;
    private static bool BarVisible => UI.screenWidth >= 800 && UI.screenHeight >= 500 && !Find.TilePicker.Active;

    public static void OnGUI_Prefix()
    {
        if (!On || Event.current == null) return;
        // if another mod replaced the colonist bar, our boxes aren't drawn: don't answer clicks for invisible boxes
        if (!BarVisible || (Time.frameCount - lastDrawnFrame > 3 && Event.current.type != EventType.Repaint && Event.current.type != EventType.Layout)) return;
        if (layoutScreenW != UI.screenWidth) Layout();
        var ev = Event.current;
        Vector2 mouse = UI.MousePositionOnUIInverted;
        if (HandleDrag(ev, mouse)) return;
        if (ev.type != EventType.MouseDown && ev.type != EventType.MouseUp) return;
        // the "+N" badge of a collapsed bar expands it
        if (ev.type == EventType.MouseDown && ev.button == 0 && collapsedRows.Count > 0)
        {
            var locs = Find.ColonistBar.DrawLocs;
            foreach (var (entry, _) in collapsedRows)
                if (entry < locs.Count && new Rect(locs[entry].x + Find.ColonistBar.Size.x - 20f, locs[entry].y, 20f, 14f).Contains(mouse)) { ToggleCollapsed(); ev.Use(); return; }
        }
        foreach (var b in boxes)
        {
            if (!b.rect.Contains(mouse)) continue;
            if (b.header.Contains(mouse))
            {
                if (ev.type == EventType.MouseUp && ev.button == 0) { SelectGroup(b); ev.Use(); }
                else if (ev.type == EventType.MouseDown && ev.button == 1) { Find.WindowStack.Add(new FloatMenu(GroupMenu(b.group))); ev.Use(); }
                return;
            }
            Pawn? p = PawnAtBoxes(mouse, out _);
            if (p == null) return;
            if (ev.type == EventType.MouseDown && ev.button == 0 && ev.clickCount == 2) { CameraJumper.TryJump(p); ev.Use(); }
            else if (ev.type == EventType.MouseDown && ev.button == 1) { Find.WindowStack.Add(new FloatMenu(PawnMenu(p))); ev.Use(); }
            return;
        }
        if (ev.type == EventType.MouseDown && ev.button == 1)
        {
            Pawn? p = PawnAtBar(mouse);
            if (p != null) { Find.WindowStack.Add(new FloatMenu(PawnMenu(p))); ev.Use(); }
        }
    }

    private static Pawn? PawnAtBar(Vector2 mouse)
    {
        var bar = Find.ColonistBar;
        if (bar == null) return null;
        var entries = bar.Entries;
        var locs = bar.DrawLocs;
        Vector2 size = bar.Size;
        for (int k = 0; k < entries.Count && k < locs.Count; k++)
            if (entries[k].pawn != null && new Rect(locs[k].x, locs[k].y, size.x, size.y).Contains(mouse)) return entries[k].pawn;
        return null;
    }

    // ---------------- drawing ----------------
    public static void OnGUI_Postfix(bool __runOriginal)
    {
        if (!__runOriginal || !On || Event.current.type != EventType.Repaint) return;
        if (!BarVisible) return; // same rule as the game's bar (tiny screen, picking a world tile)
        lastDrawnFrame = Time.frameCount;
        DrawCollapsedRows();
        if (boxes.Count == 0) return;
        if (layoutScreenW != UI.screenWidth) Layout();
        var bar = Find.ColonistBar;
        var font = Text.Font; var anchor = Text.Anchor; var color = GUI.color;
        foreach (var b in boxes)
        {
            Color c = ColorOf(b.group);
            Widgets.DrawBoxSolid(b.rect, new Color(0.08f, 0.08f, 0.08f, 0.55f));
            GUI.color = new Color(c.r, c.g, c.b, 0.9f);
            if (BigMapPathingMod.Settings.barGroupOutline) Widgets.DrawBox(b.rect, 1);
            // header: group name in its color
            Text.Font = GameFont.Tiny; Text.Anchor = TextAnchor.MiddleCenter;
            if (Mouse.IsOver(b.header)) Widgets.DrawBoxSolid(b.header, new Color(c.r, c.g, c.b, 0.2f));
            GUI.color = c;
            Widgets.Label(b.header, Title(b));
            GUI.color = Color.white;
            Text.Anchor = anchor;
            if (Mouse.IsOver(b.header)) TooltipHandler.TipRegion(b.header, $"{b.group.name}: {b.pawns.Count} colonists.\nClick: select the group. Right-click: rename, color, shrink to its icon, add selected, disband.");
            // icon: the group's first colonist, drawn by the game's own bar drawer
            if (b.pawns.Count > 0)
            {
                bar.drawer.DrawColonist(b.icon, b.pawns[0], b.maps[0], false, false);
                float ws = Mathf.Round(b.icon.width * BigMapPathingMod.Settings.barIconWeaponPct / 100f);
                if (BigMapPathingMod.Settings.barShowWeapons) DrawWeapon(new Rect(b.icon.center.x - ws / 2f, b.icon.yMax + 12f, ws, ws), b.pawns[0], b.maps[0]);
            }
            // the others, small, each with its weapon underneath
            for (int k = 0; k < b.minis.Count; k++)
            {
                Rect r = b.minis[k];
                DrawMini(r, b.pawns[k + 1], b.maps[k + 1]);
                float wm = Mathf.Round(r.width * BigMapPathingMod.Settings.barMiniWeaponPct / 100f);
                if (BigMapPathingMod.Settings.barShowWeapons) DrawWeapon(new Rect(r.center.x - wm / 2f, r.yMax, wm, wm), b.pawns[k + 1], b.maps[k + 1]);
            }
        }
        if (dragging && dragPawn != null)
        {
            Vector2 mp = UI.MousePositionOnUIInverted;
            float m = Mathf.Round(ColonistBar.BaseSize.x * Mathf.Max(0.5f, Find.ColonistBar.Scale) * BigMapPathingMod.Settings.barMiniPct / 100f);
            if (SlotAt(mp, out var tb, out int ti) && tb != null)
            {
                Rect target = ti == 0 ? tb.icon : (ti - 1 < tb.minis.Count ? tb.minis[ti - 1] : new Rect(tb.rect.xMax - 6f, tb.icon.y, 3f, tb.icon.height));
                GUI.color = ColorOf(tb.group); Widgets.DrawBox(target.ExpandedBy(2f), 2); GUI.color = Color.white;
            }
            DrawMini(new Rect(mp.x - m / 2f, mp.y - m / 2f, m, m), dragPawn, Find.CurrentMap);
        }
        Text.Font = font; Text.Anchor = anchor; GUI.color = color;
    }

    private static void DrawMini(Rect r, Pawn p, Map? map)
    {
        float alpha = (map != null && map != Find.CurrentMap) || WorldRendererUtility.WorldSelected ? 0.4f : 1f;
        GUI.color = new Color(1f, 1f, 1f, alpha);
        GUI.DrawTexture(r, ColonistBar.BGTex);
        if (p.needs?.mood != null && BigMapPathingMod.Settings.barMoodColors)
        {
            Rect mood = r.ContractedBy(1f);
            float h = mood.height * p.needs.mood.CurLevelPercentage;
            mood.yMin = mood.yMax - h;
            Color mc = MoodColor(p);
            Widgets.DrawBoxSolid(mood, new Color(mc.r, mc.g, mc.b, 0.45f * alpha));
            Widgets.DrawBoxSolid(new Rect(r.x, r.yMax - 3f, r.width, 3f), new Color(mc.r, mc.g, mc.b, alpha)); // solid strip at the bottom
        }
        // portrait, clipped to the small slot
        Widgets.BeginGroup(r);
        float k = r.width / ColonistBar.BaseSize.x;
        Vector2 ps = ColonistBarColonistDrawer.PawnTextureSize * k;
        GUI.DrawTexture(new Rect(1f, r.height - ps.y + 2f * k, ps.x, ps.y), PortraitsCache.Get(p, ColonistBarColonistDrawer.PawnTextureSize, Rot4.South, ColonistBarColonistDrawer.PawnTextureCameraOffset, 1.28205f));
        Widgets.EndGroup();
        if (p.Dead) { deadTex ??= ContentFinder<Texture2D>.Get("UI/Misc/DeadColonist"); GUI.DrawTexture(r, (Texture2D)deadTex); }
        else if (p.Downed) Widgets.DrawBoxSolid(r, new Color(0.9f, 0.1f, 0.1f, 0.25f * alpha));
        else if (p.InMentalState) Widgets.DrawBoxSolid(r, new Color(1f, 0.55f, 0f, 0.25f * alpha));
        bool selected = p.Dead ? (p.Corpse != null && Find.Selector.IsSelected(p.Corpse)) : Find.Selector.IsSelected(p);
        if (selected) { GUI.color = new Color(1f, 1f, 1f, alpha); Widgets.DrawBox(r, 2); }
        GUI.color = Color.white;
        if (Mouse.IsOver(r)) TooltipHandler.TipRegion(r, p.LabelCap);
    }

    private static void DrawWeapon(Rect r, Pawn p, Map? map)
    {
        ThingWithComps? w = p.equipment?.Primary;
        if (w == null || !w.def.IsWeapon || p.Dead) return;
        float alpha = (map != null && map != Find.CurrentMap) || WorldRendererUtility.WorldSelected ? 0.4f : 1f;
        GUI.color = new Color(1f, 1f, 1f, alpha);
        Widgets.ThingIcon(r, w, 1f, null, stackOfOne: true);
        GUI.color = Color.white;
        if (Mouse.IsOver(r)) TooltipHandler.TipRegion(r, w.LabelCap);
    }

    // Mood color: red = close to a mental break, yellow = in between, green = fine.
    // v1.0.7: the break threshold is a stat worked out from traits, health conditions, genes and more (the end-game
    // colony run spent ~1.8 ms per frame in the colonist bar); it is read once a second per pawn instead of every frame.
    // Only the color of the small mood bar can lag by up to a second; nothing in the game reads it.
    private static readonly Dictionary<int, (float at, float minor)> thresholds = new(); // bugcheck: ok R1 emptied by GameReset, capped at 512 entries
    private static float MinorThreshold(Pawn p)
    {
        float f = Time.realtimeSinceStartup; // v1.0.28 (audit E16): once a second as the comment says (60 frames was 4 s at 15 FPS)
        if (thresholds.TryGetValue(p.thingIDNumber, out var c) && f - c.at < 1f && f >= c.at) return c.minor; // bugcheck: ok R2 real-time seconds, not game ticks // bugcheck: ok R1 see the field
        float minor = p.mindState?.mentalBreaker?.BreakThresholdMinor ?? 0.35f;
        if (thresholds.Count > 512) thresholds.Clear();
        thresholds[p.thingIDNumber] = (f, minor); // bugcheck: ok R1 see the field
        return minor;
    }

    private static Color MoodColor(Pawn p)
    {
        float mood = p.needs.mood.CurLevel;
        float minor = MinorThreshold(p);
        if (mood < minor) return new Color(0.9f, 0.15f, 0.15f);
        if (mood < minor + 0.2f) return new Color(0.95f, 0.8f, 0.15f);
        return new Color(0.25f, 0.8f, 0.25f);
    }

    private static void DrawCollapsedRows()
    {
        if (collapsedRows.Count == 0) return;
        var bar = Find.ColonistBar;
        var locs = bar.DrawLocs;
        var font = Text.Font; var anchor = Text.Anchor;
        Text.Font = GameFont.Tiny; Text.Anchor = TextAnchor.MiddleCenter;
        foreach (var (entry, hidden) in collapsedRows)
        {
            if (entry >= locs.Count) continue;
            Rect r = new Rect(locs[entry].x + bar.Size.x - 20f, locs[entry].y, 20f, 14f);
            Widgets.DrawBoxSolid(r, new Color(0f, 0f, 0f, 0.7f));
            Widgets.Label(r, "+" + hidden);
            if (Mouse.IsOver(new Rect(locs[entry], bar.Size))) TooltipHandler.TipRegion(r, $"{hidden} more colonists. Click this badge (or right-click the portrait) to show the whole colonist bar again.");
        }
        Text.Font = font; Text.Anchor = anchor;
    }

    private static void SelectGroup(Box b)
    {
        if (b.pawns.Count == 0) return;
        Map? target = Find.CurrentMap;
        if (!b.maps.Contains(target)) { target = b.maps[0]; CameraJumper.TryJump(b.pawns[0]); }
        Find.Selector.ClearSelection();
        for (int k = 0; k < b.pawns.Count; k++)
        {
            Pawn p = b.pawns[k];
            if (b.maps[k] != target) continue;
            if (p.Spawned) Find.Selector.Select(p, playSound: false, forceDesignatorDeselect: false);
        }
        SoundDefOf.Click.PlayOneShotOnCamera();
    }

    private static List<Pawn> SelectedColonists() =>
        Find.Selector.SelectedPawns.Where(p => p.IsColonist || p.IsColonySubhumanPlayerControlled).ToList();

    private static List<FloatMenuOption> GroupMenu(Group g)
    {
        var o = new List<FloatMenuOption>
        {
            new("Rename", () => Find.WindowStack.Add(new Dialog_NameGroup(g.name, n => { g.name = n; Changed(); }))),
            new(g.collapsed ? $"This group only: show all members of {g.name}" : $"This group only: shrink {g.name} to its icon", () => { g.collapsed = !g.collapsed; Changed(); }),
            new("Color: " + PaletteNames[((g.color % Palette.Length) + Palette.Length) % Palette.Length] + " (click for next)", () => { g.color = (g.color + 1) % Palette.Length; Changed(); }),
        };
        var sel = SelectedColonists();
        if (sel.Count > 0) o.Add(new FloatMenuOption($"Add selected colonists ({sel.Count})", () => { foreach (var p in sel) Assign(p, g); Changed(); }));
        if (groups.IndexOf(g) > 0) o.Add(new FloatMenuOption("Move group left", () => { int i = groups.IndexOf(g); groups.RemoveAt(i); groups.Insert(i - 1, g); Changed(); }));
        if (groups.IndexOf(g) < groups.Count - 1) o.Add(new FloatMenuOption("Move group right", () => { int i = groups.IndexOf(g); groups.RemoveAt(i); groups.Insert(i + 1, g); Changed(); }));
        o.Add(new FloatMenuOption("Disband", () => { foreach (var id in g.ids) groupOf.Remove(id); groups.Remove(g); Changed(); }));
        return o;
    }

    private static List<FloatMenuOption> PawnMenu(Pawn p)
    {
        var sel = SelectedColonists();
        var who = sel.Contains(p) && sel.Count > 1 ? sel : new List<Pawn> { p };
        string whoLabel = who.Count > 1 ? $"{who.Count} selected colonists" : p.LabelShortCap;
        var o = new List<FloatMenuOption>();
        o.Add(new FloatMenuOption(BigMapPathingMod.Settings.colonyRowCollapsed ? "Whole colonist bar: show everyone again" : "Whole colonist bar: hide everyone except the first colonist", ToggleCollapsed));
        foreach (var g in groups)
        {
            var gg = g;
            o.Add(new FloatMenuOption($"Move {whoLabel} to {g.name}", () => { foreach (var x in who) Assign(x, gg); Changed(); }));
        }
        o.Add(new FloatMenuOption($"New group with {whoLabel}", () =>
        {
            var g = new Group { name = "Group " + (groups.Count + 1), color = NextColor() };
            groups.Add(g);
            foreach (var x in who) Assign(x, g);
            Changed();
            Find.WindowStack.Add(new Dialog_NameGroup(g.name, n => { g.name = n; Changed(); }));
        }));
        if (who.Any(x => groupOf.ContainsKey(x.ThingID)))
            o.Add(new FloatMenuOption($"Remove {whoLabel} from their group", () => { foreach (var x in who) Unassign(x); Changed(); }));
        return o;
    }

    private static void ToggleCollapsed()
    {
        BigMapPathingMod.Settings.colonyRowCollapsed = !BigMapPathingMod.Settings.colonyRowCollapsed;
        MarkDirty();
        try { LoadedModManager.GetMod<BigMapPathingMod>().WriteSettings(); } catch { }
    }

    private static int NextColor()
    {
        for (int c = 0; c < Palette.Length; c++) if (!groups.Any(x => x.color == c)) return c;
        return groups.Count % Palette.Length;
    }

    private static void Assign(Pawn p, Group g)
    {
        if (groupOf.TryGetValue(p.ThingID, out var cur) && cur == g) return; // already there (re-adding the only member used to orphan the group)
        Unassign(p);
        if (!groups.Contains(g)) groups.Add(g);
        g.ids.Add(p.ThingID);
        groupOf[p.ThingID] = g;
    }

    private static void Unassign(Pawn p)
    {
        if (!groupOf.TryGetValue(p.ThingID, out var old)) return;
        old.ids.Remove(p.ThingID);
        groupOf.Remove(p.ThingID);
        if (old.ids.Count == 0) groups.Remove(old);
    }

    private static void Changed() { Save(); MarkDirty(); }

    // ---------------- storage (outside the save) ----------------
    private static void EnsureLoaded()
    {
        if (ReferenceEquals(loadedFor, Current.Game)) return;
        loadedFor = Current.Game;
        groups.Clear(); groupOf.Clear();
        filePath = null;
        try
        {
            var info = Find.World?.info;
            if (info == null) return;
            string dir = Path.Combine(Path.GetDirectoryName(Stats.FilePath)!, "groups");
            // v0.47.1: a stable hash of the world seed (string.GetHashCode changes every launch on this runtime,
            // so groups were written to a new file each session and seemed lost after a restart)
            uint h = 2166136261;
            foreach (char ch in info.seedString ?? "") { h ^= ch; h *= 16777619; }
            filePath = Path.Combine(dir, $"{info.persistentRandomValue}_s{h % 100000}.txt");
            if (!File.Exists(filePath) && Directory.Exists(dir))
            {
                // groups saved by an earlier version: take the newest file of this world
                var old = new DirectoryInfo(dir).GetFiles($"{info.persistentRandomValue}_*.txt").OrderByDescending(f => f.LastWriteTimeUtc).FirstOrDefault();
                if (old != null) File.Copy(old.FullName, filePath);
            }
            if (!File.Exists(filePath)) return;
            foreach (string line in File.ReadAllLines(filePath))
            {
                var parts = line.Split('\t');
                if (parts.Length < 3) continue;
                var g = new Group { name = parts[0], collapsed = parts[1] == "1", color = parts.Length > 3 && int.TryParse(parts[3], out int col) ? col : groups.Count };
                foreach (string id in parts[2].Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries))
                    if (!groupOf.ContainsKey(id)) { g.ids.Add(id); groupOf[id] = g; }
                if (g.ids.Count > 0) groups.Add(g);
            }
        }
        catch (Exception e) { Log.Warning($"[BigMapPathing] Couldn't read colonist bar groups: {e.Message}"); }
    }

    private static void Save()
    {
        if (filePath == null) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(filePath)!);
            File.WriteAllLines(filePath, groups.Select(g => $"{g.name.Replace('\t', ' ')}\t{(g.collapsed ? 1 : 0)}\t{string.Join(",", g.ids)}\t{g.color}"));
        }
        catch (Exception e) { Log.Warning($"[BigMapPathing] Couldn't save colonist bar groups: {e.Message}"); }
    }

    private sealed class Dialog_NameGroup : Window
    {
        private string name;
        private readonly Action<string> done;
        private bool focused;
        public override Vector2 InitialSize => new Vector2(320f, 140f);

        public Dialog_NameGroup(string current, Action<string> done)
        {
            name = current; this.done = done;
            doCloseX = true; closeOnClickedOutside = true; absorbInputAroundWindow = true; forcePause = true;
        }

        public override void DoWindowContents(Rect inRect)
        {
            Text.Font = GameFont.Small;
            Widgets.Label(new Rect(0f, 0f, inRect.width, 24f), "Group name");
            GUI.SetNextControlName("BMPGroupName");
            name = Widgets.TextField(new Rect(0f, 30f, inRect.width, 30f), name);
            if (!focused) { UI.FocusControl("BMPGroupName", this); focused = true; }
            bool enter = Event.current.type == EventType.KeyDown && (Event.current.keyCode == KeyCode.Return || Event.current.keyCode == KeyCode.KeypadEnter);
            if (Widgets.ButtonText(new Rect(inRect.width - 100f, inRect.height - 32f, 100f, 32f), "OK") || enter)
            {
                if (!name.NullOrEmpty()) done(name.Trim());
                if (enter) Event.current.Use();
                Close();
            }
        }
    }
}
