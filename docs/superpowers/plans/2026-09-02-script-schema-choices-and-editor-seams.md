# Script Schema Choices and Editor Seams Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Land the framework half of the script node editor: two `ComboBox` painter seams, a public hover pair and an `EdgeActivated` event on `NodeGraph`, and a Space Rangers script schema that names its integers — `Choice`, `Flags` and `Catalog` field kinds, sibling-driven option and reference tables, and one file of value tables transcribed from the 2004 RScript forms.

**Architecture:** `ComboBox` grows two optional painter delegates that displace its own text drawing — `ItemTemplate` forwarded by the nested `ComboBoxList` to each visible row (the same delegate shape `ListBox` already takes), and `SelectedTemplate` used by the closed trigger. `NodeGraph.OnMouseDoubleClick` gains the edge mirror of `NodeActivated`: an edge that is not label-editable raises `EdgeActivated` instead of falling through. In the game library, `ScriptField` grows init-only properties that say what an integer MEANS (`Choices`, `Bits`, `Category`) and what it DEPENDS on (`OptionsBy` + `ChoicesBy`, `RefTypeBy`, `Section`); `ScriptValueTables` holds every enumeration and bitmask as static `ScriptChoice` lists; `ScriptSchema` points its fields at them. `ScriptSchema.IsPresent`, `ScriptCompiler` and every stored byte are untouched — the schema describes what the compiler already writes.

**Tech Stack:** .NET 10 (`Darkraise` targets `net10.0`, `Darkraise.Win32UI` and the test project target `net10.0-windows`), C# with nullable enabled and file-scoped namespaces, xUnit 2.9.3 with the `RecordingDrawingContext` fake, csharpier 1.2.6 (global tool, `printWidth` 130).

**Spec:** `D:\Repositories\Personal\darkraise-modder\docs\superpowers\specs\2026-09-02-script-node-editor-design.md` — "Framework seams" 1-3, the whole "Schema" section, and the framework lines of "Tests". This plan is that spec's "Order of work" step 1. Everything under "Catalog", "Dialog", "Double-click, rename, right panel" and "Hover card" is modder work, planned separately in `D:\Repositories\Personal\darkraise-modder\docs\superpowers\plans\2026-09-02-script-node-editor.md`, and is out of scope here.

## Global Constraints

- Branch: `feat/script-schema-choices` off local `master` in `D:\Repositories\Personal\darkraise-framework`. Do not push, do not merge.
- Commit subjects `<type>(<scope>): <subject>`, ≤ 50 characters, imperative, no trailing period, and **no trailer lines of any kind** — no `Claude-Session`, no `Co-Authored-By`.
- File-scoped namespaces, `Nullable` enabled, English only. Code comments only where the WHY is non-obvious; never restate what the code does.
- Format with the standalone global tool `csharpier format .` — **not** `dotnet csharpier`. Run `dotnet build-server shutdown` after every build or test invocation so no compiler server, MSBuild worker or `testhost` lingers.
- Analyzer DRUI020 (hard-coded theme literal) is an **error** under `src/Darkraise.Win32UI/Controls/**` and `Builder/**`: numeric literals passed to radius/padding/gap/spacing/weight/fontsize/duration-named parameters, bare literals in switch arms or arrow bodies of dimension-named members, and literals in `Color`/`Padding`/`Margin`/`CornerRadius` constructors all fail the build. The ComboBox work in Task 1 introduces **no new numeric literals** — it reuses the locals the existing paint code already computes. If a literal becomes unavoidable, give it a `const` with `[ThemeExempt("...")]`, as the NodeGraph folder does.
- The game library (`src/Darkraise/Darkraise.csproj`) has no analyzer of that kind; the schema tasks are plain C#.
- `ScriptChoice` is exactly `public sealed record ScriptChoice(int Value, string Key, string LabelEn, string? LabelRu, string? Icon)`. The modder half consumes this positional shape and uses `with { LabelRu = null }`, so it must stay a record with those five members in that order.
- `ScriptField`'s new members are init-only properties named exactly `Choices` (`IReadOnlyList<ScriptChoice>?`), `Bits` (`IReadOnlyList<ScriptChoice>?`), `Category` (`string?`), `OptionsBy` (`string?`), `ChoicesBy` (`IReadOnlyDictionary<int, IReadOnlyList<ScriptChoice>>?`), `RefTypeBy` (`IReadOnlyDictionary<int, string>?`), `Section` (`string?`). The modder plan's Global Constraints name these spellings; a rename breaks it.
- `ScriptFieldKind` gains exactly three members, appended after `AttackTargets`: `Choice`, `Flags`, `Catalog`. Existing members keep their order — nothing serialises the enum, but the modder's editors switch on it by name.
- `Flags` semantics: bit 0 is the "Use" flag and is never in a `Bits` table; a `ScriptChoice.Value` in a `Bits` table is the **1-based bit index**, not the mask. `Choice` semantics: `ScriptChoice.Value` is the stored integer.
- `ScriptSchema.IsPresent` is not modified. `ScriptCompiler` is not modified — in particular `WritePlaces` and `WriteStates` stay byte-for-byte, and `ScriptCompilerTextTests` plus the `.scr` round-trip tests in `ScrReaderTests` are the proof that the stored shape did not move.
- **`ScriptPayloadWrites` does not exist in this repository.** The spec places `WriteScalar` in the game library; verified on 2026-09-02 it lives in the modder at `src/DarkraiseModder/Services/Scripts/ScriptPayloadWrites.cs`, and its only two callers are also modder code (`src/DarkraiseModder/Services/Scripts/ScriptObjectEdits.cs:131` and `src/DarkraiseModder/Views/Studio/ScriptInspector.cs:503`). Making `WriteScalar` return `bool` and handle `Choice`/`Flags`/`Catalog` is **Task 2 of the modder plan**. Do not add a `ScriptPayloadWrites` here — a second copy would shadow the modder's and silently diverge.
- Russian labels: the sources this plan is allowed to read (`Form_*.pas` / `.dfm`, the modding reference §8.1/§8.3, `RScript_4.15f/cfg.txt`) are English-only. `LabelRu` is therefore `null` on every table entry **except** the seven race and owner names, whose Russian strings are the game's own, taken from the stock catalog the modder already generated (`ScriptItemCatalog.g.cs:336-342`, category `race`). Sub-project E overlays Lang data later and can fill the rest.
- Icons: `Icon` holds an atlas key. Only the race and owner bit tables carry one, using the `Race/2Em*` keys verified present in `ScriptAtlasMap.g.cs:1199-1209`. `ByPlayer` and `PirateClan` have no emblem and carry `null`.

---

## Test harness

Run every command from `D:\Repositories\Personal\darkraise-framework`. The test project builds `Darkraise` and `Darkraise.Win32UI` itself, so a separate solution build is not needed per task; the solution build runs once at the end of the plan.

```powershell
# One test class (fast). Always follow with the shutdown.
dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~ComboBoxTemplateTests"; dotnet build-server shutdown

# Several classes at once
dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~ScriptSchemaTests|FullyQualifiedName~ScriptSchemaCorpusTests"; dotnet build-server shutdown

# Full solution build + full suite (end of plan)
dotnet build "Darkraise Framework.slnx"; dotnet build-server shutdown
dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj; dotnet build-server shutdown

# Format before every commit
csharpier format .
```

Give each `dotnet test` invocation a 10-minute timeout in the tool call.

Conventions the tests below rely on, all verified 2026-09-02:

- Win32UI test classes are serialised by the `ThemeManager` xUnit collection. Every new one carries `[Collection("ThemeManager")]` and calls `ThemeManager.Initialize()` in its constructor, exactly as `ComboBoxSearchTests`, `ComboBoxInvalidBusyTests` and `NodeGraphLabelEditTests` do.
- `RecordingDrawingContext` (`tests/Darkraise.Tests/Win32UI/RecordingDrawingContext.cs`) records path operations into `Rects` (`RecordedRect` with `Op`, geometry, `Color`, `Thickness`) and text draws into `Texts` (`RecordedText` with `Text`, `Color`, `X`, `Y`, `W`, `H`).
- Both `Darkraise` and `Darkraise.Win32UI` declare `InternalsVisibleTo("Darkraise.Tests")`, so tests may call `protected internal` paint entry points directly: `control.OnPaintContent(ctx, new Rectangle(0, 0, w, h))` is the pattern `ComboBoxInvalidBusyTests` uses.
- `ComboBox` already exposes the test seams this plan needs: `CreateDropdownListForTest()` (returns a `ComboBoxList`), `ApplyFilterForTest(text)`, `VisibleCountForTest`, `SourceIndexForTest(visibleIndex)`, `EnableHwndFreeDropdownForTest()`, `MarkOpenForTest()`.
- `NodeGraph` exposes `OnMouseDownForTests`, `OnMouseDoubleClickForTests`, `OnHostDoubleClickedForTests`, `SetDragThresholdForTests`, `GraphToScreen`, `PathFor(edge)`, `HostFor(node)`, `IsEditingLabel`, `LabelEditorForTests`. `NodeGraphEdgeStyleTests.TwoNodes()` is `internal static` and builds an 800x600 graph with nodes `a`/`b` and one straight edge `e`.
- There is **no** `ComboBoxTests` class and **no** existing test that touches `ScriptSchema`; Tasks 1, 3 and 6 create their classes.
- The committed script corpus reachable from this repo is the sibling modder checkout's `tests/fixtures/srhd` (5 `.rson` sources, 1 `.svr`, 7 `.scr`). `ScrReaderTests`' `ScrCorpus.FixtureFiles()` (`tests/Darkraise.Tests/Games/SpaceRanger/ScrReaderTests.cs:619-631`) is the existing precedent for locating it by walking up from `AppContext.BaseDirectory`; Task 6 reuses that walk for source documents and widens it through an environment variable.

---

### Task 0: Branch

**Files:**
- No files. Test: none.

**Interfaces:**
- Consumes: nothing.
- Produces: the branch every later task commits onto.

- [ ] **Step 1: Create the branch**

```bash
cd "D:/Repositories/Personal/darkraise-framework"
git checkout master
git checkout -b feat/script-schema-choices
git log --oneline -1
```

Expected: the branch exists at the tip of local `master` (`655c399b docs(nodegraph): canvas trim seams plan` at the time of writing). No commit.

---

### Task 1: `ComboBox.ItemTemplate` and `ComboBox.SelectedTemplate` (spec Framework seam 1)

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/ListBox.cs:17` and `:31-32` (make `ListBoxItemContext.Owner` nullable so a non-`ListBox` host can build the context)
- Modify: `src/Darkraise.Win32UI/Controls/ComboBox.cs:66` (new properties after `SelectionChanged`), `:337-352` (the trigger's selected-text branch in `OnPaintContent`), `:810-822` (the row text draw in `ComboBoxList.OnPaintContent`)
- Test: `tests/Darkraise.Tests/Win32UI/ComboBoxTemplateTests.cs` (create)

**Interfaces:**
- Consumes: `ListBoxItemContext` (`record struct` in `Darkraise.Win32UI.Controls` with `Index`, `Text`, `Bounds`, `IsSelected`, `IsHovered`, `Tokens`, `Foreground`); `ComboBox.SourceIndex(int)`, `ComboBox.VisibleItem(int)`, `ComboBox.Tokens`, `ComboBox.SelectedIndex`, `ComboBox.IsFiltering`.
- Produces:
  - `public Action<IDrawingContext, ListBoxItemContext>? ComboBox.ItemTemplate { get; set; }` — called once per visible dropdown row instead of the row's text draw. `Index` is the index into `ComboBox.Items` (the SOURCE index, so it stays correct under a `Searchable` filter), `Text` is that item's string, `Bounds` is the row's text rectangle, `IsSelected` is the current selection, `IsHovered` is the keyboard/mouse highlight, `Tokens` is the owner's theme tokens.
  - `public Action<IDrawingContext, Layout.Rectangle, int>? ComboBox.SelectedTemplate { get; set; }` — called by the closed trigger with the text rectangle and `SelectedIndex` instead of drawing the selected item's text. Not called while a search filter is active (the trigger shows the filter text then) and not called when nothing is selected (the placeholder still paints).
  - `ListBoxItemContext.Owner` becomes `internal ListBox? Owner { get; init; }` and `AddAction` becomes a no-op when it is null.
- The modder's `ScriptFieldEditors` (its plan's Task 3) sets both on the same `ComboBox` and reads `item.Index`, `item.Bounds`, `item.Foreground`, `item.Tokens`.

- [ ] **Step 1: Write the failing tests**

Create `tests/Darkraise.Tests/Win32UI/ComboBoxTemplateTests.cs`:

```csharp
namespace Darkraise.Tests.Win32UI;

using System.Collections.Generic;
using System.Linq;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using Xunit;

/// <summary>
/// The two painter seams the script node editor needs: a dropdown row and the closed trigger both
/// hand their slot to a delegate instead of drawing text, so a consumer can put an emblem beside a
/// label without reimplementing the control.
/// </summary>
[Collection("ThemeManager")]
public class ComboBoxTemplateTests
{
    public ComboBoxTemplateTests() => ThemeManager.Initialize();

    private static ComboBox Make()
    {
        var cb = new ComboBox();
        cb.Items.AddRange(["Alpha", "Bravo", "Charlie"]);
        return cb;
    }

    private static RecordingDrawingContext PaintTrigger(ComboBox cb)
    {
        var ctx = new RecordingDrawingContext();
        cb.OnPaintContent(ctx, new Rectangle(0, 0, 200, 32));
        return ctx;
    }

    private static RecordingDrawingContext PaintList(ComboBox cb)
    {
        var list = cb.CreateDropdownListForTest();
        var ctx = new RecordingDrawingContext();
        list.OnPaintContent(ctx, new Rectangle(0, 0, 200, 200));
        return ctx;
    }

    [Fact]
    public void BothTemplatesAreNullByDefault()
    {
        var cb = new ComboBox();

        Assert.Null(cb.ItemTemplate);
        Assert.Null(cb.SelectedTemplate);
    }

