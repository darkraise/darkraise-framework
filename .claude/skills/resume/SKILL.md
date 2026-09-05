---
name: resume
description: Use when a previous session was cut off by a usage limit, crash, connection drop or an interrupted subagent run, and the owner says retry, resume, "we got interrupted", or "verify tasks status and continue".
---

# Resume interrupted work

The state of an interrupted run is on disk, not in memory. Read it, verify it against git, report it, then continue the same process that was running. Never redo a finished task and never ask "what next" when the ledger answers it.

## Steps

1. **Collect the facts** (all four, in this order):
   - `git status --short`, `git log --oneline -15`, current branch.
   - Newest ledger: `ls -td .superpowers/sdd/*/ | head -1` → `progress.md`, plus `constraints.md` and any `*-report.md` in the same directory.
   - Newest handoff, if any: `docs/superpowers/handoff/`.
   - The plan the ledger names (`docs/superpowers/plans/…`) and its spec.
2. **Classify every task in the plan** against the ledger and git:
   - done: ledger says complete and the commit exists;
   - in flight: a brief or dispatch line exists with no completion entry, or the tree is dirty in that task's files;
   - not started: nothing in the ledger.
3. **Verify before trusting**: `tools/build.sh` on the touched project and `tools/test.sh <area>` for the in-flight task's tests. A dirty tree from a half-finished task is kept, inspected, and either completed or reverted per the brief; it is never committed blind.
4. **Report** in five lines: branch and HEAD, done/in-flight/not-started counts, the in-flight task id and its state, suite result, what happens next.
5. **Continue** with the process the ledger records (subagent-driven-development for a plan, inline otherwise), starting at the in-flight task. Append a `Resumed <date>: …` line to the ledger first.

## When the ledger is missing or contradicts git

Say so, show the contradiction, and ask one question. Do not guess which side is right.
