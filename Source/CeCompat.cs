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
    private static void ApplyCe(Harmony h)
    {
        try { CeFast.Apply(h); } catch (System.Exception e) { CeFast.AmmoAside = true; CeFast.AmmoAsideBy = "setup failed"; Log.Warning("[BigMapPathing] CE ammo-to-projectile speed-up off: " + e.Message); } // v1.0.27: audit D8
        try { CeLighting.Apply(h); } catch (System.Exception e) { CeLighting.Aside = true; CeLighting.AsideBy = "setup failed"; Log.Warning("[BigMapPathing] CE cover/light lookups speed-up off: " + e.Message); }
        try { CeLoadoutReuse.Apply(h); } catch (System.Exception e) { CeLoadoutReuse.Aside = true; CeLoadoutReuse.AsideBy = "setup failed"; Log.Warning("[BigMapPathing] CE loadout check reuse off: " + e.Message); }
        try { CeTurretStart.Apply(h); } catch (System.Exception e) { Log.Warning("[BigMapPathing] CE turret decision left as it is: " + e.Message); }
        try { CeSuppression.Apply(h); } catch (System.Exception e) { CeSuppression.Aside = true; CeSuppression.AsideBy = "setup failed"; Log.Warning("[BigMapPathing] CE suppression speed-up off: " + e.Message); }
    }

    /// <summary>v1.0.27 (audit D8): compile our CE-typed patch methods now, so a CE member that changed fails here (and the
    /// speed-up stays off) instead of at its first call inside CE's code.</summary>
    public static void Prepare(System.Type t, params string[] names)
    {
        foreach (var n in names)
        {
            var m = AccessTools.Method(t, n) ?? throw new System.MissingMethodException(t.Name, n);
            RuntimeHelpers.PrepareMethod(m.MethodHandle);
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    public static string LightingStatus() { try { return CeLighting.Status; } catch { return "unavailable"; } }

    [MethodImpl(MethodImplOptions.NoInlining)]
    public static string SuppressionStatus() { try { return CeSuppression.Status; } catch { return "unavailable"; } }

    [MethodImpl(MethodImplOptions.NoInlining)]
    public static string AmmoStatus()
    {
        try { return CeFast.AmmoGuard.StatusText!() + $", {CeFast.AmmoFast:N0} answered"; }
        catch { return "unavailable"; }
    }
}
