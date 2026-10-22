# WindowDialog & ModalDialog footer contract Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

> **Implementer assignments:** each task names its implementer agent in an
> `**Implementer:**` line. When executing with
> superpowers:subagent-driven-development, REQUIRED SUB-SKILL:
> dcc-superpower-companions:dispatching-tiered-implementers. Under
> superpowers:executing-plans these lines are inert; ignore them.

**Goal:** Make the built-in dialog footer usable by a dialog that validates before accepting, so the Studio node editor stops rendering two button rows and stops discarding edits on Enter.

**Architecture:** Extend the veto contract `Window` already has (`Closing` / `RequestClose`) down into `WindowDialog` and across to `ModalDialog`, rather than inventing a parallel one. Preset buttons and the interim key arms route through a new vetoable `RequestClose(DialogResult)`; `Buttons` stops defaulting to a phantom `OK`; preset labels and widths become settable; `ModalDialog` gains a real result model.

**Tech Stack:** C# / .NET 10 (`net10.0-windows`), the in-house Darkraise.Win32UI toolkit, xUnit with `[Collection("ThemeManager")]`, csharpier at printWidth 130.

**Spec:** `docs/superpowers/specs/2026-09-04-win32ui-dialog-footer-contract-design.md`

**Companion spec (do NOT implement here):** `docs/superpowers/specs/2026-09-04-win32ui-dialog-key-routing-design.md` owns Enter/Escape routing, `CancelButton`, and initial focus. This plan deliberately leaves Enter inert for custom footers.

## Global Constraints

- Target `net10.0-windows`; no new third-party dependencies.
- Format with `csharpier format .` (printWidth 130). NOT `dotnet csharpier` — no tool manifest in this repo.
- Build: `dotnet build "Darkraise Framework.slnx"`. Test: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj`.
- Dialog tests never create a real HWND. Drive `HandleMessage` directly on a never-Shown window, as `WindowClosingTests` does.
- New test classes carry `[Collection("ThemeManager")]` and call `ThemeManager.Initialize()` in the constructor.
- The suite currently passes with a fixed warning count. Do not introduce new compiler warnings.
- English only in code, comments, commits.
- Commits: `<type>(<scope>): <subject>`, subject ≤ 50 chars, imperative, no period.
- Nothing is pushed. The owner pushes.

## File structure

| File | Responsibility in this plan |
|---|---|
| `src/Darkraise.Win32UI/Controls/WindowClosingEventArgs.cs` | Unsealed base args; gains `DialogClosingEventArgs` carrying the attempted `DialogResult` |
| `src/Darkraise.Win32UI/Controls/Window.cs` | Veto seams (`CreateClosingArgs`, `TryApproveClose`, `DiscardCloseApproval`), virtual `RequestClose()`, `HTCLOSE` routed through the veto |
| `src/Darkraise.Win32UI/Controls/WindowDialog.cs` | Dialog close-state model, `RequestClose(DialogResult)`, reordered `WM_CLOSE` arm, `Buttons` default, labels, widths, `DefaultButton` |
| `src/Darkraise.Win32UI/Controls/ModalDialog.cs` | Result model, vetoable close, presets, `DefaultButton`, lazy footer build |
| `src/Darkraise.Win32UI/Controls/AlertDialog.cs` | Label property overrides; buttons wired to results |
| `src/Darkraise.Win32UI/Controls/DialogFooter.cs` | New: public right-aligned footer row builder shared by both dialog types |
| `src/Darkraise/Dialogs/DialogEnums.cs`, `src/Darkraise/Automation/Dialog/AutomationDialog.cs` | Cross-reference XML docs only |
| `tests/Darkraise.Tests/Win32UI/DialogVetoTests.cs` | New: the veto contract across both dialog types |
| `tests/Darkraise.Tests/Win32UI/WindowDialogFooterTests.cs` | Extended: default, labels, widths, inert-Buttons-under-Footer |
| `tests/Darkraise.Tests/Win32UI/ModalDialogResultTests.cs` | New: result model and close paths |

---

### Task 1: Unseal the closing args and add the dialog subclass

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/WindowClosingEventArgs.cs`
- Test: `tests/Darkraise.Tests/Win32UI/DialogVetoTests.cs` (create)

**Interfaces:**
- Consumes: nothing.
- Produces: `WindowClosingEventArgs` (now unsealed, `Cancel` unchanged) and `public class DialogClosingEventArgs(DialogResult result) : WindowClosingEventArgs { public DialogResult Result { get; } }`.

**Implementer:** dcc-superpower-companions:impl-sonnet-low
**Evaluation:** files 1 - spec 0 - coupling 0 - risk 0 = 1

- [ ] **Step 1: Write the failing test**

Create `tests/Darkraise.Tests/Win32UI/DialogVetoTests.cs`:

```csharp
namespace Darkraise.Tests.Win32UI;

using Darkraise.Dialogs;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Theming;
using Xunit;

/// <summary>
/// The close-veto contract shared by <see cref="Window"/>, <see cref="WindowDialog"/> and
/// <see cref="ModalDialog"/>. Native close gestures arrive only as WM_CLOSE, so these drive
/// <c>HandleMessage</c> on a never-Shown window exactly as WindowClosingTests does.
/// </summary>
[Collection("ThemeManager")]
public class DialogVetoTests
{
    public DialogVetoTests() => ThemeManager.Initialize();

    [Fact]
    public void DialogClosingArgs_CarryTheAttemptedResult()
    {
        var args = new DialogClosingEventArgs(DialogResult.OK);

        Assert.Equal(DialogResult.OK, args.Result);
        Assert.False(args.Cancel);
        Assert.IsAssignableFrom<WindowClosingEventArgs>(args);
    }
}
```

- [ ] **Step 2: Run it and confirm it fails**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~DialogVetoTests"`
Expected: compile error — `DialogClosingEventArgs` does not exist, and `WindowClosingEventArgs` is sealed.

- [ ] **Step 3: Unseal and add the subclass**

In `WindowClosingEventArgs.cs`, drop `sealed` and append:

```csharp
/// <summary>
/// A <see cref="Window.Closing"/> raise from a dialog, carrying the result the close is attempting.
/// Handlers typed against the base see only <see cref="WindowClosingEventArgs.Cancel"/>; a
/// dialog-aware handler pattern-matches for <see cref="Result"/>.
/// </summary>
public class DialogClosingEventArgs(Darkraise.Dialogs.DialogResult result) : WindowClosingEventArgs
{
    /// <summary>The result this close would complete with if no handler vetoes it.</summary>
    public Darkraise.Dialogs.DialogResult Result { get; } = result;
}
```

- [ ] **Step 4: Run it and confirm it passes**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~DialogVetoTests"`
Expected: PASS, 1 test.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise.Win32UI/Controls/WindowClosingEventArgs.cs tests/Darkraise.Tests/Win32UI/DialogVetoTests.cs
git commit -m "feat(win32ui): carry a result on dialog close args"
```

---

### Task 2: Give Window the veto seams

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/Window.cs:786-810` (`RequestClose`, `RaiseClosing`) and `:1322-1324` (the `WM_CLOSE` gate)
- Test: `tests/Darkraise.Tests/Win32UI/DialogVetoTests.cs`

**Interfaces:**
- Consumes: `DialogClosingEventArgs` from Task 1 (only as a type the override may return).
- Produces: `protected virtual WindowClosingEventArgs CreateClosingArgs()`, `protected bool TryApproveClose()`, `protected void DiscardCloseApproval()`, and `RequestClose()` becomes `public virtual bool`.

**Implementer:** dcc-superpower-companions:impl-opus-medium
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 2 = 5

- [ ] **Step 1: Write the failing tests**

Append to `DialogVetoTests.cs`:

```csharp
    private sealed class ProbeWindow : Window
    {
        public int ArgsCreated;

        protected override WindowClosingEventArgs CreateClosingArgs()
        {
            ArgsCreated++;
            return base.CreateClosingArgs();
        }

        public bool ApproveForTest() => TryApproveClose();

        public void DiscardForTest() => DiscardCloseApproval();
    }

    [Fact]
    public void TryApproveClose_ConsultsClosingOnceThenShortCircuits()
    {
        var window = new ProbeWindow();
        int raised = 0;
        window.Closing += _ => raised++;

        Assert.True(window.ApproveForTest());
        Assert.True(window.ApproveForTest());   // already approved — must not ask again

        Assert.Equal(1, raised);
        Assert.Equal(1, window.ArgsCreated);
    }

    [Fact]
    public void TryApproveClose_ReturnsFalseWhenVetoed()
    {
        var window = new ProbeWindow();
        window.Closing += a => a.Cancel = true;

        Assert.False(window.ApproveForTest());
    }

    [Fact]
    public void DiscardCloseApproval_MakesTheNextAttemptAskAgain()
    {
        var window = new ProbeWindow();
        int raised = 0;
        window.Closing += _ => raised++;

        Assert.True(window.ApproveForTest());
        window.DiscardForTest();
        Assert.True(window.ApproveForTest());

        Assert.Equal(2, raised);
    }
```

- [ ] **Step 2: Run and confirm failure**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~DialogVetoTests"`
Expected: compile error — `CreateClosingArgs`, `TryApproveClose`, `DiscardCloseApproval` do not exist.

- [ ] **Step 3: Add the seams**

In `Window.cs`, change `RaiseClosing` to build its args through a factory, and add the two protected helpers next to it:

```csharp
    /// <summary>The args instance for one <see cref="Closing"/> raise. Override to carry more than
    /// <see cref="WindowClosingEventArgs.Cancel"/> — a derived class cannot raise a base class's
    /// event, so this is how a subclass contributes to it.</summary>
    protected virtual WindowClosingEventArgs CreateClosingArgs() => new();

    /// <summary>Returns whether the close may proceed. A throwing handler vetoes — see <see cref="Closing"/>.</summary>
    private bool RaiseClosing()
    {
        var handler = Closing;
        if (handler is null)
            return true;

        var args = CreateClosingArgs();
        try
        {
            handler(args);
        }
        catch (Exception)
        {
            return false;
        }
        return !args.Cancel;
    }

    /// <summary>Approve a close once: asks <see cref="Closing"/> unless a close is already approved.
    /// False means a handler vetoed.</summary>
    protected bool TryApproveClose()
    {
        if (_closeApproved)
            return true;
        if (!RaiseClosing())
            return false;
        _closeApproved = true;
        return true;
    }

    /// <summary>Drop an approval that was taken but not carried out, so the next close asks again.
    /// A swallowed WM_CLOSE that kept its approval would let the following gesture skip the veto.</summary>
    protected void DiscardCloseApproval() => _closeApproved = false;
```

Make `RequestClose` virtual: `public virtual bool RequestClose()`.

Rewrite the `WM_CLOSE` gate at `:1322-1324` to use the seam:

```csharp
            if (!TryApproveClose())
                return IntPtr.Zero;
            DiscardCloseApproval();
```

- [ ] **Step 4: Run and confirm pass**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~DialogVetoTests|FullyQualifiedName~WindowClosingTests"`
Expected: PASS. `WindowClosingTests` must stay green — the rewrite is behaviour-identical in all three cases (already approved, vetoed, freshly approved).

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise.Win32UI/Controls/Window.cs tests/Darkraise.Tests/Win32UI/DialogVetoTests.cs
git commit -m "feat(win32ui): add close-approval seams to Window"
```

---

### Task 3: Route the caption X through the veto

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/Window.cs:1754-1755` (`HandleNcLButtonUp`, `HTCLOSE` case)
- Test: `tests/Darkraise.Tests/Win32UI/DialogVetoTests.cs`

**Interfaces:**
- Consumes: `RequestClose()` (now virtual) from Task 2.
- Produces: nothing new; fixes a live defect.

**Implementer:** dcc-superpower-companions:impl-opus-low
**Evaluation:** files 1 - spec 0 - coupling 1 - risk 2 = 4

Rule S check: reducible = 1 + 0 + 1 = 2. Passes.

- [ ] **Step 1: Write the failing test**

Append to `DialogVetoTests.cs`:

```csharp
    [Fact]
    public void CaptionCloseButton_AsksBeforeClosing()
    {
        var window = new ProbeWindow();
        int raised = 0;
        window.Closing += a =>
        {
            raised++;
            a.Cancel = true;
        };

        // WM_NCLBUTTONUP with HTCLOSE is the caption X on the framework's own chrome.
        window.HandleMessage(NativeConstants.WM_NCLBUTTONUP, (IntPtr)NativeConstants.HTCLOSE, IntPtr.Zero);

        Assert.Equal(1, raised);
    }
```

Add `using Darkraise.Win32UI.Core;` to the file's usings for `NativeConstants`.

- [ ] **Step 2: Run and confirm failure**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~CaptionCloseButton_AsksBeforeClosing"`
Expected: FAIL — `raised` is 0, because `HTCLOSE` calls the unconditional `Close()` which pre-approves.

- [ ] **Step 3: Route it through the veto**

In `Window.cs`, change the `HTCLOSE` case:

```csharp
            case NativeConstants.HTCLOSE:
                // The framework's own caption button. Ask like every other user-initiated close —
                // Close() would pre-approve and the WM_CLOSE gate would never raise Closing, which
                // contradicts this type's documented contract.
                RequestClose();
                return IntPtr.Zero;
```

- [ ] **Step 4: Run and confirm pass**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~DialogVetoTests|FullyQualifiedName~WindowClosingTests|FullyQualifiedName~WindowFrameEventsTests"`
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise.Win32UI/Controls/Window.cs tests/Darkraise.Tests/Win32UI/DialogVetoTests.cs
git commit -m "fix(win32ui): ask before closing on the caption X"
```

---

### Task 4: Give WindowDialog its close-state model

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/WindowDialog.cs:807-816` (`Close`) and the members around it
- Test: `tests/Darkraise.Tests/Win32UI/DialogVetoTests.cs`

**Interfaces:**
- Consumes: `TryApproveClose`, `DiscardCloseApproval`, `CreateClosingArgs`, virtual `RequestClose()` from Task 2; `DialogClosingEventArgs` from Task 1.
- Produces: `public bool RequestClose(DialogResult result)`, `public override bool RequestClose()`, and `Close(DialogResult)` now records `_closePending` / `_pendingResult`.

**Implementer:** dcc-superpower-companions:impl-opus-medium
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 2 = 5

- [ ] **Step 1: Write the failing tests**

Append to `DialogVetoTests.cs`:

```csharp
    [Fact]
    public void RequestClose_PassesTheAttemptedResultToHandlers()
    {
        var dialog = new WindowDialog { Buttons = null };
        DialogResult seen = DialogResult.None;
        dialog.Closing += a =>
        {
            if (a is DialogClosingEventArgs d)
                seen = d.Result;
            a.Cancel = true;
        };

        Assert.False(dialog.RequestClose(DialogResult.OK));
        Assert.Equal(DialogResult.OK, seen);
        Assert.Equal(DialogResult.None, dialog.Result);   // vetoed: nothing committed
    }

    [Fact]
    public void RequestClose_IsRefusedWhileBusy()
    {
        var dialog = new WindowDialog { Buttons = null, IsBusy = true };
        int raised = 0;
        dialog.Closing += _ => raised++;

        Assert.False(dialog.RequestClose(DialogResult.Cancel));
        Assert.Equal(0, raised);
    }

    [Fact]
    public void RequestClose_IgnoresASecondRequestWhileOneIsPending()
    {
        var dialog = new WindowDialog { Buttons = null };
        int raised = 0;
        dialog.Closing += _ => raised++;

        Assert.True(dialog.RequestClose(DialogResult.OK));
        Assert.False(dialog.RequestClose(DialogResult.Cancel));   // key-repeat must not commit twice

        Assert.Equal(1, raised);
        Assert.Equal(DialogResult.OK, dialog.Result);
    }

    [Fact]
    public void Close_IsUnconditionalAndNeverAsks()
    {
        var dialog = new WindowDialog { Buttons = null };
        int raised = 0;
        dialog.Closing += _ => raised++;

        dialog.Close(DialogResult.OK);

        Assert.Equal(0, raised);
        Assert.Equal(DialogResult.OK, dialog.Result);
    }
```

- [ ] **Step 2: Run and confirm failure**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~DialogVetoTests"`
Expected: compile error — `RequestClose(DialogResult)` does not exist.

- [ ] **Step 3: Add the model**

In `WindowDialog.cs`, add the fields beside `_closed`, and replace `Close`:

```csharp
    private DialogResult _pendingResult = DialogResult.None;

    // True once THIS dialog's own code has committed to a close. It is what tells the WM_CLOSE arm
    // an internally-driven close from an OS-delivered X, which Result == None did badly:
    // Close(DialogResult.None) is a legitimate internal close and was indistinguishable from one.
    private bool _closePending;

    public void Close(DialogResult result = DialogResult.None)
    {
        if (_closed)
            return;
        _closePending = true;
        _pendingResult = result;
        Result = result;
        if (Handle != IntPtr.Zero)
            base.Close(); // unsubscribes Window.ApplyWindowTheme, posts WM_CLOSE -> WM_DESTROY
        else
            CompleteClose(result); // never shown: notify directly
    }

    protected override WindowClosingEventArgs CreateClosingArgs() => new DialogClosingEventArgs(_pendingResult);

    /// <summary>Ask to close with <paramref name="result"/>: raises <see cref="Window.Closing"/> and
    /// closes only if no handler vetoed. Returns whether the close went ahead. Refused while
    /// <see cref="IsBusy"/> and while a close is already in flight.</summary>
    public bool RequestClose(DialogResult result)
    {
        if (_closed || _closePending || IsBusy)
            return false;
        _pendingResult = result;
        if (!TryApproveClose())
        {
            _pendingResult = DialogResult.None; // reset on the path we control
            return false;
        }
        Close(result); // already approved; TryApproveClose short-circuits inside the WM_CLOSE arm
        return true;
    }

    public override bool RequestClose() => RequestClose(CancelResult);
```

- [ ] **Step 4: Run and confirm pass**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~DialogVetoTests"`
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise.Win32UI/Controls/WindowDialog.cs tests/Darkraise.Tests/Win32UI/DialogVetoTests.cs
git commit -m "feat(win32ui): add a vetoable dialog close"
```

---

### Task 5: Reorder the WindowDialog WM_CLOSE arm

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/WindowDialog.cs:852-862`
- Test: `tests/Darkraise.Tests/Win32UI/DialogVetoTests.cs`

**Interfaces:**
- Consumes: `_closePending`, `_pendingResult` from Task 4; `TryApproveClose`, `DiscardCloseApproval` from Task 2.
- Produces: nothing new; fixes the live ordering defect.

**Implementer:** dcc-superpower-companions:impl-opus-medium
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 2 = 5

- [ ] **Step 1: Write the failing tests**

Append to `DialogVetoTests.cs`:

```csharp
    [Fact]
    public void VetoedCaptionClose_LeavesTheDialogUntouched()
    {
        var dialog = new WindowDialog { Buttons = null };
        dialog.Closing += a => a.Cancel = true;

        dialog.HandleMessage(NativeConstants.WM_CLOSE, IntPtr.Zero, IntPtr.Zero);

        // The old arm assigned Result and re-enabled the owner BEFORE the base gate ran, so a veto
        // left the dialog open with its owner already restored.
        Assert.Equal(DialogResult.None, dialog.Result);
    }

    [Fact]
    public void SwallowedCloseDoesNotBankAnApprovalForTheNextOne()
    {
        var dialog = new WindowDialog { Buttons = null, Dismissible = false };
        int raised = 0;
        dialog.Closing += _ => raised++;

        dialog.HandleMessage(NativeConstants.WM_CLOSE, IntPtr.Zero, IntPtr.Zero); // swallowed
        dialog.Dismissible = true;
        dialog.HandleMessage(NativeConstants.WM_CLOSE, IntPtr.Zero, IntPtr.Zero); // must still ask

        Assert.Equal(1, raised);
    }

    [Fact]
    public void UnconditionalCloseIsNotSwallowedWhileBusy()
    {
        var dialog = new WindowDialog { Buttons = null, IsBusy = true };

        dialog.Close(DialogResult.Cancel); // e.g. the CancellationToken registration

        Assert.Equal(DialogResult.Cancel, dialog.Result);
    }
```

- [ ] **Step 2: Run and confirm failure**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~DialogVetoTests"`
Expected: `VetoedCaptionClose_LeavesTheDialogUntouched` FAILS — `Result` is `Cancel`.

- [ ] **Step 3: Reorder the arm**

Replace the `WM_CLOSE` block in `WindowDialog.HandleMessage`:

```csharp
        if (msg == NativeConstants.WM_CLOSE)
        {
            // Guard first: busy and non-dismissible suspend every close path, so Closing must not be
            // raised for a close that is about to be swallowed. _closePending exempts a close this
            // dialog's own code asked for — Close(result) is unconditional by contract.
            if ((!Dismissible || IsBusy) && !_closePending)
            {
                DiscardCloseApproval(); // or the next X inherits this approval and skips the veto
                return IntPtr.Zero;
            }
            if (!_closePending)
                _pendingResult = CancelResult; // the X / Alt+F4 / taskbar path
            // Ask BEFORE re-enabling the owner: a vetoed close must leave nothing behind.
            if (!TryApproveClose())
                return IntPtr.Zero;
            if (Result == DialogResult.None)
                Result = _pendingResult;
            RestoreOwner(); // re-enable + reactivate the owner before this dialog is destroyed
            return base.HandleMessage(msg, wParam, lParam);
        }
```

- [ ] **Step 4: Run and confirm pass**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~DialogVetoTests|FullyQualifiedName~WindowDialogTests|FullyQualifiedName~DialogBusyTests"`
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise.Win32UI/Controls/WindowDialog.cs tests/Darkraise.Tests/Win32UI/DialogVetoTests.cs
git commit -m "fix(win32ui): ask before restoring the dialog owner"
```

---

### Task 6: Route preset buttons and the interim key arms through RequestClose

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/WindowDialog.cs:452` (`MakeButton`) and `:840-848` (the key arms)
- Test: `tests/Darkraise.Tests/Win32UI/DialogVetoTests.cs`

**Interfaces:**
- Consumes: `RequestClose(DialogResult)` from Task 4.
- Produces: nothing new.

**Implementer:** dcc-superpower-companions:impl-opus-low
**Evaluation:** files 1 - spec 0 - coupling 1 - risk 2 = 4

Rule S check: reducible = 2. Passes.

- [ ] **Step 1: Write the failing tests**

Append to `DialogVetoTests.cs`:

```csharp
    private static Button PresetButton(WindowDialog d, string text) =>
        Assert.Single(Flatten(d.ContentRoot).OfType<Button>().Where(b => b.Text == text));

    private static IEnumerable<Control> Flatten(Control? c)
    {
        if (c is not ContainerControl container)
            yield break;
        foreach (var child in container.Children)
        {
            yield return child;
            foreach (var g in Flatten(child))
                yield return g;
        }
    }

    [Fact]
    public void PresetButton_HonoursAVeto()
    {
        var dialog = new WindowDialog { Buttons = DialogButtons.OKCancel };
        dialog.Closing += a => a.Cancel = true;

        PresetButton(dialog, "OK").OnClickForTest();

        Assert.Equal(DialogResult.None, dialog.Result);
    }

    [Fact]
    public void EscapeArm_HonoursAVeto()
    {
        var dialog = new WindowDialog { Buttons = DialogButtons.OKCancel };
        dialog.Closing += a => a.Cancel = true;

        dialog.HandleMessage(NativeConstants.WM_KEYDOWN, (IntPtr)0x1B, IntPtr.Zero);

        Assert.Equal(DialogResult.None, dialog.Result);
    }
```

Add to `Button.cs`, beside the existing test seams:

```csharp
    /// <summary>Drives the click path in headless tests, which have no HWND to press.</summary>
    internal void OnClickForTest() => OnClick();
```

- [ ] **Step 2: Run and confirm failure**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~DialogVetoTests"`
Expected: both new tests FAIL — `Result` is `OK` / `Cancel`, because both paths call the unconditional `Close`.

- [ ] **Step 3: Change the destinations**

In `MakeButton`, replace the command:

```csharp
            Command = new RelayCommand(() => RequestClose(result)),
```

In the `WM_KEYDOWN` arm, replace both closes. These arms keep their current pre-emption — the
key-routing spec deletes them — but a close they trigger must ask like every other one:

```csharp
            if (vk == 0x1B && Dismissible) // VK_ESCAPE
            {
                RequestClose(CancelResult);
                return IntPtr.Zero;
            }
            if (vk == 0x0D && DefaultResult != DialogResult.None) // VK_RETURN
            {
                RequestClose(DefaultResult);
                return IntPtr.Zero;
            }
```

- [ ] **Step 4: Run and confirm pass**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~DialogVetoTests|FullyQualifiedName~WindowDialogTests"`
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise.Win32UI/Controls/WindowDialog.cs src/Darkraise.Win32UI/Controls/Button.cs tests/Darkraise.Tests/Win32UI/DialogVetoTests.cs
git commit -m "fix(win32ui): let every dialog close path be vetoed"
```

---

### Task 7: Stop defaulting Buttons to a phantom OK

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/WindowDialog.cs:205`
- Modify: `src/Darkraise.Win32UI/Dialogs/DialogService.cs:78`
- Modify: `samples/Darkraise.Win32UIShowcase/Shared/WindowDialogDemos.cs:395`
- Modify: `tests/Darkraise.Tests/Win32UI/WindowDialogFooterTests.cs:118` (stale comment)
- Test: `tests/Darkraise.Tests/Win32UI/WindowDialogFooterTests.cs`

**Interfaces:**
- Consumes: nothing.
- Produces: `WindowDialog.Buttons` now defaults to `null`.

**Implementer:** dcc-superpower-companions:impl-opus-medium
**Evaluation:** files 2 - spec 0 - coupling 1 - risk 2 = 5

Rule S check: reducible = 2 + 0 + 1 = 3. Passes.

- [ ] **Step 1: Write the failing test**

Append to `WindowDialogFooterTests.cs`:

```csharp
    [Fact]
    public void NoFooterIsBuiltUntilOneIsAskedFor()
    {
        var dialog = new WindowDialog { Title = "Bare" };

        Assert.Null(dialog.Buttons);
        Assert.Null(dialog.FooterBandForTest);
    }
```

- [ ] **Step 2: Run and confirm failure**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~NoFooterIsBuiltUntilOneIsAskedFor"`
Expected: FAIL — `Buttons` is `DialogButtons.OK` and a footer band exists.

- [ ] **Step 3: Flip the default and pin the four call sites**

In `WindowDialog.cs`: `private DialogButtons? _buttons;`

In `DialogService.cs:78`, add `Buttons = DialogButtons.OK,` to the initializer, with:

```csharp
            // Explicit, to preserve today's behaviour exactly now that the default is null. Whether a
            // screen-hosted dialog should carry a preset footer at all is a separate question: this
            // OK bypasses the screen's own CloseAction.
```

In `WindowDialogDemos.cs:395`, add `Buttons = DialogButtons.OK,` to the nested demo dialog.

In `WindowDialogFooterTests.cs:118`, correct the comment that states the old default.

- [ ] **Step 4: Run the full dialog suite**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~Dialog"`
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise.Win32UI/Controls/WindowDialog.cs src/Darkraise.Win32UI/Dialogs/DialogService.cs samples/Darkraise.Win32UIShowcase/Shared/WindowDialogDemos.cs tests/Darkraise.Tests/Win32UI/WindowDialogFooterTests.cs
git commit -m "fix(win32ui): stop defaulting dialogs to an OK footer"
```

---

### Task 8: Make preset labels settable and widths a floor

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/WindowDialog.cs:414-460` (`BuildPresetFooter`, `MakeButton`)
- Test: `tests/Darkraise.Tests/Win32UI/WindowDialogFooterTests.cs`

**Interfaces:**
- Consumes: nothing.
- Produces: `public string? ConfirmText { get; set; }` and `public string? CancelText { get; set; }` on `WindowDialog`.

**Implementer:** dcc-superpower-companions:impl-sonnet-high
**Evaluation:** files 1 - spec 0 - coupling 1 - risk 1 = 3

- [ ] **Step 1: Write the failing tests**

```csharp
    [Fact]
    public void PresetLabelsAreSettable()
    {
        var dialog = new WindowDialog { Buttons = DialogButtons.OKCancel, ConfirmText = "Create project", CancelText = "Discard" };

        var labels = FooterButtons(dialog).Select(b => b.Text).ToList();

        Assert.Contains("Create project", labels);
        Assert.Contains("Discard", labels);
    }

    [Fact]
    public void ALongLabelIsNotClippedToTheEightyPixelFloor()
    {
        var dialog = new WindowDialog { Buttons = DialogButtons.OK, ConfirmText = "Create project" };

        var button = Assert.Single(FooterButtons(dialog));

        // modals.md: 80px is a MINIMUM — "don't let preset buttons shrink to text".
        Assert.Equal(80, button.MinWidth);
        Assert.True(button.Measure(new Size(400, 100)).Width > 80);
    }
```

- [ ] **Step 2: Run and confirm failure**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~WindowDialogFooterTests"`
Expected: compile error — `ConfirmText` does not exist.

- [ ] **Step 3: Add the labels and swap Width for MinWidth**

In `WindowDialog.cs`, add beside `Buttons`:

```csharp
    private string? _confirmText;

    /// <summary>The affirmative preset button's label. Null uses the preset's own word.</summary>
    public string? ConfirmText
    {
        get => _confirmText;
        set
        {
            _confirmText = value;
            BuildContent();
        }
    }

    private string? _cancelText;

    /// <summary>The safe-exit preset button's label. Null uses the preset's own word.</summary>
    public string? CancelText
    {
        get => _cancelText;
        set
        {
            _cancelText = value;
            BuildContent();
        }
    }
```

In `BuildPresetFooter`, substitute the labels:

