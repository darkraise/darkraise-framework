# Auto run: editor-tool-cursors

**Source:** items the auto run for `docs/superpowers/specs/2026-10-22-editor-tool-cursors-design.md` deferred
**Covers:** docs/superpowers/specs/2026-10-22-editor-tool-cursors-design.md

| # | Item | Assigned | Acceptance | State | Note |
|---|---|---|---|---|---|
| 1 | Task 3 minors: ApplyCursorNow doc should say 'hovered (deepest hit) control'; no test for a window with no input router | - | - | deferred | final review: leave |
| 2 | Task 4 minors: delivery order (hovered before ancestors) untested; a router-held removed hovered control untested against NoteModifierKey | - | - | deferred | final review: leave |
| 3 | Task 8 minors: middle-button pan test lacks a CustomCursor non-null assert; apply-once assertions do not show who applied | - | - | deferred | final review: leave |
| 4 | Final review: a failed cursor build is traced only to the debugger and never retried (ToolCursorCache _failed marker is permanent) | - | - | deferred | final review: parked, spec design; main transient cause (uninitialised Direct2D) fixed |
| 5 | Final review: Window.PointerInClient treats a failed native pointer call as outside the client; TipFor returns the plain cross for an unmapped tool id | - | - | deferred | final review: parked, next pointer move corrects it; table tests pin the mapped ids |
| 6 | Final review: ToolCursorCache is not IDisposable and test cursors are never disposed; canvas relies on workspace teardown to unsubscribe | - | - | deferred | final review: parked, shared cache is bounded and process-lifetime |
| 7 | Final review: modifier keys are not delivered when keyboard focus is in a non-EDIT native window (cursor swaps on next pointer event) | - | - | deferred | final review: leave; worth a doc sentence on OnModifierKeysChanged |
