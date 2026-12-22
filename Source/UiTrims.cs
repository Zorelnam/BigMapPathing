using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace BigMapPathing;

/// <summary>
/// v0.45 interface trims, in the spirit of the colonist bar mods: don't redo the same work every frame.
/// Alert checks: vanilla re-checks 1/24 of all alerts every frame, so the faster frames come, the more often
/// every alert scans the map (with modded alerts looping over every animal or item, ~16% of the non-simulation
/// frame time on a 1000x1000 map). With a limit set, the next batch is only checked once that much real time has
/// passed; the alerts on screen stay as they are in between. The order and the batches are vanilla's.
/// </summary>
public static class UiTrims
{
    private static float lastAlertCheck = -1f;
    public static long AlertBatchesSkipped;

    public static void Apply(Harmony h)
    {
        activeRef = AccessTools.FieldRefAccess<AlertsReadout, System.Collections.Generic.List<Alert>>("activeAlerts");
        mouseoverRef = AccessTools.FieldRefAccess<AlertsReadout, int>("mouseoverAlertIndex");
        h.Patch(AccessTools.Method(typeof(AlertsReadout), nameof(AlertsReadout.AlertsReadoutUpdate)),
            prefix: new HarmonyMethod(typeof(UiTrims), nameof(Alerts_Prefix)));
    }

    private static AccessTools.FieldRef<AlertsReadout, System.Collections.Generic.List<Alert>> activeRef = null!;
    private static AccessTools.FieldRef<AlertsReadout, int> mouseoverRef = null!;

    public static bool Alerts_Prefix(AlertsReadout __instance, bool __runOriginal)
    {
        if (!__runOriginal) return false;
        int ms = BigMapPathingMod.Settings.alertCheckMs;
        if (ms <= 0) return true;
        // v1.0.28 (audit E8, 1.7 checked): the game checks quest alerts (shuttle leaving, deadlines) only on frames where
        // Time.frameCount % 20 == 0. At a steady frame rate our allowed frames could never land on one; those always run.
        if (Time.frameCount % 20 == 0) return true;
        float now = Time.realtimeSinceStartup;
        if (lastAlertCheck >= 0f && now >= lastAlertCheck && now - lastAlertCheck < ms / 1000f) { AlertBatchesSkipped++; KeepActiveAlive(__instance); return false; } // bugcheck: ok R2 real-time seconds, not game ticks; now < last is handled
        lastAlertCheck = now;
        return true;
    }

    /// <summary>
    /// v0.48.2: vanilla's per-frame AlertActiveUpdate must still run on skipped frames. Red (critical) alerts post
    /// "Critical alert: ..." whenever they weren't updated on the previous frame, so skipping it re-posted the
    /// message (e.g. major break risk) after every skipped stretch. Same loop and error handling as vanilla.
    /// </summary>
    private static void KeepActiveAlive(AlertsReadout r)
    {
        var list = activeRef(r);
        if (list == null) return;
        for (int i = list.Count - 1; i >= 0; i--)
        {
            Alert a = list[i];
            try { a.AlertActiveUpdate(); }
            catch (System.Exception ex) { Log.ErrorOnce("Exception updating alert " + a + ": " + ex, 743575); list.RemoveAt(i); }
        }
        // v1.0.50: the other thing the game does every frame: arrows to the culprits of the alert under the mouse. They are
        // cleared each frame, so on skipped frames they flickered. (AlertsReadoutUpdate, 1.7.5041)
        ref int over = ref mouseoverRef(r);
        if (over >= 0 && over < list.Count)
        {
            var culprits = list[over].GetReport().AllCulprits;
            if (culprits != null) foreach (var t in culprits) TargetHighlighter.Highlight(t);
        }
        over = -1;
    }
}

/// <summary>
/// v0.52 switch off single alerts. A switched-off alert type is never recalculated and is removed from the alerts
/// on screen; every other alert is checked exactly as before.
/// </summary>
public static class AlertToggle
{
    private static readonly System.Collections.Generic.HashSet<System.Type> off = new();
    private static bool built;
    private static AccessTools.FieldRef<AlertsReadout, System.Collections.Generic.List<Alert>> activeRef = null!;
    public static long Skipped;