```csharp
        switch (preset)
        {
            case DialogButtons.OK:
                row.Add(MakeButton(ConfirmText ?? "OK", DialogResult.OK, ButtonVariant.Primary));
                break;
            case DialogButtons.OKCancel:
                row.Add(MakeButton(CancelText ?? "Cancel", DialogResult.Cancel, ButtonVariant.Secondary));
                row.Add(MakeButton(ConfirmText ?? "OK", DialogResult.OK, ButtonVariant.Primary));
                break;
            case DialogButtons.YesNo:
                row.Add(MakeButton("No", DialogResult.No, ButtonVariant.Secondary));
                row.Add(MakeButton(ConfirmText ?? "Yes", DialogResult.Yes, ButtonVariant.Primary));
                break;
            case DialogButtons.YesNoCancel:
                row.Add(MakeButton(CancelText ?? "Cancel", DialogResult.Cancel, ButtonVariant.Ghost));
                row.Add(MakeButton("No", DialogResult.No, ButtonVariant.Secondary));
                row.Add(MakeButton(ConfirmText ?? "Yes", DialogResult.Yes, ButtonVariant.Primary));
                break;
        }
```

In `MakeButton`, replace `Width = ButtonWidth` with `MinWidth = ButtonWidth`. `Control.Measure`
already clamps to `MinWidth` over natural width, so 80px becomes a floor rather than a ceiling.

- [ ] **Step 4: Run and confirm pass**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~WindowDialogFooterTests"`
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise.Win32UI/Controls/WindowDialog.cs tests/Darkraise.Tests/Win32UI/WindowDialogFooterTests.cs
git commit -m "feat(win32ui): let preset button labels be set"
```

---

### Task 9: Make a custom footer own the key results, and fix Escape's result

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/WindowDialog.cs:463-478` (`DefaultResult`, `CancelResult`)
- Test: `tests/Darkraise.Tests/Win32UI/WindowDialogFooterTests.cs`

**Interfaces:**
- Consumes: nothing.
- Produces: `DefaultResult` / `CancelResult` now return `None` / `Cancel` under a custom footer.

**Implementer:** dcc-superpower-companions:impl-sonnet-high
**Evaluation:** files 1 - spec 0 - coupling 1 - risk 1 = 3

- [ ] **Step 1: Write the failing tests**

```csharp
    [Fact]
    public void ACustomFooterMakesButtonsInertForKeys()
    {
        var dialog = new WindowDialog { Buttons = DialogButtons.OKCancel, Footer = new Panel() };

        dialog.HandleMessage(NativeConstants.WM_KEYDOWN, (IntPtr)0x0D, IntPtr.Zero);

        // Footer wins visually; it must win for the keys too, or Enter closes past the custom row.
        Assert.Equal(DialogResult.None, dialog.Result);
    }

    [Fact]
    public void EscapeMapsToCancelOnEveryPreset()
    {
        var dialog = new WindowDialog { Buttons = DialogButtons.OK };

        dialog.HandleMessage(NativeConstants.WM_KEYDOWN, (IntPtr)0x1B, IntPtr.Zero);

        // modals.md: "Esc triggers Cancel/No/close (maps to DialogResult.Cancel)".
        Assert.Equal(DialogResult.Cancel, dialog.Result);
    }
```

- [ ] **Step 2: Run and confirm failure**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~WindowDialogFooterTests"`
Expected: both FAIL — `Result` is `OK`, then `None`.

- [ ] **Step 3: Make the results footer-aware**

```csharp
    /// <summary>Affirmative result selected by Enter for the current preset. A custom
    /// <see cref="Footer"/> owns its own buttons, so no preset result applies.</summary>
    private DialogResult DefaultResult =>
        Footer is not null
            ? DialogResult.None
            : Buttons switch
            {
                DialogButtons.YesNo or DialogButtons.YesNoCancel => DialogResult.Yes,
                DialogButtons.OK or DialogButtons.OKCancel => DialogResult.OK,
                _ => DialogResult.None,
            };

    /// <summary>Result an Esc / X dismissal completes with. modals.md maps Esc to Cancel on every
    /// preset, including the ones with no Cancel button of their own.</summary>
    private DialogResult CancelResult => DialogResult.Cancel;
```

- [ ] **Step 4: Run and confirm pass**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~Dialog"`
Expected: PASS. `WindowDialogTests` assertions that expected `None` from an Escape on an `OK` preset must be updated to `Cancel` — that is the behaviour fix, not a regression.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise.Win32UI/Controls/WindowDialog.cs tests/Darkraise.Tests/Win32UI/WindowDialogFooterTests.cs
git commit -m "fix(win32ui): map Esc to Cancel and honour custom footers"
```

---

### Task 10: Let a custom footer carry the busy spinner

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/WindowDialog.cs:261-273` (`IsBusy`)
- Test: `tests/Darkraise.Tests/Win32UI/WindowDialogFooterTests.cs`

**Interfaces:**
- Consumes: nothing.
- Produces: `public Button? DefaultButton { get; set; }` on `WindowDialog`.

**Implementer:** dcc-superpower-companions:impl-sonnet-high
**Evaluation:** files 1 - spec 0 - coupling 1 - risk 1 = 3

- [ ] **Step 1: Write the failing test**

```csharp
    [Fact]
    public void ANominatedFooterButtonCarriesTheBusySpinner()
    {
        var save = new Button { Text = "Save" };
        var dialog = new WindowDialog { Buttons = null, Footer = save, DefaultButton = save };

        dialog.IsBusy = true;

        Assert.True(save.IsBusy);
    }
```

- [ ] **Step 2: Run and confirm failure**

Expected: compile error — `DefaultButton` does not exist.

- [ ] **Step 3: Add the property and drive it**

```csharp
    /// <summary>The footer's primary button, for a caller-supplied <see cref="Footer"/>. It carries
    /// the busy spinner the preset's own default button gets for free. Its key semantics are added
    /// by the dialog key-routing work; here it is the spinner target only.</summary>
    public Button? DefaultButton { get; set; }
```

In the `IsBusy` setter, drive whichever exists:

```csharp
            if (_defaultButton is not null)
                _defaultButton.IsBusy = value;
            else if (DefaultButton is not null)
                DefaultButton.IsBusy = value;
```

- [ ] **Step 4: Run and confirm pass**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~WindowDialogFooterTests|FullyQualifiedName~DialogBusyTests"`
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise.Win32UI/Controls/WindowDialog.cs tests/Darkraise.Tests/Win32UI/WindowDialogFooterTests.cs
git commit -m "feat(win32ui): let a custom footer carry the spinner"
```

---

### Task 11: Give ModalDialog a result model

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/ModalDialog.cs:216-276` (`IsOpen`), `:392-409` (members)
- Test: `tests/Darkraise.Tests/Win32UI/ModalDialogResultTests.cs` (create)

**Interfaces:**
- Consumes: `DialogClosingEventArgs` from Task 1.
- Produces: `public DialogResult Result { get; protected set; }`, `public void Close(DialogResult)`, `public bool RequestClose(DialogResult)`, `public event Action<DialogClosingEventArgs>? Closing`, `public Button? DefaultButton { get; set; }`.

**Implementer:** dcc-superpower-companions:impl-opus-medium
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 2 = 5

- [ ] **Step 1: Write the failing tests**

Create `tests/Darkraise.Tests/Win32UI/ModalDialogResultTests.cs`:

```csharp
namespace Darkraise.Tests.Win32UI;

using Darkraise.Dialogs;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Theming;
using Xunit;

[Collection("ThemeManager")]
public class ModalDialogResultTests
{
    public ModalDialogResultTests() => ThemeManager.Initialize();

    [Fact]
    public void CloseRecordsItsResult()
    {
        var dialog = new ModalDialog { IsOpen = true };

        dialog.Close(DialogResult.OK);

        Assert.Equal(DialogResult.OK, dialog.Result);
        Assert.False(dialog.IsOpen);
    }

    [Fact]
    public void ReopeningClearsThePreviousResult()
    {
        var dialog = new ModalDialog { IsOpen = true };
        dialog.Close(DialogResult.OK);

        dialog.IsOpen = true;

        // These dialogs are long-lived fields reopened repeatedly; a stale OK would be reported for
        // every later dismissal.
        Assert.Equal(DialogResult.None, dialog.Result);
    }

    [Fact]
    public void RequestCloseHonoursAVeto()
    {
        var dialog = new ModalDialog { IsOpen = true };
        dialog.Closing += a => a.Cancel = true;

        Assert.False(dialog.RequestClose(DialogResult.Cancel));
        Assert.True(dialog.IsOpen);
        Assert.Equal(DialogResult.None, dialog.Result);
    }
}
```

