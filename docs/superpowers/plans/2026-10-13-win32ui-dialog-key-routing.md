# Dialog Enter/Escape Key Routing Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: the skill the **Execution:** line names — dr-superpowers:subagent-driven-development for `subagent`, dr-superpowers:executing-plans for `inline`. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Give the focused control Enter and Escape before a dialog acts on them, and give both dialog types a default action on Enter.

**Architecture:** `WindowDialog` stops pre-empting in `HandleMessage` and acts from an `OnKeyDown` override the router reaches last. The router bounds Enter and Escape at the topmost focus scope. `TextBox` forwards an unhandled Enter from its native EDIT the way it already forwards Escape.

**Tech Stack:** C# / .NET 10, `Darkraise.Win32UI`, xUnit v3 on Microsoft Testing Platform.

**Spec:** docs/superpowers/specs/2026-09-04-win32ui-dialog-key-routing-design.md

**Execution:** inline — `claude --model sonnet --effort high` — 2 of 9 tasks are heavy (Tasks 1 and 5) and are delegated; the rest are self-implemented

**Plan review:** 2026-10-13 — dr-superpowers:judge-opus — executability 16 / coherence 16 / coverage 17 / assumptions 14 (round 2)

**Parallelism:** sequential — one chain through the router, the two dialog types and `TextBox`

## Global Constraints

- Work on branch `feat/dialog-key-routing`, cut from `master`. Commits are local only; never push. The working tree is clean before Task 1 starts (`git status --short` prints nothing).
- No test creates a window handle. Never call `Show`, `ShowAsync` or `ShowCore` in a test. Headless pattern: `var router = new InputRouter(window); window.SetInputRouterForTest(router);`, then `router.SetFocus(control)` and `router.HandleKeyDown(vk)`.
- Every new Win32UI test class carries `[Collection("ThemeManager")]` and calls `ThemeManager.Initialize()` in its constructor, except a class that calls `Window.HandleMessage` or `DispatchPreviewChord`, which carries `[Collection("UiZoom")]` instead.
- The test projects have implicit usings and a global `using Xunit;`.
- Run tests with `tools/test.sh --project win32ui <filter text>`; never raw `dotnet test`. Format changed C# files with `csharpier format <files>` (not `dotnet csharpier`).
- `TreatWarningsAsErrors` is on in `Darkraise.Win32UI` and `Darkraise.Imaging.Editor`.
- Write no comment beyond the ones a step gives. Commit messages are conventional (`<type>(<scope>): <subject>`, 50 characters, imperative) with no attribution lines.
- A `git commit` can fail once on `.git/index.lock` because another tool briefly runs git here. Confirm the lock file is gone and retry; never delete it.
- If a test outside the task's own files fails after a change, stop and report it. Do not edit it.

## Contracts

- `InputRouter.HandleEnter(Control? bubbleStart) : bool`, internal — produced by Task 1, consumed by Task 5.
- Scope rule, produced by Task 1: an Enter or Escape nothing claims stops at `InputRouter.CurrentFocusScope` (the topmost pushed scope, else the window); with nothing focused the bubble starts there.
- `WindowDialog.CancelButton : Button?`, public — produced by Task 2, consumed by Tasks 6 and 9.
- `WindowDialog` key behaviour, produced by Task 2 and consumed by Tasks 5 and 7: its `OnKeyDown` override closes with the preset's default result on an Enter nothing claimed (or clicks `DefaultButton`), and closes with `DialogResult.Cancel` on an Escape nothing claimed (or clicks `CancelButton`); `HandleMessage` no longer acts on either key.
- `ModalDialog` Enter behaviour, produced by Task 3 and consumed by Tasks 5 and 9: an Enter nothing claimed clicks an enabled, visible `DefaultButton` while the dialog is open and not busy.
- `TextBox.SubmitConsumesEnter : bool`, public, default `true`; `TextBox.HandleEnterKey() : bool`, `TextBox.HandleEnterKeyDown(bool shift, bool ctrl) : bool`, `TextBox.SwallowsEnterChar(bool shift, bool ctrl) : bool`, `TextBox.TakePendingEnterCharSwallow() : bool`, all internal — produced by Task 5.
- `NumberInput.SubmitConsumesEnter : bool`, public, default `false` — produced by Task 5, consumed by Task 9.
- `WindowDialog.InitialFocusTarget() : Button?` and `WindowDialog.PlaceInitialFocus() : void`, internal — produced and consumed by Task 6.

## Assumptions (evidence)

Verified against master `cc19a2f8` on 2026-10-13 unless marked.

- `codex off — plugin-not-enabled` (executor gate probe, 2026-10-13): no `**Executor:**` lines.
- A headless `WindowDialog` closes synchronously: `RequestClose(result)` → `Close(result)` → `CompleteClose`, because `Handle` is zero, so `dialog.Result` is assertable (`WindowDialog.Close`).
- `Button.OnClick` raises `Click` and runs `Command` when not busy (`Button.cs`, `OnClick`).
- `TextBox` and `Textarea` do not override `OnKeyDown` (`rg "override bool OnKeyDown" TextBox.cs Textarea.cs`: no hit), so a bubble that starts at a text box does not raise `Submitted` a second time.
- `InputRouter.SetFocus` sets `control.IsFocused = true` (`InputRouter.cs`, `SetFocus`).
- `KeyChord.KeyCode` is the virtual key (`LassoToolController`: `chord is { KeyCode: 0x0D }`).
- `IDismissibleOverlay` has one member, `Control? DismissForEscape()`; `InputRouter.PushOverlay` is internal.
- `Window.Closing` is `Action<WindowClosingEventArgs>` with a settable `Cancel`.
- `AlertDialog` references neither `Buttons` nor `DefaultButton` (`rg "Buttons|DefaultButton" AlertDialog.cs`: no hit), so its `DefaultButton` stays null.
- `FocusManager.GetNextFocusable(scope, null, false)` returns the scope itself when it is focusable (`FocusScopeTests.PushFocusScope_ScopeRootItselfFocusable_BecomesInitialFocus`).
- `ModalDialog` is focusable, so today, with `GetInitialFocus()` returning null, an opening dialog focuses **itself**, not its first child. Three tests pin that with a `Button` as `Content`: `FocusScopeTests.ModalDialog_Open_TrapsTab_BackgroundButtonBehindScrimNeverReached`, `ModalDialog_ShiftTab_WrapsWithinCard` and `StackedModalDialogs_ClosingTopRestoresFocusToDialogBeneath`. Task 6 rewrites their assertions. Tab order inside a modal is dialog, content, close × (from `ModalDialog_ShiftTab_WrapsWithinCard`).
- `Control.Dispose()` does not detach the control from its parent (`Control.cs`, `Dispose`), so a box disposed by its own handler still has a parent chain to bubble through; Task 5's dispose test relies on that.
- `AlertDialog`'s type-to-confirm input wires no `Submitted` (`rg Submitted AlertDialog.cs`: no hit), so its Enter takes the forward path.
- A consumer's `onShown` focus call winning over the dialog's initial focus needs a live window and has no headless test: `DialogModalHost.Run` calls `onShown` after `dialog.Show`, and Task 6 places focus inside `ShowCore`. It is on Task 9's desktop list.
- Seams that exist: `WindowDialog.ContentRoot`, `ModalDialog.OnKeyDownForTest`, `NumberInput.InputBox`, `NumberInput.SetTextForHostTest`, `DataGrid.NumberEditorForTest`, `FileBrowserView.ListForTest`, `EntriesForTest`, `NameBoxForTest`, `CurrentDirForTest`, `ListBox.SelectFromClickForTest(row, ctrl, shift)`.
- Demo page labels for `tools/capture.sh` are `WindowDialog` and `Dialog` (`WindowDialogDemos.Entries`, `ModalDemos.Entries`). In `WindowDialogDemos`, `Trigger(string, Func<WindowDialog>)` is a local function inside `BuildPage`; `Section(heading, code, items)` and `ModalDemos.BuildModalDemo(string, Func<Control>)` have the shapes Task 9 uses; `IconKind.Scaling` exists.
- `ContainerControl.PropagateVisualMode` stamps `OwnerWindow` on descendants; `AlertDialog.ConfirmInput` and `TextBox.SimulateTypedTextForTest` exist; `FilePickerFactory.Create(mode, title, filter, initialDir, defaultName, multiSelect)` takes those six arguments; `VirtualKeys.Return` and `VirtualKeys.Escape` exist in `Darkraise.Win32UI.Core` (all confirmed by the round 2 plan review against source).
- `python` runs in Git Bash on this machine (`python --version`: Python 3.14.6, 2026-10-13). `.superpowers/` is git-ignored (`git check-ignore .superpowers/run`: listed, 2026-10-13).
- `docs/superpowers/` is git-ignored, and `git add <path>` refuses even a tracked file there without `-f` (observed 2026-10-13), so Task 9 stages the register with `git add -f`.
- `scripts/register` has no verb that appends to a note (`register set --note` replaces it), so Task 9 appends to row 153 with a short script and then verifies the row by search.
- `Window.PreviewKeyDown`'s and `WindowDialog.IsBusy`'s summaries already describe the new behaviour and are left as they are; the spec lists them among comments to revisit.
- The router tests use plain probe controls as focus scopes, not a `Drawer` or a `Popover`: the rule reads `CurrentFocusScope` and does not know who pushed it.
- `EditSubclassProc`'s `owner._pendingEnterCharSwallow = false;` at the top of its `WM_KEYDOWN` branch has no headless seam, because the procedure needs a live EDIT. Task 9's desktop note ("two Enters in a row in a text field") covers it.
- unverified — Task 2 verifies it: `WindowDialog.HandleMessage(WM_KEYDOWN, …)` runs headless once a router is set. Task 2 Step 2 names the fallback if it throws.
- unverified — Task 1 verifies it: no existing test asserts that an unclaimed Enter or Escape leaves an open focus scope. Task 1 Step 6 runs the whole Win32UI suite.
- unverified — Task 6 verifies it: no test other than the three named above pins a modal's initial focus on the dialog itself. Task 6 Step 7 runs the whole Win32UI suite and the editor suite.

Decisions this plan adds to the approved spec. Each was found while planning, and the owner accepted all of them on 2026-10-13:

- **Forward guard.** The spec skips the EDIT forward when the `Submitted` handler disposed the box. Task 5 also skips it when the handler moved focus: it compares the router's focused control before and after the handler runs. An Enter with no handler is forwarded unconditionally, as Escape is. Evidence: `DataGrid.OnInlineEditorSubmitted` and the editor's `ValueField.ReturnFocus` both end the edit and move focus; without the guard their Enter would continue to ancestors once `NumberInput` forwards.
- **`Collapsible`, Task 4.** `Collapsible.OnKeyDown` ends in `base.OnKeyDown` and `ActivatesOnEnter` is true, so an Enter no descendant claims toggles the pane. A forwarded Enter from a field inside a pane would collapse it. `Collapsible` is the only container among the `ActivatesOnEnter` overrides in the framework, the modder and darkfoto (`rg "override bool ActivatesOnEnter"`, 2026-10-13); the rest are leaf buttons.
- **In-repo opt-outs.** The spec says nothing in this repo must migrate. Task 5 sets `SubmitConsumesEnter = true` on `DataGrid`'s number editor and in `ValueField`, because their `Submitted` handler is the whole action.
- **Stale preset buttons.** `WindowDialog.BuildContent` rebuilds the preset footer only when `Footer` is null, so `new WindowDialog { Buttons = OKCancel, Footer = x }` keeps a detached preset button in `_defaultButton`. Task 6 clears both private fields when `Footer` is set.
- **Initial focus shows the focus ring** (`focusVisible: true`), so the user can see which button Enter activates. The spec does not say.
- **Sweeps** the spec's Risks assigned to the plan, run 2026-10-13 with `rg "override bool OnKeyDown"` filtered for each key across framework `src` and `samples`, modder `src` and darkfoto `src`. Enter claimers that host a text field wire it (`DataGrid` inline editors, `TagsInput`, `FileBrowserView`); only `Collapsible` hosts arbitrary content. No Escape claimer was found parenting a `ModalDialog` or `Drawer`; that is not proven for a drawer placed inside a `TabControl` page in a consumer, and Task 9's full suites and the desktop checklist are the gate.

Plan review: round 1 found two Critical and six Important findings, all fixed; round 2 found none Critical and one Important (the row 153 append had no check), fixed after the round. The assumptions score of 14 sits at the bottom of the passing band: the remaining unverified items are the three marked `unverified` above, each with a verifying step.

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

**Files:**
- Modify: `src/Darkraise.Win32UI/Core/InputRouter.cs`
- Create: `tests/Darkraise.Win32UI.Tests/DialogKeyScopeTests.cs`

**Interfaces:**
- Consumes: nothing.
- Produces: `InputRouter.HandleEnter` and the scope rule (Contracts).

**Items:** 144

**Implementer:** dr-superpowers:impl-sonnet-high
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 2 = 5

- [ ] **Step 1: Check the tree is clean and cut the branch**

```bash
git status --short
git checkout -b feat/dialog-key-routing master
```

Expected: `git status --short` prints nothing. If it prints anything, stop and report it before cutting the branch.

- [ ] **Step 2: Write the failing tests**

Create `tests/Darkraise.Win32UI.Tests/DialogKeyScopeTests.cs`:

```csharp
namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Enter and Escape are the two keys a dialog acts on. One nothing claims stops at the topmost
/// focus scope, and with nothing focused it starts there, so it can never act on what lies
/// behind an open modal. Every other key keeps the unbounded bubble.
/// </summary>
[Collection("ThemeManager")]
public class DialogKeyScopeTests
{
    public DialogKeyScopeTests() => ThemeManager.Initialize();

    private const int VkReturn = 0x0D;
    private const int VkEscape = 0x1B;
    private const int VkA = 0x41;

    private sealed class KeyProbe : ContainerControl
    {
        public bool ShouldHandle;
        public readonly List<int> Keys = [];

        public KeyProbe() => Focusable = true;

        protected internal override bool OnKeyDown(int keyCode)
        {
            Keys.Add(keyCode);
            return ShouldHandle;
        }
    }

    private sealed class ProbeWindow : Window
    {
        public readonly List<int> Keys = [];

        protected internal override bool OnKeyDown(int keyCode)
        {
            Keys.Add(keyCode);
            return false;
        }
    }

    private static (ProbeWindow Window, InputRouter Router) Wire()
    {
        var window = new ProbeWindow { Width = 800, Height = 600 };
        var router = new InputRouter(window);
        window.SetInputRouterForTest(router);
        return (window, router);
    }

    private static (KeyProbe Scope, KeyProbe Inner) OpenScope(ProbeWindow window, InputRouter router)
    {
        var scope = new KeyProbe();
        scope.OwnerWindow = window;
        scope.IsVisualNode = true;
        var inner = new KeyProbe();
        scope.Add(inner);
        window.Add(scope);
        router.PushFocusScope(scope);
        router.SetFocus(inner);
        return (scope, inner);
    }

    [Theory]
    [InlineData(VkReturn)]
    [InlineData(VkEscape)]
    public void WithNothingFocused_TheKeyReachesTheWindow(int key)
    {
        var (window, router) = Wire();

        router.HandleKeyDown(key);

        Assert.Equal(new[] { key }, window.Keys);
    }

    [Fact]
    public void WithNothingFocused_AnyOtherKeyIsStillDropped()
    {
        var (window, router) = Wire();

        Assert.False(router.HandleKeyDown(VkA));

        Assert.Empty(window.Keys);
    }

    [Theory]
    [InlineData(VkReturn)]
    [InlineData(VkEscape)]
    public void InsideAScope_TheKeyStopsAtTheScope(int key)
    {
        var (window, router) = Wire();
        var (scope, inner) = OpenScope(window, router);

        Assert.False(router.HandleKeyDown(key));

        Assert.Equal(new[] { key }, inner.Keys);
        Assert.Equal(new[] { key }, scope.Keys);
        Assert.Empty(window.Keys);
    }

    [Fact]
    public void InsideAScope_AnyOtherKeyStillReachesTheWindow()
    {
        var (window, router) = Wire();
        OpenScope(window, router);

        router.HandleKeyDown(VkA);

        Assert.Equal(new[] { VkA }, window.Keys);
    }

    [Theory]
    [InlineData(VkReturn)]
    [InlineData(VkEscape)]
    public void WithFocusStrandedOutsideTheScope_TheKeyStartsAtTheScope(int key)
    {
        var (window, router) = Wire();
        var outside = new KeyProbe();
        window.Add(outside);
        var (scope, _) = OpenScope(window, router);
        router.SetFocus(outside);

        router.HandleKeyDown(key);

        Assert.Empty(outside.Keys);
        Assert.Equal(new[] { key }, scope.Keys);
        Assert.Empty(window.Keys);
    }

    [Theory]
    [InlineData(VkReturn)]
    [InlineData(VkEscape)]
    public void WithNothingFocusedAndAScopeOpen_TheKeyStartsAtTheScope(int key)
    {
        var (window, router) = Wire();
        var (scope, inner) = OpenScope(window, router);
        router.SetFocus(null);

        router.HandleKeyDown(key);

        Assert.Empty(inner.Keys);
        Assert.Equal(new[] { key }, scope.Keys);
        Assert.Empty(window.Keys);
    }

    [Fact]
    public void InsideADetachedRoot_EnterEndsAtThatRoot()
    {
        var (window, router) = Wire();
        var root = new KeyProbe();
        var inner = new KeyProbe();
        root.Add(inner);
        router.SetFocus(inner);

        Assert.False(router.HandleKeyDown(VkReturn));

        Assert.Equal(new[] { VkReturn }, root.Keys);
        Assert.Empty(window.Keys);
    }

    [Fact]
    public void AControlThatClaimsEnter_StopsTheBubble()
    {
        var (window, router) = Wire();
        var (scope, inner) = OpenScope(window, router);
        inner.ShouldHandle = true;

        Assert.True(router.HandleKeyDown(VkReturn));

        Assert.Empty(scope.Keys);
    }

    [Fact]
    public void HandleEnter_BubblesFromTheStartItIsGiven()
    {
        var (window, router) = Wire();
        var (scope, inner) = OpenScope(window, router);
        scope.ShouldHandle = true;

        Assert.True(router.HandleEnter(inner));

        Assert.Equal(new[] { VkReturn }, scope.Keys);
    }
}
```

- [ ] **Step 3: Run the tests to verify they fail**

Run: `tools/test.sh --project win32ui DialogKeyScope`
Expected: a build failure, `'InputRouter' does not contain a definition for 'HandleEnter'`.

- [ ] **Step 4: Add `HandleEnter` and the bounded bubble**

In `src/Darkraise.Win32UI/Core/InputRouter.cs`, insert directly after the closing brace of `HandleEscape`:

```csharp
    /// <summary>
    /// The single crossing point for VK_RETURN — reached from <see cref="HandleKeyDown"/> and from a
    /// native-EDIT host's forwarded Enter (<c>TextBox.HandleEnterKey</c>), which skips
    /// <see cref="HandleKeyDown"/> because OS keyboard focus sits on its EDIT.
    /// </summary>
    internal bool HandleEnter(Control? bubbleStart)
    {
        _lastInputWasKeyboard = true;
        return BubbleDialogKey(bubbleStart, VirtualKeys.Return);
    }

    /// <summary>
    /// <see cref="BubbleKeyDown"/> for the two keys a dialog acts on. It stops at the topmost focus
    /// scope, so a key nothing claims cannot act on what lies behind an open modal, and it starts at
    /// that scope when nothing inside it holds focus.
    /// </summary>
    private bool BubbleDialogKey(Control? start, int keyCode)
    {
        var scope = CurrentFocusScope;
        if (start is null || (!ReferenceEquals(scope, _window) && !IsWithinScope(start, scope)))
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

`IsWithinScope(Control, Control)` already exists in this file as a private static method; use it as shown and add no new helper.

In `HandleKeyDown`, replace its last statement

```csharp
        return BubbleKeyDown(FocusedControl, keyCode);
```

with

```csharp
        return keyCode == VirtualKeys.Return ? HandleEnter(FocusedControl) : BubbleKeyDown(FocusedControl, keyCode);
```

In `HandleEscape`, replace its last statement

```csharp
        return BubbleKeyDown(bubbleStart, VkEscape);
```

with

```csharp
        return BubbleDialogKey(bubbleStart, VkEscape);
```

Leave `BubbleKeyDown` itself unchanged.

- [ ] **Step 5: Run the tests to verify they pass**

Run: `tools/test.sh --project win32ui DialogKeyScope`
Expected: `failed 0`, 13 succeeded.

- [ ] **Step 6: Run the whole Win32UI suite**

Run: `tools/test.sh --project win32ui`
Expected: `failed 0`. If a test fails because it expected an unclaimed Enter or Escape to leave an open scope, stop and report its name and assertion.

- [ ] **Step 7: Format and commit**

```bash
csharpier format src/Darkraise.Win32UI/Core/InputRouter.cs tests/Darkraise.Win32UI.Tests/DialogKeyScopeTests.cs
git add src/Darkraise.Win32UI/Core/InputRouter.cs tests/Darkraise.Win32UI.Tests/DialogKeyScopeTests.cs
git commit -m "feat(input): bound Enter and Escape at the scope"
```

---

### Task 2: WindowDialog: act from OnKeyDown

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/WindowDialog.cs`
- Modify: `tests/Darkraise.Win32UI.Tests/WindowDialogFooterTests.cs`
- Modify: `tests/Darkraise.Win32UI.Tests/DialogVetoTests.cs`
- Create: `tests/Darkraise.Win32UI.Tests/WindowDialogKeyTests.cs`
- Create: `tests/Darkraise.Win32UI.Tests/WindowDialogPreviewKeyTests.cs`

**Interfaces:**
- Consumes: the scope rule (Contracts): with nothing focused, the router offers Enter and Escape to the window.
- Produces: `WindowDialog.CancelButton` (Contracts).

**Items:** 144

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 1 - risk 2 = 4

- [ ] **Step 1: Write the failing key tests**

Create `tests/Darkraise.Win32UI.Tests/WindowDialogKeyTests.cs`:

```csharp
using Darkraise.Dialogs;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Win32UI.Tests;

/// <summary>
/// A WindowDialog acts on Enter and Escape only after the focused control and any open overlay
/// have declined them.
/// </summary>
[Collection("ThemeManager")]
public class WindowDialogKeyTests
{
    public WindowDialogKeyTests() => ThemeManager.Initialize();

    private const int VkReturn = 0x0D;
    private const int VkEscape = 0x1B;

    private sealed class FakeOverlay : IDismissibleOverlay
    {
        public int Dismissals;

        public Control? DismissForEscape()
        {
            Dismissals++;
            return null;
        }
    }

    private static InputRouter Wire(WindowDialog dialog)
    {
        var router = new InputRouter(dialog);
        dialog.SetInputRouterForTest(router);
        return router;
    }

    private static IEnumerable<Control> Descendants(Control? c)
    {
        if (c is not ContainerControl container)
            yield break;
        foreach (var child in container.Children)
        {
            yield return child;
            foreach (var g in Descendants(child))
                yield return g;
        }
    }

    private static Button FooterButton(WindowDialog dialog, string text) =>
        Descendants(dialog.ContentRoot).OfType<Button>().Single(b => b.Text == text);

    private static (WindowDialog Dialog, Button Save, Button Discard) CustomFooter()
    {
        var save = new Button { Text = "Save" };
        var discard = new Button { Text = "Discard" };
        var row = new Panel();
        row.Add(discard);
        row.Add(save);
        var dialog = new WindowDialog
        {
            Buttons = null,
            Footer = row,
            DefaultButton = save,
            CancelButton = discard,
        };
        return (dialog, save, discard);
    }

    [Theory]
    [InlineData(DialogButtons.OK, DialogResult.OK)]
    [InlineData(DialogButtons.OKCancel, DialogResult.OK)]
    [InlineData(DialogButtons.YesNo, DialogResult.Yes)]
    [InlineData(DialogButtons.YesNoCancel, DialogResult.Yes)]
    public void Enter_OnAPreset_ClosesWithItsDefaultResult(DialogButtons buttons, DialogResult expected)
    {
        var dialog = new WindowDialog { Buttons = buttons };
        var router = Wire(dialog);

        Assert.True(router.HandleKeyDown(VkReturn));

        Assert.Equal(expected, dialog.Result);
    }

    [Fact]
    public void Escape_ClosesWithCancel()
    {
        var dialog = new WindowDialog { Buttons = DialogButtons.YesNo };
        var router = Wire(dialog);

        Assert.True(router.HandleKeyDown(VkEscape));

        Assert.Equal(DialogResult.Cancel, dialog.Result);
    }

    [Fact]
    public void Escape_OnANonDismissibleDialog_DoesNothing()
    {
        var dialog = new WindowDialog { Buttons = DialogButtons.OK, Dismissible = false };
        var router = Wire(dialog);

        Assert.False(router.HandleKeyDown(VkEscape));

        Assert.Equal(DialogResult.None, dialog.Result);
    }

    [Fact]
    public void Enter_OnAFocusedCancelButton_ActivatesCancel()
    {
        var dialog = new WindowDialog { Buttons = DialogButtons.OKCancel };
        var router = Wire(dialog);
        router.SetFocus(FooterButton(dialog, "Cancel"));

        Assert.True(router.HandleKeyDown(VkReturn));

        Assert.Equal(DialogResult.Cancel, dialog.Result);
    }

    [Fact]
    public void Enter_WithACustomFooter_ClicksTheNominatedDefaultButton()
    {
        var (dialog, save, _) = CustomFooter();
        int saves = 0;
        save.Click += () => saves++;
        var router = Wire(dialog);

        Assert.True(router.HandleKeyDown(VkReturn));

        Assert.Equal(1, saves);
        Assert.Equal(DialogResult.None, dialog.Result);
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void Enter_SkipsADefaultButtonThatIsDisabledOrHidden(bool enabled, bool visible)
    {
        var (dialog, save, _) = CustomFooter();
        save.Enabled = enabled;
        save.Visible = visible;
        int saves = 0;
        save.Click += () => saves++;
        var router = Wire(dialog);

        Assert.False(router.HandleKeyDown(VkReturn));

        Assert.Equal(0, saves);
        Assert.Equal(DialogResult.None, dialog.Result);
    }

    [Fact]
    public void Escape_WithACustomFooter_ClicksTheNominatedCancelButton()
    {
        var (dialog, _, discard) = CustomFooter();
        int discards = 0;
        discard.Click += () => discards++;
        var router = Wire(dialog);

        Assert.True(router.HandleKeyDown(VkEscape));

        Assert.Equal(1, discards);
        Assert.Equal(DialogResult.None, dialog.Result);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Escape_WithoutAUsableCancelButton_ClosesWithCancel(bool nominateDisabledButton)
    {
        var (dialog, _, discard) = CustomFooter();
        if (nominateDisabledButton)
            discard.Enabled = false;
        else
            dialog.CancelButton = null;
        var router = Wire(dialog);

        Assert.True(router.HandleKeyDown(VkEscape));

        Assert.Equal(DialogResult.Cancel, dialog.Result);
    }

    [Theory]
    [InlineData(VkReturn)]
    [InlineData(VkEscape)]
    public void WhileBusy_TheDialogActsOnNeitherKey(int key)
    {
        var dialog = new WindowDialog { Buttons = DialogButtons.OKCancel, IsBusy = true };
        var router = Wire(dialog);

        Assert.False(router.HandleKeyDown(key));

        Assert.Equal(DialogResult.None, dialog.Result);
    }

    [Fact]
    public void AfterTheDialogClosed_EnterDoesNotClickTheDefaultButtonAgain()
    {
        var (dialog, save, _) = CustomFooter();
        int saves = 0;
        save.Click += () => saves++;
        var router = Wire(dialog);
        dialog.Close(DialogResult.OK);

        Assert.False(router.HandleKeyDown(VkReturn));

        Assert.Equal(0, saves);
    }

    [Fact]
    public void AnOpenOverlay_ClaimsEscapeBeforeTheDialog()
    {
        var dialog = new WindowDialog { Buttons = DialogButtons.OKCancel };
        var router = Wire(dialog);
        var overlay = new FakeOverlay();
        router.PushOverlay(overlay);

        Assert.True(router.HandleKeyDown(VkEscape));

        Assert.Equal(1, overlay.Dismissals);
        Assert.Equal(DialogResult.None, dialog.Result);
    }
}
```

