using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;

namespace BigMapPathing;

/// <summary>
/// v0.95 automated tests (Tools tab, player's request 2026-12-09). The ready-made test buttons choose the profilers
/// (they are installed at launch, so that step still needs a restart). After loading a save, one "Run" button plays
/// the whole test from a script on real time: the game speed, the arrivals or the battle, the autosave, the end. Every
/// step is written with its time to tests.csv, so each stutter in the profiler files can be matched to its cause. At
/// the end the game pauses, the self-check list, the stand-aside lists and the active mod list go to a summary file,
/// and the game log so far is copied next to Player.log.
///
/// The battle: a fixed number of armed colonists (drafted, around a colonist of the map) against a raid of fixed points
/// from a hostile faction, spawned a short walk away. All of it is drawn from a fixed random seed, so a second run from
/// the same save (another mod list, e.g. without a performance mod) fights the same pawns in the same places.
///
/// Nothing is hooked until a test starts (ADR-0005/0011). The tests change the running game (arrivals, a raid, extra
/// colonists): run them on a save you don't mind, and don't save afterwards. The battle's first run saves the game
/// first as "BMP-battle" (an ordinary save) so the repeat can load it; autosaves are held during a battle.
/// </summary>
public static class TestRunner
{
    public enum Kind { None, Arrivals, BattleFirst, BattleRepeat, Freezes, Lab, XRay }
    private sealed class Step { public float at; public string name = ""; public Action act = null!; public bool done; }

    private static Kind running = Kind.None;
    private static float startReal, endAfter;
    private static readonly List<Step> steps = new();
    private static TimeSpeed speed = TimeSpeed.Superfast;
    private static string stepNow = "", lastResult = "";
    private static float nextSpeedCheck, notBefore;
    private static bool hooked, holdAutosave, waitingForSave, holdPaused;
    private static Map? map;
    private static Game? game;
    private const int Seed = 20261209;
    private static readonly StringBuilder notes = new();

    private static BigMapPathingSettings S => BigMapPathingMod.Settings;
    public static bool Running => running != Kind.None;
    public static string Status => Running ? $"running: {Title(running)}, {stepNow}, {Mathf.Max(0f, endAfter - Elapsed):F0} s left" : lastResult.Length > 0 ? lastResult : "no test run yet this session";
    private static float Elapsed => Time.realtimeSinceStartup - startReal;
    private static string Dir => Path.GetDirectoryName(Stats.FilePath)!;

    public static string Title(Kind k) => k switch
    {
        Kind.Arrivals => "Arrivals test",
        Kind.BattleFirst => "Battle test (first run)",
        Kind.BattleRepeat => "Battle test (repeat)",
        Kind.Freezes => "Freezes test",
        Kind.Lab => "Engine settings test",
        Kind.XRay => "X-ray",
        _ => "",
    };

    /// <summary>The ready-made profiler preset each test expects (index in ProfilerPresets.Names).</summary>
    public static string PresetFor(Kind k) => k switch
    {
        Kind.Arrivals => "Stutter test",
        Kind.BattleFirst or Kind.BattleRepeat => "CE battle test",
        Kind.Freezes => "Freezes test",
        Kind.Lab => "Off",
        _ => "",
    };

    // ---------------- start / stop ----------------
    public static void Start(Kind k)
    {
        if (Running) return;
        map = Find.CurrentMap;
        game = Current.Game;
        if (map == null || game == null) { Messages.Message("Big Map Pathing: load a save first, then start the test.", MessageTypeDefOf.RejectInput, false); return; }
        Hook();
        // close the settings windows the button was pressed in (they pause the game), so the clock and the game run together
        foreach (var w in Find.WindowStack.Windows.ToList())
            if (w.forcePause) Find.WindowStack.TryRemove(w, false);
        steps.Clear(); notes.Clear();
        running = k;
        startReal = Time.realtimeSinceStartup;
        holdAutosave = false;
        waitingForSave = false;
        nextSpeedCheck = notBefore = 0f; stepNow = ""; // v1.0.30 (audit G5): the previous test's values kept speed enforcement off
        try { StartSteps(k); }
        catch (Exception e)
        {
            // v1.0.30 (audit G15): a failed setup left the test "running" with half its steps
            Log.Error("[BigMapPathing] Test start failed: " + e);
            Stop("could not start: " + e.Message);
        }
    }

