using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using HarmonyLib;
using RimWorld;
using RimWorld.Planet;
using UnityEngine;
using Verse;

namespace BigMapPathing;

/// <summary>
/// v0.96.0 "test day" (player's request 2026-12-09: "build test scenarios on your own and just make me click one or two
/// buttons"; ADR-0031). One main-menu entry runs the whole experiment unattended, restarting the game between
/// sessions because the profilers are installed at launch:
///   0 build: a fixed test colony (fixed world seed, the first flat temperate-forest tile with no river, road, coast
///     or tile features, 1000×1000, Crashlanded + 12 colonists + food), saved as "BMP-test-base" (v0.98: with a small working base, TestBase);
///   1 Freezes test, 2 Arrivals test, 3 Battle test (first run, saves "BMP-battle"), each from BMP-test-base;
///   4 Battle test (repeat) from BMP-battle with the CE Performance Patch switched off for that one session;
///   5 done: the settings file and ModsConfig.xml are put back from the copies taken at the start.
/// A small state file (BigMapPathing/testday.txt) says which step is next; every launch shows a 10 s countdown with a
/// Cancel button first. A step that fails twice is skipped. Nothing is hooked unless the state file exists, except the
/// main-menu entry (a prefix on the menu's option list, main menu only).
/// </summary>
public static class TestDay
{
    public const string ColonySave = "BMP-test-base", BattleSave = "BMP-battle", CeppId = "wowgag.ceperformancepatch";
    // v1.0.4 (ADR-0052): "where the time goes" on a frozen copy of the player's own colony; the original is never touched
    public const string EndgameSave = "BMP-endgame", EndgameSaveTest = "BMP-endgame-savetest";
    private const string WorldSeed = "bmp-test-day";
    private const int ColonySeed = 20261210, ExtraColonists = 12, Meals = 150;
    // v0.96.4: the memory restart option is gone, and with it the second Freezes session that compared it (v0.96.3)
    private const int Build = 0, Freezes = 1, Arrivals = 2, BattleFirst = 3, BattleRepeat = 4, Done = 5, Steps = 5;
    private static readonly string[] StepNames = { "build the test colony", "Freezes test", "Arrivals test", "Battle test (first run)", "Battle test (repeat, without the CE Performance Patch: Big Map Pathing's own CE speed-ups instead)", "done" };
    private static readonly int[] StepPreset = { 4, 8, 10, 9, 9 }; // ProfilerPresets.Names: New maps, Freezes test, Stutter test, CE battle test x2
    private static string StepName(int i) =>
        lab && i == Freezes ? EngineLab.Title(LabPass)
        : round && i == Freezes ? (roundPass == 0 ? $"round, session 1: where the time goes + drawing (Wildlife LOD {(lodFirst ? "on" : "off")})" : $"round, session 2: the same with Wildlife LOD {(lodFirst ? "off" : "on")}")
        : round && i == BattleFirst ? "round, session 3: CE battle"
        : endgame && i == Freezes ? (roundPass == 0 ? "your colony, session 1: where the time goes (Low TPS profilers)" : roundPass == 1 ? "your colony, session 2: colonist tick parts, drawing and interface" : "your colony: X-ray as saved, zoomed out and in a staged fight")
        : tpsOnly && i == Freezes ? "where the time goes (10 min at Superfast, Low TPS profilers)" : StepNames[i];
    private const float CountdownSeconds = 10f, StartDelaySeconds = 8f;

    private static int step = -1, attempt;
    private static bool buildOnly; // v0.99.2: "rebuild the test base" only
    private static bool tpsOnly; // v0.97.2: "where the time goes": one 10-min session with the Low TPS profilers
    private static bool endgame; // v1.0.4: that session from the player's colony copy (EndgameSave), autosaves held
    public static bool Endgame => Active && endgame;
    private static bool ceOnly; // v0.97.0: "CE battle tests only" (player: save testing time)
    // v0.99.12 "next round" (player 2026-12-10: drawing, world pawns, wildlife, CE battles): where the time goes with the
    // frame and interface profilers too, the same with Wildlife LOD on, then one CE battle
    private static bool round;
    private static int roundPass;
    // v1.0.56 (ADR-0090): the engine settings test: one session of the colony copy per setup, twice (EngineLab)
    private static bool lab;
    public static int LabPass { get; private set; }
    public static string LabRun { get; private set; } = "";
    private static string labFailed = ""; // setups the game didn't start or finish with, "|" between them
    private static bool ceppOff, done, actedThisLaunch, buildDone, testStarted, restartPending;
    private static float firstMenuFrame = -1f, readyAt = -1f, nextWindowSweep;
    private static string lastNote = "";

    private static string Dir => Path.GetDirectoryName(Stats.FilePath)!;
    private static string StatePath => Path.Combine(Dir, "testday.txt");
    private static string ResultsPath => Path.Combine(Dir, "testday_results.txt");
    private static string SettingsBackup => Path.Combine(Dir, "testday-settings-backup.xml");
    private static string ModsBackup => Path.Combine(Dir, "testday-modsconfig-backup.xml");
    public static bool Active => step >= 0;
    private static BigMapPathingSettings S => BigMapPathingMod.Settings;

    // ---------------- install ----------------
    public static void Install(Harmony h)
    {
        try
        {
            h.Patch(AccessTools.Method(typeof(OptionListingUtility), nameof(OptionListingUtility.DrawOptionListing)), prefix: new HarmonyMethod(typeof(TestDay), nameof(Menu_Prefix)));
            if (!ReadState()) return;
            h.Patch(AccessTools.Method(typeof(UIRoot_Entry), nameof(UIRoot_Entry.UIRootOnGUI)), postfix: new HarmonyMethod(typeof(TestDay), nameof(EntryOnGUI_Postfix)));
            h.Patch(AccessTools.Method(typeof(UIRoot_Play), nameof(UIRoot_Play.UIRootOnGUI)), postfix: new HarmonyMethod(typeof(TestDay), nameof(PlayOnGUI_Postfix)));
            // v1.0.7: pause the moment a loaded game is ready, before the first frame: in the 2026-12-15 colony runs the
            // game ran 0-15 ticks before the first-frame pause, so two sessions from the same save diverged
            h.Patch(AccessTools.Method(typeof(Game), nameof(Game.FinalizeInit)), postfix: new HarmonyMethod(typeof(TestDay), nameof(FinalizeInit_Postfix)));
            Log.Message($"[BigMapPathing] Test day: next step {step + 1} of {Steps} ({StepName(Math.Min(step, Done))}), try {attempt + 1}.");
        }
        catch (Exception e) { Log.Warning($"[BigMapPathing] Test day: {e.Message}"); }
    }