- [ ] **Step 2: Write the failing preview hook tests**

Create `tests/Darkraise.Win32UI.Tests/WindowDialogPreviewKeyTests.cs`:

```csharp
using Darkraise.Dialogs;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Win32UI.Tests;

/// <summary>
/// A WindowDialog offers Enter and Escape to its preview hooks before it acts on them, like every
/// other key and every other window.
/// </summary>
// UiZoom, not ThemeManager: these tests dispatch a WM_KEYDOWN, which consults the static app hook
// that AppPreviewKeyDownTests sets, so they run in the collection that never runs beside another.
[Collection("UiZoom")]
public class WindowDialogPreviewKeyTests
{
    public WindowDialogPreviewKeyTests() => ThemeManager.Initialize();

    private static WindowDialog WiredDialog()
    {
        var dialog = new WindowDialog { Buttons = DialogButtons.OKCancel };
        dialog.SetInputRouterForTest(new InputRouter(dialog));
        return dialog;
    }

    [Theory]
    [InlineData(0x0D)]
    [InlineData(0x1B)]
    public void AHook_IsOfferedTheKeyAndCanSwallowIt(int key)
    {
        var dialog = WiredDialog();
        var seen = new List<int>();
        dialog.PreviewKeyDown += chord =>
        {
            seen.Add(chord.KeyCode);
            return true;
        };

        dialog.HandleMessage(NativeConstants.WM_KEYDOWN, (IntPtr)key, IntPtr.Zero);

        Assert.Equal(new[] { key }, seen);
        Assert.Equal(DialogResult.None, dialog.Result);
    }

    [Theory]
    [InlineData(0x0D, DialogResult.OK)]
    [InlineData(0x1B, DialogResult.Cancel)]
    public void AHookThatDeclines_LetsTheDialogAct(int key, DialogResult expected)
    {
        var dialog = WiredDialog();
        dialog.PreviewKeyDown += _ => false;

        dialog.HandleMessage(NativeConstants.WM_KEYDOWN, (IntPtr)key, IntPtr.Zero);

        Assert.Equal(expected, dialog.Result);
    }
}
```

If `HandleMessage` throws when run headless, replace each `dialog.HandleMessage(...)` line with these two lines and keep the assertions:

```csharp
        bool claimed = dialog.DispatchPreviewChord(new KeyChord(key, false, false, false));
        if (!claimed)
            dialog.InputRouter!.HandleKeyDown(key);
```

- [ ] **Step 3: Run the tests to verify they fail**

Run: `tools/test.sh --project win32ui WindowDialogKey` and `tools/test.sh --project win32ui WindowDialogPreviewKey`
Expected: a build failure, `'WindowDialog' does not contain a definition for 'CancelButton'`.

- [ ] **Step 4: Add `CancelButton` and move the key handling**

In `src/Darkraise.Win32UI/Controls/WindowDialog.cs`, replace

```csharp
    /// <summary>The primary button of a caller-supplied <see cref="Footer"/>. It carries the busy
    /// spinner that a preset's own default button gets for free. Its Enter semantics are added by the
    /// dialog key-routing work; here it is the spinner target only.</summary>
    public Button? DefaultButton { get; set; }
```

with

```csharp
    /// <summary>The primary button of a caller-supplied <see cref="Footer"/>. An Enter that no focused
    /// control claims clicks it, and it carries the busy spinner that a preset's own default button
    /// gets for free.</summary>
    public Button? DefaultButton { get; set; }

    /// <summary>The safe-exit button of a caller-supplied <see cref="Footer"/>. An Escape that no
    /// focused control or open overlay claims clicks it when the dialog is <see cref="Dismissible"/>;
    /// without one, Escape asks to close with <see cref="DialogResult.Cancel"/>.</summary>
    public Button? CancelButton { get; set; }
```

Delete this block from the top of `HandleMessage`, including the blank line after it:

```csharp
        if (msg == NativeConstants.WM_KEYDOWN && !IsBusy) // busy suspends both keyboard close paths
        {
            int vk = (int)wParam;
            // These arms still pre-empt the focused control — the dialog key-routing work removes
            // that — but a close they trigger must ask like every other one, or a Closing handler
            // would gate the buttons and the X while Escape discarded silently.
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
        }

```

Insert directly above `internal override IntPtr HandleMessage(uint msg, nint wParam, IntPtr lParam)`:

```csharp
    /// <summary>
    /// The dialog's own Enter and Escape. The router reaches this only after the focused control and
    /// any open overlay declined the key, so a focused Cancel button keeps its Enter and an open
    /// dropdown keeps its Escape.
    /// </summary>
    protected internal override bool OnKeyDown(int keyCode)
    {
        if (base.OnKeyDown(keyCode))
            return true;
        // A Submitted handler can close the dialog and still forward its Enter; the posted WM_CLOSE
        // has not arrived yet, so a pending close must not click the default button a second time.
        if (IsBusy || _closed || _closePending)
            return false;

        if (keyCode == VirtualKeys.Return)
        {
            // Button.OnClick guards only its own busy flag: the Enabled and Visible checks that make
            // a disabled button unclickable live in focus traversal and the pointer path.
            if (DefaultButton is { Enabled: true, Visible: true } defaultButton)
            {
                defaultButton.OnClick();
                return true;
            }
            return DefaultResult != DialogResult.None && RequestClose(DefaultResult);
        }

        if (keyCode == VirtualKeys.Escape && Dismissible)
        {
            if (CancelButton is { Enabled: true, Visible: true } cancelButton)
            {
                cancelButton.OnClick();
                return true;
            }
            return RequestClose(CancelResult);
        }

        return false;
    }

```

- [ ] **Step 5: Rewrite the four tests that drove the deleted arm**

In `tests/Darkraise.Win32UI.Tests/WindowDialogFooterTests.cs`, add `using Darkraise.Win32UI.Core;` to the usings, and replace the bodies of these two tests.

`ACustomFooterMakesButtonsInertForKeys` becomes:

```csharp
    [Fact]
    public void ACustomFooterMakesButtonsInertForKeys()
    {
        var dialog = new WindowDialog { Buttons = DialogButtons.OKCancel, Footer = new Panel() };
        var router = new InputRouter(dialog);
        dialog.SetInputRouterForTest(router);

        router.HandleKeyDown(0x0D);

        // Footer already wins visually; it must win for the keys too, or Enter closes past the
        // custom row with a result none of its buttons chose.
        Assert.Equal(DialogResult.None, dialog.Result);
    }
```

`EscapeMapsToCancelOnEveryPreset` becomes:

```csharp
    [Fact]
    public void EscapeMapsToCancelOnEveryPreset()
    {
        var dialog = new WindowDialog { Buttons = DialogButtons.OK };
        var router = new InputRouter(dialog);
        dialog.SetInputRouterForTest(router);

        router.HandleKeyDown(0x1B);

        // modals.md: "Esc triggers Cancel/No/close (maps to DialogResult.Cancel)".
        Assert.Equal(DialogResult.Cancel, dialog.Result);
    }
```

In `tests/Darkraise.Win32UI.Tests/DialogVetoTests.cs`, two more tests drove the deleted arm with no router and would now pass without testing anything. Replace both.

`EscapeArm_HonoursAVeto` becomes:

```csharp
    [Fact]
    public void EscapeArm_HonoursAVeto()
    {
        var dialog = new WindowDialog { Buttons = DialogButtons.OKCancel };
        dialog.Closing += a => a.Cancel = true;
        var router = new InputRouter(dialog);
        dialog.SetInputRouterForTest(router);

        Assert.False(router.HandleKeyDown(0x1B));

        Assert.Equal(DialogResult.None, dialog.Result);
    }
```

`EnterArm_HonoursAVeto` becomes:

```csharp
    [Fact]
    public void EnterArm_HonoursAVeto()
    {
        var dialog = new WindowDialog { Buttons = DialogButtons.OKCancel };
        dialog.Closing += a => a.Cancel = true;
        var router = new InputRouter(dialog);
        dialog.SetInputRouterForTest(router);

        Assert.False(router.HandleKeyDown(0x0D));

        Assert.Equal(DialogResult.None, dialog.Result);
    }
```

That file already imports `Darkraise.Win32UI.Core`.

- [ ] **Step 6: Run the tests to verify they pass**

Run: `tools/test.sh --project win32ui WindowDialog`, then `tools/test.sh --project win32ui DialogVeto`
Expected: `failed 0` on both.

- [ ] **Step 7: Format and commit**

```bash
csharpier format src/Darkraise.Win32UI/Controls/WindowDialog.cs tests/Darkraise.Win32UI.Tests/WindowDialogFooterTests.cs tests/Darkraise.Win32UI.Tests/DialogVetoTests.cs tests/Darkraise.Win32UI.Tests/WindowDialogKeyTests.cs tests/Darkraise.Win32UI.Tests/WindowDialogPreviewKeyTests.cs
git add src/Darkraise.Win32UI/Controls/WindowDialog.cs tests/Darkraise.Win32UI.Tests/WindowDialogFooterTests.cs tests/Darkraise.Win32UI.Tests/DialogVetoTests.cs tests/Darkraise.Win32UI.Tests/WindowDialogKeyTests.cs tests/Darkraise.Win32UI.Tests/WindowDialogPreviewKeyTests.cs
git commit -m "feat(dialogs): route WindowDialog keys after focus"
```

---

### Task 3: ModalDialog: bind Enter to the default button

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/ModalDialog.cs`
- Modify: `tests/Darkraise.Win32UI.Tests/AlertDialogTests.cs`
- Create: `tests/Darkraise.Win32UI.Tests/ModalDialogKeyTests.cs`

**Interfaces:**
- Consumes: the scope rule (Contracts): Enter inside an open modal stops at the modal.
- Produces: the `ModalDialog` Enter behaviour (Contracts).

**Items:** 144

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 1 - risk 1 = 3

- [ ] **Step 1: Write the failing tests**

Create `tests/Darkraise.Win32UI.Tests/ModalDialogKeyTests.cs`:

```csharp
using Darkraise.Dialogs;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Win32UI.Tests;

/// <summary>An Enter no focused control claims activates a ModalDialog's default button.</summary>
[Collection("ThemeManager")]
public class ModalDialogKeyTests
{
    public ModalDialogKeyTests() => ThemeManager.Initialize();

    private const int VkReturn = 0x0D;

    private sealed class FocusProbe : Control
    {
        public FocusProbe() => Focusable = true;
    }

    // Focus is put on a body control that claims nothing, so Enter travels the whole chain: the
    // focused control first, then the dialog.
    private static (InputRouter Router, ModalDialog Dialog) Open(Action<ModalDialog> configure)
    {
        var window = new Window { Width = 800, Height = 600 };
        var router = new InputRouter(window);
        window.SetInputRouterForTest(router);

        var dialog = new ModalDialog { Dismissible = true };
        dialog.OwnerWindow = window;
        dialog.IsVisualNode = true;
        var body = new FocusProbe();
        dialog.Content = body;
        configure(dialog);
        dialog.ArrangeOverride(new Rectangle(0, 0, 800, 600));
        dialog.IsOpen = true;
        router.SetFocus(body);
        return (router, dialog);
    }

    private static IEnumerable<Control> Descendants(Control? c)
    {
        if (c is not ContainerControl container)
            yield break;
        foreach (var child in container.Children)
        {
            yield return child;
            foreach (var g in Descendants(child))
                yield return g;
        }
    }

    private static (Button Save, Panel Row) SaveFooter()
    {
        var save = new Button { Text = "Save" };
        var row = new Panel();
        row.Add(save);
        return (save, row);
    }