    private static void StartSteps(Kind k)
    {
        string preset = ProfilerPresets.Current(S);
        Mark("start", $"preset now: {preset} (expected: {PresetFor(k)}); map {map.Size.x}x{map.Size.z}; tick {Find.TickManager.TicksGame}");
        MemoryWatch.TestStarted();
        notes.AppendLine("Memory at the start: " + MemoryWatch.Line()); // v0.99.10
        tick0 = Find.TickManager.TicksGame; cleanups0 = GC.CollectionCount(0); stopped0 = GC.GetTotalPauseDuration().TotalMilliseconds;
        if (preset != PresetFor(k) && k != Kind.XRay) notes.AppendLine($"Note: the profiler preset was \"{preset}\", not \"{PresetFor(k)}\" (press that ready-made test and restart for the full data).");
        switch (k)
        {
            case Kind.Arrivals:
                speed = TimeSpeed.Superfast;
                endAfter = 600f;
                Add(120f, "traveler group", () => Incident("TravelerGroup", 1));
                Add(210f, "trader caravan", () => Incident("TraderCaravanArrival", 2));
                Add(300f, "raid (default points)", () => Incident(IncidentDefOf.RaidEnemy.defName, 3));
                Add(390f, "trade request quest", () => Quest("TradeRequest", 4));
                break;
            case Kind.Freezes:
                speed = TimeSpeed.Superfast;
                endAfter = 600f;
                {
                    // v1.0.4 (ADR-0052): no autosave may overwrite the player's Autosave-N files, so the save timing comes
                    // from one ordinary save under a test name instead. v1.0.30 (audit G14): for the test base too (its
                    // autosave went into the player's own rotation; autosave files are shared by all colonies)
                    holdAutosave = true;
                    string name = TestDay.Endgame ? TestDay.EndgameSaveTest : "BMP-savetest";
                    Add(300f, "save as " + name, () => LongEventHandler.QueueLongEvent(() => { GameDataSaveLoader.SaveGame(name); Mark("saved", name); }, "Saving", false, null));
                }
                break;
            case Kind.Lab:
                speed = TimeSpeed.Superfast;
                holdAutosave = true;
                endAfter = 900f; // it ends by ticks (EngineLab.Done); this is for a session that can't get there
                EngineLab.Begin(TestDay.LabPass);
                break;
            case Kind.XRay:
                // v1.0.60 (ADR-0095): no profilers, so speed.csv shows the plain speed too. A recording holds the next step back until it is written.
                speed = TimeSpeed.Superfast;
                holdAutosave = true;
                endAfter = 900f; // it ends with its last step
                var cam = Find.CameraDriver;
                Vector3 at = cam.MapPosition.ToVector3Shifted();
                float size = cam.RootSize;
                void Look(Vector3 where, float zoom) { cam.PanToMapLocAndSize(where, zoom); notBefore = Elapsed + 8f; } // the map around the new view is built first
                Add(60f, "recording the view as saved", () => XRay.Arm("as saved", 60));
                Add(61f, "zoomed all the way out", () => Look(map!.Center.ToVector3Shifted(), cam.config.sizeRange.max));
                Add(62f, "recording zoomed out", () => XRay.Arm("zoomed out", 40));
                Add(63f, "a fight", () => { Battle(); Look((FightAt.IsValid ? FightAt : map!.Center).ToVector3Shifted(), Mathf.Min(35f, cam.config.sizeRange.max)); });
                Add(64f, "recording the fight", () => XRay.Arm("fight", 60));
                Add(65f, "back to the view as saved", () => { Look(at, size); });
                Add(66f, "done", () => Stop("done"));
                break;
            case Kind.BattleFirst:
            case Kind.BattleRepeat:
                speed = TimeSpeed.Normal;
                holdAutosave = true;
                holdPaused = true; // v0.96.1: no tick passes between the save/load and the battle, so the repeat starts from the same tick
                endAfter = 15f + Mathf.Max(30, S.testBattleSeconds);
                if (k == Kind.BattleFirst)
                {
                    waitingForSave = true;
                    Add(0f, "save as BMP-battle", () => LongEventHandler.QueueLongEvent(() => { try { GameDataSaveLoader.SaveGame("BMP-battle"); Mark("saved", "BMP-battle"); } finally { waitingForSave = false; } }, "Saving", false, null));
                }
                Add(5f, "battle spawned", Battle);
                break;
        }
        Find.TickManager.CurTimeSpeed = holdPaused ? TimeSpeed.Paused : speed;
        Messages.Message($"Big Map Pathing: {Title(k)} started ({endAfter / 60f:F0} min). Leave the game running; it pauses itself at the end.", MessageTypeDefOf.NeutralEvent, false);
    }