    // ---------------- the main-menu entry ----------------
    public static void Menu_Prefix(List<ListableOption> optList)
    {
        try
        {
            if (Current.ProgramState != ProgramState.Entry || Active || optList == null) return;
            if (!Prefs.DevMode) return; // v1.0.0: the test menu is a developer tool (player's choice, ADR-0045)
            string newColony = "NewColony".Translate();
            int i = optList.FindIndex(o => o.label == newColony);
            if (i < 0 || optList.Any(o => o.label.StartsWith("Big Map Pathing:"))) return;
            // v0.98.1: one entry that opens a small menu (player: with three entries the main menu ran off the screen)
            optList.Insert(i + 1, new ListableOption("Big Map Pathing: tests", ShowTests));
        }
        catch { } // bugcheck: ok R3 a menu entry must never break the main menu
    }

    private static void ShowTests()
    {
        Find.WindowStack.Add(new FloatMenu(new List<FloatMenuOption>
        {
            new FloatMenuOption("Next round: drawing, world pawns, wildlife, CE battle (three sessions, ~40 min)", ConfirmRound),
            new FloatMenuOption("Where the time goes (one 10-minute session, ~13-18 min)", ConfirmTps),
            new FloatMenuOption("Where the time goes on your own colony (copy \"" + EndgameSave + "\", three sessions, ~34 min)", ConfirmEndgame),
            new FloatMenuOption("X-ray of your own colony (copy \"" + EndgameSave + "\", one session, ~8 min)", ConfirmXRay),
            new FloatMenuOption($"Engine settings test on your own colony (copy \"{EndgameSave}\", {EngineLab.Sessions} short sessions, ~{EngineLab.Minutes} min)", ConfirmLab),
            new FloatMenuOption("Choose the colony to copy as \"" + EndgameSave + "\"", ChooseEndgameSave),
            new FloatMenuOption("CE battle tests only (two battles, ~15-20 min)", ConfirmCe),
            new FloatMenuOption("Run all tests (~55 min)", Confirm),
            new FloatMenuOption("Rebuild the test base only (~5 min; the next tests use the new base)", ConfirmBuild),
        }, "Big Map Pathing tests (unattended)"));
    }

    private static void Confirm()
    {
        Find.WindowStack.Add(Dialog_MessageBox.CreateConfirmation(
            "Big Map Pathing test day (about 50 minutes, unattended).\n\n" +
            "The game will restart itself between the steps:\n" +
            "1. build a fixed test colony (new world, 1000×1000 map, 15 colonists, a small base with work to do) and save it as \"BMP-test-base\";\n" +
            "2. Freezes test (10 min); 3. Arrivals test (10 min); 4. CE battle (5 min, saves \"BMP-battle\");\n" +
            "5. the same battle with the CE Performance Patch switched off and Big Map Pathing's own CE speed-ups on instead (it is switched back on at the end).\n\n" +
            "At the end your Big Map Pathing settings and your mod list are put back exactly as they are now.\n" +
            "Every start shows a 10 second countdown with a Cancel button.\n\nStart now?",
            () => Begin(false), destructive: false, title: "Run all tests"));
    }

    private static void ConfirmCe()
    {
        bool have = File.Exists(GenFilePaths.FilePathForSavedGame(ColonySave));
        Find.WindowStack.Add(Dialog_MessageBox.CreateConfirmation(
            "Big Map Pathing: CE battle tests only (" + (have ? "about 15" : "about 20") + " minutes, unattended).\n\n" +
            "The game will restart itself between the steps:\n" +
            (have ? "" : "- build the fixed test colony first (there's no \"" + ColonySave + "\" save yet);\n") +
            "- CE battle from \"" + ColonySave + "\" with the CE Performance Patch (5 min, saves \"" + BattleSave + "\");\n" +
            "- the same battle with the CE Performance Patch switched off and Big Map Pathing's own CE speed-ups on instead (it is switched back on at the end).\n\n" +
            "At the end your Big Map Pathing settings and your mod list are put back exactly as they are now.\n" +
            "Every start shows a 10 second countdown with a Cancel button.\n\nStart now?",
            () => Begin(true), destructive: false, title: "CE battle tests"));
    }

    private static void ConfirmBuild()
    {
        Find.WindowStack.Add(Dialog_MessageBox.CreateConfirmation(
            "Big Map Pathing: rebuild the test base (about 5 minutes, unattended).\n\n" +
            "Builds the fixed test colony and its base again (with the latest base layout) and saves it as \"" + ColonySave + "\", replacing the old one. " +
            "Results of later tests won't be comparable with tests on the old base.\n\n" +
            "At the end your Big Map Pathing settings and your mod list are put back exactly as they are now.\n\nStart now?",
            () => Begin(false, false, true), destructive: false, title: "Rebuild the test base"));
    }

    private static void ConfirmRound()
    {
        bool have = File.Exists(GenFilePaths.FilePathForSavedGame(ColonySave));
        Find.WindowStack.Add(Dialog_MessageBox.CreateConfirmation(
            "Big Map Pathing: next round (" + (have ? "about 40" : "about 45") + " minutes, unattended).\n\n" +
            "The game will restart itself between the sessions:\n" +
            (have ? "" : "- build the fixed test colony first (there's no \"" + ColonySave + "\" save yet);\n") +
            "1. where the time goes, 10 min at Superfast from \"" + ColonySave + "\", with the drawing and interface profilers too (Wildlife LOD off);\n" +
            "2. the same 10 minutes with Wildlife LOD on (the only change);\n" +
            "3. one CE battle (5 min, saves \"" + BattleSave + "\").\n\n" +
            "At the end your Big Map Pathing settings and your mod list are put back exactly as they are now.\n" +
            "Every start shows a 10 second countdown with a Cancel button.\n\nStart now?",
            () => Begin(false, false, false, true), destructive: false, title: "Next round"));
    }