    [Fact]
    public void Enter_OnAPreset_RequestsOk()
    {
        var (router, dialog) = Open(d =>
        {
            d.Buttons = DialogButtons.OKCancel;
            d.ConfirmText = "Save";
        });

        Assert.True(router.HandleKeyDown(VkReturn));

        Assert.False(dialog.IsOpen);
        Assert.Equal(DialogResult.OK, dialog.Result);
    }

    [Fact]
    public void Enter_ClicksANominatedDefaultButton()
    {
        var (save, row) = SaveFooter();
        int saves = 0;
        save.Click += () => saves++;
        var (router, dialog) = Open(d =>
        {
            d.Footer = row;
            d.DefaultButton = save;
        });

        Assert.True(router.HandleKeyDown(VkReturn));

        Assert.Equal(1, saves);
        Assert.True(dialog.IsOpen);
    }

    [Theory]
    [InlineData(false, true, false)]
    [InlineData(true, false, false)]
    [InlineData(true, true, true)]
    public void Enter_DoesNothing_WhenTheDefaultButtonIsDisabledOrHiddenOrTheDialogIsBusy(bool enabled, bool visible, bool busy)
    {
        var (save, row) = SaveFooter();
        save.Enabled = enabled;
        save.Visible = visible;
        int saves = 0;
        save.Click += () => saves++;
        var (router, dialog) = Open(d =>
        {
            d.Footer = row;
            d.DefaultButton = save;
        });
        dialog.IsBusy = busy;

        Assert.False(router.HandleKeyDown(VkReturn));

        Assert.Equal(0, saves);
        Assert.True(dialog.IsOpen);
    }

    [Fact]
    public void Enter_WithNoDefaultButton_DoesNothing()
    {
        var (router, dialog) = Open(_ => { });

        Assert.False(router.HandleKeyDown(VkReturn));

        Assert.True(dialog.IsOpen);
    }

    [Fact]
    public void Enter_OnAClosedDialog_DoesNotClickTheDefaultButton()
    {
        var (save, row) = SaveFooter();
        int saves = 0;
        save.Click += () => saves++;
        var (_, dialog) = Open(d =>
        {
            d.Footer = row;
            d.DefaultButton = save;
        });
        dialog.IsOpen = false;

        Assert.False(dialog.OnKeyDownForTest(VkReturn));

        Assert.Equal(0, saves);
    }

    [Fact]
    public void Enter_OnAFocusedCancelButton_Cancels()
    {
        var (router, dialog) = Open(d =>
        {
            d.Buttons = DialogButtons.OKCancel;
            d.ConfirmText = "Save";
        });
        router.SetFocus(Descendants(dialog.Footer).OfType<Button>().Single(b => b.Text == "Cancel"));

        Assert.True(router.HandleKeyDown(VkReturn));

        Assert.Equal(DialogResult.Cancel, dialog.Result);
    }
}
```

In `tests/Darkraise.Win32UI.Tests/AlertDialogTests.cs`, add these two tests directly after `InitialFocus_TypeToConfirmVariant_LandsOnInput`:

```csharp
    [Fact]
    public void Enter_NeverConfirms_BecauseNoDefaultButtonIsNominated()
    {
        var dialog = new AlertDialog { Message = "m", ConfirmText = "Delete" };
        var (_, router) = Arrange(dialog);
        bool confirmed = false;
        dialog.Confirmed += () => confirmed = true;
        dialog.IsOpen = true;
        router.SetFocus(null);

        router.HandleKeyDown(0x0D);

        Assert.Null(dialog.DefaultButton);
        Assert.False(confirmed);
        Assert.True(dialog.IsOpen);
    }

    [Fact]
    public void Enter_OnTheInitiallyFocusedCancel_ClosesWithoutConfirming()
    {
        var dialog = new AlertDialog { Message = "m", ConfirmText = "Delete" };
        var (_, router) = Arrange(dialog);
        bool confirmed = false;
        dialog.Confirmed += () => confirmed = true;
        dialog.IsOpen = true;

        router.HandleKeyDown(0x0D);

        Assert.False(confirmed);
        Assert.False(dialog.IsOpen);
    }
```

- [ ] **Step 2: Run the tests to verify they fail**

Run: `tools/test.sh --project win32ui ModalDialogKey`
Expected: `Enter_OnAPreset_RequestsOk` and `Enter_ClicksANominatedDefaultButton` fail; the others pass. The two `AlertDialogTests` additions are pins and pass.

- [ ] **Step 3: Add the Enter arm**

In `src/Darkraise.Win32UI/Controls/ModalDialog.cs`, replace

```csharp
    protected internal override bool OnKeyDown(int keyCode)
    {
        base.OnKeyDown(keyCode);
        if (keyCode == 0x1B && CanEscapeClose()) // VK_ESCAPE
        {
            RequestClose(DialogResult.Cancel);
            return true;
        }
        return false;
    }
```

with

```csharp
    protected internal override bool OnKeyDown(int keyCode)
    {
        base.OnKeyDown(keyCode);
        if (keyCode == 0x1B && CanEscapeClose()) // VK_ESCAPE
        {
            RequestClose(DialogResult.Cancel);
            return true;
        }
        // Button.OnClick guards only its own busy flag, so a disabled or hidden default must be
        // refused here: AlertDialog-style validation disables the button it would otherwise fire.
        if (
            keyCode == 0x0D // VK_RETURN
            && IsOpen
            && !_closePending
            && !IsBusy
            && DefaultButton is { Enabled: true, Visible: true } defaultButton
        )
        {
            defaultButton.OnClick();
            return true;
        }
        return false;
    }
```

and replace

```csharp
    /// <summary>The footer's primary button. Carries the busy spinner, and is the Enter target once
    /// the dialog key-routing work lands.</summary>
    public Button? DefaultButton { get; set; }
```

with

```csharp
    /// <summary>The footer's primary button. An Enter that no focused control claims clicks it, and
    /// it carries the busy spinner.</summary>
    public Button? DefaultButton { get; set; }
```

- [ ] **Step 4: Run the tests to verify they pass**

Run: `tools/test.sh --project win32ui ModalDialog` and `tools/test.sh --project win32ui AlertDialog`
Expected: `failed 0` on both.

- [ ] **Step 5: Format and commit**

```bash
csharpier format src/Darkraise.Win32UI/Controls/ModalDialog.cs tests/Darkraise.Win32UI.Tests/ModalDialogKeyTests.cs tests/Darkraise.Win32UI.Tests/AlertDialogTests.cs
git add src/Darkraise.Win32UI/Controls/ModalDialog.cs tests/Darkraise.Win32UI.Tests/ModalDialogKeyTests.cs tests/Darkraise.Win32UI.Tests/AlertDialogTests.cs
git commit -m "feat(dialogs): bind ModalDialog Enter to default"
```

---

### Task 4: Collapsible: activate only when focused

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/Collapsible.cs`
- Modify: `tests/Darkraise.Win32UI.Tests/CollapsibleTests.cs`
- Modify: `tests/Darkraise.Win32UI.Tests/ActivationSynthesisTests.cs`

**Interfaces:**
- Consumes: nothing.
- Produces: nothing a later task names.

**Items:** 144

**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 1 - spec 0 - coupling 0 - risk 1 = 2

- [ ] **Step 1: Write the failing tests**

In `tests/Darkraise.Win32UI.Tests/CollapsibleTests.cs`, add `using Darkraise.Win32UI.Core;` to the usings, add this nested class below `TestControl`:

```csharp
    private sealed class FocusProbe : Control
    {
        public FocusProbe() => Focusable = true;
    }
```

and add these tests at the end of the class:

```csharp
    [Theory]
    [InlineData(0x0D)]
    [InlineData(0x20)]
    public void AKeyFromAFocusedBodyControl_DoesNotActivateThePane(int key)
    {
        var body = new FocusProbe();
        var pane = new Collapsible
        {
            IsVisualNode = true,
            IsOpen = true,
            Content = body,
        };
        var router = new InputRouter(new Window());
        router.SetFocus(body);

        Assert.False(router.HandleKeyDown(key));

        Assert.True(pane.IsOpen);
    }

    [Fact]
    public void Enter_OnTheFocusedPane_StillTogglesIt()
    {
        var pane = new Collapsible { IsVisualNode = true, IsOpen = true };
        var router = new InputRouter(new Window());
        router.SetFocus(pane);

        Assert.True(router.HandleKeyDown(0x0D));

        Assert.False(pane.IsOpen);
    }
```

- [ ] **Step 2: Run the tests to verify they fail**

Run: `tools/test.sh --project win32ui CollapsibleTests`
Expected: both rows of `AKeyFromAFocusedBodyControl_DoesNotActivateThePane` fail; `Enter_OnTheFocusedPane_StillTogglesIt` passes.

- [ ] **Step 3: Guard the activation**

In `src/Darkraise.Win32UI/Controls/Collapsible.cs`, replace

```csharp
    protected internal override bool OnKeyDown(int keyCode)
    {
        if (keyCode is VkReturn or VkSpace)
```

with

```csharp
    protected internal override bool OnKeyDown(int keyCode)
    {
        // A key bubbling up from the body belongs to the control that held focus; only the pane's
        // own focus activates the header.
        if (!IsFocused)
            return false;
        if (keyCode is VkReturn or VkSpace)
```

- [ ] **Step 4: Give focus to the three existing tests that key an unfocused pane**

Three tests in `tests/Darkraise.Win32UI.Tests/ActivationSynthesisTests.cs` call `pane.OnKeyDown(...)` on a pane that never received focus, which the guard now refuses. A pane only ever receives a key while focused, so set the flag the router would have set.

In `Collapsible_Space_ArmsOnDown_FiresOnUp_TogglesOpen`, replace

```csharp
        var pane = new Collapsible { IsOpen = false };

        pane.OnKeyDown(VkSpace);
```

with

```csharp
        var pane = new Collapsible { IsOpen = false };
        pane.IsFocused = true;

        pane.OnKeyDown(VkSpace);
```

In `Collapsible_Enter_TogglesImmediately`, replace

```csharp
        var pane = new Collapsible { IsOpen = false };
        pane.OnKeyDown(VkReturn);
```

with

```csharp
        var pane = new Collapsible { IsOpen = false };
        pane.IsFocused = true;
        pane.OnKeyDown(VkReturn);
```

In `AccordionPane_IsFocusable_KeyboardSpaceToggles`, add the line `pane.IsFocused = true;` directly above its `pane.OnKeyDown(VkSpace);` line.

- [ ] **Step 5: Run the tests to verify they pass**

Run: `tools/test.sh --project win32ui Collapsible`, then `tools/test.sh --project win32ui ActivationSynthesis`, then `tools/test.sh --project win32ui Accordion`
Expected: `failed 0` on each.

- [ ] **Step 6: Format and commit**

```bash
csharpier format src/Darkraise.Win32UI/Controls/Collapsible.cs tests/Darkraise.Win32UI.Tests/CollapsibleTests.cs tests/Darkraise.Win32UI.Tests/ActivationSynthesisTests.cs
git add src/Darkraise.Win32UI/Controls/Collapsible.cs tests/Darkraise.Win32UI.Tests/CollapsibleTests.cs tests/Darkraise.Win32UI.Tests/ActivationSynthesisTests.cs
git commit -m "fix(collapsible): activate only when focused"
```

---

### Task 5: TextBox: forward an unhandled Enter

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/TextBox.cs`
- Modify: `src/Darkraise.Win32UI/Controls/NumberInput.cs`
- Modify: `src/Darkraise.Win32UI/Controls/DataGrid.Editing.cs`
- Modify: `src/Darkraise.Imaging.Editor/Controls/ValueField.cs`
- Modify: `tests/Darkraise.Win32UI.Tests/DataGridNumberEditTests.cs`
- Modify: `tests/Darkraise.Imaging.Editor.Tests/Controls/CanvasFocusTests.cs`
- Create: `tests/Darkraise.Win32UI.Tests/TextBoxEnterForwardingTests.cs`

**Interfaces:**
- Consumes: `InputRouter.HandleEnter`, the `WindowDialog` key behaviour and the `ModalDialog` Enter behaviour (Contracts).
- Produces: `TextBox.SubmitConsumesEnter`, `TextBox.HandleEnterKey`, `TextBox.HandleEnterKeyDown`, `TextBox.SwallowsEnterChar`, `TextBox.TakePendingEnterCharSwallow`, `NumberInput.SubmitConsumesEnter` (Contracts).

**Items:** 144

**Implementer:** dr-superpowers:impl-sonnet-high
**Evaluation:** files 2 - spec 0 - coupling 1 - risk 2 = 5

- [ ] **Step 1: Write the failing tests**

Create `tests/Darkraise.Win32UI.Tests/TextBoxEnterForwardingTests.cs`:

```csharp
using Darkraise.Dialogs;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Win32UI.Tests;

/// <summary>
/// A text field holds OS keyboard focus in its native EDIT, so an Enter it does not handle is
/// forwarded to the router by hand. These drive the method the EDIT's subclass procedure calls.
/// </summary>
[Collection("ThemeManager")]
public class TextBoxEnterForwardingTests
{
    public TextBoxEnterForwardingTests() => ThemeManager.Initialize();

    private const int VkReturn = 0x0D;

    private sealed class KeyProbe : ContainerControl
    {
        public bool ShouldHandle = true;
        public readonly List<int> Keys = [];

        protected internal override bool OnKeyDown(int keyCode)
        {
            Keys.Add(keyCode);
            return ShouldHandle;
        }
    }

