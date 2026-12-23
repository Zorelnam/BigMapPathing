using System.Collections.Generic;
using System.Linq;
using RimWorld;
using Verse;

namespace BigMapPathing;

/// <summary>
/// v0.49 one-click presets, updated v0.65. They set the exact speed-ups, the simulation trims, world pawn
/// mothballing, and (v0.65) the frame-rate tools: steady frame rate, smooth camera, portrait limit and spread map
/// redraws. Game speed caps, autosave, world size (wildlife/plant density), the camera options, labels and the tidy
/// screen, the alert list and the tools are not touched. v1.0.35: the colonist bar as a picture is set too.
/// </summary>
public static class Presets
{
    public static readonly string[] Names = { "Vanilla-safe", "Balanced", "Maximum speed" };

    public static void Apply(BigMapPathingSettings s, int level)
    {
        Values(s, level);
        SectionSpread.Sync();
        UiHooks.Sync();
        WorkSkip.Sync();
        BillScan.SyncUsable();

        FastSearch.SpeedAware = s.speedAwareHeuristic;
        FastSearch.TerrainAware = s.terrainAwareHeuristic;
        FastSearch.LongTripColonist = s.longTripColonist;
        NearCellFast.Enabled = s.fastNearCellSearch;
        s.Write();
        Messages.Message($"Big Map Pathing: {Names[level]} preset applied. Some exact options take effect after a restart.", MessageTypeDefOf.NeutralEvent, false);
        cachedFrame = -1;
    }

    /// <summary>v1.0.34 (audit K2): a speed preset's values on a copy, nothing applied or written.</summary>
    public static BigMapPathingSettings ValuesOn(BigMapPathingSettings src, int level) { var t = src.Copy(); Values(t, level); return t; }

    /// <summary>v1.0.34 (audit K2): puts every setting of <paramref name="src"/> into the live settings and runs the
    /// same "settings changed" steps as a preset, without writing the file.</summary>
    public static void Use(BigMapPathingSettings src)
    {
        var s = BigMapPathingMod.Settings;
        foreach (var fi in settingFields) fi.SetValue(s, fi.GetValue(src));
        SectionSpread.Sync(); UiHooks.Sync(); WorkSkip.Sync(); BillScan.SyncUsable();
        FastSearch.SpeedAware = s.speedAwareHeuristic; FastSearch.TerrainAware = s.terrainAwareHeuristic;
        FastSearch.LongTripColonist = s.longTripColonist; NearCellFast.Enabled = s.fastNearCellSearch;
        cachedFrame = -1;
    }

