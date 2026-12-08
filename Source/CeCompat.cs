using System.Runtime.CompilerServices;
using HarmonyLib;
using Verse;

namespace BigMapPathing;

/// <summary>
/// v0.84 gate for the Combat Extended speed-ups compiled against CE (CeFast). Nothing that names a CE type is touched
/// unless CE's assembly is loaded, so the mod still works without Combat Extended.
/// </summary>
public static class CeCompat
{
    private static bool? loaded;
    public static bool Loaded => loaded ??= AccessTools.TypeByName("CombatExtended.CompAmmoUser") != null;

    public static void Apply(Harmony h)
    {
        if (!Loaded) return;
        LongEventHandler.ExecuteWhenFinished(() =>
        {
            try { ApplyCe(h); }
            catch (System.Exception e) { Log.Warning($"[BigMapPathing] Combat Extended speed-ups off (CE code didn't match): {e.Message}"); }
        });
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void ApplyCe(Harmony h) => CeFast.Apply(h);

    [MethodImpl(MethodImplOptions.NoInlining)]
    public static string AmmoStatus()
    {
        try { return CeFast.AmmoGuard.StatusText!() + $", {CeFast.AmmoFast:N0} answered"; }
        catch { return "unavailable"; }
    }
}