    /// <summary>v1.0.4: copies one of the player's saves to EndgameSave. The end-game tests always start from that copy, so
    /// before/after runs compare, and the player's own save and autosaves are never loaded into a test or written.</summary>
    private static void ChooseEndgameSave()
    {
        var opts = new List<FloatMenuOption>();
        try
        {
            foreach (var f in GenFilePaths.AllSavedGameFiles.Where(f => !Path.GetFileNameWithoutExtension(f.Name).StartsWith("BMP-")).OrderByDescending(f => f.LastWriteTime).Take(20))
            {
                var file = f;
                string name = Path.GetFileNameWithoutExtension(file.Name);
                opts.Add(new FloatMenuOption($"{name} ({file.LastWriteTime:yyyy-MM-dd HH:mm}, {file.Length / 1048576} MB)", () =>
                    Find.WindowStack.Add(Dialog_MessageBox.CreateConfirmation(
                        $"Copy \"{name}\" as \"{EndgameSave}\"?\n\nYour save is not changed. The end-game tests always load the copy, so results stay comparable while you keep playing. " +
                        "Choose again later to replace the copy with a newer state of your colony.",
                        () => CopyEndgame(file.FullName, name), destructive: false, title: "Test copy of your colony"))));
            }
        }
        catch (Exception e) { Log.Warning($"[BigMapPathing] Test copy: saves not listed ({e.Message})"); }
        if (opts.Count == 0) opts.Add(new FloatMenuOption("No saves found", null));
        Find.WindowStack.Add(new FloatMenu(opts, "Copy which colony as \"" + EndgameSave + "\"?"));
    }

    private static void CopyEndgame(string from, string name)
    {
        try
        {
            File.Copy(from, GenFilePaths.FilePathForSavedGame(EndgameSave), true);
            Directory.CreateDirectory(Dir);
            File.AppendAllText(ResultsPath, $"\n{DateTime.Now:yyyy-MM-dd HH:mm:ss} \"{name}\" copied as \"{EndgameSave}\"\n");
            Messages.Message($"Big Map Pathing: \"{name}\" copied as \"{EndgameSave}\".", MessageTypeDefOf.TaskCompletion, false);
        }
        catch (Exception e)
        {
            Log.Warning($"[BigMapPathing] Test copy failed: {e.Message}");
            Messages.Message("Big Map Pathing: the copy failed: " + e.Message, MessageTypeDefOf.RejectInput, false);
        }
    }

    private static void ConfirmEndgame()
    {
        if (!File.Exists(GenFilePaths.FilePathForSavedGame(EndgameSave))) { ChooseEndgameSave(); return; }
        Find.WindowStack.Add(Dialog_MessageBox.CreateConfirmation(
            "Big Map Pathing: where the time goes on your own colony (three sessions, about 34 minutes, unattended).\n\n" +
            "Loads \"" + EndgameSave + "\" (the copy, never your own save) three times. Twice it plays 10 minutes at Superfast: first with the profilers that break down each game tick, " +
            "then with timers inside the colonists' ticks and on drawing and the interface. The third time without any of them: it records X-rays of the view as saved, zoomed all the way out, and of a staged fight (nothing of it is saved). " +
            "Autosaves are held; the save timing is taken by saving once as \"" + EndgameSaveTest + "\".\n\n" +
            "At the end your Big Map Pathing settings and your mod list are put back exactly as they are now.\n" +
            "Every start shows a 10 second countdown with a Cancel button.\n\nStart now?",
            () => Begin(false, true, endgameRun: true), destructive: false, title: "Where the time goes: your colony"));
    }

    private static void ConfirmXRay()
    {
        if (!File.Exists(GenFilePaths.FilePathForSavedGame(EndgameSave))) { ChooseEndgameSave(); return; }
        Find.WindowStack.Add(Dialog_MessageBox.CreateConfirmation(
            "Big Map Pathing: X-ray of your own colony (one session, about 8 minutes, unattended).\n\n" +
            "Loads \"" + EndgameSave + "\" (the copy, never your own save) without any profilers and records everything the game and all mods do: a minute of the view as saved, 40 seconds zoomed all the way out, and a minute of a staged fight. Nothing is saved.\n\n" +
            "At the end your Big Map Pathing settings and your mod list are put back exactly as they are now.\n" +
            "Every start shows a 10 second countdown with a Cancel button.\n\nStart now?",
            () => Begin(false, true, endgameRun: true, xrayOnly: true), destructive: false, title: "X-ray of your colony"));
    }

    private static void ConfirmLab()
    {
        if (!File.Exists(GenFilePaths.FilePathForSavedGame(EndgameSave))) { ChooseEndgameSave(); return; }
        Find.WindowStack.Add(Dialog_MessageBox.CreateConfirmation(
            $"Big Map Pathing: engine settings test ({EngineLab.Sessions} short sessions, about {EngineLab.Minutes} minutes, unattended).\n\n" +
            $"Some things are fixed the moment the game starts and can't be compared in one game. This plays the same {EngineLab.Ticks:N0} ticks of \"" + EndgameSave + "\" (the copy, never your own save) with each of these, three times in turns:\n" +
            string.Join("\n", EngineLab.Setups.Select(s => "- " + s.Name)) + "\n\n" +
            "The last session times the other mods' own code; it starts with a pause of up to a minute or two while the timers go in.\n\n" +
            "No file of the game is changed and nothing is saved. At the end your Big Map Pathing settings are put back exactly as they are now.\nEvery start shows a 10 second countdown with a Cancel button.\n\nStart now?",
            () => Begin(false, true, endgameRun: true, labTest: true), destructive: false, title: "Engine settings test"));
    }