    /// <summary>v1.0.23 (audit A12): the values a preset writes, with no side effects. Apply and Current both use it,
    /// so "Current" compares every option the preset sets.</summary>
    private static void Values(BigMapPathingSettings s, int level)
    {
        // Exact speed-ups: on in every preset (same results as vanilla). Plus four the player accepted in every preset
        // although they make equally valid choices differently (ADR-0001): speed/terrain-aware path estimates, idle
        // ideologies, early mothballing.
        s.fastReset = s.fastListRemove = s.fastSpawnedRemove = s.fastSpawnedSearch = s.spawnedUnordered = true;
        s.fastGas = s.freezeWaterOnly = s.fastReservations = s.fastRegionMoves = s.fastMood = s.fastWorkScans = true;
        s.fastBeauty = s.fastStorageCells = s.fastApparelPicks = s.idleIdeoSkip = true;
        s.prewarmPawnGraphics = s.skipEdgeClippers = s.skipFullSnow = s.skipOffscreenFlecks = s.guiTextCache = s.fewerFishShadows = s.fastDistricts = s.fastPlantClusters = s.fastOverlays = s.fastGroundVisits = s.fastLazyScans = s.fastSectionScan = s.fastMapDraw = s.fastThingCull = s.billPrecheck = true;
        s.speedAwareHeuristic = s.terrainAwareHeuristic = s.fastNearCellSearch = s.billFastFail = true;
        s.earlyMothball = true;
        s.optimizeDebugMods = true; // v1.0.56 (ADR-0085)
        s.fastDeepDrill = s.fastRepairList = s.fastFireStart = s.fastQuestPick = s.fastConnectivity = s.fastStarvingScan = s.fastStarvingNearest = s.fastStarvingDiet = s.fastFuelSearch = s.fastReqApparel = s.fastPawnListGen = true; // v0.84 (Compatibility-tab patches: their own Auto mode, v0.87)
        s.smallPathBuffers = s.fastHuntCheck = s.workScanFilter = s.fastItemAccess = s.fastMerge = s.fastHeldPawns = s.fastMoodTotal = s.fastWealthPrices = s.fastWind = s.fastHaveBuilding = s.fastDrawOrder = s.worldTurns = s.fastDrugCheck = true; // v1.0.22 exact speed-ups added after the list above

        bool bal = level >= 1, max = level >= 2;
        s.wildlifeLod = bal; s.lodInterval = 4; s.lodMoving = true; s.hostileLod = bal; s.lodDowned = bal; s.adaptiveLod = bal;
        s.deepWildInterval = bal ? 60 : 15;
        s.groundWeatherFactor = bal ? 4 : 1;
        s.workSkipTicks = bal ? 600 : 0;
        s.haulRecheckInterval = bal ? 4 : 1;
        s.meditateCheckTicks = max ? 30 : 1; // v1.0.43 (ADR-0078) trim, Maximum speed only
        s.bedCheckTicks = max ? 15 : 1; s.moodTurns = max ? 3 : 1; // v1.0.60 (ADR-0097) trims, Maximum speed only
        s.longTripColonist = bal;
        s.alertCheckMs = bal ? 250 : 0;
        s.floatMenuRefreshMs = max ? 500 : 0; // v1.0.21 right-click menu limit (player: in Maximum speed)
        s.gizmoRefreshMs = max ? 200 : 0;     // v1.0.58 (ADR-0093) command buttons kept for 0.2 s between clicks
        s.keepMapPieces = s.keepCorpses = max;  // v1.0.59 (ADR-0094); the map pieces are exact and move to every preset once the player has seen them work
        s.keepPeopleMs = max ? 100 : 0;         // v1.0.60 (ADR-0099) trim, Maximum speed only
        s.barPictureMs = max ? 500 : bal ? 250 : 0; // v1.0.35 (ADR-0073): colonist bar as a picture, after the player's visual check
        s.plantBatch = max ? 8 : bal ? 4 : 1;
        s.herdLod = s.herdMixedSpecies = s.lonerLod = s.wanderJump = max;
        s.billStorageFirst = s.billListSearch = s.billWake = s.deepOthers = s.deepColonyAnimals = s.aggressiveMothball = max;
        // v0.65: newer tools
        s.workSkipKeyedTicks = max ? 1500 : 0;      // longer work memory while nothing changed
        s.workShareTicks = max ? 2500 : 0;          // v1.0.60 (ADR-0097): colonists share "nothing there"
        s.portraitLimit = bal; s.portraitLimitSeconds = max ? 2 : 1;
        s.smoothCamera = bal;                       // ticks step back while the camera moves (only without steady frame rate)
        s.steadyFps = max; s.steadyFpsTarget = 30;   // hold 30 FPS, the rest of each frame goes to TPS
        s.steadyFpsLowest = max ? 20 : 0;           // v1.0.58 (ADR-0092): down to 20 while drawing is heavy
        s.handsOffFps = max ? 5 : 0; s.handsOffSeconds = 20; // v1.0.56 (ADR-0086): 5 pictures a second while nobody touches the game
        s.fastViewRate = bal;                       // v1.0.56 (ADR-0089): the game's off-screen update rate in view at speed 3 and 4
        s.sectionsPerFrame = max ? 4 : bal ? 8 : 0; // spread map redraws over frames
        s.offscreenFacing = max;                    // off-screen pawns skip turning to face
        s.turretIdleScan = s.lodPrisoners = s.ceTurretIdleBeat = bal; // v0.84 turret and prisoner trims
        s.starvingScanMemo = bal; s.starvingScanMemoTicks = 2500; // v0.89
        s.starvingScanShareHerd = bal; // v0.90 (only does something with herds on: Maximum)
        s.starvingScanShareFind = bal; // v0.91
        s.refuelWake = bal; s.refuelWakeTicks = 2500; // v0.93
    }

