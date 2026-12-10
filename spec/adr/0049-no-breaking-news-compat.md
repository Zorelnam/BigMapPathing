# ADR-0049: No compatibility patch for Breaking News' tribe job loop

Status: Accepted (2026-12-10)

## Context
On 1.0.2 the player saw "Hughes started 10 jobs in one tick" (Ingest of a crow corpse and Hunt of a guinea pig, in
turns, given by BreakingNews.JobGiver_BNTribe). The cause is in Breaking News, not ours (spec/findings.md, 2026-12-10):
its hunt jobs lack job.ignoreDesignations, so 1.7's JobDriver_Hunt ends them at once, and two tribe members aim the
eat job at the same corpse. I offered a Compatibility-tab entry that marks the tribe's hunt jobs to ignore
designations.

## Decision
The player said no: the mod is in a good spot, leave it as it is. No Breaking News patch.

## Consequences
The error can show while that event's tribe is hungry; it is harmless and ends when the tribe leaves. Report it to
the Breaking News author if it matters. Don't build this patch without a new request from the player.
