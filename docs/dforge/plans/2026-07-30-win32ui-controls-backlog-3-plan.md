# Win32UI Controls Backlog Round 3 — Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Fix the 13 reported Win32UI control defects in `docs/superpowers/specs/2026-07-30-win32ui-controls-backlog-3-design.md` without drifting the build's warning count or breaking the existing suite.

**Architecture:** Grouped by shared mechanism, not by control. Phase 1 lands cursor/hover affordances (and the `ListBox` right-click seam Phase 5 depends on). Phase 2 fixes measure-time defects. Phase 3 rebuilds the `WindowDialog` footer on `ModalDialog`'s geometry. Phase 4 covers the DataGrid editors, Phase 5 the file dialog. Two items are unverified observations and are gated behind an investigation step that must produce a reproducing test before any fix is written.

**Tech Stack:** .NET 10 (`net10.0-windows`), C# latest, xUnit, zero third-party dependencies. `Darkraise.Win32UI` is `IsAotCompatible` with `AllowUnsafeBlocks`.

## Global Constraints

- **Branch:** `feat/win32ui-framework`. Baseline HEAD `ddcb6ce3`. All commits are LOCAL — **never push**; the user pushes.
- **Warning budget:** exactly **394** warnings, **0** errors, verified at baseline on 2026-07-30 with `dotnet build "Darkraise Framework.slnx" --no-incremental`. No task may change this number.
- **Test suite:** must be green at every commit. Round 2 closed at 9,395 passed / 0 failed / 1 skipped; re-measure at Task 0 rather than assuming.
- **No new dependencies** in any project. `Darkraise.Win32UI` keeps `IsAotCompatible`.
- **Language:** English only in all code, comments, docs, and commit messages.
- **Commits:** Conventional format `<type>(<scope>): <subject>`, imperative, no period. Scope is `win32ui`. **Subject line ≤72 chars including the `type(scope): ` prefix** — git's conventional hard wrap. User ruling 2026-07-30: the global 50-char rule does not govern this branch, whose last 30 commits average 64 chars; 72 covers every planned subject while still excluding this repo's 77-89 char outliers.
- **Formatting:** run `dotnet csharpier .` before every commit (printWidth 130). Invoke as `csharpier`, not `dotnet csharpier`, if the global tool is on PATH.
- **Comments:** default to none. Only write one where the *why* is non-obvious. Never reference this plan, task numbers, or the backlog in code comments.
- **Design docs:** when a behaviour change contradicts a rule in `docs/win32ui/design/*.md`, amend that doc **in the same commit**, and name the reversed rule in the commit body.
- **Process hygiene:** every `dotnet build`/`dotnet test` run ends with `dotnet build-server shutdown`. Kill any `testhost`/`vstest.console` you started. Never blanket-kill `dotnet.exe`.

## File Structure

**Modified — framework:**

| File | Responsibility after this plan |
|---|---|
| `src/Darkraise.Win32UI/Controls/CascadeOverlay.cs` | Adds hovered-header state, cursor resolution, hover fill in `PaintHeader` |
| `src/Darkraise.Win32UI/Controls/ListBox.cs` | Per-position cursor; right-click routing + two context-menu hooks |
| `src/Darkraise.Win32UI/Controls/TreeView.cs` | `IBeam` branch in the hover cursor line |
| `src/Darkraise.Win32UI/Controls/Slider.cs` | `MeasureOverride` uses `HasExplicitWidth`/`HasExplicitHeight` |
| `src/Darkraise.Win32UI/Controls/Field.cs` | Horizontal `LabelAlign` measures against `Input`; default becomes `Center` |
| `src/Darkraise.Win32UI/Controls/WindowDialog.cs` | Footer band replaces the docked `Divider`; padding moves off `_root` |
| `src/Darkraise.Win32UI/Controls/DataGrid.Editing.cs` | Number editor shows its stepper |
| `src/Darkraise.Win32UI/Dialogs/FileBrowserView.cs` | Debounced search; item + empty-area context menus; file operations |

**Created — framework:**

| File | Responsibility |
|---|---|
| `src/Darkraise.Win32UI/Dialogs/FileBrowserCommands.cs` | Filesystem operations behind the context menus (rename/delete/cut/copy/paste), UI-free and unit-testable |

**Created — tests:** one file per task, listed in each task's **Files** block.

**Modified — docs:** `docs/win32ui/design/{data,modals,selection,text-input}.md`, per Appendix B of the spec.

---

## Task 0: Establish and record the verified baseline

**Files:**
- Create: none
- Modify: none

**Interfaces:**
- Consumes: nothing.
- Produces: the recorded pass/fail/skip counts every later task compares against.

- [ ] **Step 1: Confirm the branch and clean tree**

```bash
git rev-parse --abbrev-ref HEAD    # expect: feat/win32ui-framework
git status --short                 # expect: no output
git log --oneline -1               # expect: ddcb6ce3 docs(win32ui): spec 2026-07-30 controls backlog round 3
```

If the tree is dirty, stop and report — do not stash or discard the user's work.

- [ ] **Step 2: Full rebuild, capture the warning count**

```bash
dotnet build "Darkraise Framework.slnx" --no-incremental -v minimal 2>&1 | tail -5
```

Expected: `394 Warning(s)` and `0 Error(s)`. If the number differs, **stop and report** — the budget in Global Constraints is wrong and the plan needs revising before any code changes.

- [ ] **Step 3: Full test run, capture the counts**

```bash
dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --no-build -v minimal 2>&1 | tail -5
```

Expected: 0 failed. Record the exact `Passed`/`Failed`/`Skipped` numbers — later tasks assert "passed count went up by N, failed still 0".

- [ ] **Step 4: Reap build and test hosts**

```bash
dotnet build-server shutdown
```

Then confirm no `testhost` or `vstest.console` process you started is still alive. Nothing is committed by this task.

---

## Phase 1 — Cursor and hover affordances

### Task 1: CascadeSelect back-header cursor and hover fill

The drill-in *rows* are already correct (`CascadeLevelRows.cs:35` sets `Cursor = CursorType.Hand`; `OnMouseMove` at `:286` drives the `Surface3` highlight at `:223-226`). The defect is the pinned back header on levels ≥ 2, which `CascadeOverlay` paints inline at `:446-495` and hit-tests at `:497-511`, but which has no cursor and no hover state.

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/CascadeOverlay.cs`
- Modify: `docs/win32ui/design/selection.md`
- Test: `tests/Darkraise.Tests/Win32UI/CascadeSelectHeaderHoverTests.cs` (create)

**Interfaces:**
- Consumes: `CascadeSelect.MarkOpenForTest()`, `CascadeSelect.OverlayForTest` (both `internal`, already exist at `CascadeSelect.cs:456`, `:465`); `CascadeOverlay.SimulateRowActivatedForTest(int, bool)` at `CascadeOverlay.cs:111`.
- Produces: `internal bool HeaderHoveredForTest` on `CascadeOverlay`, read only by tests.

- [ ] **Step 1: Write the failing test**

Create `tests/Darkraise.Tests/Win32UI/CascadeSelectHeaderHoverTests.cs`:

```csharp
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Tests.Win32UI;

/// <summary>
/// The pinned back header on levels >= 2 is clickable (GoBack), so it must carry the same
/// affordances the drill-in rows already have: a hand cursor and a hover fill.
/// HWND-free — driven via the MarkOpenForTest / OverlayForTest seams.
/// </summary>
[Collection("ThemeManager")]
public class CascadeSelectHeaderHoverTests
{
    public CascadeSelectHeaderHoverTests() => ThemeManager.Initialize();

    private static CascadeNode Node(string text, params CascadeNode[] children)
    {
        var n = new CascadeNode(text);
        n.Children.AddRange(children);
        return n;
    }

    /// <summary>Opens the overlay and drills one level in, so a back header exists.</summary>
    private static CascadeOverlay DrilledOverlay()
    {
        var select = new CascadeSelect { Width = 220 };
        select.Roots.Add(Node("United States", Node("New York"), Node("Los Angeles")));
        select.MarkOpenForTest();

        var overlay = select.OverlayForTest!;
        overlay.ArrangeOverride(new Rectangle(0, 0, 220, 240));
        overlay.SimulateRowActivatedForTest(0, chevronZone: false); // drill into "United States"
        overlay.ForceSettle();
        return overlay;
    }

    [Fact]
    public void Header_PointerOverHeaderStrip_ShowsHandCursorAndHoverFlag()
    {
        var overlay = DrilledOverlay();

        overlay.OnMouseMove(40, 4); // inside the header strip

        Assert.Equal(CursorType.Hand, overlay.Cursor);
        Assert.True(overlay.HeaderHoveredForTest);
    }

    [Fact]
    public void Header_PointerBelowHeaderStrip_ShowsArrowCursorAndClearsHover()
    {
        var overlay = DrilledOverlay();
        overlay.OnMouseMove(40, 4);

        overlay.OnMouseMove(40, 200); // down in the rows area

        Assert.Equal(CursorType.Arrow, overlay.Cursor);
        Assert.False(overlay.HeaderHoveredForTest);
    }

    [Fact]
    public void Header_MouseLeave_ClearsHover()
    {
        var overlay = DrilledOverlay();
        overlay.OnMouseMove(40, 4);

        overlay.OnMouseLeave();

        Assert.False(overlay.HeaderHoveredForTest);
    }

    [Fact]
    public void Header_LevelOneHasNoHeader_NeverHoversOrShowsHand()
    {
        var select = new CascadeSelect { Width = 220 };
        select.Roots.Add(Node("United States", Node("New York")));
        select.MarkOpenForTest();
        var overlay = select.OverlayForTest!;
        overlay.ArrangeOverride(new Rectangle(0, 0, 220, 240));

        overlay.OnMouseMove(40, 4); // level 1: this y is a ROW, not a header

        Assert.False(overlay.HeaderHoveredForTest);
        Assert.Equal(CursorType.Arrow, overlay.Cursor);
    }
}
```

- [ ] **Step 2: Run the test to verify it fails**

```bash
dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~CascadeSelectHeaderHoverTests" -v minimal
```

Expected: FAIL — `HeaderHoveredForTest` does not exist, so this is a **compile** error (`CS1061`). That is the correct first failure.

- [ ] **Step 3: Add the hover state and cursor resolution**

In `src/Darkraise.Win32UI/Controls/CascadeOverlay.cs`, add a field beside the existing header cross-fade state (near `:40`, after `private bool _headerPressed;`):

```csharp
    private bool _headerHovered;
```

Add the test seam beside the other seams (after `:107`, `internal string HeaderLabelForTest => _headerLabel;`):

```csharp
    internal bool HeaderHoveredForTest => _headerHovered;
```

Add these two overrides immediately before the existing `OnMouseDown` at `:497`:

```csharp
    protected internal override void OnMouseMove(int x, int y)
    {
        base.OnMouseMove(x, y);
        bool overHeader = _headerHasHeader && y < HeaderHeight;
        Cursor = overHeader ? CursorType.Hand : CursorType.Arrow;
        if (overHeader == _headerHovered)
            return;
        _headerHovered = overHeader;
        Invalidate();
    }

    protected internal override void OnMouseLeave()
    {
        base.OnMouseLeave();
        if (!_headerHovered)
            return;
        _headerHovered = false;
        Invalidate();
    }
```

- [ ] **Step 4: Paint the hover fill**

In `PaintHeader` (`:462`), insert the fill immediately after the `if (faded) ctx.PushOpacity(alpha);` line and before the chevron is stroked, so the fade applies to it too:

```csharp
        if (_headerHovered)
            ctx.FillRectangle(contentArea.X, 0, contentArea.Width, h, tokens.Surface3);
```

`Surface3` — not `Surface2` — for the same reason `CascadeLevelRows.cs:224-225` documents: the overlay sits on `SurfaceOverlay`, which equals `Surface2` in dark mode, so a `Surface2` fill would be invisible.

- [ ] **Step 5: Run the test to verify it passes**

```bash
dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~CascadeSelectHeaderHoverTests" -v minimal
```

Expected: PASS, 4 tests.

- [ ] **Step 6: Run the full CascadeSelect suite for regressions**

```bash
dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~Cascade" -v minimal
```

Expected: 0 failed.

- [ ] **Step 7: Amend the design doc**

In `docs/win32ui/design/selection.md`, find the CascadeSelect drill-in section that describes the back header. Add to its description that the header row carries the same hover affordance as a drill-in row: a `Surface3` fill on hover and a hand cursor, because it is an interactive target (it navigates back one level).

- [ ] **Step 8: Format and commit**

```bash
csharpier .
git add src/Darkraise.Win32UI/Controls/CascadeOverlay.cs \
        tests/Darkraise.Tests/Win32UI/CascadeSelectHeaderHoverTests.cs \
        docs/win32ui/design/selection.md
git commit -m "fix(win32ui): give CascadeSelect back header hover affordance"
```

---

### Task 2: ListBox resolves its cursor per pointer position

`ListBox.cs:61` assigns `Cursor = CursorType.Hand` once in the constructor, so the hand cursor covers the whole control including the empty area below the last item. `ItemIndexAt(int y)` (`:992`) already returns `-1` outside the item set, and `BreadcrumbBar` is the precedent for per-position cursors.

**This change is framework-wide and deliberate** (user decision): `ComboBox`'s dropdown list, `MultiSelect`, and the file dialog all pick it up together.

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/ListBox.cs:61`, `:571-618`
- Test: `tests/Darkraise.Tests/Win32UI/ListBoxCursorTests.cs` (create)

**Interfaces:**
- Consumes: `ListBox.Items`, `ListBox.HoveredIndexForTest` (`:101`), `Control.Cursor`.
- Produces: no new API. Behaviour only.

- [ ] **Step 1: Write the failing test**

Create `tests/Darkraise.Tests/Win32UI/ListBoxCursorTests.cs`:

```csharp
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Tests.Win32UI;

/// <summary>
/// The hand cursor belongs to a row, not to the whole control: empty space below the last
/// item is not clickable and must show the normal arrow.
/// </summary>
[Collection("ThemeManager")]
public class ListBoxCursorTests
{
    public ListBoxCursorTests() => ThemeManager.Initialize();

    private static ListBox TwoRowList()
    {
        var list = new ListBox { Width = 200, Height = 300 };
        list.Items.Add("alpha");
        list.Items.Add("beta");
        list.ArrangeOverride(new Rectangle(0, 0, 200, 300));
        return list;
    }

    [Fact]
    public void Cursor_DefaultsToArrowBeforeAnyPointerInput()
    {
        Assert.Equal(CursorType.Arrow, new ListBox().Cursor);
    }

    [Fact]
    public void Cursor_OverARow_IsHand()
    {
        var list = TwoRowList();

        list.OnMouseMove(20, 6);

        Assert.True(list.HoveredIndexForTest >= 0);
        Assert.Equal(CursorType.Hand, list.Cursor);
    }

    [Fact]
    public void Cursor_OverEmptySpaceBelowLastItem_IsArrow()
    {
        var list = TwoRowList();
        list.OnMouseMove(20, 6); // land on a row first

        list.OnMouseMove(20, 280); // far below both rows

        Assert.Equal(-1, list.HoveredIndexForTest);
        Assert.Equal(CursorType.Arrow, list.Cursor);
    }

    [Fact]
    public void Cursor_EmptyList_IsArrowEverywhere()
    {
        var list = new ListBox { Width = 200, Height = 300 };
        list.ArrangeOverride(new Rectangle(0, 0, 200, 300));

        list.OnMouseMove(20, 6);

        Assert.Equal(CursorType.Arrow, list.Cursor);
    }

    [Fact]
    public void Cursor_MouseLeave_ResetsToArrow()
    {
        var list = TwoRowList();
        list.OnMouseMove(20, 6);

        list.OnMouseLeave();

        Assert.Equal(CursorType.Arrow, list.Cursor);
    }
}
```

- [ ] **Step 2: Run the test to verify it fails**

```bash
dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~ListBoxCursorTests" -v minimal
```

Expected: FAIL. `Cursor_DefaultsToArrowBeforeAnyPointerInput`, `Cursor_OverEmptySpaceBelowLastItem_IsArrow`, `Cursor_EmptyList_IsArrowEverywhere`, and `Cursor_MouseLeave_ResetsToArrow` all fail with `Expected: Arrow, Actual: Hand`.

- [ ] **Step 3: Remove the constructor assignment**

In `src/Darkraise.Win32UI/Controls/ListBox.cs`, delete line 61 so the constructor reads:

```csharp
    public ListBox()
    {
        Focusable = true;
        UsesBoxModel = true;
    }
```

- [ ] **Step 4: Resolve the cursor from the hovered index**

In `OnMouseMove` (`:571`), replace the trailing hover-commit block:

```csharp
        if (newHovered != _hoveredIndex)
        {
            _hoveredIndex = newHovered;
            Invalidate();
        }
```

with:

```csharp
        Cursor = newHovered != -1 ? CursorType.Hand : CursorType.Arrow;

        if (newHovered != _hoveredIndex)
        {
            _hoveredIndex = newHovered;
            Invalidate();
        }
```

The two early returns above it (a hosted-control drag, a scrollbar drag) deliberately keep the cursor they already had, matching `TreeView.cs`'s equivalent line.

In `OnMouseLeave` (`:608`), add the reset as the first statement after `base.OnMouseLeave();`:

```csharp
        Cursor = CursorType.Arrow;
```

- [ ] **Step 5: Run the test to verify it passes**

```bash
dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~ListBoxCursorTests" -v minimal
```

Expected: PASS, 5 tests.

- [ ] **Step 6: Run every consumer's suite for regressions**

```bash
dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj \
  --filter "FullyQualifiedName~ListBox|FullyQualifiedName~ComboBox|FullyQualifiedName~MultiSelect|FullyQualifiedName~FileBrowser|FullyQualifiedName~FileDialog" -v minimal
```

Expected: 0 failed. If a test asserted `CursorType.Hand` on a `ListBox` as a proxy for something else, fix the *test* to assert over a real row — do not restore the constructor assignment.

- [ ] **Step 7: Format and commit**

```bash
csharpier .
git add src/Darkraise.Win32UI/Controls/ListBox.cs tests/Darkraise.Tests/Win32UI/ListBoxCursorTests.cs
git commit -m "fix(win32ui): resolve ListBox cursor per pointer position"
```

---

### Task 3: TreeView shows a text cursor over an open rename editor

`TreeView.cs:889` sets the cursor purely from row hover. The rename editor is painted through `InlineEditorHost` and has no HWND of its own, so the tree keeps receiving mouse moves and overwrites the cursor to `Hand`. `RenameRect(int index)` already exists (`TreeView.Editing.cs:67`) with a test seam at `:191`.

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/TreeView.cs:889`
- Test: `tests/Darkraise.Tests/Win32UI/TreeViewRenameCursorTests.cs` (create)

**Interfaces:**
- Consumes: `TreeView.BeginRename(TreeNode)` (public, `TreeView.Editing.cs:28`), `TreeView.IsRenaming` (public, `:19`), the private `RenameRect(int)` and the private field `_renaming`, plus `IndexOfFlat(TreeNode)` (already used at `TreeView.Editing.cs:33`).
- Produces: no new API. Behaviour only.

- [ ] **Step 1: Write the failing test**

Create `tests/Darkraise.Tests/Win32UI/TreeViewRenameCursorTests.cs`:

```csharp
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Tests.Win32UI;

/// <summary>
/// While an inline rename editor is open, the pointer is over a text field, not over a row —
/// so it must show the I-beam, not the row's hand cursor.
/// </summary>
[Collection("ThemeManager")]
public class TreeViewRenameCursorTests
{
    public TreeViewRenameCursorTests() => ThemeManager.Initialize();

    private static (TreeView Tree, TreeNode Node) TreeWithTwoNodes()
    {
        var tree = new TreeView { Width = 240, Height = 200 };
        var first = new TreeNode("first");
        var second = new TreeNode("second");
        tree.Nodes.Add(first);
        tree.Nodes.Add(second);
        tree.ArrangeOverride(new Rectangle(0, 0, 240, 200));
        return (tree, first);
    }

    [Fact]
    public void Cursor_OverRowWithNoRenameOpen_IsHand()
    {
        var (tree, _) = TreeWithTwoNodes();

        tree.OnMouseMove(60, 5);

        Assert.Equal(CursorType.Hand, tree.Cursor);
    }

    [Fact]
    public void Cursor_InsideOpenRenameEditor_IsIBeam()
    {
        var (tree, node) = TreeWithTwoNodes();
        tree.BeginRename(node);
        Assert.True(tree.IsRenaming);

        var rect = tree.RenameRectForTest(0)!.Value;
        tree.OnMouseMove(rect.X + rect.Width / 2, rect.Y + rect.Height / 2);

        Assert.Equal(CursorType.IBeam, tree.Cursor);
    }

    [Fact]
    public void Cursor_OnADifferentRowWhileRenaming_StaysHand()
    {
        var (tree, node) = TreeWithTwoNodes();
        tree.BeginRename(node);

        var rect = tree.RenameRectForTest(1)!.Value;
        tree.OnMouseMove(rect.X + rect.Width / 2, rect.Y + rect.Height / 2);

        Assert.Equal(CursorType.Hand, tree.Cursor);
    }

    [Fact]
    public void Cursor_AfterRenameCancelled_ReturnsToHand()
    {
        var (tree, node) = TreeWithTwoNodes();
        tree.BeginRename(node);
        var rect = tree.RenameRectForTest(0)!.Value;
        tree.OnMouseMove(rect.X + rect.Width / 2, rect.Y + rect.Height / 2);

        tree.CancelRename();
        tree.OnMouseMove(rect.X + rect.Width / 2, rect.Y + rect.Height / 2);

        Assert.Equal(CursorType.Hand, tree.Cursor);
    }
}
```

- [ ] **Step 2: Run the test to verify it fails**

```bash
dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~TreeViewRenameCursorTests" -v minimal
```

Expected: FAIL — `Cursor_InsideOpenRenameEditor_IsIBeam` reports `Expected: IBeam, Actual: Hand`.

- [ ] **Step 3: Add a helper that answers "is this point inside the open editor?"**

In `src/Darkraise.Win32UI/Controls/TreeView.Editing.cs`, add below `RenameRect` (after `:96`):

```csharp
    /// <summary>True when an editor is open and (x, y) falls inside it — the pointer is over a text
    /// field, not over the row beneath it.</summary>
    private bool IsInsideRenameEditor(int x, int y)
    {
        if (!_renaming || _renameNode is null)
            return false;
        int index = IndexOfFlat(_renameNode);
        if (index < 0 || RenameRect(index) is not { } rect)
            return false;
        return x >= rect.X && x < rect.X + rect.Width && y >= rect.Y && y < rect.Y + rect.Height;
    }
```

- [ ] **Step 4: Branch the cursor line**

In `src/Darkraise.Win32UI/Controls/TreeView.cs`, replace line 889:

```csharp
        Cursor = newHovered != -1 ? CursorType.Hand : CursorType.Arrow;
```

with:

```csharp
        Cursor =
            IsInsideRenameEditor(x, y) ? CursorType.IBeam
            : newHovered != -1 ? CursorType.Hand
            : CursorType.Arrow;
```

- [ ] **Step 5: Run the test to verify it passes**

```bash
dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~TreeViewRenameCursorTests" -v minimal
```

Expected: PASS, 4 tests.

- [ ] **Step 6: Run the full TreeView suite for regressions**

```bash
dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~TreeView" -v minimal
```

Expected: 0 failed.

- [ ] **Step 7: Format and commit**

```bash
csharpier .
git add src/Darkraise.Win32UI/Controls/TreeView.cs \
        src/Darkraise.Win32UI/Controls/TreeView.Editing.cs \
        tests/Darkraise.Tests/Win32UI/TreeViewRenameCursorTests.cs
git commit -m "fix(win32ui): show text cursor over TreeView rename editor"
```

---

## Phase 2 — Measure correctness

### Task 4: Slider stops compounding its reserve on every re-measure

`Control.ArrangeOverride` writes the arranged bounds into `_height`/`_width` (`Control.cs:1401-1402`), and `Height`/`Width` are plain accessors over those fields. `Slider.MeasureOverride` reads `Height > 0` and then *adds* its tooltip/ruler reserve (`Slider.cs:1097-1119`), so each re-measure adds another reserve. A theme switch re-measures the tree, which is why the Slider demo page grows on every light/dark toggle.

The framework's correct primitive is `HasExplicitHeight`/`HasExplicitWidth` (`Control.cs:251-254`), set only by the public setters and never by arrange.

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/Slider.cs:1093-1121`
- Test: `tests/Darkraise.Tests/Win32UI/SliderMeasureStabilityTests.cs` (create)

**Interfaces:**
- Consumes: `Control.HasExplicitWidth`, `Control.HasExplicitHeight`, `Control.Measure(Size)`, `Control.ArrangeOverride(Rectangle)`.
- Produces: no new API. Behaviour only.

- [ ] **Step 1: Write the failing test**

Create `tests/Darkraise.Tests/Win32UI/SliderMeasureStabilityTests.cs`:

```csharp
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Tests.Win32UI;

/// <summary>
/// MeasureOverride must not read back the size a previous arrange wrote into Width/Height and add
/// its reserve on top: that compounds one reserve per layout pass, which is what made the Slider
/// demo page grow taller on every theme switch.
/// </summary>
[Collection("ThemeManager")]
public class SliderMeasureStabilityTests
{
    public SliderMeasureStabilityTests() => ThemeManager.Initialize();

    /// <summary>Measure, arrange at the measured size, and measure again — the layout round-trip a
    /// theme switch performs.</summary>
    private static Size MeasureArrangeMeasure(Control control, Size available)
    {
        var first = control.Measure(available);
        control.ArrangeOverride(new Rectangle(0, 0, first.Width, first.Height));
        return control.Measure(available);
    }

    [Fact]
    public void Horizontal_WithTicks_HeightIsStableAcrossRepeatedLayoutPasses()
    {
        var slider = new Slider
        {
            Min = 0,
            Max = 100,
            Value = 40,
            Width = 320,
            ShowTicks = true,
        };
        var available = new Size(400, 400);

        var first = slider.Measure(available);
        slider.ArrangeOverride(new Rectangle(0, 0, first.Width, first.Height));

        for (int pass = 0; pass < 5; pass++)
            Assert.Equal(first.Height, MeasureArrangeMeasure(slider, available).Height);
    }

    [Fact]
    public void Horizontal_WithValueTooltip_HeightIsStableAcrossRepeatedLayoutPasses()
    {
        var slider = new Slider
        {
            Min = 0,
            Max = 100,
            Value = 40,
            Width = 320,
            ShowValueTooltip = true,
        };
        var available = new Size(400, 400);

        var first = slider.Measure(available);
        slider.ArrangeOverride(new Rectangle(0, 0, first.Width, first.Height));

        for (int pass = 0; pass < 5; pass++)
            Assert.Equal(first.Height, MeasureArrangeMeasure(slider, available).Height);
    }

    [Fact]
    public void Vertical_WithTicks_WidthIsStableAcrossRepeatedLayoutPasses()
    {
        var slider = new Slider
        {
            Min = 0,
            Max = 100,
            Value = 40,
            Orientation = Orientation.Vertical,
            Height = 200,
            ShowTicks = true,
        };
        var available = new Size(400, 400);

        var first = slider.Measure(available);
        slider.ArrangeOverride(new Rectangle(0, 0, first.Width, first.Height));

        for (int pass = 0; pass < 5; pass++)
            Assert.Equal(first.Width, MeasureArrangeMeasure(slider, available).Width);
    }

    [Fact]
    public void ExplicitHeight_IsStillHonouredAndStillGetsItsReserve()
    {
        var withReserve = new Slider
        {
            Min = 0,
            Max = 100,
            Width = 320,
            Height = 48,
            ShowTicks = true,
        };
        var withoutReserve = new Slider
        {
            Min = 0,
            Max = 100,
            Width = 320,
            Height = 48,
        };

        var a = withReserve.Measure(new Size(400, 400));
        var b = withoutReserve.Measure(new Size(400, 400));

        Assert.True(a.Height > b.Height); // the reserve is added on top of the explicit height
        Assert.Equal(48, b.Height);
    }
}
```

