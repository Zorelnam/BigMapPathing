# ADR-0051: No clean-up of existing code for now

Status: Accepted (2026-12-15)

## Context
ADR-0050 proposed four clean-up steps for the existing code:
1. A shared stand-aside helper.
2. Settings declared once.
3. Retiring finished diagnostics.
4. Joining small files that share state.

Together they would shrink the mod by roughly 10-15% (about 22,400 lines today). Most of the code is real feature
logic, and the player uses nearly every feature.

## Decision
The player said no: the reduction is smaller than hoped, so it isn't worth doing now. The existing code stays as it is.

## Consequences
- Rule 6 (ADR-0050) still applies to new features: they reuse the shared parts and stay slim.
- Don't start the clean-up without a new request from the player. A natural moment to revisit is when touching one
  of those files for another reason.