    /// <summary>v1.0.61 (audit of 23 Dec): what a setting does, for the tooltips of the preset buttons, so that they name everything a preset changes (starttest
    /// checks it). {0} is the value; an empty text is said by the entry before it.</summary>
    private static readonly (string setting, string says)[] words =
    {
        ("wildlifeLod", "light updates for off-screen wild animals (calm, hostile and downed ones, and lighter still while the game can't keep up)"), ("hostileLod", ""), ("lodDowned", ""), ("adaptiveLod", ""),
        ("deepWildInterval", "slow updates of off-screen wild animals every {0} ticks"), ("deepOthers", "slow updates for off-screen visitors, traders and colony animals too"), ("deepColonyAnimals", ""),
        ("herdLod", "herds: one leader simulated, the rest stand still (also mixed species)"), ("herdMixedSpecies", ""), ("lonerLod", "resting loners pause"), ("wanderJump", "wander trips in one jump"),
        ("plantBatch", "wild plants grow in batches of {0}"), ("groundWeatherFactor", "ground weather on 1/{0} of the cells with {0}x the effect"),
        ("starvingScanMemo", "starving wild animals remember and share where there was no food"), ("starvingScanShareHerd", ""), ("starvingScanShareFind", ""),
        ("aggressiveMothball", "injured people outside the map put to sleep too"),
        ("workSkipTicks", "work searches that found nothing remembered for {0} ticks"), ("workSkipKeyedTicks", "work searches that found nothing remembered for up to {0} ticks while nothing changed"), ("workShareTicks", "colonists share \"nothing there\" (each looks for himself every {0} ticks)"),
        ("haulRecheckInterval", "better storage looked for every {0} ticks"), ("refuelWake", "refuelling waits until fuel appears"), ("longTripColonist", "long colonist trips planned faster (paths ~2-4% longer)"),
        ("billStorageFirst", "bills look in storage first, search from a list and wait until ingredients appear"), ("billListSearch", ""), ("billWake", ""),
        ("meditateCheckTicks", "the \"stop meditating\" check every {0} ticks"), ("bedCheckTicks", "the \"can I still use this bed\" check every {0} ticks"), ("moodTurns", "new moods looked for in {0} turns"),
        ("lodPrisoners", "light updates for idle prisoners"), ("turretIdleScan", "idle turrets search less often (Combat Extended's too)"), ("ceTurretIdleBeat", ""),
        ("fastViewRate", "things in view updated as rarely as things off-screen at speed 3 and 4"), ("offscreenFacing", "off-screen pawns don't turn to face where they're going"),
        ("steadyFps", "steady 30 FPS with the rest of each frame going to TPS"), ("steadyFpsLowest", "down to {0} FPS while drawing is heavy (zoomed far out, big fights)"),
        ("handsOffFps", "hands-off mode ({0} pictures a second after 20 s without mouse or keyboard)"), ("smoothCamera", "ticks step back while the camera moves (only without steady frame rate)"),
        ("sectionsPerFrame", "at most {0} changed map sections redrawn per frame"),
        ("keepMapPieces", "unchanged map pieces stay with the engine (new: if the map ever flickers or shows something old, switch this one off)"), ("keepCorpses", "corpses' drawing kept for up to 5 seconds"), ("keepPeopleMs", "people and animals drawn anew every {0} ms"),
        ("barPictureMs", "colonist bar drawn every {0} ms"), ("portraitLimit", "portraits redrawn at most once a second"), ("portraitLimitSeconds", "portraits redrawn at most every {0} s"),
        ("gizmoRefreshMs", "command buttons collected every {0} ms"), ("floatMenuRefreshMs", "right-click menu refreshed every {0} ms"), ("alertCheckMs", "alerts checked every {0} ms"),
    };

    /// <summary>Everything preset <paramref name="level"/> sets differently from the one before it, in words.</summary>
    public static string Changes(int level)
    {
        var from = ValuesOn(new BigMapPathingSettings(), level - 1);
        var to = ValuesOn(new BigMapPathingSettings(), level);
        var changed = settingFields.Where(f => (f.FieldType.IsValueType || f.FieldType == typeof(string)) && !Equals(f.GetValue(from), f.GetValue(to))).ToDictionary(f => f.Name, f => f.GetValue(to));
        var said = words.Where(w => w.says.Length > 0 && changed.ContainsKey(w.setting)).Select(w => string.Format(w.says, changed[w.setting]));
        return string.Join("; ", said.Concat(changed.Keys.Where(k => !words.Any(w => w.setting == k)).Select(k => "setting " + k))) + ".";
    }

