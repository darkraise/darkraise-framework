# Task 8.6b report — stop the demo teaching spec-banned patterns

**Date:** 2026-07-16 · **Branch:** `feat/win32ui-framework` · **Commit range:** `b54dc82..1438bf0` (4 commits, local only, not pushed)

| Commit | Item |
|---|---|
| `d8a7164` | (1) banned-ellipsis placeholder copy, demo + MultiSelect src default (S-30) |
| `8d7d3c1` | (2) verb-named dialog confirms, ModalDemos + WindowDialogDemos (MS-36) |
| `e40766d` | (3) MediaDemos QrCode QuietZone / Icon sizes / Animate durations |
| `1438bf0` | (4) InputGroup chat composer → Ctrl+Enter submit (demo-side only) |

## 1. Suite counts + DRUI020 (all from "Build succeeded" runs)

| Metric | Baseline `b54dc82` | Final `1438bf0` |
|---|---|---|
| Suite | 6,364 passed / 1 skipped / 0 failed | **6,364 passed / 1 skipped / 0 failed** |
| DRUI020 | 400 (pin) | **800 raw ÷ 2 = 400 — unchanged, at the pin** |

Baseline verified by running the suite myself at `b54dc82` before any edit. Both suite runs used the
capped runsettings; DRUI020 from `dotnet build src/Darkraise.Win32UI/Darkraise.Win32UI.csproj -t:Rebuild -m:4`
("Build succeeded", logger double-emit halved). No test pinned the old MultiSelect default
(`rg 'Select…' tests` → 0 before the change), so no test edits were needed — the suite stayed
green untouched. `dotnet build-server shutdown` run; `tasklist` shows zero stray dotnet/testhost/demo
processes.

## 2. Per item

### Item 1 — banned-ellipsis placeholders (spec: design-system.md §9 :314-316; selection.md :242, :306; text-input.md :58-59; window-shell.md :243)

§9 sanctions … in exactly two cases (opens-a-dialog controls, in-progress status). Placeholder rules
worked from: "names the decision … no ellipsis" (selection.md :242), "names the scope: 'Search
projects', not 'Search…'" (window-shell.md :243), "format examples, sentence case, no terminal
period … never the label or an instruction" (text-input.md :58-59). Replacements (live + snippet
kept in lockstep): selects → "Select a fruit / a month / a country / colors / tags" (":306 gives
'Select tags' verbatim); searches → "Search projects / products / icons"; free-text → noun phrases
naming the expected content ("Release notes", "Commit message", "Additional details", "Short
description", "A short bio", "Message", "Your comment", "Notes"); the generic States tile → the
spec's own canonical "name@example.com". KeyboardDemos' four walkthrough fixtures kept their
descriptive text minus the dots — on that page the placeholder labels the fixture and the
instruction already lives in the section heading and snippet comment.

**Src:** `MultiSelect.cs` `Placeholder` default `"Select…"` → `""`. Deliberate deviation from a
literal "spec-compliant copy" reading: ComboBox (`ComboBox.cs:44`) and the rebuilt CascadeSelect
(`CascadeSelect.cs:54`) — the brief's own reference voice — both default to empty, and a shipped
default literally cannot "name the decision" the consumer's data implies (selection.md :242's
"Select tags" is the canonical copy for the tag use-case, wrong copy for every other Items set).
Render path guards `IsNullOrEmpty` (`MultiSelect.cs:238`), so an empty default paints nothing rather
than wrong copy.

### Item 2 — MS-36 confirm copy (spec: §9 :311-312; modals.md :21, :67-70, :135-136, :307, :394-396, :408-409)

- `ModalDemos.BuildVariantDialog` (was :844): every variant — including Destructive "Delete this
  item?" — got `"OK"`. Now per-variant footers: notices take a single "Got it", Warning keeps
  Cancel + "Continue", Destructive takes "Close". The Destructive example itself became a danger
  notice ("Import failed" + what-to-do-next body) because modals.md :21 bans destructive
  *confirmation* in ModalDialog outright (AlertDialog owns it — and the AlertDialog page already
  models it correctly: "Delete", "Delete workspace", "Delete 3 files"). Snippet block updated to
  match.
- `WindowDialogDemos`: the "Delete item?" + `DialogButtons.OKCancel` destructive confirm (:81)
  → destructive error notice ("Delete failed", locked-by-another-process body), per the MS-36 fix
  sketch ("destructive examples route through the AlertDialog demo") and modals.md :409. The dialog
  titled literally `"OK"` (:91) → "Backup complete"; bare "Confirm" (:94) → "Rebuild search
  index?"; also the adjacent bare "Question" title (same defect class, same section) → "Apply
  update now?" (modals.md :394: "a specific subject and verb per §9").
