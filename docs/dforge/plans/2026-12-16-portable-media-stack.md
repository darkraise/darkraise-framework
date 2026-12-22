# Portable media stack — programme plan

**Asked:** 1. Raster codecs for the remaining popular formats: AVIF and HEIC decode and encode, JPEG XL, TIFF, camera raw 2. Fonts and vector: shaping, glyph rasterization, vector canvas, SVG, a portable text backend 3. PDF read, render, write and edit 4. Ebooks, documents and the layout engine 5. OCR 6. Video and audio 7. Hardening and release — all under the owner's 2026-12-14 rescope (codecs and popular formats first, darkcloud adoption deferred, lighter gates, 4-5 parallel lanes (replaced by D6), finished work merged before new branches)
**Spec:** docs/dforge/specs/2026-11-24-portable-media-stack-design.md (requirements §6, epic dependencies §8, milestone exit criteria §9)
**Panel:** none for this tracker; each epic plan runs its own panel
**Approved:** 2026-12-16 by the owner, decisions 1-5 as recommended; revised 2026-12-22 by the owner, decisions 6-8 as recommended and decision 9

## What reading the code found (2026-12-22)

- M0 Discovery, M1 Foundations and M2 Web formats and serving are closed (M2 audit 2026-12-15: 123 met, 157 deferred to hardening; the darkcloud epic deferred by the rescope).
- M3: font parsing (2026-12-16) and shaping and layout (wave A, 2026-12-19) are merged; glyph rasterization, the portable text backend, the vector canvas and the SVG renderer are not started. The only `ITextBackend` under `src/` is `DirectWriteTextBackend` in Win32UI (the tests use a fake one), and `Imaging/Svg` reads an SVG's size without drawing it.
- M8: AVIF encode (built in the M2 serving pipeline epic) and the AVIF, HEIC and JPEG XL decoders (wave A) are merged; HEIC encode and JPEG XL encode are not started.
- In code: portable decode and encode for JPEG, PNG/APNG, GIF, WebP, BMP, ICO/CUR, TGA, PNM, QOI and AVIF; portable decode only for HEIC, JPEG XL and DDS; TIFF only through WIC on Windows (`WicTiffCodec`; core's `Codecs/Tiff` holds only its encoder options), its metadata read and written by the portable metadata module since 2026-12-22.
- Other programmes built parts of later phases. The webview programme (milestone A merged 2026-12-21) built `Css` (syntax, values, selectors, cascade) and `Layout` (block and inline, replaced elements, lists, positioning, scrolling, flex, grid, tables, painting) and hardened the HTML parser: parts of R74, R75 and R76. The asset viewer programme built portable WAV and Vorbis decoding in `Audio`: two of R62's six formats. `Imaging/Vector` (`ScanlineRasterizer`, `StrokeBuilder`, the shape layers) is the engine's existing fill and stroke code, a starting point for R40.
- `origin/master` is `db408f9eb` (pushed 2026-12-21, local time); local `master` is ahead of it; only the owner pushes it.
- The TIFF codec epic is in flight: `docs/dforge/work/2026-12-22-1322-tiff-codec/plan.md` on `feat/imaging-tiff-codec`. This revision and decision 8's RW2 fix are merged into local `master`.
- M13's frozen register holds its four epics (rows 1-4) and 12 carried rows (5-16: PNG, WebP and serving findings, WIC caps, format reader caps, documentation leftovers; row 10 was already done before the move); what came after is under Open items.
- dforge 6.16.0 is installed: roadmaps, registers, `next-step`, `closing-a-milestone` and the 5.x scripts are gone. New work goes in `docs/dforge/work/<YYYY-MM-DD-HHMM>-<name>/` (`plan.md`, `verify.md`, `handoff.md`); a plan already in `docs/dforge/plans/`, this one included, stays there until it closes. The imaging roadmap and registers feed no gate script (the start gate reads only the framework-improvement roadmap); `tools/tests/test_media_epic_dependencies.py` ties spec §8 to the parallel-tracks table and stays.
- The host has 18 GB of RAM and 20 cores; each `tools/test.sh` run caps itself at 6 GB, earlyoom kills overlapping core suites, and the data (`../darkraise-framework-ef`) and webview (`../darkraise-framework-webview`) programmes build and test on the same host. A dforge auto run is one per checkout and never pushes or merges.

## Design decisions

- D1: This plan replaces `docs/dforge/roadmap.md` and the fifteen milestone registers as the live tracker; those files stay as frozen history with one line pointing here. Why: the cockpit shows only plans, and dforge 6 has no registers.
- D2: Each epic is its own dforge plan in a work folder, `docs/dforge/work/<YYYY-MM-DD-HHMM>-<name>/plan.md`, with its `verify.md` report beside it (dforge 6.16; the wave A plans used the old `docs/dforge/plans/` layout and stay there). An epic is done when its report is clean and it is merged into `master`.
- D3: A milestone closes with the gates run from a `feat/**` branch created at `master`'s commit with `GATES_BASE=all` (`docs/dforge/gates.md`; gate 10 applies only there), one `dforge:verifying` pass over its asked items and one Opus review (the rescope's lighter reviews, with decision 7), replacing `closing-a-milestone`. A milestone closes without its darkcloud rows, deferred by the rescope, as M2 did.
- D4: Gates stay the project's: each epic plan names the gates of `docs/dforge/gates.md` its changed files call for; one-hour fuzz campaigns batch into the nightly; port-and-vector tests instead of bit-exact native references.
- D5: Order is codecs first, then the M3 chain, then camera raw, PDF, documents, OCR, video, with one exception: the vector canvas is built second in wave B, ahead of the HEIC and JPEG XL encoders, because glyph rasterization, the SVG renderer and the PDF renderer wait for it (decision 6). The spec §8 dependency table still decides when an epic may start.
- D6: One imaging epic is built at a time, in this worktree, on a `feat/**` branch cut from `master`, and merged into `master` before the next one starts. Why: the host's limits above leave room for one imaging suite beside the data and webview programmes; an auto run cannot merge between lanes; wave A ran this way (ruling 20 of `docs/dforge/records/2026-12-16-heif-shared-layer-rulings.md`). This replaces the rescope's 4-5 parallel lanes until the host changes.
- D7: Work another programme already merged counts toward this plan's asks only after an audit at the start of its phase: the phase's first epic lists each requirement of the spec as met, partly met or not met by the merged code, and plans only the rest.
- Out of scope: darkcloud adoption epics (deferred by the rescope); H.264, HEVC video and AAC until the licensing ruling.