    public static void Apply(Harmony h)
    {
        activeRef = AccessTools.FieldRefAccess<AlertsReadout, System.Collections.Generic.List<Alert>>("activeAlerts");
        h.Patch(AccessTools.Method(typeof(AlertsReadout), "CheckAddOrRemoveAlert"),
            prefix: new HarmonyMethod(typeof(AlertToggle), nameof(Check_Prefix)) { priority = Priority.First });
    }

    private static void Build()
    {
        built = true;
        off.Clear();
        foreach (string name in BigMapPathingMod.Settings.disabledAlerts)
        {
            var t = GenTypes.GetTypeInAnyAssembly(name);
            if (t != null) off.Add(t);
        }
    }

    public static bool Check_Prefix(AlertsReadout __instance, Alert __0, bool __runOriginal)
    {
        if (!__runOriginal) return false;
        if (!built) Build();
        if (off.Count == 0 || __0 == null || !off.Contains(__0.GetType())) return true;
        Skipped++;
        var list = activeRef(__instance);
        if (list != null) list.Remove(__0);
        return false;
    }

    public static void Set(string key, bool on)
    {
        var l = BigMapPathingMod.Settings.disabledAlerts;
        if (on) l.Remove(key); else if (!l.Contains(key)) l.Add(key);
        built = false;
    }

    public static void EnableAll() { BigMapPathingMod.Settings.disabledAlerts.Clear(); built = false; }

    public struct Entry { public string key, label, mod; }
    private static System.Collections.Generic.List<Entry>? all;
    private static bool allLive;

    public static System.Collections.Generic.List<Entry> AllAlerts()
    {
        if (all != null && (allLive || Current.ProgramState != ProgramState.Playing)) return all;
        // Labels come from the alerts the game already made (only while a game is loaded); no alert is created here.
        var labels = new System.Collections.Generic.Dictionary<System.Type, string>();
        var labelField = AccessTools.Field(typeof(Alert), "defaultLabel");
        var allField = AccessTools.Field(typeof(AlertsReadout), "AllAlerts");
        bool live = false;
        try
        {
            if (Current.ProgramState == ProgramState.Playing && Find.UIRoot is UIRoot_Play ui && ui.alerts != null
                && allField?.GetValue(ui.alerts) is System.Collections.Generic.List<Alert> list)
            {
                live = true;
                foreach (Alert a in list) if (a != null && !labels.ContainsKey(a.GetType())) labels[a.GetType()] = labelField?.GetValue(a) as string ?? "";
            }
        }
        catch { }
        var result = new System.Collections.Generic.List<Entry>();
        foreach (var t in GenTypes.AllSubclassesNonAbstract(typeof(Alert)))
        {
            labels.TryGetValue(t, out string? label);
            if (string.IsNullOrEmpty(label)) label = GenText.SplitCamelCase(t.Name.Replace("Alert_", ""));
            string mod = "game";
            foreach (var m in LoadedModManager.RunningMods)
                if (m.assemblies?.loadedAssemblies != null && m.assemblies.loadedAssemblies.Contains(t.Assembly)) { mod = m.Name; break; }
            result.Add(new Entry { key = t.FullName ?? t.Name, label = label!.CapitalizeFirst(), mod = mod });
        }
        result.Sort((x, y) => string.Compare(x.label, y.label, System.StringComparison.OrdinalIgnoreCase));
        all = result; allLive = live; // built again once a game is loaded, for the real names
        return result;
    }
}

/// <summary>
/// v0.53 portrait redraw limit. The interface profiler showed portraits being re-rendered ~14 times a second
/// (~0.9 ms each, ~40% of all interface time): every change to a pawn's health conditions (HediffSet.DirtyCache),
/// graphics, posture or downed state marks its portrait dirty, and many mods change conditions all the time.
/// With this on, a pawn's portrait is marked dirty at most once per second; later requests within that second are
/// held and applied when it is up, so the newest look always shows, at most a second late.
/// v1.0.16: also the red damage flash. While a pawn flashes after being hit, the game redraws its portrait on every
/// frame (in fights ~0.3 ms per frame on the end-game colony). With this on, flashing portraits are redrawn at most
/// 4 times a second, and once more when the flash is over, so no red tint stays.
/// </summary>
public static class PortraitThrottle
{
    private static float Interval => System.Math.Max(1, BigMapPathingMod.Settings.portraitLimitSeconds);
    private static readonly System.Collections.Generic.Dictionary<Pawn, float> last = new();
    private static readonly System.Collections.Generic.Dictionary<Pawn, int> counts = new();
    private static readonly System.Collections.Generic.HashSet<Pawn> pending = new();
    private static readonly System.Collections.Generic.List<Pawn> buf = new();
    private static bool releasing;
    public static long Passed, Held;

