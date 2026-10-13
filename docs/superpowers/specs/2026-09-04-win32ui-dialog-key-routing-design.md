# Dialog Enter/Escape key routing — design

Date: 2026-09-04, revised 2026-10-13
Repo: `darkraise-framework`. The modder's follow-on is register row 145, a modder-repo session.
Status: revision 3. Awaiting owner review; no plan, no code.
Register: row 144 of `docs/superpowers/registers/2026-10-09-cross-platform.md`.
Depends on: `2026-09-04-win32ui-dialog-footer-contract-design.md`, which has landed.
**Execution strategy:** sequential — one chain of dependent changes through the router, the two
dialog types and `TextBox`; no two parts are free of each other's files.

## What revision 3 changes

Revision 2 was verified against the code on 2026-09-04. Every claim below was re-verified against
master `672e9a3d` on 2026-10-13. References are by symbol, not by line: every line number in
revision 2 had moved.

The four corrections the owner ruled:

1. **`DialogModalHost` no longer intercepts keys.** `DialogModalHost.Run` now pumps
   `MessageLoop.HandleMessageInline` and "intercepts nothing". The risk and the out-of-scope entry
   that described a second interception are deleted; there is one answer to the question, not two.
2. **The migration section named the wrong dialog type.** The modder constructs no `WindowDialog`
   and subclasses none. Its node editor dialog is a `ModalDialog` with a custom `Footer` and a
   nominated `DefaultButton` (`ScriptObjectDialog`). The section is rewritten, and its claim that
   the modder contains no `NumberInput` is withdrawn: it now contains several.
3. **Preview hooks start seeing both keys.** See "Preview hooks" below.
4. **The file dialog's Enter is pinned by a test.** See "File dialog" below.

Three defects in revision 2's mechanism, found while verifying, are also fixed here. They are
additions the owner has not ruled on:

5. **The null-focus rule could not be built as written.** `InputRouter.BubbleKeyDown` is `static`
   and has no focus scope to fall back to, and `TextBox` calls it with an explicit start. The rule
   moves to the instance methods.
6. **A modal did not stop the two keys.** `ModalDialog.OnKeyDown` and `Drawer.OnKeyDown` return
   false for a key they do not act on, so the bubble continues to the window. Once `WindowDialog`
   acts from `OnKeyDown`, an unclaimed Enter inside a modal that sits in a `WindowDialog` would
   commit the dialog behind it, and Escape on a non-dismissible or busy modal would close it.
   Revision 2 guarded this for a null focus only.
7. **`AlertDialog` does not nominate a default button**, and must not (`modals.md`: "Don't make the
   destructive button the Enter default"). Revision 2 said a preset would nominate it.

## Why

`WindowDialog.HandleMessage` acts on Enter and Escape in its own `WM_KEYDOWN` arm, **before**
`Window.HandleMessage` offers the key to the preview hooks and routes it to the focused control.
The arm's own comment says the key-routing work removes it.

- **Enter on a focused Cancel button commits OK.** `Button` claims Enter through the normal path
  (`Control.OnKeyDown` activates on Enter when `ActivatesOnEnter`, which `Button` overrides to
  `!_isBusy`), but on a preset dialog the key never arrives. This is also why the footer contract
  declined to set initial focus: a focus ring on a button Enter does not activate is worse than no
  ring.
- **Escape with an open dropdown discards the dialog.** The arm pre-empts
  `InputRouter.HandleEscape` and its overlay stack.
- **Enter in a text field reaches nothing.** `TextBox` holds OS focus in its native EDIT, so keys
  arrive at `TextBox.EditSubclassProc`, which handles Enter only when `Submitted` is wired. An
  unwired Enter falls through to the EDIT and beeps.
- **Escape in a text field does not close a `WindowDialog`.** `TextBox.HandleEscapeKey` forwards an
  unwired Escape to `InputRouter.HandleEscape`, which bubbles to the window, and the dialog acts in
  `HandleMessage`, not in `OnKeyDown`. Revision 2 said Escape from a text field was not part of the
  problem; that holds for `ModalDialog` only. `InputDialog` and `FileBrowserView` wire `Cancelled`
  by hand for this reason.
- **`ModalDialog` binds no default action.** It handles Escape only. `modals.md` requires Enter to
  activate the default action.

## Verified against master 672e9a3d

- `Control.OnKeyDown` returns a consumed bool and `InputRouter.BubbleKeyDown(start, key)` walks
  `Parent` honouring it. This is the framework's existing "did anyone want this key" contract.
- `Window.HandleMessage`'s `WM_KEYDOWN` arm runs `DispatchPreviewChord` (app zoom, then
  `AppPreviewKeyDown`, then `PreviewKeyDown`), then diverts to a focused `TextBox`'s EDIT, then
  calls `InputRouter.HandleKeyDown` and returns zero whatever the router answered. A subclass has
  no result to inspect, which is why the dialog acts from an `OnKeyDown` override.
