# Win32UI Polish Roadmap — Resume Handoff (2026-07-14)

**Read this first if you are picking this work up on a different machine.** It is self-contained on purpose:
much of the load-bearing context previously lived only in machine-local Claude memory and would not have
travelled with a `git push`.

---

## 1. Current state (verified 2026-07-14, not asserted)

| Item | Value |
|---|---|
| Branch | `feat/win32ui-framework` |
| HEAD | `a134eb4` |
| Suite | **6,112 passed / 1 skipped / 0 failed** (6,113 total) — controller-run |
| `csharpier check .` | clean |
| Build | 0 errors |
| DRUI020 analyzer | live at **WARN**, baseline **401** |
| Working tree | clean |
| Pushed? | **YES — `59cb05f` pushed to `origin/feat/win32ui-framework` on 2026-07-15 by the user.** This handoff and the ledger are therefore live on the remote and reachable from a fresh clone. Work after that point is local again until the user pushes: **the standing rule below still holds.** |

The 1 skipped test (`ContainerDisposalTests.RepeatedAttachAndRemove_DoesNotLeakMemory`) is a long-standing
deliberate skip, not a regression.

---

## 2. NON-NEGOTIABLE GUARDRAILS (carry these into every subagent brief)

- **Commits are LOCAL-ONLY. NEVER push.** The user pushes.
- **csharpier is a STANDALONE CLI: `csharpier format` / `csharpier check`. NEVER `dotnet csharpier`** — the
  `dotnet` form silently no-ops and you will believe you formatted when you did not.
- **Core `Darkraise` + `Darkraise.Win32UI` MUST stay NativeAOT-compatible — no reflection.**
- **TEST-HOST GOTCHA: creating a real popup/window HWND crashes the parallel xUnit suite.** Use the HWND-free
  seams (`MarkOpenForTest`, `AttachSubmenuForTest`, other `*ForTest` accessors; drive handlers directly).
- **The build's printed error list can silently omit CS1061-class errors — trust the TEST RUN, not the build
  summary.**
- **MSBuild's terminal logger DOUBLE-EMITS each diagnostic. Divide raw warning counts by 2.** (DRUI020 reads
  802 raw = 401 actual.)
- Current date: **2026-07-14**. Theme tests need `[Collection("ThemeManager")]`.
- **Process hygiene:** bound every test/build run with a timeout; run `dotnet build-server shutdown` afterwards;
  kill any `testhost`/`vstest.console` you spawn. Never blanket-kill `dotnet.exe` (the user may be running their
  own app).
- Environment: intermittent Roslyn/`csc.exe` crashes. Mitigation: `dotnet build-server shutdown`, then retry.

## 2b. Machine-specific paths — RE-VERIFY THESE ON THE NEW MACHINE

- **review-package script** (used to build a review diff for a task reviewer):
  `bash "C:/Users/quang/.claude/plugins/cache/claude-plugins-official/superpowers/6.1.1/skills/subagent-driven-development/scripts/review-package" BASE HEAD`
  The `6.1.1` version segment and the whole plugin-cache path **will differ** on another machine. Locate the
  superpowers plugin cache there before using it.
- **Capture harness** (visual verification; produces 202 PNGs + `manifest.tsv`):
  1. Delete `samples/Darkraise.Win32UIDemo/bin/Debug/net10.0-windows/settings.json` first (a stale persisted
     theme silently poisons the run).
  2. `DRUI_CAPTURE_DIR=<dir> DRUI_CAPTURE_MODES=light,dark dotnet run --project samples/Darkraise.Win32UIDemo/Darkraise.Win32UIDemo.csproj`
  3. Expect **202 PNGs per mode, `manifest.tsv` with zero errors**, clean process exit.
  - `DRUI_CAPTURE_PAGES` = comma list of **0-BASED** page indices — compute them **at capture time**, because
    page order is alphabetical and shifts as pages are added.
  - `DRUI_CAPTURE_PRESETS` is a **STUB** — it only prefixes filenames. It does NOT actually switch preset.
  - **Page captures cannot show open popup HWNDs or focus/hover states.** Anything requiring those is
    unverifiable this way and must be flagged as such, not silently claimed.
- **darkmem** is a centralized MCP memory server. If the VM can reach it, project facts tagged
  `project/darkraise-framework` come along. If it cannot, this document plus the ledger are the fallback.
- **File-based Claude memory** (`.claude/projects/D--Repositories-Personal-darkraise-framework/memory/`) is
  **machine-local and does NOT travel.** Its load-bearing contents are summarised in §7 below.