    public static void Apply(Harmony h)
    {
        h.Patch(AccessTools.Method(typeof(PortraitsCache), nameof(PortraitsCache.SetDirty)),
            prefix: new HarmonyMethod(typeof(PortraitThrottle), nameof(SetDirty_Prefix)) { priority = Priority.First });
        h.Patch(AccessTools.Method(typeof(PortraitsCache), nameof(PortraitsCache.PortraitsCacheUpdate)),
            postfix: new HarmonyMethod(typeof(PortraitThrottle), nameof(Update_Postfix)));
        var animated = AccessTools.Method(typeof(PortraitsCache), "SetAnimatedPortraitsDirty");
        var isAnim = AccessTools.Method(typeof(PortraitsCache), "IsAnimated", new[] { typeof(Pawn) });
        cacheField = AccessTools.Field(typeof(PortraitsCache), "cachedPortraits");
        if (animated != null && isAnim != null && cacheField != null)
        {
            isAnimated = AccessTools.MethodDelegate<System.Func<Pawn, bool>>(isAnim);
            h.Patch(animated, prefix: new HarmonyMethod(typeof(PortraitThrottle), nameof(Flash_Prefix)),
                postfix: new HarmonyMethod(typeof(PortraitThrottle), nameof(Flash_Postfix)));
        }
    }

    // ---- v1.0.16: damage-flash redraws at most 4 times a second ----
    private static System.Reflection.FieldInfo? cacheField;
    private static System.Func<Pawn, bool>? isAnimated;
    private static readonly System.Collections.Generic.HashSet<Pawn> flashing = new();
    private static float lastFlash = -1f;
    public static long FlashSkipped;

    public static bool Flash_Prefix(bool __runOriginal)
    {
        if (!__runOriginal) return false;
        if (!BigMapPathingMod.Settings.portraitLimit || isAnimated == null) return true;
        ForgetOldGame();
        float now = Time.realtimeSinceStartup;
        if (now >= lastFlash && now - lastFlash < 0.25f) { FlashSkipped++; return false; } // bugcheck: ok R2 real-time seconds; now < last handled
        lastFlash = now;
        // pawns that flashed at the last redraw and have stopped: one more redraw now, so no red tint stays
        if (flashing.Count == 0) return true;
        buf.Clear();
        foreach (Pawn p in flashing) if (p.Destroyed || !isAnimated(p)) buf.Add(p);
        releasing = true;
        try { foreach (Pawn p in buf) { flashing.Remove(p); if (!p.Destroyed) PortraitsCache.SetDirty(p); } }
        catch (System.Exception e) { Log.ErrorOnce($"[BigMapPathing] Portrait redraw limit (flash): {e.Message}", 0x9077A3); }
        finally { releasing = false; buf.Clear(); }
        return true;
    }

    // after a redraw that ran: remember which cached portraits are flashing
    public static void Flash_Postfix(bool __runOriginal)
    {
        if (!__runOriginal || !BigMapPathingMod.Settings.portraitLimit || isAnimated == null || cacheField == null) return;
        try
        {
            if (cacheField.GetValue(null) is not System.Collections.IDictionary outer) { Log.WarningOnce("[BigMapPathing] Portrait redraw limit: the game's portrait cache has another shape; flashing portraits get no final redraw.", 0x9077A5); return; } // v1.0.28 (audit E13: fine in 1.7, now not silent)
            foreach (System.Collections.DictionaryEntry e in outer)
                if (e.Value is System.Collections.IDictionary inner)
                    foreach (object k in inner.Keys)
                        if (k is Pawn p && !p.Destroyed && isAnimated(p)) flashing.Add(p);
        }
        catch (System.Exception e) { Log.ErrorOnce($"[BigMapPathing] Portrait redraw limit (flash): {e.Message}", 0x9077A4); }
    }

