# Handoff: imaging wave B

Programme plan: `docs/dforge/plans/2026-12-16-portable-media-stack.md` (waves B to N; decisions 10 to 12 are the owner's of 2026-12-23).

## TIFF branch (`feat/imaging-tiff-codec`)

- Pushed at `3f17d59d9` on 2026-12-23. The push run of `190f56cae` was green; the Windows dispatch failed one test (a cut deflate strip WIC accepts) and the nightly 51258981403 failed two jobs (osx-arm64 publish timeout; `av1-frame`'s budget for a narrow frame's plane). All three are fixed in `3f17d59d9`. Runs on it: push 51300041349, and the dispatches 51300039735 (Windows), 51300045379 (`av1-frame`), 51305682917 and 51305688086 (`avif-encode` and `avif-decode`, whose first campaigns ended just short of the hour).
- Committed and not pushed: the data session's campaigns (cherry-picked from its branch, `d72b02914`) and ten campaigns of nightly 51258981403; the fuzz tests pass on them.
- The TIFF branch is checked out in the temporary worktree `wt/int` of the scratch folder.
- Next, in the order of "Exit of every wave": all three green; take the three campaigns of the dispatches, check with `tools/gates/fuzz_floor.py`, in one commit, with the refreshed TIFF `verify.md`; push; push run and gate 13; gate 14; merge into local `master`; tell the data session, whose nightly waits for the avif-encode and pnm-decode fixes.
- `master` and tags are pushed by the owner only. `origin/master` holds 8 commits local `master` lacks; the owner reconciles them.

## Wave B build (branch `feat/imaging-wave-b`, cut from the TIFF branch at `190f56cae`)

- The home checkout is the build area: five workflows of one script (`wf/build-epic.js` in the scratch folder) write the parts side by side, uncommitted, then review and fix them. Runs: jbig2 `wf_22453913-aec`, dng `wf_dd97b0fc-aa5`, heic-encode `wf_afcd973c-66b`, jpeg2000 `wf_43dbaeb8-2b6`, jxl-encode `wf_4c264c99-8e0`. Resume one with `Workflow({scriptPath, args, resumeFromRunId})`; the args are in its journal folder's launch record and in the epic's part table.
- When an epic's workflow ends: save its result as `reports/<epic>.json` in the scratch folder, commit the epic's own folders (code, tests, corpus, `tools/conformance` files) by explicit path on `feat/imaging-wave-b`, merge that into `feat/imaging-wave-b-int` (worktree `wt/wb`, which also holds the TIFF branch, so the repository's own projects build there without half-written files), and run `wf/integrate-epic.js` there. One integration at a time, because all edit the same shared lists.
- Ported files carry the five-line header with the owner's attestation (spec section 5, rule 2); `bin/attest.py` adds it. The briefs of the first parts asked for three lines, so run it over every epic before its commit.
- JBIG2: built and committed (`df72c19de`, `a2ea4bfa5`, `f09eac837`); integration run `wf_20725786-69f`.
- After the last: whole builds, warnings, NativeAOT check app, focused suites, then "Exit of every wave".

## Tools

Scratch folder: `/var/tmp/claude/claude-0/s/342469330342/scratchpad`. `bin/dn.sh light|big|heavy` wraps every heavy command (three at 1 GB, or one alone at 3 or 6 GB; exit 137 is the cap), `bin/guard.sh` runs in the background and kills this session's stray processes over 2.5 GB, `bin/wf.py` prints the workflows' agents, `bin/ciwait.sh RUN...` waits for CI runs, `bin/lane.py` and `bin/lane.sh` make small lane projects, `bin/snapshot.sh` their base DLLs, `bin/shardrun.sh` one namespace run of a built suite with a TRX, `bin/trxns.py` its seconds per namespace.
