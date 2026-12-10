# ADR-0036: Work searches look only at pawns the job can be for (exact, on)

- **Status:** Accepted (v0.99.0, 2026-12-09, player: "yes fix the empty job checks please")

## Context
"Where the time goes" on the working test base (2026-12-09 20:19-20:29): work searches 1.25 ms/tick, 0.94 of it in 40
work givers that never found a job. Game work types FeedPatient (0.91 ms per search), Breastfeed (0.54), bottle feeding,
TendOther* list every hungry pawn (MapPawns.SpawnedHungryPawns: IsHungry on all ~900 spawned pawns, which reads the
MaxNutrition stat per pawn) or every pawn with any hediff; JobGiver_Work then runs ClosestThingReachable over that list
(30-region BFS over the Pawn group first, then the list with our validity-before-reachability order), and the job check
turns down wild animals one by one.

**Correction (2026-12-09 21:55):** the 1.25 / 0.94 ms/tick above came from summing work_givers.csv rows, which are
cumulative; the real totals are ~0.045 / 0.033 ms/tick. The per-search costs are right, and the filter is exact and
works (feed patients 0.95 → 0.08 ms per search), but its effect on TPS is about 0.01 ms/tick.

## Decision
For exactly those game types (FeedPatient, Breastfeed, BottleFeedBaby, TendOther, TendOtherUrgent,
TendOther_Humanlike, TendOther_Animal), inside JobGiver_Work.TryIssueJobPackage only (forced=false), the candidate list
is the game's list in the game's order minus pawns that fail the job check's first candidate-only tests (read from the
1.7 IL): FeedPatient: humanlike/animal per def, not a baby, FeedPatientUtility.ShouldBeFed; Breastfeed and bottle
feeding: ChildcareUtility.CanSuckle (CanSuckleNow and CanCreateManualFeedingJob call it first); Tend:
HealthAIUtility.ShouldBeTendedNowByPlayer. All pure. The hungry list is built from AllPawnsSpawned with those tests
before IsHungry, so the stat read is skipped for pawns that can't be the job. Removed candidates would fail the
validator before any side effect, ClosestThing_Global picks the nearest passing (ties to the earliest), and
EarlyOutSearch looks at the Pawn group's count (never 0 here), not at an empty custom list, so the result is the same.

Stands aside per work type if another mod patches its job check, its list method or MapPawns.SpawnedHungryPawns
(checked again at game start). Self-check: the game's list is built too and every left-out pawn is put to the game's
HasJobOnThing.

## Not done (yet)
Mod work givers in the same table (EBSG AdministerResource/Dependency, DBH washChild, AdministerHemogen with the Pawn
request, StudyInteract, DoBillsCook with no ingredients, DeconstructForBlueprint): different shapes, measure after this.