- `WindowDialog` does `Add(_root)`, so a bubble from any content control reaches the dialog.
- `InputRouter.HandleKeyDown` sends Escape to `HandleEscape(FocusedControl)` before anything else,
  offers Enter to an open menu overlay, then ends in `BubbleKeyDown(FocusedControl, key)`.
  `BubbleKeyDown(null, …)` returns false without visiting anything.
- `HandleEscape` cancels an armed key activation, then dismisses the topmost overlay, then bubbles.
- `InputRouter.CurrentFocusScope` is the topmost pushed scope, else the window. Scopes are pushed
  by `ModalDialog`, `Drawer`, `Popover` and the `DatePicker` grid.
- A `Popover` is a detached root: a bubble that starts inside one ends at the popover.
- `ComboBox.OnKeyDown` consumes Enter in both states: closed it opens the list, open it commits.
- `ListBox.OnKeyDown` consumes Enter only when a row is selected, and raises `ItemActivated`.
- `TextBox.EnterSubmits(multiline, submitOnEnter, shift, ctrl)` encodes the multi-line rules. The
  `WM_KEYDOWN` branch raises `Submitted` only when `EnterSubmits` holds and `Submitted` is wired;
  the `WM_CHAR` branch swallows `'\r'` under the same condition. `_pendingBackspaceCharSwallow` is
  the existing "keydown handled elsewhere, drop the char" pattern.
- `NumberInput` wires `_input.Submitted += Commit` unconditionally and re-exposes `Submitted`.
- `Button.OnClick` is `protected internal` and guards only `_isBusy`. `FocusManager` skips a
  control that is not `Visible` and `Enabled`.
- `WindowDialog` keeps the preset's default button in the private `_defaultButton`; the public
  `DefaultButton` is the one a custom `Footer` nominates. `DefaultResult` is `None` when `Footer`
  is set. `RequestClose(result)` refuses while busy, closed, or with a close already pending.
  `CancelButton` does not exist.
- `ModalDialog.DefaultButton` exists and a preset footer sets it. `GetInitialFocus()` returns null,
  and the dialog, which is focusable, then takes focus itself. `AlertDialog` overrides it (Cancel, or the
  type-to-confirm input) and overrides `CanEscapeClose`.
- A control with `CapturesNativeInput` receives every key through `Window.TryDispatchNativeKey`
  before any of this. That is true today and stays true.
- `WindowDialogFooterTests` drives the current arm through `dialog.HandleMessage(WM_KEYDOWN, …)`.

## Decisions

1. **The focused chain gets both keys first.** `WindowDialog` stops pre-empting and overrides
   `OnKeyDown`, which the router reaches only after every focused control has declined. The
   consumed-bool contract is the mechanism; no new virtual is introduced.
2. **The native EDIT forwards unhandled Enter**, as it already forwards Escape.
3. **A wired `Submitted` may commit and still forward**, opt-in per control.
4. **`DefaultButton` and `CancelButton` gain their key semantics here.** `CancelButton` is new on
   `WindowDialog`.
