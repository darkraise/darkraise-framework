# WindowDialog & ModalDialog footer contract — design

Date: 2026-09-04
Repo: `darkraise-framework`, with a follow-on migration in `darkraise-modder`
Status: revision 4. Rescoped in revision 3 after two review rounds failed on dialog key routing,
now a separate spec: `2026-09-04-win32ui-dialog-key-routing-design.md`. Revision 4 writes the veto
mechanics as code after round 3 found the prose version unimplementable. Awaiting owner review.

## Why

`ScriptObjectDialog` (the Studio node editor) renders **two button rows** and loses the user's edits
when Enter is pressed. Both follow from the framework's footer contract, not from consumer error.

A dialog that must validate before accepting cannot use the built-in footer, because preset buttons
call the unconditional `Close`. So it builds its own row inside `Content` — and silently inherits a
second, live preset footer from `Buttons`, whose default is `DialogButtons.OK`. That phantom OK
bypasses validation, and `DefaultResult` derives from `Buttons` rather than from any button that
exists, so Enter closes with `DialogResult.OK` while the accept path never runs.

`ModalDialog` has the mirror problem: no presets, so every consumer hand-rolls a footer row, and no
result model at all.

## Scope boundary

This spec makes the **footer and close contract** correct. It deliberately does **not** change how
Enter and Escape reach the dialog. Two review rounds established that the interception in
`WindowDialog.HandleMessage` is a separate defect with a wider blast radius, and it is specified in
the key-routing spec.

The node editor is fixed here regardless: with `Buttons = null` and a custom footer, the phantom row
disappears and `DefaultResult` becomes `None`, so Enter stops discarding edits. Enter-*to-accept* is
what waits for the other spec.

Consequently this spec adds `DefaultButton` **only** as the busy-spinner target. Its Enter
semantics, `CancelButton` entirely, and initial focus all belong to the key-routing spec — initial
focus because `modals.md:390` asks for focus on Cancel, which is only safe once Enter activates the
focused button rather than the preset's default result.

What this spec does **not** leave to routing is the *destination* of a close. The existing Enter and
Escape arms in `WindowDialog.HandleMessage` keep their current pre-emption here, but call
`RequestClose` instead of `Close`, so every close path honours the veto from the day this lands. The
key-routing spec later deletes those arms outright.

## Verified constraints

Every claim was read in source. Revisions 1 and 2 each carried claims that did not survive review;
what follows has been checked twice.

### The existing veto contract

- `Window.Closing` is `public event Action<WindowClosingEventArgs>?` (`Window.cs:364`).
  `WindowClosingEventArgs` is **`sealed`** (`WindowClosingEventArgs.cs:7`) and carries only `Cancel`.
- Convention (`Window.cs:351-363`): `Closing` is raised for every close the user asks for — caption
  X, Alt+F4, taskbar, `RequestClose()` — and **not** for `Close()`, the unconditional close.
  `TabControl.RemoveTabAt` / `RequestCloseTab` draw the same pair.
- A **throwing handler counts as a veto**, deliberately (`Window.cs:359-361`).
- `Close()` sets `_closeApproved = true` then posts `WM_CLOSE` (`Window.cs:773-780`).
  `RequestClose()` raises the veto, closing only on approval (`Window.cs:786-792`).
- `_closeApproved` is private (`Window.cs:370`), cleared at the teardown path (`Window.cs:1324`) and
  on handle creation (`Window.cs:480`).
- `Window`'s gate: `if (!_closeApproved && !RaiseClosing()) return IntPtr.Zero;` (`Window.cs:1322`).

### A second live defect: the caption × never raises `Closing`

`Window.HandleNcLButtonUp` handles `HTCLOSE` by calling the **unconditional** `Close()`
(`Window.cs:1754-1755`, reached from `WM_NCLBUTTONUP` at `:1072`). `Close()` sets
`_closeApproved = true`, so the gate at `Window.cs:1322` never raises `Closing`.

This contradicts the documented contract at `Window.cs:351-354`, which promises `Closing` is raised
for "the caption X". It applies to every window using the framework's own caption — `WindowDialog`
included — and it is pre-existing, not introduced by this work. It matters here because this spec's
whole premise is that a `Closing` handler gates acceptance: without fixing it, the node editor's
confirm-before-discard would ask on Escape and discard silently on the ×.

Fix, in this spec: route `HTCLOSE` through `RequestClose()` rather than `Close()`, so the caption
button asks like every other user-initiated close.

