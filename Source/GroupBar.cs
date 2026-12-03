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
    private sealed class Box { public Group group = null!; public readonly List<Pawn> pawns = new(); public readonly List<Map?> maps = new(); public Rect rect, header, icon; public readonly List<Rect> minis = new(); }

    private static readonly Color[] Palette =
    {
        new Color(0.95f, 0.35f, 0.35f), new Color(0.45f, 0.85f, 0.4f), new Color(0.4f, 0.65f, 1f), new Color(1f, 0.85f, 0.3f),
        new Color(0.8f, 0.5f, 1f), new Color(1f, 0.6f, 0.25f), new Color(0.35f, 0.9f, 0.9f), new Color(1f, 0.5f, 0.8f),
    };
    private static readonly string[] PaletteNames = { "Red", "Green", "Blue", "Yellow", "Purple", "Orange", "Cyan", "Pink" };
    private static Color ColorOf(Group g) => Palette[((g.color % Palette.Length) + Palette.Length) % Palette.Length];
    private static Texture2D? deadTex;
    private static float layoutScreenW = -1f;

    private static readonly List<Group> groups = new();
    private static readonly Dictionary<string, Group> groupOf = new(); // pawn ThingID -> group
    private static readonly List<Box> boxes = new();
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
        h.Patch(AccessTools.Method(t, nameof(ColonistBar.TryGetEntryAt)),
            postfix: new HarmonyMethod(typeof(GroupBar), nameof(TryGetEntryAt_Postfix)));
        h.Patch(AccessTools.Method(t, nameof(ColonistBar.ColonistBarOnGUI)),
            prefix: new HarmonyMethod(typeof(GroupBar), nameof(OnGUI_Prefix)) { priority = Priority.High },
            postfix: new HarmonyMethod(typeof(GroupBar), nameof(OnGUI_Postfix)));
    }

    public static void MarkDirty() { try { Find.ColonistBar?.MarkColonistsDirty(); } catch { } }

    // ---------------- taking grouped colonists out of the bar ----------------
    public static void Recache_Prefix(ColonistBar __instance, out bool __state) => __state = dirtyRef != null && dirtyRef(__instance);

    public static void Recache_Postfix(ColonistBar __instance, bool __state)
    {
        if (!__state) return;
        boxes.Clear();
        layoutScreenW = -1f;
        if (!On || entriesRef == null) return;
        try
        {
            EnsureLoaded();
            barRef = __instance;
            if (groups.Count == 0) return;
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
                    else if (e.pawn != null) kept.Add(new ColonistBar.Entry(e.pawn, e.map, g));
                }
                // a map whose colonists are all in groups keeps no empty slot; a map with no colonists at all keeps vanilla's
                if (kept.Count == before && (i - start == 1 && entries[start].pawn == null)) kept.Add(new ColonistBar.Entry(null, map, g));
                if (kept.Count > before) g++;
            }
            foreach (var grp in groups) if (byGroup.TryGetValue(grp, out var box)) boxes.Add(box);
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
        float m = Mathf.Round(S.x * 0.5f), gap = 2f, header = 18f, pad = 6f, spacing = 25f * scale;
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
        float rowH = header + S.y + 18f + pad;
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
                    int col = (k - 1) / 2, row = (k - 1) % 2;
                    b.minis.Add(new Rect(b.icon.xMax + gap + col * (m + gap), b.icon.y + row * (m + gap), m, m));
                }
            x += w + spacing;
        }
    }

    private static float BoxWidth(Box b, float s, float m, float gap, float pad)
    {
        int extra = b.group.collapsed ? 0 : b.pawns.Count - 1;
        int cols = (extra + 1) / 2;
        float w = pad + s + (cols > 0 ? gap + cols * (m + gap) : 0f) + pad;
        Text.Font = GameFont.Tiny;
        float nameW = Text.CalcSize(Title(b)).x + 2 * pad;
        Text.Font = GameFont.Small;
        return Mathf.Max(w, Mathf.Min(nameW, 160f));
    }

    private static string Title(Box b) => b.group.collapsed ? $"{b.group.name} (+{b.pawns.Count - 1})" : b.group.name;

    // The game's selection asks the bar "which colonist is at this point?": answer for the group boxes too,
    // so clicking, shift-clicking and double-clicking work exactly like on the normal bar.
    public static void TryGetEntryAt_Postfix(Vector2 pos, ref ColonistBar.Entry entry, ref bool __result)
    {
        if (__result || !On || boxes.Count == 0) return;
        Pawn? p = PawnAtBoxes(pos, out Map? map);
        if (p == null) return;
        entry = new ColonistBar.Entry(p, map, -1);
        __result = true;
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

    // ---------------- clicks ----------------
    public static void OnGUI_Prefix()
    {
        if (!On || boxes.Count == 0 || Event.current == null) return;
        if (layoutScreenW != UI.screenWidth) Layout();
        var ev = Event.current;
        if (ev.type != EventType.MouseDown && ev.type != EventType.MouseUp) return;
        Vector2 mouse = UI.MousePositionOnUIInverted;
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
        if (boxes.Count == 0) { if (groups.Count == 0) DrawHint(); return; }
        if (layoutScreenW != UI.screenWidth) Layout();
        var bar = Find.ColonistBar;
        var font = Text.Font; var anchor = Text.Anchor; var color = GUI.color;
        foreach (var b in boxes)
        {
            Color c = ColorOf(b.group);
            Widgets.DrawBoxSolid(b.rect, new Color(0.08f, 0.08f, 0.08f, 0.55f));
            GUI.color = new Color(c.r, c.g, c.b, 0.9f);
            Widgets.DrawBox(b.rect, 1);
            // header: group name in its color
            Text.Font = GameFont.Tiny; Text.Anchor = TextAnchor.MiddleCenter;
            if (Mouse.IsOver(b.header)) Widgets.DrawBoxSolid(b.header, new Color(c.r, c.g, c.b, 0.2f));
            GUI.color = c;
            Widgets.Label(b.header, Title(b));
            GUI.color = Color.white;
            Text.Anchor = anchor;
            if (Mouse.IsOver(b.header)) TooltipHandler.TipRegion(b.header, $"{b.group.name}: {b.pawns.Count} colonists.\nClick: select the group. Right-click: rename, color, collapse, add selected, disband.");
            // icon: the group's first colonist, drawn by the game's own bar drawer
            if (b.pawns.Count > 0)
                bar.drawer.DrawColonist(b.icon, b.pawns[0], b.maps[0], false, false);
            // the others, small
            for (int k = 0; k < b.minis.Count; k++) DrawMini(b.minis[k], b.pawns[k + 1], b.maps[k + 1]);
        }
        Text.Font = font; Text.Anchor = anchor; GUI.color = color;
    }

    private static void DrawMini(Rect r, Pawn p, Map? map)
    {
        float alpha = (map != null && map != Find.CurrentMap) || WorldRendererUtility.WorldSelected ? 0.4f : 1f;
        GUI.color = new Color(1f, 1f, 1f, alpha);
        GUI.DrawTexture(r, ColonistBar.BGTex);
        if (p.needs?.mood != null)
        {
            Rect mood = r.ContractedBy(1f);
            float h = mood.height * p.needs.mood.CurLevelPercentage;
            mood.yMin = mood.yMax - h;
            Widgets.DrawBoxSolid(mood, new Color(0.4f, 0.47f, 0.53f, 0.44f * alpha));
        }
        // portrait, clipped to the small slot
        Widgets.BeginGroup(r);
        float k = r.width / ColonistBar.BaseSize.x;
        Vector2 ps = ColonistBarColonistDrawer.PawnTextureSize * k;
        GUI.DrawTexture(new Rect(1f, r.height - ps.y + 2f * k, ps.x, ps.y), PortraitsCache.Get(p, ColonistBarColonistDrawer.PawnTextureSize, Rot4.South, ColonistBarColonistDrawer.PawnTextureCameraOffset, 1.28205f));
        Widgets.EndGroup();
        if (p.Dead) { deadTex ??= ContentFinder<Texture2D>.Get("UI/Misc/DeadColonist"); GUI.DrawTexture(r, deadTex); }
        else if (p.Downed) Widgets.DrawBoxSolid(r, new Color(0.9f, 0.1f, 0.1f, 0.25f * alpha));
        else if (p.InMentalState) Widgets.DrawBoxSolid(r, new Color(1f, 0.55f, 0f, 0.25f * alpha));
        bool selected = p.Dead ? (p.Corpse != null && Find.Selector.IsSelected(p.Corpse)) : Find.Selector.IsSelected(p);
        if (selected) { GUI.color = new Color(1f, 1f, 1f, alpha); Widgets.DrawBox(r, 2); }
        GUI.color = Color.white;
        if (Mouse.IsOver(r)) TooltipHandler.TipRegion(r, p.LabelCap);
    }

    private static void DrawHint() { }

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
            new(g.collapsed ? "Expand" : "Collapse", () => { g.collapsed = !g.collapsed; Changed(); }),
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

    private static int NextColor()
    {
        for (int c = 0; c < Palette.Length; c++) if (!groups.Any(x => x.color == c)) return c;
        return groups.Count % Palette.Length;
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
