# Portable media stack — programme plan

**Asked:** 1. Raster codecs for the remaining popular formats: AVIF and HEIC decode and encode, JPEG XL, TIFF, camera raw 2. Fonts and vector: shaping, glyph rasterization, vector canvas, SVG, a portable text backend 3. PDF read, render, write and edit 4. Ebooks, documents and the layout engine 5. OCR 6. Video and audio 7. Hardening and release — all under the owner's 2026-12-14 rescope (codecs and popular formats first, darkcloud adoption deferred, lighter gates, 4-5 parallel lanes, finished work merged before new branches)
**Spec:** docs/dforge/specs/2026-11-24-portable-media-stack-design.md (requirements §6, epic dependencies §8, milestone exit criteria §9)
**Panel:** none for this tracker; each epic plan runs its own panel
**Approved:** 2026-12-16 by the owner, decisions 1-5 as recommended

## What reading the code found (2026-12-16)

- M0 Discovery, M1 Foundations and M2 Web formats and serving are closed (M2 audit 2026-12-15: 123 met, 157 deferred to hardening; the darkcloud epic deferred by the rescope).
- M3, font parsing: verified 2026-12-16, every asked item done and checked, every gate green, merged into local `master` (8127272cb). Its register row still says `open`: stale.
- M8, AVIF encode: built inside the M2 serving pipeline epic. Its register row still says `doing`: stale.
- Local `master` is 172 commits ahead of `origin/master` (43edba72f, 2026-12-15); only the owner pushes it.
- No imaging epic is in flight; the home worktree idles detached at `master`.
- In code: portable decode and encode for JPEG, PNG/APNG, GIF, WebP, BMP, ICO/CUR, TGA, PNM and QOI; AVIF encode only; TIFF only through WIC on Windows; no AVIF, HEIC or JPEG XL decoder. The HEIF and JPEG XL container readers (`HeifMeta`, `IsoTrack`, `JxlContainer`) and the AV1 encoder's tables are reusable.
- M13 already holds 16 carried rows (PNG, WebP and serving findings, WIC caps, format reader caps, documentation leftovers).
- dforge 6.3.0 is installed: roadmaps, registers, `next-step`, `closing-a-milestone` and the 5.x scripts are gone, and the cockpit reads only `docs/dforge/plans`. The imaging roadmap and registers feed no gate script (the start gate reads only the framework-improvement roadmap); `tools/tests/test_media_epic_dependencies.py` ties spec §8 to the parallel-tracks table and stays.

## Design decisions

- D1: This plan replaces `docs/dforge/roadmap.md` and the fifteen milestone registers as the live tracker; those files stay as frozen history with one line pointing here. Why: the cockpit shows only plans, and dforge 6 has no registers.
- D2: Each epic is its own dforge 6 plan in `docs/dforge/plans/` (not `specs/`), shaped like the font parsing plan: Asked, Panel, Approved, phases, sessions, acceptance, gates, Log, and a `<plan>.verify.md` report. An epic is done when its report is clean and it is merged into `master`.
- D3: A milestone closes with one `dforge:verifying` pass over its asked items and one Fable review (rescope point 3), replacing `closing-a-milestone`.
- D4: Gates stay the project's: each epic plan names the gates of `docs/dforge/gates.md` its changed files call for; one-hour fuzz campaigns batch into the nightly; port-and-vector tests instead of bit-exact native references.
- D5: Order is codecs first, then the M3 chain, then camera raw, PDF, documents, OCR, video; the spec §8 dependency table still decides when an epic may start.
- Out of scope: darkcloud adoption epics (deferred by the rescope); H.264, HEVC video and AAC until the licensing ruling.

## Decisions for the owner

Answered 2026-12-16, all as recommended:

1. First wave: AVIF decode, HEIC decode, JPEG XL and Shaping and layout, in parallel.
2. TIFF waits for the JPEG codec only, no longer for the PDF image filters; R21's CCITT G3/G4 is built in the TIFF epic, JBIG2 and JPEG 2000 stay in M4. Spec §8 and the parallel tracks design §4 changed together.
3. HEIC decode needs no licensing ruling; the ruling stays on M11 and M12's H.264, HEVC video and AAC parts.
4. The roadmap and the fifteen milestone registers are frozen, not deleted.
5. The owner pushes `master` before the first wave starts, because harness worktrees start from `origin/master`.

## Phases

### Phase 1: Move the tracker to dforge 6 (done)
Delivers: all asks (tracking) · Changes: this plan, `docs/dforge/roadmap.md`, M3 and M8 registers
- Save this plan; mark M3 row 1 and M8 row 2 done; add a frozen line to the roadmap and each register.
- Drop TIFF's wait on the PDF image filters in spec §8 and the parallel tracks design §4 (decision 2).
- Check: `python3 -m unittest tools.tests.test_media_epic_dependencies` passes.

### Phase 2: Wave A — four lanes (decision 1)
Delivers: asked 1, 2 · Changes: `Imaging/Codecs/Avif`, new `Heic` and `Jxl` codec folders, `Text/Fonts` shaping
- One plan per epic, panel and approval each; built in harness worktrees; merged into `master` one at a time.
- Check: each epic's verification report clean and its push run green.

