# Imaging wave A — one auto run over four epic plans

**Asked:** 1. Build the four approved wave A plans in one auto run in the home worktree, one after another: AVIF decode (`docs/dforge/plans/2026-12-16-avif-decode.md`), HEIC decode (`docs/dforge/plans/2026-12-16-heic-decode.md`), JPEG XL decode (`docs/dforge/plans/2026-12-16-jpeg-xl-decode.md`), text shaping (`docs/dforge/plans/2026-12-16-text-shaping.md`) 2. Each epic delivers its own plan's asked items and ends with its own verification report
**Panel:** none for this plan: it adds no work, it orders four plans each reviewed by the panel (see their Panel lines)
**Approved:** 2026-12-16 by the owner (order AVIF, HEIC, JPEG XL, shaping; no early merge; one wave branch merged at epic boundaries when the owner chooses)
**Closed:** filled when the owner accepts the last report or gives the plan up

## What reading found

- The host has 18 GB of RAM and 20 cores; each `tools/test.sh` run caps itself at 6 GB, and two overlapping core builds or suites already trip earlyoom, so the four epics cannot run in parallel here.
- A dforge auto run is one per checkout, never pushes and never merges, and stops at a usage limit or three sessions past plan.
- The AVIF and HEIC plans shared a HEIF layer through an early merge into `master`, which an auto run cannot make; built in order on one branch, HEIC finds the layer already there. Both plans carry the owner's amendment (`**Amended:**` lines) and `docs/dforge/records/2026-12-16-heif-shared-layer-rulings.md` ruling 20.

## Design decisions

