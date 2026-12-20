using System;
using System.Diagnostics;
using HarmonyLib;
using RimWorld;
using Verse;

namespace BigMapPathing;

/// <summary>
/// v0.25 autosave by real time. Vanilla autosaves every N game days. At 450+ TPS one game day passes in
/// about two real minutes, and saving this 1000x1000 map freezes the game for 2.7-3.8 seconds (measured),
/// so the faster the game runs, the more often it freezes. With this on, the autosave happens every N
/// minutes of unpaused real play time instead. Same save, same files, same "Autosaving" screen.
/// Permadeath (commitment) mode keeps vanilla's rules.
/// </summary>
public static class AutosaveRealTime
{
    private static Action<Autosaver>? doAutosave;
    private static AccessTools.FieldRef<Autosaver, int>? ticksSinceSave;
    private static double playedSeconds;
    private static long lastCall;
    private static Game? game;
    public static long Saves;

    public static void Apply(Harmony h)
    {
        doAutosave = AccessTools.MethodDelegate<Action<Autosaver>>(AccessTools.Method(typeof(Autosaver), "DoAutosave"));
        ticksSinceSave = AccessTools.FieldRefAccess<Autosaver, int>("ticksSinceSave");
        h.Patch(AccessTools.Method(typeof(Autosaver), nameof(Autosaver.AutosaverTick)),
            prefix: new HarmonyMethod(typeof(AutosaveRealTime), nameof(Prefix)));
    }

    public static double MinutesUntilSave =>
        BigMapPathingMod.Settings.autosaveRealMinutes <= 0 ? -1 : Math.Max(0, BigMapPathingMod.Settings.autosaveRealMinutes - playedSeconds / 60.0);

    public static bool Prefix(Autosaver __instance, bool __runOriginal)
    {
        if (!__runOriginal) return false;
        int minutes = BigMapPathingMod.Settings.autosaveRealMinutes;
        if (minutes <= 0 || doAutosave == null || Find.GameInfo == null || Find.GameInfo.permadeathMode) return true;

        long now = Stopwatch.GetTimestamp();
        if (!ReferenceEquals(game, Current.Game))
        {
            // New or loaded game: start counting from here.
            game = Current.Game;
            playedSeconds = 0;
            lastCall = now;
            return false;
        }
        // Only time while ticks are running; long gaps (pause, menus, the save itself) don't count.
        double dt = (now - lastCall) / (double)Stopwatch.Frequency;
        lastCall = now;
        if (dt > 0 && dt < 1.0) playedSeconds += dt;

        if (playedSeconds < minutes * 60.0 || GameDataSaveLoader.SavingIsTemporarilyDisabled) return false;
        playedSeconds = 0;
        Saves++;
        Queue(__instance); // v1.0.25: in its own method, so the closure isn't allocated on every tick (IL scan)
        ticksSinceSave!(__instance) = 0;
        return false;
    }

    private static void Queue(Autosaver saver) => LongEventHandler.QueueLongEvent(() => doAutosave!(saver), "Autosaving", false, null, true, false, null);
}