    private static (InputRouter Router, KeyProbe Host) Host()
    {
        var window = new Window { Width = 800, Height = 600 };
        var router = new InputRouter(window);
        window.SetInputRouterForTest(router);
        var host = new KeyProbe();
        host.OwnerWindow = window;
        host.IsVisualNode = true;
        window.Add(host);
        return (router, host);
    }

    private static T Focused<T>(InputRouter router, KeyProbe host, T box)
        where T : TextBox
    {
        host.Add(box);
        router.SetFocus(box);
        return box;
    }

    [Fact]
    public void AnUnwiredEnter_ReachesAnAncestor()
    {
        var (router, host) = Host();
        var box = Focused(router, host, new TextBox());

        Assert.True(box.HandleEnterKeyDown(shift: false, ctrl: false));

        Assert.Equal(new[] { VkReturn }, host.Keys);
    }

    [Fact]
    public void AnUnwiredEnterNobodyClaims_IsLeftToTheEdit()
    {
        var (router, host) = Host();
        host.ShouldHandle = false;
        var box = Focused(router, host, new TextBox());

        Assert.False(box.HandleEnterKeyDown(shift: false, ctrl: false));

        Assert.False(box.TakePendingEnterCharSwallow());
    }

    [Fact]
    public void AWiredSubmit_ConsumesEnterByDefault()
    {
        var (router, host) = Host();
        var box = Focused(router, host, new TextBox());
        int submits = 0;
        box.Submitted += () => submits++;

        Assert.True(box.HandleEnterKeyDown(shift: false, ctrl: false));

        Assert.Equal(1, submits);
        Assert.Empty(host.Keys);
    }

    [Fact]
    public void AWiredSubmit_ThatDoesNotConsume_AlsoForwards()
    {
        var (router, host) = Host();
        var box = Focused(router, host, new TextBox { SubmitConsumesEnter = false });
        int submits = 0;
        box.Submitted += () => submits++;

        Assert.True(box.HandleEnterKeyDown(shift: false, ctrl: false));

        Assert.Equal(1, submits);
        Assert.Equal(new[] { VkReturn }, host.Keys);
    }

    [Fact]
    public void AWiredSubmit_IsHandled_EvenWhenNobodyClaimsTheForward()
    {
        var (router, host) = Host();
        host.ShouldHandle = false;
        var box = Focused(router, host, new TextBox { SubmitConsumesEnter = false });
        box.Submitted += () => { };

        Assert.True(box.HandleEnterKeyDown(shift: false, ctrl: false));
    }

    [Fact]
    public void AHandlerThatMovesFocusAway_EndsTheGesture()
    {
        var (router, host) = Host();
        var elsewhere = new Button();
        host.Add(elsewhere);
        var box = Focused(router, host, new TextBox { SubmitConsumesEnter = false });
        box.Submitted += () => router.SetFocus(elsewhere);

        Assert.True(box.HandleEnterKeyDown(shift: false, ctrl: false));

        Assert.Empty(host.Keys);
    }

    [Fact]
    public void AHandlerThatDisposesTheBox_EndsTheGesture()
    {
        // Dispose alone leaves the box in its parent, so only the disposed check stops the forward.
        var (router, host) = Host();
        var box = Focused(router, host, new TextBox { SubmitConsumesEnter = false });
        box.Submitted += () => box.Dispose();

        Assert.True(box.HandleEnterKeyDown(shift: false, ctrl: false));

        Assert.Empty(host.Keys);
    }

    [Fact]
    public void EnterInAnAlertDialogsTypeToConfirmInput_DoesNotConfirm()
    {
        var window = new Window { Width = 800, Height = 600 };
        var router = new InputRouter(window);
        window.SetInputRouterForTest(router);
        var dialog = new AlertDialog
        {
            Message = "m",
            ConfirmText = "Delete",
            TypeToConfirm = "quarterly-report.xlsx",
        };
        dialog.OwnerWindow = window;
        dialog.IsVisualNode = true;
        ContainerControl.PropagateVisualMode(dialog);
        dialog.ArrangeOverride(new Rectangle(0, 0, 800, 600));
        bool confirmed = false;
        dialog.Confirmed += () => confirmed = true;
        dialog.IsOpen = true;
        var input = dialog.ConfirmInput!;
        input.SimulateTypedTextForTest("quarterly-report.xlsx");
        Assert.Same(input, router.FocusedControl);

        Assert.False(input.HandleEnterKeyDown(shift: false, ctrl: false));

        Assert.False(confirmed);
        Assert.True(dialog.IsOpen);
    }

    [Fact]
    public void ATextarea_KeepsAPlainEnter_AndForwardsCtrlEnter()
    {
        var (router, host) = Host();
        var area = Focused(router, host, new Textarea());

        Assert.False(area.HandleEnterKeyDown(shift: false, ctrl: false));
        Assert.Empty(host.Keys);

        Assert.True(area.HandleEnterKeyDown(shift: false, ctrl: true));
        Assert.Equal(new[] { VkReturn }, host.Keys);
    }

    [Fact]
    public void TheCharacterSwallow_IsTakenOnce()
    {
        var (router, host) = Host();
        var box = Focused(router, host, new TextBox());
        box.HandleEnterKeyDown(shift: false, ctrl: false);

        Assert.True(box.SwallowsEnterChar(shift: false, ctrl: false));
        Assert.False(box.SwallowsEnterChar(shift: false, ctrl: false));
    }

    [Fact]
    public void AWiredBox_StillSwallowsTheCharacter_WithNothingPending()
    {
        var box = new TextBox();
        box.Submitted += () => { };

        Assert.True(box.SwallowsEnterChar(shift: false, ctrl: false));
    }

    [Fact]
    public void ANumberInput_CommitsItsValue_ThenForwards()
    {
        var (router, host) = Host();
        var number = new NumberInput();
        host.Add(number);
        router.SetFocus(number.InputBox);
        number.SetTextForHostTest("42");

        Assert.False(number.SubmitConsumesEnter);
        Assert.True(number.InputBox.HandleEnterKeyDown(shift: false, ctrl: false));

        Assert.Equal(42d, number.Value);
        Assert.Equal(new[] { VkReturn }, host.Keys);
    }

    [Fact]
    public void ANumberInput_CanBeToldToConsumeEnter()
    {
        var number = new NumberInput { SubmitConsumesEnter = true };

        Assert.True(number.InputBox.SubmitConsumesEnter);
    }

    [Fact]
    public void ATextBoxInAModalDialog_ReachesItsDefaultButton()
    {
        var window = new Window { Width = 800, Height = 600 };
        var router = new InputRouter(window);
        window.SetInputRouterForTest(router);
        var save = new Button { Text = "Save" };
        int saves = 0;
        save.Click += () => saves++;
        var row = new Panel();
        row.Add(save);
        var dialog = new ModalDialog { Dismissible = true };
        dialog.OwnerWindow = window;
        dialog.IsVisualNode = true;
        var box = new TextBox();
        dialog.Content = box;
        dialog.Footer = row;
        dialog.DefaultButton = save;
        dialog.ArrangeOverride(new Rectangle(0, 0, 800, 600));
        dialog.IsOpen = true;
        router.SetFocus(box);

        Assert.True(box.HandleEnterKeyDown(shift: false, ctrl: false));

        Assert.Equal(1, saves);
    }

    [Fact]
    public void ATextBoxInAWindowDialog_ReachesItsDefaultAndItsEscape()
    {
        var box = new TextBox();
        var dialog = new WindowDialog { Buttons = DialogButtons.OKCancel, Content = box };
        var router = new InputRouter(dialog);
        dialog.SetInputRouterForTest(router);
        router.SetFocus(box);

        Assert.True(box.HandleEnterKeyDown(shift: false, ctrl: false));
        Assert.Equal(DialogResult.OK, dialog.Result);

        var escapeBox = new TextBox();
        var escapeDialog = new WindowDialog { Buttons = DialogButtons.OKCancel, Content = escapeBox };
        var escapeRouter = new InputRouter(escapeDialog);
        escapeDialog.SetInputRouterForTest(escapeRouter);
        escapeRouter.SetFocus(escapeBox);

        Assert.True(escapeBox.HandleEscapeKey());
        Assert.Equal(DialogResult.Cancel, escapeDialog.Result);
    }
}
```

In `tests/Darkraise.Win32UI.Tests/DataGridNumberEditTests.cs`, add as the last line of `NumberEdit_HostsNumberInput_ThroughTheCompositeSeam`:

```csharp
        Assert.True(editor!.SubmitConsumesEnter); // the grid's handler ends the edit: Enter stops there
```

In `tests/Darkraise.Imaging.Editor.Tests/Controls/CanvasFocusTests.cs`, add this test at the end of the class:

```csharp
    [Fact]
    public void AFieldConsumesItsEnter()
    {
        var field = new ValueField(ValueFormat.Pixels) { Value = 48 };

        Assert.True(field.SubmitConsumesEnter);
    }
```

- [ ] **Step 2: Run the tests to verify they fail**

Run: `tools/test.sh --project win32ui TextBoxEnterForwarding`
Expected: a build failure, `'TextBox' does not contain a definition for 'HandleEnterKeyDown'`.

- [ ] **Step 3: Add the forward to `TextBox`**

In `src/Darkraise.Win32UI/Controls/TextBox.cs`, add this constant directly below `private const int VkShift = 0x10;`:

```csharp
    /// <summary>Ctrl+Enter's WM_CHAR payload: TranslateMessage maps Enter with Ctrl held to a line
    /// feed, not a carriage return.</summary>
    private const int VkLineFeed = 0x0A;
```

Add this field directly below `private bool _pendingBackspaceCharSwallow;`:

```csharp
    /// <summary>
    /// Set when the WM_KEYDOWN branch handled Enter, so the WM_CHAR that TranslateMessage queued for
    /// the same keystroke is dropped instead of reaching the EDIT, which would beep. Cleared by the
    /// character it swallows and by the next WM_KEYDOWN, so it never eats a later keystroke.
    /// </summary>
    private bool _pendingEnterCharSwallow;
```

Add these members directly above the `/// <summary>` that documents `HandleEscapeKey` (the one beginning "VK_ESCAPE branch of"):

```csharp
    /// <summary>
    /// Whether a wired <see cref="Submitted"/> consumes Enter (the default) or commits and lets the
    /// key continue to the enclosing dialog's default action. Set false on a field whose handler
    /// only commits its own value.
    /// </summary>
    public bool SubmitConsumesEnter { get; set; } = true;

    /// <summary>Forwards Enter to the owner window's <see cref="InputRouter.HandleEnter"/>, starting
    /// at this control, the way <see cref="HandleEscapeKey"/> forwards Escape.</summary>
    internal bool HandleEnterKey() => (OwnerWindow ?? FindOwnerWindow())?.InputRouter?.HandleEnter(this) == true;

    /// <summary>
    /// VK_RETURN branch of <see cref="EditSubclassProc"/>, extracted like <see cref="HandleEscapeKey"/>
    /// so it runs without a live EDIT. Returns whether the key was handled; false leaves it to the
    /// EDIT, which inserts a newline in a multi-line field.
    /// </summary>
    internal bool HandleEnterKeyDown(bool shift, bool ctrl)
    {
        if (!EnterSubmits(IsMultiline, SubmitOnEnter, shift, ctrl))
            return false;

        bool submitted = false;
        bool gestureEnded = false;
        if (Submitted is { } submit)
        {
            var router = (OwnerWindow ?? FindOwnerWindow())?.InputRouter;
            var focusedBefore = router?.FocusedControl;
            SyncAndInvalidate();
            submit();
            submitted = true;
            // A handler that disposed this box or moved focus has finished the gesture.
            gestureEnded = IsDisposed || !ReferenceEquals(router?.FocusedControl, focusedBefore);
        }
        bool forwarded = (!submitted || (!SubmitConsumesEnter && !gestureEnded)) && HandleEnterKey();
        _pendingEnterCharSwallow = submitted || forwarded;
        return _pendingEnterCharSwallow;
    }

    /// <summary>Reads and clears the pending Enter-character swallow.</summary>
    internal bool TakePendingEnterCharSwallow()
    {
        bool pending = _pendingEnterCharSwallow;
        _pendingEnterCharSwallow = false;
        return pending;
    }

    /// <summary>Whether the WM_CHAR carriage return paired with an Enter key-down is dropped.</summary>
    internal bool SwallowsEnterChar(bool shift, bool ctrl) =>
        TakePendingEnterCharSwallow() || (EnterSubmits(IsMultiline, SubmitOnEnter, shift, ctrl) && Submitted is not null);

```

In `EditSubclassProc`, replace

```csharp
            (owner.OwnerWindow ?? owner.FindOwnerWindow())?.InputRouter?.DisarmAlt();
            int vk = (int)wParam;
            if (vk == VkReturn)
            {
                bool shift = InputState.IsKeyDown(VkShift);
                bool ctrl = InputState.IsKeyDown(VkControl);
                if (EnterSubmits(owner.IsMultiline, owner.SubmitOnEnter, shift, ctrl) && owner.Submitted is { } submit)
                {
                    owner.SyncAndInvalidate();
                    submit();
                    return IntPtr.Zero;
                }
            }
```

with