    private static Game? game;

    /// <summary>v0.87.1: pawns of a game that was left keep that whole game in memory; forget them.</summary>
    private static void ForgetOldGame()
    {
        if (ReferenceEquals(game, Current.Game)) return;
        game = Current.Game;
        last.Clear(); counts.Clear(); pending.Clear(); flashing.Clear(); // bugcheck: ok R6 only when a different game is loaded
    }

    public static bool SetDirty_Prefix(Pawn __0, bool __runOriginal)
    {
        if (!__runOriginal) return false;
        if (__0 == null) return true;
        ForgetOldGame();
        if (BigMapPathingMod.Settings.profileUi) { counts.TryGetValue(__0, out int c); counts[__0] = c + 1; }
        if (!BigMapPathingMod.Settings.portraitLimit || releasing) { Passed++; return true; }
        float now = Time.realtimeSinceStartup;
        if (last.TryGetValue(__0, out float t) && now >= t && now - t < Interval) { pending.Add(__0); Held++; return false; } // bugcheck: ok R2 real-time seconds; now < t handled
        last[__0] = now;
        Passed++;
        return true;
    }

    // Once a frame: requests held for a second or more go through (newest look shown).
    public static void Update_Postfix()
    {
        ForgetOldGame();
        if (pending.Count == 0) { if (last.Count > 512) last.Clear(); return; }
        float now = Time.realtimeSinceStartup;
        buf.Clear();
        foreach (Pawn p in pending) if (!last.TryGetValue(p, out float t) || now < t || now - t >= Interval) buf.Add(p); // bugcheck: ok R2 real-time seconds; now < t handled
        if (buf.Count == 0) return;
        releasing = true;
        try
        {
            foreach (Pawn p in buf)
            {
                pending.Remove(p);
                last[p] = now;
                if (!p.Destroyed) PortraitsCache.SetDirty(p);
            }
        }
        catch (System.Exception e) { Log.ErrorOnce($"[BigMapPathing] Portrait redraw limit: {e.Message}", 0x9077A1); }
        finally { releasing = false; buf.Clear(); }
    }

    /// <summary>v0.81: the limit was switched off (its hooks are being removed): held redraws go through now.</summary>
    public static void ReleaseAll()
    {
        if (pending.Count == 0) return;
        buf.Clear(); buf.AddRange(pending); pending.Clear();
        try { foreach (Pawn p in buf) if (!p.Destroyed) PortraitsCache.SetDirty(p); }
        catch (System.Exception e) { Log.ErrorOnce($"[BigMapPathing] Portrait redraw limit: {e.Message}", 0x9077A2); }
        finally { buf.Clear(); }
    }

    /// <summary>Pawns whose portrait was marked dirty most often (counted while the interface profiler is on).</summary>
    public static string Top()
    {
        if (counts.Count == 0) return "none counted (turn on the interface profiler)";
        var l = new System.Collections.Generic.List<System.Collections.Generic.KeyValuePair<Pawn, int>>(counts);
        l.Sort((a, b) => b.Value.CompareTo(a.Value));
        var sb = new System.Text.StringBuilder();
        for (int i = 0; i < l.Count && i < 3; i++) sb.Append(i > 0 ? ", " : "").Append(l[i].Key.LabelShortCap).Append(' ').Append(l[i].Value);
        return sb.ToString();
    }
}

/// <summary>
/// v1.0.18 right-click menu refresh limit (interface trim, off by default; idea from Float Menu Performance Optimizer,
/// our own code). While a right-click menu is open, FloatMenuMap.DoWindowContents rebuilds every option the selected
/// pawns could have (FloatMenuMakerMap.GetOptions: every option provider, every mod's menu patch) every 4th frame, to
/// grey out options that stopped being possible. With a limit, it rebuilds at most once per that much real time.
/// An option that stops being possible can look clickable a little longer; clicking it is still checked by the game
/// (FloatMenuMap.PreOptionChosen rebuilds and compares before the action runs), so nothing invalid happens.
/// Hooked only while the limit is on (ADR-0011); stands aside if another mod patches the menu's drawing.
/// </summary>
public static class FloatMenuLimit
{
    public static long Rebuilds, RebuildTicks;
    public static bool Aside;
    public static string AsideWhy = "";
    public static int TestMs = -1; // the colony test's A/B; -1 = the setting
    private static int Ms => TestMs >= 0 ? TestMs : BigMapPathingMod.Settings.floatMenuRefreshMs;
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<FloatMenuMap, System.Runtime.CompilerServices.StrongBox<float>> last = new();