## Decisions for the owner

Answered 2026-12-16, all as recommended:

1. First wave: AVIF decode, HEIC decode, JPEG XL and Shaping and layout, in parallel. Changed later on 2026-12-16 to one sequential auto run in the home worktree, because the host cannot hold parallel lanes (ruling 20, D6).
2. TIFF waits for the JPEG codec only, no longer for the PDF image filters; R21's CCITT G3/G4 is built in the TIFF epic, JBIG2 and JPEG 2000 stay in M4. Spec §8 and the parallel tracks design §4 changed together.
3. HEIC decode needs no licensing ruling; the ruling stays on M11 and M12's H.264, HEVC video and AAC parts.
4. The roadmap and the fifteen milestone registers are frozen, not deleted.
5. The owner pushes `master` before the first wave starts, because harness worktrees start from `origin/master`. Done: pushed at `8edf3bb4b` on 2026-12-16.

Answered 2026-12-22, all as recommended:

6. Wave B runs one epic at a time: TIFF codec, then Vector canvas, then HEIC encode, then JPEG XL encode. TIFF is the most used format still missing and removes the WIC dependency; the vector canvas comes second because glyph rasterization, the SVG renderer and the PDF renderer wait for it. The alternative was the vector canvas first.
7. Milestone reviews and epic plan panels run on Opus instead of Fable, per the owner's CLAUDE.md (Opus 5.5 matched Fable on reviews at lower cost).
8. The metadata-rewrite fuzz crash on a Panasonic RW2 file (Open items) is fixed on its own small branch before wave B starts, rather than inside the TIFF epic.
9. R57: the media stack is a module of the framework, so it ships in one tagged release at the end (phase 9), not in a release per feature milestone; the versions spec §9 names per milestone are not tagged. Answered by the owner, against the option of tagging at each D3 close.

