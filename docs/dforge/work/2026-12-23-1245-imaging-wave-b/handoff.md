# Handoff: imaging wave B

Programme plan: `docs/dforge/plans/2026-12-16-portable-media-stack.md` (waves B to N; decisions 10 to 12 are the owner's of 2026-12-23).

## TIFF branch (`feat/imaging-tiff-codec`)

- Pushed at `5f6785150` on 2026-12-23. Runs: push 51258967143, Windows dispatch 51258993015, nightly 51258981403.
- Next, in the order of "Exit of every wave": all three green; take the campaigns (`tools/fuzz/run.py take`) of tiff-decode, ccitt-fax, serving, avif-encode, pnm-decode and every other target `tools/gates/fuzz_floor.py` names, in one commit, with the refreshed TIFF `verify.md`; push; push run and gate 13; gate 14; merge into local `master`; tell the data session, whose nightly waits for the avif-encode and pnm-decode fixes.
- `master` and tags are pushed by the owner only. `origin/master` holds 8 commits local `master` lacks; the owner reconciles them.

## Wave B design

- Workflow `wf_57bde849-c6d` writes per epic a `plan.md` in `docs/dforge/work/`, contracts under `src/Darkraise/Imaging`, corpora and `tools/conformance` files, and part briefs in the scratch folder's `briefs/`. All are untracked on the TIFF branch: do not commit them there, and expect the AOT module guards to fail locally while a new codec folder has no check.
- Then: cut `feat/imaging-wave-b` from the TIFF result, build the parts side by side, review, fix, integrate, CI, merge.

## Tools

Scratch folder: `/var/tmp/claude/claude-0/s/342469330342/scratchpad`. `bin/dn.sh heavy|light` wraps every build and test run (host counts and memory), `bin/lane.py` and `bin/lane.sh` make small lane projects, `bin/snapshot.sh` their base DLLs, `bin/shardrun.sh` one namespace run of a built suite with a TRX, `bin/trxns.py` its seconds per namespace.