    private static void ConfirmTps()
    {
        bool have = File.Exists(GenFilePaths.FilePathForSavedGame(ColonySave));
        Find.WindowStack.Add(Dialog_MessageBox.CreateConfirmation(
            "Big Map Pathing: where the time goes (" + (have ? "about 13" : "about 18") + " minutes, unattended).\n\n" +
            (have ? "" : "First the fixed test colony is built (there's no \"" + ColonySave + "\" save yet).\n") +
            "Loads \"" + ColonySave + "\" and plays 10 minutes at Superfast with the profilers that break down each game tick (map, pawns, things, world, plants, work, combat).\n\n" +
            "At the end your Big Map Pathing settings and your mod list are put back exactly as they are now.\n" +
            "Every start shows a 10 second countdown with a Cancel button.\n\nStart now?",
            () => Begin(false, true), destructive: false, title: "Where the time goes"));
    }

    private static void Begin(bool onlyCe, bool onlyTps = false, bool onlyBuild = false, bool nextRound = false, bool endgameRun = false, bool labTest = false, bool xrayOnly = false)
    {
        try
        {
            Directory.CreateDirectory(Dir);
            // v1.0.30 (audit G12): backups left by a test day that never finished hold the player's real settings (the
            // files on disk may still be the test's): keep them instead of backing up the test settings over them
            if (File.Exists(StatePath) && (File.Exists(SettingsBackup) || File.Exists(ModsBackup))) // v1.0.31: without a state file they are stale (versions before v1.0.30 never deleted them)
                Log.Warning("[BigMapPathing] Test day: settings backups from an unfinished test day were found and kept; they are what will be put back.");
            else
            {
                if (File.Exists(SettingsFile())) File.Copy(SettingsFile(), SettingsBackup, true);
                if (File.Exists(GenFilePaths.ModsConfigFilePath)) File.Copy(GenFilePaths.ModsConfigFilePath, ModsBackup, true);
            }
            File.AppendAllText(ResultsPath, $"\n=== Test day started {DateTime.Now:yyyy-MM-dd HH:mm:ss}, Big Map Pathing v{BigMapPathingMod.ModVersion} ===\n");
            lodFirst = DateTime.Now.DayOfYear % 2 == 1;
            ceppOff = false; done = false; ceOnly = onlyCe; tpsOnly = onlyTps; buildOnly = onlyBuild; round = nextRound; roundPass = xrayOnly ? 2 : 0; endgame = endgameRun;
            lab = labTest; LabPass = 0; labFailed = ""; LabRun = DateTime.Now.ToString("yyyyMMdd-HHmmss");
            if (nextRound) Result("next round: drawing + world pawns, Wildlife LOD " + (lodFirst ? "on/off" : "off/on") + ", CE battle");
            if (onlyBuild) Result("rebuild the test base only");
            if (onlyCe) Result("CE battle tests only");
            if (labTest) Result($"engine settings test on \"{EndgameSave}\", run {LabRun}, {EngineLab.Sessions} sessions");
            else if (xrayOnly) Result($"X-ray of \"{EndgameSave}\"");
            else if (onlyTps) Result(endgameRun ? $"where the time goes on \"{EndgameSave}\" (Low TPS profilers, 10 min)" : "where the time goes (Low TPS profilers, 10 min)");
            bool have = File.Exists(GenFilePaths.FilePathForSavedGame(ColonySave));
            Prepare(endgameRun ? Freezes : !have || onlyBuild ? Build : onlyCe ? BattleFirst : onlyTps || nextRound ? Freezes : Build);
            Restart("starting the test day");
        }
        catch (Exception e)
        {
            Log.Error($"[BigMapPathing] Test day couldn't start: {e}");
            Messages.Message("Big Map Pathing: the test day couldn't start: " + e.Message, MessageTypeDefOf.RejectInput, false);
        }
    }

    // ---------------- state ----------------
    private static bool ReadState()
    {
        try
        {
            if (!File.Exists(StatePath)) return false;
            var kv = File.ReadAllLines(StatePath).Select(l => l.Split(new[] { '=' }, 2)).Where(p => p.Length == 2).ToDictionary(p => p[0].Trim(), p => p[1].Trim());
            step = int.Parse(kv["step"]);
            attempt = kv.TryGetValue("attempt", out var a) ? int.Parse(a) : 0;
            ceppOff = kv.TryGetValue("ceppOff", out var c) && c == "1";
            ceOnly = kv.TryGetValue("ceOnly", out var o) && o == "1";
            tpsOnly = kv.TryGetValue("tpsOnly", out var tp) && tp == "1";
            buildOnly = kv.TryGetValue("buildOnly", out var bo) && bo == "1";
            round = kv.TryGetValue("round", out var rd) && rd == "1";
            roundPass = kv.TryGetValue("roundPass", out var rp) && int.TryParse(rp, out int rpi) ? rpi : 0;
            endgame = kv.TryGetValue("endgame", out var eg) && eg == "1";
            lab = kv.TryGetValue("lab", out var lb) && lb == "1";
            LabPass = kv.TryGetValue("labPass", out var lp) && int.TryParse(lp, out int lpi) ? lpi : 0;
            LabRun = kv.TryGetValue("labRun", out var lr) ? lr : "";
            labFailed = kv.TryGetValue("labFailed", out var lx) ? lx : "";
            lodFirst = kv.TryGetValue("lodFirst", out var lf) && lf == "1";
            done = step >= Done;
            return true;
        }
        catch (Exception e)
        {
            // v1.0.30 (audit G12): don't end silently with the test settings in place
            Log.Warning($"[BigMapPathing] Test day state unreadable: {e.Message}; your settings and mod list are put back from the backups (restart to use them).");
            try { RestoreFiles(); DeleteBackups(); File.Delete(StatePath); } catch { } // bugcheck: ok R3 best effort, already reported
            step = -1; return false;
        }
    }