- The remaining `"OK"` string in the demo is WindowDialogDemos' *trigger* label naming the
  `DialogButtons.OK` preset in the "Button presets" section (siblings: "OK / Cancel", "Yes / No") —
  preset identification, not confirm copy; the presets themselves are spec-sanctioned system-parity
  fallbacks (modals.md :307).

### Item 3 — MediaDemos recipes (spec: media-motion.md :197-198, :253; :38-48; :464-471)

- **QrCode QuietZone**: src default confirmed 4 (`QrCode.cs:75`), spec band "never below 4; offer up
  to 8 for print/export". Demo showed 1/4/10 and advertised `QuietZone = 10` as the recipe. Now two
  tiles (4, 8), recipe `new QrCode { QuietZone = 8 } // never below 4`.
- **Icon sizes**: sanctioned set is Inline 16 / Navigation 20 / Illustrative 32/48
  (media-motion.md :38-48, design-system §8). Demo advertised 16/24/32/48/64 (24 and 64 out of band,
  20 absent). Now 16/20/32/48 in both snippet (role-annotated) and live row.
- **Animate durations**: all four cells overrode Duration (1.2s/1.5s/0.7s/1.2s) against ":471
  Duration is fixed per preset; do not slow presets down for drama". Spin/Bounce/Ping now run as
  shipped; Pulse sets `Duration = TimeSpan.FromSeconds(2)` explicitly, labelled in the snippet as
  its sanctioned 2000ms cycle — see disproof #1 for why "as shipped" alone was not possible.

### Item 4 — InputGroup SubmitOnEnter (verify-first; spec: text-input.md :217, :226, :279)

Verified: the ban is real and demo-relevant. ":217 `Enter` inserts a newline; **`Ctrl+Enter`
submits** — the inverse mapping breaks prose entry and is banned"; ":226 **Don't** make plain
`Enter` submit a multi-line control"; ":279 (InputGroup) `Ctrl+Enter` submits from inside the input
(proxied `Submitted`)". The chat composer set `composer.Input.SubmitOnEnter = true` on the
multi-line `InputGroup.Input` in both the live control and the advertised snippet — exactly the
banned mapping. Removed the override (live + snippet); `Submitted` still fires via the shipped
Ctrl+Enter path (`TextBox.cs:277`, `InputGroup.cs:34`), and the status label now says "Nothing sent
yet — Ctrl+Enter sends." The `SubmitOnEnter` src API is untouched per the controller ruling
(8.7 triage). Zero `SubmitOnEnter` left under `samples/`.

## 3. Ellipsis ledger (U+2026 occurrences, not lines)

| File | Before | After |
|---|---|---|
| TextInputDemos.cs | 25 | 0 |
| SelectionDemos.cs | 17 | 1 |
| BorderDemos.cs | 5 | 5 |
| KeyboardDemos.cs | 4 | 0 |
| ModalDemos.cs | 3 | 0 |
| ContainerDemos.cs | 2 | 2 |
| DataDemos.cs | 2 | 2 |
| CodeEditorDemos.cs | 1 | 1 |
| MediaDemos.cs | 1 | 0 |
| MultiSelect.cs (src) | 1 | 0 |
| **Total** | **61** | **11** |

50 removed: **49** banned demo placeholder occurrences (the sweep counted 48 — TextInputDemos has
25, not 24) + the src default.

**All 11 survivors, each with its justification:**

| Site | Text | Ruling |
|---|---|---|
| DataDemos.cs:1950 | `Text = "Loading modules…"` (live TreeNode, `IsLoading` spinner) | §9 case 2 — in-progress status label |
| DataDemos.cs:1961 | `"Loading…"` (snippet twin of the above) | §9 case 2 |
| CodeEditorDemos.cs:656 | `Shorten` → `s[..33] + "…"` | Programmatic overflow truncation, sanctioned by design-system.md :427-433 (single-line overflow trims to …); not authored copy |
| SelectionDemos.cs:361 | `["January", "February", "March", /* … */ "December"]` (snippet) | Code-elision marker for omitted list items in sample code — not interface voice, which is §9's scope |
| BorderDemos.cs:107, :121, :122, :124, :157 | `/* … */` (5 sites, all snippet text) | Same — property-elision convention inside code samples |
| ContainerDemos.cs:210, :216 | `// …swatches…` / `// …or an arbitrary colour.` (snippet comments) | Comment-prose continuation pair in sample code, developer-facing commentary, not UI copy |

## 4. Runtime observations

Ran the demo twice under the capture harness (`DRUI_CAPTURE_DIR`, default preset, dark): a full
102-page walk, then a tall-window re-capture of the 12 edited pages (via a temporary
`DRUI_CAPTURE_SIZE` knob added to CaptureHarness for verification and **reverted afterward** — not
committed). Both runs exited 0 with no orphaned processes. What I looked at:

- **TextBox** (full page): "name@example.com" (×4 incl. border showcase), "Search products",
  "Username" all fit their wells and read as format examples; clear-button and affix rows intact.
- **Textarea / InputGroup**: "Release notes", "Your comment", "Notes", composer "Message";
  the composer status line "Nothing sent yet — Ctrl+Enter sends." renders on one line.
- **ComboBox / MultiSelect**: "Select a fruit / a month / a country / colors" fit the 220/320px
  triggers; MultiSelect chips/overflow badge unaffected.
- **QrCode**: new header "Quiet zone (default 4 — up to 8 for print/export)" fits on one line;
  both tiles render (bottom of the tall page sits under the docked Output pane, so the tiles were
  confirmed at the header cut — they are unlabelled QR patches, no copy to overflow).
- **Icon**: browser search well shows "Search icons"; page intact.
- **Animate**: all four cells animating mid-cycle in the capture (Spin rotated, Pulse dimmed,
  Bounce displaced, Ping ring visible) — removing the overrides did not stop any preset.
- **Keyboard Walk**: fixture placeholders fit their 360px fields.
- **Dialog / WindowDialog**: trigger rows intact. **Limitation:** dialog interiors open on click,
  which the headless harness cannot do — the MS-36 copy was verified in code (short verb labels;
  bodies wrap at the 460px label width the file already used). Covered by the user's standing
  manual feel pass.

## 5. Named deferrals

1. **Animate per-preset duration defaults (src)** — `Animate.cs:27` ships one `Duration = 1s`;
   spec wants Pulse at 2000ms. Until src knows per-preset cycles, every compliant Pulse use must
   set Duration by hand. 8.7 triage.
2. **`SubmitOnEnter` API + its doc comment** — `TextBox.cs:276-277` calls plain-Enter submit the
   "chat-composer default", contradicting text-input.md :217/:226. Controller-reserved for 8.7
   (demo-side fixed here). (`FileBrowserView.cs:189` uses it on a single-line TextBox — sanctioned
   by text-input.md :64-65.)
3. **text-input.md self-contradiction** — `:35` ("Search…") and `:58` ("Search projects…") carry
   the ellipsis that §9, selection.md :242, and window-shell.md :243 ban. I followed §9; the doc
   fix is out of demo scope.
4. **MediaDemos incidental icon sizes** — unsanctioned 26/28/30 sizes remain outside the Sizes
   recipe (SignaturePad rows :254/:280/:308, Colors/state rows ~:731-:811, icon-browser cell
   :1045, Animate cells 28px, Transition card 24px), and media-motion.md :457 says an Animate child
   is "typically a 16px Icon" while the cells use 28px `Primary`. Left untouched to keep the diff
   to the brief's named violations — 8.6c edits these files.
5. **SelectionDemos "Disabled" placeholders** (~:321/:467) — placeholder text used as a state
   label, against text-input.md :59; no ellipsis, so outside item 1's scope.
6. **`CodeDisplay.Outline.cs:254` `"Go to symbol…"`** — a src ellipsis the brief did not scope
   (only MultiSelect.cs:36 was); needs its own §9 ruling (it's the symbol-picker's filter prompt,
   not a dialog-opening control label).
7. **Dialog-interior visual pass** — see §4 limitation.

## 6. Where the brief / sweep were wrong (evidence)

1. **"The presets exist so consumers do NOT set durations" (brief item 3) — half-false.** There are
   no per-preset durations in src: `Animate.cs:27` is a single `TimeSpan.FromSeconds(1)` default.
   "As shipped" satisfies Spin/Ping/Bounce (spec 1000ms) but puts Pulse at 1000ms vs its sanctioned
   2000ms (media-motion.md :467). Implemented accordingly (defaults + one labelled explicit set).
2. **"4 known sites in ModalDemos" (brief item 2) — mislocated.** The review's own MS-36 (:2884)
   places them as ModalDemos.cs:844 plus WindowDialogDemos.cs :81/:91/:94. Re-located by pattern
   and fixed in both files.
3. **"MediaDemos:228 literally advertises the out-of-band value" cited under the Icon bullet** —
   :228 was the QrCode `QuietZone = 10` recipe line; the icon advertisement was :704-719. Both fixed.
4. **Sweep S-30 row lists `CascadeSelect.cs:30 ("Select…")`** — stale at my baseline: the S-5
   rebuild already made CascadeSelect's default `""` (`CascadeSelect.cs:54`).
5. **Counts:** banned demo occurrences were 49, not 48 (TextInputDemos 25 vs the sweep's 24); the
   `d8a7164` commit message says "48 placeholder sites" following the sweep — the ledger above is
   the authoritative count.
