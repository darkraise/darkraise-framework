## Verdict

verdict: ship 383c8976a826a1fe
scores: coverage 20 / fidelity 19 / states 19 / deviations 19

**Every item has evidence.** All nine contract items have a proof row. I opened the four annotated boards, their 62 detail sheets and the supporting captures. For OP-2, `WarmPriceBudget` measures the calling thread around each ascending Price sort and checks the resulting row order. The Release log records 100,000 getter calls and 1,200,200 allocated bytes in each of four trials. For OP-3, all six retained NativeAOT reports record 30 warm-ups and 200 measured frames at 960×640. `SceneRunnerTests` exercises missing, duplicate and discontinuous events. `EditedCardReusesOtherLabelLayouts` checks 900 distinct cold labels against a fresh layout. The recorded edit created one native layout for the changed label and zero for its 899 siblings.

**Built matches promised.** For UI-1 and UX-1, both presets show explicit Light selected after startup, explicit Dark selected in Dark and saved System selected while displaying Dark. The persistence and bootstrap tests verify capture, reapplication and zero startup notifications. For UI-2, `StandardHintPaintAndFocusRules` checks the actual draw color against the field fill. The lowest contrast ratio across the 48 combinations was 5.676 to 1. The field board preserves the entered value, focus outline, error border and disabled treatment.

**Every state is shown.** For UX-2, the field sequence shows the hint at rest and on hover, hidden or retained on focus, then hidden after typing and clearing until Tab moves focus. For UX-3, the grid shows row selection, cell and header focus, both sort directions, reset, active editing and cancellation. Keyboard tests also exercise the full three-step sort cycle. For UX-4, the visible card shows the sibling moving from y=52 to y=73 after wrapping and to y=116 under the width constraint. The equal-width edit changes the displayed value while keeping the sibling at y=49. OP-1 includes all three launch sizes, both presets in both explicit modes, mixed-script input, emoji and a 150-character unbroken value.

**Deviations are cited.** The proof identifies app zoom and window test scales as the basis for geometry checks above 100%. The enlarged captures identify 96 DPI and their zoom factor. Physical monitor transitions remain untested. The proof also identifies directed keyboard messages, and the recorded focus changes and sorting tests support the control-level keyboard claims.

**Disputed items.** None.

Verdict: ship 383c8976a826a1fe