5. **`ModalDialog` binds Enter to `DefaultButton`.**
6. **A closed, focused `ComboBox` keeps Enter**: it opens its list, as today.
7. **An unclaimed Enter or Escape stops at the topmost focus scope.** New in revision 3.
8. **A preview hook on a `WindowDialog` is offered both keys and may swallow them.** New in
   revision 3; a consequence of decision 1, accepted rather than worked around.
9. **The file dialog nominates no default button.** New in revision 3.

Decision 7 has a narrower alternative: make `ModalDialog` and `Drawer` return true for both keys
while open. It was not chosen because it repeats the rule in each scope owner, leaves a focus
stranded outside the scope unhandled, and still needs the scope for the null-focus case. One rule
in the router covers all three.

## Design

### Router

`InputRouter` gains `HandleEnter` beside `HandleEscape`, and both end in one scope-bounded bubble:

```csharp
internal bool HandleEnter(Control? bubbleStart)
{
    _lastInputWasKeyboard = true;
    return BubbleDialogKey(bubbleStart, VirtualKeys.Return);
}

private bool BubbleDialogKey(Control? start, int keyCode)
{
    var scope = CurrentFocusScope;
    if (start is null || (scope != _window && !IsWithin(start, scope) && IsWithinScope(start, _window)))
        start = scope;
    for (var c = start; c is not null; c = c.Parent)
    {
        if (c.OnKeyDown(keyCode))
            return true;
        if (ReferenceEquals(c, scope))
            return false;
    }
    return false;
}
```

`IsWithin(control, scope)` is true when `scope` is `control` or one of its `Parent` ancestors.

- `HandleKeyDown` routes Enter to `HandleEnter(FocusedControl)` where it calls `BubbleKeyDown`
  today, after the Tab and menu-overlay steps, which are unchanged. Every other key keeps the
  unbounded `BubbleKeyDown`.
- `HandleEscape` replaces its final `BubbleKeyDown` with `BubbleDialogKey`. The armed-activation and
  overlay-stack steps are unchanged.
- **Null focus.** With nothing focused the bubble starts at the scope: the topmost modal when one
  is open, the window otherwise. Today the key is dropped.
- **Stranded focus.** A start outside an open scope is treated as null, so a key cannot act on what
  lies behind a modal.
- **Detached roots.** A start inside a `Popover` still ends at the popover, as today.
- `BubbleKeyDown` stays `static` and unchanged for its other callers.

### `WindowDialog`

Delete the `WM_KEYDOWN` arm in `HandleMessage` and override `OnKeyDown`:

```csharp
protected internal override bool OnKeyDown(int keyCode)
{
    if (base.OnKeyDown(keyCode))
        return true;
    if (IsBusy || _closed || _closePending)
        return false;

    if (keyCode == VirtualKeys.Return)
    {
        if (DefaultButton is { Enabled: true, Visible: true } d)
        {
            d.OnClick();
            return true;
        }
        return DefaultResult != DialogResult.None && RequestClose(DefaultResult);
    }

    if (keyCode == VirtualKeys.Escape && Dismissible)
    {
        if (CancelButton is { Enabled: true, Visible: true } c)
        {
            c.OnClick();
            return true;
        }
        return RequestClose(CancelResult);
    }

    return false;
}
```

- `public Button? CancelButton { get; set; }` is added beside `DefaultButton`: the safe-exit button
  of a custom `Footer`. A preset tracks its own Cancel in a private `_cancelButton`, as it tracks
  `_defaultButton`, for initial focus only.
- The `Enabled`/`Visible` test is load-bearing. `Button.OnClick` guards only `_isBusy`, so calling
  it directly bypasses the two checks that make a disabled button unclickable (`FocusManager` and
  the pointer path). Without the test a validation-disabled OK would fire on Enter.
- The `_closed`/`_closePending` test is new in revision 3. A `Submitted` handler that closes the
  dialog and then forwards Enter (see below) would otherwise click a custom default button a second
  time before the posted `WM_CLOSE` arrives.
- A preset dialog needs no `DefaultButton`: `RequestClose(DefaultResult)` is what its default
  button's command does.
