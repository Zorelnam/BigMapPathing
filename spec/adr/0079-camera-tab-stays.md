# ADR-0079: The Camera tab stays

Status: Accepted (2026-12-22)

## Context
The Camera tab (zoom range, zoom to mouse, pawn markers, hidden labels, stack counts and bed owners further out) is
mostly convenience, not speed, so removing it was proposed on 2026-12-21 (ADR-0059: speed only, no QoL features).

## Decision (player, 22 Dec)
Keep it: the player found no other mod that can replace it at the same TPS cost. The Vehicle Map Framework zoom entry
(ADR-0048) stays with it. This is an exception for what already exists; ADR-0059 still holds for new features.

## Consequences
Don't propose removing it as bloat again unless a replacement with the same cost turns up or it causes a problem.
The master switch `cameraFeatures` still unhooks all of it (ADR-0046).
