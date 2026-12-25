---
name: next-phase
description: Use when a plan or phase has finished and the owner says start the next phase, commit and continue, execute the plan, or subagent-driven.
disable-model-invocation: true
argument-hint: "[plan path]"
---

# Start the next phase

## Gate: the previous phase is closed

Check all three before touching the next plan; report any that fails and stop there.

- The newest ledger ends with a phase-complete or paused block, and `git status` is clean after committing leftovers by concern (`commit-split` skill).
- `tools/test.sh` on the affected area is green, or the failures are the ones the ledger already lists as accepted.
- The branch is the one the ledger names. Stay on it. Cut a new branch only when the owner named one in this conversation.

## Find the plan

1. If the argument is a path, use it.
2. Otherwise the newest file in `docs/superpowers/plans/` that has no `.superpowers/sdd/<plan-basename>/` workspace yet.
3. If none exists, the phase still needs a plan: read the spec's next phase, run `self-review` on the spec section if it has open questions, then write the plan with superpowers:writing-plans and self-review it. Only then continue.

## Dispatch

Announce in three lines: phase name, plan path, task count. Then execute with superpowers:subagent-driven-development, which is the owner's standing choice for plans in this repo. Carry into every brief the guardrails from "Standing Rules" and "Testing & Build Gotchas" of `CLAUDE.md`, and what `tests/CLAUDE.md` says about the tests a task touches.