- D1: One branch, `feat/imaging-wave-a`, in the home worktree `/root/repositories/darkraise-framework-imaging`, cut from `master` at `8edf3bb4b`. The branch is linear, so the owner can merge it into `master` at any epic boundary.
- D2: A phase here is the epic plan's phase of the same name, built exactly as that plan writes it: its Delivers, Changes, steps and Check apply, and its decisions, rules and Log are that plan's. The session marks the phase heading in both plans (`(building from <sha7>)`, then `(done)` in the phase's commit) and logs build decisions in the epic plan's Log.
- D3: An epic's Verify phase runs dforge:verifying on that epic plan and writes its `<epic>.verify.md`. Gates its plan sends to CI are reported as left to CI. The run goes on to the next epic when the report is written; a report's open gaps go to the owner in that report, not into the next epic.
- D4: The run pushes nothing and merges nothing. The owner pushes the wave branch for CI push runs and nightlies and merges finished epics into `master`, or asks a session to with `ALLOW_PUSH=1`.
- D5: One handoff note for the run, `docs/dforge/plans/2026-12-16-imaging-wave-a.handoff.md`, naming the epic plan and phase in hand.
- Out of scope: anything none of the four plans asks for.
- Rules: `CLAUDE.md`, the four plans, `docs/dforge/gates.md`, the HEIF rulings record.

## Decisions for the owner

None open; the four plans' decisions were approved as recommended on 2026-12-16 (HEIC decision 4's phone files stay the owner's to supply).

## Phases

### Phase 1: AVIF phase 1 — Corpus and references (done)
Delivers: as `2026-12-16-avif-decode.md` phase 1 · Changes: as that phase
- Build `docs/dforge/plans/2026-12-16-avif-decode.md` phase 1 as written there (D2).
- Check: that phase's Check.

### Phase 2: AVIF phase 2 — Container changes, shared public members, colour conversion (done)
Delivers: as `2026-12-16-avif-decode.md` phase 2 · Changes: as that phase
- Build `docs/dforge/plans/2026-12-16-avif-decode.md` phase 2 as written there (D2).
- Check: that phase's Check.

### Phase 3: AVIF phase 3 — The shared layer and its contract (done)
Delivers: as `2026-12-16-avif-decode.md` phase 3 · Changes: as that phase
- Build `docs/dforge/plans/2026-12-16-avif-decode.md` phase 3 as written there (D2).
- Check: that phase's Check.

### Phase 4: AVIF phase 4 — OBUs, headers and the symbol decoder (done)
Delivers: as `2026-12-16-avif-decode.md` phase 4 · Changes: as that phase
- Build `docs/dforge/plans/2026-12-16-avif-decode.md` phase 4 as written there (D2).
- Check: that phase's Check.

### Phase 5: AVIF phase 5 — Partition and mode info (done)
Delivers: as `2026-12-16-avif-decode.md` phase 5 · Changes: as that phase
- Build `docs/dforge/plans/2026-12-16-avif-decode.md` phase 5 as written there (D2).
- Check: that phase's Check.

### Phase 6: AVIF phase 6 — Coefficients and reconstruction (done)
Delivers: as `2026-12-16-avif-decode.md` phase 6 · Changes: as that phase
- Build `docs/dforge/plans/2026-12-16-avif-decode.md` phase 6 as written there (D2).
- Check: that phase's Check.

### Phase 7: AVIF phase 7 — Filters generalised, restoration, superres (done)
Delivers: as `2026-12-16-avif-decode.md` phase 7 · Changes: as that phase
- Build `docs/dforge/plans/2026-12-16-avif-decode.md` phase 7 as written there (D2).
- Check: that phase's Check.

### Phase 8: AVIF phase 8 — Screen content, layouts, frame structure (done)
Delivers: as `2026-12-16-avif-decode.md` phase 8 · Changes: as that phase
- Build `docs/dforge/plans/2026-12-16-avif-decode.md` phase 8 as written there (D2).
- Check: that phase's Check.

### Phase 9: AVIF phase 9 — Film grain (done)
Delivers: as `2026-12-16-avif-decode.md` phase 9 · Changes: as that phase
- Build `docs/dforge/plans/2026-12-16-avif-decode.md` phase 9 as written there (D2).
- Check: that phase's Check.

### Phase 10: AVIF phase 10 — The AVIF codec (done)
Delivers: as `2026-12-16-avif-decode.md` phase 10 · Changes: as that phase
- Build `docs/dforge/plans/2026-12-16-avif-decode.md` phase 10 as written there (D2).
- Check: that phase's Check.

### Phase 11: AVIF phase 11 — Untrusted input, fuzz, notices, documentation (done)
Delivers: as `2026-12-16-avif-decode.md` phase 11 · Changes: as that phase
- Build `docs/dforge/plans/2026-12-16-avif-decode.md` phase 11 as written there (D2).
- Check: that phase's Check.

### Phase 12: AVIF Verify (done)
Delivers: asked 2 for `2026-12-16-avif-decode.md` · Changes: `docs/dforge/plans/2026-12-16-avif-decode.verify.md`
- dforge:verifying on `docs/dforge/plans/2026-12-16-avif-decode.md` (D3).
- Check: the report exists and gives every asked item of that plan a row.

### Phase 13: HEIC phase 1 — Corpus, vectors and tools (building from 7f000393d; split at handoff 20)
Delivers: as `2026-12-16-heic-decode.md` phase 1 · Changes: as that phase
- Build `docs/dforge/plans/2026-12-16-heic-decode.md` phase 1 as written there (D2).
- Check: that phase's Check.

### Phase 14: HEIC phase 2 — Bitstream and parameter sets
Delivers: as `2026-12-16-heic-decode.md` phase 2 · Changes: as that phase
- Build `docs/dforge/plans/2026-12-16-heic-decode.md` phase 2 as written there (D2).
- Check: that phase's Check.

### Phase 15: HEIC phase 3 — Transforms and intra prediction
Delivers: as `2026-12-16-heic-decode.md` phase 3 · Changes: as that phase
- Build `docs/dforge/plans/2026-12-16-heic-decode.md` phase 3 as written there (D2).
- Check: that phase's Check.

### Phase 16: HEIC phase 4a — CABAC engine and binarizations
Delivers: as `2026-12-16-heic-decode.md` phase 4a · Changes: as that phase
- Build `docs/dforge/plans/2026-12-16-heic-decode.md` phase 4a as written there (D2).
- Check: that phase's Check.

### Phase 17: HEIC phase 4b — Coding-tree syntax and reconstruction
Delivers: as `2026-12-16-heic-decode.md` phase 4b · Changes: as that phase
- Build `docs/dforge/plans/2026-12-16-heic-decode.md` phase 4b as written there (D2).
- Check: that phase's Check.

### Phase 18: HEIC phase 5 — Deblocking and SAO
Delivers: as `2026-12-16-heic-decode.md` phase 5 · Changes: as that phase
- Build `docs/dforge/plans/2026-12-16-heic-decode.md` phase 5 as written there (D2).
- Check: that phase's Check.

### Phase 19: HEIC phase 6 — Picture structure and the conformance sets
Delivers: as `2026-12-16-heic-decode.md` phase 6 · Changes: as that phase
- Build `docs/dforge/plans/2026-12-16-heic-decode.md` phase 6 as written there (D2).
- Check: that phase's Check.

### Phase 20: HEIC phase 7 — The HEIC codec (after AVIF phase 3, on the wave branch)
Delivers: as `2026-12-16-heic-decode.md` phase 7 · Changes: as that phase
- Build `docs/dforge/plans/2026-12-16-heic-decode.md` phase 7 as written there (D2).
- Check: that phase's Check.

### Phase 21: HEIC phase 8 — SIMD and NativeAOT
Delivers: as `2026-12-16-heic-decode.md` phase 8 · Changes: as that phase
- Build `docs/dforge/plans/2026-12-16-heic-decode.md` phase 8 as written there (D2).
- Check: that phase's Check.

### Phase 22: HEIC phase 9 — Untrusted input, fuzz, documentation
Delivers: as `2026-12-16-heic-decode.md` phase 9 · Changes: as that phase
- Build `docs/dforge/plans/2026-12-16-heic-decode.md` phase 9 as written there (D2).
- Check: that phase's Check.

### Phase 23: HEIC Verify
Delivers: asked 2 for `2026-12-16-heic-decode.md` · Changes: `docs/dforge/plans/2026-12-16-heic-decode.verify.md`
- dforge:verifying on `docs/dforge/plans/2026-12-16-heic-decode.md` (D3).
- Check: the report exists and gives every asked item of that plan a row.

### Phase 24: JPEG XL phase 1 — Corpus and references
Delivers: as `2026-12-16-jpeg-xl-decode.md` phase 1 · Changes: as that phase
- Build `docs/dforge/plans/2026-12-16-jpeg-xl-decode.md` phase 1 as written there (D2).
- Check: that phase's Check.

### Phase 25: JPEG XL phase 2 — Move the shared readers, clamp LZ77, libjxl notices
Delivers: as `2026-12-16-jpeg-xl-decode.md` phase 2 · Changes: as that phase
- Build `docs/dforge/plans/2026-12-16-jpeg-xl-decode.md` phase 2 as written there (D2).
- Check: that phase's Check.

### Phase 26: JPEG XL phase 3 — Codec, headers, frame headers, Identify
Delivers: as `2026-12-16-jpeg-xl-decode.md` phase 3 · Changes: as that phase
- Build `docs/dforge/plans/2026-12-16-jpeg-xl-decode.md` phase 3 as written there (D2).
- Check: that phase's Check.

### Phase 27: JPEG XL phase 4 — Modular core
Delivers: as `2026-12-16-jpeg-xl-decode.md` phase 4 · Changes: as that phase
- Build `docs/dforge/plans/2026-12-16-jpeg-xl-decode.md` phase 4 as written there (D2).
- Check: that phase's Check.

### Phase 28: JPEG XL phase 5 — Modular transforms and channels
Delivers: as `2026-12-16-jpeg-xl-decode.md` phase 5 · Changes: as that phase
- Build `docs/dforge/plans/2026-12-16-jpeg-xl-decode.md` phase 5 as written there (D2).
- Check: that phase's Check.

### Phase 29: JPEG XL phase 6 — VarDCT core
Delivers: as `2026-12-16-jpeg-xl-decode.md` phase 6 · Changes: as that phase
- Build `docs/dforge/plans/2026-12-16-jpeg-xl-decode.md` phase 6 as written there (D2).
- Check: that phase's Check.

### Phase 30: JPEG XL phase 7 — Restoration filters, passes, LF frames
Delivers: as `2026-12-16-jpeg-xl-decode.md` phase 7 · Changes: as that phase
- Build `docs/dforge/plans/2026-12-16-jpeg-xl-decode.md` phase 7 as written there (D2).
- Check: that phase's Check.

### Phase 31: JPEG XL phase 8 — Colour output and HDR
Delivers: as `2026-12-16-jpeg-xl-decode.md` phase 8 · Changes: as that phase
- Build `docs/dforge/plans/2026-12-16-jpeg-xl-decode.md` phase 8 as written there (D2).
- Check: that phase's Check.

### Phase 32: JPEG XL phase 9 — Patches, splines, noise, upsampling
Delivers: as `2026-12-16-jpeg-xl-decode.md` phase 9 · Changes: as that phase
- Build `docs/dforge/plans/2026-12-16-jpeg-xl-decode.md` phase 9 as written there (D2).
- Check: that phase's Check.

### Phase 33: JPEG XL phase 10 — Animation, layers, preview
Delivers: as `2026-12-16-jpeg-xl-decode.md` phase 10 · Changes: as that phase
- Build `docs/dforge/plans/2026-12-16-jpeg-xl-decode.md` phase 10 as written there (D2).
- Check: that phase's Check.

### Phase 34: JPEG XL phase 11 — JPEG reconstruction
Delivers: as `2026-12-16-jpeg-xl-decode.md` phase 11 · Changes: as that phase
- Build `docs/dforge/plans/2026-12-16-jpeg-xl-decode.md` phase 11 as written there (D2).
- Check: that phase's Check.

### Phase 35: JPEG XL phase 12 — SIMD kernels
Delivers: as `2026-12-16-jpeg-xl-decode.md` phase 12 · Changes: as that phase
- Build `docs/dforge/plans/2026-12-16-jpeg-xl-decode.md` phase 12 as written there (D2).
- Check: that phase's Check.

### Phase 36: JPEG XL phase 13 — Untrusted input, fuzz, documentation
Delivers: as `2026-12-16-jpeg-xl-decode.md` phase 13 · Changes: as that phase
- Build `docs/dforge/plans/2026-12-16-jpeg-xl-decode.md` phase 13 as written there (D2).
- Check: that phase's Check.

### Phase 37: JPEG XL Verify
Delivers: asked 2 for `2026-12-16-jpeg-xl-decode.md` · Changes: `docs/dforge/plans/2026-12-16-jpeg-xl-decode.verify.md`
- dforge:verifying on `docs/dforge/plans/2026-12-16-jpeg-xl-decode.md` (D3).
- Check: the report exists and gives every asked item of that plan a row.

### Phase 38: Shaping phase 1 — Corpora
Delivers: as `2026-12-16-text-shaping.md` phase 1 · Changes: as that phase
- Build `docs/dforge/plans/2026-12-16-text-shaping.md` phase 1 as written there (D2).
- Check: that phase's Check.

### Phase 39: Shaping phase 2 — Unicode data
Delivers: as `2026-12-16-text-shaping.md` phase 2 · Changes: as that phase
- Build `docs/dforge/plans/2026-12-16-text-shaping.md` phase 2 as written there (D2).
- Check: that phase's Check.

### Phase 40: Shaping phase 3 — Bidi
Delivers: as `2026-12-16-text-shaping.md` phase 3 · Changes: as that phase
- Build `docs/dforge/plans/2026-12-16-text-shaping.md` phase 3 as written there (D2).
- Check: that phase's Check.

### Phase 41: Shaping phase 4 — Graphemes, line breaks, script runs
Delivers: as `2026-12-16-text-shaping.md` phase 4 · Changes: as that phase
- Build `docs/dforge/plans/2026-12-16-text-shaping.md` phase 4 as written there (D2).
- Check: that phase's Check.

### Phase 42: Shaping phase 5 — Shaping core
Delivers: as `2026-12-16-text-shaping.md` phase 5 · Changes: as that phase
- Build `docs/dforge/plans/2026-12-16-text-shaping.md` phase 5 as written there (D2).
- Check: that phase's Check.

### Phase 43: Shaping phase 6 — GDEF and GSUB
Delivers: as `2026-12-16-text-shaping.md` phase 6 · Changes: as that phase
- Build `docs/dforge/plans/2026-12-16-text-shaping.md` phase 6 as written there (D2).
- Check: that phase's Check.

### Phase 44: Shaping phase 7 — GPOS
Delivers: as `2026-12-16-text-shaping.md` phase 7 · Changes: as that phase
- Build `docs/dforge/plans/2026-12-16-text-shaping.md` phase 7 as written there (D2).
- Check: that phase's Check.

### Phase 45: Shaping phase 8 — Variations, `kern`, fallbacks, vertical text
Delivers: as `2026-12-16-text-shaping.md` phase 8 · Changes: as that phase
- Build `docs/dforge/plans/2026-12-16-text-shaping.md` phase 8 as written there (D2).
- Check: that phase's Check.

### Phase 46: Shaping phase 9 — Arabic and Hebrew
Delivers: as `2026-12-16-text-shaping.md` phase 9 · Changes: as that phase
- Build `docs/dforge/plans/2026-12-16-text-shaping.md` phase 9 as written there (D2).
- Check: that phase's Check.

### Phase 47: Shaping phase 10 — Indic, Khmer, Myanmar
Delivers: as `2026-12-16-text-shaping.md` phase 10 · Changes: as that phase
- Build `docs/dforge/plans/2026-12-16-text-shaping.md` phase 10 as written there (D2).
- Check: that phase's Check.

### Phase 48: Shaping phase 11 — USE, Thai, Lao, Hangul
Delivers: as `2026-12-16-text-shaping.md` phase 11 · Changes: as that phase
- Build `docs/dforge/plans/2026-12-16-text-shaping.md` phase 11 as written there (D2).
- Check: that phase's Check.

### Phase 49: Shaping phase 12 — Font fallback and lines
Delivers: as `2026-12-16-text-shaping.md` phase 12 · Changes: as that phase
- Build `docs/dforge/plans/2026-12-16-text-shaping.md` phase 12 as written there (D2).
- Check: that phase's Check.

### Phase 50: Shaping phase 13 — Untrusted input, fuzz, documentation
Delivers: as `2026-12-16-text-shaping.md` phase 13 · Changes: as that phase
- Build `docs/dforge/plans/2026-12-16-text-shaping.md` phase 13 as written there (D2).
- Check: that phase's Check.

### Phase 51: Shaping Verify
Delivers: asked 2 for `2026-12-16-text-shaping.md` · Changes: `docs/dforge/plans/2026-12-16-text-shaping.verify.md`
- dforge:verifying on `docs/dforge/plans/2026-12-16-text-shaping.md` (D3).
- Check: the report exists and gives every asked item of that plan a row.

## Sessions

One phase per session, phases 1 to 51 in order; any phase may split at a handoff, as its epic plan allows · each session ends with the run's handoff note (D5).

## Acceptance

- A1 (asked 1): phases 1 to 51 are marked `(done)` here and in the epic plans, all on `feat/imaging-wave-a` — `git log --oneline master..feat/imaging-wave-a`
- A2 (asked 2): `docs/dforge/plans/2026-12-16-avif-decode.verify.md`, `2026-12-16-heic-decode.verify.md`, `2026-12-16-jpeg-xl-decode.verify.md` and `2026-12-16-text-shaping.verify.md` each give every asked item of their plan a row

## Gates

- Each epic plan's Gates, run in its Verify phase; those its plan leaves to CI are reported as left to CI until the owner pushes the wave branch (D4).

## Log

- 2026-12-16: written at the owner's word after the four plans' approval; the four lane worktrees made earlier were removed unused.
- 2026-12-16 · phase 1 · Owner's files: `.superpowers/` (tool run logs, untracked)
- 2026-12-17 · phase 11 · done (11a `a9b34f3c5`, 11b `c824dadfd`..`96249e96c`); its Log lines are in the AVIF plan.