    private static void WriteState() =>
        File.WriteAllText(StatePath, $"step={step}\nattempt={attempt}\nceppOff={(ceppOff ? 1 : 0)}\nceOnly={(ceOnly ? 1 : 0)}\ntpsOnly={(tpsOnly ? 1 : 0)}\nbuildOnly={(buildOnly ? 1 : 0)}\nround={(round ? 1 : 0)}\nroundPass={roundPass}\nendgame={(endgame ? 1 : 0)}\nlodFirst={(lodFirst ? 1 : 0)}\nlab={(lab ? 1 : 0)}\nlabPass={LabPass}\nlabRun={LabRun}\nlabFailed={labFailed}\nupdated={DateTime.Now:yyyy-MM-dd HH:mm:ss}\n");

    private static void Result(string line)
    {
        try { File.AppendAllText(ResultsPath, $"{DateTime.Now:HH:mm:ss} {line}\n"); } catch { } // bugcheck: ok R3 results file is best effort
        Log.Message("[BigMapPathing] Test day: " + line);
    }

    /// <summary>Sets up everything the next launch needs for <paramref name="next"/>, and writes the state.</summary>
    private static void Prepare(int next)
    {
        if (ceOnly && (next == Freezes || next == Arrivals)) next = BattleFirst; // v0.97.0: battles only
        if (tpsOnly && next > Freezes && next < Done) next = Done;              // v0.97.2: one session only
        if (buildOnly && next > Build && next < Done) next = Done;              // v0.99.2: the base only
        if (round && next == Arrivals) next = BattleFirst;                     // v0.99.12: the round's third session
        if (round && next == BattleRepeat) next = Done;
        if (round && next == BattleFirst) S.wildlifeLod = BackupWildlifeLod(); // v0.99.13: the battle runs with the player's own setting
        step = next; attempt = 0;
        if (next < Done)
        {
            if (lab && next == Freezes) EngineLab.ApplySettings(S, LabPass); // written by the next line
            bool xray = endgame && !lab && next == Freezes && roundPass == 2; // v1.0.60 (ADR-0095)
            ProfilerPresets.Apply(S, lab || xray ? 0 : (tpsOnly || round) && next == Freezes ? 3 : StepPreset[next]); // 0 = off, 3 = Low TPS
            if (xray)
            {
                S.writeSpeed = true;
                S.Write();
                Result("your colony, X-ray session: no profilers, only the speed log");
            }
            if (endgame && next == Freezes && roundPass == 1)
            {
                // v1.0.5: session 2 on the colony copy: what the colonists' ticks are made of (detail timers on
                // colonists; they slow those pawns, so session 1 stays the comparable one) plus drawing and interface
                // v1.0.11: plus the stat profiler with its repeat counters (same-tick stat reuse: worth it? exact where?)
                S.profileDetail = true; S.detailTarget = 0; S.profileFrame = S.profileUi = S.profileStats = true;
                S.Write();
                Result("your colony, session 2: Low TPS + colonist detail + frame, interface and stat profilers");
            }
            if (round && next == Freezes)
            {
                // v0.99.12: drawing and interface timers on top of the tick breakdown; Wildlife LOD the only difference
                S.profileFrame = S.profileUi = true;
                S.wildlifeLod = (roundPass == 1) != lodFirst; // v1.0.30 (audit G6.3): the order alternates between test days
                S.Write();
                Result($"round session {roundPass + 1}: Low TPS + frame and interface profilers, Wildlife LOD {(S.wildlifeLod ? "on" : "off")}");
            }
            if (next == BattleRepeat && ModsConfig.IsActive(CeppId))
            {
                ModsConfig.SetActive(CeppId, false);
                ModsConfig.Save();
                ceppOff = true;
                Result("CE Performance Patch switched off for the repeat battle");
            }
        }
        else
        {
            RestoreFiles();
            Result("settings and mod list put back");
        }
        WriteState();
    }

    /// <summary>The player's Wildlife LOD setting from the settings copy taken at the start (absent = the saved default, on).</summary>
    private static bool BackupWildlifeLod()
    {
        try
        {
            if (!File.Exists(SettingsBackup)) return S.wildlifeLod;
            string x = File.ReadAllText(SettingsBackup);
            int i = x.IndexOf("<wildlifeLod>", StringComparison.Ordinal);
            if (i < 0) return true;
            return x.Substring(i + 13, 4).StartsWith("True", StringComparison.OrdinalIgnoreCase);
        }
        catch { return S.wildlifeLod; } // bugcheck: ok R3 best effort, the settings are put back at the end anyway
    }

    private static void RestoreFiles()
    {
        if (File.Exists(SettingsBackup)) File.Copy(SettingsBackup, SettingsFile(), true);
        if (File.Exists(ModsBackup)) File.Copy(ModsBackup, GenFilePaths.ModsConfigFilePath, true);
        ceppOff = false;
    }

    /// <summary>v1.0.30 (audit G12): once put back, the backups go, so a later test day backs up the settings of then.</summary>
    private static void DeleteBackups()
    {
        try { if (File.Exists(SettingsBackup)) File.Delete(SettingsBackup); if (File.Exists(ModsBackup)) File.Delete(ModsBackup); }
        catch (Exception e) { Log.Warning("[BigMapPathing] Test day: couldn't remove the settings backups: " + e.Message); }
    }

    private static void Cancel()
    {
        try
        {
            RestoreFiles();
            DeleteBackups();
            Result($"cancelled by the player before step {step + 1}; settings and mod list put back");
            File.Delete(StatePath);
            step = -1;
            Restart("test day cancelled (restarting so the restored settings are read)");
        }
        catch (Exception e) { Log.Error($"[BigMapPathing] Test day cancel failed: {e}"); }
    }

    private static string SettingsFile()
    {
        var m = AccessTools.Method(typeof(LoadedModManager), "GetSettingsFilename");
        var mod = LoadedModManager.GetMod<BigMapPathingMod>();
        if (m != null && mod != null) return (string)m.Invoke(null, new object[] { mod.Content.FolderName, mod.GetType().Name });
        return Path.Combine(GenFilePaths.ConfigFolderPath, "Mod_BigMapPathing_BigMapPathingMod.xml");
    }

