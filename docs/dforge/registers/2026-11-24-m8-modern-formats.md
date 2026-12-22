# M8 modern-formats — epics

**Frozen 2026-12-16:** the programme is tracked in docs/dforge/plans/2026-12-16-portable-media-stack.md (dforge 6); this file is history and is not updated.

**Source:** roadmap
**Covers:** docs/dforge/specs/2026-11-24-portable-media-stack-design.md

| # | Item | Assigned | Acceptance | State | Note |
|---|---|---|---|---|---|
| 1 | AVIF decode | AVIF decode | R24 | open | - |
| 2 | AVIF encode | docs/dforge/specs/2026-12-11-serving-pipeline-design.md | R25 | done | pulled into M2 epic #8 by the owner 2026-12-11 (Decisions 6-8 of the spec); built and merged with the serving pipeline, M2 closed 2026-12-15 |
| 3 | HEIC decode | HEIC decode | R26 | open | - |
| 4 | HEIC encode | HEIC encode | R27 | open | - |
| 5 | JPEG XL codec | JPEG XL codec | R28 | open | - |
| 6 | darkcloud HEIC/AVIF without heif-convert | darkcloud HEIC/AVIF without heif-convert | R54 | open | - |
| 7 | HEIC decode epic, untrusted input: cancellation checks in HeifMeta's iloc, ipma and ReadItemData loops and IsoTrack's stts, stsc and ctts loops (no production caller in M1) | - | gate 7, R2 | open | M1 close gate 7, moved by owner ruling A 2026-11-30 (.dforge/gate7-m1-report.md) |