## Phases

### Phase 1: Move the tracker to dforge 6 (done)
Delivers: all asks (tracking) · Changes: this plan, `docs/dforge/roadmap.md`, M3 and M8 registers
- Save this plan; mark M3 row 1 and M8 row 2 done; add a frozen line to the roadmap and each register.
- Drop TIFF's wait on the PDF image filters in spec §8 and the parallel tracks design §4 (decision 2).
- Check: `python3 -m unittest tools.tests.test_media_epic_dependencies` passes.

### Phase 2: Wave A (done)
Delivers: asked 1, 2 · Changes: `Imaging/Codecs/Avif`, `Heif`, `Heic`, `JpegXl`, `Text/Unicode`, `Text/Shaping`
- AVIF decode, HEIC decode, JPEG XL decode and Shaping and layout, one plan each (`docs/dforge/plans/2026-12-16-{avif-decode,heic-decode,jpeg-xl-decode,text-shaping}.md`), built as one sequential auto run on `feat/imaging-wave-a` (wrapper plan `2026-12-16-imaging-wave-a.md`).
- Check: each epic's verification report clean, its push run green; merged into `master` at `e704c9753` (2026-12-19), the follow-ups fast-forwarded onto `master` by 2026-12-20.

Every later phase is built through its epics, one at a time (D6). An epic's check: its plan's `verify.md` has every row done and checked or ruled by the owner, its push run is green, and it is merged into `master`; a milestone's close adds D3's pass.