### The live defect on master

`WindowDialog.cs:852-862` overrides the `WM_CLOSE` arm and, **before** delegating to base, assigns
`Result` and calls `RestoreOwner()`. The base veto gate runs afterwards, so a vetoing handler leaves
the dialog open with its owner already re-enabled and `Result` already set.

Accurate scope of this defect: it is reachable only through a `Closing` subscriber on a
`WindowDialog`, and **no such subscriber exists in either repo** — so it is latent, with no
user-visible effect today. The knock-on that defeats the `Result == None` busy guard
(`WindowDialog.cs:856`) applies to `OKCancel`, `YesNoCancel` and custom footers; for the `OK` and
`YesNo` presets `CancelResult` is `None` (`WindowDialog.cs:476`) so `Result` stays `None` and the
guard survives. `RestoreOwner` and `CompleteClose` are both idempotent (`_ownerDisabled` at
`WindowDialog.cs:747`, `_closed` at `:821`), so reordering cannot double them. The owner-cascade
`WM_DESTROY` path never calls `RestoreOwner` at all — harmless, since the owner is going away.

### Footer construction

- `Buttons` defaults to `DialogButtons.OK` (`WindowDialog.cs:205`).
- `var footer = Footer ?? BuildPresetFooter()` (`WindowDialog.cs:316`).
- Preset buttons close unconditionally (`WindowDialog.cs:452`) at a fixed `Width = ButtonWidth`,
  `ButtonWidth = 80` (`WindowDialog.cs:58, 450`).
- `Control.Measure` clamps to `MinWidth` even over an explicit size (`Control.cs:1432-1443`), and
  `Button.MeasureOverride` already computes natural text width (`Button.cs:563-589`).
- `_defaultButton` is assigned only in `BuildPresetFooter` (`WindowDialog.cs:416, 456`); `IsBusy`
  drives only that field (`WindowDialog.cs:269`), and the doc concedes a custom footer gets no
  spinner (`WindowDialog.cs:255-260`).
- Setting both `Footer` and `Buttons` lets `Footer` win visually (pinned by
  `WindowDialogTests.cs:96-106`) while `DefaultResult`/`CancelResult` still derive from `Buttons`.
- `BuildContent()` **detaches** rather than removes caller-supplied controls
  (`WindowDialog.cs:295-302`), so a consumer-nominated button survives a rebuild.

### `ModalDialog`

- Close is `IsOpen = false` (`ModalDialog.cs:216`); `Closed` is `Action` with no payload (`:409`);
  there is no `DialogResult` and no `Result`.
- The × (`ModalDialog.cs:68-72`) and the scrim click (`:673-674`) both assign `IsOpen = false`
  **directly**, as do `AlertDialog`'s Cancel and Confirm (`AlertDialog.cs:297, 311`).
- `protected virtual Control? GetInitialFocus()` already exists (`ModalDialog.cs:151`), and
  `AlertDialog` already overrides it to return Cancel, citing modals.md.
- `PerformLayout` already forces the × last (`ModalDialog.cs:559-565`) — the precedent for
  controlling child order.
- Footer band is a fixed `FooterH = 60` at 36px row height (`:551-554`); buttons are `Cell = 32`, so
  one shared row fits both dialog types.
- `ModalDialog` is a `ContainerControl`, **not** a `Window`, so it inherits no veto. An event added
  here shadows nothing.

### `AlertDialog` label properties

`ConfirmText` is a non-nullable `string`, documented "required, no 'OK' fallback"
(`AlertDialog.cs:134-136`); `CancelText` is non-nullable defaulting to `"Cancel"` (`:147-149`). They
name that dialog's own two footer buttons. Round 2 established that unifying them with a base
property is an `AlertDialog` edit, so `AlertDialog` is **in scope** for exactly that change.

### Design-doc requirements currently unmet

- `modals.md:389` — Escape "maps to `DialogResult.Cancel`"; today it yields `None` for two presets.
- `modals.md:399` — 80px is a **minimum** button width, "don't let preset buttons shrink to text";
  the code sets it as a fixed width, so a long label clips.
- `modals.md:71` — on a ModalDialog, Cancel "is always literally 'Cancel'".
- `modals.md:390` — WindowDialog initial focus on the safest button. `WindowDialog` sets none.
  Because the footer band is `_root`'s first child (`WindowDialog.cs:339-348`, pinned by
  `WindowDialogTests.cs:181-188`) and `FocusManager` is DFS in child order (`FocusManager.cs:39-52`),
  footer-first is already the correct order for this rule — no reordering is needed here.

