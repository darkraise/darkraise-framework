# Imaging wave A — one auto run over four epic plans

**Asked:** 1. Build the four approved wave A plans in one auto run in the home worktree, one after another: AVIF decode (`docs/dforge/plans/2026-12-16-avif-decode.md`), HEIC decode (`docs/dforge/plans/2026-12-16-heic-decode.md`), JPEG XL decode (`docs/dforge/plans/2026-12-16-jpeg-xl-decode.md`), text shaping (`docs/dforge/plans/2026-12-16-text-shaping.md`) 2. Each epic delivers its own plan's asked items and ends with its own verification report
**Panel:** none for this plan: it adds no work, it orders four plans each reviewed by the panel (see their Panel lines)
**Approved:** 2026-12-16 by the owner (order AVIF, HEIC, JPEG XL, shaping; no early merge; one wave branch merged at epic boundaries when the owner chooses)
**Closed:** 2026-12-19 — the owner accepted the wave and asked for its merge; feat/imaging-wave-a merged into local master. The report's open rows stay with their owners (inherited reds, gate 1 against origin/master, HEIC phone files)

## What reading found

- The host has 18 GB of RAM and 20 cores; each `tools/test.sh` run caps itself at 6 GB, and two overlapping core builds or suites already trip earlyoom, so the four epics cannot run in parallel here.
- A dforge auto run is one per checkout, never pushes and never merges, and stops at a usage limit or three sessions past plan.
- The AVIF and HEIC plans shared a HEIF layer through an early merge into `master`, which an auto run cannot make; built in order on one branch, HEIC finds the layer already there. Both plans carry the owner's amendment (`**Amended:**` lines) and `docs/dforge/records/2026-12-16-heif-shared-layer-rulings.md` ruling 20.

## Design decisions