    public static void Stop(string why)
    {
        if (!Running) return;
        var k = running;
        Mark("end", why);
        running = Kind.None;
        holdAutosave = false;
        holdPaused = false;
        try { if (Find.TickManager != null) Find.TickManager.CurTimeSpeed = TimeSpeed.Paused; } catch { }
        string summary = WriteSummary(k, why);
        string log = CopyLog(k);
        lastResult = $"{Title(k)} finished at {DateTime.Now:HH:mm} ({why}). Summary: {summary}; log copy: {log}";
        Log.Message("[BigMapPathing] " + lastResult);
        if (TestDay.Active) { TestDay.TestFinished(k, why, summary); return; } // v0.96: the test day goes on by itself
        try
        {
            Find.WindowStack.Add(new Dialog_MessageBox($"{Title(k)} is done ({why}).\n\nThe game is paused. Quit to the main menu without saving, close the game, and tell Claude \"data ready\".\n\nWritten:\n{summary}\n{log}"));
        }
        catch { }
    }

    private static void Add(float at, string name, Action act) => steps.Add(new Step { at = at, name = name, act = act });

    // ---------------- the per-frame driver (UIRoot_Play.UIRootOnGUI postfix, installed when a test starts) ----------------
    private static void Hook()
    {
        if (hooked) return;
        hooked = true;
        var h = new Harmony("gabri.bigmappathing.tests");
        h.Patch(AccessTools.Method(typeof(UIRoot_Play), nameof(UIRoot_Play.UIRootOnGUI)), postfix: new HarmonyMethod(typeof(TestRunner), nameof(OnGUI_Postfix)));
        h.Patch(AccessTools.Method(typeof(Autosaver), nameof(Autosaver.AutosaverTick)), prefix: new HarmonyMethod(typeof(TestRunner), nameof(Autosave_Prefix)) { priority = Priority.First });
    }

    public static bool Autosave_Prefix(bool __runOriginal) => __runOriginal && !(Running && holdAutosave);

    public static void OnGUI_Postfix()
    {
        if (!Running) return;
        try
        {
            if (Current.Game == null || !ReferenceEquals(Current.Game, game) || map == null || map.Disposed) { Stop("the game or map was left"); return; }
            if (Event.current.type == EventType.Repaint)
            {
                float t = Elapsed;
                foreach (var st in steps)
                {
                    if (st.done || t < st.at) continue;
                    if (t < notBefore || (running == Kind.XRay && XRay.Busy)) break; // v1.0.60
                    if (waitingForSave && st.name != "save as BMP-battle") break; // nothing before the save is written
                    st.done = true;
                    stepNow = st.name;
                    try { st.act(); }
                    catch (Exception e) { Mark("step failed", $"{st.name}: {e.GetType().Name}: {e.Message}"); notes.AppendLine($"Step \"{st.name}\" failed: {e.Message}"); }
                    break; // one step per frame
                }
                MemoryWatch.TestFrame(t, Title(running)); // v0.99.10
                if (running == Kind.Lab && EngineLab.Done(TestDay.LabRun, TestDay.LabPass, out string measured)) { notes.AppendLine(measured); Stop(measured); return; }
                if (t >= endAfter) { Stop("time is up"); return; }
                if (t >= nextSpeedCheck && !LongEventHandler.AnyEventNowOrWaiting)
                {
                    nextSpeedCheck = t + 1f;
                    // letters and the game's own pauses stop the clock; the test keeps its speed (the game still
                    // slows to normal by itself while enemies are in view)
                    var want = holdPaused ? TimeSpeed.Paused : speed;
                    if (Find.TickManager.CurTimeSpeed != want && !Find.WindowStack.WindowsForcePause) Find.TickManager.CurTimeSpeed = want;
                }
            }
            DrawBanner();
        }
        catch (Exception e) { Stop("error: " + e.Message); }
    }