    // ---------------- restart (same way as the memory option's relaunch) ----------------
    private static void Restart(string why)
    {
        try
        {
            string? exe = Environment.ProcessPath;
            if (string.IsNullOrEmpty(exe) || !File.Exists(exe)) { Log.Error("[BigMapPathing] Test day: can't find the game's program file to restart; restart the game by hand."); return; }
            var args = Environment.GetCommandLineArgs().Skip(1).ToList();
            ProcessStartInfo psi;
            if (OperatingSystem.IsWindows())
            {
                string Q(string a) => "\"" + a.Replace("\"", "\\\"") + "\"";
                string cmdLine = "/c ping -n 4 127.0.0.1 >nul & start \"\" " + Q(exe) + (args.Count > 0 ? " " + string.Join(" ", args.Select(Q)) : "");
                psi = new ProcessStartInfo(Environment.GetEnvironmentVariable("ComSpec") ?? "cmd.exe", cmdLine) { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Environment.CurrentDirectory };
            }
            else
            {
                psi = new ProcessStartInfo(exe) { UseShellExecute = false, WorkingDirectory = Environment.CurrentDirectory };
                foreach (var a in args) psi.ArgumentList.Add(a);
            }
            // the removed memory restart option (before v0.96.4) set these; a game started by it passes them on
            psi.Environment.Remove("DOTNET_GCgen0size"); psi.Environment.Remove("BIGMAPPATHING_RELAUNCHED");
            if (lab) EngineLab.SetEnvironment(psi, step >= 0 && step < Done ? LabPass : null);
            Log.Message($"[BigMapPathing] Test day: restarting the game ({why}).");
            Process.Start(psi);
            Environment.Exit(0);
        }
        catch (Exception e) { Log.Error($"[BigMapPathing] Test day restart failed; restart the game by hand: {e}"); }
    }

    // ---------------- main menu: countdown, then the step ----------------
    public static void EntryOnGUI_Postfix()
    {
        if (!Active) return;
        try
        {
            if (LongEventHandler.AnyEventNowOrWaiting) return;
            if (firstMenuFrame < 0f) firstMenuFrame = Time.realtimeSinceStartup;
            if (done)
            {
                if (!actedThisLaunch)
                {
                    actedThisLaunch = true;
                    File.Delete(StatePath);
                    DeleteBackups(); // restored at Prepare(Done) in the previous launch
                    step = -1;
                    Find.WindowStack.Add(new Dialog_MessageBox("Big Map Pathing test day finished.\n\nYour settings and mod list are back as they were. The results are in the BigMapPathing folder (testday_results.txt and the test files).\n\nTell Claude \"data ready\"."));
                }
                return;
            }
            float left = CountdownSeconds - (Time.realtimeSinceStartup - firstMenuFrame);
            var r = new Rect(UI.screenWidth / 2f - 330f, 8f, 660f, 34f);
            Widgets.DrawBoxSolid(r, new Color(0f, 0f, 0f, 0.75f));
            var old = Text.Anchor; Text.Anchor = TextAnchor.MiddleLeft; Text.Font = GameFont.Small;
            Widgets.Label(new Rect(r.x + 10f, r.y, r.width - 150f, r.height), $"Big Map Pathing test day: step {step + 1} of {Steps}, {StepName(step)}{(attempt > 0 ? $" (try {attempt + 1})" : "")}: starts in {Mathf.Max(0f, left):F0} s");
            Text.Anchor = old;
            if (Widgets.ButtonText(new Rect(r.xMax - 135f, r.y + 3f, 130f, 28f), "Cancel test day")) { Cancel(); return; }
            if (left > 0f || actedThisLaunch) return;
            actedThisLaunch = true;
            StartStep();
        }
        catch (Exception e) { Log.Error($"[BigMapPathing] Test day (main menu): {e}"); }
    }

    private static void StartStep()
    {
        attempt++;
        WriteState();
        if (attempt > 2 || (lab && step == Freezes && !EngineLab.Started(LabPass)))
        {
            Result(attempt > 2 ? $"step {step + 1} ({StepName(step)}) failed twice; skipped" : $"{StepName(step)}: the game didn't start with these settings; skipped");
            if (lab && step == Freezes) { labFailed += EngineLab.Of(LabPass).Name + "|"; NextLab(); }
            else Prepare(step + 1);
            Restart("skipping a step that failed");
            return;
        }
        if (step == Build)
        {
            int size = attempt == 1 ? 1000 : 750; // a second try (e.g. after running out of memory) uses a smaller map
            Result($"step 1: building the test colony ({size}×{size}, world seed \"{WorldSeed}\")");
            LongEventHandler.QueueLongEvent(() => { SetupTestGame(size); PageUtility.InitGameStart(); }, "GeneratingMap", true, GameAndMapInitExceptionHandlers.ErrorWhileGeneratingMap);
            return;
        }
        string save = endgame ? EndgameSave : step == BattleRepeat ? BattleSave : ColonySave;
        if (!File.Exists(GenFilePaths.FilePathForSavedGame(save)))
        {
            Result($"step {step + 1} ({StepName(step)}): save \"{save}\" is missing; skipped");
            Prepare(step + 1);
            Restart("a save is missing");
            return;
        }
        Result($"step {step + 1}: loading \"{save}\" for the {StepName(step)}");
        GameDataSaveLoader.LoadGame(save);
    }

    /// <summary>The game's dev quick test (Root_Play.SetupForQuickTestPlay) with a fixed world, a chosen tile and size.</summary>
    private static void SetupTestGame(int size)
    {
        Current.ProgramState = ProgramState.Entry;
        Game.ClearCaches();
        Current.Game = new Game();
        Current.Game.InitData = new GameInitData();
        Current.Game.Scenario = ScenarioDefOf.Crashlanded.scenario;
        Find.Scenario.PreConfigure();
        Current.Game.storyteller = new Storyteller(StorytellerDefOf.Cassandra, DifficultyDefOf.Rough);
        Current.Game.World = WorldGenerator.GenerateWorld(0.3f, WorldSeed, OverallRainfall.Normal, OverallTemperature.Normal, OverallPopulation.Normal, LandmarkDensity.Normal);
        Find.GameInitData.startingTile = PickTile(out string why);
        Find.GameInitData.mapSize = size;
        Find.Scenario.PostIdeoChosen();
        lastNote = why;
    }

