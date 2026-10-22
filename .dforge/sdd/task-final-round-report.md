# Final fix round — 8.7b flagged items (report)

Baseline verified at `03f9e0d`: 6,371 passed / 1 skipped / 0 failed.
Commits on top of `03f9e0d`: `c0e1821` (item 1), `49679bb` (item 2), `c3efd7e` (item 3),
`47d80f5` (item 4); this report is the final commit. Local only, nothing pushed.

## Item 1 — Sidebar section labels → section-label typography (LANDED, `c0e1821`)

navigation.md:33: "Section label: Caption 11px, weight 600, `ForegroundSubtle`, sentence case."
Shipped: `ToUpperInvariant()` in both the constructor and the `Title` setter, `FontSize.Sm` (12px),
`ThemeColor.Muted`. Weight was already compliant — `Tokens.FontWeightBold` is 600
(ThemeManager.cs:407), so only casing, size, and color changed.

- **RED evidence**: `Section_Label_RendersAsAuthored_CaptionSubtle` and
  `Section_TitleSetter_KeepsAuthoredCasing` written first; both failed on the baseline code —
  `Assert.Equal() Failure: Expected: "Recent projects" / Actual: "RECENT PROJECTS"` — then went
  green after the fix. Pinned the same way as the DataGrid precedent (`2f4f684`,
  `Header_RendersAsAuthored_SentenceCase`): spec line cited in the test comment, verbatim-casing
  assertion plus the token assertions.
- Demo sidebar checked: every authored label is already sentence case ("Main", "Account", and the
  shell's `Entry.Category` values like "Components"), so they now render as authored. No
  captures-affecting test expectations exist on sidebar label text (repo-wide search for uppercase
  pins found none); the capture harness asserts nothing itself.
- **Deliberate visual change for the feel pass**: sidebar section labels across the demo and any
  consumer app drop ALL-CAPS and shrink 12px → 11px, Muted → Subtle.

## Item 2 — window-shell.md cites ScrimOwnerDim (LANDED, `49679bb`)

Both raw-value mentions now carry the name, following the modals.md idiom from `0f10821`: the
Owned/transient bullet (line 47) reads "the `ScrimOwnerDim` wash (§3.6, black at 100/255 ≈ 39%)"
and the Blocked state row (line 59) reads "dimmed by the `ScrimOwnerDim` wash". Shipped value
unchanged (`ThemeTokens.cs:142`, painted at `Window.cs:668`); this closes the naming sweep that
`0f10821`'s commit message explicitly left for window-shell.md.

## Item 3 — "Search projects…" placeholder (LANDED as a DOC copy fix, `c3efd7e`)

**Brief correction (evidence)**: no src control default or demo carries the string. The demo AppBar
ships no search box at all (NavigationDemos.cs:725-768), and the 8.6b sweep already normalized all
demo placeholders (its ellipsis ledger accounts for every occurrence). The one remaining
"Search projects…" site is **navigation.md:449 itself** — the AppBar spec's Content & copy line —
which also asserted a false exemption: "(ellipsis allowed: it opens an overlay requiring input)".
§9's two sanctioned ellipsis cases are a dialog-opening control *label* ("Rename…") and an
in-progress status label ("Saving changes…"); a placeholder is neither, and window-shell.md:243 and
text-input.md:59 already give this exact string without dots. The line now reads: placeholder names
the scope, never carries an ellipsis.

Fixed with it: overlays.md:397 prescribed "Search fonts…" — the identical banned pattern in the
picker-overlay spec. Same defect class, same one-line treatment; noted here as a scope extension
beyond the flagged site. No test pins exist on doc copy.

**Observation, not in scope, no change made**: `TagsInput.cs:37` ships the placeholder default
`"Add a tag…"` — a src §9 violation of the same class (compare `MultiSelect.cs`, whose default the
8.6b sweep emptied). It was never scoped by any brief (8.6b's src scope was MultiSelect only) and
sits outside this round's five items; it needs its own controller ruling, like 8.6b's
"Go to symbol…" note.

## Item 4 — AccentColor.cs:39 doc comment (LANDED, `47d80f5`)

The XML doc on `GetBaseColor` cited `#14B8A6` as if exact. Now aligned with design-system.md §3.4's
derivation wording (docs commit `89f335b`): presets are stored as HSL ramps and resolve through
HSL→RGB, a channel may differ from the printed reference by ±1/255, the default Teal's nominal
`#14B8A6` dark resolves `#14B8A5`, and palette work verifies against the resolved token, not the
printed hex. Comment-only change; no behavior touched.

## Item 5 — SegmentedControl selected-chip hover (VERIFIED: spec exempts it — NO CHANGE)

Full adjudication:

- **selection.md:432** (SegmentedControl → States, Selected row) is explicit: "`Primary` chip +
  on-color label; **the chip stays `Primary.Base` under the pointer — re-clicking the selected
  segment is a no-op, so it offers no hover shift**." The control's own state matrix directly
  sanctions the shipped behavior and gives the rationale.
- **design-system.md §6, Selected/checked row** distinguishes two families: "`SelectionFill` for
  items (**with the neutral hover/press step painted beneath it**); solid `Primary` fill for
  binary/committed single values". The hover-beneath clause is attached to the *SelectionFill
  items* family — that is SidebarItem's idiom (Phase 3.3's pre-composited hover-while-active fill,
  per navigation.md:47's composited `SelectionFill` marker). The segmented chip is the *solid
  Primary committed-value* family, which carries no hover-beneath clause; selection.md:422 confirms
  the chip "is the segmented counterpart of the §2 current-item marker", not a SelectionFill item.
- §6's Hover row ("Solid-accent controls: `Primary.Hover`") governs solid-accent *controls*
  (primary Button); SegmentedControl is a `Surface1`-track control whose hover recipe selection.md
  defines per-segment and restricts to "Hover (unselected segment)" (line 429).
- Shipped code matches the spec exactly: `SegmentedControl.cs:129`
  (`isHov = i == _hoveredIndex && !isSel`), :135-137 ("Selected fills are rest-state design fills
  and stay as authored"), :292/:297 (Elevated draws the hover chip only for
  `_hoveredIndex != _selectedIndex`; the selected chip is always `Tokens.Primary.Base`).

Ruling recorded: §6, refined by the controlling per-control matrix, genuinely exempts the selected
chip. Nothing changed.

## Verification

- Baseline re-verified before any change: 6,371 / 1 / 0 at `03f9e0d`.
- Full solution build: **Build succeeded**, 0 errors (DRUI020 at ERROR — the Controls change
  introduces no theme literals; `ThemeColor.Subtle` and `FontSize.Caption` are tokens).
- Final suite: **6,373 passed / 1 skipped / 0 failed** (baseline + the 2 new sidebar pins).
- csharpier (standalone CLI) run on every touched .cs file; commits atomic per item; local only.
- Build servers shut down; no stray test hosts left.

## Named deferrals

None of the five items is deferred. (The TagsInput observation under item 3 is outside this
round's scope and is recorded for a future controller ruling, not deferred work from this brief.)