    private static void DrawBanner()
    {
        var r = new Rect(UI.screenWidth / 2f - 260f, 4f, 520f, 26f);
        Widgets.DrawBoxSolid(r, new Color(0f, 0f, 0f, 0.6f));
        var old = Text.Anchor; Text.Anchor = TextAnchor.MiddleCenter; Text.Font = GameFont.Small;
        Widgets.Label(r, $"Big Map Pathing test: {Title(running)} | {(stepNow.Length > 0 ? stepNow : "running")} | {Mathf.Max(0f, endAfter - Elapsed):F0} s left");
        Text.Anchor = old;
    }

    // ---------------- arrivals ----------------
    private static void Incident(string defName, int salt)
    {
        var def = DefDatabase<IncidentDef>.GetNamedSilentFail(defName);
        if (def == null) { Mark("skipped", $"incident {defName} doesn't exist"); return; }
        var parms = StorytellerUtility.DefaultParmsNow(def.category, map!);
        parms.forced = true;
        bool ok;
        Rand.PushState(Seed + salt);
        try { ok = def.Worker.TryExecute(parms); }
        finally { Rand.PopState(); }
        Mark(def.defName, ok ? $"fired (points {parms.points:F0}, faction {parms.faction?.Name ?? "-"})" : "the game refused it (conditions not met)");
    }

    private static void Quest(string defName, int salt)
    {
        var def = DefDatabase<QuestScriptDef>.GetNamedSilentFail(defName);
        if (def == null) { Mark("skipped", $"quest {defName} doesn't exist"); return; }
        float points = StorytellerUtility.DefaultThreatPointsNow(map!);
        Quest? q;
        Rand.PushState(Seed + salt);
        try { q = QuestUtility.GenerateQuestAndMakeAvailable(def, points); }
        finally { Rand.PopState(); }
        if (q != null) QuestUtility.SendLetterQuestAvailable(q);
        Mark(def.defName, q != null ? $"generated (points {points:F0}): {q.name}" : "the game made no quest");
    }

    // ---------------- the battle ----------------
    private static IntVec3 FightAt = IntVec3.Invalid;

