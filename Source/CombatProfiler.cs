using System;
using System.Linq;
using HarmonyLib;
using RimWorld;
using Verse;
using Verse.AI;

namespace BigMapPathing;

/// <summary>
/// v0.15 turret / combat profile (scope "combat" → profile_combat.csv). Off by default: tick
/// "Profile turrets and combat" and restart, then play through a fight.
/// Roots: every turret's Tick (vanilla and modded turret classes). Inner: target searches, line-of-sight and
/// hit checks, so we can see what a turret spends its time on.
/// </summary>
public static class CombatProfiler
{
    public static Profiler.Scope? Scope;

    public static void Apply(Harmony h)
    {
        var s = Scope = Profiler.NewScope("combat", "profile_combat.csv", () => BigMapPathingMod.Settings.profileCombat);
        Profiler.AddRoot(h, s, "Building_TurretGun.Tick (vanilla turrets, and mod turrets calling base.Tick)", AccessTools.Method(typeof(Building_TurretGun), "Tick"));
        Type? ce = AccessTools.TypeByName("CombatExtended.Building_TurretGunCE");
        if (ce != null) Profiler.AddRoot(h, s, "Building_TurretGunCE.Tick", AccessTools.Method(ce, "Tick"));
        // Other turret classes from mods (anything deriving from Building_Turret with its own Tick)
        foreach (Type t in typeof(Building_Turret).AllSubclassesNonAbstract().OrderBy(t => t.FullName))
        {
            if (t == typeof(Building_TurretGun) || t == ce) continue;
            var m = t.GetMethod("Tick", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.DeclaredOnly, null, Type.EmptyTypes, null);
            if (m != null) Profiler.AddRoot(h, s, $"{t.Name}.Tick [{t.Assembly.GetName().Name}]", m);
        }
        void All(string type, string method, string? label = null) => Profiler.AddAll(h, s, 1, type, method, label ?? $"{type}.{method}");
        All("Building_TurretGun", "TryStartShootSomething");
        All("Building_TurretGun", "TryFindNewTarget");
        All("CombatExtended.Building_TurretGunCE", "TryStartShootSomething", "Building_TurretGunCE.TryStartShootSomething");
        All("CombatExtended.Building_TurretGunCE", "TryFindNewTarget", "Building_TurretGunCE.TryFindNewTarget");
        All("CombatExtended.Building_TurretGunCE", "TryOrderReload", "Building_TurretGunCE.TryOrderReload");
        All("CombatExtended.Building_TurretGunCE", "TryReloadViaAutoLoader", "Building_TurretGunCE.TryReloadViaAutoLoader");
        All("AttackTargetFinder", "BestShootTargetFromCurrentPosition");
        All("AttackTargetFinder", "BestAttackTarget");
        All("CombatExtended.NonSnapAttackTargetFinder", "BestShootTargetFromCurrentPosition", "NonSnapAttackTargetFinder.BestShootTargetFromCurrentPosition");
        All("AttackTargetsCache", "GetPotentialTargetsFor");
        All("Verb", "CanHitTarget");
        All("Verb", "TryFindShootLineFromTo");
        All("CombatExtended.Verb_LaunchProjectileCE", "CanHitTargetFrom", "Verb_LaunchProjectileCE.CanHitTargetFrom");
        All("CombatExtended.Verb_LaunchProjectileCE", "TryFindCEShootLineFromTo", "Verb_LaunchProjectileCE.TryFindCEShootLineFromTo");
        All("GenSight", "LineOfSight");
        All("GenSight", "LineOfSightToThing");
        All("VerbTracker", "VerbsTick");
        All("TurretTop", "TurretTopTick");
        // v0.84: Combat Extended battle timers (roots of their own, so they're measured wherever they run, as long as
        // no other profiler's root is running around them: for a battle test, use this profiler alone).
        void Root(string type, string method, string label)
        {
            Type? t = AccessTools.TypeByName(type);
            if (t == null) { return; }
            var ms = t.GetMethods(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.DeclaredOnly)
                .Where(x => x.Name == method && !x.IsAbstract && !x.IsGenericMethodDefinition).ToList();
            foreach (var m in ms)
                Profiler.AddRoot(h, s, ms.Count > 1 ? $"{label}({string.Join(",", m.GetParameters().Select(p => p.ParameterType.Name))})" : label, m);
        }
        if (ce != null)
        {
            Root("CombatExtended.ProjectileCE", "Tick", "CE projectiles: ProjectileCE.Tick (flight, collision)");
            Root("CombatExtended.ProjectileCE", "Impact", "CE projectiles: Impact");
            Root("CombatExtended.Verb_LaunchProjectileCE", "TryCastShot", "CE shooting: Verb_LaunchProjectileCE.TryCastShot");
            Root("CombatExtended.Verb_LaunchProjectileCE", "TryStartCastOn", "CE shooting: TryStartCastOn");
            Root("CombatExtended.CompInventory", "UpdateInventory", "CE inventory: CompInventory.UpdateInventory (weight/bulk recount)");
            Root("CombatExtended.CompAmmoUser", "get_CurAmmoProjectile", "CE ammo: CurAmmoProjectile");
            Root("CombatExtended.CompSuppressable", "AddSuppression", "CE suppression: AddSuppression");
            Root("CombatExtended.CompSuppressable", "CompTickInterval", "CE suppression: CompSuppressable.CompTickInterval");
            Root("CombatExtended.CompTacticalManager", "TryStartCastChecks", "CE AI: CompTacticalManager.TryStartCastChecks");
            Root("CombatExtended.SuppressionUtility", "TryRequestHelp", "CE AI: SuppressionUtility.TryRequestHelp");
            Root("CombatExtended.SuppressionUtility", "GetRunForCoverJob", "CE AI: SuppressionUtility.GetRunForCoverJob (cover search)");
            Root("CombatExtended.IncendiaryFuel", "TickInterval", "CE fire: IncendiaryFuel.TickInterval");
            Root("CombatExtended.CompFragments", "Throw", "CE explosions: CompFragments.Throw");
            Root("CombatExtended.ExplosionCE", "Tick", "CE explosions: ExplosionCE.Tick");
        }
        Root("RimWorld.JobGiver_AIFightEnemy", "TryGiveJob", "AI: JobGiver_AIFightEnemy.TryGiveJob (raiders pick targets)");
        Root("Verse.Verb_LaunchProjectile", "TryCastShot", "Vanilla shooting: Verb_LaunchProjectile.TryCastShot");
        Root("RimWorld.Fire", "TrySpread", "Fire: Fire.TrySpread");
        Root("RimWorld.FireUtility", "TryStartFireIn", "Fire: FireUtility.TryStartFireIn");
        // inside those: line of sight and cover
        All("CombatExtended.Verb_LaunchProjectileCE", "CanHitFromCellIgnoringRange", "Verb_LaunchProjectileCE.CanHitFromCellIgnoringRange");
        All("CombatExtended.ProjectileCE", "CheckForCollisionBetween", "ProjectileCE.CheckForCollisionBetween");
        All("CombatExtended.ProjectileCE", "RayCastSuppression", "ProjectileCE.RayCastSuppression");
        All("CombatExtended.ProjectileCE", "TryCollideWith", "ProjectileCE.TryCollideWith");
        // v1.0.11: on the end-game colony each CE bullet in flight cost ~0.2 ms per tick, ~160 us of it in TryCollideWith
        // (not Impact): time the mod methods it calls, two levels down
        var collide = AccessTools.Method("CombatExtended.ProjectileCE:TryCollideWith");
        if (collide != null) WorldPawnTrims.Callees(h, s, collide, 2, new System.Collections.Generic.HashSet<System.Reflection.MethodBase>(), 3, tag: true); // parent row is untagged
        // v1.0.14: no other mod hooks it; the log's stack traces show bullet hits running BulletCE.Impact (damage, deaths)
        // through it, an override the base-class timer above doesn't see
        All("CombatExtended.BulletCE", "Impact", "BulletCE.Impact (a bullet hits: damage, injuries, deaths)");
        // v1.0.13: its CE helpers were cheap (~15 of ~130 us): name other mods' hooks on it, which count in its time
        if (collide != null) LongEventHandler.ExecuteWhenFinished(() =>
        {
            var info = Harmony.GetPatchInfo(collide);
            var owners = info == null ? new string[0] : info.Prefixes.Concat(info.Postfixes).Concat(info.Transpilers).Concat(info.Finalizers).Select(p => p.owner).Where(o => o != h.Id).Distinct().ToArray();
            Log.Message("[BigMapPathing] Combat profiler: other hooks on ProjectileCE.TryCollideWith: " + (owners.Length == 0 ? "none" : string.Join(", ", owners)));
        });
        All("CombatExtended.SuppressionUtility", "GetCoverPositionFrom", "SuppressionUtility.GetCoverPositionFrom");
        // v0.97: what a raider's TryGiveJob spends its 3-4 ms on (test day 2026-12-09: BestAttackTarget was ~1.1 ms of it)
        All("RimWorld.JobGiver_AIFightEnemy", "UpdateEnemyTarget", "JobGiver_AIFightEnemy.UpdateEnemyTarget (choose target)");
        foreach (Type t in typeof(JobGiver_AIFightEnemy).AllSubclassesNonAbstract().Prepend(typeof(JobGiver_AIFightEnemy)).Distinct())
            if (t.GetMethod("TryFindShootingPosition", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.DeclaredOnly) is { IsAbstract: false })
                All(t.FullName!, "TryFindShootingPosition", t.Name + ".TryFindShootingPosition (choose where to shoot from)");
        All("Verse.AI.CastPositionFinder", "TryFindCastPosition", "CastPositionFinder.TryFindCastPosition");
        All("Verse.AI.CastPositionFinder", "EvaluateCell", "CastPositionFinder.EvaluateCell");
        All("Verse.AI.CastPositionFinder", "CastPositionPreference", "CastPositionFinder.CastPositionPreference");
        All("Verse.CoverUtility", "CalculateOverallBlockChance", "CoverUtility.CalculateOverallBlockChance");
        // v0.97.2: the rest of a cell check while raiders choose where to shoot from (2026-12-09: ~60% of EvaluateCell untimed)
        All("Verse.Reachability", "CanReach", "Reachability.CanReach (any caller inside these timers)");
        All("RimWorld.PawnUtility", "KnownDangerAt", "PawnUtility.KnownDangerAt");
        All("Verse.PawnDestinationReservationManager", "CanReserve", "PawnDestinationReservationManager.CanReserve");
        All("Verse.AI.AttackTargetFinder", "GetShootingTargetScore", "AttackTargetFinder.GetShootingTargetScore");
        Profiler.AddPatchesOf(h, s, 1, AccessTools.Method(typeof(AttackTargetFinder), "GetShootingTargetScore"), "AttackTargetFinder.GetShootingTargetScore");
        All("CombatExtended.LightingTracker", "HighestCoverAt", "CE LightingTracker.HighestCoverAt (cover lookup)");
        All("CombatExtended.LightingTracker", "GameGlowAt", "CE LightingTracker.GameGlowAt (light lookup)");
        Profiler.Finish(s);
    }
}
