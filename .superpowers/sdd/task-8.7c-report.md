# Task 8.7c report — code-ticket triage execution + roadmap close

Implementer report, 2026-07-17. Branch `feat/win32ui-framework`, local-only, nothing pushed.

- **Baseline:** d5b6604 (suite verified green there first: **6,363 passed / 1 skipped / 0 failed**, exact).
- **Commit range:** `7ee542a..b9ae666` (4 commits; the concurrent docs agent's ledger commit
  `baab89d` landed between my baseline and my first commit — no file overlap, verified).
- **Final suite:** **6,371 passed / 1 skipped / 0 failed** (= baseline + exactly the 8 new tests).
  Build succeeded, 0 warnings / 0 errors — DRUI020 held at 0 by construction (error severity).
  csharpier check clean on all touched files. Working tree clean; `dotnet build-server shutdown`
  run; no stray processes.

## Item 1 — stale-theme-on-reattach: verdict CONFIRMED CLOSED, but the brief's attribution is wrong (correction #17)

**The bug was not incidentally closed by 5301b1c. It was deliberately fixed — with pins — by
`91f72fa` ("fix(win32ui): reattached trees resync theme via token generation", 2026-07-12, four
days before 5301b1c).** That commit introduced `ThemeManager.Generation`, the `_themeGeneration`
stamp on `Control`, and `SyncThemeIfStale` at the `OwnerWindow` attach seam — exactly the mechanism
the brief attributes to 5301b1c. 5301b1c is the *detach*-side symmetry for a different bug (tick
registration leak); the attach-side theme resync predates it.

**The pin the brief asks me to write already exists, in precisely the requested shape**, shipped in
91f72fa:

- `ThemePropagationTests.DetachedControl_ReattachedAfterThemeSwitch_ResyncsBoxStyle` — detach,
  real `SetTheme`, re-attach, assert `CurrentBoxStyle` resolves the new theme.
- `ThemePropagationTests.DetachedSubtree_ReattachedAfterThemeSwitch_ParentAndChildBothResync` —
  the brief's exact scenario: nested subtree, DESCENDANTS asserted fresh, not just the root.
- `NavigationHostTests.CacheHit_AfterThemeSwitchWhileDetached_RendersNewThemeSurfaces` —
  end-to-end through the real NavigationHost cache-hit path.
- `TabControlSelectionTests.ReactivatedTab_AfterThemeSwitchWhileHidden_ResyncsContentBoxStyle`.

Writing a new test would have duplicated `DetachedSubtree_...` verbatim, so per the
deviate-with-evidence license I verified the existing pins have teeth instead:

1. **GREEN:** the 4 pin classes (ThemePropagation + NavigationHost + TabControlSelection +
   DetachCascade) = 42/42 pass at baseline.
2. **RED (revert-and-rerun):** temporarily neutered the `SyncThemeIfStale()` call in the
   `OwnerWindow` setter → rebuilt → exactly the 4 theme-resync pins fail
   (`DetachedControl_...`, `DetachedSubtree_...`, `CacheHit_...`, `ReactivatedTab_...`).
3. **GREEN:** restored (working tree byte-identical to HEAD, verified via `git diff`) → 42/42 again.

Also verified structurally: 5301b1c did not regress the resync — its `PropagateDetach` cascade
sets descendants' `OwnerWindow = null` (release branch only), and the re-attach path still funnels
every descendant through the setter's non-null branch (`PropagateVisualMode`), which fires
`SyncThemeIfStale` unconditionally (no equality guard). No code change landed for this item; no
change was needed.

## Item 2 — gallery coverage pin (D1): LANDED (`7ee542a`), and it caught a real gap