```csharp
            (owner.OwnerWindow ?? owner.FindOwnerWindow())?.InputRouter?.DisarmAlt();
            owner._pendingEnterCharSwallow = false;
            int vk = (int)wParam;
            if (vk == VkReturn)
            {
                if (owner.HandleEnterKeyDown(InputState.IsKeyDown(VkShift), InputState.IsKeyDown(VkControl)))
                    return IntPtr.Zero;
            }
```

and replace

```csharp
            if (ch == VkReturn)
            {
                bool shift = InputState.IsKeyDown(VkShift);
                bool ctrl = InputState.IsKeyDown(VkControl);
                if (EnterSubmits(charOwner.IsMultiline, charOwner.SubmitOnEnter, shift, ctrl) && charOwner.Submitted is not null)
                    return IntPtr.Zero;
            }
            else if (ch == VkEscape && charOwner.Cancelled is not null)
```

with

```csharp
            if (ch == VkReturn)
            {
                if (charOwner.SwallowsEnterChar(InputState.IsKeyDown(VkShift), InputState.IsKeyDown(VkControl)))
                    return IntPtr.Zero;
            }
            else if (ch == VkLineFeed && charOwner.TakePendingEnterCharSwallow())
            {
                return IntPtr.Zero;
            }
            else if (ch == VkEscape && charOwner.Cancelled is not null)
```

Leave the rest of the `else if` chain in its order: `CharacterFilter` must still see every other character.

- [ ] **Step 4: Let `NumberInput` forward, and opt the two whole-action consumers out**

In `src/Darkraise.Win32UI/Controls/NumberInput.cs`, replace

```csharp
        _input = new TextBox { Flat = true }; // the wrapper owns the border; the field is chromeless
```

with

```csharp
        // The wrapper owns the border; the field is chromeless. Its Submitted wiring below only
        // commits the value, so Enter continues to the enclosing dialog's default action.
        _input = new TextBox { Flat = true, SubmitConsumesEnter = false };
```

and add directly above the `/// <summary>Raised when the user presses Enter in the field (forwarded from the inner text box).</summary>` line:

```csharp
    /// <summary>
    /// Whether Enter stops at this field once its value is committed. False by default: the commit is
    /// the field's own bookkeeping, so Enter goes on to the enclosing dialog's default action. Set
    /// true when a <see cref="Submitted"/> handler is the whole action.
    /// </summary>
    public bool SubmitConsumesEnter
    {
        get => _input.SubmitConsumesEnter;
        set => _input.SubmitConsumesEnter = value;
    }

```

In `src/Darkraise.Win32UI/Controls/DataGrid.Editing.cs`, in the `_editNumber = new NumberInput` initializer, add this line directly after `HostSurfaceOverride = SurfaceLevel.Base,`:

```csharp
            SubmitConsumesEnter = true,
```

In `src/Darkraise.Imaging.Editor/Controls/ValueField.cs`, in the constructor, add this line directly after `Width = DefaultWidth;`:

```csharp
        SubmitConsumesEnter = true;
```

- [ ] **Step 5: Run the tests to verify they pass**

Run: `tools/test.sh --project win32ui TextBoxEnterForwarding`, then `tools/test.sh --project win32ui DataGridNumberEdit`, then `tools/test.sh --project win32ui KeyBubbling`, then `tools/test.sh --project editor`
Expected: `failed 0` on each.

- [ ] **Step 6: Run the whole Win32UI suite**

Run: `tools/test.sh --project win32ui`
Expected: `failed 0`.

- [ ] **Step 7: Format and commit**

```bash
csharpier format src/Darkraise.Win32UI/Controls/TextBox.cs src/Darkraise.Win32UI/Controls/NumberInput.cs src/Darkraise.Win32UI/Controls/DataGrid.Editing.cs src/Darkraise.Imaging.Editor/Controls/ValueField.cs tests/Darkraise.Win32UI.Tests/TextBoxEnterForwardingTests.cs tests/Darkraise.Win32UI.Tests/DataGridNumberEditTests.cs tests/Darkraise.Imaging.Editor.Tests/Controls/CanvasFocusTests.cs
git add src/Darkraise.Win32UI/Controls/TextBox.cs src/Darkraise.Win32UI/Controls/NumberInput.cs src/Darkraise.Win32UI/Controls/DataGrid.Editing.cs src/Darkraise.Imaging.Editor/Controls/ValueField.cs tests/Darkraise.Win32UI.Tests/TextBoxEnterForwardingTests.cs tests/Darkraise.Win32UI.Tests/DataGridNumberEditTests.cs tests/Darkraise.Imaging.Editor.Tests/Controls/CanvasFocusTests.cs
git commit -m "feat(textbox): forward an unhandled Enter"
```

---

### Task 6: Initial focus for both dialog types

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/WindowDialog.cs`
- Modify: `src/Darkraise.Win32UI/Controls/ModalDialog.cs`
- Modify: `tests/Darkraise.Win32UI.Tests/FocusScopeTests.cs`
- Create: `tests/Darkraise.Win32UI.Tests/DialogInitialFocusTests.cs`

**Interfaces:**
- Consumes: `WindowDialog.CancelButton` (Contracts).
- Produces: `WindowDialog.InitialFocusTarget` and `WindowDialog.PlaceInitialFocus` (Contracts).

**Items:** 144

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 1 - risk 1 = 3

- [ ] **Step 1: Write the failing tests**

Create `tests/Darkraise.Win32UI.Tests/DialogInitialFocusTests.cs`:

```csharp
using Darkraise.Dialogs;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Win32UI.Tests;

/// <summary>
/// modals.md: a WindowDialog opens on its safest button (Cancel where present, else the default);
/// a ModalDialog opens on the first focusable body control, else its default footer button.
/// </summary>
[Collection("ThemeManager")]
public class DialogInitialFocusTests
{
    public DialogInitialFocusTests() => ThemeManager.Initialize();

    private sealed class FocusProbe : Control
    {
        public FocusProbe() => Focusable = true;
    }

    private static (InputRouter Router, ModalDialog Dialog) Open(Action<ModalDialog> configure)
    {
        var window = new Window { Width = 800, Height = 600 };
        var router = new InputRouter(window);
        window.SetInputRouterForTest(router);
        var dialog = new ModalDialog { Dismissible = true };
        dialog.OwnerWindow = window;
        dialog.IsVisualNode = true;
        configure(dialog);
        dialog.ArrangeOverride(new Rectangle(0, 0, 800, 600));
        dialog.IsOpen = true;
        return (router, dialog);
    }

    [Theory]
    [InlineData(DialogButtons.OK, "OK")]
    [InlineData(DialogButtons.OKCancel, "Cancel")]
    [InlineData(DialogButtons.YesNo, "Yes")]
    [InlineData(DialogButtons.YesNoCancel, "Cancel")]
    public void AWindowDialogPreset_TargetsItsSafestButton(DialogButtons buttons, string expected)
    {
        var dialog = new WindowDialog { Buttons = buttons };

        Assert.Equal(expected, dialog.InitialFocusTarget()?.Text);
    }

    [Fact]
    public void AWindowDialogWithNoButtons_TargetsNothing()
    {
        var dialog = new WindowDialog { Buttons = null };

        Assert.Null(dialog.InitialFocusTarget());
    }

    [Theory]
    [InlineData(true, true, "Discard")]
    [InlineData(false, true, "Save")]
    [InlineData(true, false, "Save")]
    public void ACustomFooter_TargetsItsCancelButton_ElseItsDefault(bool nominateCancel, bool cancelEnabled, string expected)
    {
        var save = new Button { Text = "Save" };
        var discard = new Button { Text = "Discard", Enabled = cancelEnabled };
        var row = new Panel();
        row.Add(discard);
        row.Add(save);
        var dialog = new WindowDialog
        {
            Buttons = null,
            Footer = row,
            DefaultButton = save,
            CancelButton = nominateCancel ? discard : null,
        };

        Assert.Equal(expected, dialog.InitialFocusTarget()?.Text);
    }

    [Fact]
    public void AFooterAssignedAfterAPreset_DoesNotTargetTheDiscardedPresetButton()
    {
        var save = new Button { Text = "Save" };
        var row = new Panel();
        row.Add(save);
        var dialog = new WindowDialog
        {
            Buttons = DialogButtons.OKCancel,
            Footer = row,
            DefaultButton = save,
        };

        Assert.Same(save, dialog.InitialFocusTarget());
    }

    [Fact]
    public void PlaceInitialFocus_FocusesTheTargetWithTheRing()
    {
        var dialog = new WindowDialog { Buttons = DialogButtons.OKCancel };
        var router = new InputRouter(dialog);
        dialog.SetInputRouterForTest(router);

        dialog.PlaceInitialFocus();

        var focused = Assert.IsType<Button>(router.FocusedControl);
        Assert.Equal("Cancel", focused.Text);
        Assert.True(focused.IsFocusVisible);
    }

    [Fact]
    public void AModalDialog_OpensOnItsFirstBodyControl_EvenWhenTheFooterWasAssignedFirst()
    {
        var body = new FocusProbe();
        var footerButton = new Button { Text = "Close" };
        var row = new Panel();
        row.Add(footerButton);
        var (router, _) = Open(d =>
        {
            d.Footer = row;
            d.Content = body;
        });

        Assert.Same(body, router.FocusedControl);
    }

    [Fact]
    public void AModalDialogWithNoFocusableBody_OpensOnItsDefaultButton()
    {
        var (router, dialog) = Open(d =>
        {
            d.Content = new Label { Text = "Publish the draft?" };
            d.Buttons = DialogButtons.OKCancel;
            d.ConfirmText = "Publish";
        });

        Assert.Same(dialog.DefaultButton, router.FocusedControl);
    }

    [Fact]
    public void AModalDialogWithNeither_OpensOnTheDialogItself()
    {
        var close = new Button { Text = "Close" };
        var row = new Panel();
        row.Add(close);
        var (router, dialog) = Open(d =>
        {
            d.Content = new Label { Text = "Done." };
            d.Footer = row;
        });

        // ModalDialog is focusable, so the scope's own first-focusable walk lands on the dialog.
        Assert.Same(dialog, router.FocusedControl);
    }
}
```

- [ ] **Step 2: Run the tests to verify they fail**

Run: `tools/test.sh --project win32ui DialogInitialFocus`
Expected: a build failure, `'WindowDialog' does not contain a definition for 'InitialFocusTarget'`.

- [ ] **Step 3: Track the preset Cancel and place focus in `WindowDialog`**

In `src/Darkraise.Win32UI/Controls/WindowDialog.cs`, replace

```csharp
    private bool _isBusy;
    private Button? _defaultButton;
```

with

```csharp
    private bool _isBusy;
    private Button? _defaultButton;
    private Button? _cancelButton;
```

In `BuildContent`, replace

```csharp
        var footer = Footer ?? BuildPresetFooter();
```

with

```csharp
        // A preset built before Footer was assigned is gone; its buttons must not stay nominated.
        if (Footer is not null)
            _defaultButton = _cancelButton = null;
        var footer = Footer ?? BuildPresetFooter();
```

In `BuildPresetFooter`, replace

```csharp
        _defaultButton = null;
        if (Buttons is not { } preset)
```

with

```csharp
        _defaultButton = null;
        _cancelButton = null;
        if (Buttons is not { } preset)
```

In `MakeButton`, replace

```csharp
        if (result == DefaultResult)
        {
            _defaultButton = button; // the Enter-default carries the busy spinner (modals.md Busy row)
            button.IsBusy = _isBusy; // content rebuilds must not drop an in-flight busy state
        }
        return button;
```

with

```csharp
        if (result == DefaultResult)
        {
            _defaultButton = button; // the Enter-default carries the busy spinner (modals.md Busy row)
            button.IsBusy = _isBusy; // content rebuilds must not drop an in-flight busy state
        }
        if (result == DialogResult.Cancel)
            _cancelButton = button;
        return button;
```

Insert directly above `private Button MakeButton(string text, DialogResult result, ButtonVariant variant)`:

```csharp
    /// <summary>modals.md: initial focus on the safest button — Cancel where present, else the
    /// default. A nominated footer button wins over a preset's own.</summary>
    internal Button? InitialFocusTarget()
    {
        Button?[] candidates = [CancelButton, _cancelButton, DefaultButton, _defaultButton];
        foreach (var candidate in candidates)
            if (candidate is { Enabled: true, Visible: true })
                return candidate;
        return null;
    }

    /// <summary>Focuses <see cref="InitialFocusTarget"/> with the ring shown, so it is visible which
    /// button Enter activates.</summary>
    internal void PlaceInitialFocus()
    {
        if (InitialFocusTarget() is { } target)
            SetFocus(target, focusVisible: true);
    }

```

In `ShowCore`, replace

```csharp
        Show(); // base Window.Show() — creates the owned HWND, FrameScheduler, D2D, input router
```

with

```csharp
        Show(); // base Window.Show() — creates the owned HWND, FrameScheduler, D2D, input router
        PlaceInitialFocus(); // before any onShown callback, so a consumer's own focus call wins
```

- [ ] **Step 4: Prefer the body in `ModalDialog`**

In `src/Darkraise.Win32UI/Controls/ModalDialog.cs`, replace

```csharp
    /// <summary>
    /// The control <see cref="Core.InputRouter.PushFocusScope"/> focuses when this dialog opens, or
    /// null (default) to keep the existing first-focusable-in-document-order behavior.
    /// <see cref="AlertDialog"/> overrides this to return its Cancel button (or the type-to-confirm
    /// input) — modals.md: "Initial focus lands on Cancel, so a reflexive Enter is safe."
    /// </summary>
    protected virtual Control? GetInitialFocus() => null;
