# AlertDialog real control — design (Phase 7.8, finding MS-3)

Status: accepted 2026-07-14 (controller design off the 7.8 recon). Normative acceptance contract:
docs/win32ui/design/modals.md §AlertDialog (:90-152). This doc records mechanism decisions +
sanctioned breaks; the contract governs recipes/values/keyboard.

## What exists (recon-verified)

AlertDialog is a 7-line preset at ModalDialog.cs:577-583 — `class AlertDialog : ModalDialog` setting
only `Variant = SemanticVariant.Destructive` (post-MS-5 that tints only the title icon). It inherits
every MS-3 violation: `ShowCloseButton=true` (the X the spec forbids), `Dismissible=true` (scrim click
cancels a destructive confirm), content-sized 280–560 card (spec: fixed Small 360). ModalDialog's Esc
path (OnKeyDown :518-527) gates on `Dismissible` — so "Dismissible off but Esc still cancels" is
impossible without a seam. The focus-scope stack (InputRouter.PushFocusScope :363-371) focuses the
FIRST focusable in document order — no initial-target hook exists (the Cancel-first enabler). No badge,
consequences slot, footer builder, ConfirmText/Busy/TypeToConfirm anywhere. ZERO AlertDialog tests.
The demo hand-assembles body + footer every time (ModalDemos.cs:910-932 + the local DialogFooter helper
:699-709) — MS-3's "recipe lives nowhere" evidence. Motion (240/150 via tokens) and icon-only variant
tint are already conformant. The scrim (0,0,0,110) literal is MS-6, not this item.

## Mechanism decisions

1. **AlertDialog owns its anatomy** (stays `: ModalDialog`, but builds its own Content/Footer — the
   caller no longer assembles either). Body top-to-bottom: 40×40 icon badge (circle, variant ColorSet
   base @14% fill, 20px variant-base stroke glyph; SpacingLg above, SpacingMd below), Title (16/600
   Foreground, left-aligned — ModalDialog's header row is NOT used: `ShowCloseButton=false` and the
   title renders in the body per the badge anatomy), consequences copy (13px ForegroundMuted, SpacingXs
   below title), optional type-to-confirm input, footer = Cancel (Outline) then verb (solid variant
   fill, on-color text), right-aligned, SpacingSm gap. Public API: `Message` (the consequences copy),
   `ConfirmText` (the verb, required — no default "OK"), `CancelText` ("Cancel"), `BadgeIcon`
   (IconKind, default TriangleAlert; CircleAlert for irreversible-but-not-deleting per contract),
   `Confirmed` event (fires then closes; every other close path is a cancel).

2. **Defaults decoupled**: constructor sets `Dismissible=false`, `ShowCloseButton=false`, and Esc still
   cancels via an AlertDialog-local override of the key path (Esc → cancel-close regardless of
   `Dismissible`; scrim click stays inert through `Dismissible=false`). ModalDialog's own
   Dismissible-gates-Esc semantics are UNCHANGED for generic modals. 4.3 layering preserved (a popover
   inside the alert still eats the first Esc).

3. **Fixed Small width**: ModalDialog gains `public int? CardWidth` (null = existing content-sized
   280–560 clamp; set = exact card width, height still content-clamped). AlertDialog sets 360. This is
   the minimal seam — no second sizing path.

4. **Cancel-first focus**: `InputRouter.PushFocusScope` gains an optional `Control? initialFocus = null`
   parameter (null = existing first-focusable behavior — additive, zero behavior change for current
   callers); ModalDialog gains `protected virtual Control? GetInitialFocus() => null` consumed at the
   push site; AlertDialog returns the Cancel button. Type-to-confirm variant: initial focus goes to the
   INPUT (the user's next act is typing), Cancel remains the Tab-adjacent safe stop.

5. **Variants**: `Variant` accepts Destructive (default) and Warning — same geometry, Warning ColorSet
   for badge + verb button (contract). Other SemanticVariant values are not part of the alert contract:
   guard to Destructive/Warning (assert/coerce documented on the property). Verb button focus-visible =
   1px variant-base border + 3px variant halo @25% (the contract's destructive focus-halo, generalized
   to the ColorSet); implementer verifies whether post-Phase-3 Button already derives its ring from the
   solid variant — if yes, pin it; if no, extend Button's ring color resolution (variant-solid buttons
   ring in their ColorSet base).

6. **Type-to-confirm**: `public string? TypeToConfirm` (the named object). Non-null adds a Cell-height
   standard TextBox under the copy; the verb button is disabled until the typed value matches
   (ORDINAL, case-sensitive — it names an object). Cleared/mismatched → disabled again.

7. **Busy**: `public bool IsBusy`. True → verb label swaps to a 16px on-color Spinner with the button
   width HELD (pre-measure the label, pin explicit width for the swap), both buttons ignore input, and
   Esc is a no-op while busy (a confirm in flight must not be visually cancellable; the operation
   itself is consumer-owned — ledger note). False restores label + input.

8. **Demo**: BuildAlertDialog + its hand-assembled footer are replaced by the real control; sections:
   destructive default, Warning variant, type-to-confirm, busy toggle. The local DialogFooter helper
   stays for the generic ModalDialog demos (out of scope to framework-ize — MS-3's builder ask is
   satisfied BY AlertDialog owning its footer).

## Out of scope (ledgered)

Scrim literal → token (MS-6); a public framework-level dialog footer builder for generic ModalDialog;
async Show/result-task API (event-based like every overlay); 0.96 vs 0.95 card-zoom nit (MS-7
remainder); MessageDialog/WindowDialog (different presentation surface).

## Tests (acceptance) — greenfield (zero existing AlertDialog tests)

(a) Defaults: Dismissible=false, ShowCloseButton=false, card width exactly 360, no close-X painted.
(b) Esc cancels + closes despite Dismissible=false; scrim click is a no-op; a popover inside eats the
first Esc (4.3 layering pin). (c) Badge paint ops: 40×40 circle variant@14% fill + 20px variant-base
glyph, SpacingLg/SpacingMd insets; Warning renders the Warning ColorSet on badge + verb. (d) Footer:
Cancel-then-verb order, right-aligned, SpacingSm gap; initial focus lands on Cancel (focus-scope walk);
type-to-confirm variant lands on the input. (e) Confirmed fires on verb click/Enter then closes;
Cancel/Esc close without Confirmed. (f) TypeToConfirm: verb disabled until exact ordinal match;
mismatch re-disables. (g) Busy: spinner swap ops with width held, verb+cancel input ignored, Esc no-op;
un-busy restores. (h) Verb focus-visible ring ops in variant base + 25% halo. (i) CardWidth=null
ModalDialog sizing unchanged (regression); existing ModalDialog/FocusScope/EscapeDismissal tests
untouched. Demo rebuilt per decision 8.
