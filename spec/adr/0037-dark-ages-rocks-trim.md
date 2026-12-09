# ADR-0037: Dark Ages ore rocks off the tick list while quiet (Compatibility tab, trim, off)

- **Status:** Accepted (v0.99.0, 2026-12-09, player: "make a compatibility patch to fix the Dark ages: beasts and
  monsters issue too")
- **Amended by:** ADR-0038 (on by default, on Auto, at the player's request)
- **Related:** ADR-0001 (trims off by default), ADR-0026 (CompatAuto switches only exact patches)

## Context
DA_MineableSteelBeetle (Van.Beasts, "compacted steel") has tickerType Normal for one part,
EmergingAnimals.CompEmergingAnimal: CompTick = if canEmerge { every 600 ticks (hash) DamageCheck if not emerging;
sustainer while emerging }, CompTickInterval = emerging countdown / natural emergence delay. 539 rocks on the test map,
~0.16 ms/tick with the things profiler on. PostPostApplyDamage already runs DamageCheck on every damage (mining is
damage).

## Decision
A quiet rock (not emerging, no natural delay, no sustainer, and chance failed or HP/MaxHP not below the threshold) is
deregistered from the tick list (TickManager.DeRegisterAllTickabilityFor) and registered again when a damage postfix
finds it no longer quiet, when a 250-tick check finds it no longer quiet (health changed another way), or when the
setting goes off. Only rock kinds whose single part is that comp and whose thing class doesn't tick by itself, and only
while no other mod patches the comp's tick code or ThingWithComps.Tick/TickInterval.

It is a trim, not exact: a re-registered rock ticks at the end of the tick list from the next tick, so emergence can be
a tick later and its random draws come in another order; a below-threshold health reached without damage is noticed
within 250 ticks instead of at the rock's 600-tick hash beat. So it's a Check on the Compatibility tab, off by default,
on in the Balanced and Maximum presets, and not a CompatAuto entry. Nothing is saved (ticking is rebuilt on load).
