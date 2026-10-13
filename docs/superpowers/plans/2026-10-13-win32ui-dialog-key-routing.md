# Dialog Enter/Escape Key Routing Implementation Plan

> **DRAFT, 2026-10-13.** Planning research is complete; the task bodies are outlines. Not linted,
> not reviewed, register row 144 not yet set to `planned`. The next session turns each outline into
> a full task (complete code, exact commands), adds the assignment lines, runs `plan-lint` and the
> plan review, then hands off for execution. Delete this note when that is done.

> **For agentic workers:** REQUIRED SUB-SKILL: the skill the **Execution:** line names — dr-superpowers:subagent-driven-development for `subagent`, dr-superpowers:executing-plans for `inline`. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Give the focused control Enter and Escape before a dialog acts on them, and give both dialog types a default action on Enter.

**Architecture:** `WindowDialog` stops pre-empting in `HandleMessage` and acts from an `OnKeyDown` override the router reaches last. The router bounds Enter and Escape at the topmost focus scope. `TextBox` forwards an unhandled Enter from its native EDIT the way it already forwards Escape.

**Tech Stack:** C# / .NET 10, `Darkraise.Win32UI`, xUnit v3 on Microsoft Testing Platform.

**Spec:** docs/superpowers/specs/2026-09-04-win32ui-dialog-key-routing-design.md

**Execution:** inline — `claude --model sonnet --effort high` — 2 of 9 tasks are heavy (Tasks 1 and 5) and are delegated; the rest are self-implemented

**Parallelism:** sequential — one chain through the router, the two dialog types and `TextBox`

## Global Constraints

- No test creates a window handle. Headless pattern: `var router = new InputRouter(window); window.SetInputRouterForTest(router);`, then `router.SetFocus(control)` and `router.HandleKeyDown(vk)`. A control outside a shown window gets `OwnerWindow = window` and `IsVisualNode = true` by hand (see `KeyBubblingTests`, `FocusScopeTests`, `ModalDialogClosePathTests`).
- Win32UI test classes carry `[Collection("ThemeManager")]` and call `ThemeManager.Initialize()` in the constructor. A test that drives `Window.HandleMessage(WM_KEYDOWN, …)` or `DispatchPreviewChord` goes in `[Collection("UiZoom")]` instead: `AppPreviewKeyDownTests` sets a static hook that swallows keys.
- Run tests with `tools/test.sh --project win32ui <filter text>` while iterating; never `dotnet test` raw. Format with `csharpier format <files>` (not `dotnet csharpier`).
- `TreatWarningsAsErrors` is on in `Darkraise.Win32UI` and the Imaging editor.
- Comments: none unless the why is non-obvious. Commits: conventional, local only, no push.
- Key codes in existing files are written the way that file already writes them (`0x0D`/`0x1B` literals with a `// VK_…` comment in `ModalDialog`, `VirtualKeys.Return`/`VirtualKeys.Escape` where `Darkraise.Win32UI.Core` is imported).

## Contracts

- `InputRouter.HandleEnter(Control? bubbleStart) : bool` (internal) — Task 1 produces; Task 5 consumes.
- Enter and Escape stop at `InputRouter.CurrentFocusScope` (Task 1); every later task's tests rely on it.
- `WindowDialog.CancelButton : Button?` (public) — Task 2 produces; Tasks 6 and 9 consume.
- `TextBox.SubmitConsumesEnter : bool` (public, default true), `TextBox.HandleEnterKey() : bool`, `TextBox.HandleEnterKeyDown(bool shift, bool ctrl) : bool`, `TextBox.SwallowsEnterChar(bool shift, bool ctrl) : bool`, `TextBox.TakePendingEnterCharSwallow() : bool` (all internal except the property) — Task 5 produces.
- `NumberInput.SubmitConsumesEnter : bool` (public, default false) — Task 5 produces; Task 9 consumes.
- `WindowDialog.InitialFocusTarget() : Button?` and `WindowDialog.PlaceInitialFocus()` (internal) — Task 6 only.

