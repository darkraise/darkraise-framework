# Codec architecture — requirements

**Source:** docs/dforge/specs/2026-11-24-portable-media-stack-design.md (R1, R13)
**Covers:** docs/dforge/specs/2026-11-24-codec-architecture-design.md

| # | Item | Assigned | Acceptance | State | Note |
|---|---|---|---|---|---|
| 1 | R1 Every module of this programme is in src/Darkraise under Darkraise.*, references only the BCL, has no native import (CorePortabilityTests passes) and builds clean as AOT-compatible with zero warnings. | docs/dforge/plans/2026-11-24-codec-architecture.md | A12, A17 (Task 16): CodecModuleBoundaryTests and CorePortabilityTests pass on CI with zero warnings | planned | - |
| 2 | R13 A pixel-buffer and codec-registry API (formats sniffed by content, identify without decoding, decode and encode frames) exists independently of the editor's document model; the engine's document import uses it. | docs/dforge/plans/2026-11-24-codec-architecture.md | A1-A11, A13-A16, A18-A22 pass on CI; editor open/export through CodecRegistry (Tasks 23-26) | planned | - |