- [ ] **Step 2: Run and confirm failure**

Expected: compile error — `Result`, `Close(DialogResult)`, `RequestClose`, `Closing` do not exist.

- [ ] **Step 3: Add the model**

In `ModalDialog.cs`:

```csharp
    /// <summary>What the last close completed with. Reset to <see cref="DialogResult.None"/> each
    /// time this dialog opens, so a reopened instance never reports the previous showing's result.</summary>
    public DialogResult Result { get; protected set; } = DialogResult.None;

    private bool _closePending;

    /// <summary>Raised before a close this dialog was asked to perform. Set
    /// <see cref="WindowClosingEventArgs.Cancel"/> to veto. A throwing handler vetoes, matching
    /// <see cref="Window.Closing"/>.</summary>
    public event System.Action<DialogClosingEventArgs>? Closing;

    /// <summary>The footer's primary button. Carries the busy spinner; its key semantics are added
    /// by the dialog key-routing work.</summary>
    public Button? DefaultButton { get; set; }

    /// <summary>Close unconditionally with <paramref name="result"/>, without raising
    /// <see cref="Closing"/>. Use <see cref="RequestClose"/> for a close a handler may veto.</summary>
    public void Close(DialogResult result)
    {
        Result = result;
        IsOpen = false;
    }

    /// <summary>Ask to close with <paramref name="result"/>. Returns whether the close went ahead.</summary>
    public bool RequestClose(DialogResult result)
    {
        if (!IsOpen || _closePending || IsBusy)
            return false;
        var handler = Closing;
        if (handler is not null)
        {
            var args = new DialogClosingEventArgs(result);
            try
            {
                handler(args);
            }
            catch (System.Exception)
            {
                return false; // a throwing handler vetoes — never a silent discard
            }
            if (args.Cancel)
                return false;
        }
        _closePending = true;
        Close(result);
        _closePending = false;
        return true;
    }
```

In the `IsOpen` setter's open branch, before `PushFocusScope`, add `Result = DialogResult.None;`.

- [ ] **Step 4: Run and confirm pass**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~ModalDialog"`
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise.Win32UI/Controls/ModalDialog.cs tests/Darkraise.Tests/Win32UI/ModalDialogResultTests.cs
git commit -m "feat(win32ui): give ModalDialog a result model"
```

---

### Task 12: Route the ModalDialog dismissals through the veto

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/ModalDialog.cs:68-72` (×), `:653-661` (Escape), `:671-674` (scrim)
- Test: `tests/Darkraise.Tests/Win32UI/ModalDialogResultTests.cs`

**Interfaces:**
- Consumes: `RequestClose(DialogResult)` from Task 11.
- Produces: nothing new.

**Implementer:** dcc-superpower-companions:impl-opus-low
**Evaluation:** files 1 - spec 0 - coupling 1 - risk 2 = 4

Rule S check: reducible = 2. Passes.

- [ ] **Step 1: Write the failing tests**

```csharp
    [Fact]
    public void EscapeReportsCancelAndCanBeVetoed()
    {
        var dialog = new ModalDialog { IsOpen = true, Dismissible = true };
        dialog.Closing += a => a.Cancel = true;

        dialog.OnKeyDownForTest(0x1B);

        Assert.True(dialog.IsOpen);
    }

    [Fact]
    public void EscapeCompletesWithCancelWhenNotVetoed()
    {
        var dialog = new ModalDialog { IsOpen = true, Dismissible = true };

        dialog.OnKeyDownForTest(0x1B);

        Assert.False(dialog.IsOpen);
        Assert.Equal(DialogResult.Cancel, dialog.Result);
    }
```

Add the seam to `ModalDialog.cs`: `internal bool OnKeyDownForTest(int keyCode) => OnKeyDown(keyCode);`

- [ ] **Step 2: Run and confirm failure**

Expected: `EscapeReportsCancelAndCanBeVetoed` FAILS — the arm assigns `IsOpen = false` directly.

- [ ] **Step 3: Change the three destinations**

The × closure: `if (!IsBusy) RequestClose(DialogResult.Cancel);`

The Escape arm:

```csharp
        if (keyCode == 0x1B && CanEscapeClose()) // VK_ESCAPE
        {
            RequestClose(DialogResult.Cancel);
            return true;
        }
```

The scrim click: `if (Dismissible && !IsBusy && !Contains(card, x, y)) RequestClose(DialogResult.Cancel);`

- [ ] **Step 4: Run and confirm pass**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~ModalDialog|FullyQualifiedName~AlertDialog"`
Expected: PASS — `ModalDialogTests` still passes, since `Closed` still fires.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise.Win32UI/Controls/ModalDialog.cs tests/Darkraise.Tests/Win32UI/ModalDialogResultTests.cs
git commit -m "fix(win32ui): let modal dismissals report and be vetoed"
```

---

### Task 13: Make AlertDialog report its result

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/AlertDialog.cs:134-158` (labels), `:297-311` (buttons)
- Test: `tests/Darkraise.Tests/Win32UI/ModalDialogResultTests.cs`

**Interfaces:**
- Consumes: `Result` (`protected set`), `Close(DialogResult)` from Task 11.
- Produces: `ConfirmText` / `CancelText` become `override string?`.

**Implementer:** dcc-superpower-companions:impl-opus-low
**Evaluation:** files 1 - spec 0 - coupling 1 - risk 2 = 4

- [ ] **Step 1: Write the failing tests**

```csharp
    [Fact]
    public void AlertConfirmReportsOk()
    {
        var alert = new AlertDialog { ConfirmText = "Delete", IsOpen = true };

        alert.ConfirmForTest();

        Assert.Equal(DialogResult.OK, alert.Result);
    }

    [Fact]
    public void AlertConfirmRecordsItsResultBeforeHandlersRun()
    {
        var alert = new AlertDialog { ConfirmText = "Delete", IsOpen = true };
        DialogResult seenInsideHandler = DialogResult.None;
        alert.Confirmed += () =>
        {
            seenInsideHandler = alert.Result;
            alert.IsBusy = true; // defers the close; the consumer closes later
        };

        alert.ConfirmForTest();

        // Recorded BEFORE Confirmed fires, so a handler that closes synchronously still reports OK.
        Assert.Equal(DialogResult.OK, seenInsideHandler);
    }
```

Add the seam to `AlertDialog.cs`: `internal void ConfirmForTest() => OnConfirmClicked();`

- [ ] **Step 2: Run and confirm failure**

Expected: FAIL — `Result` is `None`.

- [ ] **Step 3: Wire the buttons and rebase the labels**

Change the label properties to overrides. They must be declared `string?` to match the base and
avoid CS8765 on the setter, keep their current initialisers, and null-coalesce when writing
`Button.Text`, which is non-nullable:

```csharp
    public override string? ConfirmText
    {
        get => _confirmText;
        set
        {
            _confirmText = value ?? "";
            if (_confirmButton is not null)
                _confirmButton.Text = _confirmText;
        }
    }
```

Apply the same shape to `CancelText`, keeping its `"Cancel"` default.

In `OnConfirmClicked`, record the result **before** invoking handlers:

```csharp
        Result = DialogResult.OK;
        Confirmed?.Invoke();
```