- Escape that an open dropdown claims is consumed in `HandleEscape`'s overlay step and never
  reaches this method.

### `ModalDialog`

Add the Enter arm beside the Escape one:

```csharp
if (keyCode == VirtualKeys.Return && IsOpen && !_closePending && !IsBusy
    && DefaultButton is { Enabled: true, Visible: true } d)
{
    d.OnClick();
    return true;
}
```

- A preset footer already sets `DefaultButton`, so every preset gains Enter. A custom footer gains
  it when the consumer nominates a button.
- `AlertDialog` leaves `DefaultButton` null. Enter there activates the focused button, which is
  Cancel on open, and does nothing from the type-to-confirm input. A test pins both.
- What the method returns for a key it does not act on no longer matters: the router stops at the
  scope.

### EDIT forwarding

`TextBox` gains a forward mirroring `HandleEscapeKey`, and an opt-out for a wired `Submitted`:

```csharp
internal bool HandleEnterKey() =>
    (OwnerWindow ?? FindOwnerWindow())?.InputRouter?.HandleEnter(this) == true;

/// <summary>Whether a wired Submitted consumes Enter (default) or commits and lets it through.</summary>
public bool SubmitConsumesEnter { get; set; } = true;
```

The `WM_KEYDOWN` Enter branch of `EditSubclassProc` becomes:

1. When `EnterSubmits(…)` is false (a plain Enter in a textarea), nothing changes: the EDIT inserts
   its newline.
2. Otherwise raise `Submitted` if it is wired.
3. Then call `HandleEnterKey()` when `Submitted` was unwired or `SubmitConsumesEnter` is false,
   unless the handler disposed the box.
4. When the submit or the forward handled the key, set `_pendingEnterCharSwallow` and return zero.
   Otherwise fall through, and the EDIT beeps as it does today.

The `WM_CHAR` branch swallows the Enter character (`'\r'`, or `'\n'` for Ctrl+Enter) when
`_pendingEnterCharSwallow` is set and clears it. The next `WM_KEYDOWN` also clears it, so a keystroke that produced no character cannot eat a
later one.

`NumberInput` sets `SubmitConsumesEnter = false` on its inner box beside the `Commit` wiring, and
re-exposes the property. Enter then commits the value and reaches the dialog's default, which is
what its "COMMIT before Submitted forwards" comment anticipates. A consumer whose own `Submitted`
handler is the whole action sets it back to true.

Every other consumer keeps today's behaviour by default: a search box whose `Submitted` runs the
search still consumes Enter.

### Focus

- **`WindowDialog`** sets initial focus when it is shown, before `onShown` and `Shown` run so a
  consumer's own focus call wins: `CancelButton`, else the preset's Cancel, else `DefaultButton`,
  else the preset's default, else nothing. This is `modals.md`'s "initial focus on the safest
  button", safe now that Enter activates the focused button.
- **`ModalDialog.GetInitialFocus()`** returns the first focusable inside `Content`, else
  `DefaultButton`, else null. Revision 2 reordered children in `PerformLayout` to get this; asking
  for the body's first focusable directly is smaller and leaves Tab order alone. `AlertDialog`'s
  override is untouched.

### Preview hooks

Today a `WindowDialog` acts on Escape (when dismissible) and on Enter (when a preset is in force)
before `Window.HandleMessage` runs, so `AppZoom`, `Window.AppPreviewKeyDown` and the dialog
window's own `PreviewKeyDown` never see those two keys. With the arm gone they are offered both
first, like every other key and like every plain `Window`, and a hook that returns true swallows
the key: the dialog neither closes nor commits.

