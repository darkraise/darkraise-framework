# Masked date/time segments — design (Phase 7.5, findings DR-22/DR-23/DR-24; touches DR-27/29/30 slices)

Status: accepted 2026-07-13 (controller design off the 7.5 recon). Normative acceptance contract:
docs/win32ui/design/date-time.md — shared intro (:3-11), DateInput (:13-96), TimePicker (:98-179),
DatePicker (:181-256). This doc records mechanism decisions + sanctioned breaks; the contract governs
recipes/values/keyboard tables. SPLIT: task 7.5a = the segment engine + DateInput; task 7.5b =
TimePicker + DatePicker rebased on it. 7.5a lands first.

## What exists (recon-verified)

DateInput = a 14-line free-text TextBox subclass (live-parse DateOnly, hardcoded ISO setter — the DR-30
culture bug). TimePicker = TextBox + painted clock trigger zone + hour/minute ListBox Popover
(AttachTriggerEvents=false / DismissOnTriggerClick=true — the reusable trigger rule) + the DELIBERATE
DR-24 focus drop (Closed → SetFocus(null), TimePicker.cs:158-169). DatePicker = plain Control, paint-only
text, popover opens on ANY click + Enter/Space (DR-23); icon is paint-only; no Alt+Down/F4 anywhere in
the codebase (ComboBox's bare-arrow-opens is the WRONG precedent for DatePicker — contract forbids bare
arrows opening). SelectionFill token EXISTS and is consumed by 23 files (DR-25's premise is stale).
InputOTP is the architecture precedent: a single focusable plain Control (no EDIT), derived-frontier
ActiveIndex, direct OnChar/OnKeyDown, shared caret-blink registration, active-slot highlight.
TextBox's selection paint carries the fill-behind-text-one-pass rule. The 7.3 KeyInterceptor seam covers
navigation VKs only — NOT digits — so an EDIT-hosted segment engine would need WM_CHAR gating the seam
deliberately does not provide.

## Architecture decision (the recon's design fork, resolved)

**The segment engine is a plain focusable Control — NO native EDIT.** Masked segments have no free text
(the contract's whole point), so an EDIT provides nothing and costs digit interception, caret
suppression, and IME edge cases. InputOTP proves the route: `Focusable = true`, direct
`OnChar`/`OnKeyDown` from the retained input router, IBeam cursor over the text area. No caret at all —
the active-segment SelectionFill highlight IS the in-field focus expression (per the contract's states
table). Consequence: TimePicker stops subclassing TextBox in 7.5b (sanctioned break below).

## Mechanism decisions — 7.5a (engine + DateInput)

1. **`internal SegmentedDateTimeField : Control`** (one engine, three consumers). Built from a
   culture-derived pattern (DR-30 slice): segments = runs of a part kind (dd/MM/yyyy/HH/mm/ss/tt) +
   literal separators, from `Culture.DateTimeFormat` patterns (ShortDatePattern for dates; the
   consumer passes the pattern). Each segment holds `int?` (tt = AM/PM index); empty segments render
   their pattern letters in ForegroundSubtle; separators ForegroundSubtle with SpacingXs each side.
   Numerals note: "tabular figures mandatory" — Segoe UI digits are tabular by default; no DWrite
   typography-feature API is built (record as a known-limitation note if a proportional-digit font
   preset ever ships).

2. **Keyboard (the contract's table, verbatim semantics)**: Tab = ONE stop, entering focuses the first
   empty segment (first when complete); Left/Right move segments; Home/End first/last; digits fill the
   active segment with auto-advance when unambiguously complete (two digits, or a digit that can't
   start a valid larger value — e.g. '4' in MM); Up/Down increment/decrement with WRAP within the
   segment's natural range and CLAMP against MinDate/MaxDate when the full value is complete; NEVER
   carry between segments (09:59 minute-up → 09:00); Backspace clears active then moves left; Delete
   clears in place. Typing a separator character auto-advances (the '4' + '/' case). All via direct
   OnKeyDown/OnChar — no KeyInterceptor needed (no EDIT).

3. **Paint (per-segment runs, ONE measurement API — the DWrite rule)**: measure each run and separator
   with the same API used to draw; fill-behind-text in one pass (the TextBox selection rule — never
   redraw recolored substrings); active segment = SelectionFill on its RadiusSm region (SpacingXs
   inset) + Foreground text; the highlight CHANGE is a 90ms micro cross-fade (old clears, new paints —
   Tokens.MotionMicroMs via the established tempo machinery; NOTHING slides); invalid segment numerals
   render Destructive.Base; RadiusSm clamped min(w,h)/2.

4. **States (§6 matrix per the DateInput table)**: rest/hover (BorderHover 90/140)/pressed (none —
   segment focus placed instantly)/focus-visible (BorderFocus + halo KEYBOARD-only; mouse focus =
   highlight only, no ring)/disabled (45%, BorderSubtle, default cursor)/invalid (Destructive border +
   destructive halo while focused; the offending segment's numerals Destructive; the 12px message is
   the Field wrapper's job — expose `HasError` + an `InvalidSegment` notion, don't render messages).
   Clicking a segment places segment focus (mouse); clicking empty field space focuses the
   first-empty segment.

5. **Value semantics**: the engine exposes segment state + a `TryCompose` producing the full value only
   when every segment is filled and the composed value is calendar-valid (Feb 30 → invalid: mark the
   day segment invalid, HasError true, never silently coerce); Up/Down on a complete value clamps to
   MinDate/MaxDate; a typed out-of-range complete value marks invalid (the Do/Don't: never coerce).

6. **DateInput rebuild**: `DateInput : Control` hosting the engine (or the engine directly configured
   with the date pattern). Public API: `DateOnly? Value` (composed; null until complete+valid),
   `MinDate`/`MaxDate` (DateOnly?), `CultureInfo? Culture` (pattern re-derives; invalidates),
   `HasError` (derived + settable), `ValueChanged` event, `Focus()`. Cell height, RadiusMd, SpacingMd
   padding, host-surface fill per the anatomy (icon-free by design). SANCTIONED BREAKS: the TextBox
   base (and its Text/Placeholder/IsReadOnly/ShowClearButton API) disappears — free text IS the
   finding; the demo's Text-based sections are rebuilt around Value/segments; placeholder is the
   pattern itself, always.

## Mechanism decisions — 7.5b (TimePicker + DatePicker rebase)

7. **TimePicker**: rebased on the engine (HH:mm pattern; ss/tt segments come free from the engine when
   a consumer's pattern has them — TimePicker default stays HH:mm). Keeps: MinuteStep (dropdown
   granularity only — typed off-step values win), the clock trigger strip (16px IconKind.Clock, icon +
   SpacingSm each side = the ONLY dropdown-opening pointer path; text clicks place segment focus), the
   ListBox-column dropdown + its Popover wiring (AttachTriggerEvents=false / DismissOnTriggerClick=true
   — the proven rule). NEW: Alt+Down/F4 open (greenfield — DR-27 slice; bare Up/Down NEVER open,
   they step the segment); while open, typing keeps editing segments and live-scrolls the columns;
   Enter commits highlighted pair; **DR-24 FIX: Closed → restore focus to the FIELD
   (router.SetFocus(this)) on every close path** — replacing SetFocus(null); the underlying Popover
   capture-swallow remains ledgered for Phase 8 (per-consumer restore is the sanctioned slice).
   Dropdown recipes (centered selection scroll DR-28, SelectionFill rows) adopted where the ListBox
   already provides them; deeper dropdown-metric polish stays DR-28/Phase 8.
   SANCTIONED BREAK: `Subclasses_textbox_so_typing_is_preserved` test is replaced by Value-contract
   tests (typing still works — through the engine).

8. **DatePicker**: rebased on the engine + the trigger strip (16px IconKind.Calendar, same hit-zone
   pattern) as the ONLY pointer open path; text area places segment focus (DR-23 core). Alt+Down/F4
   open the popover AND move focus into the grid on the selected date (today when empty) — uses the
   4.2 focus-scope stack for the popover focus trap (Tab cycles header→grid→footer, never escapes);
   Esc closes and returns focus to the field (the 4.3 stack + explicit field restore); Enter in the
   grid commits and closes; typing while open live-updates the Calendar's displayed month; picking
   from the popover always clears invalid. Enter/Space on the FIELD no longer open. Kept API:
   SelectedDate/MinDate/MaxDate/Culture/DisplayFormat/DateChanged/IsOpen; Format now feeds the segment
   pattern (setter invalidates — the DR-29 slice for Format/Placeholder... Placeholder dies with
   free text). SANCTIONED BREAKS: exact-string paint tests (segments = separate runs) and the
   "Select date" prose placeholder (pattern letters render instead) — both spec-mandated.

## Out of scope

Range variant + AllowClear (DR-31, DatePicker range display — after 7.6); size ladders Sm/Lg (DR-31);
seconds/AM-PM defaults beyond pattern-driven support; busy skeleton; Popover capture-swallow root fix
(Phase 8, ledgered); dropdown metric polish beyond what ListBox gives (DR-28 remainder); culture-aware
first-day-of-week etc. (Calendar's own concern).

## Tests (acceptance) — HWND-free; greenfield for DateInput/engine

7.5a: (a) pattern→segments derivation (en-US, de-DE, ISO custom; separators; tt when present);
(b) keyboard matrix per decision 2 incl. auto-advance rules, wrap-no-carry, Home/End, Backspace chain;
(c) digit entry: ambiguous vs unambiguous advance, separator-typed advance; (d) Up/Down wrap + Min/Max
clamp on complete values; (e) compose/validity: Feb-30 invalid segment, out-of-range typed → invalid
not coerced, ValueChanged only on committed compose transitions; (f) paint: per-segment runs +
SelectionFill active region ops + 90ms cross-fade state + invalid numerals Destructive + empty pattern
letters Subtle; (g) states: mouse-focus-no-ring vs keyboard ring+halo; disabled; (h) one-tab-stop
(focus-scope walk). 7.5b: (i) TimePicker trigger-only open + Alt+Down/F4 + typing-while-open
live-scroll + Enter commit + **focus returns to field on EVERY close path (the DR-24 pin)**;
(j) DatePicker trigger-only open (field click places segment focus, popover stays shut), Alt+Down/F4 →
focus in grid, focus trap Tab cycle, Esc → field, Enter commits, typing updates displayed month,
pick clears invalid; (k) kept-API round-trips (Value/SelectedDate/events); (l) every sanctioned-break
test replacement listed in the report. Demos rebuilt around live segment editing per control.