Change the Cancel button's close to `Close(DialogResult.Cancel)` and the non-busy confirm close to
`Close(DialogResult.OK)`.

- [ ] **Step 4: Run and confirm pass**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~AlertDialog|FullyQualifiedName~ModalDialog"`
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise.Win32UI/Controls/AlertDialog.cs tests/Darkraise.Tests/Win32UI/ModalDialogResultTests.cs
git commit -m "feat(win32ui): report a result from AlertDialog"
```

---

### Task 14: Share the preset row and give ModalDialog presets

**Files:**
- Create: `src/Darkraise.Win32UI/Controls/DialogFooter.cs`
- Modify: `src/Darkraise.Win32UI/Controls/WindowDialog.cs:414-441`, `src/Darkraise.Win32UI/Controls/ModalDialog.cs`
- Test: `tests/Darkraise.Tests/Win32UI/ModalDialogResultTests.cs`

**Interfaces:**
- Consumes: `ConfirmText` / `CancelText` from Task 8; `DefaultButton` from Task 11.
- Produces: `public static class DialogFooter { public static Panel Right(params Control[] buttons); }` and `ModalDialog.Buttons` / `ConfirmText` / `CancelText`.

**Implementer:** dcc-superpower-companions:impl-opus-medium
**Evaluation:** files 2 - spec 0 - coupling 1 - risk 2 = 5

Rule S check: reducible = 3. Passes.

- [ ] **Step 1: Write the failing tests**

```csharp
    [Fact]
    public void ModalPresetRequiresAVerbLabel()
    {
        var dialog = new ModalDialog { Buttons = DialogButtons.OKCancel };

        // modals.md: buttons here name the result — never "OK" / "Yes".
        Assert.Throws<System.InvalidOperationException>(() => dialog.IsOpen = true);
    }

    [Fact]
    public void ModalPresetBuildsAVerbRowOnOpen()
    {
        var dialog = new ModalDialog { Buttons = DialogButtons.OKCancel, ConfirmText = "Save changes" };

        dialog.IsOpen = true;

        Assert.NotNull(dialog.DefaultButton);
        Assert.Equal("Save changes", dialog.DefaultButton!.Text);
    }

    [Fact]
    public void ModalRejectsYesNoPresets()
    {
        var dialog = new ModalDialog { Buttons = DialogButtons.YesNo, ConfirmText = "Keep" };

        Assert.Throws<System.InvalidOperationException>(() => dialog.IsOpen = true);
    }
```

- [ ] **Step 2: Run and confirm failure**

Expected: compile error — `ModalDialog.Buttons` does not exist.

- [ ] **Step 3: Extract the row builder and add the presets**

Create `DialogFooter.cs`:

```csharp
namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Layout;

/// <summary>Footer row construction shared by the dialog types, so one preset vocabulary serves both.</summary>
public static class DialogFooter
{
    /// <summary>A right-aligned row of footer buttons. Spacing and padding come from the host's band.</summary>
    public static Panel Right(params Control[] buttons)
    {
        var row = new Panel { Layout = new StackLayout(Orientation.Horizontal, 8) { Justify = StackJustify.End } };
        foreach (var button in buttons)
            row.Add(button);
        return row;
    }
}
```

On `ModalDialog`, add `Buttons`, `virtual ConfirmText`, `virtual CancelText`, and a lazy build run
from the `IsOpen` open branch **before** `PushFocusScope`, since that call does the first-focusable
walk and must see the buttons:

```csharp
    private void BuildPresetFooterIfNeeded()
    {
        if (Buttons is not { } preset || Footer is not null)
            return;
        if (preset is DialogButtons.YesNo or DialogButtons.YesNoCancel)
            throw new System.InvalidOperationException(
                "ModalDialog presets name the result; Yes/No belong to WindowDialog (modals.md)."
            );
        if (string.IsNullOrEmpty(ConfirmText))
            throw new System.InvalidOperationException("A ModalDialog preset requires ConfirmText — it names the result.");

        var confirm = new Button { Text = ConfirmText!, Variant = ButtonVariant.Primary, MinWidth = 80 };
        confirm.Click += () => RequestClose(DialogResult.OK);
        DefaultButton = confirm;

        Footer =
            preset == DialogButtons.OKCancel
                ? BuildCancelThen(confirm)
                : DialogFooter.Right(confirm);
    }

    private Panel BuildCancelThen(Button confirm)
    {
        var cancel = new Button { Text = CancelText ?? "Cancel", Variant = ButtonVariant.Secondary, MinWidth = 80 };
        cancel.Click += () => RequestClose(DialogResult.Cancel);
        return DialogFooter.Right(cancel, confirm);
    }
```

`Buttons` defaults to `null` here, as on `WindowDialog` — `AlertDialog` builds its own `Footer`, and
any other default would give it a second row.

- [ ] **Step 4: Run and confirm pass**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~ModalDialog|FullyQualifiedName~AlertDialog|FullyQualifiedName~WindowDialog"`
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise.Win32UI/Controls/DialogFooter.cs src/Darkraise.Win32UI/Controls/ModalDialog.cs src/Darkraise.Win32UI/Controls/WindowDialog.cs tests/Darkraise.Tests/Win32UI/ModalDialogResultTests.cs
git commit -m "feat(win32ui): give ModalDialog footer presets"
```

---

### Task 15: Cross-reference the two DialogButtons enums

**Files:**
- Modify: `src/Darkraise/Dialogs/DialogEnums.cs:27-30`
- Modify: `src/Darkraise/Automation/Dialog/AutomationDialog.cs:448-449`

**Interfaces:**
- Consumes: nothing.
- Produces: documentation only. No member or value changes.

**Implementer:** dcc-superpower-companions:impl-sonnet-low
**Evaluation:** files 1 - spec 0 - coupling 0 - risk 0 = 1

- [ ] **Step 1: Add the cross-references**

On `Darkraise.Dialogs.DialogButtons`:

```csharp
/// <summary>
/// Buttons to display on a themed dialog (<see cref="Darkraise.Win32UI.Controls.WindowDialog"/>,
/// <see cref="Darkraise.Win32UI.Controls.ModalDialog"/>).
/// <para>Not to be confused with <c>Darkraise.Automation.Dialog.DialogButtons</c>, which drives the
/// native MessageBox and carries Retry/Abort/Ignore members this one cannot render.</para>
/// </summary>
```

On `Darkraise.Automation.Dialog.DialogButtons`:

```csharp
/// <summary>
/// Button sets for the native MessageBox, converted by <c>ToMbButtons</c>.
/// <para>Not to be confused with <c>Darkraise.Dialogs.DialogButtons</c>, which is the themed-dialog
/// preset. Keep these two separate: this one has members the themed dialogs cannot render.</para>
/// </summary>
```

- [ ] **Step 2: Build and confirm no new warnings**

Run: `dotnet build "Darkraise Framework.slnx"`
Expected: succeeds; warning count unchanged.

- [ ] **Step 3: Commit**

```bash
git add src/Darkraise/Dialogs/DialogEnums.cs src/Darkraise/Automation/Dialog/AutomationDialog.cs
git commit -m "docs: distinguish the two DialogButtons enums"
```

---

### Task 16: Migrate the node editor dialog

**Files:**
- Modify: `../darkraise-modder/src/DarkraiseModder/Views/Studio/ScriptObjectDialog.cs:44-84`, `:114-124`, `:135-147`, `:153-190`
- Test: `../darkraise-modder/src/DarkraiseModder/Services/Scripts/ScriptVisualsTest.cs:1330-1380`

**Interfaces:**
- Consumes: `Buttons` default `null` (Task 7), `DefaultButton` (Task 10), `RequestClose`/`Closing` (Task 4).
- Produces: `ScriptObjectDialog.BuildContent` no longer returns a body containing the button row.

**Implementer:** dcc-superpower-companions:impl-opus-medium
**Evaluation:** files 2 - spec 0 - coupling 1 - risk 2 = 5

Rule S check: reducible = 3. Passes.

- [ ] **Step 1: Write the failing test**

In `ScriptVisualsTest.cs`, replace the assertions that walk the body for buttons:

```csharp
        // The dialog no longer carries its buttons inside the body: they live in the window's own
        // footer band, so the body holds only the editor rows.
        var body = ScriptObjectDialog.BuildContent(create, () => { }, () => { }, out _, out _, out _);
        Check("the-dialog-body-holds-no-button-row", !Descendants(body).OfType<Button>().Any());
        Check("the-dialog-offers-a-row-per-schema-field", ScriptObjectDialog.InputCount(create) == ScriptSchema.ForType("TStar")!.Fields.Count + 1);
