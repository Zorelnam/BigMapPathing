# ADR-0022: spec/ and ADRs are the project's memory

- **Status:** Accepted (2026-12-08, player's request)

## Context
Session context gets summarised and Claude forgot past decisions; the player was the only memory.

## Decision
The repo holds CLAUDE.md (read first), spec/ (rules, environment, architecture, features incl. removed/rejected, findings, open items, generated settings table) and spec/adr/. Every new decision, reversal or 'no' from the player becomes an ADR; every release updates spec/open.md and features.md. The claude.ai project keeps the long measurement docs and a copy of the index (claude/spec-index.md).

**Since 2026-12-23 (player: "remember to update our documentation"):** `Tools/doccheck.py` looks for what goes stale by itself: versions that differ between files, the number of bug rules, source files, tests, tools, settings and ADRs that no page names, broken links. It runs with `Tools/run_tests.sh`. The counts of the bug rules had been wrong three times.

## Consequences
Sessions start by reading CLAUDE.md and spec/.

## References
CLAUDE.md