### Call-site audit for the `Buttons` default

| Site | Today | Decision |
|---|---|---|
| `ScriptObjectDialog.cs:185` | phantom second row | fixed by this work |
| `ScriptObjectDialog.cs:205` | phantom second row | fixed by this work |
| `DialogService.cs:78` (`ShowCustomAsync`, public API) | phantom OK bypasses `screen.CloseAction` | **set `Buttons = DialogButtons.OK` explicitly** to preserve today's behaviour exactly; whether it should keep a footer at all is a follow-up, not a silent change |
| `samples/…/WindowDialogDemos.cs:395` | acknowledge button | set `Buttons = DialogButtons.OK` explicitly |

`ShowMessageAsync` passes `Buttons` explicitly (`WindowDialog.cs:988`); `FileDialogs.cs:99, 219` set
`null`. No test asserts footer behaviour on an implicit default, but the comment at
`WindowDialogFooterTests.cs:118` states the old default and goes stale.

### The two `DialogButtons` enums

Not duplicates; not to be merged. The `Darkraise.Automation.Dialog` one (`AutomationDialog.cs:449`)
carries `RetryCancel` and `AbortRetryIgnore`, which the themed enum cannot render, and pairs with a
`DialogResult` carrying `Retry`/`Abort`/`Ignore` (`:421-446`). Their numeric values are **not**
pinned to native ordering — `DialogEnumTests.cs:21-29` pins `YesNo = 2` while native
`MB_ABORTRETRYIGNORE = 2`, which is why `ToMbButtons` (`:380-390`) converts through a switch. No file
imports both namespaces.

## Decisions

1. **Extend the inherited veto rather than inventing one.** `Close(DialogResult)` stays
   unconditional; `RequestClose(DialogResult)` is its vetoable twin. Preset buttons route through
   `RequestClose`. The `WM_CLOSE` ordering defect is fixed here, since a veto is worthless once the
   owner has been re-enabled.
2. **`WindowClosingEventArgs` is unsealed** so the dialog can carry the attempted result on the one
   inherited event.
3. **Preset labels become `ConfirmText` / `CancelText`**, unified with `AlertDialog`'s existing
   properties, which become overrides.
4. **`Buttons` defaults to `null`**, with all four sites updated explicitly.
5. **`ModalDialog` gains a real result and close model**, then the shared preset surface.
6. **The two `DialogButtons` enums stay separate**, cross-referenced in docs.
7. **Enter and Escape routing is out of scope** — see the key-routing spec.

## Design

### Veto

Round 3 established that a derived class cannot raise a base class's event: `Window.RaiseClosing`
is private and reads the `Closing` field directly (`Window.cs:795-797`). So `RaiseClosing` stays in
`Window` and the subclass supplies only the args.

Add to `Window`:

```csharp
/// <summary>The args instance for one Closing raise. Override to carry more than Cancel.</summary>
protected virtual WindowClosingEventArgs CreateClosingArgs() => new();

/// <summary>Approve a close once. False when a handler vetoed.</summary>
protected bool TryApproveClose()
{
    if (_closeApproved)
        return true;
    if (!RaiseClosing())     // unchanged body, but now builds args via CreateClosingArgs()
        return false;
    _closeApproved = true;
    return true;
}

/// <summary>Drop an approval that was taken but not carried out.</summary>
protected void DiscardCloseApproval() => _closeApproved = false;

public virtual bool RequestClose() { /* existing body */ }   // was non-virtual
```

`Window`'s `WM_CLOSE` arm becomes
`if (!TryApproveClose()) return IntPtr.Zero; DiscardCloseApproval();` — behaviour-identical for all
three cases (already approved, vetoed, freshly approved).

Unseal `WindowClosingEventArgs` and add:

```csharp
public class DialogClosingEventArgs(DialogResult result) : WindowClosingEventArgs
{
    public DialogResult Result { get; } = result;
}
```

`Action<WindowClosingEventArgs>` accepts the derived instance: a base-typed handler sees only
`Cancel`, a dialog-aware handler pattern-matches for `Result`, and there is still exactly one
`Closing` event on the object.

`WindowDialog` then, written out because round 3 showed the prose left two wrong readings:

```csharp
private DialogResult _pendingResult = DialogResult.None;
private bool _closePending;   // THIS dialog's code initiated the close in flight

protected override WindowClosingEventArgs CreateClosingArgs() => new DialogClosingEventArgs(_pendingResult);

public void Close(DialogResult result = DialogResult.None)
{
    if (_closed)
        return;
    // Set before the post so the WM_CLOSE arm can tell an internally-driven close from an
    // OS-delivered X. Close stays unconditional: it neither raises Closing nor consults IsBusy.
    _closePending = true;
    _pendingResult = result;
    Result = result;
    /* unchanged tail: base.Close() when handled, else CompleteClose(result) */
}

public bool RequestClose(DialogResult result)
{
    if (_closed || _closePending || IsBusy)
        return false;
    _pendingResult = result;
    if (!TryApproveClose())
    {
        _pendingResult = DialogResult.None;   // reset on the path we control
        return false;
    }
    Close(result);                            // already approved; TryApproveClose short-circuits
    return true;
}

public override bool RequestClose() => RequestClose(CancelResult);
```

and its `WM_CLOSE` arm, with the order pinned:

```csharp
if (msg == NativeConstants.WM_CLOSE)
{
    // Guard first: busy and non-dismissible suspend every close path, so Closing must not be
    // raised for a close that is about to be swallowed.
    if ((!Dismissible || IsBusy) && !_closePending)
    {
        DiscardCloseApproval();   // or the next X inherits this approval and skips the veto
        return IntPtr.Zero;
    }
    if (!_closePending)
        _pendingResult = CancelResult;        // the X / Alt+F4 / taskbar path
    if (!TryApproveClose())
        return IntPtr.Zero;
    if (Result == DialogResult.None)
        Result = _pendingResult;
    RestoreOwner();
    return base.HandleMessage(msg, wParam, lParam);
}
```

`_closePending` distinguishes a close this dialog's own code initiated from one the OS delivered.
It is set by **`Close(result)` as well as `RequestClose`** — an earlier draft set it only in
`RequestClose`, which made the guard swallow every unconditional close on a busy or non-dismissible
dialog. That would have broken the cancellation-token path this spec promises is never vetoable
(`WindowDialog.cs:696`), left the `ShowAsync` task pending, and made a busy dialog unclosable by any
route.

It replaces `Result == DialogResult.None`, which was doing the job badly. On a `WindowDialog`-typed
receiver `dialog.Close()` binds to `WindowDialog.Close(DialogResult.None)` — the more-derived
candidate wins; it reaches `Window.Close()` only through a `Window`-typed receiver — so today an
argument-less close is indistinguishable from an X: it is swallowed on a busy or non-dismissible
dialog, and rewritten to `CancelResult` otherwise.

**Consequence to accept:** `Close(DialogResult.None)` now completes with `None` instead of being
rewritten, which is the correct reading of an explicit request to close with no result. The blast
radius is nil — no `Close(DialogResult.None)` literal exists in either repo, every `.Close()` call
site is on a `Window`/`ModalHostWindow` receiver, and the modder's five calls
(`ScriptObjectDialog.cs:118, 121, 142, 145, 164`) all pass explicit results.

`Window.HandleNcLButtonUp`'s `HTCLOSE` case calls `RequestClose()` instead of `Close()`
(`Window.cs:1754-1755`), so the framework's own caption button asks like every other user-initiated
close. On a `WindowDialog` the virtual override resolves that to `RequestClose(CancelResult)`.

`RequestClose` returns false while `IsBusy`. This is a deliberate behaviour fix, not a side effect:
today `IsBusy` sets `_defaultButton.IsBusy` only (`WindowDialog.cs:269-270`), so a preset **Cancel**
button stays clickable while busy and closes the dialog outright, against `modals.md`'s Busy row
("all dialog input is ignored"). Routing it through `RequestClose` makes it a no-op instead.

Explicitly **not** vetoable, stated in XML docs: `Close(result)` itself; the `CancellationToken`
registration in `ShowAsyncCore` (`WindowDialog.cs:696`), which calls the unconditional `Close` so a
caller's cancellation can never be refused and leave the `ShowAsync` task pending; and the
owner-cascade `WM_DESTROY` path.

Because handlers run inside the window procedure and `WindowDialog` is async-only
(`modals.md:397`), a confirm-before-discard veto is written as **veto now, `ShowAsync` the
confirmation, then `Close(result)` on confirm** — not as a blocking modal inside the handler. The
XML docs carry this pattern, since it is the modder's next use.

