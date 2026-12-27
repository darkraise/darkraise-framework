# Handoff: imaging wave B

Programme plan: `docs/dforge/plans/2026-12-16-portable-media-stack.md` (waves B to N; decisions 10 to 12 are the owner's of 2026-12-23).

## TIFF

- Merged into local `master` as `6abff4c77` on 2026-12-24, every gate green; the data session was told. Its worktree is removed.
- `master` and tags are pushed by the owner only. `origin/master` holds 85 commits local `master` lacks and lacks 79 of its own (before TIFF); a dry merge conflicts only in `CHANGELOG.md`. The owner was asked whether the main session may merge it in.

## Wave B build (branch `feat/imaging-wave-b`, cut from the TIFF branch at `190f56cae`)

- The home checkout is the build area: five workflows of one script (`wf/build-epic.js` in the scratch folder) write the parts side by side, uncommitted, then review and fix them. Runs: jbig2 `wf_22453913-aec`, dng `wf_dd97b0fc-aa5`, heic-encode `wf_afcd973c-66b`, jpeg2000 `wf_43dbaeb8-2b6`, jxl-encode `wf_4c264c99-8e0`. Resume one with `Workflow({scriptPath, args, resumeFromRunId})`; the args are in its journal folder's launch record and in the epic's part table.
- When an epic's workflow ends: save its result as `reports/<epic>.json` in the scratch folder, commit the epic's own folders (code, tests, corpus, `tools/conformance` files) by explicit path on `feat/imaging-wave-b`, merge that into `feat/imaging-wave-b-int` (worktree `wt/wb`, which also holds the TIFF branch, so the repository's own projects build there without half-written files), and run `wf/integrate-epic.js` there. Integrations edit the same shared lists, so each has a worktree of its own and the main session joins them.
- Ported files carry the five-line header with the owner's attestation (spec section 5, rule 2); `bin/attest.py` adds it. The briefs of the first parts asked for three lines, so run it over every epic before its commit.
- JBIG2: built and committed (`df72c19de`, `a2ea4bfa5`, `f09eac837`); integrated and committed on `feat/imaging-wave-b-int` (`wt/wb`) up to `feat(jbig2): register the JBIG2 codec`. Still to run there: campaigns for jbig2-decode, ccitt-fax, tiff-decode and serving, the bench dispatch `jbig2.*`, the NativeAOT app (232 checks) and gate 17. `EncoderTableTests` fails for animated PNG and WebP on this host only; CI passed them on `6f8ab5c43`.
- HEIC encode: built and committed (`ee165f96d`, `ec0e99ff7`, `ed67a8c66`); integrated and committed in `wt/heic` (branch `feat/imaging-int-heic`), 13 low findings fixed. Still to run after the join: NativeAOT (17 checks more), the first campaign of heic-encode and new ones for heic-decode, hevc-stream, avif-decode, avif-encode and serving, `references=heic-encode:verify`, the bench dispatch `heic.*` (A9, bar 2.0), and CI's serving-memory job, which judges `EncoderTableTests` (five rows of other codecs fail on the dev host, with and without HEIC).
- DNG: built and committed (`aaa7b08ab`, `55fb900f0`, `07ba3fd5e`); integrated and committed in `wt/dng` (branch `feat/imaging-int-dng`, three commits after `7939dbc37`). Still to run after the join: NativeAOT (5 checks more), short fuzz runs and campaigns for raw-dng and raw-lossless-jpeg, `corpus=true`, and the bench dispatch `raw.dng-ahd`.
- JPEG 2000: built and committed (`f955ab5a7`, `9e3b5ec68`, `a1fa2225c`); integrated and committed in `wt/j2k` (branch `feat/imaging-int-jpeg2000`, `110daa3cf` to `fa57e4d58`), 27 findings fixed. Still to run after the join: NativeAOT (14 checks more), the first campaign of jpeg2000-decode and a new one of serving, the bench dispatch `jpeg2000.*`.
- JPEG XL encode: built and committed (`373c26207`, `896689137`, `8ca96b39b`; 2,120 tests in Release); integration run `wf_e483da6d-64a` in `wt/jxl` (branch `feat/imaging-int-jxl`).
- `7807076b3` adds the DNG corpus rows in JPEG XL that the first DNG commit left out.
- `wt/heic`, `wt/dng` and `wt/j2k` hold the TIFF branch and one epic each, cherry-picked. When an integration ends, commit it there as its own commits and cherry-pick only those onto `feat/imaging-wave-b-int`; expect conflicts in the count of AOT checks, the default codec lists, `register.json` and `rows.json`.
- After the last: whole builds, warnings, NativeAOT check app, focused suites, then "Exit of every wave".

## Wave C design (started 2026-12-24)

- `wf/design-epic.js` in the scratch folder designs one epic (architect, critic, corrections): vendor raw, done (briefs `vendor-raw-*.md`, origin sources in `ref/raw-vendor`, open points in `reports/vendor-raw-design.json`; plan in `docs/dforge/work/2026-12-24-0100-vendor-raw`), codec hardening with the engine's export rows, done (plan in `docs/dforge/work/2026-12-24-0110-codec-hardening`: nine parts side by side and an integration, briefs `codec-hardening-*.md` in the scratch folder; its result `reports/codec-hardening-design.json` lists what is still unproved; the void campaigns are counted again on the joined branch). The vector canvas is designed after them.
- Building starts when wave B's integrations are joined on `feat/imaging-wave-b-int`.

- Wave C lives on `feat/imaging-wave-c` in the home worktree, cut from `feat/imaging-wave-b` on 2026-12-24. Vendor raw's part `shared` starts when DNG's integration is joined. The CDDL files (`Formats/Raw/LibRaw`) stay in commits of their own (decision 16 was answered yes on 2026-12-25).

## Tools

Scratch folder: `/var/tmp/claude/claude-0/s/342469330342/scratchpad`. `bin/dn.sh light|big|heavy` wraps every heavy command (three at 1 GB, or one alone at 3 or 6 GB; exit 137 is the cap), `bin/guard.sh` runs in the background and kills this session's stray processes over 2.5 GB, `bin/wf.py` prints the workflows' agents, `bin/ciwait.sh RUN...` waits for CI runs, `bin/lane.py` and `bin/lane.sh` make small lane projects, `bin/snapshot.sh` their base DLLs, `bin/shardrun.sh` one namespace run of a built suite with a TRX, `bin/trxns.py` its seconds per namespace.
- The join of wave B is `feat/imaging-wave-b-int` in `wt/wb`: TIFF, JBIG2, DNG (`62a5a4517`), then HEIC encode (AOT checks 254, simple bench rows 72). `bin/join3.py` in the scratch folder resolves the list conflicts and adds up counts; `bin/joinbuild.sh` builds and runs the suites a join can break. JPEG 2000 and JPEG XL encode follow when their integrations end, then local `master`.
- Vendor raw: build run `wf_c68ddecc-367` in the home checkout (`feat/imaging-wave-c`), nine parts. `crx` and `libraw` are held back until the owner answers decision 16 (CDDL-1.0 files in the package); answered yes on 2026-12-25, so both parts run now.
- The first push of the join (`5a14b3ab8`) failed on CA1517, and so did the second (`59a13ba1f`, one line of JPEG 2000). Cause: `scenes`, Windows, macOS and the native jobs build with the runner image's .NET 11 SDK (11.0.101), the Linux test jobs with 10.0.405; 10.0.405 does not report these lines, 11.0.101 does (proved 2026-12-25). `bin/strictall.sh TREE NAME` builds a tree with 11.0.101 before a push.

## State on 2026-12-25 (after a usage limit cut all agents off on 2026-12-24)

- The second push run was green but for `scenes`; bench (`jbig2.*`, `raw.dng-ahd`, `heic.*`, `jpeg2000.*`): nine rows, ratios 0.33 to 1.21 against the bar of 2.0; `references=jpeg2000:verify` and `jpeg2000-encode:verify` green.
- JPEG XL encode: integrated in `wt/jxl`, uncommitted, 15 findings fixed; its independent check runs in `wf_3b7d0000-c59`, with the checks of `wt/refs` (the HEIC and DNG reference sets made equal on every machine) and the fixes of three nightly fuzz findings in `wt/nightly` (branch `feat/imaging-int-nightly`): a metadata rewrite that loses its edit, an AV1 request over its cap, a PNM crash that did not repeat.
- Vendor raw: part `shared` is committed (`55387688b`); the eight other parts run in `wf_956723d6-a4b`. `RawSegments` hands compression 9 to `Vc5Decoder`, a stub until part gopro ends: it must refuse with a format exception before anything is pushed.
- Antivirus: ESET deleted three JPEG fuzz inputs on the owner's machine. The wave branch removes the two left and nine more of the shape, `run.py take` leaves the shape out, and a tool test guards it.
- Not started: the five new fuzz campaigns (jbig2-decode, raw-dng, raw-lossless-jpeg, heic-encode, jpeg2000-decode) and the voided ones; they start from the commit that holds every fix above.
- To do for the join: commit `wt/wb`, merge `wt/refs`, `wt/nightly` and `wt/jxl`, `bin/joinbuild.sh`, `bin/strictall.sh`, push, campaigns, `corpus=true`, a nightly on the branch, gates, local `master`.
- The scripts and worktrees stay in `/var/tmp/claude/claude-0/s/342469330342/scratchpad`.

## State on 2026-12-26 (night)

`O` = `/var/tmp/claude/claude-0/s/342469330342/scratchpad` (tools in `O/bin`, worktrees in `O/wt`), `N` = `/var/tmp/claude/claude-0/s/437788158533/scratchpad` (`av/db`: the antivirus database).

- **Owner's rules:** no push and no dispatch until everything is done, then one CI run (2026-12-26). Until then everything is verified on this host, and Windows, macOS and Arm are unproven: say so in every report. Few agents, one review, short outputs. LibRaw's CDDL-1.0 files may be in the package. A full local run counts in the merge gates for GitHub's Linux jobs. The framework moves to .NET 11, not merged without the owner's word.
- **One branch holds everything:** `feat/imaging-codec-hardening` in `O/wt/ch`. It has merged `feat/imaging-wave-b-int` (six codecs), `feat/imaging-wave-c` (camera raw), `feat/ci-lighter-verification` (local gate runs) and all hardening parts A to I. Its plan and results: `docs/dforge/work/2026-12-24-0110-codec-hardening/plan.md`. With part I the epic "engine on managed codecs" is done too, so wave C lacks only the vector canvas, which belongs to wave D's first step.
- **Order now:** the review is done and its seven findings are fixed; all 17 campaigns are clean, scanned and committed (79 targets at the fuzz floor); strict .NET 11 builds were clean at `5a33b2398`, and only tests, tools and documents changed since. Left: `local_run.py run --set push` and `--set sweep` at the last commit (work folders `/var/tmp/lr1` and `/var/tmp/lr2`: a longer path breaks the test platform's sockets; `psql` comes from a container through the tools folder); logs `O/tmp/push.log`, `O/tmp/sweep.log`. The push record counts for the exact commit only, the sweep record until something outside `docs/` and the stored fuzz results changes.
- **Then the one CI run** (push, `windows=true macos=true`, `aot=true`, `bench=true`, scenes) and the merge into local `master`. Windows only until then: the WIC metadata limit's tests and the COM side of `BoundedStream`, `ExportGoldens.json`'s two resized rows (recorded here), the editor's export dialog (its panes are tested here, the dialog and a capture are not).
- **.NET 11:** `feat/net11` (`O/wt/net11`, `f744c8343`) has no known failure left; merge this branch into it, and `doment` and the modder must follow.
- **Open small findings:** `Size_assignments_allocate_nothing` (Win32UI) fails now and then; `Documents/Epub` and `Games/DontStarve/Anim/AnimCorpusIndex.cs` may read a hostile ZIP directory without a limit (unchecked); `tools/data/servers.py` leaves a container behind when it is interrupted while starting one (the data session's file); some RW2, Samsung DNG and FFF files take one metadata edit and refuse most later ones (documented); JPEG XL's lossy decode takes 4.6 times libjxl's time.
- **Waiting for the owner:** whether "one CI run after everything is done" means this branch or the whole programme; push `master`; whether a red nightly part should hold only the branches that touch it (gate 14); whether each codec may merge when its own checks are green; SDK 11 on this host.

## State on 2026-12-27

- **The stack, nothing pushed, each on the one before:** `feat/imaging-codec-hardening`, `feat/imaging-canvas`, `feat/imaging-glyphs`, `feat/imaging-text-backend`, `feat/imaging-svg`, `feat/imaging-pdf`, `feat/imaging-pdf-text`, `feat/imaging-pdf-render`, `feat/imaging-pdf-write`, `feat/imaging-pdf-edit` (the home worktree). Each has a plan with its results under `docs/dforge/work/`.
- **Next:** EPUB polish and FictionBook (R69, R71), then archives and comics (R73) and wave G of the programme plan; hinting last. PDF editing, forms and signatures (R46) are done: `docs/dforge/work/2026-12-27-2300-pdf-edit/plan.md`.
- `N/pyh/bin/python N/pyh.py FOLDER` checks signed files with pyHanko.
- `DARKRAISE_PDF_WRITTEN=N/written` keeps the files the writer's tests make, and `O/skvenv/bin/python N/check.py N/written` checks them with qpdf, poppler and PDFium. The fuzz findings are replayed by `FuzzReplayTests`, not by the tests of a target.
- **Left for the end of the wave:** one seeded campaign each for `font-sfnt`, `font-woff2`, `font-charstrings`, `graphics-canvas`, `graphics-glyphs`, `font-subset`, `svg-draw`, `svg-read`, `pdf-read`, `pdf-draw` and `pdf-signature`, taken with `run.py take`; the strict .NET 11 build; all acceptance tests; the tool tests; `local_run.py` push set and sweep on the last branch.
- `O/pdftext` holds the comparison with PDFium: `run.sh DIR ORACLE` reads a folder's files and compares them with `oa/` (PDFium's files) or `ja/` (`O/ref/pdfjs`, 1,134 files, only for comparison, never committed); `norc.py` compares bookmarks and attachments.
- `O/pdfrender` holds the picture comparison: `go.sh` builds, `run.sh SET` draws a set (`pixel`, `zip`, `js`) and compares it, `side.py SET OUT NAME.PAGE…` puts both pictures side by side, `speed/` and `speed.py` time both programs.