### Phase 3: Wave B (decision 6)
Delivers: asked 1, 2 · Changes: the metadata rewrite code the RW2 fix touches, `Imaging/Codecs/Tiff`, the canvas module (its plan picks the folder, starting from `Imaging/Vector`), `Imaging/Codecs/Heic`, `Imaging/Codecs/JpegXl`
- First, on its own branch merged before the TIFF epic starts, decision 8's fix for the RW2 crash, checked by the crash input added to the metadata-rewrite target's seeds and replaying clean; and the untaken fuzz campaigns of Open items taken into the ledger, checked by `python3 tools/gates/fuzz_floor.py` printing `fuzz floor: met` (run in the background with its 4500 s budget).
- TIFF codec (R21 with CCITT G3/G4, decision 2): portable decode and encode; the WIC TIFF codec then either sits behind it in `AddWindowsCodecs()` or is skipped there as WIC JPEG and WIC GIF are (the epic's plan decides). A change to `src/Darkraise.Win32UI/` makes it meet gates 13 and 18 and need the `windows=true` dispatch (about an hour) for the WIC TIFF tests, with `tools/ci-capture.sh` for any capture.
- Vector canvas (R40). Gate 17 (asset sweep) applies to `Imaging/Vector/`, and its local manifest does not exist yet: `tools/assets-sweep.sh manifest` comes first.
- HEIC encode (R27): an HEVC intra encoder over the wave A HEIF layer.
- JPEG XL encode (R28's encode half, with lossless JPEG recompression), split from JPEG XL decode in wave A.
- Check: each epic's check above.

### Phase 4: Close M3 and M8
Delivers: asked 1, 2 · Changes: glyph rasterization, the portable text backend and subsetting, the SVG renderer
- First, D7's audit of R36 and R38 against webview's text seam `Layout/Text` (`ITextMeasurer`, `FontFileTextMeasurer`, and the measurer over `TextShaper` its plan slots in behind the same interfaces), so the portable text backend does not build a second one.
- Glyph rasterization (R36, waits for the vector canvas), the portable text backend and subsetting (R38, R39), the SVG renderer (R41).
- Check: each epic's check; the engine's text layers render on Linux through the portable backend; M3 and M8 close (D3) without their darkcloud rows.

### Phase 5: Camera raw (M9)
Delivers: asked 1 · Changes: DNG decode, then vendor raw decode, each through `IRawDecoder`
- DNG decode waits for the TIFF codec; the metadata module already reads CR3 and RAF.
- Check: each epic's check; M9 closes (D3).

### Phase 6: PDF (M4, M5)
Delivers: asked 3 · Changes: parser and security, image filters (JBIG2, JPEG 2000), text extraction, renderer, writer, editing and forms (CMS ruling), engine on managed codecs
- Check: each epic's check; M4 and M5 close (D3).

### Phase 7: Documents and layout (M6, M7)
Delivers: asked 4 · Changes: the M6 and M7 epics of spec §8
- First, D7's audit of R74, R75 and R76 against `Text/Html`, `Css` and `Layout`. An epic that changes those folders starts once the webview plan's milestone B (`feat/webview-scripting`) is merged into `master`.
- Check: each epic's check; M6 and M7 close (D3).

### Phase 8: OCR, video and audio (M10-M12)
Delivers: asked 5, 6 · Changes: the M10, M11 and M12 epics of spec §8
- Audio decode starts with D7's audit of R62 against `Audio` (WAV and Vorbis are portable; MP3 goes only through Media Foundation on Windows). Licensed parts wait for the ruling.
- Check: each epic's check; M10, M11 and M12 close (D3).

### Phase 9: Hardening and release (M13, M14)
Delivers: asked 7 · Changes: every fuzz campaign, the performance budget, the notice audit, documentation, M13's carried rows and the rows of Open items; the single tagged release (decision 9)
- Check: M13 and M14 close (D3); the owner tags the programme's one release.

## Sessions

Session 1: phase 1 · Session 2: phase 2 — every later phase is built through its epics' own plans and sessions (D2, D6); this tracker is updated when an epic merges and is never auto-run.

## Acceptance

- A1 (asked 1): AVIF, HEIC and JPEG XL decode and encode, TIFF, DNG and vendor raw each have a clean verification report and pass their conformance corpus.
- A2 (asked 2): text renders on Linux through the portable backend; SVG renders its corpus.
- A3-A6 (asked 3-6): each milestone's exit criteria in spec §9 apart from its darkcloud rows and its release version (decision 9), checked by its close (D3); D7's audits say which requirements other programmes already met.
- A7 (asked 7): M13's four epics, its carried rows and every row of Open items closed or ruled; release tagged by the owner.

## Gates

- Per epic: the gates of `docs/dforge/gates.md` whose Applies line its changed files meet, branch gates locally. Gates 1, 2, 3, 12 and 14 apply always; gate 7 to every parser or decoder of external input; gate 8 to a new public type; gate 13 (scene budgets) to changes under `src/Darkraise/` outside `Data/` and under `src/Darkraise.Win32UI/`; gate 17 (asset sweep) to changes under `Imaging/Vector/`, `Audio/` or `Imaging/Codecs/Dds/`; gate 18 (visual capture) to changes under `src/Darkraise.Win32UI/` or `samples/Darkraise.Win32UIDemo/` that alter what is drawn.
- Push run: gates 5, 15 and 16; gate 13 is a branch gate that waits with the push run and can dispatch its own scenes run.
- Nightly sweep: gates 4, 6 and 10. Gate 14 holds each merge until the newest `master` nightly succeeded within 36 hours, or one dispatched on the branch at its head did.

## Open items

Carried here from the Log and the 2026-12-22 review; phase 9 closes or rules every row that no earlier epic takes.

- Metadata-rewrite fuzz crash on a Panasonic RW2 file (nightly 50645491842, finding `crash-0496775c01d574cfd9b77b59e8945c8b0838393a`): fixed on `feat/imaging-metadata-rw2` (`9a8ee11e1`, decision 8), merged into local `master` on 2026-12-22 before any push run. Closed when the first push run on `master` is green. Cause: properties read an RW2's own IFDs, but a rewrite put changed entries only in the JpgFromRaw EXIF, so a tag both held read back with its old value (a capture date edit on the committed RW2 sample did too). Repro `metadata-rewrite/repros/crash-477258e89648`.
- Fuzz campaigns: jxl-decode and jxl-jbrd were taken from the 2026-12-21 nightly (run 50765832250, `bbedeb0cd`). metadata-read, metadata-rewrite, xmp, jxl-header and serving hash `src/Darkraise/Imaging/Metadata`, which the RW2 fix changed, so they need a campaign at the new code: the first `master` nightly after the owner pushes the fix (owner, 2026-12-22), taken with `tools/fuzz/run.py take`. Gate 4's floor is not met for them until then.
- `ServeBudgetTests.AssertCovers` takes the least of five readings, which can pass a small overrun (wave A follow-up M5).
- The JPEG XL frame bound charges nominal bytes against about 15 times that in float planes, and the frame scan could refuse before decoding (follow-up M1).
- Nits: `JxlMaTree.NodeBytes` is 32 against about 40; the JPEG XL worst-seed bound equals libFuzzer's timeout; `CLAUDE.md` says every CI job has a Summary step; "retains" in `GraphBlockTests` names; the bench natives' mirrors may be pruned.
- The `data-selection` and `tools` CI jobs each hit their 12-minute bound once.
- HEIC phone files for the HEIC conformance set wait on the owner (HEIC plan decision 4).
- Deferred from wave A with no epic yet: HEIC range extensions (HEIC plan), AAT shaping (shaping plan).
- Waiting on the owner's rulings: the licensing ruling for H.264, HEVC video and AAC (M11, M12; phase 8); the CMS ruling for PDF editing, forms and signatures (M5; phase 6).
- Outside this plan, seen in the review: `publish.yml` failed in its "Core tests" step on the `master` pushes `ca252e5ef` (2026-12-20) and `db408f9eb` (2026-12-21, local time). On `db408f9eb` (run 50663878018) the failures were `AvifCorpusLicenceTests` (`av1-streams`, `avif-decode`), the Don't Starve `AnimCorpusIndexTests` locked-folder test and acceptance A29: the three fixes of `feat/imaging-windows-test-fixes` (`116f59861`), on local `master` and not yet pushed. Closed when a publish run after the owner's next push is green.

## Log

- 2026-12-16, phase 1: M3 register row 1 (font parsing) and M8 row 2 (AVIF encode) marked done; M5 row 3 notes decision 2; a frozen line heads the roadmap and every milestone register. No tool or test reads those files.
- 2026-12-16, phase 1: TIFF's wave stays 2 (the JPEG codec is wave 1), so no downstream wave changes.
- 2026-12-16, phase 2: owner decisions for wave A, all as recommended: JPEG XL splits into decode (with rebuilding recompressed JPEGs from `jbrd`) now and encode with lossless JPEG recompression in a later wave; the AV1 decoder applies film grain by default with an option to skip it; HEIC decode covers Main, Main 10 and Main Still Picture, range extensions later; shaping includes `kern`, leaves AAT for later, uses Unicode 16.0 data. Epic plans: `docs/dforge/plans/2026-12-16-{avif-decode,heic-decode,jpeg-xl-decode,text-shaping}.md`, each reviewed by one Fable reviewer and one Opus judge.
- 2026-12-16, phase 2: the owner approved the four wave A plans with every decision as recommended; HEIC decision 4's phone files are the owner's to supply.
- 2026-12-16, phase 2: at the owner's word wave A runs as one auto run in sequence (AVIF, HEIC, JPEG XL, shaping) on `feat/imaging-wave-a` in the home worktree, wrapper plan `docs/dforge/plans/2026-12-16-imaging-wave-a.md`; the host's 18 GB cannot hold parallel lanes, and the early merge of the HEIF layer is dropped (rulings record, ruling 20).
- 2026-12-16, wave A: the shared HEIF layer (the AVIF plan's phase 3 and its D7) is commit `058cf3c03` on `feat/imaging-wave-a`; HEIC's precondition tests it with `git merge-base --is-ancestor`.
- 2026-12-20, wave A follow-ups: merged into local `master` (not pushed), one branch each: the open items (`feat/imaging-open-items`); M1 JPEG XL total work, each decoded frame's nominal size charged cumulatively against `MaxDecompressedBytes` as APNG and WebP charge it (`feat/imaging-jxl-frame-total`); M2 the read's token reaches the JPEG XL ICC decode (`c7a907158`); M3 docs: the ICC stream's encoded size and code tables count against the metadata cap, owner's choice over a table allowance (`699474f69`); the JPEG XL codec charges ICC, EXIF and XMP together against `MaxMetadataBytes` (`2dfdf8e3a`); M4 the bench `gif` and `simple` natives fall back to the Gentoo mirror of the NetSurf archives (`dc85f474e`). None has had a push run; nightly 50645491842 at `77f03fdbc` was still running when the work closed.
- 2026-12-20, wave A follow-ups still open, closed by the owner to take up other plans: M5 `ServeBudgetTests.AssertCovers` takes the least of five readings, which can pass a small overrun; the M1 bound charges nominal bytes against about 15x that in float planes, and the frame scan could refuse before decoding; nits: `JxlMaTree.NodeBytes` 32 against about 40, the jxl worst-seed bound equals libFuzzer's timeout, `CLAUDE.md` says every CI job has a Summary step, "retains" in `GraphBlockTests` names, mirrors may be pruned; the `data-selection` and `tools` 12-minute CI bounds were hit once each; HEIC phone files wait on the owner.
- 2026-12-21: `master` pushed at `db408f9eb` (the webview static milestone included); its nightly succeeded, `publish.yml` on that push failed in "Core tests". `feat/imaging-windows-test-fixes` merged into local `master` (`116f59861`: AVIF notices read with LF endings, A29's added projects filtered in process, the animation folder-lock probe).
- 2026-12-22: the WIC TIFF metadata plan (`docs/dforge/work/2026-12-21-1153-wic-tiff-metadata`) merged into local `master` (`191b9b773`): WIC TIFF reads and writes its metadata through the portable metadata module, which the TIFF codec epic builds on.
- 2026-12-22, review: the plan reread against the code, dforge 6.16.0 and CI. Phase 2 marked done, decision 5 marked done, the code findings rewritten, D2 moved to work folders, D3 to Opus with darkcloud rows deferred at each close, D6 (one epic at a time) and D7 (audit what other programmes built) added, JPEG XL encode placed in wave B, every later phase given Changes and a Check, phase 7's changes to `Css`, `Layout` and `Text/Html` held until the webview plan's milestone B is merged, spec §9's closing line rewritten to match D3, the gates corrected, and the open items gathered under Open items. The owner answered decisions 6-8 as recommended.
- 2026-12-22, review: one read-only Opus reviewer checked the revision; its 13 findings folded in: M13's carried rows counted as 12, D3 given the `GATES_BASE=all` run, D5's canvas exception, phase 4's audit of R36 and R38, checks for the RW2 fix and the fuzz take, the Windows and asset-sweep needs of wave B, the gates' Applies lines, the owner-blocked rulings and R57 under Open items, and spec §8 noting the JPEG XL split.
- 2026-12-22, decision 9: the owner ruled R57 a single release at the end, since the media stack is a module of the framework; the R57 row left Open items, A3-A6 and phase 9 follow it, and spec §6 carries the ruling under R57.
- 2026-12-22, phase 3: decision 8's RW2 fix built on `feat/imaging-metadata-rw2` (`9a8ee11e1`; tests `Rw2_capture_date_edit_reads_back`, `Rw2_gps_edit_reads_back` and the repro), and the jxl-decode and jxl-jbrd campaigns taken (`bbedeb0cd`); not merged.
- 2026-12-22, phase 3: the owner ruled that the RW2 fix merges into local `master` now, without waiting for a push run, and that the five fuzz targets it voided (metadata-read, metadata-rewrite, xmp, jxl-header, serving) get their campaigns from the first `master` nightly after the owner's next push.
- 2026-12-22, phase 3: the TIFF codec epic's plan (`docs/dforge/work/2026-12-22-1322-tiff-codec/plan.md`) approved by the owner. The portable codec takes TIFF over from WIC on Windows; old-style JPEG (compression 6) is refused, so previews of Canon CR2 and Sony ARW files wait for the camera raw epics; speed is measured once against libtiff. The panel ran on Opus, with one round by Fable at the owner's request.