    /// <summary>The first tile (in tile order, so the same every time) that is plain: temperate forest, flat or small
    /// hills, no river, road, coast or tile features (the asteroid freeze of 2026-12-09 was a tile feature).</summary>
    private static PlanetTile PickTile(out string why)
    {
        var layer = Find.WorldGrid.Surface;
        for (int pass = 0; pass < 2; pass++)
            for (int i = 0; i < layer.TilesCount; i++)
            {
                Tile t = layer[i];
                if (t.PrimaryBiome != BiomeDefOf.TemperateForest) continue;
                if (t.hilliness != Hilliness.Flat && (pass == 0 || t.hilliness != Hilliness.SmallHills)) continue;
                if (t.Mutators.Count > 0 || t.IsCoastal) continue;
                if (t is SurfaceTile st && ((st.Rivers?.Count ?? 0) > 0 || (st.Roads?.Count ?? 0) > 0)) continue;
                if (!TileFinder.IsValidTileForNewSettlement(t.tile)) continue;
                why = $"tile {i} (temperate forest, {t.hilliness}, no features)";
                return t.tile;
            }
        why = "no plain temperate-forest tile; a random starting tile";
        return TileFinder.RandomStartingTile();
    }

    public static void FinalizeInit_Postfix()
    {
        try { if (Active && !done && step >= Freezes && Find.TickManager != null) Find.TickManager.CurTimeSpeed = TimeSpeed.Paused; }
        catch { } // bugcheck: ok R3 best effort; the first-frame pause still follows
    }

    // ---------------- in a game: build, or start the test ----------------
    public static void PlayOnGUI_Postfix()
    {
        if (!Active || done) return;
        try
        {
            if (restartPending) { if (!LongEventHandler.AnyEventNowOrWaiting) { restartPending = false; Restart($"next: step {step + 1}"); } return; }
            if (Current.ProgramState != ProgramState.Playing || Find.CurrentMap == null || LongEventHandler.AnyEventNowOrWaiting) return;
            float now = Time.realtimeSinceStartup;
            if (readyAt < 0f)
            {
                readyAt = now;
                // v0.96.1: nothing runs between loading and the test's start (the repeat battle must start from the
                // saved tick); the test sets its own speed
                if (step >= Freezes) Find.TickManager.CurTimeSpeed = TimeSpeed.Paused;
            }
            if (now >= nextWindowSweep)
            {
                // nobody is watching: close windows that pause the game (start-of-game dialogs, mod news, quest offers)
                nextWindowSweep = now + 3f;
                foreach (var w in Find.WindowStack.Windows.ToList())
                    if (w.forcePause) Find.WindowStack.TryRemove(w, false);
            }
            if (now - readyAt < StartDelaySeconds) return; // bugcheck: ok R2 real-time seconds (float), not game ticks
            if (step == Build && !buildDone) { buildDone = true; BuildColony(); return; }
            if (step >= Freezes && step < Done && !testStarted && !TestRunner.Running)
            {
                testStarted = true;
                TestRunner.Start(step switch { Freezes when lab => TestRunner.Kind.Lab, Freezes when endgame && roundPass == 2 => TestRunner.Kind.XRay, Freezes => TestRunner.Kind.Freezes, Arrivals => TestRunner.Kind.Arrivals, BattleFirst => TestRunner.Kind.BattleFirst, _ => TestRunner.Kind.BattleRepeat });
            }
            if (endgame && !lab && step == Freezes && roundPass == 1 && testStarted) MenuTest(now - readyAt); // v1.0.18
        }
        catch (Exception e) { Log.Error($"[BigMapPathing] Test day (in game): {e}"); }
    }

    // v1.0.18: right-click menu A/B in session 2 of the colony test: a menu is opened for a colonist on its own cell,
    // 15 s with the game's refresh (every 4th frame), then 15 s with a 500 ms limit; rebuilds and their time are reported.
    private static int menuPhase; // bugcheck: ok R8 test state; one session per launch
    private static float menuPhaseAt, menuLen1;
    private static bool lodFirst; // bugcheck: ok R8 test state, a bool
    private static long menuR0, menuT0;
    private static FloatMenuMap? menu; // bugcheck: ok R8 test state; closed at the end of the A/B