    [Fact]
    public void AnItemTemplatePaintsEveryRowAndSuppressesTheRowText()
    {
        var cb = Make();
        var seen = new List<ListBoxItemContext>();
        cb.ItemTemplate = (ctx, item) =>
        {
            seen.Add(item);
            ctx.FillRectangle(item.Bounds.X, item.Bounds.Y, item.Bounds.Width, item.Bounds.Height, item.Foreground);
        };

        var painted = PaintList(cb);

        Assert.Equal([0, 1, 2], seen.Select(s => s.Index));
        Assert.Equal(["Alpha", "Bravo", "Charlie"], seen.Select(s => s.Text));
        Assert.Equal(3, painted.Rects.Count(r => r.Op == "FillRectangle" && r.Color == ThemeManager.Current.Foreground));
        Assert.DoesNotContain(painted.Texts, t => t.Text == "Alpha");
    }

    [Fact]
    public void AnItemTemplateRowCarriesTheSelectionHighlightAndTokens()
    {
        var cb = Make();
        cb.SelectedIndex = 1;
        var seen = new List<ListBoxItemContext>();
        cb.ItemTemplate = (_, item) => seen.Add(item);

        PaintList(cb);

        Assert.Equal([false, true, false], seen.Select(s => s.IsSelected));
        Assert.Equal([false, true, false], seen.Select(s => s.IsHovered));
        Assert.All(seen, s => Assert.Same(ThemeManager.Current, s.Tokens));
        Assert.All(seen, s => Assert.Equal(ThemeManager.Current.ControlHeight, s.Bounds.Height));
    }

    [Fact]
    public void AFilteredRowReportsTheIndexIntoItemsNotTheRowIndex()
    {
        var cb = Make();
        cb.Searchable = true;
        cb.ApplyFilterForTest("r");
        var seen = new List<ListBoxItemContext>();
        cb.ItemTemplate = (_, item) => seen.Add(item);

        PaintList(cb);

        Assert.Equal([1, 2], seen.Select(s => s.Index));
        Assert.Equal(["Bravo", "Charlie"], seen.Select(s => s.Text));
    }

    [Fact]
    public void WithoutATemplateTheRowsStillDrawTheirText()
    {
        var painted = PaintList(Make());

        Assert.Contains(painted.Texts, t => t.Text == "Alpha");
        Assert.Contains(painted.Texts, t => t.Text == "Charlie");
    }

    [Fact]
    public void ASelectedTemplatePaintsTheClosedBoxAndSuppressesItsText()
    {
        var cb = Make();
        cb.SelectedIndex = 2;
        var slots = new List<(Rectangle Bounds, int Index)>();
        cb.SelectedTemplate = (ctx, bounds, index) =>
        {
            slots.Add((bounds, index));
            ctx.FillRectangle(bounds.X, bounds.Y, bounds.Width, bounds.Height, ThemeManager.Current.Primary.Base);
        };

        var painted = PaintTrigger(cb);

        var slot = Assert.Single(slots);
        Assert.Equal(2, slot.Index);
        Assert.True(slot.Bounds.Width > 0);
        Assert.Contains(painted.Rects, r => r.Op == "FillRectangle" && r.Color == ThemeManager.Current.Primary.Base);
        Assert.DoesNotContain(painted.Texts, t => t.Text == "Charlie");
    }

    [Fact]
    public void ASelectedTemplateLeavesThePlaceholderAndTheSearchFilterAlone()
    {
        var cb = Make();
        cb.Placeholder = "Pick one";
        int calls = 0;
        cb.SelectedTemplate = (_, _, _) => calls++;

        Assert.Contains(PaintTrigger(cb).Texts, t => t.Text == "Pick one");
        Assert.Equal(0, calls);

        cb.SelectedIndex = 0;
        cb.Searchable = true;
        cb.ApplyFilterForTest("ra");

        Assert.Contains(PaintTrigger(cb).Texts, t => t.Text == "ra");
        Assert.Equal(0, calls);
    }

    [Fact]
    public void WithoutASelectedTemplateTheClosedBoxStillDrawsItsText()
    {
        var cb = Make();
        cb.SelectedIndex = 0;

        Assert.Contains(PaintTrigger(cb).Texts, t => t.Text == "Alpha");
    }
}
```

- [ ] **Step 2: Run the tests to verify they fail**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~ComboBoxTemplateTests"; dotnet build-server shutdown`
Expected: build FAILS with `CS1061: 'ComboBox' does not contain a definition for 'ItemTemplate'` (and the same for `SelectedTemplate`).

- [ ] **Step 3: Let a non-`ListBox` host build a `ListBoxItemContext`**

In `src/Darkraise.Win32UI/Controls/ListBox.cs`, change the `Owner` member of `ListBoxItemContext` from

```csharp
    internal ListBox Owner { get; init; }
```

to

```csharp
    // Null when the row belongs to something that is not a ListBox — ComboBox's dropdown reuses
    // this context for its own rows, and it has no action regions to register.
    internal ListBox? Owner { get; init; }
```

and change `AddAction` from

```csharp
    public void AddAction(string actionId, float x, float y, float w, float h) =>
        Owner.RegisterAction(Index, actionId, x, y, w, h);
```

to

```csharp
    public void AddAction(string actionId, float x, float y, float w, float h) =>
        Owner?.RegisterAction(Index, actionId, x, y, w, h);
```

Nothing else changes in `ListBox.cs`: its own `ItemTemplate` call site at `:492` still sets `Owner = this`.

- [ ] **Step 4: Add the two properties**

In `src/Darkraise.Win32UI/Controls/ComboBox.cs`, immediately after `public event Action<int>? SelectionChanged;`:

```csharp
    /// <summary>
    /// Custom painter for each dropdown row, the same delegate shape <see cref="ListBox.ItemTemplate"/>
    /// takes. When set it replaces the row's text draw; the highlight, selection fill, check glyph and
    /// scrollbar still paint underneath it. <see cref="ListBoxItemContext.Index"/> is the index into
    /// <see cref="Items"/>, not the on-screen row, so a caller's parallel list stays aligned while a
    /// <see cref="Searchable"/> filter is active.
    /// </summary>
    public Action<IDrawingContext, ListBoxItemContext>? ItemTemplate { get; set; }

    /// <summary>
    /// Custom painter for the closed trigger, called with the text slot and <see cref="SelectedIndex"/>.
    /// It replaces the selected item's text only: the placeholder still paints when nothing is
    /// selected, and a live search filter still shows what is being typed.
    /// </summary>
    public Action<IDrawingContext, Layout.Rectangle, int>? SelectedTemplate { get; set; }
```

- [ ] **Step 5: Use `SelectedTemplate` in the trigger**

In the same file, inside `OnPaintContent`, replace the `else if (SelectedItem is { } text)` branch (the whole `Renderer.DrawText` call for the selected item) with:

```csharp
        else if (SelectedTemplate is { } selected && _selectedIndex >= 0)
        {
            selected(ctx, new Layout.Rectangle(textX, contentArea.Y, (int)textW, h), _selectedIndex);
        }
        else if (SelectedItem is { } text)
        {
            Renderer.DrawText(
                ctx,
                text,
                Tokens.Foreground,
                textX,
                contentArea.Y,
                textW,
                h,
                Tokens.FontSizeMd,
                Tokens.FontWeightNormal,
                hAlign: 0,
                vAlign: 1
            );
        }
```

The `if (IsFiltering)` branch above it and the `else if (!string.IsNullOrEmpty(Placeholder))` branch below it are unchanged.

- [ ] **Step 6: Forward `ItemTemplate` to the dropdown rows**

In the same file, inside `ComboBoxList.OnPaintContent`, replace the `ThemeRenderer.Instance.DrawText(...)` call that draws `_owner.VisibleItem(i)` with:

```csharp
                var textSlot = new Layout.Rectangle(
                    contentArea.X + padding,
                    itemY,
                    (int)(w - padding * 2 - reserve - checkReserve),
                    itemHeight
                );

                if (_owner.ItemTemplate is { } template)
                {
                    template(
                        ctx,
                        new ListBoxItemContext
                        {
                            Index = _owner.SourceIndex(i),
                            Text = _owner.VisibleItem(i),
                            Bounds = textSlot,
                            IsSelected = isSelected,
                            IsHovered = isHighlighted,
                            Tokens = tokens,
                        }
                    );
                }
                else
                {
                    ThemeRenderer.Instance.DrawText(
                        ctx,
                        _owner.VisibleItem(i),
                        tokens.Foreground,
                        textSlot.X,
                        textSlot.Y,
                        textSlot.Width,
                        textSlot.Height,
                        tokens.FontSizeMd,
                        tokens.FontWeightNormal,
                        hAlign: 0,
                        vAlign: 1
                    );
                }
```

`Owner` is deliberately not set — the row has no `ListBox` behind it, which is what Step 3 made legal.

- [ ] **Step 7: Run the tests to verify they pass**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~ComboBox"; dotnet build-server shutdown`
Expected: PASS, including the pre-existing `ComboBoxSearchTests`, `ComboBoxInvalidBusyTests` and `ComboBoxMaxVisibleItemsTests`.

- [ ] **Step 8: Run the ListBox and file-browser tests, which share the context type**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~ListBox|FullyQualifiedName~FileBrowser"; dotnet build-server shutdown`
Expected: PASS. `FileBrowserView.DrawEntry` (`src/Darkraise.Win32UI/Dialogs/FileBrowserView.cs:1139`) is the only production `ItemTemplate` that calls `AddAction`, and it always runs with a real `ListBox` owner.

- [ ] **Step 9: Commit**

```bash
cd "D:/Repositories/Personal/darkraise-framework"
csharpier format .
git add src/Darkraise.Win32UI/Controls/ComboBox.cs src/Darkraise.Win32UI/Controls/ListBox.cs tests/Darkraise.Tests/Win32UI/ComboBoxTemplateTests.cs
git commit -m "feat(combobox): add item and selection templates"
```

---

### Task 2: Public hover and `EdgeActivated` (spec Framework seams 2 and 3)

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Hover.cs:12-14` (two accessors from `internal` to `public`)
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Interaction.cs:77` (new event beside `NodeActivated`) and `:96-117` (`OnMouseDoubleClick`)
- Test: `tests/Darkraise.Tests/Win32UI/NodeGraphLabelEditTests.cs` (append)

**Interfaces:**
- Consumes: `GraphEdgeEventArgs(GraphEdge edge)` (`src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraphEvents.cs:127`); `NodeGraph.EdgeAt(float, float)`; `NodeGraph.NodeAt`; `Options.Interaction.Interactive`; `BeginLabelEdit`.
- Produces:
  - `public GraphNode? NodeGraph.HoveredNode { get; }` and `public GraphEdge? NodeGraph.HoveredEdge { get; }` (were `internal`; `HoveredHandle`, `HoveredConnectNode` and `HoveredOverlayControl` stay `internal`).
  - `public event EventHandler<GraphEdgeEventArgs>? NodeGraph.EdgeActivated;` — raised from `OnMouseDoubleClick` when a left double-click lands on an edge whose `LabelEditable` is false, the mirror of `NodeActivated` for nodes. An edge with `LabelEditable = true` still opens the label editor and raises nothing.
- The modder's `ScriptGraphView` subscribes to `EdgeActivated` and reads `HoveredNode` from `HoverChanged`.

- [ ] **Step 1: Write the failing tests**

Append inside the `NodeGraphLabelEditTests` class in `tests/Darkraise.Tests/Win32UI/NodeGraphLabelEditTests.cs`, before its closing brace:

```csharp
    /// <summary>
    /// The edge mirror of NodeActivated. A canvas that wants a dialog rather than an inline rename
    /// turns LabelEditable off and gets the gesture reported instead of consumed.
    /// </summary>
    [Fact]
    public void DoubleClickingANonEditableEdgeRaisesEdgeActivated()
    {
        var graph = NodeGraphEdgeStyleTests.TwoNodes();
        graph.SetDragThresholdForTests(4, 4);
        var edge = graph.Edges["e"]!;
        edge.Label = "flow";
        edge.LabelEditable = false;
        var anchor = graph.GraphToScreen(graph.PathFor(edge)!.LabelAnchor.X, graph.PathFor(edge)!.LabelAnchor.Y);
        GraphEdge? raised = null;
        graph.EdgeActivated += (_, e) => raised = e.Edge;

        graph.OnMouseDownForTests(MouseButton.Left, (int)anchor.X, (int)anchor.Y);
        graph.OnMouseDoubleClickForTests(MouseButton.Left, (int)anchor.X, (int)anchor.Y);

        Assert.Same(edge, raised);
        Assert.False(graph.IsEditingLabel);
    }

    [Fact]
    public void DoubleClickingAnEditableEdgeEditsItAndRaisesNothing()
    {
        var graph = NodeGraphEdgeStyleTests.TwoNodes();
        graph.SetDragThresholdForTests(4, 4);
        var edge = graph.Edges["e"]!;
        edge.Label = "flow";
        edge.LabelEditable = true;
        var anchor = graph.GraphToScreen(graph.PathFor(edge)!.LabelAnchor.X, graph.PathFor(edge)!.LabelAnchor.Y);
        int raised = 0;
        graph.EdgeActivated += (_, _) => raised++;

        graph.OnMouseDownForTests(MouseButton.Left, (int)anchor.X, (int)anchor.Y);
        graph.OnMouseDoubleClickForTests(MouseButton.Left, (int)anchor.X, (int)anchor.Y);

        Assert.True(graph.IsEditingLabel);
        Assert.Equal(0, raised);
    }

    [Fact]
    public void ADoubleClickOnBlankCanvasRaisesNoEdgeActivation()
    {
        var graph = NodeGraphEdgeStyleTests.TwoNodes();
        graph.SetDragThresholdForTests(4, 4);
        graph.Edges["e"]!.LabelEditable = false;
        int raised = 0;
        graph.EdgeActivated += (_, _) => raised++;

        graph.OnMouseDownForTests(MouseButton.Left, 700, 500);
        graph.OnMouseDoubleClickForTests(MouseButton.Left, 700, 500);

        Assert.Equal(0, raised);
    }

    /// <summary>
    /// The hover pair is what a consumer's hover card reads when HoverChanged fires. Reflection is
    /// the only honest check: this assembly is a friend, so an internal accessor would compile here
    /// just as happily, and Type.GetProperty with default bindings finds public members only.
    /// </summary>
    [Fact]
    public void TheHoveredNodeAndEdgeArePubliclyReadable()
    {
        Assert.NotNull(typeof(NodeGraph).GetProperty("HoveredNode"));
        Assert.NotNull(typeof(NodeGraph).GetProperty("HoveredEdge"));

        var graph = NodeGraphEdgeStyleTests.TwoNodes();
        Assert.Null(graph.HoveredNode);
        Assert.Null(graph.HoveredEdge);
    }
```

