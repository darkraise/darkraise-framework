---
name: goal
description: Use when the owner states a goal, feature or change for this repository with /goal.
disable-model-invocation: true
argument-hint: "<what you want>"
---

# Take a goal from statement to approved design

## Steps

1. Restate the goal in one sentence and name the files or modules it touches after a quick look. If the owner referenced files, open them first.
2. Pick the process depth with the owner's list, and say which trigger applied:
   - Spec + plan (superpowers:brainstorming → writing-plans → self-review → next-phase) only if: new project or subsystem; an interface something outside its files depends on changes; the touched files cannot be enumerated after exploring; a load-bearing approach question is open; irreducible risk (security, data loss, migration, concurrency); intricate edge cases; or the owner asked for a spec.
   - Otherwise chat design: superpowers:brainstorming in chat, a short design, the owner's yes, then implement inline with superpowers:test-driven-development.
   - A bug goes to superpowers:systematic-debugging, never to brainstorming.
3. Print the line `Process: <chat-design | spec+plan>, <inline | subagent-driven> — <trigger or "no escalation trigger">` and continue with that skill.
4. The approval gate holds at every depth: present intent, wait for the owner's yes, then build.

## Always in scope for a goal in this repo

- Visual changes end with `tools/capture.sh` evidence (on Linux, `tools/ci-capture.sh` on a pushed `feat/**` branch).
- Control work ends with the `demo-entry` skill.
- Commits are local, by concern (`commit-split`); the owner pushes.