```

with

```csharp
    /// <summary>
    /// The control <see cref="Core.InputRouter.PushFocusScope"/> focuses when this dialog opens —
    /// modals.md: the first focusable control in the body, else the default footer button. Null
    /// leaves focus on the dialog itself. <see cref="AlertDialog"/> overrides this to return its
    /// Cancel button (or the type-to-confirm input).
    /// </summary>
    protected virtual Control? GetInitialFocus()
    {
        if (Content is { } body && Core.FocusManager.GetNextFocusable(body, null, false) is { } first)
            return first;
        return DefaultButton is { Enabled: true, Visible: true } defaultButton ? defaultButton : null;
    }
```

- [ ] **Step 5: Update the three existing tests that pinned focus on the dialog itself**

A dialog whose body holds a focusable control now opens on that control. In `tests/Darkraise.Win32UI.Tests/FocusScopeTests.cs`:

In `ModalDialog_Open_TrapsTab_BackgroundButtonBehindScrimNeverReached`, replace

```csharp
        dialog.Content = new Button { Text = "In dialog" };
        dialog.ArrangeOverride(new Rectangle(0, 0, 800, 600));

        dialog.IsOpen = true; // pushes the focus scope, focuses the dialog itself (element 0)
        Assert.Equal(dialog, router.FocusedControl);

        // Cycle Tab across the whole scope (dialog -> content button -> wraps to dialog) — the
```

with

```csharp
        var contentButton = new Button { Text = "In dialog" };
        dialog.Content = contentButton;
        dialog.ArrangeOverride(new Rectangle(0, 0, 800, 600));

        dialog.IsOpen = true; // pushes the focus scope, focuses the first body control
        Assert.Equal(contentButton, router.FocusedControl);

        // Cycle Tab across the whole scope (content button -> close × -> dialog -> wraps) — the
```

In `ModalDialog_ShiftTab_WrapsWithinCard`, replace

```csharp
        dialog.IsOpen = true;
        Assert.Equal(dialog, router.FocusedControl); // initial focus -> the dialog (element 0)

        router.HandleTabKey(ctrl: false, shift: true); // shift+tab from the first item wraps

        // The close × (kept the LAST child by layout, MS-30) is the wrap target; another
        // Shift+Tab reaches the content.
        Assert.Equal(dialog.CloseButtonForTest, router.FocusedControl);
        router.HandleTabKey(ctrl: false, shift: true);
        Assert.Equal(contentButton, router.FocusedControl);
```

with

```csharp
        dialog.IsOpen = true;
        Assert.Equal(contentButton, router.FocusedControl); // initial focus -> the first body control

        router.HandleTabKey(ctrl: false, shift: true); // back to the dialog itself (element 0)
        Assert.Equal(dialog, router.FocusedControl);

        router.HandleTabKey(ctrl: false, shift: true); // shift+tab from the first item wraps

        // The close × (kept the LAST child by layout, MS-30) is the wrap target.
        Assert.Equal(dialog.CloseButtonForTest, router.FocusedControl);
```

In `StackedModalDialogs_ClosingTopRestoresFocusToDialogBeneath`, replace

```csharp
        inner.Content = new Button { Text = "Confirm" };
        inner.ArrangeOverride(new Rectangle(0, 0, 800, 600));
        inner.IsOpen = true; // nested confirmation opened from within the outer dialog

        Assert.Equal(inner, router.FocusedControl); // the nested (top) dialog wins
```

with

```csharp
        var confirmButton = new Button { Text = "Confirm" };
        inner.Content = confirmButton;
        inner.ArrangeOverride(new Rectangle(0, 0, 800, 600));
        inner.IsOpen = true; // nested confirmation opened from within the outer dialog

        Assert.Equal(confirmButton, router.FocusedControl); // the nested (top) dialog's body wins
```

- [ ] **Step 6: Run the tests to verify they pass**

Run: `tools/test.sh --project win32ui DialogInitialFocus`, then `tools/test.sh --project win32ui FocusScope`, then `tools/test.sh --project win32ui ModalDialog`, then `tools/test.sh --project win32ui AlertDialog`, then `tools/test.sh --project win32ui WindowDialog`
Expected: `failed 0` on each.

- [ ] **Step 7: Run the whole Win32UI suite and the editor suite**

Run: `tools/test.sh --project win32ui`, then `tools/test.sh --project editor`
Expected: `failed 0` on both. If another test fails because it expected an opening `ModalDialog` to focus itself, stop and report its name and assertion.

- [ ] **Step 8: Format and commit**

```bash
csharpier format src/Darkraise.Win32UI/Controls/WindowDialog.cs src/Darkraise.Win32UI/Controls/ModalDialog.cs tests/Darkraise.Win32UI.Tests/DialogInitialFocusTests.cs tests/Darkraise.Win32UI.Tests/FocusScopeTests.cs
git add src/Darkraise.Win32UI/Controls/WindowDialog.cs src/Darkraise.Win32UI/Controls/ModalDialog.cs tests/Darkraise.Win32UI.Tests/DialogInitialFocusTests.cs tests/Darkraise.Win32UI.Tests/FocusScopeTests.cs
git commit -m "feat(dialogs): place initial focus per modals.md"
```

---

### Task 7: File dialog pin and stale comments

**Files:**
- Modify: `tests/Darkraise.Win32UI.Tests/FilePickerFactoryTests.cs`
- Modify: `src/Darkraise.Win32UI/Dialogs/InputDialog.cs`
- Modify: `src/Darkraise.Win32UI/Dialogs/FileBrowserView.cs`
- Modify: `src/Darkraise.Win32UI/Dialogs/DialogModalHost.cs`

**Interfaces:**
- Consumes: the scope rule and the `WindowDialog` key behaviour (Contracts), through the router.
- Produces: nothing.

**Items:** 144

**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 1 - spec 0 - coupling 1 - risk 0 = 2

- [ ] **Step 1: Write the pins**

In `tests/Darkraise.Win32UI.Tests/FilePickerFactoryTests.cs`, add `using Darkraise.Win32UI.Core;` and `using Darkraise.Win32UI.Layout;` to the usings, and add these members at the end of the class:

```csharp
    // modals.md: "in the file pickers, Enter confirms from the list and the file-name box, not from
    // anywhere in the window". The picker nominates no default button, and these pin that.
    private (FilePicker Picker, InputRouter Router) KeyedPicker(FileBrowserMode mode)
    {
        Directory.CreateDirectory(Path.Combine(_dir, "sub"));
        File.WriteAllText(Path.Combine(_dir, "a.txt"), "x");
        var picker = FilePickerFactory.Create(mode, "Pick", null, _dir, null, multiSelect: false);
        picker.View.IsVisualNode = true;
        ContainerControl.PropagateVisualMode(picker.View);
        picker.View.ArrangeOverride(new Rectangle(0, 0, 900, 600));
        var router = new InputRouter(picker.Dialog);
        picker.Dialog.SetInputRouterForTest(router);
        return (picker, router);
    }

    private static void FocusRow(FilePicker picker, InputRouter router, string name)
    {
        int row = picker.View.EntriesForTest.ToList().FindIndex(e => e.Name == name);
        Assert.True(row >= 0, $"no row named {name}");
        picker.View.ListForTest.SelectFromClickForTest(row, ctrl: false, shift: false);
        router.SetFocus(picker.View.ListForTest);
    }

    [Fact]
    public void Enter_OnAFolderRow_NavigatesAndLeavesThePickerOpen()
    {
        var (picker, router) = KeyedPicker(FileBrowserMode.Open);
        FocusRow(picker, router, "sub");

        Assert.True(router.HandleKeyDown(0x0D));

        Assert.Equal(Path.Combine(_dir, "sub"), picker.View.CurrentDirForTest);
        Assert.Equal(DialogResult.None, picker.Dialog.Result);
    }

    [Fact]
    public void Enter_OnAFileRow_ConfirmsItInOpenMode()
    {
        var (picker, router) = KeyedPicker(FileBrowserMode.Open);
        FocusRow(picker, router, "a.txt");

        Assert.True(router.HandleKeyDown(0x0D));

        Assert.Equal(DialogResult.OK, picker.Dialog.Result);
        Assert.Equal(Path.Combine(_dir, "a.txt"), picker.Path);
    }

    [Fact]
    public void Enter_OnAFileRow_FillsTheNameBoxInSaveMode()
    {
        var (picker, router) = KeyedPicker(FileBrowserMode.Save);
        FocusRow(picker, router, "a.txt");

        Assert.True(router.HandleKeyDown(0x0D));

        Assert.Equal("a.txt", picker.View.NameBoxForTest!.Text);
        Assert.Equal(DialogResult.None, picker.Dialog.Result);
    }

    [Fact]
    public void Enter_WithNothingFocused_DoesNotConfirm()
    {
        var (picker, router) = KeyedPicker(FileBrowserMode.Open);

        Assert.False(router.HandleKeyDown(0x0D));

        Assert.Equal(DialogResult.None, picker.Dialog.Result);
    }

    [Fact]
    public void Escape_WithTheListFocused_CancelsThePicker()
    {
        var (picker, router) = KeyedPicker(FileBrowserMode.Open);
        FocusRow(picker, router, "a.txt");

        Assert.True(router.HandleKeyDown(0x1B));

        Assert.Equal(DialogResult.Cancel, picker.Dialog.Result);
        Assert.Null(picker.Paths);
    }
```

- [ ] **Step 2: Run the pins**

Run: `tools/test.sh --project win32ui FilePickerFactory`
Expected: `failed 0`. These are pins: Tasks 1 and 2 already made them true. If one fails, stop and report it; do not change `FilePickerFactory` or `FileBrowserView` to make it pass.

- [ ] **Step 3: Correct the three stale comments**

In `src/Darkraise.Win32UI/Dialogs/InputDialog.cs`, replace

```csharp
        // The text box holds OS focus in its native EDIT, so Enter and Esc typed there never reach the
        // dialog's own key handling. RequestClose keeps Closing, Dismissible and IsBusy in force.
```

with

```csharp
        // Wired here so both keys close the dialog in one step with a known result. RequestClose
        // keeps Closing, Dismissible and IsBusy in force.
```

In `src/Darkraise.Win32UI/Dialogs/FileBrowserView.cs`, in `BuildNameRow`, replace

```csharp
        // The name box holds OS focus in its native EDIT, so a WindowDialog host never sees Enter or Esc
        // typed here; the box's own events carry them.
```

with

```csharp
        // Enter here confirms the typed name and Esc cancels the picker; the hosting dialog nominates
        // no default button, so neither key is left to it.
```

In `src/Darkraise.Win32UI/Dialogs/DialogModalHost.cs`, replace

```csharp
/// Runs a <see cref="WindowDialog"/> as a blocking modal: <see cref="Run"/> shows it and pumps a nested
/// message loop until it closes. The dialog owns modality and its own Enter/Esc handling; content that
/// holds keyboard focus in a native EDIT (a text box) carries Enter and Esc through its own
/// <see cref="TextBox.Submitted"/> / <see cref="TextBox.Cancelled"/> events.
```

with

```csharp
/// Runs a <see cref="WindowDialog"/> as a blocking modal: <see cref="Run"/> shows it and pumps a nested
/// message loop until it closes. The dialog owns modality and its own Enter/Esc handling, which the
/// focused control is offered first; a text box forwards the Enter and Esc it does not handle.
```

- [ ] **Step 4: Build and re-run**

Run: `tools/test.sh --project win32ui FilePickerFactory`
Expected: `failed 0`.

- [ ] **Step 5: Format and commit**

```bash
csharpier format tests/Darkraise.Win32UI.Tests/FilePickerFactoryTests.cs src/Darkraise.Win32UI/Dialogs/InputDialog.cs src/Darkraise.Win32UI/Dialogs/FileBrowserView.cs src/Darkraise.Win32UI/Dialogs/DialogModalHost.cs
git add tests/Darkraise.Win32UI.Tests/FilePickerFactoryTests.cs src/Darkraise.Win32UI/Dialogs/InputDialog.cs src/Darkraise.Win32UI/Dialogs/FileBrowserView.cs src/Darkraise.Win32UI/Dialogs/DialogModalHost.cs
git commit -m "test(dialogs): pin file picker Enter and Escape"
```

---

### Task 8: Docs and changelog

**Files:**
- Modify: `docs/win32ui/design/modals.md`
- Modify: `CHANGELOG.md`

**Interfaces:**
- Consumes: nothing.
- Produces: nothing.

**Items:** 144

**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 1 - spec 0 - coupling 0 - risk 0 = 1

- [ ] **Step 1: Update the ModalDialog keyboard paragraph**

In `docs/win32ui/design/modals.md`, replace

```markdown
Tab/Shift+Tab cycle within the dialog only (focus trap). Initial focus: first focusable control in the body, else the
default footer button. Enter activates the default action (the visually primary button); Esc closes when
`Dismissible`. Closing returns focus to the trigger. Title `Foreground` on `SurfaceRaised` and button labels must hold
```

with

```markdown
Tab/Shift+Tab cycle within the dialog only (focus trap). Initial focus: first focusable control in the body, else the
default footer button. The focused control gets Enter first; an Enter it does not claim activates `DefaultButton`
(the visually primary button, set by every preset footer and nominated by hand on a custom one). A text field
passes on an Enter it does not handle; one that wires `Submitted` keeps it unless `SubmitConsumesEnter` is false.
Esc closes when `Dismissible`. Neither key leaves the dialog. Closing returns focus to the trigger. Title
`Foreground` on `SurfaceRaised` and button labels must hold
```

- [ ] **Step 2: Update the WindowDialog keyboard paragraph**

Replace

```markdown
Enter activates the default (visually primary) button; Esc triggers Cancel/No/close (maps to `DialogResult.Cancel`).
Tab cycles the dialog's controls; initial focus on the safest button (Cancel where present, else the default). Focus
```

with

```markdown
The focused control gets Enter and Esc first, so Enter activates the focused button and Esc closes an open dropdown
before it closes the dialog. An Enter nothing claims activates the default (visually primary) button, or a custom
footer's `DefaultButton`; an Esc nothing claims triggers Cancel/No/close (maps to `DialogResult.Cancel`), or clicks a
custom footer's `CancelButton`. Tab cycles the dialog's controls; initial focus on the safest button (Cancel where
present, else the default), shown with the focus ring, so a reflexive Enter cancels an OK/Cancel dialog. Focus
```

- [ ] **Step 3: Update the themed dialogs keyboard paragraph**

Replace

```markdown
Inherited from the hosted dialog: Enter activates the default button (in the file pickers, Enter confirms from
the list and the file-name box, not from anywhere in the window), Esc cancels, Tab traps within the modal, focus
```

with

```markdown
Inherited from the hosted dialog: Enter activates the focused button, else the default one (in the file pickers,
Enter confirms from the list and the file-name box, not from anywhere in the window), Esc cancels, Tab traps within the modal, focus
```

- [ ] **Step 4: Add the changelog entries**

In `CHANGELOG.md`, under `## [Unreleased]`, add as the last item of the `### Added` list:

```markdown
- `WindowDialog.CancelButton`: the safe-exit button of a custom footer, clicked by an Escape nothing else claims.
  `TextBox.SubmitConsumesEnter` (default true) and `NumberInput.SubmitConsumesEnter` (default false): whether a
  wired `Submitted` keeps Enter or commits and lets it reach the enclosing dialog's default action.
```

and add as the first item of the `### Changed` list:

```markdown
- Dialog Enter and Escape routing. The focused control now gets both keys before the dialog does:
  - On a `WindowDialog`, Enter on a focused button activates that button and Escape closes an open dropdown first.
    `Window.PreviewKeyDown` and `Window.AppPreviewKeyDown` are offered both keys on a `WindowDialog`, as on any
    window, and can swallow them: an application hook that claims a bare Enter or Escape now also claims it on the
    themed dialogs.
  - A preset `WindowDialog` opens with focus, and the focus ring, on Cancel where it has one, so a reflexive
    Enter cancels an OK/Cancel or Yes/No/Cancel dialog instead of committing it.
  - `WindowDialog.DefaultButton` and `ModalDialog.DefaultButton` are clicked by an Enter nothing else claims.
  - Enter typed in a text field with no `Submitted` handler, and Escape typed in one with no `Cancelled` handler,
    reach the enclosing dialog. Enter in a `NumberInput` commits the value and then reaches it.
  - A `ModalDialog` opens on the first focusable control in its body, else on its default button.
  - An Enter or Escape nothing claims no longer leaves an open modal, drawer or popover.
  - `Collapsible` no longer toggles when Enter or Space is pressed on a control inside its body.
```

- [ ] **Step 5: Check the edits landed once each**

Run: `rg -c "SubmitConsumesEnter" docs/win32ui/design/modals.md CHANGELOG.md`
Expected: `docs/win32ui/design/modals.md:1` and `CHANGELOG.md:1`.

- [ ] **Step 6: Commit**

```bash
git add docs/win32ui/design/modals.md CHANGELOG.md
git commit -m "docs(dialogs): describe Enter and Escape routing"
```

---

### Task 9: Demo, full suites and register

**Files:**
- Modify: `samples/Darkraise.Win32UIDemo/Demos/WindowDialogDemos.cs`
- Modify: `samples/Darkraise.Win32UIDemo/Demos/ModalDemos.cs`
- Modify: `docs/superpowers/registers/2026-10-09-cross-platform.md` (through `scripts/register`)

**Interfaces:**
- Consumes: `WindowDialog.CancelButton`, `NumberInput.SubmitConsumesEnter`, the `ModalDialog` Enter behaviour (Contracts).
- Produces: nothing.

**Items:** 144

**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 1 - spec 0 - coupling 1 - risk 0 = 2

- [ ] **Step 1: Add the WindowDialog demo section**

In `samples/Darkraise.Win32UIDemo/Demos/WindowDialogDemos.cs`, inside `BuildPage`, insert this statement directly after the `stack.Add(...)` statement whose section heading begins "Body/footer divider":

```csharp
        stack.Add(
            Section(
                "Default and cancel buttons (a custom footer nominates the button Enter clicks and the one Esc clicks)",
                """
                var save = new Button { Text = "Save", Variant = ButtonVariant.Primary };
                var discard = new Button { Text = "Discard", Variant = ButtonVariant.Secondary };
                var footer = new LPC.Inline { Gap = LPC.StackGap.Sm, Justify = StackJustify.End };
                footer.Add(discard);
                footer.Add(save);
                var dialog = new WindowDialog
                {
                    Title = "Rename project",
                    Content = new TextBox { Text = "Untitled", Width = 320 },
                    Buttons = null,
                    Footer = footer,
                    DefaultButton = save,
                    CancelButton = discard,
                };
                save.Click += () => dialog.RequestClose(DialogResult.OK);
                discard.Click += () => dialog.RequestClose(DialogResult.Cancel);
                dialog.Show(owner);
                """,
                Row(Trigger("Custom footer with default and cancel", BuildDefaultCancelDialog))
            )
        );
```

and add this method directly above `private static Button TitleBarContentTrigger()`:

```csharp
    private static WindowDialog BuildDefaultCancelDialog()
    {
        var save = new Button { Text = "Save", Variant = ButtonVariant.Primary };
        var discard = new Button { Text = "Discard", Variant = ButtonVariant.Secondary };
        var footer = new LPC.Inline { Gap = LPC.StackGap.Sm, Justify = StackJustify.End };
        footer.Add(discard);
        footer.Add(save);
        var dialog = new WindowDialog
        {
            Title = "Rename project",
            Content = new TextBox { Text = "Untitled", Width = 320 },
            Buttons = null,
            Footer = footer,
            DefaultButton = save,
            CancelButton = discard,
        };
        save.Click += () => dialog.RequestClose(DialogResult.OK);
        discard.Click += () => dialog.RequestClose(DialogResult.Cancel);
        return dialog;
    }
```

- [ ] **Step 2: Add the ModalDialog demo section**

In `samples/Darkraise.Win32UIDemo/Demos/ModalDemos.cs`, inside `BuildDialog`, insert this statement directly above the `stack.Add(...)` statement whose section heading is `"In context"`:

```csharp
        stack.Add(
            Section(
                "Default action (Enter in either field saves; a number field commits its value first)",
                """
                var dialog = new ModalDialog { Title = "Resize canvas", TitleIcon = IconKind.Scaling };
                var form = new LPC.StackPanel { Gap = LPC.StackGap.Sm };
                form.Add(new Field { Label = "Name", Input = new TextBox { Placeholder = "Canvas", Width = 320 } });
                form.Add(new Field { Label = "Width", Input = new NumberInput { Value = 1920, Min = 1, Width = 160 } });
                dialog.Content = form;
                var cancel = new Button { Text = "Cancel", Variant = ButtonVariant.Outline };
                var save = new Button { Text = "Save", Variant = ButtonVariant.Primary };
                cancel.Click += () => dialog.IsOpen = false;
                save.Click += () => dialog.IsOpen = false;
                var footer = new LPC.Inline { Gap = LPC.StackGap.Sm, Justify = StackJustify.End };
                footer.Add(cancel);
                footer.Add(save);
                dialog.Footer = footer;
                dialog.DefaultButton = save;
                dialog.IsOpen = true;
                """,
                Row(BuildModalDemo("Form with a default button", BuildDefaultActionDialog))
            )
        );
```

and add this method directly above `private static Control BuildFormDialog()`:

```csharp
    private static Control BuildDefaultActionDialog()
    {
        var dialog = new ModalDialog { Title = "Resize canvas", TitleIcon = IconKind.Scaling };
        var form = new LPC.StackPanel { Gap = LPC.StackGap.Sm };
        form.Add(
            new Field
            {
                Label = "Name",
                Input = new TextBox { Placeholder = "Canvas", Width = 320 },
            }
        );
        form.Add(
            new Field
            {
                Label = "Width",
                Input = new NumberInput
                {
                    Value = 1920,
                    Min = 1,
                    Width = 160,
                },
            }
        );
        dialog.Content = form;
        var cancel = new Button { Text = "Cancel", Variant = ButtonVariant.Outline };
        var save = new Button { Text = "Save", Variant = ButtonVariant.Primary };
        cancel.Click += () => dialog.IsOpen = false;
        save.Click += () => dialog.IsOpen = false;
        var footer = new LPC.Inline { Gap = LPC.StackGap.Sm, Justify = StackJustify.End };
        footer.Add(cancel);
        footer.Add(save);
        dialog.Footer = footer;
        dialog.DefaultButton = save;
        return dialog;
    }
```

- [ ] **Step 3: Capture both pages and look at them**

```bash
csharpier format samples/Darkraise.Win32UIDemo/Demos/WindowDialogDemos.cs samples/Darkraise.Win32UIDemo/Demos/ModalDemos.cs
tools/capture.sh --mode dark,light WindowDialog Dialog
```

Expected: `captured 4 page(s):` and four PNG paths. Open each PNG with the Read tool and confirm the page renders without a horizontal spill. The new sections sit below the capture's fold, so the PNGs prove the pages build and render, not the sections themselves; say so in the report.

- [ ] **Step 4: Commit the demo**

```bash
git add samples/Darkraise.Win32UIDemo/Demos/WindowDialogDemos.cs samples/Darkraise.Win32UIDemo/Demos/ModalDemos.cs
git commit -m "feat(demo): show dialog default and cancel buttons"
```

- [ ] **Step 5: Run all three suites**

Run, as a background task with a 45 minute timeout: `tools/test.sh --project all`
Expected: `core: passed`, `win32ui: passed`, `editor: passed`. Then run `pwsh -NoProfile -File tools/orphans.ps1` and expect `no darkraise processes`.

- [ ] **Step 6: Record the rows**

Set row 144 to `verify`:

```bash
bash "C:/Users/Darkraise/.claude-alt2/plugins/cache/darkraise/dr-superpowers/1.34.1/scripts/register" set docs/superpowers/registers/2026-10-09-cross-platform.md 144 verify --note "source: docs/superpowers/specs/2026-09-04-win32ui-dialog-key-routing-design.md revision 3. 2026-10-13 branch feat/dialog-key-routing, NOT merged: WindowDialog acts on Enter and Escape from OnKeyDown after the focused control and any open overlay; the router bounds both keys at the topmost focus scope; ModalDialog binds Enter to DefaultButton; TextBox forwards an unhandled Enter; initial focus per modals.md; the file picker's Enter is pinned. Beyond the spec, accepted by the owner: the EDIT forward is skipped when the handler moved focus, Collapsible activates only when focused, DataGrid's number editor and the editor's ValueField keep Enter, and a preset built before Footer no longer stays nominated. All three suites green. Owed: the live key checks added to row 153."
```

If that path does not exist, the plugin was updated: use the plugin root the session printed at start.

Append the live checks to row 153, keeping its existing note. Save this as `.superpowers/run/append_row_153.py` (that directory is git-ignored):

```python
path = "docs/superpowers/registers/2026-10-09-cross-platform.md"
text = open(path, "rb").read().decode("utf-8")
addition = (
    " Added 2026-10-13 by the dialog key-routing work (row 144), live keys that cannot be captured:"
    " Enter and Escape on each themed dialog; a combo box open inside a WindowDialog;"
    " a text field and a number field in a dialog with a default button; a modal open inside a WindowDialog;"
    " two Enters in a row in a text field; a dialog whose onShown focuses a field keeps that focus;"
    " the two new demo sections (WindowDialog 'Default and cancel buttons', Dialog 'Default action')."
)
lines = text.split("\n")
hits = [index for index, line in enumerate(lines) if line.startswith("| 153 |")]
assert len(hits) == 1, hits
row = lines[hits[0]]
carriage = row.endswith("\r")
body = row.rstrip("\r")
assert body.endswith(" |"), body[-20:]
lines[hits[0]] = body[:-2] + addition + " |" + ("\r" if carriage else "")
open(path, "wb").write("\n".join(lines).encode("utf-8"))
```

Run it from the repository root, then check the register:

```bash
python .superpowers/run/append_row_153.py
rg -c "dialog key-routing work \(row 144\)" docs/superpowers/registers/2026-10-09-cross-platform.md
bash "C:/Users/Darkraise/.claude-alt2/plugins/cache/darkraise/dr-superpowers/1.34.1/scripts/register" check docs/superpowers/registers/2026-10-09-cross-platform.md
```

Expected: the script prints nothing, `rg -c` prints `1`, and `register check` reports no error. If `rg -c` prints anything other than `1`, stop and report it; do not commit.

```bash
git add -f docs/superpowers/registers/2026-10-09-cross-platform.md
git commit -m "docs(register): row 144 to verify, live keys owed"
```