- [ ] **Step 2: Run the tests to verify they fail**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~NodeGraphLabelEditTests"; dotnet build-server shutdown`
Expected: build FAILS with `CS1061: 'NodeGraph' does not contain a definition for 'EdgeActivated'`.

- [ ] **Step 3: Make the hover accessors public**

In `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Hover.cs`, change

```csharp
    internal GraphNode? HoveredNode => _hoveredNode;

    internal GraphEdge? HoveredEdge => _hoveredEdge;
```

to

```csharp
    /// <summary>The node under the pointer, or null. Read it from <see cref="HoverChanged"/>.</summary>
    public GraphNode? HoveredNode => _hoveredNode;

    /// <summary>The edge under the pointer, or null when a node claimed the point or it was blank.</summary>
    public GraphEdge? HoveredEdge => _hoveredEdge;
```

Leave `HoveredHandle`, `HoveredConnectNode` and `HoveredOverlayControl` internal.

- [ ] **Step 4: Declare `EdgeActivated`**

In `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Interaction.cs`, immediately after the `NodeActivated` declaration:

```csharp
    /// <summary>
    /// Raised when an edge that is not label-editable is double-clicked — the mirror of
    /// <see cref="NodeActivated"/>. An editable edge opens the inline label editor instead, so a
    /// consumer picks between the two by setting <see cref="GraphEdge.LabelEditable"/>.
    /// </summary>
    public event EventHandler<GraphEdgeEventArgs>? EdgeActivated;
```

- [ ] **Step 5: Route the double-click**

In the same file, replace the edge branch inside `OnMouseDoubleClick`

```csharp
            if (EdgeAt(x, y) is { LabelEditable: true } editableEdge)
            {
                BeginLabelEdit(editableEdge);
                return;
            }
```

with

```csharp
            if (EdgeAt(x, y) is { } edge)
            {
                if (edge.LabelEditable)
                {
                    BeginLabelEdit(edge);
                }
                else
                {
                    EdgeActivated?.Invoke(this, new GraphEdgeEventArgs(edge));
                }

                return;
            }
```

`Control.OnMouseDoubleClick` is an empty virtual (`src/Darkraise.Win32UI/Controls/Control.cs:1249`), so returning early on a non-editable edge drops nothing.

- [ ] **Step 6: Run the tests to verify they pass**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~NodeGraph"; dotnet build-server shutdown`
Expected: PASS across every `NodeGraph*` class.

- [ ] **Step 7: Commit**

```bash
cd "D:/Repositories/Personal/darkraise-framework"
csharpier format .
git add src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Hover.cs src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Interaction.cs tests/Darkraise.Tests/Win32UI/NodeGraphLabelEditTests.cs
git commit -m "feat(nodegraph): public hover and EdgeActivated"
```

---

### Task 3: `ScriptChoice`, the three field kinds and the dependency properties (spec "Schema")

**Files:**
- Modify: `src/Darkraise/Games/SpaceRanger/Res/Formats/ScriptSource/Schema/ScriptSchema.cs:11-33` (`ScriptFieldKind`) and `:43-64` (`ScriptField`)
- Test: `tests/Darkraise.Tests/Games/SpaceRanger/ScriptSchemaTests.cs` (create)

**Interfaces:**
- Consumes: nothing new.
- Produces, all in namespace `Darkraise.Games.SpaceRanger.Res.Formats.ScriptSource.Schema`:
  - `ScriptFieldKind.Choice`, `ScriptFieldKind.Flags`, `ScriptFieldKind.Catalog`.
  - `public sealed record ScriptChoice(int Value, string Key, string LabelEn, string? LabelRu, string? Icon)`.
  - `ScriptField` init-only properties `Choices` (`IReadOnlyList<ScriptChoice>?`), `Bits` (`IReadOnlyList<ScriptChoice>?`), `Category` (`string?`), `OptionsBy` (`string?`), `ChoicesBy` (`IReadOnlyDictionary<int, IReadOnlyList<ScriptChoice>>?`), `RefTypeBy` (`IReadOnlyDictionary<int, string>?`), `Section` (`string?`).
- Tasks 4, 5 and 6 and the whole modder half consume these names.

- [ ] **Step 1: Write the failing test**

Create `tests/Darkraise.Tests/Games/SpaceRanger/ScriptSchemaTests.cs`:

```csharp
namespace Darkraise.Tests.Games.SpaceRanger;

using System.Collections.Generic;
using System.Linq;
using Darkraise.Games.SpaceRanger.Res.Formats.ScriptSource.Schema;
using Xunit;

/// <summary>
/// The declarative half of the script editor: what an integer field MEANS (a choice table, a bit
/// table, an open catalog) and what it DEPENDS on (a sibling that picks the option table or the
/// object type a reference may point at).
/// </summary>
public class ScriptSchemaTests
{
    [Fact]
    public void AChoiceCarriesAValueAKeyAndBothLabels()
    {
        var choice = new ScriptChoice(3, "Fei", "Fei", "Фэяне", "Race/2EmFei");

        Assert.Equal(3, choice.Value);
        Assert.Equal("Fei", choice.Key);
        Assert.Equal("Fei", choice.LabelEn);
        Assert.Equal("Фэяне", choice.LabelRu);
        Assert.Equal("Race/2EmFei", choice.Icon);
        Assert.Null((choice with { LabelRu = null }).LabelRu);
    }

    [Fact]
    public void AFieldCarriesItsChoicesBitsAndCategory()
    {
        var table = new List<ScriptChoice> { new(0, "Free", "Free", null, null) };

        var choice = new ScriptField("Place.Type", "Type", ScriptFieldKind.Choice) { Choices = table };
        var flags = new ScriptField("Race", "Race", ScriptFieldKind.Flags) { Bits = table };
        var catalog = new ScriptField("Useless", "Useless item", ScriptFieldKind.Catalog) { Category = "useless" };

        Assert.Same(table, choice.Choices);
        Assert.Same(table, flags.Bits);
        Assert.Equal("useless", catalog.Category);
    }

    [Fact]
    public void AFieldCarriesItsDependenciesAndSection()
    {
        var byClass = new Dictionary<int, IReadOnlyList<ScriptChoice>>
        {
            [0] = [new(0, "FuelTanks", "FuelTanks", null, null)],
        };

        var field = new ScriptField("Item.Type", "Item type", ScriptFieldKind.Choice)
        {
            OptionsBy = "Class",
            ChoicesBy = byClass,
            RefTypeBy = new Dictionary<int, string> { [1] = "TPlace" },
            Section = "Cargo",
        };

        Assert.Equal("Class", field.OptionsBy);
        Assert.Single(field.ChoicesBy!);
        Assert.Equal("TPlace", field.RefTypeBy![1]);
        Assert.Equal("Cargo", field.Section);
    }

    [Fact]
    public void AFieldWithNoExtrasLeavesEveryNewMemberNull()
    {
        var field = new ScriptField("Count", "Count", ScriptFieldKind.Int);

        Assert.Null(field.Choices);
        Assert.Null(field.Bits);
        Assert.Null(field.Category);
        Assert.Null(field.OptionsBy);
        Assert.Null(field.ChoicesBy);
        Assert.Null(field.RefTypeBy);
        Assert.Null(field.Section);
    }
}
```

- [ ] **Step 2: Run the test to verify it fails**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~ScriptSchemaTests"; dotnet build-server shutdown`
Expected: build FAILS with `CS0246: The type or namespace name 'ScriptChoice' could not be found`.

- [ ] **Step 3: Add the three kinds**

In `src/Darkraise/Games/SpaceRanger/Res/Formats/ScriptSource/Schema/ScriptSchema.cs`, inside `ScriptFieldKind`, after the `AttackTargets` member:

```csharp
    /// <summary>An integer enumeration. The stored value is the integer; <see cref="ScriptField.Choices"/>
    /// names them.</summary>
    Choice,

    /// <summary>A bitmask whose bit 0 is a "Use" flag. <see cref="ScriptField.Bits"/> names the rest by
    /// 1-based bit index; a bit with no entry is preserved and shown as its number.</summary>
    Flags,

    /// <summary>An open sysname set — text storage, free text allowed, with
    /// <see cref="ScriptField.Category"/> naming the catalog that suggests values.</summary>
    Catalog,
```

- [ ] **Step 4: Add `ScriptChoice` and the field properties**

In the same file, directly above `public sealed record ScriptField(...)`:

```csharp
/// <summary>
/// One named value of a <see cref="ScriptFieldKind.Choice"/> field, or one bit of a
/// <see cref="ScriptFieldKind.Flags"/> field. <paramref name="Value"/> is the stored integer for a
/// choice and the 1-BASED BIT INDEX for a flag. <paramref name="Key"/> is the stable identifier the
/// game's own data uses; the two labels are what a person reads, and <paramref name="Icon"/> is an
/// atlas key or null.
/// </summary>
public sealed record ScriptChoice(int Value, string Key, string LabelEn, string? LabelRu, string? Icon);
```

Then, inside `ScriptField`, after the `TypedBy` property:

```csharp
    /// <summary>Named values for <see cref="ScriptFieldKind.Choice"/>. Null when
    /// <see cref="ChoicesBy"/> supplies the table instead.</summary>
    public IReadOnlyList<ScriptChoice>? Choices { get; init; }

    /// <summary>Named bits for <see cref="ScriptFieldKind.Flags"/>, by 1-based index. Bit 0 is the
    /// Use flag and is never listed.</summary>
    public IReadOnlyList<ScriptChoice>? Bits { get; init; }

    /// <summary>The catalog a <see cref="ScriptFieldKind.Catalog"/> field draws suggestions from —
    /// <c>useless</c>, <c>hull</c>, <c>micromodule</c>, <c>artefact</c> or <c>goods</c>.</summary>
    public string? Category { get; init; }

    /// <summary>The sibling field whose value selects this field's option table out of
    /// <see cref="ChoicesBy"/>. Only <c>TItem.Item.Type</c> uses it, keyed on <c>Class</c>.</summary>
    public string? OptionsBy { get; init; }

    /// <summary>One option table per value of the <see cref="OptionsBy"/> sibling.</summary>
    public IReadOnlyDictionary<int, IReadOnlyList<ScriptChoice>>? ChoicesBy { get; init; }

    /// <summary>
    /// For an <see cref="ScriptFieldKind.ObjectRef"/>, the object <c>Type</c> the reference may point
    /// at per value of the <see cref="PresentWhen"/> sibling — the original forms fill the target list
    /// from the movement kind or the place type rather than offering every object. A value with no
    /// entry falls back to <see cref="RefType"/>, and null there means any object.
    /// </summary>
    public IReadOnlyDictionary<int, string>? RefTypeBy { get; init; }

    /// <summary>A heading the editor groups this field under. Presence is still
    /// <see cref="PresentWhen"/>; a section is only layout.</summary>
    public string? Section { get; init; }
```

- [ ] **Step 5: Run the test to verify it passes**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~ScriptSchemaTests"; dotnet build-server shutdown`
Expected: PASS (4 tests).

- [ ] **Step 6: Commit**

```bash
cd "D:/Repositories/Personal/darkraise-framework"
csharpier format .
git add src/Darkraise/Games/SpaceRanger/Res/Formats/ScriptSource/Schema/ScriptSchema.cs tests/Darkraise.Tests/Games/SpaceRanger/ScriptSchemaTests.cs
git commit -m "feat(script): add Choice, Flags and Catalog kinds"
```

---

### Task 4: `ScriptValueTables` (spec "Value tables")

**Files:**
- Create: `src/Darkraise/Games/SpaceRanger/Res/Formats/ScriptSource/Schema/ScriptValueTables.cs`
- Test: `tests/Darkraise.Tests/Games/SpaceRanger/ScriptSchemaTests.cs` (append)

**Interfaces:**
- Consumes: `ScriptChoice` (Task 3).
- Produces `public static class ScriptValueTables` with these members, every one an
  `IReadOnlyList<ScriptChoice>` except `ItemTypeByClass`:
  `Race`, `Owner`, `OwnerIndex`, `Economy`, `Government`, `ShipType`, `ItemClass`, `EquipmentType`,
  `WeaponType`, `GoodsType`, `ArtifactType`, `Move`, `PlaceType`, `EtherType`, `Weapon`, `CargoHook`,
  `Relation`, and
  `public static IReadOnlyDictionary<int, IReadOnlyList<ScriptChoice>> ItemTypeByClass { get; }`
  keyed `0 → EquipmentType`, `1 → WeaponType`, `2 → GoodsType`, `3 → ArtifactType`.
  `Race`, `Owner`, `Economy`, `Government` and `ShipType` are BIT tables (`Value` = 1-based bit
  index); the rest are VALUE tables (`Value` = the stored integer). Task 5 wires them into
  `ScriptSchema`; Task 6 checks them against the corpus.

Sources for every row, all verified 2026-09-02: `Form_Planet.pas:360-387` (Race, Owner, Economy, Government bit indices), `Form_StarShip.pas:280-282` and `:380-415` (ship type bit indices and labels), `Form_Item.dfm` and `Form_Item.pas:186-190` (class, equipment, weapon, goods, artefact, owner index), `Form_State.dfm:78-93` (Move), `Form_Place.dfm:330-345` (place type), `Form_Ether.dfm:97-112` (ether type), `Form_StarShip.dfm:118-147` (Weapon, CargoHook), `Form_GroupLink.dfm:82-96` (Relation), the modding reference §8.1 and §8.3, and `ScriptItemCatalog.g.cs:336-342` for the seven Russian race names.

- [ ] **Step 1: Write the failing tests**

Append inside the `ScriptSchemaTests` class in `tests/Darkraise.Tests/Games/SpaceRanger/ScriptSchemaTests.cs`, before its closing brace:

```csharp
    private static ScriptChoice At(IReadOnlyList<ScriptChoice> table, int value) =>
        Assert.Single(table, c => c.Value == value);

    [Fact]
    public void EveryTableIsUniqueByValueAndByKey()
    {
        var tables = new Dictionary<string, IReadOnlyList<ScriptChoice>>
        {
            ["Race"] = ScriptValueTables.Race,
            ["Owner"] = ScriptValueTables.Owner,
            ["OwnerIndex"] = ScriptValueTables.OwnerIndex,
            ["Economy"] = ScriptValueTables.Economy,
            ["Government"] = ScriptValueTables.Government,
            ["ShipType"] = ScriptValueTables.ShipType,
            ["ItemClass"] = ScriptValueTables.ItemClass,
            ["EquipmentType"] = ScriptValueTables.EquipmentType,
            ["WeaponType"] = ScriptValueTables.WeaponType,
            ["GoodsType"] = ScriptValueTables.GoodsType,
            ["ArtifactType"] = ScriptValueTables.ArtifactType,
            ["Move"] = ScriptValueTables.Move,
            ["PlaceType"] = ScriptValueTables.PlaceType,
            ["EtherType"] = ScriptValueTables.EtherType,
            ["Weapon"] = ScriptValueTables.Weapon,
            ["CargoHook"] = ScriptValueTables.CargoHook,
            ["Relation"] = ScriptValueTables.Relation,
        };

        foreach ((string name, var table) in tables)
        {
            Assert.NotEmpty(table);
            Assert.Equal(table.Count, table.Select(c => c.Value).Distinct().Count());
            Assert.Equal(table.Count, table.Select(c => c.Key).Distinct().Count());
            Assert.All(table, c => Assert.False(string.IsNullOrWhiteSpace(c.LabelEn), $"{name} value {c.Value}"));
        }
    }

    [Fact]
    public void TheBitTablesStartAtOneBecauseBitZeroIsTheUseFlag()
    {
        foreach (var table in new[]
        {
            ScriptValueTables.Race,
            ScriptValueTables.Owner,
            ScriptValueTables.Economy,
            ScriptValueTables.Government,
            ScriptValueTables.ShipType,
        })
        {
            Assert.All(table, c => Assert.InRange(c.Value, 1, 31));
        }

        Assert.Equal([1, 2, 3, 4, 5], ScriptValueTables.Race.Select(c => c.Value));
        Assert.Equal(Enumerable.Range(1, 8), ScriptValueTables.Owner.Select(c => c.Value));
        Assert.Equal([1, 2, 3], ScriptValueTables.Economy.Select(c => c.Value));
        Assert.Equal(Enumerable.Range(1, 5), ScriptValueTables.Government.Select(c => c.Value));
        Assert.Equal(Enumerable.Range(1, 30), ScriptValueTables.ShipType.Select(c => c.Value));
    }

    [Fact]
    public void TheRaceAndOwnerBitsCarryEmblemsAndRussianNames()
    {
        Assert.Equal("Race/2EmMaloc", At(ScriptValueTables.Race, 1).Icon);
        Assert.Equal("Малоки", At(ScriptValueTables.Race, 1).LabelRu);
        Assert.Equal("Gaal", At(ScriptValueTables.Race, 5).LabelEn);

        Assert.Equal("Kling", At(ScriptValueTables.Owner, 6).LabelEn);
        Assert.Equal("Race/2EmNone", At(ScriptValueTables.Owner, 7).Icon);
        Assert.Equal("ByPlayer", At(ScriptValueTables.Owner, 8).Key);
        Assert.Null(At(ScriptValueTables.Owner, 8).Icon);
    }

    [Fact]
    public void TheShipTypeBitsFollowTheClanMajorOrderOfTheOriginalForm()
    {
        Assert.Equal("Ranger", At(ScriptValueTables.ShipType, 1).LabelEn);
        Assert.Equal("Diplomat", At(ScriptValueTables.ShipType, 6).LabelEn);
        Assert.Equal("K0 Blazer", At(ScriptValueTables.ShipType, 7).LabelEn);
        Assert.Equal("K5 Blazer", At(ScriptValueTables.ShipType, 12).LabelEn);
        Assert.Equal("K0 Keller", At(ScriptValueTables.ShipType, 13).LabelEn);
        Assert.Equal("K5 Keller", At(ScriptValueTables.ShipType, 18).LabelEn);
        Assert.Equal("K0 Terron", At(ScriptValueTables.ShipType, 19).LabelEn);
        Assert.Equal("K5 Terron", At(ScriptValueTables.ShipType, 24).LabelEn);
        Assert.Equal("Tranclucator", At(ScriptValueTables.ShipType, 25).LabelEn);
        Assert.Equal("Bit 26", At(ScriptValueTables.ShipType, 26).LabelEn);
        Assert.Equal("Bit 30", At(ScriptValueTables.ShipType, 30).LabelEn);
    }

    [Fact]
    public void TheItemTypeTableIsChosenByClass()
    {
        Assert.Equal([0, 1, 2, 3], ScriptValueTables.ItemTypeByClass.Keys.Order());
        Assert.Same(ScriptValueTables.EquipmentType, ScriptValueTables.ItemTypeByClass[0]);
        Assert.Same(ScriptValueTables.WeaponType, ScriptValueTables.ItemTypeByClass[1]);
        Assert.Same(ScriptValueTables.GoodsType, ScriptValueTables.ItemTypeByClass[2]);
        Assert.Same(ScriptValueTables.ArtifactType, ScriptValueTables.ItemTypeByClass[3]);

        Assert.Equal(Enumerable.Range(0, 6), ScriptValueTables.ItemClass.Select(c => c.Value));
        Assert.Equal("Unknown", At(ScriptValueTables.ItemClass, 5).LabelEn);
        Assert.Equal(Enumerable.Range(0, 7), ScriptValueTables.EquipmentType.Select(c => c.Value));
        Assert.Equal("DefGenerator", At(ScriptValueTables.EquipmentType, 6).LabelEn);
        Assert.Equal(Enumerable.Range(0, 18), ScriptValueTables.WeaponType.Select(c => c.Value));
        Assert.Equal("Photon gun", At(ScriptValueTables.WeaponType, 0).LabelEn);
        Assert.Equal("Eyes of Machpella", At(ScriptValueTables.WeaponType, 14).LabelEn);
        Assert.Equal("Weapon 18", At(ScriptValueTables.WeaponType, 17).LabelEn);
        Assert.Equal(Enumerable.Range(0, 10), ScriptValueTables.GoodsType.Select(c => c.Value));
        Assert.Equal("Protoplasm", At(ScriptValueTables.GoodsType, 9).LabelEn);
        Assert.Equal(Enumerable.Range(0, 31), ScriptValueTables.ArtifactType.Select(c => c.Value));
        Assert.Equal("ArtefactHull", At(ScriptValueTables.ArtifactType, 0).LabelEn);
        Assert.Equal("ArtefactTranclucator", At(ScriptValueTables.ArtifactType, 15).LabelEn);
        Assert.Equal("Artefact 30", At(ScriptValueTables.ArtifactType, 30).LabelEn);
    }

    [Fact]
    public void TheSmallValueTablesMatchTheirForms()
    {
        Assert.Equal(Enumerable.Range(0, 6), ScriptValueTables.Move.Select(c => c.Value));
        Assert.Equal("Landing", At(ScriptValueTables.Move, 4).LabelEn);
        Assert.Equal("Free", At(ScriptValueTables.Move, 5).LabelEn);

        Assert.Equal(Enumerable.Range(0, 7), ScriptValueTables.PlaceType.Select(c => c.Value));
        Assert.Equal("From group", At(ScriptValueTables.PlaceType, 5).LabelEn);
        Assert.Equal("Type 6", At(ScriptValueTables.PlaceType, 6).LabelEn);

        Assert.Equal(Enumerable.Range(0, 6), ScriptValueTables.EtherType.Select(c => c.Value));
        Assert.Equal("QuestCancel", At(ScriptValueTables.EtherType, 5).LabelEn);

        Assert.Equal(["Any", "Yes", "No"], ScriptValueTables.Weapon.Select(c => c.LabelEn));
        Assert.Equal(Enumerable.Range(0, 8), ScriptValueTables.CargoHook.Select(c => c.Value));
        Assert.Equal("Any", At(ScriptValueTables.CargoHook, 0).LabelEn);
        Assert.Equal("7", At(ScriptValueTables.CargoHook, 7).LabelEn);

        Assert.Equal(["War", "Bad", "Normal", "Good", "Best", "No change"], ScriptValueTables.Relation.Select(c => c.LabelEn));

        Assert.Equal(Enumerable.Range(0, 8), ScriptValueTables.OwnerIndex.Select(c => c.Value));
        Assert.Equal("None", At(ScriptValueTables.OwnerIndex, 6).LabelEn);
        Assert.Equal("PirateClan", At(ScriptValueTables.OwnerIndex, 7).Key);
    }
```

- [ ] **Step 2: Run the tests to verify they fail**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~ScriptSchemaTests"; dotnet build-server shutdown`
Expected: build FAILS with `CS0103: The name 'ScriptValueTables' does not exist in the current context`.

- [ ] **Step 3: Write the value tables**

Create `src/Darkraise/Games/SpaceRanger/Res/Formats/ScriptSource/Schema/ScriptValueTables.cs`:

```csharp
namespace Darkraise.Games.SpaceRanger.Res.Formats.ScriptSource.Schema;

using System.Collections.Generic;

/// <summary>
/// Every enumeration and bitmask a script payload stores as a bare integer, transcribed from the
/// 2004 RScript forms that authored the corpus (<c>Form_Planet</c>, <c>Form_StarShip</c>,
/// <c>Form_Item</c>, <c>Form_State</c>, <c>Form_Place</c>, <c>Form_Ether</c>, <c>Form_GroupLink</c>)
/// and cross-checked against the modding reference's §8.1 and §8.3.
/// <para/>
/// Two conventions run through the file. In a BIT table (<see cref="Race"/>, <see cref="Owner"/>,
/// <see cref="Economy"/>, <see cref="Government"/>, <see cref="ShipType"/>) a
/// <see cref="ScriptChoice.Value"/> is the 1-based bit index, because bit 0 of each of those masks
/// is a "Use" flag rather than a member. In every other table it is the stored integer.
/// <para/>
/// Russian labels exist only for the seven race and owner names, which are the game's own strings.
/// The 2004 tool is English-only and no other Russian source is in reach; the rest stay null until
/// a later sub-project overlays Lang data.
/// </summary>
public static class ScriptValueTables
{
    /// <summary>Planet race bits. Form_Planet.pas:360-365.</summary>
    public static IReadOnlyList<ScriptChoice> Race { get; } =
        [
            new(1, "Maloc", "Maloc", "Малоки", "Race/2EmMaloc"),
            new(2, "Peleng", "Peleng", "Пеленги", "Race/2EmPeleng"),
            new(3, "People", "People", "Люди", "Race/2EmPeople"),
            new(4, "Fei", "Fei", "Фэяне", "Race/2EmFei"),
            new(5, "Gaal", "Gaal", "Гаальцы", "Race/2EmGaal"),
        ];

    /// <summary>
    /// Owner bits on TPlanet, TStarShip and TGroup — the race bits plus Kling, None and ByPlayer.
    /// Form_Planet.pas:367-375. The ship and group forms leave bit 7 (None) off their page, but the
    /// mask is the same one, so the table is shared.
    /// </summary>
    public static IReadOnlyList<ScriptChoice> Owner { get; } =
        [
            new(1, "Maloc", "Maloc", "Малоки", "Race/2EmMaloc"),
            new(2, "Peleng", "Peleng", "Пеленги", "Race/2EmPeleng"),
            new(3, "People", "People", "Люди", "Race/2EmPeople"),
            new(4, "Fei", "Fei", "Фэяне", "Race/2EmFei"),
            new(5, "Gaal", "Gaal", "Гаальцы", "Race/2EmGaal"),
            new(6, "Kling", "Kling", "Доминаторы", "Race/2EmKling"),
            new(7, "None", "None", "Неизвестно", "Race/2EmNone"),
            new(8, "ByPlayer", "As player", null, null),
        ];

    /// <summary>TItem.Owner is an INDEX, not a mask. Modding reference §8.1.</summary>
    public static IReadOnlyList<ScriptChoice> OwnerIndex { get; } =
        [
            new(0, "Maloc", "Maloc", "Малоки", "Race/2EmMaloc"),
            new(1, "Peleng", "Peleng", "Пеленги", "Race/2EmPeleng"),
            new(2, "People", "People", "Люди", "Race/2EmPeople"),
            new(3, "Fei", "Fei", "Фэяне", "Race/2EmFei"),
            new(4, "Gaal", "Gaal", "Гаальцы", "Race/2EmGaal"),
            new(5, "Kling", "Kling", "Доминаторы", "Race/2EmKling"),
            new(6, "None", "None", "Неизвестно", "Race/2EmNone"),
            new(7, "PirateClan", "Pirate clan", null, null),
        ];

    /// <summary>Planet economy bits. Form_Planet.pas:377-380.</summary>
    public static IReadOnlyList<ScriptChoice> Economy { get; } =
        [
            new(1, "Agricultural", "Agricultural", null, null),
            new(2, "Industrial", "Industrial", null, null),
            new(3, "Mixed", "Mixed", null, null),
        ];

    /// <summary>Planet government bits. Form_Planet.pas:382-387.</summary>
    public static IReadOnlyList<ScriptChoice> Government { get; } =
        [
            new(1, "Anarchy", "Anarchy", null, null),
            new(2, "Dictatorship", "Dictatorship", null, null),
            new(3, "Monarchy", "Monarchy", null, null),
            new(4, "Republic", "Republic", null, null),
            new(5, "Democracy", "Democracy", null, null),
        ];

    /// <summary>
    /// Ship.Type and Group.Type share one mask. Bits 1-25 from Form_StarShip.pas:390-415 and its
    /// Info label array at :281; the six Dominator tiers run clan-major (all six Blazers, then
    /// Keller, then Terron). Bits 26-30 appear in HD values with no known meaning, so they carry
    /// their own number as a label rather than a guess.
    /// </summary>
    public static IReadOnlyList<ScriptChoice> ShipType { get; } =
        [
            new(1, "Ranger", "Ranger", null, null),
            new(2, "Warrior", "Warrior", null, null),
            new(3, "Pirate", "Pirate", null, null),
            new(4, "Transport", "Transport", null, null),
            new(5, "Liner", "Liner", null, null),
            new(6, "Diplomat", "Diplomat", null, null),
            new(7, "BlazerK0", "K0 Blazer", null, null),
            new(8, "BlazerK1", "K1 Blazer", null, null),
            new(9, "BlazerK2", "K2 Blazer", null, null),
            new(10, "BlazerK3", "K3 Blazer", null, null),
            new(11, "BlazerK4", "K4 Blazer", null, null),
            new(12, "BlazerK5", "K5 Blazer", null, null),
            new(13, "KellerK0", "K0 Keller", null, null),
            new(14, "KellerK1", "K1 Keller", null, null),
            new(15, "KellerK2", "K2 Keller", null, null),
            new(16, "KellerK3", "K3 Keller", null, null),
            new(17, "KellerK4", "K4 Keller", null, null),
            new(18, "KellerK5", "K5 Keller", null, null),
            new(19, "TerronK0", "K0 Terron", null, null),
            new(20, "TerronK1", "K1 Terron", null, null),
            new(21, "TerronK2", "K2 Terron", null, null),
            new(22, "TerronK3", "K3 Terron", null, null),
            new(23, "TerronK4", "K4 Terron", null, null),
            new(24, "TerronK5", "K5 Terron", null, null),
            new(25, "Tranclucator", "Tranclucator", null, null),
            new(26, "Bit26", "Bit 26", null, null),
            new(27, "Bit27", "Bit 27", null, null),
            new(28, "Bit28", "Bit 28", null, null),
            new(29, "Bit29", "Bit 29", null, null),
            new(30, "Bit30", "Bit 30", null, null),
        ];

    /// <summary>TItem.Class. Form_Item.dfm's class combo; modding reference §8.1.</summary>
    public static IReadOnlyList<ScriptChoice> ItemClass { get; } =
        [
            new(0, "Equipment", "Equipment", null, null),
            new(1, "Weapon", "Weapon", null, null),
            new(2, "Goods", "Goods", null, null),
            new(3, "Artifact", "Artifact", null, null),
            new(4, "Useless", "Useless", null, null),
            new(5, "Unknown", "Unknown", null, null),
        ];

    /// <summary>Item.Type for Class 0. Form_Item.dfm's Equipment page.</summary>
    public static IReadOnlyList<ScriptChoice> EquipmentType { get; } =
        [
            new(0, "FuelTanks", "FuelTanks", null, null),
            new(1, "Engine", "Engine", null, null),
            new(2, "Radar", "Radar", null, null),
            new(3, "Scaner", "Scaner", null, null),
            new(4, "RepairRobot", "RepairRobot", null, null),
            new(5, "CargoHook", "CargoHook", null, null),
            new(6, "DefGenerator", "DefGenerator", null, null),
        ];

    /// <summary>
    /// Item.Type for Class 1. The 2004 form lists fifteen weapons (Form_Item.pas:188); HD ships
    /// eighteen (modding reference §8.1, Lang.dat Items.Weapon.Name.1..18), so the last three are
    /// named by their 1-based weapon number the way the form numbers the rest.
    /// </summary>
    public static IReadOnlyList<ScriptChoice> WeaponType { get; } =
        [
            new(0, "Weapon1", "Photon gun", null, null),
            new(1, "Weapon2", "Industrial laser", null, null),
            new(2, "Weapon3", "Zipgun", null, null),
            new(3, "Weapon4", "Graviton beamer", null, null),
            new(4, "Weapon5", "Retractor", null, null),
            new(5, "Weapon6", "Keller's phaser", null, null),
            new(6, "Weapon7", "Aeonic blaster", null, null),
            new(7, "Weapon8", "X-defibrillator", null, null),
            new(8, "Weapon9", "Submesonic cannon", null, null),
            new(9, "Weapon10", "Field annihilator", null, null),
            new(10, "Weapon11", "Tachyon blade", null, null),
            new(11, "Weapon12", "Vortex projector", null, null),
            new(12, "Weapon13", "Ultimate matrix", null, null),
            new(13, "Weapon14", "Hellwave", null, null),
            new(14, "Weapon15", "Eyes of Machpella", null, null),
            new(15, "Weapon16", "Weapon 16", null, null),
            new(16, "Weapon17", "Weapon 17", null, null),
            new(17, "Weapon18", "Weapon 18", null, null),
        ];

    /// <summary>Item.Type for Class 2. Form_Item.dfm's Goods page.</summary>
    public static IReadOnlyList<ScriptChoice> GoodsType { get; } =
        [
            new(0, "Food", "Food", null, null),
            new(1, "Medicine", "Medicine", null, null),
            new(2, "Technics", "Technics", null, null),
            new(3, "Luxury", "Luxury", null, null),
            new(4, "Minerals", "Minerals", null, null),
            new(5, "MineralsNatural", "Minerals (natural)", null, null),
            new(6, "Alcohol", "Alcohol", null, null),
            new(7, "Arms", "Arms", null, null),
            new(8, "Narcotics", "Narcotics", null, null),
            new(9, "Protoplasm", "Protoplasm", null, null),
        ];

    /// <summary>
    /// Item.Type for Class 3. The sixteen 2004 artefacts (Form_Item.pas:190) are named by their own
    /// sysname, which is how Lang.dat keys them; HD extends the space to 30 with no published names.
    /// </summary>
    public static IReadOnlyList<ScriptChoice> ArtifactType { get; } =
        [
            new(0, "ArtefactHull", "ArtefactHull", null, null),
            new(1, "ArtefactFuel", "ArtefactFuel", null, null),
            new(2, "ArtefactSpeed", "ArtefactSpeed", null, null),
            new(3, "ArtefactPower", "ArtefactPower", null, null),
            new(4, "ArtefactRadar", "ArtefactRadar", null, null),
            new(5, "ArtefactScaner", "ArtefactScaner", null, null),
            new(6, "ArtefactDroid", "ArtefactDroid", null, null),
            new(7, "ArtefactNano", "ArtefactNano", null, null),
            new(8, "ArtefactHook", "ArtefactHook", null, null),
            new(9, "ArtefactDef", "ArtefactDef", null, null),
            new(10, "ArtefactAnalyzer", "ArtefactAnalyzer", null, null),
            new(11, "ArtefactMiniExpl", "ArtefactMiniExpl", null, null),
            new(12, "ArtefactAntigrav", "ArtefactAntigrav", null, null),
            new(13, "ArtefactTransmitter", "ArtefactTransmitter", null, null),
            new(14, "ArtefactBomb", "ArtefactBomb", null, null),
            new(15, "ArtefactTranclucator", "ArtefactTranclucator", null, null),
            new(16, "Artefact16", "Artefact 16", null, null),
            new(17, "Artefact17", "Artefact 17", null, null),
            new(18, "Artefact18", "Artefact 18", null, null),
            new(19, "Artefact19", "Artefact 19", null, null),
            new(20, "Artefact20", "Artefact 20", null, null),
            new(21, "Artefact21", "Artefact 21", null, null),
            new(22, "Artefact22", "Artefact 22", null, null),
            new(23, "Artefact23", "Artefact 23", null, null),
            new(24, "Artefact24", "Artefact 24", null, null),
            new(25, "Artefact25", "Artefact 25", null, null),
            new(26, "Artefact26", "Artefact 26", null, null),
            new(27, "Artefact27", "Artefact 27", null, null),
            new(28, "Artefact28", "Artefact 28", null, null),
            new(29, "Artefact29", "Artefact 29", null, null),
            new(30, "Artefact30", "Artefact 30", null, null),
        ];

    /// <summary>Item.Type per Class. Classes 4 and 5 have no type space at all.</summary>
    public static IReadOnlyDictionary<int, IReadOnlyList<ScriptChoice>> ItemTypeByClass { get; } =
        new Dictionary<int, IReadOnlyList<ScriptChoice>>
        {
            [0] = EquipmentType,
            [1] = WeaponType,
            [2] = GoodsType,
            [3] = ArtifactType,
        };

    /// <summary>
    /// TState.Move. Form_State.dfm:78-93 offers 0-4; 5 (Free) is an HD addition the compiler already
    /// knows about — it and None are the two kinds that write no target.
    /// </summary>
    public static IReadOnlyList<ScriptChoice> Move { get; } =
        [
            new(0, "None", "None", null, null),
            new(1, "Move", "Move", null, null),
            new(2, "Follow", "Follow", null, null),
            new(3, "Jump", "Jump", null, null),
            new(4, "Landing", "Landing", null, null),
            new(5, "Free", "Free", null, null),
        ];

    /// <summary>
    /// TPlace.Place.Type. Form_Place.dfm's type combo covers 0-5; type 6 exists only as a branch in
    /// ScriptCompiler.WritePlaces, which writes Obj1, Obj2 and Radius and stops, so it is listed by
    /// its number rather than a name the sources never gave it.
    /// </summary>
    public static IReadOnlyList<ScriptChoice> PlaceType { get; } =
        [
            new(0, "Free", "Free", null, null),
            new(1, "NearPlanet", "Near planet", null, null),
            new(2, "InPlanet", "In planet", null, null),
            new(3, "ToStar", "To star", null, null),
            new(4, "NearItem", "Near item", null, null),
            new(5, "FromGroup", "From group", null, null),
            new(6, "Type6", "Type 6", null, null),
        ];

    /// <summary>TEther.Ether.Type and TState.EType. Form_Ether.dfm:97-112.</summary>
    public static IReadOnlyList<ScriptChoice> EtherType { get; } =
        [
            new(0, "Galaxy", "Galaxy", null, null),
            new(1, "Ether", "Ether", null, null),
            new(2, "Ship", "Ship", null, null),
            new(3, "Quest", "Quest", null, null),
            new(4, "QuestOk", "QuestOk", null, null),
            new(5, "QuestCancel", "QuestCancel", null, null),
        ];

    /// <summary>Ship and group weapon filter. Form_StarShip.dfm:118-130 leaves value 0 blank; blank
    /// there means "do not filter on it".</summary>
    public static IReadOnlyList<ScriptChoice> Weapon { get; } =
        [new(0, "Any", "Any", null, null), new(1, "Yes", "Yes", null, null), new(2, "No", "No", null, null)];

    /// <summary>Ship and group cargo-hook filter. Form_StarShip.dfm:131-148; 0 is the blank row.</summary>
    public static IReadOnlyList<ScriptChoice> CargoHook { get; } =
        [
            new(0, "Any", "Any", null, null),
            new(1, "Level1", "1", null, null),
            new(2, "Level2", "2", null, null),
            new(3, "Level3", "3", null, null),
            new(4, "Level4", "4", null, null),
            new(5, "Level5", "5", null, null),
            new(6, "Level6", "6", null, null),
            new(7, "Level7", "7", null, null),
        ];

    /// <summary>TGroupLink.Rel1 and Rel2. Form_GroupLink.dfm:82-96.</summary>
    public static IReadOnlyList<ScriptChoice> Relation { get; } =
        [
            new(0, "War", "War", null, null),
            new(1, "Bad", "Bad", null, null),
            new(2, "Normal", "Normal", null, null),
            new(3, "Good", "Good", null, null),
            new(4, "Best", "Best", null, null),
            new(5, "NoChange", "No change", null, null),
        ];
}
```

- [ ] **Step 4: Run the tests to verify they pass**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~ScriptSchemaTests"; dotnet build-server shutdown`
Expected: PASS (10 tests).

- [ ] **Step 5: Commit**

```bash
cd "D:/Repositories/Personal/darkraise-framework"
csharpier format .
git add src/Darkraise/Games/SpaceRanger/Res/Formats/ScriptSource/Schema/ScriptValueTables.cs tests/Darkraise.Tests/Games/SpaceRanger/ScriptSchemaTests.cs
git commit -m "feat(script): add the script value tables"
```

---

### Task 5: Point the schema at the tables (spec "Schema changes per type")

**Files:**
- Modify: `src/Darkraise/Games/SpaceRanger/Res/Formats/ScriptSource/Schema/ScriptSchema.cs` — `Statuses()` (~`:76-85`), and the `TState`, `TGroup`, `TEther`, `TPlanet`, `TStarShip`, `TItem`, `TPlace` entries of `ObjectTypes` plus the `TGroupLink` entry of `LinkTypes`
- Test: `tests/Darkraise.Tests/Games/SpaceRanger/ScriptSchemaTests.cs` (append)

**Interfaces:**
- Consumes: `ScriptValueTables` (Task 4), the `ScriptField` properties (Task 3), `ScriptSchema.ForType`, `ScriptSchema.ForLinkType`.
- Produces the schema shape the modder's dialog reads:
  - `TPlanet`: `Race`, `Owner`, `Economy`, `Goverment` are `Flags` (bit tables `Race`, `Owner`, `Economy`, `Government`); `Race`/`Owner`/`Economy`/`Goverment`/`RangeMin`/`RangeMax` carry `Section = "Population"`, `Dialog` carries `Section = "Dialog"`.
  - `TStarShip` and `TGroup`: `Owner` is `Flags` over `Owner`, `Ship.Type` / `Group.Type` are `Flags` over `ShipType`, `Weapon` and `CargoHook` are `Choice` over `Weapon` / `CargoHook`. Sections are `Fleet` (counts, speeds, weapon, hook, empty space, player, search distance, dialog), `Ownership` (owner, type mask, ruins), `Status` (the six status fields) and `Strength` (the two strength fields).
  - `TItem`: `Class` is `Choice` over `ItemClass`; `Item.Type` is `Choice` with `OptionsBy = "Class"`, `ChoicesBy = ItemTypeByClass`, present for classes 0-3; `Size` present for 0, 1, 2; `Level` for 0, 1; `Radius` for 1; `Owner` is `Choice` over `OwnerIndex` present for 0, 1, 3; `Useless` is `Catalog` with `Category = "useless"` present for 4.
  - `TState`: `Move` is `Choice` over `Move`; `MoveObj` keeps `PresentWhen = "Move"` / `PresentWhenValues = [1, 2, 3, 4]` and gains `RefTypeBy = { 1: "TPlace", 2: "TGroup", 3: "TStar", 4: "TPlanet" }`; `EType` is `Choice` over `EtherType`.
  - `TEther`: `Ether.Type` is `Choice` over `EtherType`.
  - `TPlace`: `Place.Type` is `Choice` over `PlaceType`; `Obj1` and `Obj2` gain `RefTypeBy = { 1: "TPlanet", 2: "TPlanet", 3: "TStar", 4: "TItem", 5: "TGroup" }` (type 6 has no entry, so it accepts any object — the compiler writes two variable names there).
  - `TGroupLink`: `Rel1` and `Rel2` are `Choice` over `Relation`.
  - Every other type and field is untouched, including `TVar`, `TStar`, `TDialog*`, the code types, `TStateLink` and `TStarLink`.

