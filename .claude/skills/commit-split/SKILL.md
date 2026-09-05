---
name: commit-split
description: Use when the owner says commit, commit current changes, or commit in separation of concern.
disable-model-invocation: true
---

# Commit by concern

One commit is one `type(scope)`. Mixed changes are split; nothing is pushed.

## Steps

1. `git status --short` and `git diff --stat`. Untracked directories are live work: include only what belongs to this task, and ask about anything else.
2. Group hunks by concern. Order: formatting-only and refactors → framework code → tests → demo and showcase → docs and tooling. A file with two concerns is staged in pieces (`git add -p`) or the second concern waits for its own commit.
3. Per commit:
   - `csharpier format` on the staged `.cs` files, re-stage.
   - `git add <explicit paths>`; never `git add -A`.
   - Subject `type(scope): imperative subject`, at most 50 characters, no period; body wrapped at 72 for anything non-obvious. Types: feat, fix, docs, style, refactor, test, chore, perf. Scope is the control or module (`card`, `nodegraph`, `schema`, `tools`).
   - End with the session trailer when the session provides one.
4. Finish with `git log --oneline -<n>` for the commits made and `git status --short` proving the tree is clean or naming what was left out and why.

The `git push` guard hook stays in force: the owner pushes.