    public static void Apply(Harmony h)
    {
        var m = AccessTools.Method(typeof(FloatMenuMap), nameof(FloatMenuMap.DoWindowContents));
        var others = LateChecks.Others(m);
        if (others.Count > 0)
        {
            Aside = true; AsideWhy = "patched by " + string.Join(", ", others);
            Log.Message("[BigMapPathing] Right-click menu refresh limit stands aside: the menu's drawing is " + AsideWhy);
            return;
        }
        Aside = false; AsideWhy = "";
        h.Patch(m, transpiler: new HarmonyMethod(typeof(FloatMenuLimit), nameof(Transpiler)));
    }

    // `Time.frameCount % 4` → Remainder(this); the refresh's FloatMenuMakerMap.GetOptions → our timed call of it
    public static System.Collections.Generic.IEnumerable<CodeInstruction> Transpiler(System.Collections.Generic.IEnumerable<CodeInstruction> instructions)
    {
        var list = System.Linq.Enumerable.ToList(instructions);
        var frame = AccessTools.PropertyGetter(typeof(Time), nameof(Time.frameCount));
        var get = AccessTools.Method(typeof(FloatMenuMakerMap), nameof(FloatMenuMakerMap.GetOptions));
        int k = list.FindIndex(c => c.Calls(frame));
        if (k < 0 || k + 2 >= list.Count || list[k + 1].opcode != System.Reflection.Emit.OpCodes.Ldc_I4_4 || list[k + 2].opcode != System.Reflection.Emit.OpCodes.Rem
            || list.FindIndex(k + 1, c => c.Calls(frame)) >= 0)
            throw new System.Exception("the right-click menu's refresh check looks different");
        int g = list.FindIndex(k, c => c.Calls(get));
        if (g < 0) throw new System.Exception("the right-click menu's refresh looks different");
        list[k].opcode = System.Reflection.Emit.OpCodes.Ldarg_0; list[k].operand = null; // labels stay on this instruction
        list[k + 1].opcode = System.Reflection.Emit.OpCodes.Call; list[k + 1].operand = AccessTools.Method(typeof(FloatMenuLimit), nameof(Remainder));
        list[k + 2].opcode = System.Reflection.Emit.OpCodes.Nop; list[k + 2].operand = null;
        list[g].operand = AccessTools.Method(typeof(FloatMenuLimit), nameof(GetOptions));
        return list;
    }

    /// <summary>0 when the menu should rebuild now (vanilla: frameCount % 4).</summary>
    public static int Remainder(FloatMenuMap menu)
    {
        int ms = Ms;
        if (ms <= 0 || menu == null) return Time.frameCount % 4;
        float now = Time.realtimeSinceStartup;
        var box = last.GetValue(menu, _ => new System.Runtime.CompilerServices.StrongBox<float>(-1f));
        if (box.Value < 0f || now < box.Value || now - box.Value >= ms / 1000f) { box.Value = now; return 0; } // bugcheck: ok R2 real-time seconds
        return 1;
    }

    public static System.Collections.Generic.List<FloatMenuOption> GetOptions(System.Collections.Generic.List<Pawn> selectedPawns, Vector3 clickPos, out FloatMenuContext context)
    {
        long t = System.Diagnostics.Stopwatch.GetTimestamp();
        try { return FloatMenuMakerMap.GetOptions(selectedPawns, clickPos, out context); }
        finally { Rebuilds++; RebuildTicks += System.Diagnostics.Stopwatch.GetTimestamp() - t; }
    }

    public static string Status() => Aside ? "stands aside: " + AsideWhy
        : $"{Rebuilds:N0} menu rebuilds while open, {(Rebuilds == 0 ? 0 : RebuildTicks * 1000.0 / System.Diagnostics.Stopwatch.Frequency / Rebuilds):0.00} ms each";
}
