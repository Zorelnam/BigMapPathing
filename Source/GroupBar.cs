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
    private sealed class Group { public string name = "Group"; public bool collapsed; public readonly List<string> ids = new(); }
    private sealed class Section { public Group? group; public Map? map; public int count; public Rect header; }

    private static readonly List<Group> groups = new();
    private static readonly Dictionary<string, Group> groupOf = new(); // pawn ThingID -> group
    private static readonly List<Section> sections = new();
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
        h.Patch(AccessTools.Method(t, nameof(ColonistBar.ColonistBarOnGUI)),
            prefix: new HarmonyMethod(typeof(GroupBar), nameof(OnGUI_Prefix)) { priority = Priority.High },
            postfix: new HarmonyMethod(typeof(GroupBar), nameof(OnGUI_Postfix)));
    }

    public static void MarkDirty() { try { Find.ColonistBar?.MarkColonistsDirty(); } catch { } }

    // ---------------- splitting the bar into groups ----------------
    public static void Recache_Prefix(ColonistBar __instance, out bool __state) => __state = dirtyRef != null && dirtyRef(__instance);

    public static void Recache_Postfix(ColonistBar __instance, bool __state)
    {
        if (!__state) return;
        sections.Clear();
        if (!On || entriesRef == null) return;
        try
        {
            EnsureLoaded();
            var entries = entriesRef(__instance);
            var rebuilt = new List<ColonistBar.Entry>(entries.Count + 4);
            int i = 0, g = 0;
            while (i < entries.Count)
            {
                int vg = entries[i].group, start = i;
                while (i < entries.Count && entries[i].group == vg) i++;
                Map? map = entries[start].map;
                if (map == null || groups.Count == 0) { Emit(rebuilt, entries, start, i, null, map, ref g); continue; } // caravans stay as they are
                var rest = new List<ColonistBar.Entry>();
                var byGroup = new Dictionary<Group, List<ColonistBar.Entry>>();
                for (int k = start; k < i; k++)
                {
                    var e = entries[k];
                    if (e.pawn != null && groupOf.TryGetValue(e.pawn.ThingID, out var grp))
                    {
                        if (!byGroup.TryGetValue(grp, out var l)) byGroup[grp] = l = new List<ColonistBar.Entry>();
                        l.Add(e);
                    }
                    else rest.Add(e);
                }
                foreach (var grp in groups)
                {
                    if (!byGroup.TryGetValue(grp, out var l)) continue;
                    var sec = new Section { group = grp, map = map, count = l.Count };
                    sections.Add(sec);
                    if (grp.collapsed) rebuilt.Add(new ColonistBar.Entry(null, map, g));
                    else foreach (var e in l) rebuilt.Add(new ColonistBar.Entry(e.pawn, map, g));
                    g++;
                }
                bool onlyEmpty = rest.Count == 1 && rest[0].pawn == null;
                if (rest.Count > 0 && !(onlyEmpty && byGroup.Count > 0))
                {
                    sections.Add(new Section { group = null, map = map, count = rest.Count });
                    foreach (var e in rest) rebuilt.Add(new ColonistBar.Entry(e.pawn, map, g));
                    g++;
                }
            }
            entries.Clear();
            entries.AddRange(rebuilt);
            var reorder = reorderRef!(__instance);
            reorder.Clear();
            for (int k = 0; k < entries.Count; k++) reorder.Add(-1);
            float scale;
            finderRef!(__instance).CalculateDrawLocs(locsRef!(__instance), out scale, g);
            scaleRef!(__instance) = scale;
            LayoutHeaders(__instance, entries);
        }
        catch (Exception e)
        {
            Log.ErrorOnce($"[BigMapPathing] Colonist bar groups failed, showing the normal bar: {e.Message}", 77140480);
            sections.Clear();
            BigMapPathingMod.Settings.groupedBar = false;
            MarkDirty();
        }
    }

    private static void Emit(List<ColonistBar.Entry> outList, List<ColonistBar.Entry> src, int from, int to, Group? grp, Map? map, ref int g)
    {
        sections.Add(new Section { group = grp, map = map, count = to - from });
        for (int k = from; k < to; k++) outList.Add(new ColonistBar.Entry(src[k].pawn, src[k].map, g));
        g++;
    }

    private static void LayoutHeaders(ColonistBar bar, List<ColonistBar.Entry> entries)
    {
        var locs = locsRef!(bar);
        Vector2 size = ColonistBar.BaseSize * scaleRef!(bar);
        for (int s = 0; s < sections.Count; s++)
        {
            float minX = float.MaxValue, maxX = 0f, maxY = 0f;
            for (int k = 0; k < entries.Count && k < locs.Count; k++)
            {
                if (entries[k].group != s) continue;
                minX = Mathf.Min(minX, locs[k].x); maxX = Mathf.Max(maxX, locs[k].x + size.x); maxY = Mathf.Max(maxY, locs[k].y + size.y);
            }
            if (minX == float.MaxValue) continue;
            float pad = 12f * scaleRef(bar);
            sections[s].header = new Rect(minX - pad, maxY + pad, Mathf.Max(60f, maxX - minX + 2 * pad), 18f);
        }
    }

    // ---------------- drawing and clicks ----------------
    public static void OnGUI_Prefix()
    {
        if (!On || sections.Count == 0 || Event.current == null) return;
        var ev = Event.current;
        if (ev.type != EventType.MouseDown && ev.type != EventType.MouseUp) return;
        Vector2 mouse = UI.MousePositionOnUIInverted;
        for (int s = 0; s < sections.Count; s++)
        {
            var sec = sections[s];
            if (sec.group == null || !sec.header.Contains(mouse)) continue;
            if (ev.type == EventType.MouseUp && ev.button == 0) { SelectGroup(sec); ev.Use(); return; }
            if (ev.type == EventType.MouseDown && ev.button == 1) { Find.WindowStack.Add(new FloatMenu(GroupMenu(sec.group))); ev.Use(); return; }
        }
        if (ev.type == EventType.MouseDown && ev.button == 1)
        {
            Pawn? p = PawnAt(mouse);
            if (p != null) { Find.WindowStack.Add(new FloatMenu(PawnMenu(p))); ev.Use(); }
        }
    }

    private static Pawn? PawnAt(Vector2 mouse)
    {
        var bar = Find.ColonistBar;
        if (bar == null || locsRef == null || entriesRef == null) return null;
        var entries = bar.Entries;
        var locs = bar.DrawLocs;
        Vector2 size = bar.Size;
        for (int k = 0; k < entries.Count && k < locs.Count; k++)
            if (entries[k].pawn != null && new Rect(locs[k].x, locs[k].y, size.x, size.y).Contains(mouse)) return entries[k].pawn;
        return null;
    }

    public static void OnGUI_Postfix(bool __runOriginal)
    {
        if (!__runOriginal || !On || sections.Count == 0 || Event.current.type != EventType.Repaint) return;
        var font = Text.Font; var anchor = Text.Anchor;
        Text.Font = GameFont.Tiny; Text.Anchor = TextAnchor.MiddleCenter;
        for (int s = 0; s < sections.Count; s++)
        {
            var sec = sections[s];
            if (sec.group == null || sec.header.width <= 0f) continue;
            Rect r = sec.header;
            Widgets.DrawBoxSolid(r, Mouse.IsOver(r) ? new Color(0.25f, 0.25f, 0.25f, 0.85f) : new Color(0.12f, 0.12f, 0.12f, 0.7f));
            string label = sec.group.collapsed ? $"▸ {sec.group.name} ({sec.count})" : sec.group.name;
            Widgets.Label(r, label);
            if (Mouse.IsOver(r)) TooltipHandler.TipRegion(r, "Click: select the group. Right-click: rename, collapse, add selected, disband.");
        }
        Text.Font = font; Text.Anchor = anchor;
    }

    private static void SelectGroup(Section sec)
    {
        if (sec.group == null) return;
        var pawns = Members(sec.group, sec.map);
        if (pawns.Count == 0) return;
        if (sec.map != null && Find.CurrentMap != sec.map) { CameraJumper.TryJump(pawns[0]); }
        Find.Selector.ClearSelection();
        foreach (var p in pawns) if (p.Spawned && p.Map == Find.CurrentMap) Find.Selector.Select(p, playSound: false, forceDesignatorDeselect: false);
        SoundDefOf.Click.PlayOneShotOnCamera();
    }

    private static List<Pawn> Members(Group g, Map? map)
    {
        var list = new List<Pawn>();
        foreach (var e in Find.ColonistBar.Entries)
            if (e.pawn != null && !e.pawn.Dead && (map == null || e.map == map) && groupOf.TryGetValue(e.pawn.ThingID, out var x) && x == g) list.Add(e.pawn);
        // collapsed groups have no portrait entries: find them on the map instead
        if (list.Count == 0 && map != null)
            foreach (var p in map.mapPawns.FreeColonists)
                if (groupOf.TryGetValue(p.ThingID, out var x) && x == g) list.Add(p);
        return list;
    }

    private static List<Pawn> SelectedColonists() =>
        Find.Selector.SelectedPawns.Where(p => p.IsColonist || p.IsColonySubhumanPlayerControlled).ToList();

    private static List<FloatMenuOption> GroupMenu(Group g)
    {
        var o = new List<FloatMenuOption>
        {
            new("Rename", () => Find.WindowStack.Add(new Dialog_NameGroup(g.name, n => { g.name = n; Changed(); }))),
            new(g.collapsed ? "Expand" : "Collapse", () => { g.collapsed = !g.collapsed; Changed(); }),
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
        foreach (var g in groups)
        {
            var gg = g;
            o.Add(new FloatMenuOption($"Move {whoLabel} to {g.name}", () => { foreach (var x in who) Assign(x, gg); Changed(); }));
        }
        o.Add(new FloatMenuOption($"New group with {whoLabel}", () =>
        {
            var g = new Group { name = "Group " + (groups.Count + 1) };
            groups.Add(g);
            foreach (var x in who) Assign(x, g);
            Changed();
            Find.WindowStack.Add(new Dialog_NameGroup(g.name, n => { g.name = n; Changed(); }));
        }));
        if (who.Any(x => groupOf.ContainsKey(x.ThingID)))
            o.Add(new FloatMenuOption($"Remove {whoLabel} from their group", () => { foreach (var x in who) Unassign(x); Changed(); }));
        return o;
    }

    private static void Assign(Pawn p, Group g)
    {
        Unassign(p);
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
            filePath = Path.Combine(dir, $"{info.persistentRandomValue}_{Math.Abs((info.seedString ?? "").GetHashCode() % 100000)}.txt");
            if (!File.Exists(filePath)) return;
            foreach (string line in File.ReadAllLines(filePath))
            {
                var parts = line.Split('\t');
                if (parts.Length < 3) continue;
                var g = new Group { name = parts[0], collapsed = parts[1] == "1" };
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
            File.WriteAllLines(filePath, groups.Select(g => $"{g.name.Replace('\t', ' ')}\t{(g.collapsed ? 1 : 0)}\t{string.Join(",", g.ids)}"));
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