- [ ] **Step 1: Write the failing tests**

Append inside the `ScriptSchemaTests` class, before its closing brace:

```csharp
    private static ScriptField Field(string type, string key) =>
        Assert.Single(ScriptSchema.ForType(type)!.Fields, f => f.Key == key);

    private static ScriptField LinkField(string type, string key) =>
        Assert.Single(ScriptSchema.ForLinkType(type)!.Fields, f => f.Key == key);

    [Fact]
    public void ThePlanetMasksAreFlagsAndSitUnderSections()
    {
        Assert.Same(ScriptValueTables.Race, Field("TPlanet", "Race").Bits);
        Assert.Same(ScriptValueTables.Owner, Field("TPlanet", "Owner").Bits);
        Assert.Same(ScriptValueTables.Economy, Field("TPlanet", "Economy").Bits);
        Assert.Same(ScriptValueTables.Government, Field("TPlanet", "Goverment").Bits);

        foreach (string key in new[] { "Race", "Owner", "Economy", "Goverment" })
        {
            Assert.Equal(ScriptFieldKind.Flags, Field("TPlanet", key).Kind);
            Assert.Equal("Population", Field("TPlanet", key).Section);
        }

        Assert.Equal("Population", Field("TPlanet", "RangeMin").Section);
        Assert.Equal("Dialog", Field("TPlanet", "Dialog").Section);
    }

    [Fact]
    public void ShipsAndGroupsShareTheOwnerAndTypeMasksAndTheirFourSections()
    {
        foreach (string type in new[] { "TStarShip", "TGroup" })
        {
            Assert.Equal(ScriptFieldKind.Flags, Field(type, "Owner").Kind);
            Assert.Same(ScriptValueTables.Owner, Field(type, "Owner").Bits);
            Assert.Equal(ScriptFieldKind.Choice, Field(type, "Weapon").Kind);
            Assert.Same(ScriptValueTables.Weapon, Field(type, "Weapon").Choices);
            Assert.Same(ScriptValueTables.CargoHook, Field(type, "CargoHook").Choices);
            Assert.Equal("Status", Field(type, "StatusPirateMax").Section);
            Assert.Equal("Strength", Field(type, "StrengthMin").Section);
            Assert.Equal("Ownership", Field(type, "Ruins").Section);
            Assert.Equal("Fleet", Field(type, "EmptySpace").Section);
        }

        Assert.Same(ScriptValueTables.ShipType, Field("TStarShip", "Ship.Type").Bits);
        Assert.Same(ScriptValueTables.ShipType, Field("TGroup", "Group.Type").Bits);
        Assert.Equal("Ownership", Field("TStarShip", "Ship.Type").Section);
        Assert.Equal("Ownership", Field("TGroup", "Group.Type").Section);
    }

    [Fact]
    public void TheItemPagesBecomePresenceRules()
    {
        Assert.Same(ScriptValueTables.ItemClass, Field("TItem", "Class").Choices);

        var type = Field("TItem", "Item.Type");
        Assert.Equal(ScriptFieldKind.Choice, type.Kind);
        Assert.Equal("Class", type.OptionsBy);
        Assert.Same(ScriptValueTables.ItemTypeByClass, type.ChoicesBy);
        Assert.Equal("Class", type.PresentWhen);
        Assert.Equal([0, 1, 2, 3], type.PresentWhenValues);

        Assert.Equal([0, 1, 2], Field("TItem", "Size").PresentWhenValues);
        Assert.Equal([0, 1], Field("TItem", "Level").PresentWhenValues);
        Assert.Equal([1], Field("TItem", "Radius").PresentWhenValues);
        Assert.Equal([0, 1, 3], Field("TItem", "Owner").PresentWhenValues);
        Assert.Same(ScriptValueTables.OwnerIndex, Field("TItem", "Owner").Choices);

        var useless = Field("TItem", "Useless");
        Assert.Equal(ScriptFieldKind.Catalog, useless.Kind);
        Assert.Equal("useless", useless.Category);
        Assert.Equal([4], useless.PresentWhenValues);
        Assert.All(
            new[] { "Item.Type", "Size", "Level", "Radius", "Owner", "Useless" },
            key => Assert.Equal("Class", Field("TItem", key).PresentWhen)
        );
    }

    [Fact]
    public void MovementPicksBothTheTargetListAndItsObjectType()
    {
        Assert.Same(ScriptValueTables.Move, Field("TState", "Move").Choices);

        var target = Field("TState", "MoveObj");
        Assert.Equal("Move", target.PresentWhen);
        Assert.Equal([1, 2, 3, 4], target.PresentWhenValues);
        Assert.Equal("TPlace", target.RefTypeBy![1]);
        Assert.Equal(4, target.RefTypeBy!.Count);
        Assert.Equal("TGroup", target.RefTypeBy[2]);
        Assert.Equal("TStar", target.RefTypeBy[3]);
        Assert.Equal("TPlanet", target.RefTypeBy[4]);

        Assert.Same(ScriptValueTables.EtherType, Field("TState", "EType").Choices);
        Assert.Same(ScriptValueTables.EtherType, Field("TEther", "Ether.Type").Choices);
    }

    [Fact]
    public void PlacesNameTheirTypeAndWhatEachTypePointsAt()
    {
        Assert.Same(ScriptValueTables.PlaceType, Field("TPlace", "Place.Type").Choices);

        foreach (string key in new[] { "Obj1", "Obj2" })
        {
            var field = Field("TPlace", key);
            Assert.Equal("Place.Type", field.PresentWhen);
            Assert.Equal("TPlanet", field.RefTypeBy![1]);
            Assert.Equal("TPlanet", field.RefTypeBy[2]);
            Assert.Equal("TStar", field.RefTypeBy[3]);
            Assert.Equal("TItem", field.RefTypeBy[4]);
            Assert.Equal("TGroup", field.RefTypeBy[5]);
            Assert.False(field.RefTypeBy.ContainsKey(6));
        }
    }

    [Fact]
    public void GroupRelationsAreChoices()
    {
        Assert.Same(ScriptValueTables.Relation, LinkField("TGroupLink", "Rel1").Choices);
        Assert.Same(ScriptValueTables.Relation, LinkField("TGroupLink", "Rel2").Choices);
        Assert.Equal(ScriptFieldKind.Choice, LinkField("TGroupLink", "Rel2").Kind);
    }

    [Fact]
    public void EveryChoiceAndFlagsFieldHasATable()
    {
        var all = ScriptSchema.ObjectTypes.Concat(ScriptSchema.LinkTypes).SelectMany(s => s.Fields.Select(f => (s.Type, f)));

        foreach ((string type, var field) in all)
        {
            if (field.Kind == ScriptFieldKind.Choice)
                Assert.True(field.Choices is not null || field.ChoicesBy is not null, $"{type}.{field.Key}");
            if (field.Kind == ScriptFieldKind.Flags)
                Assert.True(field.Bits is not null, $"{type}.{field.Key}");
            if (field.Kind == ScriptFieldKind.Catalog)
                Assert.False(string.IsNullOrEmpty(field.Category), $"{type}.{field.Key}");
            if (field.ChoicesBy is not null)
                Assert.NotNull(field.OptionsBy);
            if (field.RefTypeBy is not null)
                Assert.Equal(ScriptFieldKind.ObjectRef, field.Kind);
        }
    }

    [Fact]
    public void TheTypesThisPlanDoesNotTouchKeepTheirKinds()
    {
        Assert.Equal(ScriptFieldKind.Enum, Field("TVar", "Var.Type").Kind);
        Assert.Equal(ScriptFieldKind.Int, Field("TStar", "Constellation").Kind);
        Assert.Equal(ScriptFieldKind.Int, Field("TState", "Attack.Count").Kind);
        Assert.Equal(ScriptFieldKind.Int, Field("TStarShip", "Count").Kind);
        Assert.Equal(ScriptFieldKind.Float, Field("TPlace", "Angle").Kind);
        Assert.Equal(ScriptFieldKind.Int, LinkField("TStarLink", "DistMin").Kind);
    }
```

- [ ] **Step 2: Run the tests to verify they fail**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~ScriptSchemaTests"; dotnet build-server shutdown`
Expected: FAIL — `ThePlanetMasksAreFlagsAndSitUnderSections` reports `Assert.Same() Failure` (`Bits` is null) and the sibling tests fail the same way. The build itself succeeds.

- [ ] **Step 3: Section the shared status helper**

In `src/Darkraise/Games/SpaceRanger/Res/Formats/ScriptSource/Schema/ScriptSchema.cs`, replace `Statuses()` with:

```csharp
    /// <summary>Ship statuses: six integer fields that repeat verbatim on TGroup and TStarShip.</summary>
    private static IEnumerable<ScriptField> Statuses() =>
        [
            new("StatusTraderMin", "Trader status min", ScriptFieldKind.Int) { Section = "Status" },
            new("StatusTraderMax", "Trader status max", ScriptFieldKind.Int) { Section = "Status" },
            new("StatusWarriorMin", "Warrior status min", ScriptFieldKind.Int) { Section = "Status" },
            new("StatusWarriorMax", "Warrior status max", ScriptFieldKind.Int) { Section = "Status" },
            new("StatusPirateMin", "Pirate status min", ScriptFieldKind.Int) { Section = "Status" },
            new("StatusPirateMax", "Pirate status max", ScriptFieldKind.Int) { Section = "Status" },
        ];
```

- [ ] **Step 4: Rewrite `TState`**

Replace the `TState` entry of `ObjectTypes` with:

```csharp
        new(
            "TState",
            [
                new("Move", "Movement", ScriptFieldKind.Choice) { Choices = ScriptValueTables.Move },
                // NONE (0) and FREE (5) carry no target; every other movement kind names one, and each
                // names a different KIND of one — Form_State.pas:304-401 fills the list from a
                // different class per movement.
                new("MoveObj", "Movement target", ScriptFieldKind.ObjectRef)
                {
                    PresentWhen = "Move",
                    PresentWhenValues = [1, 2, 3, 4],
                    RefTypeBy = new Dictionary<int, string>
                    {
                        [1] = "TPlace",
                        [2] = "TGroup",
                        [3] = "TStar",
                        [4] = "TPlanet",
                    },
                },
                new("Attack.Count", "Attack count", ScriptFieldKind.Int) { ReadOnly = true },
                new("Attack.Items", "Attack targets", ScriptFieldKind.AttackTargets),
                new("TakeItem", "Take item", ScriptFieldKind.ObjectRef) { RefType = "TItem" },
                new("TakeAllItem", "Take all items", ScriptFieldKind.Bool),
                new("OnTalk", "On talk", ScriptFieldKind.DialogNameOrCode),
                new("OnActCode", "On action", ScriptFieldKind.DialogNameOrCode),
                new("EType", "Ether type", ScriptFieldKind.Choice) { Choices = ScriptValueTables.EtherType },
                new("EUnique", "Ether unique", ScriptFieldKind.Text),
                new("EMsg", "Ether message", ScriptFieldKind.Text),
            ]
        ),
```

- [ ] **Step 5: Rewrite `TGroup` and `TEther`**

Replace the `TGroup` entry with:

```csharp
        new(
            "TGroup",
            [
                new("Owner", "Owner", ScriptFieldKind.Flags) { Bits = ScriptValueTables.Owner, Section = "Ownership" },
                // A bitmask in the corpus (126, 33554433, 1409286144), not an enumeration.
                new("Group.Type", "Type mask", ScriptFieldKind.Flags) { Bits = ScriptValueTables.ShipType, Section = "Ownership" },
                new("CntShipMin", "Ships min", ScriptFieldKind.Int) { Section = "Fleet" },
                new("CntShipMax", "Ships max", ScriptFieldKind.Int) { Section = "Fleet" },
                new("SpeedMin", "Speed min", ScriptFieldKind.Int) { Section = "Fleet" },
                new("SpeedMax", "Speed max", ScriptFieldKind.Int) { Section = "Fleet" },
                new("Weapon", "Weapon", ScriptFieldKind.Choice) { Choices = ScriptValueTables.Weapon, Section = "Fleet" },
                new("CargoHook", "Cargo hook", ScriptFieldKind.Choice) { Choices = ScriptValueTables.CargoHook, Section = "Fleet" },
                new("EmptySpace", "Empty space", ScriptFieldKind.Int) { Section = "Fleet" },
                new("AddPlayer", "Add player", ScriptFieldKind.Bool) { Section = "Fleet" },
                .. Statuses(),
                new("DistSearch", "Search distance", ScriptFieldKind.Int) { Section = "Fleet" },
                new("Dialog", "Dialog", ScriptFieldKind.ObjectRef) { RefType = "TDialog", Section = "Fleet" },
                new("StrengthMin", "Strength min", ScriptFieldKind.Float) { Section = "Strength" },
                new("StrengthMax", "Strength max", ScriptFieldKind.Float) { Section = "Strength" },
                new("Ruins", "Ruins", ScriptFieldKind.Text) { Section = "Ownership" },
            ]
        ),
```

Replace the `TEther` entry's first field only:

```csharp
                new("Ether.Type", "Type", ScriptFieldKind.Choice) { Choices = ScriptValueTables.EtherType },
```

leaving `Unique`, `Msg`, `Ship1`, `Ship2`, `Ship3` and the comment above them exactly as they are.

- [ ] **Step 6: Rewrite `TPlanet` and `TStarShip`**

Replace the `TPlanet` entry with:

```csharp
        new(
            "TPlanet",
            [
                new("Race", "Race", ScriptFieldKind.Flags) { Bits = ScriptValueTables.Race, Section = "Population" },
                new("Owner", "Owner", ScriptFieldKind.Flags) { Bits = ScriptValueTables.Owner, Section = "Population" },
                new("Economy", "Economy", ScriptFieldKind.Flags) { Bits = ScriptValueTables.Economy, Section = "Population" },
                // The corpus spelling of "Government"; the correct one does not appear in any file.
                new("Goverment", "Government", ScriptFieldKind.Flags) { Bits = ScriptValueTables.Government, Section = "Population" },
                new("RangeMin", "Range min", ScriptFieldKind.Int) { Section = "Population" },
                new("RangeMax", "Range max", ScriptFieldKind.Int) { Section = "Population" },
                new("Dialog", "Dialog", ScriptFieldKind.ObjectRef) { RefType = "TDialog", Section = "Dialog" },
            ]
        ),
```

Replace the `TStarShip` entry with:

```csharp
        new(
            "TStarShip",
            [
                new("Count", "Count", ScriptFieldKind.Int) { Section = "Fleet" },
                new("Owner", "Owner", ScriptFieldKind.Flags) { Bits = ScriptValueTables.Owner, Section = "Ownership" },
                new("Ship.Type", "Ship type", ScriptFieldKind.Flags) { Bits = ScriptValueTables.ShipType, Section = "Ownership" },
                new("Player", "Player", ScriptFieldKind.Bool) { Section = "Fleet" },
                new("SpeedMin", "Speed min", ScriptFieldKind.Int) { Section = "Fleet" },
                new("SpeedMax", "Speed max", ScriptFieldKind.Int) { Section = "Fleet" },
                new("Weapon", "Weapon", ScriptFieldKind.Choice) { Choices = ScriptValueTables.Weapon, Section = "Fleet" },
                new("CargoHook", "Cargo hook", ScriptFieldKind.Choice) { Choices = ScriptValueTables.CargoHook, Section = "Fleet" },
                new("EmptySpace", "Empty space", ScriptFieldKind.Int) { Section = "Fleet" },
                .. Statuses(),
                new("StrengthMin", "Strength min", ScriptFieldKind.Float) { Section = "Strength" },
                new("StrengthMax", "Strength max", ScriptFieldKind.Float) { Section = "Strength" },
                new("Ruins", "Ruins", ScriptFieldKind.Text) { Section = "Ownership" },
            ]
        ),
```

- [ ] **Step 7: Rewrite `TItem` and `TPlace`**

Replace the `TItem` entry with:

```csharp
        new(
            "TItem",
            [
                new("Class", "Class", ScriptFieldKind.Choice) { Choices = ScriptValueTables.ItemClass },
                // Presence here mirrors the pages of the 2004 Form_Item, not the compiler: WriteItems
                // writes all seven fields for every class, so a field a class does not offer is still
                // stored and still round-trips. Hiding it is what stops a Goods item from claiming a
                // radius the game will never read.
                new("Item.Type", "Item type", ScriptFieldKind.Choice)
                {
                    OptionsBy = "Class",
                    ChoicesBy = ScriptValueTables.ItemTypeByClass,
                    PresentWhen = "Class",
                    PresentWhenValues = [0, 1, 2, 3],
                },
                new("Size", "Size", ScriptFieldKind.Int) { PresentWhen = "Class", PresentWhenValues = [0, 1, 2] },
                new("Level", "Level", ScriptFieldKind.Int) { PresentWhen = "Class", PresentWhenValues = [0, 1] },
                new("Radius", "Radius", ScriptFieldKind.Int) { PresentWhen = "Class", PresentWhenValues = [1] },
                new("Owner", "Owner", ScriptFieldKind.Choice)
                {
                    Choices = ScriptValueTables.OwnerIndex,
                    PresentWhen = "Class",
                    PresentWhenValues = [0, 1, 3],
                },
                // An item NAME, not a flag: the corpus holds 'dbomb', 'Capsule', 'OperatedProbe'.
                new("Useless", "Useless item", ScriptFieldKind.Catalog)
                {
                    Category = "useless",
                    PresentWhen = "Class",
                    PresentWhenValues = [4],
                },
            ]
        ),
```

Replace the `TPlace` entry with:

```csharp
        new(
            "TPlace",
            [
                new("Place.Type", "Type", ScriptFieldKind.Choice) { Choices = ScriptValueTables.PlaceType },
                // Presence mirrors ScriptCompiler.WritePlaces branch for branch. Type 6 writes
                // Obj1, Obj2 and Radius and stops; type 0 writes Angle; 0, 3 and 5 write Dist;
                // every type but 2 writes Radius; every type but 0 writes Obj1. Type 6's two names
                // are VARIABLES holding coordinates, not objects, so it names no reference type.
                new("Obj1", "Object 1", ScriptFieldKind.ObjectRef)
                {
                    PresentWhen = "Place.Type",
                    PresentWhenValues = [1, 2, 3, 4, 5, 6],
                    RefTypeBy = PlaceObjectTypes,
                },
                new("Obj2", "Object 2", ScriptFieldKind.ObjectRef)
                {
                    PresentWhen = "Place.Type",
                    PresentWhenValues = [6],
                    RefTypeBy = PlaceObjectTypes,
                },
                new("Angle", "Angle", ScriptFieldKind.Float) { PresentWhen = "Place.Type", PresentWhenValues = [0, 3, 5] },
                new("Dist", "Distance", ScriptFieldKind.Float) { PresentWhen = "Place.Type", PresentWhenValues = [0, 3, 5] },
                new("Radius", "Radius", ScriptFieldKind.Int)
                {
                    PresentWhen = "Place.Type",
                    PresentWhenValues = [0, 1, 3, 4, 5, 6],
                },
            ]
        ),
```

and add the shared dictionary just above `public static IReadOnlyList<ScriptTypeSchema> ObjectTypes { get; }`:

```csharp
    /// <summary>What a place's Obj1/Obj2 may point at, per place type. Form_Place.pas:261-310.</summary>
    private static readonly Dictionary<int, string> PlaceObjectTypes = new()
    {
        [1] = "TPlanet",
        [2] = "TPlanet",
        [3] = "TStar",
        [4] = "TItem",
        [5] = "TGroup",
    };
```

- [ ] **Step 8: Rewrite `TGroupLink`**

Replace the `TGroupLink` entry of `LinkTypes` with:

```csharp
        new(
            "TGroupLink",
            [
                new("Rel1", "Relation 1", ScriptFieldKind.Choice) { Choices = ScriptValueTables.Relation },
                new("Rel2", "Relation 2", ScriptFieldKind.Choice) { Choices = ScriptValueTables.Relation },
                new("WarWeightMin", "War weight min", ScriptFieldKind.Float),
                new("WarWeightMax", "War weight max", ScriptFieldKind.Float),
            ]
        ),
```

- [ ] **Step 9: Run the schema tests to verify they pass**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~ScriptSchemaTests"; dotnet build-server shutdown`
Expected: PASS (18 tests).

- [ ] **Step 10: Run the compiler and reader suites to prove no stored byte moved**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~ScriptCompilerTextTests|FullyQualifiedName~ScrReaderTests|FullyQualifiedName~ScrStructureTests|FullyQualifiedName~ScriptDecomposeTests|FullyQualifiedName~ScriptDeriverTests"; dotnet build-server shutdown`
Expected: PASS. `ScriptCompiler` was not edited, so a failure here means a schema edit reached code that reads the schema — read the assertion and report it rather than adjusting the expectation.

- [ ] **Step 11: Commit**

```bash
cd "D:/Repositories/Personal/darkraise-framework"
csharpier format .
git add src/Darkraise/Games/SpaceRanger/Res/Formats/ScriptSource/Schema/ScriptSchema.cs tests/Darkraise.Tests/Games/SpaceRanger/ScriptSchemaTests.cs
git commit -m "feat(script): map schema fields to value tables"
```

---

### Task 6: Corpus verification (spec "Tests", schema bullet)

**Files:**
- Create: `tests/Darkraise.Tests/Games/SpaceRanger/ScriptSchemaCorpusTests.cs`
- Modify: none.

**Interfaces:**
- Consumes: `ScriptSchema.ObjectTypes` / `LinkTypes` / `IsPresent`, `ScriptValueTables`, `ScriptField`, `ScriptChoice` (Tasks 3-5); `RsonReader.ReadFile(string)` and `SvrReader.ReadFile(string)` → `ScriptSourceDocument`; `ScriptSourceDocument.Objects` / `Links` / `FindById(int)`; `ScriptObject.Type` / `Payload`; `ScriptLink.Type` / `Payload`; `ScriptPayload.Int(payload, key, fallback)`.
- Produces: no production symbols. A suite that fails loudly when a corpus value has no name.

**How the corpus is reached.** There is no `ScriptCompileTest` in this repository — that suite is modder code driven by `MODDER_*` environment gates. The framework's existing precedent is `ScrCorpus.FixtureFiles()` (`tests/Darkraise.Tests/Games/SpaceRanger/ScrReaderTests.cs:619-631`), which walks up from `AppContext.BaseDirectory` to find the sibling `darkraise-modder` checkout's `tests/fixtures/srhd` and returns an empty list when it is absent, so the suite degrades to a pass rather than failing on a partial checkout. This task reuses that walk for `.rson` and `.svr` sources and lets the owner widen it with `DARKRAISE_SCRIPT_CORPUS`, a semicolon-separated list of extra roots — the same separator convention the modder's corpus sweeps use.

**When the corpus contradicts a table, REPORT it — do not widen the table to make the test green.** A corpus value the tables do not name is either a mapping this plan got wrong or a bit the reference marks Unverified, and both are the owner's call. Print the offending type, field, file and value in the assertion message so the report can name them.

- [ ] **Step 1: Write the failing test**

Create `tests/Darkraise.Tests/Games/SpaceRanger/ScriptSchemaCorpusTests.cs`:

