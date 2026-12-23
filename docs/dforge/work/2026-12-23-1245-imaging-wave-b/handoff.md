# Handoff: imaging wave B

Programme plan: `docs/dforge/plans/2026-12-16-portable-media-stack.md` (waves B to N; decisions 10 to 12 are the owner's of 2026-12-23).

## TIFF branch (`feat/imaging-tiff-codec`)

- Pushed at `6f8ab5c43` on 2026-12-23 with every campaign taken; `fuzz_floor.py` is met for all 61 targets and gates 1, 2, 3, 12 and 13 pass on it. Its Windows evidence is dispatch 51300039735 (only a timing test of the test framework failed). Running: push 51326378238 and the nightly 51326399579.
- The TIFF branch is checked out in the temporary worktree `wt/int` of the scratch folder.
- The push run is green (its `aot-framework` leg needed one rerun). The nightly's `corpus` job lost a download to an outage of entropymine.com: rerun it with `gh run rerun 51326399579 --failed` once the run has ended. Then gate 14, merge into local `master`, tell the data session, whose nightly waits for the avif-encode and pnm-decode fixes; its campaigns (`d72b02914`) came along as a cherry-pick.
- `master` and tags are pushed by the owner only. `origin/master` holds 8 commits local `master` lacks; the owner reconciles them.

## Wave B build (branch `feat/imaging-wave-b`, cut from the TIFF branch at `190f56cae`)

- The home checkout is the build area: five workflows of one script (`wf/build-epic.js` in the scratch folder) write the parts side by side, uncommitted, then review and fix them. Runs: jbig2 `wf_22453913-aec`, dng `wf_dd97b0fc-aa5`, heic-encode `wf_afcd973c-66b`, jpeg2000 `wf_43dbaeb8-2b6`, jxl-encode `wf_4c264c99-8e0`. Resume one with `Workflow({scriptPath, args, resumeFromRunId})`; the args are in its journal folder's launch record and in the epic's part table.
- When an epic's workflow ends: save its result as `reports/<epic>.json` in the scratch folder, commit the epic's own folders (code, tests, corpus, `tools/conformance` files) by explicit path on `feat/imaging-wave-b`, merge that into `feat/imaging-wave-b-int` (worktree `wt/wb`, which also holds the TIFF branch, so the repository's own projects build there without half-written files), and run `wf/integrate-epic.js` there. Integrations edit the same shared lists, so each has a worktree of its own and the main session joins them.
- Ported files carry the five-line header with the owner's attestation (spec section 5, rule 2); `bin/attest.py` adds it. The briefs of the first parts asked for three lines, so run it over every epic before its commit.
- JBIG2: built and committed (`df72c19de`, `a2ea4bfa5`, `f09eac837`); integrated and committed on `feat/imaging-wave-b-int` (`wt/wb`) up to `feat(jbig2): register the JBIG2 codec`. Still to run there: campaigns for jbig2-decode, ccitt-fax, tiff-decode and serving, the bench dispatch `jbig2.*`, the NativeAOT app (232 checks) and gate 17. `EncoderTableTests` fails for animated PNG and WebP on this host only; CI passed them on `6f8ab5c43`.
- HEIC encode: built and committed (`ee165f96d`, `ec0e99ff7`, `ed67a8c66`); integration run `wf_2276127d-b65` in `wt/heic` (branch `feat/imaging-int-heic`).
- DNG: built and committed (`aaa7b08ab`, `55fb900f0`, `07ba3fd5e`); integration run `wf_db1101d2-919` in `wt/dng` (branch `feat/imaging-int-dng`).
- JPEG 2000: built and committed (`f955ab5a7`, `9e3b5ec68`, `a1fa2225c`); its integration runs in `wt/j2k` (branch `feat/imaging-int-jpeg2000`).
- JPEG XL encode: built and committed (`373c26207`, `896689137`, `8ca96b39b`; 2,120 tests in Release); integration run `wf_e483da6d-64a` in `wt/jxl` (branch `feat/imaging-int-jxl`).
- `7807076b3` adds the DNG corpus rows in JPEG XL that the first DNG commit left out.
- `wt/heic`, `wt/dng` and `wt/j2k` hold the TIFF branch and one epic each, cherry-picked. When an integration ends, commit it there as its own commits and cherry-pick only those onto `feat/imaging-wave-b-int`; expect conflicts in the count of AOT checks, the default codec lists, `register.json` and `rows.json`.
- After the last: whole builds, warnings, NativeAOT check app, focused suites, then "Exit of every wave".

## Wave C design (started 2026-12-24)

- `wf/design-epic.js` in the scratch folder designs one epic (architect, critic, corrections): vendor raw, done (briefs `vendor-raw-*.md`, origin sources in `ref/raw-vendor`, open points in `reports/vendor-raw-design.json`; plan in `docs/dforge/work/2026-12-24-0100-vendor-raw`), codec hardening with the engine's export rows, done (plan in `docs/dforge/work/2026-12-24-0110-codec-hardening`: nine parts side by side and an integration, briefs `codec-hardening-*.md` in the scratch folder; its result `reports/codec-hardening-design.json` lists what is still unproved; the void campaigns are counted again on the joined branch). The vector canvas is designed after them.
- Building starts when wave B's integrations are joined on `feat/imaging-wave-b-int`.

- Wave C lives on `feat/imaging-wave-c` in the home worktree, cut from `feat/imaging-wave-b` on 2026-12-24. Vendor raw's part `shared` starts when DNG's integration is joined. The CDDL files (`Formats/Raw/LibRaw`) stay in commits of their own and are not pushed or merged before decision 16 is answered.

## Tools

Scratch folder: `/var/tmp/claude/claude-0/s/342469330342/scratchpad`. `bin/dn.sh light|big|heavy` wraps every heavy command (three at 1 GB, or one alone at 3 or 6 GB; exit 137 is the cap), `bin/guard.sh` runs in the background and kills this session's stray processes over 2.5 GB, `bin/wf.py` prints the workflows' agents, `bin/ciwait.sh RUN...` waits for CI runs, `bin/lane.py` and `bin/lane.sh` make small lane projects, `bin/snapshot.sh` their base DLLs, `bin/shardrun.sh` one namespace run of a built suite with a TRX, `bin/trxns.py` its seconds per namespace.