- D1: One branch, `feat/imaging-wave-a`, in the home worktree `/root/repositories/darkraise-framework-imaging`, cut from `master` at `8edf3bb4b`. The branch is linear, so the owner can merge it into `master` at any epic boundary.
- D2: A phase here is the epic plan's phase of the same name, built exactly as that plan writes it: its Delivers, Changes, steps and Check apply, and its decisions, rules and Log are that plan's. The session marks the phase heading in both plans (`(building from <sha7>)`, then `(done)` in the phase's commit) and logs build decisions in the epic plan's Log.
- D3: An epic's Verify phase runs dforge:verifying on that epic plan and writes its `<epic>.verify.md`. Gates its plan sends to CI are reported as left to CI. The run goes on to the next epic when the report is written; a report's open gaps go to the owner in that report, not into the next epic. An epic report's `**Plan:**` line names its epic plan alone, never this one, because the cockpit takes a report that names this plan for this plan's own.
- D4: The run pushes nothing and merges nothing. The owner pushes the wave branch for CI push runs and nightlies and merges finished epics into `master`, or asks a session to with `ALLOW_PUSH=1`.
- D5: One handoff note for the run, `docs/dforge/plans/2026-12-16-imaging-wave-a.handoff.md`, naming the epic plan and phase in hand.
- D6: After phase 51, the run's last session runs dforge:verifying on this plan and writes `docs/dforge/plans/2026-12-16-imaging-wave-a.verify.md`: Acceptance A1 and A2 checked, its Gates rows taken from the four epic reports, no long gate run again.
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

### Phase 13: HEIC phase 1 — Corpus, vectors and tools (done)
Delivers: as `2026-12-16-heic-decode.md` phase 1 · Changes: as that phase
- Build `docs/dforge/plans/2026-12-16-heic-decode.md` phase 1 as written there (D2).
- Check: that phase's Check.

### Phase 14: HEIC phase 2 — Bitstream and parameter sets (done)
Delivers: as `2026-12-16-heic-decode.md` phase 2 · Changes: as that phase
- Build `docs/dforge/plans/2026-12-16-heic-decode.md` phase 2 as written there (D2).
- Check: that phase's Check.

### Phase 15: HEIC phase 3 — Transforms and intra prediction (done)
Delivers: as `2026-12-16-heic-decode.md` phase 3 · Changes: as that phase
- Build `docs/dforge/plans/2026-12-16-heic-decode.md` phase 3 as written there (D2).
- Check: that phase's Check.

### Phase 16: HEIC phase 4a — CABAC engine and binarizations (done)
Delivers: as `2026-12-16-heic-decode.md` phase 4a · Changes: as that phase
- Build `docs/dforge/plans/2026-12-16-heic-decode.md` phase 4a as written there (D2).
- Check: that phase's Check.

### Phase 17: HEIC phase 4b — Coding-tree syntax and reconstruction (done)
Delivers: as `2026-12-16-heic-decode.md` phase 4b · Changes: as that phase
- Build `docs/dforge/plans/2026-12-16-heic-decode.md` phase 4b as written there (D2).
- Check: that phase's Check.

### Phase 18: HEIC phase 5 — Deblocking and SAO (done)
Delivers: as `2026-12-16-heic-decode.md` phase 5 · Changes: as that phase
- Build `docs/dforge/plans/2026-12-16-heic-decode.md` phase 5 as written there (D2).
- Check: that phase's Check.

### Phase 19: HEIC phase 6 — Picture structure and the conformance sets (done)
Delivers: as `2026-12-16-heic-decode.md` phase 6 · Changes: as that phase
- Build `docs/dforge/plans/2026-12-16-heic-decode.md` phase 6 as written there (D2).
- Check: that phase's Check.

### Phase 20: HEIC phase 7 — The HEIC codec (after AVIF phase 3, on the wave branch) (done)
Delivers: as `2026-12-16-heic-decode.md` phase 7 · Changes: as that phase
- Build `docs/dforge/plans/2026-12-16-heic-decode.md` phase 7 as written there (D2).
- Check: that phase's Check.

### Phase 21: HEIC phase 8 — SIMD and NativeAOT (done)
Delivers: as `2026-12-16-heic-decode.md` phase 8 · Changes: as that phase
- Build `docs/dforge/plans/2026-12-16-heic-decode.md` phase 8 as written there (D2).
- Check: that phase's Check.

### Phase 22: HEIC phase 9 — Untrusted input, fuzz, documentation (done)
Delivers: as `2026-12-16-heic-decode.md` phase 9 · Changes: as that phase
- Build `docs/dforge/plans/2026-12-16-heic-decode.md` phase 9 as written there (D2).
- Check: that phase's Check.

### Phase 23: HEIC Verify (done)
Delivers: asked 2 for `2026-12-16-heic-decode.md` · Changes: `docs/dforge/plans/2026-12-16-heic-decode.verify.md`
- dforge:verifying on `docs/dforge/plans/2026-12-16-heic-decode.md` (D3).
- Check: the report exists and gives every asked item of that plan a row.

### Phase 24: JPEG XL phase 1 — Corpus and references (done)
Delivers: as `2026-12-16-jpeg-xl-decode.md` phase 1 · Changes: as that phase
- Build `docs/dforge/plans/2026-12-16-jpeg-xl-decode.md` phase 1 as written there (D2).
- Check: that phase's Check.

### Phase 25: JPEG XL phase 2 — Move the shared readers, clamp LZ77, libjxl notices (done)
Delivers: as `2026-12-16-jpeg-xl-decode.md` phase 2 · Changes: as that phase
- Build `docs/dforge/plans/2026-12-16-jpeg-xl-decode.md` phase 2 as written there (D2).
- Check: that phase's Check.

### Phase 26: JPEG XL phase 3 — Codec, headers, frame headers, Identify (done)
Delivers: as `2026-12-16-jpeg-xl-decode.md` phase 3 · Changes: as that phase
- Build `docs/dforge/plans/2026-12-16-jpeg-xl-decode.md` phase 3 as written there (D2).
- Check: that phase's Check.

### Phase 27: JPEG XL phase 4 — Modular core (done)
Delivers: as `2026-12-16-jpeg-xl-decode.md` phase 4 · Changes: as that phase
- Build `docs/dforge/plans/2026-12-16-jpeg-xl-decode.md` phase 4 as written there (D2).
- Check: that phase's Check.

### Phase 28: JPEG XL phase 5 — Modular transforms and channels (done)
Delivers: as `2026-12-16-jpeg-xl-decode.md` phase 5 · Changes: as that phase
- Build `docs/dforge/plans/2026-12-16-jpeg-xl-decode.md` phase 5 as written there (D2).
- Check: that phase's Check.

### Phase 29: JPEG XL phase 6 — VarDCT core (done)
Delivers: as `2026-12-16-jpeg-xl-decode.md` phase 6 · Changes: as that phase
- Build `docs/dforge/plans/2026-12-16-jpeg-xl-decode.md` phase 6 as written there (D2).
- Check: that phase's Check.

### Phase 30: JPEG XL phase 7 — Restoration filters, passes, LF frames (done)
Delivers: as `2026-12-16-jpeg-xl-decode.md` phase 7 · Changes: as that phase
- Build `docs/dforge/plans/2026-12-16-jpeg-xl-decode.md` phase 7 as written there (D2).
- Check: that phase's Check.

### Phase 31: JPEG XL phase 8 — Colour output and HDR (done)
Delivers: as `2026-12-16-jpeg-xl-decode.md` phase 8 · Changes: as that phase
- Build `docs/dforge/plans/2026-12-16-jpeg-xl-decode.md` phase 8 as written there (D2).
- Check: that phase's Check.

### Phase 32: JPEG XL phase 9 — Patches, splines, noise, upsampling (done)
Delivers: as `2026-12-16-jpeg-xl-decode.md` phase 9 · Changes: as that phase
- Build `docs/dforge/plans/2026-12-16-jpeg-xl-decode.md` phase 9 as written there (D2).
- Check: that phase's Check.

### Phase 33: JPEG XL phase 10 — Animation, layers, preview (done)
Delivers: as `2026-12-16-jpeg-xl-decode.md` phase 10 · Changes: as that phase
- Build `docs/dforge/plans/2026-12-16-jpeg-xl-decode.md` phase 10 as written there (D2).
- Check: that phase's Check.

### Phase 34: JPEG XL phase 11 — JPEG reconstruction (done)
Delivers: as `2026-12-16-jpeg-xl-decode.md` phase 11 · Changes: as that phase
- Build `docs/dforge/plans/2026-12-16-jpeg-xl-decode.md` phase 11 as written there (D2).
- Check: that phase's Check.

### Phase 35: JPEG XL phase 12 — SIMD kernels (done)
Delivers: as `2026-12-16-jpeg-xl-decode.md` phase 12 · Changes: as that phase
- Build `docs/dforge/plans/2026-12-16-jpeg-xl-decode.md` phase 12 as written there (D2).
- Check: that phase's Check.

### Phase 36: JPEG XL phase 13 — Untrusted input, fuzz, documentation (done)
Delivers: as `2026-12-16-jpeg-xl-decode.md` phase 13 · Changes: as that phase
- Build `docs/dforge/plans/2026-12-16-jpeg-xl-decode.md` phase 13 as written there (D2).
- Check: that phase's Check.

### Phase 37: JPEG XL Verify (done)
Delivers: asked 2 for `2026-12-16-jpeg-xl-decode.md` · Changes: `docs/dforge/plans/2026-12-16-jpeg-xl-decode.verify.md`
- dforge:verifying on `docs/dforge/plans/2026-12-16-jpeg-xl-decode.md` (D3).
- Check: the report exists and gives every asked item of that plan a row.

### Phase 38: Shaping phase 1 — Corpora (done)
Delivers: as `2026-12-16-text-shaping.md` phase 1 · Changes: as that phase
- Build `docs/dforge/plans/2026-12-16-text-shaping.md` phase 1 as written there (D2).
- Check: that phase's Check.

### Phase 39: Shaping phase 2 — Unicode data (done)
Delivers: as `2026-12-16-text-shaping.md` phase 2 · Changes: as that phase
- Build `docs/dforge/plans/2026-12-16-text-shaping.md` phase 2 as written there (D2).
- Check: that phase's Check.

### Phase 40: Shaping phase 3 — Bidi (done)
Delivers: as `2026-12-16-text-shaping.md` phase 3 · Changes: as that phase
- Build `docs/dforge/plans/2026-12-16-text-shaping.md` phase 3 as written there (D2).
- Check: that phase's Check.

### Phase 41: Shaping phase 4 — Graphemes, line breaks, script runs (done)
Delivers: as `2026-12-16-text-shaping.md` phase 4 · Changes: as that phase
- Build `docs/dforge/plans/2026-12-16-text-shaping.md` phase 4 as written there (D2).
- Check: that phase's Check.

### Phase 42: Shaping phase 5 — Shaping core (done)
Delivers: as `2026-12-16-text-shaping.md` phase 5 · Changes: as that phase
- Build `docs/dforge/plans/2026-12-16-text-shaping.md` phase 5 as written there (D2).
- Check: that phase's Check.

### Phase 43: Shaping phase 6 — GDEF and GSUB (done)
Delivers: as `2026-12-16-text-shaping.md` phase 6 · Changes: as that phase
- Build `docs/dforge/plans/2026-12-16-text-shaping.md` phase 6 as written there (D2).
- Check: that phase's Check.

### Phase 44: Shaping phase 7 — GPOS (done)
Delivers: as `2026-12-16-text-shaping.md` phase 7 · Changes: as that phase
- Build `docs/dforge/plans/2026-12-16-text-shaping.md` phase 7 as written there (D2).
- Check: that phase's Check.

### Phase 45: Shaping phase 8 — Variations, `kern`, fallbacks, vertical text (done)
Delivers: as `2026-12-16-text-shaping.md` phase 8 · Changes: as that phase
- Build `docs/dforge/plans/2026-12-16-text-shaping.md` phase 8 as written there (D2).
- Check: that phase's Check.

### Phase 46: Shaping phase 9 — Arabic and Hebrew (done)
Delivers: as `2026-12-16-text-shaping.md` phase 9 · Changes: as that phase
- Build `docs/dforge/plans/2026-12-16-text-shaping.md` phase 9 as written there (D2).
- Check: that phase's Check.

### Phase 47: Shaping phase 10 — Indic, Khmer, Myanmar (done)
Delivers: as `2026-12-16-text-shaping.md` phase 10 · Changes: as that phase
- Build `docs/dforge/plans/2026-12-16-text-shaping.md` phase 10 as written there (D2).
- Check: that phase's Check.

### Phase 48: Shaping phase 11 — USE, Thai, Lao, Hangul (done)
Delivers: as `2026-12-16-text-shaping.md` phase 11 · Changes: as that phase
- Build `docs/dforge/plans/2026-12-16-text-shaping.md` phase 11 as written there (D2).
- Check: that phase's Check.

### Phase 49: Shaping phase 12 — Font fallback and lines (done)
Delivers: as `2026-12-16-text-shaping.md` phase 12 · Changes: as that phase
- Build `docs/dforge/plans/2026-12-16-text-shaping.md` phase 12 as written there (D2).
- Check: that phase's Check.

### Phase 50: Shaping phase 13 — Untrusted input, fuzz, documentation (done)
Delivers: as `2026-12-16-text-shaping.md` phase 13 · Changes: as that phase
- Build `docs/dforge/plans/2026-12-16-text-shaping.md` phase 13 as written there (D2).
- Check: that phase's Check.

### Phase 51: Shaping Verify (done)
Delivers: asked 2 for `2026-12-16-text-shaping.md` · Changes: `docs/dforge/plans/2026-12-16-text-shaping.verify.md`
- dforge:verifying on `docs/dforge/plans/2026-12-16-text-shaping.md` (D3).
- Check: the report exists and gives every asked item of that plan a row.

## Sessions

Session 1: 1-18 · Session 2: 19 · Session 3: 19 · Session 4: 20 · Session 5: 20 · Session 6: 21 · Session 7: 21 · Session 8: 22 · Session 9: 22 · Session 10: 23 · Session 11: 24 · Session 12: 24 · Session 13: 25 · Session 14: 25 · Session 15: 26 · Session 16: 26 · Session 17: 27 · Session 18: 27 · Session 19: 28 · Session 20: 28 · Session 21: 29 · Session 22: 29 · Session 23: 30 · Session 24: 30 · Session 25: 31 · Session 26: 31 · Session 27: 32 · Session 28: 32 · Session 29: 33 · Session 30: 33 · Session 31: 34 · Session 32: 34 · Session 33: 35 · Session 34: 35 · Session 35: 36 · Session 36: 36 · Session 37: 37 · Session 38: 38 · Session 39: 38 · Session 40: 39 · Session 41: 39 · Session 42: 40 · Session 43: 40 · Session 44: 41 · Session 45: 41 · Session 46: 42 · Session 47: 42 · Session 48: 43 · Session 49: 43 · Session 50: 44 · Session 51: 44 · Session 52: 45 · Session 53: 45 · Session 54: 46 · Session 55: 46 · Session 56: 47 · Session 57: 47 · Session 58: 48 · Session 59: 48 · Session 60: 49 · Session 61: 49 · Session 62: 50 · Session 63: 50 · Session 64: 51 · Session 65: Verify — session 1 stands for the sessions that built phases 1 to 18 (handoffs 1 to 29). Each later build phase is given two sessions and each epic Verify phase one, so the auto run's session cap (planned plus three) holds the splits a phase may take at a handoff, as its epic plan allows; a phase that ends in one session leaves its second unused. Every session ends with the run's handoff note (D5); the last one is the wave Verify (D6).

## Acceptance

- A1 (asked 1): phases 1 to 51 are marked `(done)` here and in the epic plans, all on `feat/imaging-wave-a` — `git log --oneline master..feat/imaging-wave-a`
- A2 (asked 2): `docs/dforge/plans/2026-12-16-avif-decode.verify.md`, `2026-12-16-heic-decode.verify.md`, `2026-12-16-jpeg-xl-decode.verify.md` and `2026-12-16-text-shaping.verify.md` each give every asked item of their plan a row

## Gates

- Each epic plan's Gates, run in its Verify phase; those its plan leaves to CI are reported as left to CI until the owner pushes the wave branch (D4).
- The wave Verify (D6) runs none of them again: its report copies each epic report's gate results.

## Log

- 2026-12-16: written at the owner's word after the four plans' approval; the four lane worktrees made earlier were removed unused.
- 2026-12-16 · phase 1 · Owner's files: `.superpowers/` (tool run logs, untracked)
- 2026-12-17 · phase 11 · done (11a `a9b34f3c5`, 11b `c824dadfd`..`96249e96c`); its Log lines are in the AVIF plan.
- 2026-12-17 · phase 19 · Owner's files: `.superpowers/` (tool run logs, untracked). `a5debbd26` (the plan reopened and its sessions listed for the auto run) came after handoff 29 and is taken as the run's start.
- 2026-12-17 · phase 19 · done (`be2fd2830`); its Log line is in the HEIC plan.
- 2026-12-17 · phase 20 · Owner's files: `.superpowers/` (tool run logs, untracked). D12's precondition held at the start: `058cf3c03` is an ancestor of HEAD and `HeifLayerContractTests` passed (23).
- 2026-12-18 · phase 20 · split: 7a `50649c89d` (codec, corpus, tests, probe inputs); 7b the serving row and the codec guard; its Log lines are in the HEIC plan.
- 2026-12-18 · phase 20 · Owner's files: `.superpowers/` (tool run logs, untracked).
- 2026-12-18 · phase 20 · done (7a `50649c89d`, 7b in this commit); its Log lines are in the HEIC plan.
- 2026-12-18 · phase 21 · Owner's files: `.superpowers/` (tool run logs, untracked).
- 2026-12-18 · phase 21 · done (this commit); its Log lines are in the HEIC plan.
- 2026-12-18 · phase 22 · Owner's files: `.superpowers/` (tool run logs, untracked).
- 2026-12-18 · phase 22 · done (`e86408317`, `69ef1480a`, `3586faf1e`); its Log lines, owner choice 1 and decision 2's measurement are in the HEIC plan.
- 2026-12-18 · phase 23 · Owner's files: `.superpowers/` (tool run logs, untracked).
- 2026-12-18 · phase 23 · done: `docs/dforge/plans/2026-12-16-heic-decode.verify.md`; review fixes `8c0ebff4b`..`705f692a8`; owner choice 2 (the public-sample nightly set deferred) is in the HEIC plan's Log; the HEIC plan stays open until the owner accepts its report.
- 2026-12-18 · phase 24 · Owner's files: `.superpowers/` (tool run logs, untracked).
- 2026-12-18 · phase 24 · done (this commit and the one before); its Log lines are in the JPEG XL plan.
- 2026-12-18 · phase 25 · Owner's files: `.superpowers/` (tool run logs, untracked).
- 2026-12-18 · phase 25 · done (this commit); its Log lines are in the JPEG XL plan.
- 2026-12-18 · phase 26 · Owner's files: `.superpowers/` (tool run logs, untracked).
- 2026-12-18 · phase 26 · split at the handoff budget: 3a in this commit, 3b next; its Log lines and owner choice 1 are in the JPEG XL plan.
- 2026-12-18 · phase 26 · session 16 · Owner's files: `.superpowers/` (tool run logs, untracked).
- 2026-12-18 · phase 26 · done (this commit and `5e2bdcd8a`); its Log lines are in the JPEG XL plan.
- 2026-12-18 · phase 27 · session 17 · Owner's files: `.superpowers/` (tool run logs, untracked).
- 2026-12-18 · phase 27 · done (this commit); its Log lines are in the JPEG XL plan.
- 2026-12-18 · phase 28 · session 19 · Owner's files: `.superpowers/` (tool run logs, untracked).
- 2026-12-18 · phase 28 · done (this commit and the guard fix before it); its Log lines are in the JPEG XL plan.
- 2026-12-18 · phase 29 · session 21 · Owner's files: `.superpowers/` (tool run logs, untracked).
- 2026-12-18 · phase 29 · session 22 · Owner's files: `.superpowers/` (tool run logs, untracked).
- 2026-12-18 · phase 29 · session 23 · Owner's files: `.superpowers/` (tool run logs, untracked).
- 2026-12-18 · phase 29 · done (this commit): JPEG XL phase 6 is built (its Log: 6c, owner choice 2 on the `vardct` peak limit).
- 2026-12-18 · phase 30 · session 23 · part 7a of JPEG XL phase 7 built (`f94c61615`); the session hands off at the part's end.
- 2026-12-18 · phase 30 · session 24 · Owner's files: `.superpowers/` (tool run logs, untracked).
- 2026-12-18 · phase 30 · session 24 · JPEG XL phase 7 built (7b `70f2b25f2`, 7c this commit) and marked done; owner choice 3 (bike and progressive wait for phase 9's patches) is in the JPEG XL plan's Log.
- 2026-12-18 · phase 31 · session 25 · Owner's files: `.superpowers/` (tool run logs, untracked).
- 2026-12-18 · phase 31 · session 25 · JPEG XL phase 8 split: 8a (XYB in every encoding) committed; 8b (colour YCbCr) next.
- 2026-12-18 · phase 31 · session 25 · JPEG XL phase 8 built (8a `104849717`, 8b this commit) and marked done; owner choice 4 (the colour area's limits) is in the JPEG XL plan's Log. Session 26 is left unused.
- 2026-12-18 · phase 32 · session 27 · Owner's files: `.superpowers/` (tool run logs, untracked).
- 2026-12-18 · phase 32 · session 27 · JPEG XL phase 9 built (`bff399f7e`, `5123a1ec8`, `b60193fd7`, `554b6fd15`, `54a44bc39`) and marked done; owner choice 2 extended to `features` and owner choice 5 (the spot row joins phase 10's check) are in the JPEG XL plan's Log. Session 28 is left unused.
- 2026-12-18 · phase 33 · session 29 · Owner's files: `.superpowers/` (tool run logs, untracked).
- 2026-12-18 · phase 33 · session 29 · JPEG XL phase 10 built (`8a4434a57` and the next commit fix phase 9's spline bounds after a background security review; the phase commit follows) and marked done; its build decisions and owner choice 5's completion are in the JPEG XL plan's Log.
- 2026-12-18 · phase 34 · session 31 · Owner's files: `.superpowers/` (tool run logs, untracked).
- 2026-12-18 · phase 34 · session 31 · JPEG XL phase 11 built (one commit) and marked done; its build decisions are in the JPEG XL plan's Log.
- 2026-12-18 · phase 35 · session 32 · Owner's files: `.superpowers/` (tool run logs, untracked).
- 2026-12-18 · phase 35 · session 32 · `8ab616f72` charges jbrd scan work after a background security review of phase 11; JPEG XL phase 12 built (the next commit) and marked done; its build decisions are in the JPEG XL plan's Log.
- 2026-12-18 · phase 36 · session 35 · Owner's files: `.superpowers/` (tool run logs, untracked).
- 2026-12-18 · phase 36 · session 35 · JPEG XL phase 13 part a committed (`5c97445e5`); owner choice 6 is in the JPEG XL plan's Log; the phase continues in session 36 from handoff 51.
- 2026-12-18 · phase 36 · session 36 · Owner's files: `.superpowers/` (tool run logs, untracked).
- 2026-12-18 · phase 36 · session 36 · JPEG XL phase 13 built (part a `5c97445e5`, part b in this commit and the three before it) and marked done; its build decisions and owner choice 7 (serving holds JPEG XL to 3 frames) are in the JPEG XL plan's Log.
- 2026-12-18 · phase 37 · session 37 · Owner's files: `.superpowers/` (tool run logs, untracked).
- 2026-12-18 · phase 37 · session 37 · JPEG XL Verify begun: review judged (56 findings), the five Highs and one Medium fixed (`a44eede3e`..`7a7edd482`); the Verify continues in the next session from handoff 53, one of the run's three spare sessions.
- 2026-12-18 · phase 37 · session 38 · Owner's files: `.superpowers/` (tool run logs, untracked).
- 2026-12-18 · phase 37 · session 38 · JPEG XL Verify: eight more findings fixed (`bd64c4763`..`d616b936d`), owner choice 8 logged in the JPEG XL plan; the Verify continues from handoff 54.
- 2026-12-18 · phase 37 · session 39 · Owner's files: `.superpowers/` (tool run logs, untracked).
- 2026-12-18 · phase 37 · session 39 · JPEG XL Verify: the last four Mediums fixed (`7047ae3f1`..`9de929375`), the fix diff judged (one new High, N1, to fix), report drafted; the Verify continues from handoff 55 in session 40, phase 38 moving one session later within the run's spare sessions.
- 2026-12-18 · phase 37 · session 40 · Owner's files: `.superpowers/` (tool run logs, untracked).
- 2026-12-18 · phase 37 · session 40 · done: `docs/dforge/plans/2026-12-16-jpeg-xl-decode.verify.md`; review fixes `a44eede3e`..`1076601fe` (N1, the gray LF frame, and N5 found by the judge's confirmations, both fixed; P04-F4, P05-F2 and N4 closed by tests); owner choice 8 (subsampled modular YCbCr built, unreferenced) is in the JPEG XL plan's Log; the JPEG XL plan stays open until the owner accepts its report. Phase 38 starts in the next session.
- 2026-12-18 · phase 38 · session 41 · Owner's files: `.superpowers/` (tool run logs, untracked).
- 2026-12-18 · phase 38 · session 41 · done (this commit): shaping phase 1 built, its Check 461 of 461; owner choice 1 (the floor's `kern` formats) and the shapers with no commit-gate case are in the shaping plan's Log.
- 2026-12-18 · phase 39 · session 42 · Owner's files: `.superpowers/` (tool run logs, untracked).
- 2026-12-18 · phase 39 · session 42 · done (this commit): shaping phase 2 built, its Check passed (the known `ModuleGuardTests` failure apart); its build decisions are in the shaping plan's Log.
- 2026-12-18 · phase 40 · session 43 · Owner's files: `.superpowers/` (tool run logs, untracked).
- 2026-12-18 · phase 40 · session 43 · done (this commit): shaping phase 3 built, its Check 617 of 617; its build decisions are in the shaping plan's Log.
- 2026-12-18 · phase 41 · session 44 · Owner's files: `.superpowers/` (tool run logs, untracked).
- 2026-12-18 · phase 41 · session 44 · done (this commit): shaping phase 4 built, its Check 1,008 of 1,009 (the known `ModuleGuardTests` failure); its build decisions are in the shaping plan's Log.
- 2026-12-18 · phase 42 · session 45 · Owner's files: `.superpowers/` (tool run logs, untracked).
- 2026-12-18 · phase 42 · session 45 · done (this commit): shaping phase 5 built, group `basic` passes (16 rows, 3,710 cases); its build decisions are in the shaping plan's Log.
- 2026-12-18 · phase 43 · session 46 · Owner's files: `.superpowers/` (tool run logs, untracked).
- 2026-12-18 · phase 43 · session 46 · in progress: shaping phase 6's engine committed (sanitizer, GDEF, context engine, every GSUB type, applied in the pipeline); `test "FullyQualifiedName~Shaping"` 541 of 541 with group `basic`; handed off mid-phase past the context budget, as the shaping plan foresaw.
- 2026-12-18 · phase 43 · session 47 · Owner's files: `.superpowers/` (tool run logs, untracked).
- 2026-12-18 · phase 43 · session 47 · done (this commit): shaping phase 6 built, groups `basic` and `gsub` pass (18 rows); Owner choices 2 (a `*` case may hit a cap) and 3 (fonts without outline tables load) are in the shaping plan's Log.
- 2026-12-18 · phase 44 · session 48 · Owner's files: `.superpowers/` (tool run logs, untracked).
- 2026-12-18 · phase 44 · session 48 · done (this commit): shaping phase 7 built, groups `basic`, `gsub` and `gpos` pass (20 rows); its build decisions are in the shaping plan's Log.
- 2026-12-18 · phase 45 · session 49 · Owner's files: `.superpowers/` (tool run logs, untracked).
- 2026-12-18 · phase 45 · session 49 · done (this commit): shaping phase 8 built, groups up to `extended` pass (22 rows); its build decisions are in the shaping plan's Log.
- 2026-12-18 · phase 46 · session 50 · Owner's files: `.superpowers/` (tool run logs, untracked).
- 2026-12-18 · phase 46 · session 50 · done (this commit): shaping phase 9 built, groups up to `arabic` pass (24 rows); its build decisions and two phase 8 findings for phase 13 are in the shaping plan's Log.
- 2026-12-18 · phase 47 · session 51 · Owner's files: `.superpowers/` (tool run logs, untracked).
- 2026-12-18 · phase 47 · session 51 · done (this commit): shaping phase 10 built, groups up to `indic` pass (27 rows); its build decisions, owner choice 4 and a fix of phase 9's Arabic shaper found by a security review are in the shaping plan's Log.
- 2026-12-18 · phase 48 · session 52 · Owner's files: `.superpowers/` (tool run logs, untracked).
- 2026-12-18 · phase 48 · session 52 · done (this commit): shaping phase 11 built, every group passes (30 rows); its build decisions and two phase 10 findings for phase 13 are in the shaping plan's Log.
- 2026-12-18 · phase 49 · session 60 · Owner's files: `.superpowers/` (tool run logs, untracked).
- 2026-12-18 · phase 49 · session 60 · done (this commit): shaping phase 12 built, `FontFallbackTests` and `TextBlockTests` pass (22 tests); its build decisions and a security review's two findings for phase 13 are in the shaping plan's Log.
- 2026-12-18 · phase 50 · session 62 · Owner's files: `.superpowers/` (tool run logs, untracked).
- 2026-12-18 · phase 50 · session 62 · split: 50a (this commit) is shaping phase 13a (bounding and the limits, malformed, cancellation and threading tests); 50b is 13b. Its Log lines are in the shaping plan.
- 2026-12-18 · phase 50 · session 63 · Owner's files: `.superpowers/` (tool run logs, untracked).
- 2026-12-18 · phase 50 · session 63 · done (this commit): shaping phase 13b built: the `text-shaping` and `text-paragraph` fuzz targets with their stores, peak inputs and tests, the README samples and their tests, CLAUDE.md, owner choice 6 (no glyph-count check) and a fix of the fuzz harness acceptance test the JPEG XL, AVIF and HEIC epics left failing; its Check and Log lines are in the shaping plan.
- 2026-12-18 · phase 51 · session 64 · Owner's files: `.superpowers/` (tool run logs, untracked).
- 2026-12-18 · phase 51 · session 64 · Shaping Verify begun: review judged (54 findings), the five Highs and nine Mediums fixed (`d9abfe7eb`..`8c1c45cd2`), the fixes confirmed but for three test gaps; the Verify continues from handoff 72, in one of the run's spare sessions.
- 2026-12-18 · phase 51 · session 64 · Owner's files: `.superpowers/` (tool run logs, untracked), named again by the resuming prompt.
- 2026-12-18 · phase 51 · session 64 · done (this commit): the last three test gaps closed (`8faecb959`, confirmed by the judge) and `2026-12-16-text-shaping.verify.md` written: asked 1-6 and 7a, 7d done and checked, 7b (fuzz campaigns) and 7c (corpus leg, shard time) not verified, on CI; gate 1 fails until `master` is merged (28 commits), the CI gates wait for the owner's push. Next: the wave Verify (D6), session 65.
- 2026-12-18 · Verify · session 65 · Owner's files: `.superpowers/` (tool run logs, untracked).
- 2026-12-18 · Verify · session 65 · done (this commit): `docs/dforge/plans/2026-12-16-imaging-wave-a.verify.md`; A1 (51 of 51 phases, every epic phase `(done)`) and A2 (every asked item of the four plans has a row) checked; gate rows copied from the four epic reports, gate 1 failing (28 commits behind `master`); the run's 17 owner choices are in the epic plans' Logs. The plan stays open until the owner accepts the four epic reports and this one.
- 2026-12-19 · landing · owner: the serving encoder table's gap is taken as a blind meter (master `1ab359b24` gave `CodecBuffers` its own large-buffer pool): `LiveBytesMeter` counts that pool too, then the table and the fuzz harness a4 pin are re-measured; neither is lowered to the current readings.
- 2026-12-19 · landing · owner: the tool tests that demand a 3660 s campaign (`test_png_apng_qa_acceptance` A20, `test_image_metadata_acceptance` a29) are lowered to gate 4's 3600 s; campaigns stay at `fuzz_minutes=61`.
- 2026-12-19 · landing · done: the five campaigns at `72d37991d` taken (`ef3b9e95b`, all clean); `LiveBytesMeter` counts `CodecBuffers`' large store (`b36770391`: png and png-interlaced pass locally, ico and cur now measure 32-37 against 29.5); PNG's metadata inflate grows from the size it asked, not the rented length (`1d9c324dd`: a4's cold and warm figures differed by exactly one 8 MiB step; a4 and the PNG, replay and meter tests pass, 26,616). Campaigns dispatched: jxl-decode and jxl-jbrd at `a07191b48`, png-decode, ico-decode, bmp-decode at `1d9c324dd`; serving waits for the table's re-measure, which voids it. avif-encode's runs record 3447-3518 s because its seed corpus runs before libFuzzer's INITED; the gate sums its two clean runs.
- 2026-12-19 · landing · done: push run `50461145187` at `ab1736aa9` red only on the inherited set (`test (4/4)`: glTF `SimpleMorph` and `Win32UINativeReferenceTests`; `tools`: a17 and the scenes excluded-namespace guard; `aot-framework`), the same jobs red on the data and webview branches; gate 4 met (54 targets); `Test (4/4)` 238 s; the report's gate rows updated. Ready for the owner's merge; gate 1 waits on it (18 local `master` commits, 6 `origin/master` Win32UI commits).