```csharp
namespace Darkraise.Tests.Games.SpaceRanger;

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Darkraise.Games.SpaceRanger.Res.Formats.ScriptSource;
using Darkraise.Games.SpaceRanger.Res.Formats.ScriptSource.Schema;
using Xunit;

/// <summary>
/// The schema claims to name every integer the shipped scripts store. This sweep is what makes that
/// claim falsifiable: every Choice and Flags value in the corpus must land in a table, every
/// dependency must resolve, and the presence rules must agree with what the compiler writes.
/// <para/>
/// A value with no name is REPORTED, never absorbed by widening a table — it is either a mapping
/// error or a bit the modding reference marks Unverified, and both need the owner.
/// </summary>
public class ScriptSchemaCorpusTests
{
    private sealed record Payload(string File, string Type, IReadOnlyDictionary<string, JsonElement> Values, ScriptSourceDocument Document);

    /// <summary>0x22334455, the u32 every real RScript source opens with. Community mirrors carry
    /// files wearing the .svr extension that are something else entirely; sniffing first keeps a
    /// foreign file from counting as a reader failure.</summary>
    private const uint ScriptSourceMagic = 0x22334455u;

    private static IReadOnlyList<string> Roots()
    {
        var roots = new List<string>();

        if (Environment.GetEnvironmentVariable("DARKRAISE_SCRIPT_CORPUS") is { Length: > 0 } extra)
        {
            roots.AddRange(extra.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        }

        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
        {
            var candidate = Path.Combine(d.FullName, "..", "darkraise-modder", "tests", "fixtures", "srhd");
            if (Directory.Exists(candidate))
            {
                roots.Add(candidate);
                break;
            }
        }

        return roots.Where(Directory.Exists).ToList();
    }

    private static bool HasScriptSourceMagic(string path)
    {
        using var stream = File.OpenRead(path);
        Span<byte> head = stackalloc byte[4];
        return stream.ReadAtLeast(head, 4, throwOnEndOfStream: false) == 4
            && BinaryPrimitives.ReadUInt32LittleEndian(head) == ScriptSourceMagic;
    }

    private static IReadOnlyList<(string File, ScriptSourceDocument Document)> Documents()
    {
        var documents = new List<(string File, ScriptSourceDocument Document)>();
        foreach (string root in Roots())
        {
            foreach (string path in Directory.EnumerateFiles(root, "*.rson", SearchOption.AllDirectories))
            {
                documents.Add((path, RsonReader.ReadFile(path)));
            }

            foreach (string path in Directory.EnumerateFiles(root, "*.svr", SearchOption.AllDirectories))
            {
                if (HasScriptSourceMagic(path))
                {
                    documents.Add((path, SvrReader.ReadFile(path)));
                }
            }
        }

        return documents;
    }

    private static IReadOnlyList<Payload> Payloads()
    {
        var payloads = new List<Payload>();
        foreach ((string file, var document) in Documents())
        {
            foreach (var o in document.Objects)
            {
                payloads.Add(new Payload(file, o.Type, o.Payload, document));
            }

            foreach (var link in document.Links)
            {
                payloads.Add(new Payload(file, link.Type, link.Payload, document));
            }
        }

        return payloads;
    }

    private static IReadOnlyList<ScriptField> FieldsFor(string type) =>
        (ScriptSchema.ForType(type) ?? ScriptSchema.ForLinkType(type))?.Fields ?? [];

    private static IReadOnlyList<ScriptChoice> TableFor(ScriptField field, IReadOnlyDictionary<string, JsonElement> payload)
    {
        if (field.OptionsBy is { } by && field.ChoicesBy is { } tables)
        {
            return tables.TryGetValue(ScriptPayload.Int(payload, by), out var table) ? table : [];
        }

        return field.Choices ?? [];
    }

    [Fact]
    public void TheCorpusIsReachableOrTheSweepIsHonestAboutBeingEmpty()
    {
        var documents = Documents();
        if (documents.Count == 0)
        {
            return; // xunit 2.9.3 has no dynamic Assert.Skip; degrade to a pass on a partial checkout.
        }

        Assert.All(documents, d => Assert.NotEmpty(d.Document.Objects));
    }

    [Fact]
    public void EveryChoiceValueInTheCorpusHasAName()
    {
        var unnamed = new SortedSet<string>(StringComparer.Ordinal);

        foreach (var payload in Payloads())
        {
            foreach (var field in FieldsFor(payload.Type))
            {
                if (field.Kind != ScriptFieldKind.Choice || !payload.Values.ContainsKey(field.Key))
                {
                    continue;
                }

                if (!ScriptSchema.IsPresent(field, payload.Values))
                {
                    continue;
                }

                int value = ScriptPayload.Int(payload.Values, field.Key);
                if (!TableFor(field, payload.Values).Any(c => c.Value == value))
                {
                    unnamed.Add($"{payload.Type}.{field.Key} = {value} [{Path.GetFileName(payload.File)}]");
                }
            }
        }

        Assert.Empty(unnamed);
    }

    [Fact]
    public void EverySetBitInTheCorpusHasAName()
    {
        var unnamed = new SortedSet<string>(StringComparer.Ordinal);

        foreach (var payload in Payloads())
        {
            foreach (var field in FieldsFor(payload.Type))
            {
                if (field.Kind != ScriptFieldKind.Flags || !payload.Values.ContainsKey(field.Key))
                {
                    continue;
                }

                if (!ScriptSchema.IsPresent(field, payload.Values))
                {
                    continue;
                }

                uint mask = unchecked((uint)ScriptPayload.Int(payload.Values, field.Key));
                var named = field.Bits!.Select(b => b.Value).ToHashSet();

                // Bit 0 is the Use flag and is deliberately unnamed.
                for (int bit = 1; bit < 32; bit++)
                {
                    if ((mask & (1u << bit)) != 0 && !named.Contains(bit))
                    {
                        unnamed.Add($"{payload.Type}.{field.Key} bit {bit} (mask {mask}) [{Path.GetFileName(payload.File)}]");
                    }
                }
            }
        }

        Assert.Empty(unnamed);
    }

    [Fact]
    public void EveryOptionsBySiblingValueSelectsATable()
    {
        var unresolved = new SortedSet<string>(StringComparer.Ordinal);

        foreach (var payload in Payloads())
        {
            foreach (var field in FieldsFor(payload.Type))
            {
                if (field.OptionsBy is not { } by || field.ChoicesBy is not { } tables)
                {
                    continue;
                }

                if (!ScriptSchema.IsPresent(field, payload.Values))
                {
                    continue;
                }

                int selector = ScriptPayload.Int(payload.Values, by);
                if (!tables.ContainsKey(selector))
                {
                    unresolved.Add($"{payload.Type}.{field.Key} by {by} = {selector} [{Path.GetFileName(payload.File)}]");
                }
            }
        }

        Assert.Empty(unresolved);
    }

    [Fact]
    public void EveryRefTypeBySiblingValuePointsAtThatKindOfObject()
    {
        var wrong = new SortedSet<string>(StringComparer.Ordinal);

        foreach (var payload in Payloads())
        {
            foreach (var field in FieldsFor(payload.Type))
            {
                if (field.RefTypeBy is not { } byValue || field.PresentWhen is not { } selectorKey)
                {
                    continue;
                }

                if (!ScriptSchema.IsPresent(field, payload.Values) || !payload.Values.ContainsKey(field.Key))
                {
                    continue;
                }

                int selector = ScriptPayload.Int(payload.Values, selectorKey);
                if (!byValue.TryGetValue(selector, out string? expected))
                {
                    continue; // no entry means any object is legal
                }

                int id = ScriptPayload.Int(payload.Values, field.Key, -1);
                if (id < 0)
                {
                    continue; // -1 is "none"
                }

                var target = payload.Document.FindById(id);
                if (target is not null && target.Type != expected)
                {
                    wrong.Add(
                        $"{payload.Type}.{field.Key} with {selectorKey} = {selector} points at {target.Type}, "
                            + $"not {expected} [{Path.GetFileName(payload.File)}]"
                    );
                }
            }
        }

        Assert.Empty(wrong);
    }

    /// <summary>
    /// TPlace presence is a transcription of ScriptCompiler.WritePlaces, so it is checked against a
    /// second transcription of the same branches rather than against the corpus: the two disagreeing
    /// means one of them read the compiler wrong.
    /// </summary>
    [Fact]
    public void PlacePresenceMatchesTheCompilerBranches()
    {
        var byKey = ScriptSchema.ForType("TPlace")!.Fields.ToDictionary(f => f.Key);

        for (int type = 0; type <= 6; type++)
        {
            // WritePlaces, in order: type 6 writes Obj1, Obj2 and Radius and stops; otherwise type != 0
            // writes Obj1, type 0 writes Angle, types 0/3/5 write Dist, type != 2 writes Radius, and
            // types 3/5 write a second Angle. Type 6's early return needs no term of its own here —
            // it is neither 0, 3 nor 5, and it is not 2.
            bool obj1 = type != 0;
            bool obj2 = type == 6;
            bool angle = type is 0 or 3 or 5;
            bool dist = type is 0 or 3 or 5;
            bool radius = type != 2;

            var payload = new Dictionary<string, JsonElement>();
            ScriptPayload.SetInt(payload, "Place.Type", type);

            Assert.Equal(obj1, ScriptSchema.IsPresent(byKey["Obj1"], payload));
            Assert.Equal(obj2, ScriptSchema.IsPresent(byKey["Obj2"], payload));
            Assert.Equal(angle, ScriptSchema.IsPresent(byKey["Angle"], payload));
            Assert.Equal(dist, ScriptSchema.IsPresent(byKey["Dist"], payload));
            Assert.Equal(radius, ScriptSchema.IsPresent(byKey["Radius"], payload));
        }
    }

    /// <summary>
    /// TItem presence has no compiler branch to check against — WriteItems writes all seven fields for
    /// every class — so it is checked against the pages of the 2004 Form_Item, which is where the rule
    /// comes from: Equipment(Type,Size,Level,Owner), Weapon(Type,Size,Level,Radius,Owner),
    /// Goods(Type,Size), Artifact(Type,Owner), Useless(Useless), Unknown(nothing).
    /// </summary>
    [Fact]
    public void ItemPresenceMatchesTheOriginalFormPages()
    {
        var byKey = ScriptSchema.ForType("TItem")!.Fields.ToDictionary(f => f.Key);
        var pages = new Dictionary<int, string[]>
        {
            [0] = ["Item.Type", "Size", "Level", "Owner"],
            [1] = ["Item.Type", "Size", "Level", "Radius", "Owner"],
            [2] = ["Item.Type", "Size"],
            [3] = ["Item.Type", "Owner"],
            [4] = ["Useless"],
            [5] = [],
        };

        foreach ((int itemClass, string[] expected) in pages)
        {
            var payload = new Dictionary<string, JsonElement>();
            ScriptPayload.SetInt(payload, "Class", itemClass);

            var present = byKey
                .Values.Where(f => f.Key != "Class" && ScriptSchema.IsPresent(f, payload))
                .Select(f => f.Key)
                .OrderBy(k => k, StringComparer.Ordinal);

            Assert.Equal(expected.OrderBy(k => k, StringComparer.Ordinal), present);
        }
    }
}
```

- [ ] **Step 2: Run the tests to verify they fail before the corpus is reachable**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~ScriptSchemaCorpusTests"; dotnet build-server shutdown`
Expected: PASS if Tasks 3-5 are correct — this task adds no production code, it adds the check that Tasks 4 and 5 were right. If any of the five sweeps fails, that is the finding: read the assertion's list, and **report** the offending type, field and value instead of editing `ScriptValueTables` to swallow it.

- [ ] **Step 3: Widen the sweep to the full authored corpus if one is on this machine**

Run, substituting the real roots (the owner's authored `.svr`/`.rson` collection; skip this step and say so if no such folder exists on the machine):

```powershell
$env:DARKRAISE_SCRIPT_CORPUS = "D:\Games Modding\SRHD\_scripts"
dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~ScriptSchemaCorpusTests"; dotnet build-server shutdown
Remove-Item Env:\DARKRAISE_SCRIPT_CORPUS
```

Expected: PASS. A failure names the value the tables do not cover — record it and report it; do not widen a table.

- [ ] **Step 4: Commit**

```bash
cd "D:/Repositories/Personal/darkraise-framework"
csharpier format .
git add tests/Darkraise.Tests/Games/SpaceRanger/ScriptSchemaCorpusTests.cs
git commit -m "test(script): verify value tables against corpus"
```

---

### Task 7: Whole-solution build and full suite

**Files:**
- No source changes expected. Test: the whole `tests/Darkraise.Tests` project.

**Interfaces:**
- Consumes: Tasks 1-6.
- Produces: a green framework suite on `feat/script-schema-choices` — the gate the modder branch `feat/script-node-editor` builds on (spec "Order of work" step 1).

- [ ] **Step 1: Build the whole solution**

Run: `dotnet build "Darkraise Framework.slnx"; dotnet build-server shutdown`
Expected: `0 Error(s)`. A DRUI020 error means a new numeric literal landed in a flagged position inside `Controls/**` — give it a `const` with `[ThemeExempt("...")]` rather than suppressing the rule.

- [ ] **Step 2: Run the full test suite**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj; dotnet build-server shutdown`
Expected: every test passes. A failure outside the classes this plan touched is pinning either a `ListBoxItemContext` construction, a `ComboBox` row text draw, an edge double-click that used to fall through, or a `ScriptSchema` field kind — read the assertion, decide whether it pinned behaviour this plan deliberately changed, and update the expectation in the same commit as the reason.

- [ ] **Step 3: Confirm nothing is left running and report**

Run: `Get-Process -Name dotnet,VBCSCompiler,MSBuild,testhost -ErrorAction SilentlyContinue | Select-Object Id,ProcessName,StartTime`
Expected: no process this session started remains (the `dotnet build-server shutdown` after each command ends the compiler servers; kill by PID only what you started). Then report the branch name and the six commits, plus any corpus value Task 6 could not name. Do not merge and do not push.

---

## Self-review

**Spec coverage.**

- Framework seam 1 (`ComboBox.ItemTemplate` / `SelectedTemplate`, `ComboBoxList` forwarding, `Searchable` unchanged, a template row records a paint and no text draw, the closed box likewise) → Task 1, Steps 1, 4, 5, 6; the `Searchable` guarantee is Step 1's `AFilteredRowReportsTheIndexIntoItemsNotTheRowIndex` and `ASelectedTemplateLeavesThePlaceholderAndTheSearchFilterAlone`.
- Framework seam 2 (`HoveredNode` / `HoveredEdge` public) → Task 2, Step 3, tested by `TheHoveredNodeAndEdgeArePubliclyReadable`.
- Framework seam 3 (`EdgeActivated` from `OnMouseDoubleClick`, editable edge → label edit, non-editable edge → event) → Task 2, Steps 4-5, tested by the three double-click tests.
- Schema new field kinds (`Choice`, `Flags`, `Catalog`), `ScriptChoice`'s five members, `Choices`, `Bits` as 1-based bit indices with bit 0 as Use, `Category`'s five catalog names → Task 3, Steps 3-4.
- Dependencies `OptionsBy` + `ChoicesBy`, `RefTypeBy`, `Section`; `IsPresent` unchanged → Task 3, Step 4 (and `IsPresent` appears in no Modify list anywhere).
- Value tables: Race, Owner, Owner index, Economy, Government, Ship/Group type (bits 1-25 named plus 26-30), Item class, Item type by class (all four class tables with the Weapon and Artefact fallbacks), Move, Place type 0-6 including "Type 6", Ether type, Weapon, CargoHook, Relation → Task 4, Step 3, every row written out.
- Schema changes per type — TPlanet, TStarShip, TGroup, TItem with per-class presence, TState with `RefTypeBy` 1→TPlace 2→TGroup 3→TStar 4→TPlanet, TEther, TPlace with Obj1/Obj2 `RefTypeBy` per type, TGroupLink → Task 5, Steps 3-8; "everything else unchanged" is pinned by `TheTypesThisPlanDoesNotTouchKeepTheirKinds`.
- Tests, schema bullet: every corpus Choice/Flags value maps without a raw fallback; `OptionsBy` and `RefTypeBy` resolve per sibling value; presence per item class and place type matches the compiler branches → Task 6, the six facts. Ship/group type bits 26-30 need no exception because Task 4 names them.
- The compiler untouched, the stored shape unchanged → Task 5, Step 10 and Task 7, Step 2.
- Order of work step 1 (branch, suite green) → Task 0 and Task 7.
- `ScriptPayloadWrites.WriteScalar` is the one spec bullet with no task here: the type lives in the modder repo, not this one. Global Constraints records that, names the file and both callers, and points at the modder plan's Task 2.

**Placeholder scan.** No "TBD", "add appropriate", "similar to Task N", or "…" inside any table or value list. Every table row of `ScriptValueTables` is written out — Race 5, Owner 8, OwnerIndex 8, Economy 3, Government 5, ShipType 30, ItemClass 6, EquipmentType 7, WeaponType 18, GoodsType 10, ArtifactType 31, Move 6, PlaceType 7, EtherType 6, Weapon 3, CargoHook 8, Relation 6 — and each schema entry that changes is quoted whole rather than described.

**Type consistency.** `ScriptChoice`'s parameter order `(Value, Key, LabelEn, LabelRu, Icon)` is used identically in Tasks 3, 4, 5 and 6 and matches the modder plan's Global Constraints verbatim. `ScriptField.Choices` / `Bits` / `Category` / `OptionsBy` / `ChoicesBy` / `RefTypeBy` / `Section` are declared in Task 3, populated in Task 5 and read in Task 6 under those exact spellings. `ScriptValueTables.ItemTypeByClass` is the dictionary Task 5 assigns to `Item.Type.ChoicesBy` and Task 6 reads through `TableFor`. `ScriptValueTables.Government` (the property) backs the `Goverment` payload key (the corpus spelling) — the mismatch is deliberate and appears in both Task 4 and Task 5. `PlaceObjectTypes` is defined once in Task 5, Step 7 and used by both `Obj1` and `Obj2`. `ComboBox.ItemTemplate` takes `ListBoxItemContext` (Task 1) and `SelectedTemplate` takes `Layout.Rectangle` — both the shapes the modder plan's Task 3 sets. `EdgeActivated` carries `GraphEdgeEventArgs`, the existing type at `NodeGraphEvents.cs:127`.