    private static void Battle()
    {
        var m = map!;
        FightAt = IntVec3.Invalid;
        Rand.PushState(Seed);
        try
        {
            // where: around the colonist with the lowest id (same save -> same place)
            var anchorPawn = m.mapPawns.FreeColonistsSpawned.OrderBy(p => p.thingIDNumber).FirstOrDefault();
            IntVec3 anchor = anchorPawn?.Position ?? m.Center;
            // v0.96.1: the repeat uses the first run's spots (written next to the other test files)
            IntVec3 savedCenter = IntVec3.Invalid;
            if (running == Kind.BattleRepeat && TryReadSetup(out var a0, out var c0) && a0.InBounds(m)) { anchor = a0; savedCenter = c0; } // v1.0.30 (audit G15): bounds
            FightAt = anchor;
            var tp = TraverseParms.For(TraverseMode.PassDoors);

            // defenders: an armed pawn kind (the game's mercenary gunner, or any humanlike kind that carries guns)
            var kind = DefDatabase<PawnKindDef>.GetNamedSilentFail("Mercenary_Gunner")
                       ?? DefDatabase<PawnKindDef>.AllDefsListForReading.Where(d => d.RaceProps?.Humanlike == true && d.weaponTags != null && d.weaponTags.Count > 0 && d.weaponMoney.max > 0).OrderBy(d => d.defName).FirstOrDefault();
            int made = 0;
            if (kind != null)
            {
                for (int i = 0; i < S.testDefenders; i++)
                {
                    var req = new PawnGenerationRequest(kind, Faction.OfPlayer, PawnGenerationContext.NonPlayer, forceGenerateNewPawn: true, mustBeCapableOfViolence: true, canGeneratePawnRelations: false, allowFood: false, allowAddictions: false);
                    Pawn p = PawnGenerator.GeneratePawn(req);
                    IntVec3 c = CellFinder.RandomClosewalkCellNear(anchor, m, 8);
                    GenSpawn.Spawn(p, c, m);
                    if (p.drafter != null) p.drafter.Drafted = true;
                    made++;
                }
            }
            Mark("defenders", $"{made} x {kind?.defName ?? "none found"} (armed, drafted) near {anchor}");

            // raiders: a hostile humanlike faction with guns (the game's pirates if there are any)
            var fac = Find.FactionManager.AllFactionsListForReading
                .Where(f => !f.IsPlayer && !f.defeated && !f.Hidden && f.HostileTo(Faction.OfPlayer) && f.def.humanlikeFaction && f.def.techLevel >= TechLevel.Industrial && f.def.pawnGroupMakers != null && f.def.pawnGroupMakers.Count > 0)
                .OrderBy(f => f.def == FactionDefOf.Pirate ? 0 : 1).ThenBy(f => f.loadID).FirstOrDefault();
            if (fac == null) { Mark("raid", "no hostile humanlike faction with guns on this world"); return; }
            IntVec3 center = savedCenter.IsValid && savedCenter.InBounds(m) ? savedCenter : IntVec3.Invalid;
            for (int i = 0; i < 300 && !center.IsValid; i++)
            {
                float ang = Rand.Range(0f, 360f), dist = Rand.Range(35f, 50f);
                var c = anchor + new Vector3(Mathf.Cos(ang * Mathf.Deg2Rad) * dist, 0f, Mathf.Sin(ang * Mathf.Deg2Rad) * dist).ToIntVec3();
                if (c.InBounds(m) && c.Standable(m) && !c.Fogged(m) && m.reachability.CanReach(anchor, c, PathEndMode.OnCell, tp)) center = c;
            }
            int before = m.mapPawns.SpawnedPawnsInFaction(fac).Count;
            var parms = StorytellerUtility.DefaultParmsNow(IncidentCategoryDefOf.ThreatBig, m);
            parms.forced = true;
            parms.points = S.testRaidPoints;
            parms.faction = fac;
            parms.raidStrategy = RaidStrategyDefOf.ImmediateAttack;
            parms.raidArrivalMode = PawnsArrivalModeDefOf.EdgeWalkIn;
            if (center.IsValid) parms.spawnCenter = center; // walk-in arrives at this cell instead of the map edge
            if (running == Kind.BattleFirst) WriteSetup(anchor, center);
            bool ok = IncidentDefOf.RaidEnemy.Worker.TryExecute(parms);
            int raiders = m.mapPawns.SpawnedPawnsInFaction(fac).Count - before;
            Mark("raid", ok ? $"{raiders} raiders of {fac.Name} ({fac.def.defName}), {parms.points:F0} points, at {parms.spawnCenter} ({(center.IsValid ? "near the defenders" : "map edge: no open cell nearby")})" : "the game refused the raid");
        }
        finally
        {
            Rand.PopState();
            holdPaused = false; // also when the battle couldn't be set up: the test then just runs on
            Find.TickManager.CurTimeSpeed = speed;
        }
        stepNow = "fighting";
    }

    private static string SetupPath => Path.Combine(Dir, "battle_setup.txt");