```

- [ ] **Step 2: Run and confirm failure**

Run: `dotnet build src/DarkraiseModder/DarkraiseModder.csproj -c Debug` then the gate:
`$env:MODDER_SCRIPTVISUALSTEST="1"; src/DarkraiseModder/bin/Debug/net10.0-windows/DarkraiseModder.exe`
Expected: `the-dialog-body-holds-no-button-row` FAILS.

- [ ] **Step 3: Move the buttons to the footer**

In `BuildContent`, delete the `buttons` panel and its dock, returning a body that is the scroller
alone. Return the two buttons through new out-parameters so the window can mount them:

```csharp
    internal static Panel BuildContent(
        ScriptObjectEditor editor,
        Action accept,
        Action cancel,
        out Func<NewScriptObjectResult> read,
        out Func<string?> validate,
        out Action<string, string> setField,
        out Control footer,
        out Button? defaultButton
    )
```

Build the footer with the framework helper:

```csharp
        var cancelButton = new Button { Text = editor.IsReadOnly ? "Close" : "Cancel", Variant = ButtonVariant.Secondary, MinWidth = 84 };
        cancelButton.Click += cancel;

        if (editor.IsReadOnly)
        {
            footer = DialogFooter.Right(cancelButton);
            defaultButton = null;
        }
        else
        {
            var ok = new Button { Text = "OK", Variant = ButtonVariant.Primary, MinWidth = 84 };
            ok.Click += accept;
            footer = DialogFooter.Right(cancelButton, ok);
            defaultButton = ok;
        }
```

In `Frame`, mount them and leave `Buttons` at its new `null` default:

```csharp
    private static WindowDialog Frame(ScriptObjectEditor editor, Panel content, Control footer, Button? defaultButton)
    {
        content.Width = editor.HasCode ? CodeWidth : Width;
        return new WindowDialog
        {
            Title = editor.Title,
            Content = content,
            Footer = footer,
            DefaultButton = defaultButton,
            Size = DialogSize.Auto,
            Resizable = true,
        };
    }
```

Apply the same treatment to `EditNoteAsync`, whose single Close button becomes
`DialogFooter.Right(close)` on the dialog's `Footer`.

- [ ] **Step 4: Run and confirm pass**

Run the gate again.
Expected: PASS, and a manual open of a node editor shows **one** button row.

- [ ] **Step 5: Commit**

```bash
git -C ../darkraise-modder add src/DarkraiseModder/Views/Studio/ScriptObjectDialog.cs src/DarkraiseModder/Services/Scripts/ScriptVisualsTest.cs
git -C ../darkraise-modder commit -m "fix(studio): put the node dialog buttons in its footer"
```

---

### Task 17: Fold the modder's local footer helpers into the framework

**Files:**
- Modify: `../darkraise-modder/src/DarkraiseModder/Views/ShellView.cs:410, 507, 523, 622, 646, 727`

**Interfaces:**
- Consumes: `DialogFooter.Right` from Task 14.
- Produces: nothing; deletes a local helper.

**Implementer:** dcc-superpower-companions:impl-sonnet-high
**Evaluation:** files 1 - spec 0 - coupling 1 - risk 1 = 3

- [ ] **Step 1: Replace the five call sites**

Change each `FooterRight(...)` call to `DialogFooter.Right(...)` and delete the private helper at
`:727-734`. Add `using Darkraise.Win32UI.Controls;` if not already present.

- [ ] **Step 2: Build**

Run: `dotnet build src/DarkraiseModder/DarkraiseModder.csproj -c Debug`
Expected: succeeds, 0 errors.

- [ ] **Step 3: Run the shell gates**

Run the `MODDER_SHELLTEST`, `MODDER_APPLYTEST` and `MODDER_HOMETEST` gates.
Expected: all PASS.

- [ ] **Step 4: Commit**

```bash
git -C ../darkraise-modder add src/DarkraiseModder/Views/ShellView.cs
git -C ../darkraise-modder commit -m "refactor(shell): use the framework footer helper"
```

---

### Task 18: Whole-branch verification

**Files:**
- Test: the full framework suite and the modder regression runner

**Interfaces:**
- Consumes: every task above.
- Produces: the evidence for the owner's gate.

**Implementer:** dcc-superpower-companions:impl-sonnet-high
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 0 = 3

- [ ] **Step 1: Format**

Run: `csharpier format .` in both repos. Commit any reflow separately as `style: apply csharpier`.

- [ ] **Step 2: Full framework suite**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj`
Expected: no failures, and no increase in the warning count.

- [ ] **Step 3: Modder build and targeted gates**

Run the modder build, then `MODDER_SCRIPTVISUALSTEST`, `MODDER_SHELLTEST`, `MODDER_APPLYTEST`,
`MODDER_HOMETEST`, `MODDER_PROJBROWSERTEST`.
Expected: all PASS.

**Do NOT run the full `scripts/run-regression.ps1` sweep here.** The owner's standing rule is a
visual check of `begin.svr` before any full-suite or corpus run.

- [ ] **Step 4: Shut down build servers**

Run: `dotnet build-server shutdown` in both repos.

- [ ] **Step 5: Report for the owner's gate**

Summarise: suite counts before and after, the gates run, and the two behaviour changes that need the
owner's eyes — Escape now completes with `Cancel` on the `OK`/`YesNo` presets, and the caption ×
now asks before closing on every framework-chromed window.

---

## Self-review

**Spec coverage.** Decision 1 (veto extending the inherited contract) → Tasks 2, 4, 5, 6. Decision 2
(unseal + derived args) → Task 1. Decision 3 (`ConfirmText`/`CancelText`) → Tasks 8, 13, 14.
Decision 4 (`Buttons` default `null`, four call sites) → Task 7. Decision 5 (ModalDialog result
model) → Tasks 11, 12, 13, 14. Decision 6 (enum cross-references) → Task 15. Decision 7 (key routing
out of scope) → honoured; Task 6 changes only the *destination* of the existing arms. The caption-×
defect → Task 3. `DefaultButton` on both types → Tasks 10, 11. `MinWidth` floor → Task 8. Migration →
Tasks 16, 17.

**Gap found and closed:** the spec's "public right-aligned footer row builder" had no task of its
own; it is now Task 14's `DialogFooter.Right`, consumed by Tasks 16 and 17.

**Placeholder scan.** No TBDs; every code step carries the actual code.

**Type consistency.** `RequestClose(DialogResult)` returns `bool` in Tasks 4, 6, 11, 12.
`DialogClosingEventArgs.Result` is get-only in Tasks 1, 4, 11. `DefaultButton` is `Button?` in Tasks
10, 11, 14, 16. `DialogFooter.Right(params Control[])` matches its uses in Tasks 14, 16, 17.
`Result` is `protected set` on `ModalDialog` (Task 11) as Task 13 requires.