This is the documented contract of both hooks ("fires for every WM_KEYDOWN before the key is
routed") and is kept. Inventory on 2026-10-13:

- Nothing in this repo, the modder or darkfoto subscribes `PreviewKeyDown` on a `WindowDialog`.
- Nothing outside this repo's tests sets `AppPreviewKeyDown`.
- The modder's two subscribers (`App.HandleGlobalChord`, `ChordCaptureSession`) and darkfoto's two
  attach to a plain root `Window`, which already offers them both keys.
- `Darkraise.Imaging.Editor` is forbidden from hooking either (`EditorAssemblyTests`).

So no current hook changes behaviour. An application that sets `AppPreviewKeyDown` and claims a
bare Enter or Escape will now also claim it on the themed dialogs; the changelog says so.

A key typed while a `TextBox` holds OS focus goes to its EDIT and reaches no hook, before and
after.

### File dialog

`FilePickerFactory` builds a `WindowDialog` with `Buttons = null` and no `DefaultButton`, and
`FileBrowserView` supplies its own footer. `modals.md` states the contract: "in the file pickers,
Enter confirms from the list and the file-name box, not from anywhere in the window".

That stays, and the picker nominates no default button. A test pins it through the router on a
picker dialog:

- Enter with the list focused on a folder row navigates into it and leaves the dialog open.
- Enter with the list focused on a file row confirms that file in Open mode, and in Save mode
  copies its name to the file-name box and leaves the dialog open.
- Enter with focus on a control that does not claim it (the navigation rail's container, or
  nothing) leaves the dialog open with no result.
- Enter in the file-name box confirms; Escape there, and in the search box, cancels the picker
  (already covered by `FileBrowserKeyWiringTests`, kept).
- Escape with the list focused cancels the picker.

The hand-wired `Cancelled` handlers in `FileBrowserView` and `InputDialog` become redundant with
the dialog's own Escape. They are left in place; only their comments, which say the dialog never
sees those keys, are corrected.

## Behaviour a consumer can see change

1. On a `WindowDialog`, the focused control gets Enter and Escape before the dialog does.
2. **A preset `WindowDialog` opens with focus on Cancel where it has one, so a reflexive Enter
   cancels an OK/Cancel or Yes/No/Cancel dialog.** Today Enter commits it. Yes/No and OK-only
   dialogs open on their default and behave as before.
3. Escape typed in a text field closes a dismissible `WindowDialog`. Today it does so only where
   `Cancelled` was wired by hand.
4. Enter typed in a text field with no `Submitted` reaches the dialog's default action. Today it
   beeps.
5. Enter in a `NumberInput` commits the value and reaches the dialog's default action.
6. A `ModalDialog` with a `DefaultButton` activates it on an unclaimed Enter.
7. An unclaimed Enter or Escape inside an open modal, drawer or popover scope no longer reaches
   controls outside it.
8. Preview hooks on a `WindowDialog` are offered Enter and Escape.

Unchanged: busy suspends the dialog's own actions and nothing else; a `Closing` handler can veto
every close these keys ask for; a native-capturing control takes every key.

## Migration

**In this repo.** Nothing must migrate. `Darkraise.Imaging.Editor`'s dialogs are `ModalDialog`s
that nominate no `DefaultButton`, so the Enter arm is inert there; the editor suite is the
regression gate for the router and `TextBox` changes. `WindowDialogFooterTests`' two key tests are
rewritten to drive the new path.

**In the modder (register row 145, a modder-repo session, not part of this work).** The node
editor's `ScriptObjectDialog` is a `ModalDialog` that already nominates `DefaultButton`, so it gains
Enter-to-accept from any control that does not claim the key the moment this lands. What that
session owes:

- `SubmitConsumesEnter = false` on the field boxes that wire `Submitted += CommitText` in
  `ScriptFieldEditors.cs` (two sites today), or Enter commits the field and stops there. Its
  `NumberInput`s forward without a change.
- A decision for each other dialog that has a `DefaultButton` and a wired `Submitted`
  (`ScriptVariableInitialValueEditor`, `ScriptNoteEditor`, `NewFileDialog`).
- `ScriptSearchPanel` keeps consuming, by default.
- Row 145 asks for a check of the chord capture's `PreviewKeyDown` hook. The inventory above
  answers it: the hook attaches to the root `Window`, which already offers it both keys, so nothing
  changes there. The row's wording can be narrowed by the modder session.

## Testing

No test creates a window handle. Every case below runs headless.

- **Router.** `HandleEnter` and `HandleEscape` on a window with: nothing focused; focus inside an
  open `ModalDialog`; focus stranded outside one; focus inside a `Drawer`; focus inside a detached
  popover. Each asserts which `OnKeyDown` was reached and that nothing behind the scope was.
- **`WindowDialog`.** Enter and Escape through the router for every preset; a custom footer with
  and without `DefaultButton`/`CancelButton`; a disabled and a hidden default; busy; a pending
  close; a focused Cancel button claiming Enter; a `Closing` veto. `HandleMessage` no longer acts
  on either key.
- **`ModalDialog`.** The Enter arm for a preset and a nominated button; disabled, hidden, busy and
  closed; `AlertDialog` pinned to no default.
- **`TextBox`.** `HandleEnterKey` beside the existing `HandleEscapeKey` tests: unwired, wired and
  consuming, wired and forwarding, textarea newline, Ctrl+Enter, a handler that disposes the box,
  and the character swallow flag's two clearing paths. The branch logic is extracted like
  `EnterSubmits` so it runs without a live EDIT.
- **`NumberInput`.** Enter commits, then reaches a dialog default; the property round-trips.
- **Preview hooks.** A hook on a headless `WindowDialog` is offered Enter and Escape and can
  swallow each.
- **File dialog.** The pin listed above.
- **Focus.** Initial focus for each preset and for a custom footer; a consumer's `onShown` focus
  wins; `ModalDialog` body-first, footer fallback.

If a headless `Window` has no router to drive, the plan adds one internal seam for it, in the
shape of `ModalDialog.OnKeyDownForTest`.

Live keys cannot be captured, so the row 153 desktop checklist gains: Enter and Escape on each
themed dialog, a combo box open inside a `WindowDialog`, a text field and a number field in a
dialog with a default button, and a modal open inside a `WindowDialog`.

## Docs and demo

- `docs/win32ui/design/modals.md`: the `WindowDialog` keyboard paragraph (Enter activates the
  focused button, else the default), the `ModalDialog` paragraph, and the themed dialogs paragraph.
- `CHANGELOG.md`: `WindowDialog.CancelButton`, `TextBox.SubmitConsumesEnter`,
  `NumberInput.SubmitConsumesEnter` under Added; the eight behaviour changes under Changed.
- XML comments that describe the old path: `WindowDialog.DefaultButton` and `IsBusy`,
  `ModalDialog.DefaultButton`, `DialogModalHost`, `Window.PreviewKeyDown`, and the two comments in
  `InputDialog` and `FileBrowserView`.
- Demo: a section on the Window Dialog page with a custom footer that nominates both buttons, and a
  form section on the Modal page with a text field, a number field and a default button.

## Risks

- **This changes an input path every dialog uses.** A control that already consumed Enter or Escape
  keeps it; the change is that it now gets the chance to.
- **Change 2 reverses what a reflexive Enter does on an OK/Cancel dialog.** It is what `modals.md`
  asks for, and it is the one change a user will notice first.
- **A forwarded Enter walks the text field's ancestors.** An ancestor that claims Enter (a list row,
  an activating card) now acts when Enter is typed in an unwired field inside it, as it already
  does for any other child. The plan sweeps `OnKeyDown` overrides that claim Enter for one that
  hosts a text field.
- **The scope boundary removes Enter and Escape from ancestors of an open drawer or modal.** The
  plan sweeps the three repos for an ancestor that relies on either key arriving from inside one.
- **EDIT forwarding touches a native subclass procedure**, the most delicate code in `TextBox`. The
  Escape forward and `_pendingBackspaceCharSwallow` are close precedents.
- **The null-focus rule lets an unfocused window receive the two keys it drops today.** A fix, but
  one that reaches every window, not only dialogs.

## Out of scope

- The footer, veto and result model: the footer contract spec, landed.
- The modder's migration: register row 145.
- Giving `Darkraise.Imaging.Editor`'s dialogs a default button.
- Tab order inside `ModalDialog`.
- Controls that capture native input.