    private static void WriteSetup(IntVec3 anchor, IntVec3 center)
    {
        try { File.WriteAllText(SetupPath, $"anchor={anchor.x},{anchor.z}\ncenter={center.x},{center.z}\n"); }
        catch (Exception e) { Mark("note", "battle spots not written: " + e.Message); }
    }

    private static bool TryReadSetup(out IntVec3 anchor, out IntVec3 center)
    {
        anchor = center = IntVec3.Invalid;
        try
        {
            if (!File.Exists(SetupPath)) return false;
            foreach (var line in File.ReadAllLines(SetupPath))
            {
                var kv = line.Split('=');
                if (kv.Length != 2) continue;
                var xz = kv[1].Split(',');
                var c = new IntVec3(int.Parse(xz[0]), 0, int.Parse(xz[1]));
                if (kv[0] == "anchor") anchor = c; else if (kv[0] == "center") center = c;
            }
            return anchor.IsValid;
        }
        catch { return false; }
    }

    // ---------------- records ----------------
    private static void Mark(string what, string detail)
    {
        try
        {
            string path = Path.Combine(Dir, "tests.csv");
            Directory.CreateDirectory(Dir);
            bool header = !File.Exists(path);
            using var w = new StreamWriter(path, true);
            if (header) w.WriteLine("realTime,test,second,gameTick,event,detail");
            int tick = Find.TickManager?.TicksGame ?? -1;
            w.WriteLine(FormattableString.Invariant($"{DateTime.Now:yyyy-MM-dd HH:mm:ss},{Title(running)},{(Running ? Elapsed : 0f):F1},{tick},\"{what}\",\"{detail.Replace("\"", "'")}\"")); // v1.0.30 (audit G22)
        }
        catch (Exception e) { Log.Warning($"[BigMapPathing] Test record failed: {e.Message}"); }
        Log.Message($"[BigMapPathing] Test: {what}: {detail}");
    }

    private static int cleanups0, tick0; private static double stopped0;

    /// <summary>v1.0.61: more and more bodies are drawn in ~24 pieces instead of one small picture when zoomed far out (findings.md, 22 Dec). This names
    /// the part of the game's own condition for that picture (PawnRenderer.GetPreRenderResults) that says no.</summary>
    private static string Bodies()
    {
        static string Why(Pawn p)
        {
            var r = p.Drawer.renderer;
            return !p.RaceProps.Humanlike ? "no person" : r.CurRotDrawMode == RotDrawMode.Dessicated ? "dried out" : r.CurAnimation is { } a ? "animation " + a.defName : p.Crawling ? "crawling" : p.Swimming ? "swimming"
                : p.carryTracker?.CarriedThing != null ? "carries something" : p.CarriedBy != null ? "is carried" : p.IsPsychologicallyInvisible() ? "invisible" : "nothing";
        }
        var bodies = map!.listerThings.ThingsInGroup(ThingRequestGroup.Corpse).OfType<Corpse>().Where(c => c.InnerPawn != null).ToList();
        return $"Bodies on the map: {bodies.Count}. What keeps them from the game's one small picture when zoomed far out: " + string.Join(", ", bodies.GroupBy(c => Why(c.InnerPawn)).OrderByDescending(g => g.Count()).Select(g => $"{g.Key} ({g.Count()})"));
    }

    private static string WriteSummary(Kind k, string why)
    {
        try
        {
            string path = Path.Combine(Dir, $"test_{k}_{DateTime.Now:yyyyMMdd-HHmmss}.txt");
            var sb = new StringBuilder();
            sb.AppendLine($"Big Map Pathing v{BigMapPathingMod.ModVersion}: {Title(k)}, ended {DateTime.Now:yyyy-MM-dd HH:mm:ss} ({why})");
            sb.AppendLine($"Profiler preset: {ProfilerPresets.Current(S)}");
            if (notes.Length > 0) sb.AppendLine().Append(notes);
            sb.AppendLine($"Wildlife LOD: {(S.wildlifeLod ? $"on (every {S.lodInterval} ticks)" : "off")}; herd simulation: {(S.herdLod ? "on" : "off")}; small path buffers: {PathBuffers.Status}; faster map labels: {OverlayFast.Status}"); // v0.99.12/13
            sb.AppendLine("Memory at the end: " + MemoryWatch.Line() + $"; out-of-memory errors recorded this session: {MemoryWatch.Recorded} (oom.txt)"); // v0.99.10
            // v1.0.61: to compare one start setting of the memory cleaner with another (ADR-0087)
            int cleanups = GC.CollectionCount(0) - cleanups0;
            double stopped = GC.GetTotalPauseDuration().TotalMilliseconds - stopped0;
            sb.AppendLine($"Memory cleanups during the test: {cleanups}, which stopped the game for {stopped:N0} ms together, {stopped / Math.Max(1, cleanups):F0} ms each; {GcTuner.Running}");
            if (map != null && !map.Disposed)
            {
                sb.AppendLine();
                sb.AppendLine($"Map {map.Size.x}x{map.Size.z}; pawns spawned {map.mapPawns.AllPawnsSpawnedCount}; colonists {map.mapPawns.FreeColonistsSpawnedCount}; hostiles {map.mapPawns.AllPawnsSpawned.Count(p => p.HostileTo(Faction.OfPlayer) && !p.Dead && !p.Downed)}");
                try { sb.AppendLine(Bodies()); } catch (Exception e) { sb.AppendLine("Bodies: " + e.Message); }
            }
            sb.AppendLine().AppendLine("Self-checks:");
            foreach (var g in Guard.All)
            {
                string st;
                try { st = g.StatusText?.Invoke() ?? (g.Active ? $"on, {g.Checks} checks" : "turned itself off: " + g.Tripped); } catch { st = "?"; }
                sb.AppendLine($"  {g.Name}: {st}");
            }
            sb.AppendLine("  Error guard: " + ErrorGuards.Status);
            sb.AppendLine("  Mod update watch: " + ModPins.Status);
            // v1.0.62: a memory that something wipes all the time is worth nothing, and only these numbers show it
            // v1.0.63: these numbers are never set back. With the ticks they were counted in they can be read as a rate
            int tick = Find.TickManager?.TicksGame ?? 0;
            sb.AppendLine().AppendLine($"What the speed-ups did since the game program was started (this colony loaded {tick - BigMapPathingMod.LoadedAt:N0} ticks ago, this test began {tick - tick0:N0} ticks ago):");
            try { foreach (string line in BigMapPathingMod.StatusLines()) sb.AppendLine("  " + line); } catch (Exception e) { sb.AppendLine("  " + e); }
            sb.AppendLine().AppendLine("Standing aside for other mods:");
            sb.AppendLine("  Rewrites: " + Rewrites.Status);
            sb.AppendLine("  Reservation checks: " + (ReservationIndex.AsideFor.Length > 0 ? ReservationIndex.AsideFor : "none"));
            sb.AppendLine("  Compatibility tab: " + CompatAuto.Summary());
            sb.AppendLine("  Dark Ages rocks: " + DaRocks.Status); // v0.99.5
            sb.AppendLine().AppendLine("Active mods (load order):");
            foreach (var mod in ModsConfig.ActiveModsInLoadOrder) sb.AppendLine($"  {mod.PackageIdPlayerFacing} | {mod.Name}");
            File.WriteAllText(path, sb.ToString());
            return path;
        }
        catch (Exception e) { return "summary failed: " + e.Message; }
    }

    private static string CopyLog(Kind k)
    {
        try
        {
            string src = Application.consoleLogPath;
            if (string.IsNullOrEmpty(src) || !File.Exists(src)) return "no game log found";
            string dest = Path.Combine(Path.GetDirectoryName(src)!, $"Player-{k}-{DateTime.Now:yyyyMMdd-HHmmss}.log");
            using (var i = new FileStream(src, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            using (var o = new FileStream(dest, FileMode.Create, FileAccess.Write))
                i.CopyTo(o);
            return dest;
        }
        catch (Exception e) { return "log copy failed: " + e.Message; }
    }
}
