# What this work leaves for later

## 1. A `windows=true` and a `macos=true` dispatch of one branch cancel each other

- Kind: later
- Why: the concurrency group of `ci.yml` leaves out both inputs, so GitHub takes the second for a repeat of the first. It waits since 2026-12-14 in row 13 of `docs/dforge/registers/2026-11-24-m13-hardening.md`. One run with both inputs works
- Affects: nothing

## 2. The imaging branch has split the same job in another way

- Kind: later
- Why: `origin/feat/imaging-wave-c` (43db34242) has the parts `core` and `rest`, and a step `SQLite engine tests`. Whoever lands second meets a conflict in the job `windows` and in the tests that pin it. The five parts hold everything of `rest`; the SQLite step belongs into `core`, with its line in `test_windows_parts.py`
- Affects: nothing
