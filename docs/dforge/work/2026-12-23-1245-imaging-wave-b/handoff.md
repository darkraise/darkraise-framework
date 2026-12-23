# Handoff: imaging wave B

Programme plan: `docs/dforge/plans/2026-12-16-portable-media-stack.md` (waves B to N; decisions 10 to 12 are the owner's of 2026-12-23).

## TIFF branch (`feat/imaging-tiff-codec`)

- Pushed at `3f17d59d9` on 2026-12-23. The push run of `190f56cae` was green; the Windows dispatch failed one test (a cut deflate strip WIC accepts) and the nightly 51258981403 failed two jobs (osx-arm64 publish timeout; `av1-frame`'s budget for a narrow frame's plane). All three are fixed in `3f17d59d9`. Runs on it: push 51300041349, and the dispatches 51300039735 and 51300045379 (Windows and the `av1-frame` campaign).
- The TIFF branch is checked out in the temporary worktree `wt/int` of the scratch folder.
- Next, in the order of "Exit of every wave": all three green; take the campaigns (`tools/fuzz/run.py take`) of tiff-decode, ccitt-fax, serving, avif-encode, pnm-decode (nightly 51258981403), av1-frame (its own dispatch) and every other target `tools/gates/fuzz_floor.py` names, in one commit, with the refreshed TIFF `verify.md`; push; push run and gate 13; gate 14; merge into local `master`; tell the data session, whose nightly waits for the avif-encode and pnm-decode fixes.
- `master` and tags are pushed by the owner only. `origin/master` holds 8 commits local `master` lacks; the owner reconciles them.

## Wave B build (branch `feat/imaging-wave-b`, cut from the TIFF branch at `190f56cae`)

- The home checkout is the build area: five workflows of one script (`wf/build-epic.js` in the scratch folder) write the parts side by side, uncommitted, then review and fix them. Runs: jbig2 `wf_22453913-aec`, dng `wf_dd97b0fc-aa5`, heic-encode `wf_afcd973c-66b`, jpeg2000 `wf_43dbaeb8-2b6`, jxl-encode `wf_4c264c99-8e0`. Resume one with `Workflow({scriptPath, args, resumeFromRunId})`; the args are in its journal folder's launch record and in the epic's part table.
- When an epic's workflow ends: read its report, commit the epic's own folders (code, tests, corpus, `tools/conformance` files) by explicit path, then run its integration brief (`briefs/<epic>-integration.md`; for JPEG XL the "integration files" of its plan) in a temporary worktree of this branch, where the repository's own projects build without the half-written files of the other epics. One integration at a time, because all edit the same shared lists.
- After the last: whole builds, warnings, NativeAOT check app, focused suites, then "Exit of every wave".

## Tools

Scratch folder: `/var/tmp/claude/claude-0/s/342469330342/scratchpad`. `bin/dn.sh light|big|heavy` wraps every heavy command (three at 1 GB, or one alone at 3 or 6 GB; exit 137 is the cap), `bin/guard.sh` runs in the background and kills this session's stray processes over 2.5 GB, `bin/wf.py` prints the workflows' agents, `bin/ciwait.sh RUN...` waits for CI runs, `bin/lane.py` and `bin/lane.sh` make small lane projects, `bin/snapshot.sh` their base DLLs, `bin/shardrun.sh` one namespace run of a built suite with a TRX, `bin/trxns.py` its seconds per namespace.
