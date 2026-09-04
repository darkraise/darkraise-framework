# Dialog Enter/Escape key routing — design

Date: 2026-09-04
Repo: `darkraise-framework`, with a follow-on migration in `darkraise-modder`
Status: revision 2. Split out of the footer contract spec after two review rounds; revision 2
rewrites the mechanism after round 3 found the original one impossible. Awaiting owner review.
Depends on: `2026-09-04-win32ui-dialog-footer-contract-design.md`, which must land first.

## Why

`WindowDialog` intercepts Enter and Escape in `HandleMessage` **before** `Window` routes the key to
the focused control (`WindowDialog.cs:835-850`, ahead of `Window.cs:1159-1207`). Everything below
follows from that.

- **Enter on a focused Cancel button commits OK.** `Button` already claims Enter through the normal
  path — `Control.OnKeyDown` activates on `VkReturn` when `ActivatesOnEnter` (`Control.cs:1341-1347`),
  and `Button` overrides that to `!_isBusy` (`Button.cs:19`) — but the key never arrives. Cancel is
  added to the preset row first (`WindowDialog.cs:428`), so Tab lands on it, and `modals.md:390` asks
  for initial focus there precisely so a reflexive Enter is safe. Today it fires OK instead. This is
  also why the footer contract spec declines to set initial focus: doing so before this lands would
  put a visible focus ring on the button Enter does not activate.
- **Escape with an open dropdown discards the dialog.** `WindowDialog.cs:841` pre-empts
  `InputRouter.HandleEscape` and its overlay stack (`InputRouter.cs:335, 398-422`), so Escape closes
  the dialog rather than the combo list the user meant to dismiss.
- **Enter in a text field reaches nothing.** `TextBox.OnGotFocus` moves OS focus to the native EDIT
  child (`TextBox.cs:1082`), after which keys arrive at `EditSubclassProc` (`TextBox.cs:128-160`). An
  Enter with no `Submitted` wired falls through to the EDIT and beeps.

Escape from a text field is **not** part of this problem: `TextBox.cs:142` already calls
`HandleEscapeKey()`, which falls through to `InputRouter.HandleEscape` (`TextBox.cs:531-538`), and
its own doc notes that an enclosing dialog still closes on Esc from an offscreen EDIT. Only the Enter
forward is missing.

## Verified constraints

- `Control.OnKeyDown` returns a **consumed** bool (`Control.cs:1341`) and `InputRouter.BubbleKeyDown`
  walks the focused chain honouring it (`InputRouter.cs:601-606`). This is the framework's existing
  "did anyone want this key" contract; revisions 1 and 2 of the footer spec proposed a parallel
  `WantsEnterKey`, which duplicates it and is dropped.
- **`Window` discards the router's answer**: its `WM_KEYDOWN` arm calls
  `_inputRouter.HandleKeyDown((int)wParam)` and returns `IntPtr.Zero` regardless
  (`Window.cs:1205-1206`). There is no result for a subclass to inspect, which is why the mechanism
  below is an `OnKeyDown` override rather than a `HandleMessage` one.
- `Window : ContainerControl` and `WindowDialog` does `Add(_root)` (`WindowDialog.cs:126`), so
  `BubbleKeyDown` walking `c.Parent` reaches the dialog itself. `ModalDialog.cs:653-661` already uses
  exactly this shape for Escape.
- `BubbleKeyDown(null, …)` returns false **without visiting the window** (`InputRouter.cs:601-606`),
  so a dialog with nothing focused would never see the key.
- `HandleKeyDown` routes Escape separately and earlier, through `HandleEscape(FocusedControl)`
  (`InputRouter.cs:334-335`), which consults the overlay stack before bubbling.
- `ComboBox` consumes Enter in **both** states — closed it opens the list, open it commits
  (`ComboBox.cs:458-467`).
- `TextBox.EnterSubmits(multiline, submitOnEnter, shift, ctrl)` (`TextBox.cs:33-36`) already encodes
  the multi-line rules: plain Enter in a textarea inserts a newline; `SubmitOnEnter` or Ctrl+Enter
  submits.
- The WM_KEYDOWN Enter branch fires `Submitted` only when `EnterSubmits` and `Submitted is not null`
  (`TextBox.cs:131-138`); the paired WM_CHAR branch swallows `'\r'` under the same condition
  (`TextBox.cs:174-180`), and `_pendingBackspaceCharSwallow` (`TextBox.cs:186-189`) is the existing
  "keydown handled elsewhere, drop the char" pattern.