    private static readonly System.Reflection.FieldInfo[] settingFields = typeof(BigMapPathingSettings).GetFields(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance);
    private static int cachedFrame = -1;
    private static string cached = "custom";

    /// <summary>Which preset the settings match right now (every option a preset sets, compared), or "custom".
    /// Worked out at most every 30 frames (the settings window asks every frame).</summary>
    public static string Current(BigMapPathingSettings s)
    {
        int f = UnityEngine.Time.frameCount;
        if (cachedFrame >= 0 && f >= cachedFrame && f - cachedFrame < 30) return cached;
        cachedFrame = f;
        cached = "custom";
        for (int level = 0; level < 3; level++)
        {
            var t = s.Copy();
            Values(t, level);
            bool same = true;
            foreach (var fi in settingFields)
            {
                if (!(fi.FieldType.IsValueType || fi.FieldType == typeof(string))) continue;
                if (!Equals(fi.GetValue(s), fi.GetValue(t))) { same = false; break; }
            }
            if (same) { cached = Names[level]; break; }
        }
        return cached;
    }
}

/// <summary>
/// v0.66 one-click profiler presets (Tools tab), separate from the speed presets: each one first switches every
/// profiler and log off, then turns on the set for one kind of problem. Most profilers are installed at startup,
/// so a restart is needed after changing them (the work giver profiler, cost per mod and the speed readout work
/// at once). Cost per mod is never set by these (it slows the game); it stays a separate switch.
/// </summary>
public static class ProfilerPresets
{
    public static readonly string[] Names = { "Off", "Quick look", "Low FPS", "Low TPS", "New maps", "Stutters", "Bug hunt", "Everything", "Freezes test", "CE battle test", "Stutter test" };
    public static readonly string[] Tips =
    {
        "Everything off, including the speed readout and cost per mod: for clean speed and memory numbers.",
        "Speed readout, speed log and rare spikes/saves: a light check of how the game runs.",
        "Drawing and interface: frame and interface profilers, speed readout, hitch catcher (50 ms).",
        "Simulation: map systems, pawns, things, world, plants, work givers and combat, plus the speed readout and speed log.",
        "Map generation timer only: make a new map, then send mapgen.csv.",
        "Hitches: hitch catcher (30 ms), rare spikes and saves, work givers, slow path searches (20 ms) and the event timeline.",
        "Correctness: paranoid mode (every speed-up checks itself against the game), diagnostics and the event timeline.",
        "Every profiler and log except cost per mod, detailed pawn timers, path heat maps and the map generation timer (slow; for one-off deep dives).",
        "v0.87.2: the freeze test in one click. Diagnostics (with gc_events.csv), speed log, hitch catcher at 200 ms and the storyteller profiler. Restart, load the save, play ~10 minutes.",
        "v0.87.2: the Combat Extended battle test in one click. Only the turrets-and-combat profiler (with the CE battle timers); everything else off, speed readout off, so nothing else blocks its timers. Restart, fight a big raid.",
        "v0.87.3: names what is inside a stutter. Hitch catcher at 150 ms with the map and pawn timers (so a slow animal or a slow map step shows which part was slow), slow path searches (50 ms, with who asked), path stats, the storyteller profiler (v0.88.2; storyteller and arrival rows from 50 ms since v0.94.1), diagnostics and the speed log. Memory options are left as they are. Restart, load the save, play until the stutters come back.",
    };

    public static void AllOff(BigMapPathingSettings s)
    {
        s.writeStats = s.writeSpeed = s.profilePlants = s.profilePawns = s.profileMap = s.profileStats = s.profileWorld = false;
        s.profileWorkGivers = s.profileFrame = s.profileUi = s.profileMapGen = s.profileCombat = s.pathHeatmaps = s.profileSpikes = s.profileThings = s.profileEvents = s.profileDiag = s.profileDetail = false;
        s.profileStoryteller = false; s.profileLookups = false;
        s.slowPathMs = 0; s.hitchMs = 0;
        s.storytellerSpikeMs = 200; // v0.94.1: the default; the Stutter test lowers it
        s.verifyMode = false; s.rateLog = false;
    }