---

## 3. The two records that matter

1. **`.superpowers/sdd/progress.md`** — THE durable ledger. Every phase decision, adjudication, gate record and
   handoff. **It was `.gitignore`d (`.gitignore:376 = .superpowers/`) and has now been force-added
   (`git add -f`) precisely so it reaches other machines.** It is now tracked; ordinary `git add` works from here.
   Keep appending to it — it is the record, not this file.
2. **`docs/superpowers/plans/2026-07-10-win32ui-polish-roadmap.md`** — the master plan. Also force-added past
   `.gitignore:377 = docs/superpowers/`. Same for the 15 committed design specs in
   `docs/superpowers/specs/`.

**Anything under `.superpowers/` or `docs/superpowers/` needs `git add -f` the first time.** This is the
established repo pattern, not a workaround.

---

## 4. Where the roadmap stands

**Phases 0–7: COMPLETE and gated.** Phase 7 closed 2026-07-14 at `54dacbf` with a fable whole-phase review
returning **READY TO MERGE, zero Critical** (55 commits, suite 5,310 → 6,021).

**Phase 8 (enforcement, sweeps, demo/test completion — the LAST phase) is IN PROGRESS:**

| Task | State |
|---|---|
| 8.1 | done |
| **8.2a** — DRUI020 analyzer at WARN | **done** (`091e646`, `744e8dd`, `f9181a8`). Baseline **401**. |
| **8.3 Wave 0** — host-surface seam | **done** (`89fdb90..a134eb4`, 7 commits). Reviewed, 1 fix round. |
| **8.3 Wave 1a** — host-relative hover/press | **NEXT** |
| 8.3 Wave 1b — focus-visible + keyboard-dead focusables | pending (after 1a) |
| 8.3 Wave 1c — Invalid (`HasError`) + Busy | pending (after 1b) |
| 8.4 | invalidation-hygiene sweep (§M #10/#22/#23/#30/#31 + P2 lists) |
| 8.5 | perf/graphics leftovers (§M #45, #3, #17, #18, #20, #19, #16, #1/#2, #43, #6, #35, #33, #34) |
| 8.6 | demo completion (token-gallery page, keyboard-walk verify, missing variant/state rows) |
| 8.2b | flip DRUI020 to **error** (AFTER the sweeps burn down the 401; fix/exempt the residual, incl. the ~40 constructor-gap class) |
| 8.7 | final verification + roadmap close |

**Ordering is deliberate:** `8.2a analyzer@warn -> 8.3/8.4/8.5 sweeps burn down -> 8.6 demo -> 8.2b flip to error -> 8.7 close`.

---

## 5. DECISIONS AWAITING THE USER — read before dispatching Wave 1

### 5.1 ★ Light-mode `BorderHover == Surface3` collapses the top-of-ladder press

**Controller-verified** at `ThemeManager.cs:559/:563`: the Slate light palette authors
`Surface3 = (203,213,225)` **and** `BorderHover = (203,213,225)` — identical. **11 of 12 palettes do this.**

Consequence: design-system.md §171-172's top-of-ladder rule (when hover is already `Surface3`, press steps to
`BorderHover` used as a fill) **collapses press into hover — there is no press feedback on overlay hosts in
light mode.**

- **Pre-existing**, not introduced by the seam (Button hardcoded that exact pair before Wave 0). Same class as
  the already-fixed "Border == Surface3 in dark" collision.
- **Deliberately NOT fixed:** the fix moves a *palette token*, and the controller had explicitly forbidden
  palette-hex fixes during Wave 0's C1. This needs a human call.
- Pinned by `SurfaceStepVisibilityTests.Light_TopOfLadderPress_CollidesWithHover_KnownPaletteDefect`, which
  asserts **exactly 11** (Neutral excluded). **Fix the palette and that test fails and points straight at the
  exception to remove.**
- **Decide before Wave 1 sweeps overlay controls**, since every converted overlay control inherits the collapse.

### 5.2 Still outstanding, user-owned (do NOT do these autonomously)

- **Pushing.** All commits are local.
- **The Phase 5 manual "feel" pass** — subjective motion/interaction judgement that captures cannot substitute
  for. It now also covers two residual visual checks page captures structurally cannot reach:
  - 7.7 CascadeSelect deep-open / drill-in (geometry harness-verified; pixels not)
  - 7.10 AngleSlider focus-halo margin-clip

---

## 6. The Wave 0 seam — what Wave 1 builds on (do NOT re-invent it)

```
Control.ProvidedSurface   protected internal virtual SurfaceLevel?   Control.cs:322
  overridden by: Window=Base(:14) | Popover=Overlay(:19) [Tooltip/DropdownMenu/HoverCard INHERIT]
                 Drawer=Raised(:17) | ModalDialog=Raised(:29) | Panel maps its Surface(:83) | MenuPopup=Overlay
Control.HostSurface       cached parent-walk to nearest non-null ProvidedSurface; dead-end -> Base   :353
Control.HostSurfaceOverride   the stamp for DETACHED subtrees                                        :333
SurfaceStepping.HoverStepFor / PressStepFor(this ThemeTokens, SurfaceLevel host, SurfaceLevel? restFill = null)
```

**Rung table (as landed):**

| Rung | Levels | Hover | Press |
|---|---|---|---|
| 0 (page) | `None`, `Background`, `Base`, `Header` | `Surface1` | `Surface2` |
| 1 (raised + recessed) | `Raised`, `Surface1`, `Sunken`, `Sidebar` | `Surface2` | `Surface3` |
| 2 (overlay) | `Overlay`, `Surface2` | `Surface3` | `BorderHover` |
| 3 (top) | `Surface3` | `BorderHover` | `BorderHover` (capped) |

`restFill` = `max(host, restFill)` rung — for a control that rests **above** its host (CheckBox rests
`Surface1`; ToggleSwitch rests `SurfaceSunken`).

**Cache:** a generation stamp bumped in **`Parent`'s setter** (structural) + the
`Panel.Surface` / `BackgroundColor` / `HostSurfaceOverride` setters. It stores the **level, not a color**, so
theme changes need no invalidation (colors read live from `Tokens` at paint time).

**The rule, stated once:** hover is **host-relative**. `Surface3` is the **overlay** answer, not the universal
one. **Never hardcode `Tokens.Surface3` for a hover fill** — resolve it.

**Reference conversions:** `Button` and `ToggleSwitch` only. Copy their pattern. **`CheckBox` still carries the
same now-false workaround comment Button's conversion removed** — Wave 1 removes it.

**Detached hosts needing a `HostSurfaceOverride` stamp in Wave 1** (6, enumerated in the seam spec): DataGrid
Cell host, DataGrid Header host, TreeView hosting, CodeDisplay find bar, and 2 inline editors. They set only
`OwnerWindow`, so the parent walk cannot see their real host.

Full rationale: `docs/superpowers/specs/2026-07-14-host-surface-seam-design.md`.

---

## 7. Load-bearing knowledge that lives only in machine-local memory

Reproduced here because the memory directory does not travel.

### Recurring bug classes — check each explicitly in every review

- **(a) Arrange-clobber.** `ContainerControl` `ArrangeFills` every child to (0,0) on every arrange unless the
  parent overrides `PerformLayout`. Manually-positioned children silently snap to the corner. Broke 7.7;
  **invisible to the HWND-free suite.** The `Carousel.PerformLayout` pattern (Carousel.cs:239-265) is the
  reference: re-apply in-flight frame offsets so a resize mid-transition does not snap slides back.
- **(b) Theme-propagation gaps.** Only HWND-owning controls subscribe `ThemeManager.TokensChanged` (via
  `Control.CreateHandleCore`). Any control that **manually hosts a persistent visual-node subtree** must
  override `OnThemeChanged` -> `base.OnThemeChanged()` FIRST -> `ContainerControl.RefreshThemeTree(hostedRoot)`.
  CodeDisplay's find bar and DataGrid both have this now; a 4th manual-hosting site would need it too.
- **(c) Stale/latched state across close -> reopen.** Broke 7.11: a latched flag permanently killed the feature
  for that control instance.
- **(d) Vacuous tests.** A guard test that asserts the wrong thing and passes before the fix. Phase 7 shipped
  one (`Digit_TypedSeparatorChar_AdvancesPendingAmbiguousDigit` asserted only cursor position).
  **Wave 0's C1 is the sharpest instance: a value assertion structurally cannot see *visibility*.**
- **(e) Fabrication-adjacent docs.** **5 caught this roadmap** — comments/specs asserting mechanisms that do not
  exist. **Grep-check every mechanism-citing comment and every claim in a report.**

### Design/theming facts

- Hover fill = one visible step above the **actual** host (design-system.md:73-74 §3.1). Now mechanized —
  see §6.
- **Light-mode `Sunken` is `Lerp(Background, Surface1, 0.75)` and `Sidebar` is `Lerp(Background, Surface1, 0.40)`
  BY CONSTRUCTION** (`SurfaceStyles.cs:41-45`). **12 of 14 built-in token sets take this derived path** (only
  Neutral dark/light author them, matching the formula anyway). So light `Sunken` is *definitionally* nearly
  `Surface1` — never "fix" a ladder problem by tweaking palette hexes; it cannot hold for derived presets.
- Meant-to-be-seen glyphs use `Foreground` / `ForegroundMuted` / `.Base` — **never** `Border`/`Surface*` (they
  vanish on a similar surface). Empty states use an outline.
- `ForegroundSubtle` is deliberately low-contrast (≈3.8:1 dark, ≈2.9:1 light) — below 3:1, so essential
  tertiary text and empty-state glyphs use `ForegroundMuted`, not `ForegroundSubtle`.
- Hit-testing returns the **deepest hit-visible control and does NOT bubble**; display-only children need
  `IsHitTestVisible = false`.
- State props must invalidate **from the setter**; SIZE-affecting props also need `RequestHostLayout`
  (`Invalidate` only repaints).
- `Stack`/`Inline`'s `Wrap` is a **NO-OP** — use `WrapPanel`/`FlowLayout`.
- A vertical `Divider` stretches to available height; inside an auto-height `ScrollViewer` row it blanks the
  page — use a fixed separator `Panel`.

### Workflow facts

- **Parallel agents editing ONE shared file lose each other's updates.** Have each write its own files and wire
  centrally, then verify `count == N`. This is why **Wave 1 runs sequentially** (1a and 1b both touch
  `Button.cs`, `Swap.cs`, `ToggleSwitch.cs`, `Carousel.cs`, and three agents cannot share one git index).
- **Honest concern-flagging by an implementer is load-bearing.** Opus reviews twice found real bugs in exactly
  the corner the implementer flagged as untested — bugs a 6,000-green suite structurally could not see.
  *Also verify the flag's NEIGHBOURS and the METRIC's shape:* Wave 0's implementer flagged `Header` (which
  measures fine); the unflagged `Sunken`/`Sidebar` were the broken ones.