## Assumptions (evidence)

Verified against master `9343bc85` on 2026-10-13 unless marked.

- `codex off — plugin-not-enabled` (executor gate probe, 2026-10-13): the plan is Claude-only, no `**Executor:**` lines.
- A headless `WindowDialog` closes synchronously: `RequestClose(result)` → `Close(result)` → `CompleteClose` because `Handle` is zero, so `dialog.Result` is assertable (`WindowDialog.Close`).
- `KeyChord.KeyCode` is the virtual key (`LassoToolController`: `chord is { KeyCode: 0x0D }`).
- `IDismissibleOverlay` has one member, `Control? DismissForEscape()`; `InputRouter.PushOverlay` registers a fake.
- `Window.Closing` is `Action<WindowClosingEventArgs>` with `Cancel`; `ModalDialog.Closing` is `Action<DialogClosingEventArgs>`.
- `AlertDialog` never touches `Buttons` or `DefaultButton` (`rg Buttons|DefaultButton AlertDialog.cs`: no hit), so `DefaultButton` stays null.
- `WindowDialog` has `_closed` and `_closePending`; `ModalDialog` has `_closePending` and `IsOpen`.
- `FocusManager.GetNextFocusable(scope, null, false)` returns the scope itself when it is focusable (`FocusScopeTests.PushFocusScope_ScopeRootItselfFocusable_BecomesInitialFocus`).
- Test seams that exist: `WindowDialog.ContentRoot`, `ModalDialog.OnKeyDownForTest`, `TextBox.RaiseSubmittedForTest`, `NumberInput.InputBox` / `SetTextForHostTest`, `DataGrid.NumberEditorForTest`, `FileBrowserView.ListForTest` / `EntriesForTest` / `NameBoxForTest`, `ListBox.SelectFromClickForTest(row, ctrl, shift)`.
- Demo page labels for `tools/capture.sh`: `WindowDialog` and `Dialog`.
- unverified — Task 2 verifies it: `WindowDialog.HandleMessage(WM_KEYDOWN, …)` runs headless once a router is set (`Window.HandleMessage`'s arm uses `_inputRouter` unguarded). Fallback if it throws: call `dialog.DispatchPreviewChord(new KeyChord(key, false, false, false))` and, when unclaimed, `router.HandleKeyDown(key)`.

### Findings that go beyond the approved spec (owner to confirm; each is an Assumption line in the final plan)

1. **Forward guard.** The spec skips the EDIT forward when the `Submitted` handler disposed the box. The plan also skips it when the handler moved focus off the box (`router.FocusedControl != this`). Evidence: `DataGrid`'s inline number editor and the editor's `ValueField` both wire `NumberInput.Submitted` to a handler that ends the edit and returns focus; without this their Enter would continue to ancestors once `NumberInput` forwards.
2. **`Collapsible` (new Task 4).** `Collapsible.OnKeyDown` ends in `base.OnKeyDown`, and `ActivatesOnEnter` is true, so an Enter no descendant claims toggles the section. A forwarded Enter from a text field or number field inside a section would collapse it. Fix: act only when `IsFocused`. It is the only container among the 20 `ActivatesOnEnter` overrides in the three repos; the rest are leaf buttons.
3. **In-repo opt-outs.** The spec says nothing in this repo must migrate. Two one-line opt-outs are needed in Task 5: `SubmitConsumesEnter = true` on `DataGrid`'s `_editNumber` and in `ValueField`'s constructor, because their `Submitted` handler is the whole action.
4. **Stale preset buttons.** `BuildContent` calls `BuildPresetFooter` only when `Footer` is null, so `new WindowDialog { Buttons = OKCancel, Footer = x }` keeps the detached preset button in `_defaultButton`. Initial focus would land on it. Task 6 clears `_defaultButton` and `_cancelButton` when `Footer` is set.
5. **Initial focus shows the ring** (`focusVisible: true`), so the user can see which button Enter activates. The spec does not say.
6. **Sweep results** (the two sweeps the spec's Risks assigned to the plan, run 2026-10-13 by `rg "override bool OnKeyDown"` filtered for the key, across framework `src` and `samples`, modder `src`, darkfoto `src`):
   - Enter claimers: `CanvasControl`, `TreeView`, `ToggleSwitch`, `TimePicker`, `ResizableHandle`, `CascadeSelect`, `Calendar`, `ComboBox`, `Collapsible`, `CodeDisplay`, `MultiSelect`, `DatePicker`, `Menu`, `ListBox`, `DataGrid`. Text fields they host are wired (`DataGrid` inline editors, `TagsInput` ghost box, `FileBrowserView` inline editors). Only `Collapsible` hosts arbitrary content.
   - Escape claimers: `CurveEditorControl`, `QuestCanvas` (modder), `CanvasControl`, `Calendar`, `CodeDisplay`, `Chart`, `CascadeSelect`, `ComboBox`, `Drawer`, `DataGrid`, `Menu`, `TabControl`, `Slider`, `MultiSelect`, `ModalDialog`, `NodeGraph`. None was found parenting a `ModalDialog` or `Drawer`; not proven for a drawer placed inside a `TabControl` page in a consumer. The full suites and the desktop checklist are the gate.

## Task index

1. Router: bound Enter and Escape at the focus scope
2. WindowDialog: act from OnKeyDown
3. ModalDialog: bind Enter to the default button
4. Collapsible: activate only when focused
5. TextBox: forward an unhandled Enter
6. Initial focus for both dialog types
7. File dialog pin and stale comments
8. Docs and changelog
9. Demo, full suites and register

---

### Task 1: Router: bound Enter and Escape at the focus scope

Score: files 1 - spec 0 - coupling 2 - risk 2 = 5 → `dr-superpowers:impl-sonnet-high` (heavy, delegated). Items: 144.

- Files: modify `src/Darkraise.Win32UI/Core/InputRouter.cs`; create `tests/Darkraise.Win32UI.Tests/DialogKeyScopeTests.cs`.
- Code: `HandleEnter` and `BubbleDialogKey` exactly as the spec's Router section, plus `private static bool IsWithin(Control control, Control scope)` walking `Parent`. `HandleKeyDown`'s last line becomes `keyCode == VirtualKeys.Return ? HandleEnter(FocusedControl) : BubbleKeyDown(FocusedControl, keyCode)`. `HandleEscape`'s last line becomes `BubbleDialogKey(bubbleStart, VkEscape)`. `BubbleKeyDown` stays static and untouched.
- Tests (a `KeyProbe : ContainerControl` recording keys, and a `ProbeWindow : Window` overriding `OnKeyDown` to record): Enter and Escape with nothing focused reach the window; key `0x41` with nothing focused is still dropped; Enter and Escape inside a pushed scope stop at the scope; `0x41` inside a scope still reaches the window; focus stranded outside a scope starts at the scope; nothing focused with a scope open starts at the scope; focus inside a detached root ends there; a claiming control stops the bubble.
- Then run the whole Win32UI suite. If an existing test asserts that an unclaimed Enter or Escape leaves an open scope, stop and report it; do not edit it.

### Task 2: WindowDialog: act from OnKeyDown

Score: files 1 - spec 0 - coupling 1 - risk 2 = 4 → `dr-superpowers:impl-sonnet-medium`. Items: 144.

- Files: modify `src/Darkraise.Win32UI/Controls/WindowDialog.cs`, `tests/Darkraise.Win32UI.Tests/WindowDialogFooterTests.cs`; create `WindowDialogKeyTests.cs` and `WindowDialogPreviewKeyTests.cs` (the latter in `[Collection("UiZoom")]`).
- Code: delete the `WM_KEYDOWN` arm at the top of `HandleMessage`; add the `OnKeyDown` override exactly as the spec's `WindowDialog` section; add `public Button? CancelButton { get; set; }` beside `DefaultButton` and rewrite `DefaultButton`'s summary (it no longer says the key-routing work adds its Enter semantics).
- Rewrite `ACustomFooterMakesButtonsInertForKeys` and `EscapeMapsToCancelOnEveryPreset` to drive `router.HandleKeyDown` instead of `HandleMessage`.
- New tests: Enter per preset (OK→OK, OKCancel→OK, YesNo→Yes, YesNoCancel→Yes); Escape→Cancel; non-dismissible Escape does nothing; a focused Cancel button claims Enter (find it with the `Descendants(d.ContentRoot)` helper); custom footer clicks `DefaultButton` / `CancelButton`; disabled and hidden nominated buttons are skipped; busy suspends both keys; a `Closing` veto keeps it open; after `Close(OK)` Enter does not click the default again; a fake `IDismissibleOverlay` claims Escape first.
- Preview hook test (red before the arm is deleted): a `PreviewKeyDown` hook on an OKCancel dialog is offered `0x0D` and `0x1B` through `dialog.HandleMessage(NativeConstants.WM_KEYDOWN, (IntPtr)key, IntPtr.Zero)` and, returning true, leaves `Result` at `None`; returning false, the dialog acts.

### Task 3: ModalDialog: bind Enter to the default button

Score: files 1 - spec 0 - coupling 1 - risk 1 = 3 → `dr-superpowers:impl-sonnet-medium`. Items: 144.

- Files: modify `src/Darkraise.Win32UI/Controls/ModalDialog.cs`, `tests/Darkraise.Win32UI.Tests/AlertDialogTests.cs`; create `ModalDialogKeyTests.cs`.
- Code: the Enter arm from the spec after the Escape arm in `OnKeyDown` (`0x0D // VK_RETURN`, `IsOpen && !_closePending && !IsBusy && DefaultButton is { Enabled: true, Visible: true }`); rewrite `DefaultButton`'s summary.
- Tests: use a focusable non-claiming probe as `Content`, because a preset with no focusable body puts initial focus on Cancel, which claims Enter. Preset Enter → `Result == OK`; nominated button clicked; disabled, hidden, busy, closed, and no default → nothing; a focused Cancel claims Enter.
- `AlertDialogTests` (its `Arrange` and `Footer` helpers): `DefaultButton` is null and Enter with `router.SetFocus(null)` neither confirms nor closes; Enter on the initially focused Cancel closes without `Confirmed`; Enter from the type-to-confirm variant with focus cleared does not confirm.

### Task 4: Collapsible: activate only when focused

Score: files 1 - spec 0 - coupling 0 - risk 1 = 2 → `dr-superpowers:impl-sonnet-low`. Items: 144.

- Files: modify `src/Darkraise.Win32UI/Controls/Collapsible.cs`; add tests to the existing Collapsible test file.
- Code: `OnKeyDown` returns false at once when `!IsFocused`. Test: a focusable probe inside the body, focused through a router; Enter and Space leave `IsOpen` unchanged; with the Collapsible itself focused they still toggle.

### Task 5: TextBox: forward an unhandled Enter

Score: files 2 - spec 0 - coupling 1 - risk 2 = 5 → `dr-superpowers:impl-sonnet-high` (heavy, delegated). Items: 144.

- Files: modify `src/Darkraise.Win32UI/Controls/TextBox.cs`, `NumberInput.cs`, `DataGrid.Editing.cs`, `src/Darkraise.Imaging.Editor/Controls/ValueField.cs`; create `tests/Darkraise.Win32UI.Tests/TextBoxEnterForwardingTests.cs`; add one assertion to a `DataGridNumberEditTests` case and one to `tests/Darkraise.Imaging.Editor.Tests/Controls/CanvasFocusTests.cs` or a sibling.
- Code decided:

```csharp
private const int VkLineFeed = 0x0A;
private bool _pendingEnterCharSwallow;

public bool SubmitConsumesEnter { get; set; } = true;

internal bool HandleEnterKey() =>
    (OwnerWindow ?? FindOwnerWindow())?.InputRouter?.HandleEnter(this) == true;

internal bool HandleEnterKeyDown(bool shift, bool ctrl)
{
    if (!EnterSubmits(IsMultiline, SubmitOnEnter, shift, ctrl))
        return false;

    bool submitted = false;
    if (Submitted is { } submit)
    {
        SyncAndInvalidate();
        submit();
        submitted = true;
    }
    bool forwarded = (!submitted || !SubmitConsumesEnter) && StillHoldsFocus() && HandleEnterKey();
    _pendingEnterCharSwallow = submitted || forwarded;
    return _pendingEnterCharSwallow;
}

// A handler that disposed this box or moved focus off it has finished the gesture.
private bool StillHoldsFocus() =>
    !IsDisposed && ReferenceEquals((OwnerWindow ?? FindOwnerWindow())?.InputRouter?.FocusedControl, this);

internal bool TakePendingEnterCharSwallow()
{
    bool pending = _pendingEnterCharSwallow;
    _pendingEnterCharSwallow = false;
    return pending;
}

internal bool SwallowsEnterChar(bool shift, bool ctrl) =>
    TakePendingEnterCharSwallow() || (EnterSubmits(IsMultiline, SubmitOnEnter, shift, ctrl) && Submitted is not null);
```

- `EditSubclassProc`: the `WM_KEYDOWN` branch clears `_pendingEnterCharSwallow` first, and its Enter case becomes `if (owner.HandleEnterKeyDown(shift, ctrl)) return IntPtr.Zero;`. In `WM_CHAR` the `ch == VkReturn` case calls `SwallowsEnterChar`, and a new `else if (ch == VkLineFeed && charOwner.TakePendingEnterCharSwallow())` follows it. Keep the else-if chain's order so `CharacterFilter` still sees every other character. The keydown clear has no headless seam; the desktop checklist covers it.
- `NumberInput`: `_input = new TextBox { Flat = true, SubmitConsumesEnter = false }` and a public `SubmitConsumesEnter` passthrough. `DataGrid._editNumber` and `ValueField` set it to true.
- Tests: unwired Enter reaches an ancestor; nobody claims → not handled and nothing pending; wired consumes by default; wired with `SubmitConsumesEnter = false` also forwards; a handler that moves focus away is not forwarded; a handler that removes the box is not forwarded; textarea plain Enter is left alone and Ctrl+Enter forwards; the swallow is taken once; `NumberInput` commits then forwards; a text box in a `ModalDialog` with a default button clicks it; a text box in an OKCancel `WindowDialog` gives `OK` on Enter and `Cancel` on `HandleEscapeKey()`.

### Task 6: Initial focus for both dialog types

Score: files 1 - spec 0 - coupling 1 - risk 1 = 3 → `dr-superpowers:impl-sonnet-medium`. Items: 144.

- Files: modify `WindowDialog.cs`, `ModalDialog.cs`; create `tests/Darkraise.Win32UI.Tests/DialogInitialFocusTests.cs`.
- `WindowDialog`: `private Button? _cancelButton;`, reset in `BuildPresetFooter`, set in `MakeButton` when `result == DialogResult.Cancel`; in `BuildContent`, before `var footer = Footer ?? BuildPresetFooter();`, add `if (Footer is not null) _defaultButton = _cancelButton = null;`. `InitialFocusTarget()` returns the first of `CancelButton`, `_cancelButton`, `DefaultButton`, `_defaultButton` that is enabled and visible. `PlaceInitialFocus()` calls `SetFocus(target, focusVisible: true)`; `ShowCore` calls it right after `Show();`.
- `ModalDialog.GetInitialFocus()` returns `Core.FocusManager.GetNextFocusable(Content, null, false)` when `Content` is not null, else an enabled, visible `DefaultButton`, else null. Rewrite its summary.
- Tests: target per preset (OK→OK button, OKCancel→Cancel, YesNo→Yes, YesNoCancel→Cancel, none→null); custom footer with `CancelButton`, with only `DefaultButton`, with a disabled `CancelButton`; `Buttons` then `Footer` in one initializer targets the nominated button, not the stale preset one; `PlaceInitialFocus` on a wired headless dialog focuses Cancel with the ring. Modal: body-first even when `Footer` was assigned before `Content`; no focusable body → `DefaultButton`; neither → the existing first-focusable walk.

### Task 7: File dialog pin and stale comments

Score: files 1 - spec 0 - coupling 1 - risk 0 = 2 → `dr-superpowers:impl-sonnet-low`. Items: 144.

- Files: modify `tests/Darkraise.Win32UI.Tests/FilePickerFactoryTests.cs`, and comments only in `src/Darkraise.Win32UI/Dialogs/InputDialog.cs`, `FileBrowserView.cs` (`BuildNameRow`), `DialogModalHost.cs` (class summary).
- Pins, through a router on `picker.Dialog` after `picker.View.IsVisualNode = true; ContainerControl.PropagateVisualMode(picker.View); picker.View.ArrangeOverride(new Rectangle(0, 0, 900, 600));`: Enter on a folder row navigates (`CurrentDirForTest`) and leaves the dialog open; Enter on a file row confirms in Open mode and fills the name box in Save mode; Enter with nothing focused leaves `Result` at `None`; Escape with the list focused closes with `Cancel`. Find rows by name in `EntriesForTest`. These are pins and pass when written.
- `Window.PreviewKeyDown`'s summary already states the new behaviour; leave it.

### Task 8: Docs and changelog

Score: files 1 - spec 0 - coupling 0 - risk 0 = 1 → `dr-superpowers:impl-sonnet-low`. Items: 144.

- `docs/win32ui/design/modals.md`: the three "Keyboard & accessibility" paragraphs (ModalDialog near line 76, WindowDialog near line 392, themed dialogs near line 461). WindowDialog's becomes "Enter activates the focused button, else the default (visually primary) button".
- `CHANGELOG.md` under `## [Unreleased]`: Added (`WindowDialog.CancelButton`, `TextBox.SubmitConsumesEnter`, `NumberInput.SubmitConsumesEnter`); Changed (the spec's eight behaviour changes, plus `Collapsible` no longer toggling on a descendant's Enter).
- The final plan gives every paragraph verbatim.

### Task 9: Demo, full suites and register

Score: files 1 - spec 0 - coupling 1 - risk 0 = 2 → `dr-superpowers:impl-sonnet-low`. Items: 144.

- `samples/Darkraise.Win32UIDemo/Demos/WindowDialogDemos.cs`: a section, with the code overload of `Section`, whose trigger opens a dialog with a custom footer nominating `DefaultButton` and `CancelButton`. `ModalDemos.cs`: `BuildFormDialog` gains a `NumberInput` field and nominates "Save changes" as `DefaultButton` (its `DialogFooter` helper returns the row, so build the two buttons inline).
- `tools/capture.sh --mode dark,light WindowDialog Dialog`, then open the four PNGs.
- `tools/test.sh --project all` in the background with a timeout; all three suites green.
- `scripts/register set docs/superpowers/registers/2026-10-09-cross-platform.md 144 verify --note "…"` naming the live checks owed on the row 153 desktop session: Enter and Escape on each themed dialog, a combo box open inside a `WindowDialog`, a text field and a number field in a dialog with a default button, a modal open inside a `WindowDialog`, a held Enter after a swallowed one in a text field.
