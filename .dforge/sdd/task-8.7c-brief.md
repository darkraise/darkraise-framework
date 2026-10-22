# Task 8.7c — code-ticket triage execution + roadmap close

Controller triage of the 11 accumulated tickets is DECIDED below. Your job: execute the land-now
items, verify the one open question, and durably record the post-1.0 set. This closes the roadmap.

Branch `feat/win32ui-framework`. Baseline: HEAD when you start (record it — two concurrent agents
are finishing: one owns docs/win32ui's eight NAMED existing files + CHANGELOG, so avoid those; your
new-file additions in docs/win32ui/ are fine). Suite must be green at your baseline.

## Land-now items

### 1. Stale-theme-on-reattach — VERIFY, then fix or pin (the core of this task)

History: NavigationHost caches page trees and Detaches (not disposes) on navigate-away; the old bug
(darkmem, 2026-07-10) was that a re-attached page kept STALE THEME after a theme switch happened
while it was detached. Commit 5301b1c later made the OwnerWindow setter symmetric: attach
(non-null) now calls SyncThemeIfStale — and PropagateVisualMode/PropagateDetach cascade the
subtree. HYPOTHESIS (deliberately unclaimed): the fix incidentally closed the stale-theme bug.

Write the test FIRST (HWND-free — the armed guard throws on real HWNDs; use the established
detached-subtree + ThemeManager patterns, [Collection("ThemeManager")]): build a small tree, attach
to a window-free visual host as the suite does, detach a subtree, switch theme, re-attach, assert
the DESCENDANTS' resolved theme state is fresh (whatever observable the framework exposes —
CurrentBoxStyle/token-derived colors/theme generation). If it is GREEN: the fix is confirmed —
keep the test as the pin, note "closed by 5301b1c" in the commit body. If RED: fix at the root
(likely SyncThemeIfStale not cascading on re-attach the way ReleaseTickRegistration does on
detach), keeping the Popover re-parenting guards green.

### 2. Gallery coverage pin (D1) — land IF the source-scan shape works

The token gallery (samples/.../TokenGalleryDemos.cs) has no suite test pinning coverage because
Darkraise.Tests references only src/. RULING: do NOT add a project reference. Instead a
FILE-CONTENT test (the retired-ratchet idiom): enumerate ThemeTokens' public members via the
SOURCE of ThemeTokens.cs (or an explicit list — NO reflection; AOT discipline holds in tests too
for consistency) and assert each token name appears in TokenGalleryDemos.cs source. Path-resolve
the way LiteralBaselineTests did (check git history for its path-resolution helper). If the shape
turns out brittle (>~an hour of fighting), NAME it deferred instead — do not force it.

### 3. SubmitOnEnter doc comment — land now

text-input.md bans plain-Enter submit for multi-line; the API stays (configuring is legitimate),
but its doc comment's "chat-composer default" framing is wrong. Fix the doc comment to state the
spec mapping (Ctrl+Enter submits in multi-line; SubmitOnEnter opts a single-line-style field into
plain-Enter). Doc-comment-only change; no behavior.

### 4. Animate per-preset duration defaults — land IF genuinely small

Currently one 1s Duration default forces Pulse's demo to override to 2s (its spec cycle). If a
per-preset default (switch on the preset in the ctor/setter, overridable as today) is a small,
zero-risk change: land it with a pin test + remove the demo's now-redundant labelled override
(coordinate: the demo file is NOT owned by the concurrent agents — verify before editing). If it
ripples (Duration set-order semantics, transitions), NAME it deferred with the evidence.

## Post-1.0 set — record durably, do NOT implement

Create `docs/win32ui/post-1.0-backlog.md` (NEW file — no conflict with the docs agent's named
files) listing, with one line of context + origin each: D-7 residue (6 DataGrid keyboard items —
enumerate them from the ledger's 8.4 entry); tick-registration helper (21 register/unregister
copies, state already centralized); CodeDisplay Palette per-paint allocation; ControlRasterizerTests
vacuity (D2D never initializes in the test host — AppIcon/TrayIcon uncovered); IDrawingContext
interface-level image-render check (GUI-harness backlog); the GUI harness backlog items
(cascade deep-open, angleslider focus-halo, swatch hover, popover reopen-during-leave);
TextBox/PasswordInput States-row overflow (feel-pass adjudicates); demo States-row overflow class
generally. Cross-link the GUI harness README where items overlap.

## Guardrails (binding — the standing regime)

- Commits LOCAL-ONLY, never push. Atomic, conventional. csharpier standalone CLI.
- TDD where behavior is claimed; RED evidence in the report; the reviewer reverts-and-reruns.
- NativeAOT (no reflection), [Collection("ThemeManager")] for theme tests, zero real HWNDs
  (armed guard), no unverified mechanism comments.
- THROTTLE LOAD: -m:4 builds; capped runsettings for tests
  (--settings "C:\Users\quang\AppData\Local\Temp\claude\D--Repositories-Personal-darkraise-framework\9e05b346-0d27-496f-9b50-aed50d1ef669\scratchpad\capped.runsettings");
  bounded timeouts; build-server shutdown; zero strays; FOREGROUND verification.
- "Build succeeded" checked explicitly; DRUI020 stays 0 (it is at ERROR now — the build enforces it).

## Report — .superpowers/sdd/task-8.7c-report.md

1. Item 1's verdict WITH the test evidence (green-first = confirmed-fixed, or RED->fix->GREEN).
2. Items 2-4: landed or NAMED-deferred with evidence.
3. The backlog doc's item count.
4. Final suite count; anything the brief got wrong (15 corrections so far).