- `NumberInput` wires `Submitted` **unconditionally** (`NumberInput.cs:45`, commented "COMMIT before
  Submitted forwards"), so any rule of the form "forward only when `Submitted` is unwired" would
  block Enter in every numeric field.
- `Button.OnClick` is `protected internal` (`Button.cs:494`) and busy-guarded (`:499`).
- `ModalDialog` handles **only** Escape (`ModalDialog.cs:653-661`); no dialog type binds Enter to a
  default button anywhere. `modals.md:73` requires that it does.
- `WindowDialog.cs:837` gates its arm on `!IsBusy`, so while busy the key already falls through to
  routing — busy suspends the dialog's own actions, not routing.

## Decisions

1. **The focused chain gets both keys first.** `WindowDialog` stops pre-empting and instead overrides
   `OnKeyDown`, which the router reaches only after every focused control has declined. No new
   virtual is introduced; the consumed-bool contract is the mechanism.
2. **The native EDIT forwards unhandled Enter.** Escape already forwards; only Enter is new.
3. **A wired `Submitted` may commit and still forward**, opt-in per control, so `NumberInput` is not
   a dead zone.
4. **`DefaultButton` and `CancelButton` gain their key semantics here.** The footer spec declares
   `DefaultButton` on both dialog types as the busy-spinner target; this spec adds `CancelButton` and
   makes both act on keys.
5. **`ModalDialog` binds Enter too**, which no spec previously owned.
6. **A closed, focused ComboBox keeps Enter** — it opens its list, as today.

## Design

### `WindowDialog`

Delete the `WM_KEYDOWN` arm at `WindowDialog.cs:835-850` and override `OnKeyDown` instead:

```csharp
protected internal override bool OnKeyDown(int keyCode)
{
    if (base.OnKeyDown(keyCode))
        return true;
    if (IsBusy)                                  // the dialog's own actions suspend; routing already ran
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

The `Enabled`/`Visible` test is load-bearing, not defensive. `Button.OnClick` guards only `_isBusy`
(`Button.cs:494-503`), so calling it directly bypasses the two checks that make a disabled button
unclickable today: `FocusManager.CollectFocusable` skips `!Enabled` (`FocusManager.cs:41-42`) and the
mouse path tests `target.Enabled` (`InputRouter.cs:220`). Without the guard, a validation-disabled OK
button would fire on Enter — the precise failure this whole line of work exists to prevent.

`RequestClose` comes from the footer contract spec, so the veto still applies.

**Null focus.** `BubbleKeyDown(null, …)` never reaches the window, so with nothing focused the
dialog would go deaf. When `start` is null, `InputRouter.BubbleKeyDown` begins at
`CurrentFocusScope` (`InputRouter.cs:569`) — **not** at the window's content root. The scope is the
topmost modal when one is pushed and the window otherwise, which is the only start that stays
correct with a `ModalDialog` open inside a `WindowDialog`: bubbling from the window root would walk
straight past the modal and act on the dialog behind it, since a `ModalDialog` is a child of the
window rather than an ancestor of it.

Reaching this at all is unlikely — `PushFocusScope` places focus on the first focusable
(`InputRouter.cs:492-496`) — but the null case must not resolve to the wrong dialog.

**Escape's separate path.** `HandleKeyDown` sends Escape to `HandleEscape(FocusedControl)`
(`InputRouter.cs:334-335`), which checks the overlay stack and then bubbles. An Escape that an open
dropdown claims is consumed there, exactly as wanted; an unclaimed one bubbles into `OnKeyDown`
above. No change to `HandleEscape` beyond the null-start rule.

### `ModalDialog`

Add the Enter arm beside the existing Escape one:

```csharp
if (keyCode == VirtualKeys.Return && !IsBusy && DefaultButton is { Enabled: true, Visible: true } d)
{
    d.OnClick();
    return true;
}
```

This satisfies `modals.md:73` and gives the footer spec's `ModalDialog` presets a working default
action. The `Enabled`/`Visible` test matters more here than on `WindowDialog`:
`AlertDialog.UpdateConfirmEnabled` (`AlertDialog.cs:316-318`) disables the confirm button until the
type-to-confirm text matches, and a preset will nominate that button as `DefaultButton`.

### EDIT forwarding

`TextBox` gains a forward mirroring the existing `HandleEscapeKey`:

```csharp
internal bool HandleEnterKey() =>
    (OwnerWindow ?? FindOwnerWindow())?.InputRouter?.HandleEnter(this) == true;

/// <summary>Whether a wired Submitted consumes Enter (default) or commits and lets it through.</summary>
public bool SubmitConsumesEnter { get; set; } = true;
```

The WM_KEYDOWN Enter branch becomes: when `EnterSubmits(...)` is true, fire `Submitted` if wired;
then, if `Submitted` was unwired **or** `SubmitConsumesEnter` is false, call `HandleEnterKey()`. If
either the submit or the forward handled the key, set a `_pendingEnterCharSwallow` flag and return
`IntPtr.Zero`. When `EnterSubmits` is false — a plain Enter in a textarea — nothing changes and the
EDIT inserts its newline.

The WM_CHAR branch swallows `'\r'` when `_pendingEnterCharSwallow` is set, clearing it, in addition
to its current condition. Without this a forwarded Enter still reaches the EDIT and beeps.

`HandleEnter(Control)` is added to `InputRouter` beside `HandleEscape`, setting
`_lastInputWasKeyboard` (as `HandleEscape` does at `InputRouter.cs:402`) before bubbling. Calling
`BubbleKeyDown` directly would skip that, so a vetoed close whose handler moves focus would paint a
mouse-style ring-less focus after a keyboard gesture.

`NumberInput` sets `SubmitConsumesEnter = false` alongside its `Submitted` wiring
(`NumberInput.cs:45`), so Enter commits the value **and** activates the dialog's default — which is
what its existing "COMMIT before Submitted forwards" comment already anticipates. Every other
consumer keeps today's behaviour by default, so a search box whose `Submitted` runs a search still
consumes Enter rather than also closing its dialog — `ScriptSearchPanel.cs:92` is exactly that case
and must keep consuming.

### Focus

With routing correct, `modals.md:390` becomes safe and `WindowDialog` sets initial focus on the
safest button — `CancelButton`, else the preset's Cancel, else `DefaultButton` — via
`Window.SetFocus` (`Window.cs:166`). Footer-first DFS (`WindowDialog.cs:339-348`,
`FocusManager.cs:39-52`) already produces the right order, so no reordering is needed.

`ModalDialog`'s default `GetInitialFocus()` (`ModalDialog.cs:151`) returns the first focusable body
control, else the default footer button, per `modals.md:73`; body-before-footer is enforced in
`PerformLayout` the way the × is already forced last (`ModalDialog.cs:559-565`). `AlertDialog`'s
existing override is untouched.

## Migration

`ScriptObjectDialog` adopts `Buttons = DialogButtons.OKCancel` with `ConfirmText`/`CancelText`, drops
the custom footer the footer spec gave it, and keeps acceptance gated on `Closing`. The read-only
path uses `DialogButtons.OK` with `ConfirmText = "Close"`.

**The migration must also set `SubmitConsumesEnter = false` on the node editor's field boxes**, at
`ScriptFieldEditors.cs:90` and `:281`. Both wire `Submitted += CommitText` on a plain `TextBox`, so
with the default of `true` Enter would commit the field and stop there, never reaching the dialog —
and Enter-to-accept, the whole point of this spec for the origin bug, would not work. The modder
contains **no** `NumberInput`, so that control's flip does nothing here; these two boxes are the
real case.

`ScriptNoteEditor.cs:69, 94` are left consuming: that dialog's rows write as they go and it has only
a Close button, so there is no default action for Enter to reach.

With that, Enter accepts from any field in the node editor, and Escape cancels without first
discarding an open dropdown.

## Risks

- **This changes an input path used by every dialog in both repos.** A control that already consumed
  Enter or Escape keeps it; the change is that it now gets the chance to.
- **The null-start router change affects all key handling**, not just dialogs. It makes an
  unfocused window able to receive keys it currently drops — a fix, but a broad one.
- **EDIT forwarding touches a native subclass procedure**, the most delicate code in `TextBox`. The
  Escape forward and `_pendingBackspaceCharSwallow` are close precedents, which limits the novelty.
- **Dialogs that relied on Enter always closing** stop doing so once a focused control claims it.
- **`DialogModalHost.Run`**, the synchronous modal pump, has its own pre-`TranslateMessage`
  interception of both keys and is out of scope, so the codebase will briefly hold two answers to
  the same question. Worth a follow-up.

## Out of scope

- The footer, veto and result-model work — the footer contract spec.
- `DialogModalHost.Run`'s separate key interception.
