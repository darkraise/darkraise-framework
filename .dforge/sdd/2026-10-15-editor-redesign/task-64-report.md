# Task 64 report

## Implemented
- `src/Darkraise.Imaging.Editor/Canvas/CompareCapture.cs`: `CompareCapturePhase`, internal `CompareCapture`, verbatim from the brief.
- `EditorDocument.cs`: `DevelopCompareView` enum, `_compareView`, `CompareView` property (not persisted). The `Single` member needed a `SuppressMessage` for CA1720 (identifier contains type name), following the repo's existing pattern in `CanvasInputReducer.cs`.
- `tests/.../Canvas/CompareCaptureTests.cs`: the brief's 17 tests plus 16 added (33 total).

## Tests
- `tools/test.sh --project editor CompareCaptureTests`: 33 passed, 0 failed (after csharpier).
- `tools/test.sh --project editor EditorDocumentTests`: 14 passed.
- Build is clean under TreatWarningsAsErrors (no new warning). EditorMetricsUsageTests and warnings.sh not run (brief names neither). No new CommandId.

## TDD evidence
- RED: `tools/test.sh --project editor CompareCaptureTests` failed to build: first CA1720 on `Single` (fixed), then `CS0246 'CompareCapture' could not be found` (expected: type absent).
- GREEN: 17 passed with the brief's code; 33 passed with additions.

## Mutation results (each applied, test run, reverted)
All 29 mutants were killed. Script: scratchpad `mutate.py`; source restored after every run (git diff clean after commit).
- M01 drop enable-twice guard: EnablingTwice_StartsOneDebounce
- M02 preview counts as exact: AFrameIsExactAndFull..., OnlyTheFirstExactFullFrameIsKept, PresentingResumes...
- M03 partial dirty counts as full: AFrameIsExactAndFull..., OnlyTheFirstExactFullFrameIsKept
- M04 Leaving not withheld: FramesAreWithheld_WhileEntering_AndWhileLeaving
- M05 stride keeps padding: OnlyTheFirstExactFullFrameIsKept
- M06 revision not bumped: ASecondKeptFrame..., OnlyTheFirstExactFullFrameIsKept
- M07 Hold(true) in capture does not leave: HoldDuringACapture..., ASettleDuringLeaving..., FramesAreWithheld...
- M08 ParametersChanged never re-enters: AParameterChange_RearmsOnlyACaptureInFlight, ASupersededBeforeRequest...
- M09 Settle in flight does not leave: Settle_EndsACapture...
- M10 Dispose does not restore Off: DisposingMidCapture_PutsTheSessionBackOnOff
- M11 person's own Before not respected: ThePersonsOwnBefore_BlocksACapture
- M12 session-left branch keeps previews held: WhenTheSessionLeavesBeforeUnderTheCapture...
- M13 repaint when already stale: AnAlreadyStaleCache_DoesNotRepaintAgain (added; first run survived)
- M14 Fail keeps previews held: ARefusedBefore..., ARefusedOff...
- M15/M16 no full-frame request on enter/leave: several tests
- M17 Resume never re-arms: AViewChangeWhilePresentingResumes..., HoldDuringACapture..., WhenTheSessionLeaves...
- M18 Enabled ignores disposed: ADisposedCapture_IgnoresEveryCall
- M19 Hold release ignores current cache: ReleasingAHold_WithACurrentCache_DoesNotRecapture
- M20 Capturing presents non-exact frames: OnlyTheFirstExactFullFrameIsKept
- M21 debounce ignores hold: HoldStopsCaptures_UntilReleased
- M22 stale Before completion not dropped: ASupersededBeforeRequest_FinishingLate... (added; first run survived)
- M23 Resuming presents previews: PresentingResumes...
- M24 Invalidate acts while disabled: ADisabledCapture_KeepsItsFrameCurrent... (added; first run survived)
- M25 Leave never completes settle: hangs, killed by the 60 s timeout (counts as failing)
- M26 disable does not stop: DisablingMidCapture_TurnsCompareOff
- M27 Settle in Waiting stays Waiting: SettleDuringWaiting..., Settle_WithNothingInFlight...
- M28 kept frame not marked current; M29 view not stored: the capture and dimming tests

## Files changed
- src/Darkraise.Imaging.Editor/Canvas/CompareCapture.cs (new)
- src/Darkraise.Imaging.Editor/Canvas/EditorDocument.cs
- tests/Darkraise.Imaging.Editor.Tests/Canvas/CompareCaptureTests.cs (new)

## Self-review
Matches every brief step. Tests added beyond the brief cover: double enable, Waiting/Idle present frames, Entering/Leaving withhold, hold in Waiting/Capturing and release (with and without current cache), invalidate during Resuming, second kept frame replacing pixels, refused Off, disposed-capture inertness, dispose while Waiting, settle during Leaving/Waiting, stale enter completion.

## Concerns
- Release of the cache: `_pixels` is a managed `byte[]`, not released on `Enabled=false`, `Settle` or `Dispose` (the brief's code keeps it; there is no unmanaged resource). The brief's Settle test asserts `HasFrame` false, which is only trivially true there since no frame was stored. If Task 65 or 67 wants the memory freed on disable, that is a one-line addition they should decide.
- `DrainForTest` hangs if a re-armed debounce is pending and the test never fires it (it hung one of my tests until fixed); test-only.

## Discovered issues (not fixed)
None

## Assumptions made
- The `CA1720` suppression on `DevelopCompareView.Single` is the smallest way to keep the contract-mandated member name.

## Fix round 1 (ruling 64-b: Off asked while Before is pending)
Changed src/Darkraise.Imaging.Editor/Canvas/CompareCapture.cs only: a `_beforeRequest` task is assigned in EnterAsync from the `_setCompare(Before)` result; LeaveAsync and RestoreOffAsync first await it through a new `SettleBeforeRequestAsync` (swallows exceptions; EnterAsync reports a refused Before), then call `_setCompare(Off)`.

Tests added (CompareCaptureTests.cs), each with Before held pending via `Port.HoldCompare`: AHoldWhileBeforeIsPending_EndsOnOff, DisablingWhileBeforeIsPending_EndsOnOff, ASettleWhileBeforeIsPending_EndsOnOff, DisposingWhileBeforeIsPending_EndsOnOff.

RED (before the fix): `tools/test.sh --project editor CompareCapture --exclude-trait Category=Timing --timeout 600` total 37, failed 4, succeeded 33 (the four new tests).
GREEN: same command, total 37, failed 0. `... EditorDocument ...`: total 14, failed 0.
Mutations: removing the await in LeaveAsync fails Hold, Disable and Settle tests (3 failed); removing it in RestoreOffAsync fails only the Dispose test (1 failed). Both restored.