    private static void MenuTest(float since)
    {
        const float Start = 120f, Half = 15f;
        // (menuPhaseAt / menuLen1: real seconds at the phase switch, v1.0.30)
        if (menuPhase == 3 || since < Start) return; // bugcheck: ok R2 real-time seconds
        try
        {
            if (menuPhase == 0)
            {
                menuPhase = 3; // not retried if anything below fails
                var map = Find.CurrentMap;
                var p = map?.mapPawns.FreeColonistsSpawned.Where(x => !x.Downed && !x.Drafted).OrderBy(x => x.thingIDNumber).FirstOrDefault();
                if (p == null) { Result("right-click menu A/B: no colonist to open a menu for; skipped"); return; }
                Find.Selector.ClearSelection();
                Find.Selector.Select(p, playSound: false, forceDesignatorDeselect: false);
                Vector3 at = p.Position.ToVector3Shifted();
                var opts = FloatMenuMakerMap.GetOptions(Find.Selector.SelectedPawns, at, out _);
                if (opts.NullOrEmpty()) { Result("right-click menu A/B: no options on the colonist's cell; skipped"); return; }
                FloatMenuLimit.TestMs = 0; UiHooks.Sync();
                menu = new FloatMenuMap(opts, p.LabelShort, at) { vanishIfMouseDistant = false };
                Find.WindowStack.Add(menu);
                FloatMenuLimit.Rebuilds = 0; FloatMenuLimit.RebuildTicks = 0;
                menuPhase = 1; menuPhaseAt = since;
                Result($"right-click menu A/B: opened for {p.LabelShort} ({opts.Count} options){(FloatMenuLimit.Aside ? "; limit stands aside: " + FloatMenuLimit.AsideWhy : "")}");
                return;
            }
            if (menuPhase == 1 && since >= Start + Half) // bugcheck: ok R2 real-time seconds
            {
                menuR0 = FloatMenuLimit.Rebuilds; menuT0 = FloatMenuLimit.RebuildTicks;
                FloatMenuLimit.Rebuilds = 0; FloatMenuLimit.RebuildTicks = 0;
                FloatMenuLimit.TestMs = 500;
                menuLen1 = since - menuPhaseAt; menuPhaseAt = since; // v1.0.30 (audit G6.7): the measured length, not the planned 15 s
                menuPhase = 2;
                return;
            }
            if (menuPhase == 2 && since >= Start + 2 * Half) // bugcheck: ok R2 real-time seconds
            {
                menuPhase = 3;
                double f = 1000.0 / System.Diagnostics.Stopwatch.Frequency;
                float len2 = since - menuPhaseAt;
                string Part(long r, long t, float secs) => $"{r} rebuilds, {(r == 0 ? 0 : t * f / r):0.00} ms each, {t * f / Math.Max(0.001f, secs):0.00} ms per second";
                Result($"right-click menu A/B ({menuLen1:0.0} s and {len2:0.0} s): game's refresh {Part(menuR0, menuT0, menuLen1)}; 500 ms limit {Part(FloatMenuLimit.Rebuilds, FloatMenuLimit.RebuildTicks, len2)}{(Find.WindowStack.IsOpen(menu) ? "" : " (menu had closed early)")}");
                EndMenuTest();
            }
        }
        catch (Exception e) { menuPhase = 3; Result("right-click menu A/B failed: " + e.Message); EndMenuTest(); }
    }

    private static void EndMenuTest()
    {
        try { if (menu != null && Find.WindowStack.IsOpen(menu)) Find.WindowStack.TryRemove(menu, false); } catch { } // bugcheck: ok R3 best effort
        menu = null;
        try { Find.Selector?.ClearSelection(); } catch { } // bugcheck: ok R3 best effort; a selected colonist would keep its command buttons drawn for the rest of the session
        FloatMenuLimit.TestMs = -1;
        UiHooks.Sync();
    }

    private static void BuildColony()
    {
        var m = Find.CurrentMap;
        int made = 0;
        string baseNote = "";
        Rand.PushState(ColonySeed);
        try
        {
            var first = m.mapPawns.FreeColonistsSpawned.OrderBy(p => p.thingIDNumber).FirstOrDefault();
            IntVec3 at = first?.Position ?? m.Center;
            for (int i = 0; i < ExtraColonists; i++)
            {
                var req = new PawnGenerationRequest(PawnKindDefOf.Colonist, Faction.OfPlayer, PawnGenerationContext.NonPlayer, forceGenerateNewPawn: true);
                Pawn p = PawnGenerator.GeneratePawn(req);
                GenSpawn.Spawn(p, CellFinder.RandomClosewalkCellNear(at, m, 6), m);
                made++;
            }
            try { baseNote = TestBase.Build(m, at); } // v0.98.0: a small working base with pending jobs
            catch (Exception e) { baseNote = "failed part-way: " + e.Message; Log.Warning("[BigMapPathing] Test base: " + e); }
            for (int left = Meals; left > 0;)
            {
                Thing meal = ThingMaker.MakeThing(ThingDefOf.MealSurvivalPack);
                meal.stackCount = Math.Min(left, meal.def.stackLimit);
                left -= meal.stackCount;
                GenPlace.TryPlaceThing(meal, at, m, ThingPlaceMode.Near);
            }
        }
        finally { Rand.PopState(); }
        Result($"step 1: base: {baseNote}");
        Result($"step 1: colony built on {lastNote}; map {m.Size.x}×{m.Size.z}; {m.mapPawns.FreeColonistsSpawnedCount} colonists ({made} added), {Meals} survival meals");
        LongEventHandler.QueueLongEvent(() =>
        {
            GameDataSaveLoader.SaveGame(ColonySave);
            Result($"step 1: saved as \"{ColonySave}\"");
            Prepare(ceOnly ? BattleFirst : Freezes);
            restartPending = true;
        }, "Saving", false, null);
    }

    /// <summary>v1.0.56: after a session of the engine settings test, done or failed: the next one, or the end with its summary.</summary>
    private static void NextLab()
    {
        do LabPass++; while (LabPass < EngineLab.Sessions && labFailed.Split('|').Contains(EngineLab.Of(LabPass).Name));
        if (LabPass < EngineLab.Sessions) { Prepare(Freezes); return; }
        Result("engine settings test, compared with the first line:");
        foreach (var l in EngineLab.Summary(LabRun)) Result(l);
        Prepare(Done);
    }

    /// <summary>Called by TestRunner.Stop when a test of the test day ends (instead of its "done" window).</summary>
    public static void TestFinished(TestRunner.Kind k, string why, string summary)
    {
        Result($"step {step + 1} ({StepName(step)}) ended: {why}; summary {summary}");
        // v1.0.30 (audit G13): stopped by the player, or they left the test's game (loading their own save): no automatic
        // next step and restart (that would close their game unasked); ask instead
        if (why == "stopped by you" || why == "the game or map was left")
        {
            Find.WindowStack.Add(new Dialog_MessageBox(
                "Big Map Pathing test day: this step was stopped (" + why + ").\n\nEnd the whole test day (your settings and mod list are put back, then the game restarts), or go on with the next step (the game restarts for it)?",
                "End the test day", () => Cancel(), "Next step", () => { if (lab) NextLab(); else Prepare(step + 1); restartPending = true; }, title: "Test day"));
            return;
        }
        if (lab) { NextLab(); restartPending = true; return; }
        if ((round || endgame) && step == Freezes && roundPass < (endgame ? 2 : 1)) { roundPass++; Prepare(Freezes); restartPending = true; return; } // v0.99.12, v1.0.5, v1.0.60
        Prepare(step + 1);
        restartPending = true;
    }
}
