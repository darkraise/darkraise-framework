---
name: pause
description: Use when the owner asks to pause, stop after the current tasks, take a break, hand the work to another machine, or says a usage limit is near.
disable-model-invocation: true
argument-hint: "[handoff] [note]"
---

# Pause with a checkpoint

A pause is complete when a fresh session, possibly on another machine, can run `/resume` and continue without asking anything. The ledger is the checkpoint; git carries the code.

## Steps

1. **Stop dispatching.** Let the in-flight task finish (or its subagent return). Start nothing new.
2. **Commit what is done**, by concern, local only (see the `commit-split` skill). The tree must be clean or the dirty remainder must be named in the ledger with the reason it was left.
3. **Checkpoint the ledger** (`.superpowers/sdd/<plan>/progress.md`), appended block:
   ```
   ## PAUSED <YYYY-MM-DD HH:MM> — <branch> @ <short sha>
   Suite: <tools/test.sh summary line>   Build: <errors>
   Next: Task <id> <title> (state: not started | in flight, brief at <path>)
   Open rulings / follow-ups: <bullets or "none">
   Resume with: /resume
   ```
4. **Handoff doc** when the argument says `handoff` or the owner mentions another machine: write `docs/superpowers/handoff/<date>-<topic>.md` in the format of the existing ones (state table, non-negotiable guardrails, per-task status, resume steps). Machine-local memory does not travel; anything a fresh clone needs goes in the doc. If `docs/superpowers/` is git-ignored, add it with `git add -f`.
5. **Stop processes** the session started: `tools/app.sh demo stop`, `tools/app.sh modder stop`, then `pwsh -NoProfile -File tools/orphans.ps1` and report anything still listed.
6. **Print the resume line**: branch, HEAD, next task, the ledger path. Then stop; do not push.