    public static void Apply(BigMapPathingSettings s, int which)
    {
        AllOff(s);
        if (which == 0) { s.speedReadout = false; s.modCost = false; ModCost.Sync(); } // "Off" means really off: the readout times every tick
        Fill(s, which);
        if (which != 0 && which != 4 && which != 6 && which != 9) s.speedReadout = true;
        if (which == 9) s.speedReadout = false; // the combat profiler's timers must be the only roots running
        Verify.Configure(s.verifyMode, s.verifyRate);
        WorkGiverProfiler.Sync(); BillProfiler.Sync(); StorytellerProfiler.Sync(); BillScan.SyncUsable();
        SpeedReadout.Sync();
        s.Write();
        Messages.Message($"Big Map Pathing: profiler preset \"{Names[which]}\" set. Restart the game so the profilers are installed (or removed); the work giver profiler and the speed readout already work.", MessageTypeDefOf.NeutralEvent, false);
    }

    private static bool Same(BigMapPathingSettings a, BigMapPathingSettings b) =>
        a.writeStats == b.writeStats && a.writeSpeed == b.writeSpeed && a.profilePlants == b.profilePlants && a.profilePawns == b.profilePawns
        && a.profileMap == b.profileMap && a.profileStats == b.profileStats && a.profileWorld == b.profileWorld && a.profileWorkGivers == b.profileWorkGivers
        && a.profileFrame == b.profileFrame && a.profileUi == b.profileUi && a.profileMapGen == b.profileMapGen && a.profileCombat == b.profileCombat
        && a.pathHeatmaps == b.pathHeatmaps && a.profileSpikes == b.profileSpikes && a.profileThings == b.profileThings && a.profileEvents == b.profileEvents
        && a.profileDiag == b.profileDiag && a.profileDetail == b.profileDetail && a.slowPathMs == b.slowPathMs && a.hitchMs == b.hitchMs
        && a.verifyMode == b.verifyMode && a.profileStoryteller == b.profileStoryteller && a.profileLookups == b.profileLookups;

    /// <summary>Which profiler preset the settings match (ignoring the speed readout), or "custom".
    /// v1.0.23 (audit A21): one scratch settings object, reused, instead of a new one every frame.</summary>
    public static string Current(BigMapPathingSettings s)
    {
        var t = scratch ??= new BigMapPathingSettings();
        for (int i = 0; i < Names.Length; i++)
        {
            CopyProfilers(s, t);
            AllOff(t);
            Fill(t, i);
            if (Same(s, t)) return Names[i];
        }
        return "custom";
    }

    private static BigMapPathingSettings? scratch;

    private static void CopyProfilers(BigMapPathingSettings from, BigMapPathingSettings to) { to.verifyRate = from.verifyRate; }

    // the same choices as Apply, without the side effects
    private static void Fill(BigMapPathingSettings s, int which)
    {
        switch (which)
        {
            case 1: s.writeSpeed = true; s.profileSpikes = true; break;
            case 2: s.profileFrame = true; s.profileUi = true; s.hitchMs = 50; break;
            case 3: s.writeSpeed = true; s.profileMap = s.profilePawns = s.profileThings = s.profileWorld = s.profilePlants = s.profileWorkGivers = s.profileCombat = s.profileLookups = true; break;
            case 4: s.profileMapGen = true; break;
            case 5: s.hitchMs = 30; s.profileSpikes = s.profileWorkGivers = s.profileEvents = s.profileStoryteller = true; s.slowPathMs = 20; break;
            case 6: s.verifyMode = true; s.profileDiag = s.profileEvents = true; break;
            case 7:
                s.writeStats = s.writeSpeed = s.profilePlants = s.profilePawns = s.profileMap = s.profileStats = s.profileWorld = true;
                s.profileWorkGivers = s.profileFrame = s.profileUi = s.profileCombat = s.profileSpikes = s.profileThings = s.profileEvents = s.profileDiag = s.profileStoryteller = s.profileLookups = true; // v1.0.29 (audit F8): map generation timer left out (its hooks cost during play and skew the tick timers)
                s.hitchMs = 30; s.slowPathMs = 20;
                break;
            case 8: s.profileDiag = s.writeSpeed = s.profileStoryteller = true; s.hitchMs = 200; break;
            case 9: s.profileCombat = true; break;
            case 10: s.profileDiag = s.writeSpeed = s.writeStats = s.profileMap = s.profilePawns = s.profileStoryteller = true; s.hitchMs = 150; s.slowPathMs = 50; s.storytellerSpikeMs = 50; break;
        }
    }
}