### Phase 3: Wave B
Delivers: asked 1, 2 · TIFF codec (decision 2), HEIC encode, Vector canvas.

### Phase 4: Close M3 and M8
Delivers: asked 1, 2 · Glyph rasterization, portable text backend and subsetting, SVG renderer; engine text renders on Linux; M3 and M8 close (D3).

### Phase 5: Camera raw (M9)
Delivers: asked 1 · DNG decode, then vendor raw decode.

### Phase 6: PDF (M4, M5)
Delivers: asked 3 · parser and security, image filters, text extraction, renderer, writer, editing and forms (CMS ruling), engine on managed codecs.

### Phase 7: Documents and layout (M6, M7)
Delivers: asked 4.

### Phase 8: OCR, video and audio (M10-M12)
Delivers: asked 5, 6 · licensed parts wait for the ruling.

### Phase 9: Hardening and release (M13, M14)
Delivers: asked 7 · every campaign, budget, notice audit, documentation and the carried rows; tagged release.

## Sessions

Session 1: phase 1 · then each epic runs its own plan's sessions; wave A as four parallel lanes.

## Acceptance

- A1 (asked 1): AVIF, HEIC, JPEG XL, TIFF, DNG and vendor raw each have a clean verification report and pass their conformance corpus.
- A2 (asked 2): text renders on Linux through the portable backend; SVG renders its corpus.
- A3-A6 (asked 3-6): each milestone's exit criteria in spec §9, checked by its close (D3).
- A7 (asked 7): M13's four epics and carried rows closed or ruled; release tagged by the owner.

## Gates

- Per epic: the gates of `docs/dforge/gates.md` its files call for, branch gates locally.
- On CI: push run (gates 5, 15, 16, 13), nightly sweep (gates 4, 6, 10, 14).

## Log

- 2026-12-16, phase 1: M3 register row 1 (font parsing) and M8 row 2 (AVIF encode) marked done; M5 row 3 notes decision 2; a frozen line heads the roadmap and every milestone register. No tool or test reads those files.
- 2026-12-16, phase 1: TIFF's wave stays 2 (the JPEG codec is wave 1), so no downstream wave changes.
- 2026-12-16, phase 2: owner decisions for wave A, all as recommended: JPEG XL splits into decode (with rebuilding recompressed JPEGs from `jbrd`) now and encode with lossless JPEG recompression in a later wave; the AV1 decoder applies film grain by default with an option to skip it; HEIC decode covers Main, Main 10 and Main Still Picture, range extensions later; shaping includes `kern`, leaves AAT for later, uses Unicode 16.0 data. Epic plans: `docs/dforge/plans/2026-12-16-{avif-decode,heic-decode,jpeg-xl-decode,text-shaping}.md`, each reviewed by one Fable reviewer and one Opus judge.
- 2026-12-16, phase 2: the owner approved the four wave A plans with every decision as recommended; HEIC decision 4's phone files are the owner's to supply.
- 2026-12-16, phase 2: at the owner's word wave A runs as one auto run in sequence (AVIF, HEIC, JPEG XL, shaping) on `feat/imaging-wave-a` in the home worktree, wrapper plan `docs/dforge/plans/2026-12-16-imaging-wave-a.md`; the host's 18 GB cannot hold parallel lanes, and the early merge of the HEIF layer is dropped (rulings record, ruling 20).
- 2026-12-16, wave A: the shared HEIF layer (AVIF phase 3, D7) is commit `058cf3c03` on `feat/imaging-wave-a`; HEIC's precondition tests it with `git merge-base --is-ancestor`.
- 2026-12-20, wave A follow-ups: merged into local `master` (not pushed), one branch each: the open items (`feat/imaging-open-items`); M1 JPEG XL total work, each decoded frame's nominal size charged cumulatively against `MaxDecompressedBytes` as APNG and WebP charge it (`feat/imaging-jxl-frame-total`); M2 the read's token reaches the JPEG XL ICC decode (`c7a907158`); M3 docs: the ICC stream's encoded size and code tables count against the metadata cap, owner's choice over a table allowance (`699474f69`); the JPEG XL codec charges ICC, EXIF and XMP together against `MaxMetadataBytes` (`2dfdf8e3a`); M4 the bench `gif` and `simple` natives fall back to the Gentoo mirror of the NetSurf archives (`dc85f474e`). None has had a push run; nightly 50645491842 at `77f03fdbc` was still running when the work closed.
- 2026-12-20, wave A follow-ups still open, closed by the owner to take up other plans: M5 `ServeBudgetTests.AssertCovers` takes the least of five readings, which can pass a small overrun; the M1 bound charges nominal bytes against about 15x that in float planes, and the frame scan could refuse before decoding; nits: `JxlMaTree.NodeBytes` 32 against about 40, the jxl worst-seed bound equals libFuzzer's timeout, `CLAUDE.md` says every CI job has a Summary step, "retains" in `GraphBlockTests` names, mirrors may be pruned; the `data-selection` and `tools` 12-minute CI bounds were hit once each; HEIC phone files wait on the owner.
