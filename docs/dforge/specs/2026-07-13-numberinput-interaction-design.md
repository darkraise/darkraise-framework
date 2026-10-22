# NumberInput interaction model — design (Phase 7.3, finding TI-4)

Status: accepted 2026-07-13 (controller design off the 7.3 recon). Normative acceptance contract:
docs/win32ui/design/text-input.md §NumberInput (text-input.md:295-355 — anatomy, states, keyboard,
Do/Don't, D2D notes). This doc records mechanism decisions; the contract governs values/recipes.

## What exists (recon-verified)

NumberInput = Panel + DockLayout: NumberInputStepper (right, 28px) + inner Flat TextBox (fill). Chevron
single-click steps with clamp + FP-noise rounding (Step, NumberInput.cs:116-124); at-bound chevron
dimming exists (ForegroundSubtle swap — spec wants 45% opacity). MISSING per TI-4: keyboard stepping
(arrows die in the native EDIT), focus-gated wheel, auto-repeat, stepper pressed state, commit/clamp +
Esc restore (Value getter live-parses text with 0 fallback — no committed value exists), HasError,
ShowStepper/Plain. Seam facts: EditSubclassProc is a CLOSED vk switch (Return/Escape/Tab only — no
extensibility point); wheel from both the EDIT-forward and retained paths converges at
Window.HandleRetainedMouseWheel, which hit-tests the cursor and walks Parent for IScrollable (NumberInput
implements nothing → wheel silently dropped); NO press-and-hold repeat exists ANYWHERE (CL-23's scrollbar
repeat never landed) — FrameScheduler continuous registration is the mechanism to use (its own doc bans
per-control timers); inner-Flat HasError is a silent no-op (Flat early-returns ComputeBoxStyle) — the
WRAPPER must own the error border (AdornedInput.cs:54-62/:133-140 is the exact pattern).

## Mechanism decisions

1. **Committed-value model** (replaces the live-parse getter): NumberInput owns `private double _value`;
   `Value` getter returns it; setter clamps + writes formatted text + updates bounds. FocusGained
   snapshots the pre-edit value AND text. COMMIT (on blur and on Enter, before forwarding `Submitted`):
   parse the text — success → clamp to [Min,Max], reformat, `HasError = false`; failure (non-numeric) →
   `HasError = true`, text left as typed, `_value` keeps the snapshot. `Esc` (the existing Cancelled path)
   restores the snapshot text+value and clears HasError. While typing, input stays permissive (Do/Don't:
   never block keystrokes mid-edit); the transient parse feeds ONLY the at-bound chevron refresh (falling
   back to the committed value when unparseable). `ValueChanged` event fires on committed changes only.

2. **Keyboard stepping via a NEW gated EDIT-seam case** (AMENDED 2026-07-13 for 7.4 reuse): EditSubclassProc
   gains ONE generalized branch consulting a new nullable TextBox hook —
   `internal Func<int, bool>? KeyInterceptor` (arg = vk; reads modifiers via GetKeyState itself; returns
   true = consumed/swallowed, false = EDIT default) — consulted for a fixed VK allowlist:
   VK_UP(0x26)/VK_DOWN(0x28)/VK_PRIOR(0x21)/VK_NEXT(0x22)/VK_LEFT(0x25)/VK_RIGHT(0x27)/VK_BACK(0x08)/
   VK_DELETE(0x2E). Null for every plain TextBox/Textarea (zero behavior change; the Submitted/Cancelled
   event precedent). A hook that returns false leaves the EDIT's native handling intact (so NumberInput
   returns false for Left/Right/Back/Delete — caret editing untouched — and 7.4's TagsInput consumes
   them conditionally). NumberInput wires it: Up/Down = ±Step1; PageUp/PageDown = ±10×Step1; Ctrl+Up/Ctrl+Down
   = jump to Max/Min (no-op when that bound is unset). A key-step first COMMITS any transient text (so
   typing "5" then Up yields 6, not snapshot+1), then steps + clamps + reformats. No Home/End (the
   contract's table has none — the EDIT keeps them for caret movement).

3. **Focus-gated wheel**: NumberInput implements the retained-wheel walk hook (the IScrollable shape
   ScrollViewer uses). HandleScroll: if `_fieldFocused` → step by `delta / WHEEL_DELTA` notches (commit
   transient first, multi-notch batched) and return true; else return false so the walk falls through to
   real scrollers (Do/Don't: never change values under a scrolling pointer). Hover comes free — the walk
   only reaches us when the cursor hit-tests inside the control.

4. **Auto-repeat on chevron hold** (FrameScheduler continuous, the Marquee register/unregister shape):
   mouse-down steps once immediately (existing) and registers; OnFrameTick accumulates held-ms — first
   repeat after 400ms, then one step per 150ms. Unregister on mouse-up AND on pointer-leave of the half
   (D2D note), and when the held direction hits its bound. The 400/150 cadence is the contract's own
   pinned interaction tempo — named consts; NOT reduced-motion clamped (stepping is interaction, not §7
   decoration — must work with OS animations off); if the ratchet counts them, move the pin in-commit
   with that justification.

5. **Stepper pressed state**: pressed half fills `Surface3` instantly (0ms in; the 90ms-out rides the
   existing hover fade machinery or paints direct — stepper is a manual-paint control). Hover recipe
   (Surface2 + chevron→Foreground) stays.

6. **At-bound recipe correction**: the exhausted chevron renders at 45% opacity (DisabledOpacity) instead
   of today's ForegroundSubtle swap; still ignores input; the other half stays live; never both disabled
   (unbounded side never dims).

7. **HasError on the WRAPPER**: `public bool HasError` on NumberInput (guarded setter →
   InvalidateBoxStyle(animate:false)); ComputeBoxStyle border priority error > focus > hover > rest, and
   the focus ring goes destructive while invalid (TextBox non-Flat pattern: `new FocusRing(Destructive.Base,
   1f, 0f)`). Commit sets/clears it per decision 1; consumers may also set it externally (server-side
   validation). The Field-message half of the Invalid recipe is Field's feature, not built here.

8. **Plain variant**: `public bool ShowStepper` (default true; guarded setter → RequestHostLayout).
   False removes the stepper column (wheel + arrows still work). No CellSm enforcement (doc'd Do/Don't).

## Out of scope

Size ramp (Cell/CellLg variants — not in TI-4's missing list; NumberInput stays at Cell height);
Field error-message rendering; scrollbar stepper repeat (CL-23, Phase 8); Home/End; decimal-format
localization (InvariantCulture stays); demo BorderOptionsShowcase.

## Tests (acceptance) — all HWND-free via direct handler/hook/seam calls

(a) Commit matrix: type-valid-in-range (reformat, no error), type-out-of-range (clamps on blur AND on
Enter), type-non-numeric (HasError true, text preserved, Value = snapshot), Esc restores snapshot
text+value+clears error. (b) Keyboard: Up/Down ±Step1, PageUp/Down ±10×, Ctrl+Up/Down → Max/Min (and
no-op unbounded), a step after transient typing commits first; plain TextBox unaffected (hook null).
(c) Wheel: focused → steps per notch + consumed; unfocused → returns false (falls through); multi-notch
batch. (d) Repeat: mouse-down step + register; tick to 399ms = no repeat, 400ms = one, +150ms each;
mouse-up/leave unregisters (FrameScheduler seam count); at-bound stops. (e) Pressed half paints Surface3;
hover recipe intact. (f) At-bound chevron at 45% opacity, other half live. (g) HasError border/ring
recipes; commit sets/clears. (h) ShowStepper=false removes the column and keyboard/wheel still step.
(i) Existing 3 NumberInputTests updated only where the committed-value model legitimately changes
observable behavior (list every edit). Demo: replace the static sections with live keyboard/wheel/repeat
+ an Invalid + a Plain example.
