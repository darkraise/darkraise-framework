---
name: self-review
description: Use when the owner asks to self-review, review again, or comprehensively review a spec, plan or design document, and before a plan is executed.
argument-hint: "<spec|plan|design path>"
---

# Self-review to convergence

One pass never finds everything; a review is done when a fresh pass finds nothing. Each pass reads the whole document again from the top.

## Each pass

1. Read the document in full.
2. Check every item on the list below and record findings as a numbered list with the line or section.
3. Fix every finding in the document.
4. Start the next pass. Stop when a pass records zero findings, or after four passes (then report what still recurs).

## Checklist

- Every statement about the code is verified by opening the file it refers to: names, signatures, line numbers, baselines, counts. A claim that was not checked is a finding.
- Internal consistency: a term, a number or a decision means the same thing everywhere in the document.
- Spec → plan coverage: every requirement in the spec section maps to a task; every task traces to a requirement.
- Task shape (plans): files touched, exact verification command, expected result, and what the task must not change. A task whose files cannot be listed is split.
- Interfaces between tasks: what a later task consumes is exactly what the earlier task produces.
- Risk called out: HWND in tests, theme propagation, modder relative-reference, and the other gotchas of `CLAUDE.md` and `tests/CLAUDE.md`, wherever a task touches that area.
- Open questions are either answered or listed in one place at the end.

## Independent seat

For a plan that is about to be executed, after convergence dispatch one read-only reviewer (`Agent`, `model: fable`, tools without Edit or Write) with the same checklist and fold its findings in as a final pass.

## Report

Passes run, findings fixed per pass, anything unresolved, and the document path.
