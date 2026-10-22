# Calendar range mode — design (Phase 7.6, findings DR-33/DR-35, §M #26/#27)

Status: accepted 2026-07-14 (controller design off the 7.6 recon). Normative acceptance contract:
docs/win32ui/design/date-time.md §Calendar (:258-361). This doc records mechanism decisions; the
contract governs recipes/values/keyboard.

## What exists (recon-verified)

Calendar is single-selection only (no SelectionMode/RangeStart/End/preview anywhere); selected day =
solid Primary (correct single recipe); keyboard MOVES SelectedDate directly — no focused-cell concept
(arrows/PageUp/Down exist; no Home/End/Space/Ctrl+Up/Shift+PageUp); the Today button COMMITS
SelectedDate (DR-35; CalendarTests:68-75 pins the violation); year/decade hover swallows the
current-period outline (else-if chains at :478-483/:532-537 — §M #26); year/decade views + their click
handlers ignore MinDate/MaxDate entirely (§M #27); month view checks range at :361. Today marker is a
1px ring (DR-34's outline recipe — test-pinned; NOT this item's scope).

## Mechanism decisions

1. **`CalendarSelectionMode { Single, Range, None }`** (contract lists all three; the plan omits None —
   included as a trivial enum member: None = display/browse only, all selection interaction gated off).
   Range state: `RangeStart`/`RangeEnd` (DateTime?), `RangeChanged` event. Pending-endpoint machine:
   first select sets start (pending); second sets end (chronologically normalized); selecting while a
   complete range exists starts a NEW range. Esc with a pending endpoint cancels back to start-only
   BEFORE anything closes (returns true so the 4.3 stack doesn't see it); Esc otherwise bubbles.
   Preview: start pending + pointer over a valid day → band start→hovered + 1px BorderFocus outline on
   the hovered face; preview tracks the pointer INSTANTLY (no lag animation).

2. **Range paint (the D2D note, verbatim discipline)**: ONE rounded-rect band per row-run — never
   per-cell 14% fills (they seam in the gutters); band runs edge-to-edge through gutters; RadiusMd caps
   only where a row's run starts/ends, clamped to run-height/2. Endpoints: solid Primary + on-color
   numeral, RadiusMd on the OUTER corners only. Interior numerals Foreground. Selection fill changes at
   the 90ms micro tempo (motion tokens).

3. **Grid focus (the enabler — new `_focusedDate` separate from selection)**: arrows move FOCUS
   (Left/Right ±1, Up/Down ±7, auto-paging across month boundaries); Home/End = week first/last;
   PageUp/Down ±1 month; Shift+PageUp/Down ±1 year; Enter/Space select the focused day (range: the
   two-press machine); Ctrl+Up zooms out; Enter on a month/year tile zooms in with focus preserved on
   the chosen period; paging/zooming keeps focus on the equivalent cell (same day-of-month, clamped) —
   focus is never lost. Focus-visible = 1px BorderFocus + 3px halo on the day FACE, keyboard only;
   exactly one cell holds grid focus. Existing arrow-moves-selection behavior is REPLACED (sanctioned:
   the contract's table is explicit; selection now only via Enter/Space/click).

4. **DR-35 fix**: Today button navigates display + focus to today WITHOUT selecting. The pinning test
   is renamed/updated (`TodayButton_...NavigatesWithoutSelecting`) — the review's own fix sketch.

5. **§M #26 fix**: year/decade current-period outline survives hover (paint hover fill THEN the
   outline — not an else-if swallow).

6. **§M #27 fix**: year/decade tiles outside MinDate/MaxDate render disabled (45% numeral, no hover,
   non-clickable — click handlers gate) and chevrons disable when nav would pass the bounds (both
   views; month view already does).

## Out of scope (ledgered)

Month page-slide + zoom Pop motion (contract Motion section — no animation exists today; plan's 7.6
line doesn't name it → Phase 8 ticket); DR-34 today-dot marker recipe (test-pinned outline stays);
DatePicker range display (DR-31, after this + 7.5b); Busy skeleton; culture-derived FirstDayOfWeek
default; availability empty state.

## Tests (acceptance)

(a) Range machine: press-press sets normalized start/end; third press restarts; Esc-pending →
start-only (and returns true exactly then); None mode inert; Single unchanged. (b) Band paint ops: one
fill per row-run (multi-row range = N run ops, zero per-cell fills), endpoint solid ops with outer-only
radius, preview band + hovered outline. (c) Keyboard matrix per decision 3 incl. auto-paging,
focus-preserved zoom/page, Enter/Space vs the old arrow-selects (regression: arrows do NOT change
SelectedDate). (d) DR-35: renamed test asserts DisplayDate/focus move + SelectedDate UNCHANGED.
(e) #26: hovered current-month tile paints hover fill AND outline. (f) #27: out-of-range year/decade
tiles disabled + unclickable + chevron gating. (g) Existing 15 CalendarTests: only the DR-35 test and
any arrow-selection pins change — list every edit. Demo: range-mode + None sections added.
