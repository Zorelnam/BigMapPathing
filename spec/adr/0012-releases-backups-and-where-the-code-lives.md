# ADR-0012: Releases, backups and where the code lives

- **Status:** Accepted

## Context
Sessions can't create GitHub releases or push tags; the repo moved; backups once ended up in the mod folder.

## Decision
Commit and push to github.com/Zorelnam/BigMapPathing with the full URL. Release zips and notes are prepared, the player publishes. Backups are git bundles in D:\Rimworld Mod claude project Decompiled files 1.7\BigMapPathing-backup\ only. The installed mod folder is the repo's files.

## Consequences
See spec/environment.md for the procedure.

## References
spec/rules.md