`TokenGalleryCoverageTests` (new): parses `ThemeTokens.cs` SOURCE for public colour-typed members
(`Color` / `ColorSet` / `Color[]` — properties, expression-bodied members, and the two
colour-returning methods; regex, no reflection), path-resolved via the retired
`LiteralBaselineTests` idiom (`[CallerFilePath]` + walk up to the .slnx), and asserts each name
appears whole-word in `TokenGalleryDemos.cs`. Two reasoned exclusions (`WindowBorderColor` —
window-chrome axis, DWM-rendered; `Background` — legacy member absent from §3.1's canon table),
plus a companion fact that fails when an exclusion goes stale, plus a parse-shape guard (≥25
members) so a silently dead regex can't fake completeness.

**RED evidence:** first run failed naming exactly `ScrimOwnerDim, ScrimModalBackdrop,
ScrimMediaHover, ScrimMediaRest` — the §3.6 scrims minted in 8.2b after the gallery was built; the
gallery's own "every §3 colour token" claim was false. Fixed by adding a "§3.6 Per-role scrims"
gallery section (4 Overlay-specimen rows + the never-unified note), in the free demo file. GREEN
after. The shape was not brittle — no deferral needed.

## Item 3 — SubmitOnEnter doc comment: LANDED (`7b0e632`)

Doc-comment-only. The old comment endorsed SubmitOnEnter=true as the "chat-composer default" —
the mapping text-input.md explicitly bans for multi-line prose (the spec's composer submits with
Ctrl+Enter). Now states the spec mapping: false (default) = Enter newline / Ctrl+Enter submit
(compliant); true = single-line-style plain-Enter submit (Shift+Enter newline), for single-value
fields only; single-line always submits on Enter. Behavior untouched (`EnterSubmits` unchanged).

## Item 4 — Animate per-preset duration defaults: LANDED (`372d7be`) — genuinely small

Nullable backing field; the `Duration` getter derives the default from `Type` live
(`Pulse → 2000ms`, others → `1000ms`, per media-motion.md's preset table), so Type/Duration
assignment order can never matter and an explicit set always wins. `Duration` is consumed only in
`OnFrameTick`; builder path unchanged; no transition/set-order ripple found.

- **RED-first pins** (`AnimateDurationDefaultTests`, 6 tests): per-preset defaults (4 theory rows —
  the Pulse row failed pre-change), explicit-set precedence in both assignment orders,
  Type-change retargeting.
- **Expected downstream:** `Plan6Tests.Animate_Pulse_Opacity_MatchesReferenceRange` ticked 500ms
  assuming the old 1s cycle to reach the opacity trough; updated to 1000ms (the true midpoint of
  the 2000ms cycle) — same intent, same 0.5 assertion.
- **Demo cleanup:** MediaDemos' Pulse override, its apology comments, and the now-unused per-cell
  duration parameter removed (demo file confirmed free of the concurrent agents' scope).

## Post-1.0 backlog doc: `docs/win32ui/post-1.0-backlog.md` (`b9ae666`)

**13 top-level entries (18 granular items counting the six enumerated D-7 sub-items):**
D-7 residue ×6 (enumerated verbatim from the 8.4 deferral list in the progress ledger: plain
Home/End = rows; Space-toggles-checkbox from any column; Enter-commit-down / Tab-commit-right;
WantsTabKey single-stop; header select-all keyboard access; Enter into hosted HeaderContent) ·
tick-registration helper · CodeDisplay Palette per-paint allocation · ControlRasterizerTests
vacuity (AppIcon/TrayIcon uncovered) · IDrawingContext interface-level image check · 4 GUI-harness
checks (cross-linked to `samples/Darkraise.Win32UIGuiVerify/README.md`; noted the popover
reopen-during-leave item is not yet written up in that README) · TextBox/PasswordInput States-row
overflow · the demo States-row overflow class generally · **plus the two controller additions
received mid-task:** Sidebar rail icons 16px vs navigation.md 20px (feel pass) and Carousel arrow
plates vs CL-19 (likely containers.md media exception). One line of context + origin each.

## What the brief got wrong (running count now 17)

**Correction #17 — Item 1's history:** "Commit 5301b1c later made the OwnerWindow setter symmetric:
attach (non-null) now calls SyncThemeIfStale" misattributes the attach-side resync to 5301b1c.
`git log -S SyncThemeIfStale` shows a single introducing commit: 91f72fa (2026-07-12), which
also shipped the four pin tests. 5301b1c (2026-07-16) added only the detach direction (tick
release + `PropagateDetach` cascade). Consequence: the "write the test first" instruction would
have produced a duplicate of an existing green pin; replaced with revert-and-rerun evidence
against the existing pins (RED on mechanism neuter, GREEN restored), which is strictly stronger.

Everything else in the brief checked out, including the docket paths, the LiteralBaselineTests
idiom pointer, and the demo-files-are-free concurrency claim.

## Deferral list

Empty — all four land-now items landed (Item 1 as verified-no-change-needed).