- **Never blind-retry a timed-out `darkmem` write** — that duplicated the Phase-4 milestone once. Search first,
  confirm it did not persist, then re-add.

---

## 8. The SDD cadence used throughout (keep it)

1. Write a **brief/spec** for the task; for architectural items commit the spec to `docs/superpowers/specs/`
   (`git add -f`).
2. Dispatch a **fresh implementer subagent** (use `model: fable` when the task needs stronger reasoning).
3. **Controller verifies independently** — run the suite yourself, grep the claimed file:lines. Do not take
   numbers on report.
4. Dispatch an **opus task-reviewer** for anything load-bearing or architectural. Seed it with what you found.
5. **Fix rounds go to the SAME agent via `SendMessage`** (its context is retained).
6. **Record in the ledger.** Then, at a phase gate, a **fable whole-phase review**.

**Reviews have repeatedly caught bugs the green suite could not see. Do not skip the review on a load-bearing
seam.** Wave 0's review caught a live regression the seam itself introduced.

---

## 9. Immediate next action

**Dispatch 8.3 Wave 1a — host-relative hover/press sweep** (~12 findings: A-10, A-11, A-28, S-9, S-10, DR-36,
ON-18, ON-19's pressed half, SF-19, D-13, C-15), unless §5.1's palette decision changes the overlay recipe
first.

Wave 1a's scope also includes:
- Stamping the 6 detached hosts with `HostSurfaceOverride` (§6).
- Reconciling `OnOverlay` into the seam — it becomes a consumer; **delete `ThemeSwitcher.cs:37`'s manual
  `OnOverlay = true`**, which exists only because the control could not ask its host. The exact recipe is in the
  seam spec.
- Adding CheckBox's base-host hover case (deliberately omitted in Wave 0 so it would not pin today's hardcode)
  expecting `Surface2`, alongside the conversion.
- Removing CheckBox's now-false workaround comment.

**Before dispatching, re-read** `.superpowers/sdd/progress.md` (the full record) and
`docs/superpowers/plans/2026-07-10-win32ui-polish-roadmap.md` task 8.3 (its wording was corrected in `89fdb90`
— the pre-correction text inverted the contract and would spread the defect).
