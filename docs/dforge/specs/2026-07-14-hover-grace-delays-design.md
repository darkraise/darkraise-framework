# HoverCard close grace + Tooltip delay table — design (Phase 7.11, finding ON-6)

Status: accepted 2026-07-14 (controller design off the 7.11 recon). Normative acceptance contract:
docs/win32ui/design/overlays.md — §Tooltip states/motion (:41-53, :76-77), §HoverCard grace/motion
(:94, :108-116, :130). This doc records mechanism decisions; the contract governs values.

## What exists (recon-verified)

The family is the inheritance chain Popover → Tooltip → HoverCard; no TooltipService exists. OPEN
timing already conforms and is pinned: Tooltip OpenDelay 500 / HoverCard 700, riding the owner
window's FrameScheduler via HoverTickShim (Tooltip.cs:84-104, :151-187) with the OwnerWindow-set
gotcha already handled (:97-102); reduced motion does NOT zero delays (TooltipTests pin). Exit motion
(110ms fade; HoverCard's EnterSlideDistance directional slide) conforms. The ON-6 bug:
`OnTargetExited() => CancelHover()` (:106) sets IsOpen=false INSTANTLY — no grace, no
pointer-over-card tracking — so HoverCard content (footer actions, links) is unreachable across the
SpacingSm gap. Also unbuilt: the Tooltip WARM state (overlays.md:48-49 — after one tooltip has shown,
moving to an adjacent tooltipped sibling within 300ms opens with NO dwell). NumberInputStepper
(NumberInput.cs:338-554) is the accumulate-deltaMs FrameScheduler timing precedent; no timing-clock
test seam exists yet for the hover family.

## Mechanism decisions

1. **Grace lives in Tooltip, sized by an override**: `protected virtual int CloseGraceMs => 0`;
   HoverCard overrides **300**. Plain Tooltip keeps today's instant close (its contract says
   pointer-leave → 110ms fade, no grace — tooltips are non-interactive). Zero grace short-circuits to
   the existing CancelHover path: zero behavior change for Tooltip.

2. **Grace machine (reuse HoverTickShim — the ON-6 fix sketch)**: trigger-exit with grace > 0 starts
   a grace countdown on the SAME shim/scheduler pattern (OwnerWindow set before registering — the
   :76-77 contract note). Pointer entering the CARD cancels the countdown; pointer re-entering the
   TRIGGER cancels it too. Leaving the card starts the same 300ms grace (symmetric — the gap is
   crossable in both directions). The countdown elapsing with the pointer over NEITHER closes via the
   normal close path (exit motion unchanged). Card-side pointer presence comes from the popup
   surface's own enter/leave (a small protected seam on Popover if none is exposed —
   OnPopupPointerEnter/Exit — implemented once, consumed by Tooltip).

3. **Warm-state skip-delay (Tooltip only)**: a static per-UI-thread timestamp stamps when any warm
   participant CLOSES; OnTargetEntered opens with NO dwell when (now − lastClosed) ≤ 300ms.
   `protected virtual bool ParticipatesInWarmChain => true` on Tooltip; **HoverCard overrides false**
   (its 700ms dwell always applies — "so scans don't detonate cards"). The chain works across
   different Tooltip instances (that IS the feature: adjacent siblings each own a Tooltip).

4. **Trigger-click instant hide + dwell reset** (overlays.md:45): verify against current code; if
   missing, a trigger mouse-down while open (or pending) hides at 0ms and resets the dwell so the
   tooltip does not re-open until re-enter. Small slice, same file.

5. **Timing is interaction cadence, NOT motion**: grace/dwell/warm windows are never clamped by
   reduced motion (the NumberInput auto-repeat precedent; extends the existing un-zeroed-delay pin).

6. **Test seams**: the tick path gains an internal `AdvanceHoverClockForTest(float ms)` (drives the
   shim's accumulated time deterministically — no wall clock in tests), plus internal state accessors
   for pending-open/pending-close. All HWND-free: enter/exit driven by calling the existing
   OnTargetEntered/OnTargetExited + the new popup enter/leave seam directly.

## Out of scope (ledgered)

Keyboard/focus entry into HoverCard content (contract keeps it a pointer surface); Popover
capture-swallow root fix (Phase 8, ledgered); FollowCursor interaction with grace beyond
straight-line gap crossing; a shared TooltipService.

## Tests (acceptance)

(a) HoverCard grace: trigger-exit keeps IsOpen through <300ms of ticks; ≥300ms closes; entering the
card mid-grace cancels (stays open indefinitely while over the card); leaving the card re-arms the
300ms grace; re-entering the trigger mid-grace cancels. (b) Tooltip regression: trigger-exit still
closes immediately (CloseGraceMs 0 path identical to today). (c) Warm chain: tooltip shown then
closed; a SECOND Tooltip's OnTargetEntered within 300ms opens with zero dwell; at >300ms the full
500ms dwell applies; HoverCard never warm-opens (700 dwell asserted) and never STAMPS the chain.
(d) Reduced motion: grace + dwell + warm window un-zeroed under MotionSettingsScope(false) (extends
the existing pin). (e) Trigger click: instant hide + dwell reset (no reopen without re-enter).
(f) Any shim registration sets OwnerWindow first (the FrameScheduler drop gotcha — pin). (g) Existing
TooltipTests/HoverCardTests untouched (anchor geometry, EnterSlideDistance, delay pins). Demo:
HoverCard section notes/link-into-card example exercising the crossable gap.