- [ ] **Step 2: Run the test to verify it fails**

```bash
dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~SliderMeasureStabilityTests" -v minimal
```

Expected: FAIL — the three stability tests report a height (or width) larger than `first` on the second pass, growing by one reserve each time.

- [ ] **Step 3: Use the explicit-size flags**

In `src/Darkraise.Win32UI/Controls/Slider.cs`, replace `MeasureOverride` (`:1093-1121`) with:

```csharp
    public override Size MeasureOverride(Size available)
    {
        if (Orientation == Orientation.Vertical)
        {
            var h =
                HasExplicitHeight ? Height
                : available.Height < int.MaxValue / 2 ? Math.Max(available.Height, MinLengthVertical)
                : DefaultLength;
            var w = HasExplicitWidth ? Width : Tokens.ControlHeight;
            if (ShowValueTooltip)
                w += VerticalTooltipReserve; // the bubble sits beside the thumb — cross axis is width here
            if (ShowTicks || ShowTickLabels)
                w += VerticalRulerReserve(h); // the ruler strip sits beside the rail too — cross axis is width here
            return new Size(w, h);
        }
        else
        {
            var w =
                HasExplicitWidth ? Width
                : available.Width < int.MaxValue / 2 ? Math.Max(available.Width, MinLengthHorizontal)
                : DefaultLength;
            var h = HasExplicitHeight ? Height : Tokens.ControlHeight;
            if (ShowValueTooltip)
                h += HorizontalTooltipReserve; // the bubble sits above the thumb — cross axis is height here
            if (ShowTicks || ShowTickLabels)
                h += HorizontalRulerReserve; // the ruler strip sits below the rail — cross axis is height here
            return new Size(w, h);
        }
    }
```

- [ ] **Step 4: Run the test to verify it passes**

```bash
dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~SliderMeasureStabilityTests" -v minimal
```

Expected: PASS, 4 tests.

- [ ] **Step 5: Run the Slider and range suites for regressions**

```bash
dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~Slider" -v minimal
```

Expected: 0 failed.

- [ ] **Step 6: Commit the fix before the sweep**

```bash
csharpier .
git add src/Darkraise.Win32UI/Controls/Slider.cs tests/Darkraise.Tests/Win32UI/SliderMeasureStabilityTests.cs
git commit -m "fix(win32ui): stop Slider compounding its measure reserve"
```

- [ ] **Step 7: Sweep for the same pattern elsewhere**

Find every `MeasureOverride` that reads a raw size and then adds to it:

```bash
grep -rn "Height > 0 ? Height\|Width > 0 ? Width" src/Darkraise.Win32UI/Controls/ src/Darkraise.Win32UI/Layout/
```

For each hit, open the file and decide:

- **Additive** (the read value has something added to it before being returned) → the same defect. Convert to `HasExplicitHeight`/`HasExplicitWidth` and add a stability test to `SliderMeasureStabilityTests.cs` shaped like Step 1's, named for that control.
- **Pass-through** (the value is returned unchanged, or only `Math.Max`'d against a floor) → **not** affected; no accumulation is possible. Leave it alone.

Record the verdict for every hit in the commit body. If the sweep finds no additive cases beyond `Slider`, say so explicitly rather than committing nothing.

- [ ] **Step 8: Run the full suite and commit the sweep**

```bash
dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj -v minimal 2>&1 | tail -5
dotnet build-server shutdown
```

Expected: 0 failed. Then:

```bash
csharpier .
git add -A src/Darkraise.Win32UI tests/Darkraise.Tests
git commit -m "fix(win32ui): audit measure reserves for size read-back"
```

If the sweep changed nothing, skip this commit and note the clean result in Task 4's report instead.

---

### Task 5: Field horizontal label centres against the input

Two coupled changes, both approved by the user.

**Measurement.** `Field.cs:274-287` aligns the label vertically inside `contentArea.Height` — Field's own padded box. A `Stretch`-aligned parent makes Field taller than an input that carries its own explicit `Height`, so `LabelAlign.Center` centres against the box rather than the input, and the label visually detaches. Same defect class as commit `369d654e` on the other axis, same remedy: measure against `Input.Height` when it has resolved, else fall back to `contentArea.Height`.

**Default.** `LabelAlign` defaults to `Start` (`:121`), which top-aligns for a multi-line input and looks wrong for the single-line inputs that dominate horizontal fields. The **horizontal** default becomes `Center`. Vertical orientation ignores `LabelAlign` entirely and is untouched.

`Start` keeps its current meaning and remains available.

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/Field.cs:121-139`, `:270-288`
- Modify: `docs/win32ui/design/text-input.md`
- Test: `tests/Darkraise.Tests/Win32UI/FieldHorizontalLabelAlignTests.cs` (create)

**Interfaces:**
- Consumes: `Field.Input`, `Field.Orientation`, `Field.LabelAlign`, `LabelAlign.{Start,Center}`.
- Produces: `internal int LabelVAlignForTest` and `internal float LabelBandHeightForTest` on `Field`, read only by tests — the paint call's `vAlign` argument and the height it was measured against.

- [ ] **Step 1: Write the failing test**

Create `tests/Darkraise.Tests/Win32UI/FieldHorizontalLabelAlignTests.cs`:

```csharp
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Tests.Win32UI;

/// <summary>
/// In Horizontal orientation the label must sit centred against the INPUT it labels, not against
/// Field's own content box — a stretched Field is taller than an input with its own explicit
/// Height, and centring against the box detaches the label from the control it names.
/// </summary>
[Collection("ThemeManager")]
public class FieldHorizontalLabelAlignTests
{
    public FieldHorizontalLabelAlignTests() => ThemeManager.Initialize();

    private static Field HorizontalField(int inputHeight, int fieldHeight)
    {
        var field = new Field
        {
            Orientation = Orientation.Horizontal,
            Label = "Display name",
            Input = new TextBox { Width = 200, Height = inputHeight },
            Width = 400,
            Height = fieldHeight,
        };
        field.ArrangeOverride(new Rectangle(0, 0, 400, fieldHeight));
        return field;
    }

    [Fact]
    public void Horizontal_DefaultLabelAlign_IsCenter()
    {
        var field = new Field { Orientation = Orientation.Horizontal, Label = "Name" };

        Assert.Equal(LabelAlign.Center, field.LabelAlign);
    }

    [Fact]
    public void Vertical_DefaultLabelAlign_IsUnchangedStart()
    {
        var field = new Field { Label = "Name" }; // Vertical is the default orientation

        Assert.Equal(LabelAlign.Start, field.LabelAlign);
    }

    [Fact]
    public void Horizontal_Center_MeasuresAgainstTheInputNotTheStretchedField()
    {
        var field = HorizontalField(inputHeight: 36, fieldHeight: 120);

        field.PaintForTest();

        Assert.Equal(1, field.LabelVAlignForTest);
        Assert.Equal(36f, field.LabelBandHeightForTest);
    }

    [Fact]
    public void Horizontal_Start_StillTopAlignsAgainstTheContentBox()
    {
        var field = HorizontalField(inputHeight: 36, fieldHeight: 120);
        field.LabelAlign = LabelAlign.Start;

        field.PaintForTest();

        Assert.Equal(0, field.LabelVAlignForTest);
    }

    [Fact]
    public void Horizontal_NoInput_FallsBackToTheContentBoxHeight()
    {
        var field = new Field
        {
            Orientation = Orientation.Horizontal,
            Label = "Name",
            Width = 400,
            Height = 120,
        };
        field.ArrangeOverride(new Rectangle(0, 0, 400, 120));

        field.PaintForTest();

        Assert.Equal(120f, field.LabelBandHeightForTest);
    }
}
```

- [ ] **Step 2: Run the test to verify it fails**

```bash
dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~FieldHorizontalLabelAlignTests" -v minimal
```

Expected: FAIL — compile error, because `LabelVAlignForTest`, `LabelBandHeightForTest`, and `PaintForTest` do not exist yet.

- [ ] **Step 3: Make the horizontal default Center**

In `src/Darkraise.Win32UI/Controls/Field.cs`, the `LabelAlign` backing field stays `Start`, but the `Orientation` setter promotes it when the consumer has not chosen one. Add a flag beside `_labelAlign` (`:121`):

```csharp
    private bool _labelAlignExplicit;
```

Change the `LabelAlign` setter (`:129-139`) to record the explicit choice:

```csharp
    public LabelAlign LabelAlign
    {
        get => _labelAlign;
        set
        {
            _labelAlignExplicit = true;
            if (_labelAlign == value)
                return;
            _labelAlign = value;
            Invalidate();
        }
    }
```

In the `Orientation` setter (`:88-99`), after `_orientation = value;` and before `UpdateReservedStrips();`, add:

```csharp
            // A horizontal field labels a single-line input far more often than a multi-line one, so
            // Center is the better default there; Start stays the Vertical default and stays available.
            if (!_labelAlignExplicit)
                _labelAlign = value == Orientation.Horizontal ? LabelAlign.Center : LabelAlign.Start;
```

- [ ] **Step 4: Measure the label band against the input**

In `OnPaintContent`'s horizontal branch (`:270-288`), replace the `ctx.DrawText(...)` call and the `vAlign` line with:

```csharp
                int vAlign = LabelAlign == LabelAlign.Center ? 1 : 0;
                // Center tracks the INPUT's arranged height, not Field's: a Stretch-aligned parent makes
                // Field taller than an input that carries its own explicit Height, and centring against
                // the box would detach the label from the control it names. Same rule the Vertical
                // branch applies on the other axis.
                float bandHeight = vAlign == 0 || Input is not { Height: > 0 } ? contentArea.Height : Input.Height;
                _labelVAlignForTest = vAlign;
                _labelBandHeightForTest = bandHeight;
                ctx.DrawText(
                    labelText,
                    Tokens.FontFamily,
                    Tokens.FontSizeSm,
                    fontStyle: 1,
                    Tokens.Foreground,
                    0,
                    contentArea.Y,
                    contentArea.X,
                    bandHeight,
                    hAlign: hAlign,
                    vAlign: vAlign
                );
```

- [ ] **Step 5: Add the test seams**

At the bottom of the `Field` class, before the closing brace:

```csharp
    private int _labelVAlignForTest;
    private float _labelBandHeightForTest;

    internal int LabelVAlignForTest => _labelVAlignForTest;

    internal float LabelBandHeightForTest => _labelBandHeightForTest;

    /// <summary>Drives one content paint through a headless context so tests can read what the label
    /// was aligned against without a live window.</summary>
    internal void PaintForTest()
    {
        var padding = Padding;
        var contentArea = new Rectangle(
            padding.Left,
            padding.Top,
            Math.Max(0, Width - padding.Horizontal),
            Math.Max(0, Height - padding.Vertical)
        );
        OnPaintContent(new NullDrawingContext(), contentArea);
    }
```

If a headless `IDrawingContext` stub already exists in the test assembly rather than the framework, use that instead and drop `NullDrawingContext` from this seam — check first:

```bash
grep -rn "class NullDrawingContext\|class RecordingDrawingContext\|: IDrawingContext" src/Darkraise.Win32UI/ tests/Darkraise.Tests/Win32UI/ | head
```

Prefer an existing stub over adding one. If none exists, add `NullDrawingContext` to the **test** assembly and have `PaintForTest` take an `IDrawingContext` parameter instead of constructing one — the framework must not ship a test-only type.

- [ ] **Step 6: Run the test to verify it passes**

```bash
dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~FieldHorizontalLabelAlignTests" -v minimal
```

Expected: PASS, 5 tests.

- [ ] **Step 7: Re-check every horizontal Field in demos and showcases**

The default flip is a behaviour change for existing consumers. Find them:

```bash
grep -rn "Orientation.Horizontal" --include=*.cs samples/ | grep -B2 -A2 -i field
grep -rn "Orientation = Orientation.Horizontal" -A 4 samples/Darkraise.Win32UIDemo/Demos/TextInputDemos.cs
```

For each horizontal `Field`, decide whether the new centred default is right. Where a demo set `LabelAlign = LabelAlign.Center` **only** to work around the old default, delete that now-redundant line. Where a demo deliberately shows `Start` (e.g. a multi-line input), leave it. `TextInputDemos.cs:1850-1854` carries the comment "LabelAlign.Center reads best against single-line inputs" — that demo becomes redundant with the default, so convert it into an explicit `Start` example instead of deleting the row, so the page still shows both alignments.

- [ ] **Step 8: Run the full suite**

```bash
dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj -v minimal 2>&1 | tail -5
dotnet build-server shutdown
```

Expected: 0 failed.

- [ ] **Step 9: Amend the design doc**

In `docs/win32ui/design/text-input.md`, find the Field section and record that in Horizontal orientation the label defaults to `LabelAlign.Center`, vertically centred against the input's arranged height; `Start` remains available and is the right choice for a multi-line input. Vertical orientation is unchanged.

- [ ] **Step 10: Format and commit**

```bash
csharpier .
git add src/Darkraise.Win32UI/Controls/Field.cs \
        tests/Darkraise.Tests/Win32UI/FieldHorizontalLabelAlignTests.cs \
        docs/win32ui/design/text-input.md samples/
git commit -m "fix(win32ui): centre horizontal Field label on its input" -m "Reverses text-input.md's Start default for Orientation.Horizontal: the
horizontal default is now LabelAlign.Center, measured against the input's
arranged height rather than Field's own content box."
```

---

### Task 6: Investigate and fix the AdornedInput suffix-button flicker

**This task is gated.** The cause is *not* known. `AdornedInput` is a `Panel` with a `DockLayout` where the inner `TextBox` is the `Fill` child and the suffix docks `Right` (`AdornedInput.cs:29-37`, `:102-131`); it declares no `MeasureOverride` of its own. The suspicion is a measure/arrange oscillation between the intrinsically-sized suffix `Button` and the `Fill` field as the container width changes, possibly compounded by `ApplyAffixInset` mutating `Padding` and calling `RequestHostLayout` (`:141-145`, `:192-198`). **Do not write a fix before Step 3 identifies the cause.**

**REQUIRED SUB-SKILL:** use `superpowers:systematic-debugging` for Steps 1-3.

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/AdornedInput.cs` (probable — confirm in Step 3)
- Test: `tests/Darkraise.Tests/Win32UI/AdornedInputResizeStabilityTests.cs` (create)

**Interfaces:**
- Consumes: `AdornedInput.Suffix`, `AdornedInput.InputBox` (`internal`, `:42`), `Control.Measure(Size)`, `Control.ArrangeOverride(Rectangle)`.
- Produces: determined by the investigation.

- [ ] **Step 1: Reproduce it headlessly**

Write a probe that mimics what toggling a dock pane does — repeatedly arrange the same `AdornedInput` at shrinking then growing widths, recording the inner field's arranged width and the control's measured size at every step:

```csharp
var input = new AdornedInput { Width = 280 };
input.Suffix = new Button { Text = "Copy", Width = 64, Height = 28 };
for (int w = 280; w >= 120; w -= 10)
{
    var measured = input.Measure(new Size(w, 40));
    input.ArrangeOverride(new Rectangle(0, 0, w, measured.Height));
    // record: w, measured.Width, measured.Height, input.InputBox.Width, input.Padding
}
```

A stable control produces a monotonic inner width and a constant height. Look for a width or height that oscillates between two values at a fixed container width, or that differs between two successive measures at the *same* width — that is the flicker.

- [ ] **Step 2: If Step 1 does not reproduce, widen the probe**

In order, until it reproduces: run the same loop inside a `Field` wrapper (the demo at `TextInputDemos.cs:382-398` uses `field.Suffix(...)`); add `ShowClearButton = true` on the inner box (`TextBox.cs:410`, whose `ClearButtonVisible` at `:447` is text-dependent and therefore changes width as the user types); toggle the theme between passes to force `OnThemeChanged` → `ApplyAffixInset` → `RequestHostLayout` (`:192-198`).

If none of these reproduce, **stop and report** with exactly what was ruled out. Do not invent a fix for a defect you cannot observe. The item is escalated to the user with the probe attached.

- [ ] **Step 3: Name the root cause in one sentence**

Write it down before touching any source file. It must name a file and line and explain the mechanism, in the shape of the Slider finding in Task 4 ("`X` reads `Y`, which `Z` has already written, so each pass adds ..."). If you cannot write that sentence, you have not found the cause — return to Step 1.

- [ ] **Step 4: Write the failing regression test**

Create `tests/Darkraise.Tests/Win32UI/AdornedInputResizeStabilityTests.cs` encoding the reproduction from Step 1 as an assertion, with a class-level `<summary>` naming the root cause from Step 3. Use `[Collection("ThemeManager")]` and `ThemeManager.Initialize()` in the constructor, matching every other Win32UI test.

- [ ] **Step 5: Run it to verify it fails**

```bash
dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~AdornedInputResizeStabilityTests" -v minimal
```

Expected: FAIL, for the reason named in Step 3.

- [ ] **Step 6: Apply the minimal fix**

Fix only the mechanism named in Step 3. Do not restructure `AdornedInput`'s layout, and do not "improve" `DockLayout` while you are here.

- [ ] **Step 7: Run the test to verify it passes**

```bash
dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~AdornedInput|FullyQualifiedName~TextBox|FullyQualifiedName~NumberInput" -v minimal
```

Expected: 0 failed. `NumberInput` is included because `AdornedInput` generalizes it (`AdornedInput.cs:12`).

- [ ] **Step 8: Run the full suite, format, commit**

```bash
dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj -v minimal 2>&1 | tail -5
dotnet build-server shutdown
csharpier .
git add src/Darkraise.Win32UI tests/Darkraise.Tests/Win32UI/AdornedInputResizeStabilityTests.cs
git commit -m "fix(win32ui): stabilise AdornedInput layout on resize"
```

The commit body must state the root cause sentence from Step 3.

---

## Phase 3 — WindowDialog footer parity

### Task 7: WindowDialog footer adopts ModalDialog's geometry

Two reported symptoms, one cause. `WindowDialog` docks a `Divider` **control** into `_root` (`:281-286`), and `_root` carries `ContentPad` horizontal padding (`:105`), so the hairline is inset 16px on each side and can never reach the dialog edge. Separately, `FooterTopGap` (`:74`) leaves 14px above the buttons and nothing between the body and the line.

`ModalDialog` — the base of `Dialog` and `AlertDialog`, which the user cites as correct — paints its hairline across the full card (`ModalDialog.cs:511-517`) and reserves a fixed 60px band with the footer inset 12px top and bottom (`:38`, `:550`).

**Approach:** rather than hand-painting in `WindowDialog` (which would need absolute coordinate maths against `_root`'s offset), move the horizontal padding **off** `_root` and onto the body and footer individually, then give the footer band a top border. `Control.BorderThickness` and `Control.BorderColor` are universal knobs (`Panel.cs:95-96`), and `FileBrowserView.cs:551` already uses exactly this pattern for a single-edge hairline. The band is still a `_root` child, so `MeasureDialog`'s sum-of-children logic (`:554-556`) keeps working unchanged.

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/WindowDialog.cs:74`, `:105`, `:274-290`, `:356-385`
- Modify: `docs/win32ui/design/modals.md:348-350`
- Test: `tests/Darkraise.Tests/Win32UI/WindowDialogFooterTests.cs` (create)

**Interfaces:**
- Consumes: `WindowDialog.ContentRoot` (`internal`, `:252` — "Body + footer host. Exposed for headless layout/footer tests."), `WindowDialog.ShowFooterDivider` (`:164`), `WindowDialog.Buttons`, `WindowDialog.Footer`, `Control.BorderThickness`, `Control.BorderColor`.
- Produces: `internal Panel? FooterBandForTest` on `WindowDialog`, read only by tests.

- [ ] **Step 1: Write the failing test**

Create `tests/Darkraise.Tests/Win32UI/WindowDialogFooterTests.cs`:

```csharp
using System.Linq;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Dialogs;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Tests.Win32UI;

/// <summary>
/// The footer hairline must span the dialog edge to edge, exactly as ModalDialog's does — a
/// Divider docked inside _root's ContentPad is inset by that padding and cannot. The band's
/// rhythm (air above the line, air below it before the buttons) matches ModalDialog's too.
/// </summary>
[Collection("ThemeManager")]
public class WindowDialogFooterTests
{
    public WindowDialogFooterTests() => ThemeManager.Initialize();

    private static WindowDialog PresetDialog() =>
        new()
        {
            Title = "Confirm",
            Message = "Save your changes?",
            Buttons = DialogButtons.OKCancel,
        };

    [Fact]
    public void Root_NoLongerCarriesHorizontalPadding()
    {
        var dialog = PresetDialog();

        Assert.Equal(0, dialog.ContentRoot.Padding.Left);
        Assert.Equal(0, dialog.ContentRoot.Padding.Right);
    }

    [Fact]
    public void FooterBand_SpansFullWidthWithNoHorizontalInset()
    {
        var dialog = PresetDialog();

        var band = dialog.FooterBandForTest;

        Assert.NotNull(band);
        Assert.Equal(0, band!.Margin.Left);
        Assert.Equal(0, band.Margin.Right);
    }

    [Fact]
    public void FooterBand_CarriesATopHairlineOnly()
    {
        var dialog = PresetDialog();

        var bt = dialog.FooterBandForTest!.BorderThickness;

        Assert.NotNull(bt);
        Assert.Equal(1f, bt!.Value.Top);
        Assert.Equal(0f, bt.Value.Left);
        Assert.Equal(0f, bt.Value.Right);
        Assert.Equal(0f, bt.Value.Bottom);
    }

    [Fact]
    public void FooterBand_HasSymmetricAirAroundTheButtons()
    {
        var dialog = PresetDialog();

        var padding = dialog.FooterBandForTest!.Padding;

        Assert.Equal(12, padding.Top);
        Assert.Equal(12, padding.Bottom);
    }

    [Fact]
    public void NoDivider_ControlRemainsInTheTree()
    {
        var dialog = PresetDialog();

        Assert.DoesNotContain(dialog.ContentRoot.Children, c => c is Divider);
    }

    [Fact]
    public void ShowFooterDividerFalse_DropsTheHairlineButKeepsTheBand()
    {
        var dialog = PresetDialog();
        dialog.ShowFooterDivider = false;

        var band = dialog.FooterBandForTest;

        Assert.NotNull(band);
        Assert.True(band!.BorderThickness is null || band.BorderThickness.Value.Top == 0f);
    }

    [Fact]
    public void NoFooter_MeansNoBandAndNoHairline()
    {
        var dialog = new WindowDialog { Title = "Bare", Message = "No buttons." };

        Assert.Null(dialog.FooterBandForTest);
    }
}
```

Before running, confirm the exact name and type of the root seam and of `Padding`/`Margin`:

```bash
grep -n "ContentRoot\|internal Panel" src/Darkraise.Win32UI/Controls/WindowDialog.cs
grep -n "public Padding Padding\|public Margin Margin\|BorderThickness? BorderThickness" src/Darkraise.Win32UI/Controls/Control.cs
```

Adjust the assertions to the real member names if they differ — do **not** add new members to `Control` to satisfy this test.

- [ ] **Step 2: Run the test to verify it fails**

```bash
dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~WindowDialogFooterTests" -v minimal
```

Expected: FAIL — compile error on `FooterBandForTest`, plus `Root_NoLongerCarriesHorizontalPadding` and `NoDivider_ControlRemainsInTheTree` failing on the current structure.

- [ ] **Step 3: Move the horizontal padding off the root**

In `src/Darkraise.Win32UI/Controls/WindowDialog.cs`, replace the constructor line at `:105`:

```csharp
        _root.Padding = new Padding(ContentPad, ContentPad);
```

with:

```csharp
        // Horizontal padding moves onto the body and the footer band individually so the footer's
        // hairline can bleed to the dialog edge; a padded root would inset it by ContentPad.
        _root.Padding = new Padding(0, ContentPad, 0, 0);
```

- [ ] **Step 4: Replace the divider with a footer band**

Replace the constants block at `:69-74` (`FooterTopGap` and its `[ThemeExempt]`) with:

```csharp
    [ThemeExempt(
        "structural zeros — the band spans the dialog edge to edge so its sides reserve nothing; the 12px "
            + "top/bottom air is ModalDialog's footer rhythm (ModalDialog.cs:550), matched here for parity and "
            + "unnamed by modals.md"
    )]
    private const int FooterBandAir = 12;
```

In `BuildContent` (`:274-290`), replace the footer/divider block:

```csharp
        var dock = (DockLayout)_root.Layout!;
        var footer = Footer ?? BuildPresetFooter();
        _footerBand = null;
        if (footer is not null)
        {
            // The band spans the dialog edge to edge and owns BOTH the hairline and the footer's own
            // horizontal inset, so the line reaches the frame while the buttons stay inset like the body.
            var band = new Panel
            {
                Padding = new Padding(ContentPad, FooterBandAir, ContentPad, FooterBandAir),
                Layout = new DockLayout(),
            };
            if (ShowFooterDivider)
            {
                band.BorderThickness = new BorderThickness(0, 1, 0, 0);
                band.BorderColor = Tokens.BorderSubtle;
            }
            ((DockLayout)band.Layout!).SetDockPosition(footer, DockPosition.Fill);
            band.Add(footer);
            _footerBand = band;

            dock.SetDockPosition(band, DockPosition.Bottom);
            _root.Add(band);
        }
        var body = BuildBody();
        var bodyHost = new Panel { Padding = new Padding(ContentPad, 0, ContentPad, ContentPad), Layout = new DockLayout() };
        ((DockLayout)bodyHost.Layout!).SetDockPosition(body, DockPosition.Fill);
        bodyHost.Add(body);
        dock.SetDockPosition(bodyHost, DockPosition.Fill);
        _root.Add(bodyHost);
```

Add the field beside `_footer` (`:144`):

```csharp
    private Panel? _footerBand;
```

and the seam beside `ContentRoot` (`:252`):

```csharp
    internal Panel? FooterBandForTest => _footerBand;
```

Finally, in `BuildPresetFooter` (`:383`) delete the now-obsolete line, since the band owns the spacing:

```csharp
        row.Padding = FooterTopGap; // gap above the buttons; horizontal padding from _root
```

- [ ] **Step 5: Reconcile detach-on-rebuild**

`BuildContent` detaches `_root`'s children so a caller-supplied `Content`/`Footer` is never disposed (`:261-263`). The band and body host are now framework-owned wrappers *around* those caller objects, so the caller's controls must be detached from the wrappers before the wrappers are dropped. Add, immediately before the existing detach loop:

```csharp
        if (_footerBand is { } oldBand && Footer is { } keep && oldBand.Children.Contains(keep))
            oldBand.Detach(keep);
```

Verify the equivalent is not needed for `Content` by reading `BuildBody` (`:306-354`): it returns `Content` directly when set, so the same guard applies to the body host. Add it symmetrically, using whatever field holds the previous body host.

- [ ] **Step 6: Run the test to verify it passes**

```bash
dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~WindowDialogFooterTests" -v minimal
```

Expected: PASS, 7 tests.

- [ ] **Step 7: Run every dialog suite for regressions**

```bash
dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj \
  --filter "FullyQualifiedName~WindowDialog|FullyQualifiedName~ModalDialog|FullyQualifiedName~AlertDialog|FullyQualifiedName~Dialog|FullyQualifiedName~FileBrowser" -v minimal
```

Expected: 0 failed. `MeasureDialog` sums `_root.Children` heights, so any test asserting a dialog's computed height may shift by the difference between the old `14px` gap and the new `12 + 12` band — if one fails, confirm the new number matches `ModalDialog`'s rhythm before updating the expectation.

- [ ] **Step 8: Amend the design doc**

In `docs/win32ui/design/modals.md:348-350`, replace the description of the WindowDialog footer divider. It currently says a `Border` hairline divider "sits between the body and the footer". Record that the hairline spans the dialog edge to edge (it is the top border of a full-width footer band, not an inset child divider), and that the band carries 12px of air above and below the buttons, matching `ModalDialog`'s footer rhythm so all three dialog types read identically below the body.

- [ ] **Step 9: Format and commit**

```bash
csharpier .
git add src/Darkraise.Win32UI/Controls/WindowDialog.cs \
        tests/Darkraise.Tests/Win32UI/WindowDialogFooterTests.cs \
        docs/win32ui/design/modals.md
git commit -m "fix(win32ui): bleed WindowDialog footer hairline full width" -m "Reverses modals.md:348's inset-divider description: the hairline is now the
top border of a full-width footer band rather than a Divider docked inside
_root's ContentPad, and the band adopts ModalDialog's 12px symmetric air."
```

---

## Phase 4 — DataGrid editors

### Task 8: DataGrid Number cell shows its stepper

The cell editor already hosts a real `NumberInput`; only the stepper is suppressed (`DataGrid.Editing.cs:446-455`). This **reverses a standing rule** in `data.md:36` ("number (with stepper hidden — arrow keys step)"), which is rewritten in the same commit per the user's decision.

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/DataGrid.Editing.cs:448`
- Modify: `docs/win32ui/design/data.md:36`
- Test: `tests/Darkraise.Tests/Win32UI/DataGridNumberEditorStepperTests.cs` (create)

**Interfaces:**
- Consumes: `DataGrid.NumberEditorForTest` (`internal`, `DataGrid.Editing.cs:1091`), `DataGridColumn.Number<T>(...)` (`DataGridColumn.cs:252`), `NumberInput.ShowStepper`.
- Produces: no new API. Behaviour only.

- [ ] **Step 1: Find the existing begin-edit test seam**

```bash
grep -n "ForTest" src/Darkraise.Win32UI/Controls/DataGrid.Editing.cs
```

Note the seam that opens an edit session headlessly (there is one — Round 2 tested this path). Use it in Step 2 rather than inventing a new one.

- [ ] **Step 2: Write the failing test**

Create `tests/Darkraise.Tests/Win32UI/DataGridNumberEditorStepperTests.cs`. Use the seam found in Step 1 to open the Number cell's editor, then assert:

```csharp
[Fact]
public void NumberEditor_ShowsItsStepper()
{
    var grid = EditableGrid();
    BeginNumberEdit(grid); // via the seam from Step 1

    var editor = grid.NumberEditorForTest;

    Assert.NotNull(editor);
    Assert.True(editor!.ShowStepper);
}

[Fact]
public void NumberEditor_StillCarriesTheColumnsRangeAndStep()
{
    var grid = EditableGrid();
    BeginNumberEdit(grid);

    var editor = grid.NumberEditorForTest!;

    Assert.Equal(1.0, editor.Step1);
    Assert.Equal(0d, editor.Min);
    Assert.Equal(120d, editor.Max);
}
```

with the fixture:

```csharp
private sealed class Row
{
    public string Name { get; set; } = "";
    public double Age { get; set; }
}

private static DataGrid EditableGrid()
{
    var grid = new DataGrid { Width = 400, Height = 200 };
    grid.Columns.Add(DataGridColumn.Text<Row>("Name", r => r.Name, (r, v) => r.Name = v));
    grid.Columns.Add(DataGridColumn.Number<Row>("Age", r => r.Age, (r, v) => r.Age = v, decimals: 0, min: 0, max: 120));
    grid.ItemsSource = new List<Row> { new() { Name = "Ada", Age = 36 } };
    grid.ArrangeOverride(new Rectangle(0, 0, 400, 200));
    return grid;
}
```

Confirm `NumberInput.Min`/`Max` are `double?` before asserting — if so, compare against `(double?)0d`.

- [ ] **Step 3: Run the test to verify it fails**

```bash
dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~DataGridNumberEditorStepperTests" -v minimal
```

Expected: FAIL — `NumberEditor_ShowsItsStepper` reports `Assert.True() Failure` (the stepper is hidden).

- [ ] **Step 4: Show the stepper**

In `src/Darkraise.Win32UI/Controls/DataGrid.Editing.cs:448`, change:

```csharp
            ShowStepper = false, // data.md: stepper hidden in the dense cell — arrow keys step
```

to:

```csharp
            ShowStepper = true, // data.md: the stepper is visible so the cell reads as a number field
```

Also update the method's XML doc at `:429-430`, which currently states "stepper hidden — Up/Down arrow keys step (the control's own key handling ...)". Keep the arrow-key sentence; drop the "stepper hidden" clause.

- [ ] **Step 5: Run the test to verify it passes**

```bash
dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~DataGridNumberEditorStepperTests" -v minimal
```

Expected: PASS, 2 tests.

- [ ] **Step 6: Check the stepper fits a compact row**

The stepper now consumes horizontal space inside the cell rect. Verify the editor still lays out at the narrowest realistic cell:

```csharp
[Fact]
public void NumberEditor_FitsACompactRow()
{
    // arrange a grid whose number column is at its minimum width, open the editor,
    // and assert the inner field still has a positive arranged width
}
```

Add this to the same test file. If the inner field collapses to zero width, **stop and report** — the user's decision assumed the stepper fits, and a clipped stepper is worse than a hidden one. Do not silently revert to `false`.

- [ ] **Step 7: Rewrite the design rule**

In `docs/win32ui/design/data.md:36`, change:

```
number (with stepper hidden — arrow keys step)
```

to state that a number cell shows the `NumberInput`'s stepper, and that Up/Down arrow keys step as well. Keep the surrounding sentence about the editor filling the cell rect and drawing its own themed rounded box.

- [ ] **Step 8: Run the DataGrid suite, format, commit**

```bash
dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~DataGrid" -v minimal
csharpier .
git add src/Darkraise.Win32UI/Controls/DataGrid.Editing.cs \
        tests/Darkraise.Tests/Win32UI/DataGridNumberEditorStepperTests.cs \
        docs/win32ui/design/data.md
git commit -m "feat(win32ui): show the stepper in DataGrid number cells" -m "Reverses data.md:36's 'stepper hidden — arrow keys step' rule for the
DataGrid inline number editor. Arrow-key stepping is unchanged; the stepper
is now visible so the cell reads unmistakably as a number field."
```

---

### Task 9: Investigate and fix DataGrid combo/date edits not reflecting

**This task is gated.** Both commit paths read correct statically: `CommitComboSelection` (`DataGrid.Editing.cs:724-761`) and `CommitDate` (`:890-924`) each call `TryWriteCell` — which invokes `column.SetValue` (`:678`) — *before* closing their popover, and both close paths call `Invalidate()` (`:781`, `:945`). The paint path reads live through `ValueGetter` with no caching (`DataGrid.cs:717-719`), and the demo row type is a mutable class (`DataDemos.cs:45-53`).

So the defect is **not** where it appears to be. Consider the paint path and popover teardown ordering, not only the commit.

**REQUIRED SUB-SKILL:** use `superpowers:systematic-debugging` for Steps 1-3.

**Files:**
- Modify: determined by the investigation
- Test: `tests/Darkraise.Tests/Win32UI/DataGridOverlayEditorCommitTests.cs` (create)

**Interfaces:**
- Consumes: `DataGrid.IsComboOpenForTest` (`:1117`), `DataGrid.IsDateOpenForTest` (`:1125`), `DataGridColumn.Combo<T,TOpt>` (`DataGridColumn.cs:374`), `DataGridColumn.Date<T>` (`:289`), `DataGrid.CellEdited`.
- Produces: determined by the investigation.

- [ ] **Step 1: Assert on the model first, then on the paint**

Two separate questions, and conflating them is why this looks contradictory. Write both:

```csharp
[Fact]
public void Combo_Commit_WritesThroughToTheRow()
{
    var rows = new List<Row> { new() { Role = "Viewer" } };
    var grid = ComboGrid(rows);
    OpenComboEditor(grid, row: 0, col: 0);   // via the seams

    CommitComboOption(grid, index: 0);       // "Admin"

    Assert.Equal("Admin", rows[0].Role);     // model
}

[Fact]
public void Combo_Commit_IsVisibleToTheCellPaintPath()
{
    var rows = new List<Row> { new() { Role = "Viewer" } };
    var grid = ComboGrid(rows);
    OpenComboEditor(grid, row: 0, col: 0);

    CommitComboOption(grid, index: 0);

    Assert.Equal("Admin", grid.Columns[0].ValueGetter!(rows[0]));  // what paint reads
}
```

Then the same pair for the date column. **Which of these fails tells you where the defect is.** If both pass, the model and the paint source are both correct and the defect is in invalidation or in the popover's teardown — go to Step 2.

Find the real seam names first:

```bash
grep -n "ForTest" src/Darkraise.Win32UI/Controls/DataGrid.Editing.cs
```

If no seam exists to open the combo/date editor or commit a selection headlessly, add a minimal one (`internal void OpenComboEditorForTest(int row, int col)`, `internal void CommitComboSelectionForTest(int index)`) beside the existing seams, following their naming.

- [ ] **Step 2: If Step 1 passes throughout, drive a real repaint**

The remaining candidates are invalidation and teardown ordering. Check, in order: whether `Invalidate()` on the grid actually reaches the paint pass while a popover is closing; whether `CloseComboPopover` setting `_comboRow = _comboCol = -1` (`:773`) before the grid repaints leaves a stale editing overlay drawn over the cell; and whether `Popover.IsOpen = false` (`:778`) synchronously tears down in a way that re-enters the grid.

- [ ] **Step 3: Name the root cause in one sentence**

File, line, mechanism — same bar as Task 6 Step 3. If you cannot write it, **stop and report** with everything ruled out, and escalate to the user. Do not guess.

- [ ] **Step 4: Write the failing regression test**

Create `tests/Darkraise.Tests/Win32UI/DataGridOverlayEditorCommitTests.cs` with the assertion pair from Step 1 plus whatever Step 2 revealed, and a class-level `<summary>` naming the root cause. `[Collection("ThemeManager")]`, `ThemeManager.Initialize()` in the constructor.

- [ ] **Step 5: Run it to verify it fails**

```bash
dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~DataGridOverlayEditorCommitTests" -v minimal
```

Expected: FAIL, for the reason named in Step 3.

- [ ] **Step 6: Apply the minimal fix, then verify**

```bash
dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~DataGrid" -v minimal
```

Expected: 0 failed.

- [ ] **Step 7: Run the full suite, format, commit**

```bash
dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj -v minimal 2>&1 | tail -5
dotnet build-server shutdown
csharpier .
git add src/Darkraise.Win32UI tests/Darkraise.Tests/Win32UI/DataGridOverlayEditorCommitTests.cs
git commit -m "fix(win32ui): reflect DataGrid combo and date edits in the cell"
```

The commit body must state the root cause sentence from Step 3.

---

## Phase 5 — File dialog

### Task 10: ListBox raises context menus for rows and empty space

The seam Tasks 12 and 13 build on. `Control.ContextMenu` exists as a property with right-click handling explicitly left per-control (`Control.cs:182-185`). `TreeView.ContextMenu.cs` and `DataGrid.ContextMenu.cs` are the precedents: a `Func<..., ContextMenu?>` hook, a build-always/show-when-hosted method, and a `*ForTest` seam.

**Files:**
- Create: `src/Darkraise.Win32UI/Controls/ListBox.ContextMenu.cs`
- Modify: `src/Darkraise.Win32UI/Controls/ListBox.cs` (declare `partial`; route right-click in `OnMouseDown`)
- Test: `tests/Darkraise.Tests/Win32UI/ListBoxContextMenuTests.cs` (create)

**Interfaces:**
- Consumes: `ListBox.ItemIndexAt(int y)` (private, `:992`, returns `-1` outside the item set), `ContextMenu.Show(IntPtr, int, int, Control?)` (`ContextMenu.cs:17`), `NativeMethods.GetCursorPos`.
- Produces:
  - `public Func<int, ContextMenu?>? ItemContextMenu { get; set; }` — invoked with the row index under the cursor.
  - `public Func<ContextMenu?>? EmptyAreaContextMenu { get; set; }` — invoked when the right-click misses every row.
  - `public event Action<int>? ItemRightClicked` — row index, or `-1` for empty space.
  - `internal int LastContextIndexForTest { get; }`
  - `internal void ShowContextMenuForTest(int index)`

- [ ] **Step 1: Write the failing test**

Create `tests/Darkraise.Tests/Win32UI/ListBoxContextMenuTests.cs`:

```csharp
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Tests.Win32UI;

/// <summary>
/// Right-click routes to one of two hooks depending on what is under the cursor: a row index for
/// ItemContextMenu, or nothing for EmptyAreaContextMenu. Menus are BUILT headlessly (so handlers
/// and tests observe them) and only SHOWN when a host window exists — mirrors TreeView/DataGrid.
/// </summary>
[Collection("ThemeManager")]
public class ListBoxContextMenuTests
{
    public ListBoxContextMenuTests() => ThemeManager.Initialize();

    private static ListBox TwoRowList()
    {
        var list = new ListBox { Width = 200, Height = 300 };
        list.Items.Add("alpha");
        list.Items.Add("beta");
        list.ArrangeOverride(new Rectangle(0, 0, 200, 300));
        return list;
    }

    private static ContextMenu MenuWith(string text)
    {
        var menu = new ContextMenu();
        menu.Items.Add(new MenuItem { Text = text, Command = new Darkraise.Mvvm.RelayCommand(() => { }) });
        return menu;
    }

    [Fact]
    public void RightClickOnARow_InvokesItemHookWithThatIndex()
    {
        var list = TwoRowList();
        int? seen = null;
        list.ItemContextMenu = i =>
        {
            seen = i;
            return MenuWith("Rename");
        };

        list.OnMouseDown(MouseButton.Right, 20, 6);

        Assert.Equal(0, seen);
        Assert.Equal(0, list.LastContextIndexForTest);
    }

    [Fact]
    public void RightClickOnEmptySpace_InvokesEmptyAreaHook()
    {
        var list = TwoRowList();
        bool emptyHookCalled = false;
        bool itemHookCalled = false;
        list.ItemContextMenu = _ =>
        {
            itemHookCalled = true;
            return null;
        };
        list.EmptyAreaContextMenu = () =>
        {
            emptyHookCalled = true;
            return MenuWith("New folder");
        };

        list.OnMouseDown(MouseButton.Right, 20, 280);

        Assert.True(emptyHookCalled);
        Assert.False(itemHookCalled);
        Assert.Equal(-1, list.LastContextIndexForTest);
    }

    [Fact]
    public void RightClick_RaisesItemRightClickedWithTheIndex()
    {
        var list = TwoRowList();
        var seen = new List<int>();
        list.ItemRightClicked += seen.Add;

        list.OnMouseDown(MouseButton.Right, 20, 6);
        list.OnMouseDown(MouseButton.Right, 20, 280);

        Assert.Equal([0, -1], seen);
    }

    [Fact]
    public void RightClick_WithNoHooksAttached_DoesNotThrow()
    {
        var list = TwoRowList();

        list.OnMouseDown(MouseButton.Right, 20, 6);
        list.OnMouseDown(MouseButton.Right, 20, 280);
    }

    [Fact]
    public void LeftClick_DoesNotRouteToTheContextHooks()
    {
        var list = TwoRowList();
        bool called = false;
        list.ItemContextMenu = _ =>
        {
            called = true;
            return null;
        };

        list.OnMouseDown(MouseButton.Left, 20, 6);

        Assert.False(called);
    }
}
```

- [ ] **Step 2: Run the test to verify it fails**

```bash
dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~ListBoxContextMenuTests" -v minimal
```

Expected: FAIL — compile error, none of the hooks exist.

- [ ] **Step 3: Make ListBox partial**

In `src/Darkraise.Win32UI/Controls/ListBox.cs`, change the class declaration:

```csharp
public partial class ListBox : Control, IScrollable, IFrameTickable
```

- [ ] **Step 4: Create the context-menu partial**

Create `src/Darkraise.Win32UI/Controls/ListBox.ContextMenu.cs`:

```csharp
namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Core;

public partial class ListBox
{
    /// <summary>
    /// Attach a context menu to rows. Invoked on right-click with the row index under the cursor;
    /// return a <see cref="ContextMenu"/> to show at the cursor, or null for none. Mirrors
    /// <see cref="TreeView.NodeContextMenu"/>.
    /// </summary>
    public Func<int, ContextMenu?>? ItemContextMenu { get; set; }

    /// <summary>
    /// Attach a context menu to the empty area below the last row. Invoked on right-click when the
    /// click lands on no row; return a <see cref="ContextMenu"/> to show at the cursor, or null.
    /// </summary>
    public Func<ContextMenu?>? EmptyAreaContextMenu { get; set; }

    /// <summary>Raised on right-click with the row index under the cursor, or -1 for empty space.</summary>
    public event Action<int>? ItemRightClicked;

    private int _lastContextIndex = -1;

    internal int LastContextIndexForTest => _lastContextIndex;

    /// <summary>Builds (always, so tests/handlers observe it) and, when hosted, shows the menu.</summary>
    private void ShowContextMenu(int index)
    {
        _lastContextIndex = index;
        ItemRightClicked?.Invoke(index);

        var menu = index >= 0 ? ItemContextMenu?.Invoke(index) : EmptyAreaContextMenu?.Invoke();
        if (menu is { Items.Count: > 0 } && (OwnerWindow ?? FindOwnerWindow())?.Handle is { } host && host != IntPtr.Zero)
        {
            NativeMethods.GetCursorPos(out var pt);
            menu.Show(host, pt.X, pt.Y, this);
        }
    }

    internal void ShowContextMenuForTest(int index) => ShowContextMenu(index);
}
```

- [ ] **Step 5: Route the right-click**

In `ListBox.OnMouseDown`, add a right-button branch as the first thing after `base.OnMouseDown(button, x, y);`:

```csharp
        if (button == MouseButton.Right)
        {
            int contextIndex = ItemIndexAt(y);
            if (contextIndex >= 0)
            {
                // A right-click targets what it lands on, exactly like Explorer: an unselected row
                // becomes the selection so the menu's verbs act on what the user pointed at.
                if (!_selectedIndices.Contains(contextIndex))
                {
                    ClearMultiSelection();
                    SelectedIndex = contextIndex;
                    if (SelectionMode == ListSelectionMode.Multiple)
                        _selectedIndices.Add(contextIndex);
                }
            }
            ShowContextMenu(contextIndex);
            return;
        }
```

Confirm the selection-mode enum's real name and the multi-selection helpers before writing this:

```bash
grep -n "SelectionMode\|ClearMultiSelection\|SelectedIndices" src/Darkraise.Win32UI/Controls/ListBox.cs | head
```

Adjust to the real names. If a right-click on an already-multi-selected row would otherwise collapse the selection, the guard above prevents it — that behaviour is required by Task 12's multi-file Copy/Cut.

- [ ] **Step 6: Add a selection test for the right-click**

Append to `ListBoxContextMenuTests.cs`:

```csharp
[Fact]
public void RightClickOnAnUnselectedRow_SelectsIt()
{
    var list = TwoRowList();
    list.SelectedIndex = 0;

    list.OnMouseDown(MouseButton.Right, 20, 40); // row 1

    Assert.Equal(1, list.SelectedIndex);
}
```

Adjust the y coordinate so it lands on row 1 — derive it from `list.RowContentRect(1)` rather than hardcoding a guess.

- [ ] **Step 7: Run the test to verify it passes**

```bash
dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~ListBoxContextMenuTests" -v minimal
```

Expected: PASS, 6 tests.

- [ ] **Step 8: Run the ListBox suite, format, commit**

```bash
dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~ListBox" -v minimal
csharpier .
git add src/Darkraise.Win32UI/Controls/ListBox.cs \
        src/Darkraise.Win32UI/Controls/ListBox.ContextMenu.cs \
        tests/Darkraise.Tests/Win32UI/ListBoxContextMenuTests.cs
git commit -m "feat(win32ui): add ListBox row and empty-area context menus"
```

---

### Task 11: File dialog search debounces

`FileBrowserView.cs:522-526` re-walks the directory on every keystroke. `DebounceDispatcher` (core, `src/Darkraise/DebounceDispatcher.cs:97` — `public void Debounce(Action action, CancellationToken cancellationToken = default)`) paired with `MessageLoop.BeginInvoke` is the pattern already used at `Draml/DramlFileWatcher.cs:20`, `:34`, `:65`.

**Files:**
- Modify: `src/Darkraise.Win32UI/Dialogs/FileBrowserView.cs:516-528`, `:1225-1228`
- Modify: `docs/win32ui/design/modals.md` (file dialog section)
- Test: `tests/Darkraise.Tests/Win32UI/FileBrowserSearchDebounceTests.cs` (create)

**Interfaces:**
- Consumes: `DebounceDispatcher.Debounce(Action, CancellationToken)`, `MessageLoop.BeginInvoke(Action)`, the existing `SetSearchForTest(string)` seam (`:1225`).
- Produces:
  - `internal int RefreshCountForTest { get; }` — how many times `Refresh()` has run, so a test can prove keystrokes coalesce.
  - `internal void FlushSearchForTest()` — runs the pending search immediately.

- [ ] **Step 1: Read the existing seam before changing it**

```bash
sed -n 1220,1235p src/Darkraise.Win32UI/Dialogs/FileBrowserView.cs
```

`SetSearchForTest` currently sets `_search` and refreshes synchronously. Keep that synchronous behaviour for existing callers — add the new seams alongside rather than changing its contract, then check who calls it:

```bash
grep -rn "SetSearchForTest" tests/ src/
```

- [ ] **Step 2: Write the failing test**

Create `tests/Darkraise.Tests/Win32UI/FileBrowserSearchDebounceTests.cs`. It must prove three things: `_search` updates synchronously on every keystroke; `Refresh()` does **not** run per keystroke; and a flush runs it once.

```csharp
[Fact]
public void Typing_UpdatesTheQueryImmediatelyButDoesNotRefreshPerKeystroke()
{
    var view = OpenView();
    int before = view.RefreshCountForTest;

    view.TypeSearchForTest("r");
    view.TypeSearchForTest("re");
    view.TypeSearchForTest("rep");

    Assert.Equal("rep", view.SearchQueryForTest);
    Assert.Equal(before, view.RefreshCountForTest);
}

[Fact]
public void Flush_RunsThePendingSearchExactlyOnce()
{
    var view = OpenView();
    view.TypeSearchForTest("rep");
    int before = view.RefreshCountForTest;

    view.FlushSearchForTest();

    Assert.Equal(before + 1, view.RefreshCountForTest);
}
```

`FileBrowserView` is `internal sealed` and constructing it hits the real filesystem (`:81-102`), so `OpenView()` must point at a real temporary directory the test creates and deletes. Follow whatever the existing `FileBrowser` tests do:

```bash
ls tests/Darkraise.Tests/Win32UI/ | grep -i "file"
grep -rn "new FileBrowserView(" tests/ | head
```

Reuse their fixture helper rather than writing a new one.

- [ ] **Step 3: Run the test to verify it fails**

```bash
dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~FileBrowserSearchDebounceTests" -v minimal
```

Expected: FAIL — compile error on the new seams, and (once they exist) `Typing_...DoesNotRefreshPerKeystroke` failing because `Refresh` runs three times.

- [ ] **Step 4: Add the debounce**

At the top of `FileBrowserView`, beside the other fields (near `:29`):

```csharp
    private const int SearchDebounceMs = 200;

    private readonly DebounceDispatcher _searchDebounce = new(SearchDebounceMs);

    // NOT readonly: FlushSearch cancels this to drop a pending deferred run, and a cancelled source
    // can never be reused, so the flush replaces it rather than sharing one dead token for the
    // dialog's lifetime.
    private CancellationTokenSource _searchCts = new();

    private int _refreshCount;
```

Add `using Darkraise;` for `DebounceDispatcher` if the file does not already have it — check the existing usings first.

Replace the search box wiring (`:522-526`):

```csharp
        searchBox.TextChanged += s =>
        {
            // The query updates synchronously so the field and every seam stay current; only the
            // directory walk is deferred, so a fast typist triggers one listing rather than one per key.
            _search = s;
            // Clearing the field is not typing — a 200ms lag before the full listing returns reads as lag.
            if (s.Length == 0)
                FlushSearch();
            else
                QueueSearch();
        };
        searchBox.Submitted += FlushSearch; // Enter searches now rather than waiting out the delay
```

Add the two methods beside `Refresh` (`:921`):

```csharp
    private void QueueSearch() => _searchDebounce.Debounce(() => MessageLoop.BeginInvoke(Refresh), _searchCts.Token);

    private void FlushSearch()
    {
        _searchCts.Cancel();
        _searchCts.Dispose();
        _searchCts = new CancellationTokenSource();
        Refresh();
    }
```

Increment the counter as the first statement in `Refresh()` (`:921`):

```csharp
        _refreshCount++;
```

- [ ] **Step 5: Clean up the token source**

`FileBrowserView` is a `ContainerControl`. Find its disposal hook and cancel + dispose `_searchCts` there so a closed dialog leaves no pending timer:

```bash
grep -n "OnDisposing\|protected override void Dispose" src/Darkraise.Win32UI/Controls/Control.cs src/Darkraise.Win32UI/Dialogs/FileBrowserView.cs
```

Add (or extend) the override:

```csharp
    protected override void OnDisposing()
    {
        _searchCts.Cancel();
        _searchCts.Dispose();
        base.OnDisposing();
    }
```

- [ ] **Step 6: Add the test seams**

Beside `SetSearchForTest` (`:1225`):

```csharp
    internal int RefreshCountForTest => _refreshCount;

    internal string SearchQueryForTest => _search;

    /// <summary>Types into the search field without a live message loop — mirrors the TextChanged
    /// handler exactly, including its flush-on-empty branch.</summary>
    internal void TypeSearchForTest(string query)
    {
        _search = query;
        if (query.Length == 0)
            FlushSearch();
        else
            QueueSearch();
    }

    internal void FlushSearchForTest() => FlushSearch();
```

- [ ] **Step 7: Run the test to verify it passes**

```bash
dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~FileBrowserSearchDebounceTests" -v minimal
```

Expected: PASS.

If `Typing_...DoesNotRefreshPerKeystroke` is flaky, the 200ms timer is firing inside the test window. The test must not sleep — `QueueSearch` defers through `MessageLoop.BeginInvoke`, which never runs without a pump, so the count stays put headlessly. If it does not, the debounce is calling `Refresh` directly somewhere; fix that rather than adding a sleep.

- [ ] **Step 8: Confirm the clear button still clears immediately**

`searchBox.ShowClearButton = true` (`:520`). Clearing raises `TextChanged` with `""`; Step 4's handler already flushes on an empty query rather than queueing, because a 200ms lag on "clear" reads as lag. Prove it:

```csharp
[Fact]
public void ClearingTheQuery_RefreshesWithoutWaiting()
{
    var view = OpenView();
    view.TypeSearchForTest("rep");
    view.FlushSearchForTest();
    int before = view.RefreshCountForTest;

    view.TypeSearchForTest("");

    Assert.Equal(before + 1, view.RefreshCountForTest);
}
```

This should pass with no further source change. If it does not, the flush-on-empty branch is missing from either the `TextChanged` handler or `TypeSearchForTest` — add it to whichever lacks it, keeping the two identical.

- [ ] **Step 9: Amend the design doc, format, commit**

In `docs/win32ui/design/modals.md`'s file dialog section, record that the search field debounces at 200ms, that Enter and clearing the field bypass the delay, and that the query itself updates synchronously.

```bash
dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~FileBrowser|FullyQualifiedName~FileDialog" -v minimal
csharpier .
git add src/Darkraise.Win32UI/Dialogs/FileBrowserView.cs \
        tests/Darkraise.Tests/Win32UI/FileBrowserSearchDebounceTests.cs \
        docs/win32ui/design/modals.md
git commit -m "perf(win32ui): debounce the file dialog search field"
```

---

### Task 12: File operations behind the item context menu

Menu contents are the user's explicit selection: **Rename, Delete, Cut, Copy, Copy path, Copy name**. There is deliberately **no Open/Open location** — double-click and Enter remain the only activation paths.

The filesystem work goes in a new UI-free class so it can be unit-tested without constructing a dialog.

**Scope guard (agreed with the user):** minimal and synchronous. Per-entry `File.Copy`/`File.Move`/`File.Delete` and the directory equivalents; an error surfaced on failure; **no** progress UI, batching, undo, or background threading. A failure part-way through a multi-selection stops and reports what succeeded — it does not roll back.

**Files:**
- Create: `src/Darkraise.Win32UI/Dialogs/FileBrowserCommands.cs`
- Modify: `src/Darkraise.Win32UI/Dialogs/FileBrowserView.cs`
- Test: `tests/Darkraise.Tests/Win32UI/FileBrowserCommandsTests.cs` (create)

**Interfaces:**
- Consumes: `Darkraise.Automation.Input.Clipboard.{SetFiles(params string[]), GetFiles(), ContainsFiles()}` (`src/Darkraise/Automation/Input/Clipboard.cs:269`, `:228`, `:116`); `ListBox.ItemContextMenu` from Task 10; `InlineEditorHost`, `_newFolderHost`, `_list.RowContentRect(int)`.
- Produces, on `internal static class FileBrowserCommands`:
  - `static FileOpResult Rename(string path, string newName)`
  - `static FileOpResult Delete(IReadOnlyList<string> paths)`
  - `static FileOpResult Paste(string targetDirectory, IReadOnlyList<string> sources, bool move)`
  - `static bool CopyToClipboard(IReadOnlyList<string> paths)`
  - `record FileOpResult(bool Success, string? Error, IReadOnlyList<string> Completed)`

- [ ] **Step 1: Decide and record the clipboard-owner question**

`Automation.Input.Clipboard` opens the clipboard with a null owner, whereas Win32UI's `CodeClipboard` refuses to act without an owner HWND and says why (`Controls/CodeHighlighting/CodeClipboard.cs:59-69`). Read both, decide which discipline the file operations follow, and record the reason in a comment on `CopyToClipboard`. Do **not** leave the inconsistency undocumented.

```bash
sed -n 55,80p src/Darkraise.Win32UI/Controls/CodeHighlighting/CodeClipboard.cs
sed -n 260,300p src/Darkraise/Automation/Input/Clipboard.cs
```

- [ ] **Step 2: Write the failing test for the UI-free operations**

Create `tests/Darkraise.Tests/Win32UI/FileBrowserCommandsTests.cs`. These touch the real filesystem, so every test creates and deletes its own temp directory:

```csharp
using Darkraise.Win32UI.Dialogs;

namespace Darkraise.Tests.Win32UI;

/// <summary>
/// The file dialog's context-menu operations, isolated from the dialog. Minimal and synchronous by
/// design: no batching, no undo, and a part-way failure reports what completed rather than rolling back.
/// </summary>
public class FileBrowserCommandsTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "drk-fb-" + Guid.NewGuid().ToString("N"));

    public FileBrowserCommandsTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try
        {
            Directory.Delete(_dir, recursive: true);
        }
        catch
        {
            // a locked temp file must not fail the run
        }
    }

    private string File_(string name, string content = "x")
    {
        var path = Path.Combine(_dir, name);
        File.WriteAllText(path, content);
        return path;
    }

    [Fact]
    public void Rename_MovesTheFileToTheNewName()
    {
        var path = File_("before.txt");

        var result = FileBrowserCommands.Rename(path, "after.txt");

        Assert.True(result.Success);
        Assert.False(File.Exists(path));
        Assert.True(File.Exists(Path.Combine(_dir, "after.txt")));
    }

    [Fact]
    public void Rename_ToAnExistingName_FailsWithoutTouchingEither()
    {
        var source = File_("a.txt", "A");
        File_("b.txt", "B");

        var result = FileBrowserCommands.Rename(source, "b.txt");

        Assert.False(result.Success);
        Assert.NotNull(result.Error);
        Assert.Equal("A", File.ReadAllText(source));
        Assert.Equal("B", File.ReadAllText(Path.Combine(_dir, "b.txt")));
    }

    [Fact]
    public void Rename_WithAnInvalidName_Fails()
    {
        var path = File_("ok.txt");

        var result = FileBrowserCommands.Rename(path, "bad<>name.txt");

        Assert.False(result.Success);
        Assert.True(File.Exists(path));
    }

    [Fact]
    public void Delete_RemovesEveryPathAndReportsThem()
    {
        var a = File_("a.txt");
        var b = File_("b.txt");

        var result = FileBrowserCommands.Delete([a, b]);

        Assert.True(result.Success);
        Assert.Equal(2, result.Completed.Count);
        Assert.False(File.Exists(a));
        Assert.False(File.Exists(b));
    }

    [Fact]
    public void Delete_RemovesADirectoryAndItsContents()
    {
        var sub = Path.Combine(_dir, "sub");
        Directory.CreateDirectory(sub);
        File.WriteAllText(Path.Combine(sub, "inner.txt"), "x");

        var result = FileBrowserCommands.Delete([sub]);

        Assert.True(result.Success);
        Assert.False(Directory.Exists(sub));
    }

    [Fact]
    public void Paste_Copy_LeavesTheSourceInPlace()
    {
        var target = Path.Combine(_dir, "target");
        Directory.CreateDirectory(target);
        var source = File_("doc.txt", "hello");

        var result = FileBrowserCommands.Paste(target, [source], move: false);

        Assert.True(result.Success);
        Assert.True(File.Exists(source));
        Assert.Equal("hello", File.ReadAllText(Path.Combine(target, "doc.txt")));
    }

    [Fact]
    public void Paste_Move_RemovesTheSource()
    {
        var target = Path.Combine(_dir, "target");
        Directory.CreateDirectory(target);
        var source = File_("doc.txt", "hello");

        var result = FileBrowserCommands.Paste(target, [source], move: true);

        Assert.True(result.Success);
        Assert.False(File.Exists(source));
        Assert.True(File.Exists(Path.Combine(target, "doc.txt")));
    }

    [Fact]
    public void Paste_OntoAnExistingName_FailsAndReportsWhatCompleted()
    {
        var target = Path.Combine(_dir, "target");
        Directory.CreateDirectory(target);
        File.WriteAllText(Path.Combine(target, "clash.txt"), "existing");
        var first = File_("fine.txt", "1");
        var second = File_("clash.txt", "2");

        var result = FileBrowserCommands.Paste(target, [first, second], move: false);

        Assert.False(result.Success);
        Assert.Single(result.Completed);           // "fine.txt" landed; the clash stopped the run
        Assert.Equal("existing", File.ReadAllText(Path.Combine(target, "clash.txt")));
    }

    [Fact]
    public void Paste_IntoItsOwnSourceDirectory_IsRejected()
    {
        var source = File_("doc.txt");

        var result = FileBrowserCommands.Paste(_dir, [source], move: true);

        Assert.False(result.Success);
        Assert.True(File.Exists(source));
    }
}
```

- [ ] **Step 3: Run the test to verify it fails**

```bash
dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~FileBrowserCommandsTests" -v minimal
```

Expected: FAIL — compile error, `FileBrowserCommands` does not exist.

- [ ] **Step 4: Implement the operations**

Create `src/Darkraise.Win32UI/Dialogs/FileBrowserCommands.cs`:

```csharp
namespace Darkraise.Win32UI.Dialogs;

using System.IO;

/// <summary>Outcome of a filesystem operation: whether it fully succeeded, the first error if not,
/// and the paths that completed before it stopped.</summary>
internal readonly record struct FileOpResult(bool Success, string? Error, IReadOnlyList<string> Completed)
{
    public static FileOpResult Ok(IReadOnlyList<string> completed) => new(true, null, completed);

    public static FileOpResult Fail(string error, IReadOnlyList<string> completed) => new(false, error, completed);
}

/// <summary>
/// The file dialog's context-menu operations, kept free of any UI so they can be tested without a
/// dialog. Deliberately minimal and synchronous (no batching, no progress, no undo): a multi-path
/// operation stops at the first failure and reports what already completed rather than rolling back,
/// because a partial roll-back of real filesystem writes is less predictable than leaving them.
/// </summary>
internal static class FileBrowserCommands
{
    public static FileOpResult Rename(string path, string newName)
    {
        if (!FileBrowserLogic.IsValidFolderName(newName))
            return FileOpResult.Fail("That name contains characters that are not allowed.", []);

        var directory = Path.GetDirectoryName(path);
        if (directory is null)
            return FileOpResult.Fail("That item cannot be renamed.", []);

        var target = Path.Combine(directory, newName);
        if (string.Equals(target, path, StringComparison.OrdinalIgnoreCase))
            return FileOpResult.Ok([path]);
        if (File.Exists(target) || Directory.Exists(target))
            return FileOpResult.Fail($"\"{newName}\" already exists.", []);

        try
        {
            if (Directory.Exists(path))
                Directory.Move(path, target);
            else
                File.Move(path, target);
            return FileOpResult.Ok([target]);
        }
        catch (Exception ex)
        {
            return FileOpResult.Fail(ex.Message, []);
        }
    }

    public static FileOpResult Delete(IReadOnlyList<string> paths)
    {
        var done = new List<string>();
        foreach (var path in paths)
        {
            try
            {
                if (Directory.Exists(path))
                    Directory.Delete(path, recursive: true);
                else if (File.Exists(path))
                    File.Delete(path);
                done.Add(path);
            }
            catch (Exception ex)
            {
                return FileOpResult.Fail(ex.Message, done);
            }
        }
        return FileOpResult.Ok(done);
    }

    public static FileOpResult Paste(string targetDirectory, IReadOnlyList<string> sources, bool move)
    {
        var done = new List<string>();
        foreach (var source in sources)
        {
            var name = Path.GetFileName(source.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
            var target = Path.Combine(targetDirectory, name);

            if (string.Equals(target, source, StringComparison.OrdinalIgnoreCase))
                return FileOpResult.Fail($"\"{name}\" is already in this folder.", done);
            if (File.Exists(target) || Directory.Exists(target))
                return FileOpResult.Fail($"\"{name}\" already exists here.", done);

            try
            {
                if (Directory.Exists(source))
                {
                    if (move)
                        Directory.Move(source, target);
                    else
                        CopyDirectory(source, target);
                }
                else if (move)
                    File.Move(source, target);
                else
                    File.Copy(source, target);
                done.Add(target);
            }
            catch (Exception ex)
            {
                return FileOpResult.Fail(ex.Message, done);
            }
        }
        return FileOpResult.Ok(done);
    }

    public static bool CopyToClipboard(IReadOnlyList<string> paths) =>
        paths.Count > 0 && Automation.Input.Clipboard.SetFiles([.. paths]);

    public static string[] PasteSources() =>
        Automation.Input.Clipboard.ContainsFiles() ? Automation.Input.Clipboard.GetFiles() ?? [] : [];

    private static void CopyDirectory(string source, string target)
    {
        Directory.CreateDirectory(target);
        foreach (var file in Directory.EnumerateFiles(source))
            File.Copy(file, Path.Combine(target, Path.GetFileName(file)));
        foreach (var dir in Directory.EnumerateDirectories(source))
            CopyDirectory(dir, Path.Combine(target, Path.GetFileName(dir)));
    }
}
```

Confirm `FileBrowserLogic.IsValidFolderName` is accessible and suits file names too (it is used for folders at `FileBrowserView.cs:280`):

```bash
grep -n "IsValidFolderName" -A 12 src/Darkraise.Win32UI/Dialogs/FileBrowserLogic.cs
```

If it rejects things legal in a file name (e.g. a leading dot), add a sibling `IsValidEntryName` there rather than loosening the folder rule.

- [ ] **Step 5: Run the test to verify it passes**

```bash
dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~FileBrowserCommandsTests" -v minimal
```

Expected: PASS, 9 tests.

- [ ] **Step 6: Commit the UI-free half**

```bash
csharpier .
git add src/Darkraise.Win32UI/Dialogs/FileBrowserCommands.cs \
        tests/Darkraise.Tests/Win32UI/FileBrowserCommandsTests.cs
git commit -m "feat(win32ui): add file dialog filesystem commands"
```

- [ ] **Step 7: Build the item menu**

In `FileBrowserView.Build`, after the list is constructed (`:203-220`), attach:

```csharp
        _list.ItemContextMenu = BuildItemContextMenu;
```

Add the builder beside the new-folder methods:

```csharp
    private ContextMenu? BuildItemContextMenu(int row)
    {
        if (row < 0 || row >= _entries.Count)
            return null;
        var entry = _entries[row];
        if (entry.IsParent || entry.IsDrive || entry.IsPlaceholder)
            return null; // "..", a drive, and a row being typed into are not operable targets

        var selection = SelectedEntryPaths();
        var menu = new ContextMenu();
        menu.Items.Add(Command("Rename", () => BeginRename(row), enabled: selection.Count <= 1));
        menu.Items.Add(Command("Delete", () => DeleteSelection(selection)));
        menu.Items.Add(MenuItem.Separator());
        menu.Items.Add(Command("Cut", () => CutSelection(selection)));
        menu.Items.Add(Command("Copy", () => CopySelection(selection)));
        menu.Items.Add(MenuItem.Separator());
        menu.Items.Add(Command("Copy path", () => CopyTextToClipboard(entry.Path)));
        menu.Items.Add(Command("Copy name", () => CopyTextToClipboard(entry.Name)));
        return menu;
    }

    private static MenuItem Command(string text, Action run, bool enabled = true) =>
        new()
        {
            Text = text,
            IsEnabled = enabled,
            Command = new Darkraise.Mvvm.RelayCommand(run),
        };
```

`SelectedEntryPaths()`, `DeleteSelection`, `CutSelection`, `CopySelection`, `CopyTextToClipboard`, and `BeginRename` are written in Step 8. Confirm `MenuItem` really exposes `IsEnabled` and `Command` before relying on them — `DataDemos.cs:927-930` uses both, so it does.

- [ ] **Step 8: Implement the view-side handlers**

Add beside the new-folder block. `BeginRename` reuses `_newFolderHost` — the same `InlineEditorHost` the new-folder flow owns — rather than introducing a second editor:

```csharp
    private List<string> SelectedEntryPaths()
    {
        var paths = new List<string>();
        foreach (var index in _list.SelectedIndices)
            if (index >= 0 && index < _entries.Count && !_entries[index].IsParent && !_entries[index].IsPlaceholder)
                paths.Add(_entries[index].Path);
        return paths;
    }

    private void CutSelection(IReadOnlyList<string> paths)
    {
        if (FileBrowserCommands.CopyToClipboard(paths))
            _pendingMove = true;
    }

    private void CopySelection(IReadOnlyList<string> paths)
    {
        if (FileBrowserCommands.CopyToClipboard(paths))
            _pendingMove = false;
    }
```

Add `private bool _pendingMove;` beside the other fields. Cut and Copy write the same `CF_HDROP` payload; only this flag distinguishes what a later Paste does, because `CF_HDROP` alone carries no move/copy intent.

For `DeleteSelection`, confirm the delete first. Find how this assembly raises a confirmation from inside the file dialog:

```bash
grep -rn "ShowConfirmation\|MessageDialog\|DialogService" src/Darkraise.Win32UI/Dialogs/ | head
```

Use that mechanism. On a failed result, surface `result.Error`; then `Refresh()` regardless, since a partial delete changed the listing.

For `BeginRename(int row)`, mirror `BeginNewFolder` (`:233-266`) exactly: guard against `_editingPath` and an already-open editor, select and scroll the row **before** opening the editor (scrolling dismisses an open editor via `RowGeometryChanged`), open `_newFolderHost` over `_list.RowContentRect(row)` seeded with the entry name, and on commit call `FileBrowserCommands.Rename` then `Refresh()`. Do **not** duplicate the placeholder-row insertion — a rename edits an existing row.

- [ ] **Step 9: Test the menu composition headlessly**

Add to `FileBrowserSearchDebounceTests.cs`'s sibling — create `tests/Darkraise.Tests/Win32UI/FileBrowserContextMenuTests.cs` — asserting the item menu's shape without executing any command:

```csharp
[Fact]
public void ItemMenu_ListsTheSixCommandsAndNoOpen()
{
    var view = OpenViewWithOneFile();
    var menu = view.BuildItemContextMenuForTest(row: 1); // row 0 is ".."

    var labels = menu!.Items.Where(i => !i.IsSeparator).Select(i => i.Text).ToList();

    Assert.Equal(["Rename", "Delete", "Cut", "Copy", "Copy path", "Copy name"], labels);
    Assert.DoesNotContain("Open", labels);
}

[Fact]
public void ItemMenu_IsNullForTheParentRow()
{
    var view = OpenViewWithOneFile();

    Assert.Null(view.BuildItemContextMenuForTest(row: 0)); // ".."
}

[Fact]
public void ItemMenu_DisablesRenameForAMultiSelection()
{
    var view = OpenViewWithTwoFilesSelected();
    var menu = view.BuildItemContextMenuForTest(row: 1);

    var rename = menu!.Items.First(i => i.Text == "Rename");

    Assert.False(rename.IsEnabled);
}
```

Add the seam `internal ContextMenu? BuildItemContextMenuForTest(int row) => BuildItemContextMenu(row);`.

- [ ] **Step 10: Run everything, format, commit**

```bash
dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~FileBrowser|FullyQualifiedName~FileDialog|FullyQualifiedName~ListBox" -v minimal
dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj -v minimal 2>&1 | tail -5
dotnet build-server shutdown
csharpier .
git add src/Darkraise.Win32UI/Dialogs/ tests/Darkraise.Tests/Win32UI/FileBrowserContextMenuTests.cs
git commit -m "feat(win32ui): add file dialog item context menu"
```

---

### Task 13: Empty-area context menu, and the design-doc close-out

Menu contents are the user's explicit selection: **New folder, Refresh, Paste**.

**Files:**
- Modify: `src/Darkraise.Win32UI/Dialogs/FileBrowserView.cs`
- Modify: `docs/win32ui/design/modals.md` (file dialog section)
- Test: `tests/Darkraise.Tests/Win32UI/FileBrowserContextMenuTests.cs` (extend)

**Interfaces:**
- Consumes: `ListBox.EmptyAreaContextMenu` from Task 10; `FileBrowserCommands.{Paste, PasteSources}` from Task 12; the existing `BeginNewFolder()` (`:233`) and `Refresh()` (`:921`).
- Produces: `internal ContextMenu? BuildEmptyAreaContextMenuForTest()`.

- [ ] **Step 1: Write the failing test**

Extend `tests/Darkraise.Tests/Win32UI/FileBrowserContextMenuTests.cs`:

```csharp
[Fact]
public void EmptyAreaMenu_ListsNewFolderRefreshAndPaste()
{
    var view = OpenViewWithOneFile();
    var menu = view.BuildEmptyAreaContextMenuForTest();

    var labels = menu!.Items.Where(i => !i.IsSeparator).Select(i => i.Text).ToList();

    Assert.Equal(["New folder", "Refresh", "Paste"], labels);
}

[Fact]
public void EmptyAreaMenu_DisablesPasteWithAnEmptyClipboard()
{
    var view = OpenViewWithOneFile();
    Darkraise.Automation.Input.Clipboard.Clear();

    var paste = view.BuildEmptyAreaContextMenuForTest()!.Items.First(i => i.Text == "Paste");

    Assert.False(paste.IsEnabled);
}

[Fact]
public void EmptyAreaMenu_DisablesNewFolderAtTheDrivesView()
{
    var view = OpenViewAtDrivesRoot(); // _currentDir == null

    var newFolder = view.BuildEmptyAreaContextMenuForTest()!.Items.First(i => i.Text == "New folder");

    Assert.False(newFolder.IsEnabled);
}
```

`EmptyAreaMenu_DisablesPasteWithAnEmptyClipboard` touches the real clipboard, which is machine-global and can be held by another process. If it proves flaky, gate it behind the same mechanism any existing clipboard test uses:

```bash
grep -rn "Clipboard" tests/Darkraise.Tests/Automation/Input/ClipboardTests.cs | head -20
```

Follow that file's approach rather than inventing one.

- [ ] **Step 2: Run the test to verify it fails**

```bash
dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~FileBrowserContextMenuTests" -v minimal
```

Expected: FAIL — compile error on `BuildEmptyAreaContextMenuForTest`.

- [ ] **Step 3: Build and attach the empty-area menu**

In `FileBrowserView.Build`, beside the Task 12 attachment:

```csharp
        _list.EmptyAreaContextMenu = BuildEmptyAreaContextMenu;
```

Add the builder:

```csharp
    private ContextMenu BuildEmptyAreaContextMenu()
    {
        bool inDirectory = _currentDir is not null; // the drives view has nowhere to create or paste into
        var menu = new ContextMenu();
        menu.Items.Add(Command("New folder", BeginNewFolder, enabled: inDirectory));
        menu.Items.Add(Command("Refresh", Refresh));
        menu.Items.Add(Command("Paste", PasteFromClipboard, enabled: inDirectory && FileBrowserCommands.PasteSources().Length > 0));
        return menu;
    }

    private void PasteFromClipboard()
    {
        if (_currentDir is null)
            return;
        var sources = FileBrowserCommands.PasteSources();
        if (sources.Length == 0)
            return;

        var result = FileBrowserCommands.Paste(_currentDir, sources, _pendingMove);
        if (_pendingMove && result.Success)
            _pendingMove = false; // a cut is consumed by the paste that completes it
        if (!result.Success)
            ReportFileError(result.Error);
        Refresh();
    }

    internal ContextMenu? BuildEmptyAreaContextMenuForTest() => BuildEmptyAreaContextMenu();
```

`ReportFileError(string?)` is the shared error surface — write it once here and have Task 12's `DeleteSelection` and the rename commit call it too, using the confirmation/message mechanism identified in Task 12 Step 8.

- [ ] **Step 4: Run the test to verify it passes**

```bash
dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~FileBrowserContextMenuTests" -v minimal
```

Expected: PASS.

- [ ] **Step 5: Amend the design doc**

In `docs/win32ui/design/modals.md`'s file dialog section, record both menus: on an item, Rename / Delete / Cut / Copy / Copy path / Copy name, with no Open entry because double-click and Enter are the only activation paths; on empty space, New folder / Refresh / Paste, with New folder and Paste disabled at the drives view. Note that the operations are synchronous with no progress UI or undo, and that a part-way failure reports what completed.

- [ ] **Step 6: Run the full suite, format, commit**

```bash
dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj -v minimal 2>&1 | tail -5
dotnet build-server shutdown
csharpier .
git add src/Darkraise.Win32UI/Dialogs/FileBrowserView.cs \
        tests/Darkraise.Tests/Win32UI/FileBrowserContextMenuTests.cs \
        docs/win32ui/design/modals.md
git commit -m "feat(win32ui): add file dialog empty-area context menu"
```

---

## Task 14: Close-out — full verification and the manual checklist

**Files:**
- Create: `docs/superpowers/plans/2026-07-30-win32ui-controls-backlog-3-manual-verify.md`

- [ ] **Step 1: Clean rebuild — the warning budget**

```bash
dotnet build "Darkraise Framework.slnx" --no-incremental -v minimal 2>&1 | tail -5
```

Expected: `394 Warning(s)`, `0 Error(s)`. **If the count moved, find and fix the drift before continuing** — do not adjust the budget.

- [ ] **Step 2: Full suite**

```bash
dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --no-build -v minimal 2>&1 | tail -5
```

Expected: 0 failed, and a passed count higher than Task 0's by the number of tests this plan added.

- [ ] **Step 3: Confirm every backlog ID landed**

Walk Appendix A of the spec. For each of the 13 IDs, name the commit that closed it. Any ID without a commit is an incomplete plan — report it rather than closing.

- [ ] **Step 4: Write the MANUAL-VERIFY checklist**

Create `docs/superpowers/plans/2026-07-30-win32ui-controls-backlog-3-manual-verify.md`. These cannot be checked headlessly — cursor shape, hover fill, hairline bleed, flicker, and repeated theme toggling all need eyes on a running app. Run the demo with `dotnet run --project samples/Darkraise.Win32UIDemo`.

| # | Page | Check |
|---|---|---|
| 1 | CascadeSelect | Drill one level in. The back header shows a hand cursor and a hover fill. |
| 2 | ListBox / any list | Empty space below the last row shows the normal arrow, rows show the hand. |
| 3 | TreeView | Press F2 on a node. The pointer over the editor is an I-beam, not a hand. |
| 4 | Slider | Toggle light/dark ten times. The page height does not grow. |
| 5 | Field | A horizontal Field's label sits vertically centred on its input. |
| 6 | TextBox | Toggle the dock panes. The suffix-button field does not flicker or resize. |
| 7 | WindowDialog | The footer hairline reaches both edges, with even air above and below. |
| 8 | WindowDialog | Side by side with Dialog and AlertDialog, the three footers read identically. |
| 9 | DataGrid | Edit a number cell. The stepper is visible; arrow keys still step. |
| 10 | DataGrid | Change a dropdown and a date. The new value appears in the cell immediately. |
| 11 | File dialog | Type quickly in Search. The listing settles once, not per keystroke. |
| 12 | File dialog | Right-click a file: Rename, Delete, Cut, Copy, Copy path, Copy name. No Open. |
| 13 | File dialog | Right-click empty space: New folder, Refresh, Paste. |
| 14 | File dialog | Copy a file in Explorer, then Paste here. It lands. |
| 15 | File dialog | Cut a file here, paste into another folder here. It moves, not copies. |

- [ ] **Step 5: Reap processes and report**

```bash
dotnet build-server shutdown
```

Confirm no `testhost`, `vstest.console`, or demo app process you started is still running. Then report to the user: the commit list, the final warning/test numbers, the manual checklist path, and — explicitly — anything that could not be reproduced or was escalated in Tasks 6 and 9.

**Do not push.** The user pushes.

---

## Self-Review

**Spec coverage.** All 13 Appendix A IDs map to a task: A-1→T1, B-1→T8, B-2→T9, C-1→T5, D-1→T11, D-2→T12, D-3→T13, D-4→T2, E-1→T4, F-1→T6, G-1→T3, H-1/H-2→T7. Spec §2.6(c) (residual Slider growth) is covered by T4 Step 1's repeated-pass assertion. Every Appendix B doc amendment has an owning task: `data.md`→T8, `modals.md`→T7/T11/T13, `selection.md`→T1, `text-input.md`→T5.

**Placeholders.** Tasks 6 and 9 deliberately do not contain fix code, because their root cause is unknown; the spec records them as unverified observations and both tasks are gated on an investigation that must name a file, a line, and a mechanism before any source file is touched, with an explicit "stop and report" path if it cannot. That is a stated constraint, not a deferred decision. Every other task carries complete code.

**Type consistency.** `FileOpResult` is produced in T12 and consumed in T13 (`.Success`, `.Error`, `.Completed`). `_pendingMove` is declared in T12 Step 8 and read in T13 Step 3. `Command(string, Action, bool)` is defined in T12 Step 7 and reused in T13 Step 3. `ReportFileError(string?)` is written in T13 Step 3 and back-wired into T12's handlers, which is called out in both places. `ListBox.ItemContextMenu`/`EmptyAreaContextMenu` are produced in T10 and consumed in T12/T13. Several tasks instruct verifying real member names before writing assertions (`ContentRoot`, `SelectionMode`, `NumberInput.Min`), because those were read but not exhaustively type-checked at plan time.

---

**Plan complete and saved to `docs/superpowers/plans/2026-07-30-win32ui-controls-backlog-3-plan.md`.**