### Labels and widths

`ConfirmText` and `CancelText` (`string?`, null meaning the preset's own word) substitute in the
preset builder. `YesNoCancel` maps `ConfirmText` to Yes and `CancelText` to Cancel; No keeps its
label. Buttons get `MinWidth = ButtonWidth` and **no** explicit `Width`, so `Control.Measure`'s
existing clamp makes 80px the floor `modals.md:399` asks for.

### Custom footer

`DefaultButton` is declared on **both** `WindowDialog` and `ModalDialog`, as the busy-spinner target
only: `IsBusy` drives it when no preset built one, closing the gap the XML doc concedes. It is
declared on both here so the key-routing spec has one member to give Enter semantics to, rather than
adding it to `ModalDialog` as a side effect of a routing change.

When `Footer` is non-null, `DefaultResult` and `CancelResult` stop falling back to `Buttons`, which
is what makes Enter inert for a custom footer and fixes the node editor. `CancelResult` also stops
returning `None` for the `OK` and `YesNo` presets, per `modals.md:389`.

### The interim key arms

Until the key-routing spec deletes them, `WindowDialog`'s existing Enter and Escape arms
(`WindowDialog.cs:840-848`) keep their current pre-emption but change destination:
`Close(DefaultResult)` becomes `RequestClose(DefaultResult)` and `Close(CancelResult)` becomes
`RequestClose(CancelResult)`. Without this, a `Closing` handler would be consulted when the user
clicks Cancel or the ×, and bypassed when they press Escape — the node editor's confirm-before-
discard would ask on one gesture and discard silently on the other.

`ModalDialog`'s Escape arm (`ModalDialog.cs:655-659`) changes the same way, from assigning
`IsOpen = false` to `RequestClose(DialogResult.Cancel)`, still gated on `CanEscapeClose()`.

### `ModalDialog` result model

- `public DialogResult Result { get; private set; }`, **reset to `None` whenever `IsOpen` becomes
  true**, so a reopened dialog never reports the previous close's result.
- `public void Close(DialogResult result)` — unconditional; sets `Result`, then `IsOpen = false`.
- `public bool RequestClose(DialogResult result)` and
  `public event Action<DialogClosingEventArgs>? Closing`, same semantics as `WindowDialog`,
  including throw-as-veto and the pending-close no-op.
- The ×, the scrim click **and the Escape arm** route through `RequestClose(DialogResult.Cancel)`
  rather than assigning `IsOpen`, so all three common dismissals report `Cancel` and honour the veto.
  `ModalDialogTests.cs:262-282` still passes, since `Closed` still fires.
- `AlertDialog`'s Cancel and Confirm are wired to `Close(DialogResult.Cancel)` and
  `Close(DialogResult.OK)` so its `Result` is meaningful; its `Confirmed` event is unchanged.
- **The busy confirm path.** A `Confirmed` handler that sets `IsBusy` suppresses the auto-close, and
  the consumer later assigns `IsOpen = false` itself (`AlertDialog.cs:74, 304-311`,
  `ModalDemos.cs:389-393`). The framework cannot make that consumer call `Close(OK)`. Decision:
  `Result` has a **`protected set`** rather than `private set`, and `AlertDialog.OnConfirmClicked`
  records `Result = DialogResult.OK` **before `Confirmed?.Invoke()`**, not merely before deferring, so
  a handler that closes synchronously via `IsOpen = false` still reports `OK`.
- `Result` is reset to `None` on open, which happens before any of this, so the recorded value cannot
  survive into a later showing.
- `Closed` keeps its `Action` signature — handlers read `Result` — so no consumer breaks.
- `Buttons` on `ModalDialog` defaults to **`null`**, as on `WindowDialog`. Stated explicitly because
  `AlertDialog` builds its own `Footer` (`AlertDialog.cs:72`), and any other default would give it a
  second button row from the lazy build.
- `Buttons`, `ConfirmText`, `CancelText` mirror `WindowDialog` through one shared row builder.
  Because `modals.md:70-71` forbids "OK"/"Yes" here but mandates the literal word "Cancel", a
  `ModalDialog` preset requires **`ConfirmText` only**; `CancelText` defaults to "Cancel".
- **Row-build trigger and ordering.** `WindowDialog` rebuilds on every setter
  (`WindowDialog.cs:205-212`), so for it "validate at row build" would be setter time and
  object-initializer order would decide whether it throws. `ModalDialog` therefore builds its preset
  row lazily — on `IsOpen` becoming true — and validates there. A missing `ConfirmText` throws at
  open, not at assignment. The build must run **before** `PushFocusScope(this, GetInitialFocus())`
  at `ModalDialog.cs:242`, since that call does the first-focusable walk: build later and the preset
  buttons are invisible to initial focus and `DefaultButton` is still null when focus is placed.
- **Label nullability.** The base declares `ConfirmText`/`CancelText` as `virtual string?`, null
  meaning "use the preset's word". `AlertDialog`'s overrides are declared `string?` too — matching the base avoids CS8765 on the
  setter — keep their current initialisers (`""` and `"Cancel"`), and null-coalesce when writing
  `Button.Text`, which is non-nullable (`Button.cs:26`). Its behaviour is unchanged, and its "required, no OK fallback" rule stays what
  it already is — a documented and validated rule, not a type-level one.
- `YesNo` and `YesNoCancel` are **rejected** on a `ModalDialog`: `modals.md:70` bans the word "Yes",
  and a No button beside a verb-named confirm reads wrongly. Only `OK` and `OKCancel` are accepted,
  both requiring `ConfirmText`.

### Focus

Deliberately **not** changed here. Revision 3 set `WindowDialog`'s initial focus on Cancel per
`modals.md:390`, which round 3 showed makes things worse while Enter still pre-empts routing: the
user would see a focus ring on Cancel and Enter would commit OK. Today no button takes focus, so the
user forms no such expectation. Initial focus moves to the key-routing spec, where Enter activates
the focused button and the rule becomes safe.

`ModalDialog` keeps its existing behaviour: `GetInitialFocus()` (`ModalDialog.cs:151`) is the base
default returning null, which `AlertDialog` already overrides. Changing the `ModalDialog` default
would need body-before-footer ordering in `PerformLayout`, which also belongs with the routing work.

### Shared construction and the footer helper

One internal preset row builder serves both types; band geometry stays per-type. Add a public
right-aligned footer row builder to replace the modder's `FooterRight`.

### Enum documentation

XML doc on both `DialogButtons` declarations naming the other and which to use. No claim about
numeric ordering.

## Migration

`ScriptObjectDialog` sets `Buttons = null`, moves its existing button row to `Footer`, nominates
`DefaultButton`, and gates acceptance on `Closing`. It keeps its own buttons for now — adopting
presets waits on the key-routing spec, since only that makes Enter safe for a form dialog. This
alone removes the phantom row and the Enter-discards-edits bug.

This changes the seam `ScriptVisualsTest.cs:1337, 1373` drives through
`ScriptObjectDialog.BuildContent`; those assertions move to the dialog's footer configuration.

`ShellView` has five `FooterRight` calls (`:410, 507, 523, 622, 646`) plus its definition at `:727`,
which fold into the framework helper. `DocumentHost.cs:973` calls the shared `EditorToolbars.Group`
and is unaffected.

## Risks

- **Reordering the `WM_CLOSE` arm changes live behaviour** for busy and non-dismissible dialogs. The
  pinned order is specified precisely because getting it wrong leaks an approval that silently
  disables the veto for the next close.
- **Unsealing `WindowClosingEventArgs`** widens a public type's contract permanently.
- **`AlertDialog` is edited** — its label properties become overrides and its buttons gain results.
  Its own `Confirmed` event and type-to-confirm gating are untouched, but this is a change to a
  control the earlier revisions declared out of scope.
- **Throw-as-veto is inherited, not chosen.** A handler that throws silently keeps the dialog open.
- **`DialogService.ShowCustomAsync` keeps a phantom OK** that bypasses its own `CloseAction`. This
  spec preserves that rather than changing a public API silently; it needs its own decision.

## Adjacent findings, not fixed here

- A pre-cancelled `CancellationToken` fires synchronously inside `ct.Register`
  (`WindowDialog.cs:696`) → `Close(Cancel)` with no handle → `CompleteClose` sets `_closed` →
  `ShowCore()` shows the dialog anyway, and every button's `Close(result)` is then a no-op at
  `:809`. Only the X closes it. Pre-existing; worth its own fix.
- The `Close(DialogResult.None)` handling described above; fixed here rather than left open.

## Out of scope

- Enter and Escape routing — the key-routing spec.
- Any change to either enum's members or numeric values.
- Drawer and other overlay types in `modals.md`.
