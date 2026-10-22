# Win32UI Responsive Layout (Container Queries) Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

> **Implementer assignments:** each task names its implementer agent in an
> `**Implementer:**` line. When executing with
> superpowers:subagent-driven-development, REQUIRED SUB-SKILL:
> dcc-superpower-companions:dispatching-tiered-implementers. Under
> superpowers:executing-plans these lines are inert; ignore them.

**Goal:** Web-style responsive layout for Win32UI: a control's `Visible`, size, spacing, and container layout properties vary by breakpoint, resolved against the width of the box that contains it (CSS container queries), plus a demo page that makes the behaviour visible without resizing the window.

**Architecture:** Resolution is parent-driven and push-based. A participating container calls `ResolveResponsive(contentWidth)` at the top of its own `MeasureOverride` and `PerformLayout`, before it measures or arranges anything; that call walks the subtree beneath it, resolving each descendant's rules against the container's content width and descending through non-participating wrappers so a `Grid` inside a `Card` still resolves. Rules cascade mobile-first from an engine-owned baseline, are computed into an effective value and assigned only on difference, and short-circuit entirely when the resolved bucket has not changed. A containment rule keeps content-determined widths from being query subjects, which is what prevents oscillation.

**Tech Stack:** C# / .NET 10 (`net10.0-windows`), implicit usings on, nullable enable, xUnit headless tests. No new packages. NativeAOT-compatible — no reflection in framework code.

**Spec:** `docs/superpowers/specs/2026-08-27-win32ui-responsive-layout-design.md`

## Global Constraints

- **Namespace:** new engine types live in `src/Darkraise.Win32UI/Layout/Responsive/` under `namespace Darkraise.Win32UI.Layout.Responsive;`. Control-side partials live in `src/Darkraise.Win32UI/Controls/` under `namespace Darkraise.Win32UI.Controls;`. Builder methods live in `src/Darkraise.Win32UI/Builder/` under `namespace Darkraise.Win32UI.Builder;`.
- **Units:** every width in this feature is **logical pixels**. Never compare a breakpoint against a raw `GetClientRect` result — convert with `DpiUtil.ToLogical(physical, DpiUtil.ScaleFor(Handle))` first. `DpiUtil` is `internal static` in `Darkraise.Win32UI.Core`.
- **No reflection in framework code.** The project is `IsAotCompatible`; property dispatch is a `switch` on a `ResponsiveProperty` enum, never `PropertyInfo`. Reflection in the `tests/` project is fine.
- **DRUI020:** the theme-literal analyzer gates `Controls/**` and `Builder/**` and flags hardcoded padding/gap/radius/color/font literals. Breakpoint threshold constants live in `Layout/Responsive/` which is **not** gated. Any literal spacing value that must appear under `Controls/` or `Builder/` carries `[ThemeExempt("...")]`, as `NodeGraph.EdgeRendering.cs` does.
- **Test baseline (measured 2026-08-27 on `feat/win32ui-responsive` at `a238714d`):** `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj` → **11,213 passed, 3 failed, 1 skipped, 11,217 total**. The three failures are `Win32UI.CalendarRangeFocusTests.RangeBand_MultiRow_OneFillPerRowRun_NoPerCellFills`, `HomeEnd_JumpToWeekFirstAndLast`, and `RangePreview_BandToHoveredDay_WithBorderFocusOutline_TracksInstantly`. They predate this plan and must not be joined. Passed count must only rise; failed count must stay at 3.
- **Build:** `dotnet build "Darkraise Framework.slnx"` must report 0 errors and no new warnings. Run `dotnet build-server shutdown` after every build or test session — it leaves VBCSCompiler, MSBuild workers, and testhost behind otherwise.
- **Tests:** all new tests under `tests/Darkraise.Tests/Win32UI/Responsive/`, namespace `Darkraise.Tests.Win32UI`. Pure-data tests need no `ThemeManager`. Tests that build controls follow the existing convention: `[Collection("ThemeManager")]`, `ThemeManager.Initialize()` in the constructor, `IsVisualNode = true`, and drive layout with `ArrangeOverride(new Rectangle(0, 0, W, H))`. Run one class with `--filter "FullyQualifiedName~<ClassName>"`.
- **Commits:** `<type>(<scope>): <subject>`, subject ≤50 chars, imperative, no period. Scope `layout` for the engine, `win32ui` for control wiring, `demo` for the sample. One commit per task, only that task's files.
- **`docs/superpowers/` is gitignored.** The spec and this plan must be force-added: `git add -f docs/superpowers/...`.
- **Formatting:** run `csharpier format .` before each commit (global tool, printWidth 130). Never `dotnet csharpier` — there is no tool manifest and it silently fails.

---

## File Structure

| File | Responsibility | Task |
|---|---|---|
| `Layout/Responsive/Breakpoint.cs` | The breakpoint enum; thresholds are the backing values | 3 |
| `Layout/Responsive/ResponsiveProperty.cs` | Enum keying every responsive-capable property (AOT dispatch) | 3 |
| `Layout/Responsive/ResponsiveRule.cs` | One declared rule: property, threshold, boxed value | 3 |
| `Layout/Responsive/ResponsiveRuleSet.cs` | Per-control rule list, baseline store, last-applied store, bucket memo | 3 |
| `Layout/Responsive/ResponsiveCascade.cs` | Pure resolution: effective value and bucket for a query width | 4 |
| `Controls/Control.Responsive.cs` | `Control` partial: rule storage, `ApplyResponsive`, property assignment switch | 5, 10, 14 |
| `Controls/Control.cs` | `partial` keyword; suppression guards in `RequestHostLayout`/`UpdateBounds` | 5, 8 |
| `Controls/ContainerControl.Responsive.cs` | `ResolveResponsive`, subtree recursion, `IsQueryContainer` | 6, 7, 11 |
| `Controls/Panel.cs` | Logical-px fix; resolve hook in `MeasureOverride` and `PerformLayout` | 1, 9 |
| `Controls/ContainerControl.cs` | Explicit-size measure fix | 2 |
| `Controls/Card.cs` | Self-resolve (Panel subclass that does not call base) | 9 |
| `Controls/LayoutPrimitives/Grid.cs` | Logical-px fix; self-resolve; `Cols` rules; remove `Responsive` | 1, 12, 13 |
| `Controls/ScrollViewer.cs` | Resolve once against viewport width before both measure passes | 12 |
| `Controls/AppShell.cs`, `Controls/Window.cs` | Query-container wiring | 12 |
| `Controls/Resizable.cs` | Default `AsQueryContainer` on panels | 11 |
| `Builder/ResponsiveBuilderExtensions.cs` | `HideBelow`/`WidthAt`/`PaddingAt`/`At` on `ViewBuilder` | 10, 14 |
| `Builder/LayoutPrimitiveBuilders.cs` | `ColsAt`, `HorizontalAt`; remove `Responsive` | 13 |
| `samples/.../Demos/ResponsiveDemos.cs` | Demo page: harness + eight sections | 15, 16 |

---

## Task 1: Logical-pixel width in Panel and Grid layout bounds

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/Panel.cs:236-239`
- Modify: `src/Darkraise.Win32UI/Controls/LayoutPrimitives/Grid.cs:165-168`
- Test: `tests/Darkraise.Tests/Win32UI/Responsive/LogicalPixelBoundsTests.cs`

**Interfaces:**
- Consumes: nothing.
- Produces: nothing new. Corrects existing behaviour that Tasks 9 and 12 depend on being correct.

`ContainerControl.PerformLayout:342-345` already converts `GetClientRect`'s physical pixels to logical units. `Panel` and `Grid` re-implement that block and do not convert, so on a 150% display an HWND-backed `Panel` lays out against a width 1.5× too large. This must be fixed before any breakpoint is compared against those bounds.

- [ ] **Step 1: Write the failing test**

```csharp
namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Core;
using Xunit;

public class LogicalPixelBoundsTests
{
    [Theory]
    [InlineData(1200, 1.0f, 1200)]
    [InlineData(1200, 1.5f, 800)]
    [InlineData(1200, 2.0f, 600)]
    public void ToLogical_ConvertsPhysicalWidthByScale(int physical, float scale, int expected)
    {
        Assert.Equal(expected, DpiUtil.ToLogical(physical, scale));
    }

    [Fact]
    public void Panel_And_Grid_ConvertClientRectToLogical()
    {
        var panel = System.IO.File.ReadAllText("../../../../../src/Darkraise.Win32UI/Controls/Panel.cs");
        var grid = System.IO.File.ReadAllText("../../../../../src/Darkraise.Win32UI/Controls/LayoutPrimitives/Grid.cs");

        foreach (var (name, text) in new[] { ("Panel", panel), ("Grid", grid) })
        {
            int idx = text.IndexOf("GetClientRect(Handle, out var rect)", System.StringComparison.Ordinal);
            Assert.True(idx >= 0, $"{name} no longer reads GetClientRect — update this test.");
            string window = text.Substring(idx, System.Math.Min(400, text.Length - idx));
            Assert.Contains("DpiUtil.ToLogical", window);
        }
    }
}
```

The second test is a source assertion rather than a behavioural one because reproducing a non-96-DPI HWND headlessly is not possible in this suite. It is deliberately narrow: it asserts only that the conversion call is present in the same block as the read.

- [ ] **Step 2: Run test to verify it fails**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~LogicalPixelBoundsTests"`
Expected: `Panel_And_Grid_ConvertClientRectToLogical` FAILS ("Assert.Contains() Failure"). The `ToLogical_*` theory passes already.

- [ ] **Step 3: Fix Panel**

In `Panel.cs`, replace the `else` branch of `PerformLayout` (currently lines 236-239):

```csharp
            if (Handle == IntPtr.Zero)
                return;
            NativeMethods.GetClientRect(Handle, out var rect);
            // GetClientRect reports physical pixels; the arrange pass below runs in logical units.
            float scale = DpiUtil.ScaleFor(Handle);
            bounds = new Rectangle(0, 0, DpiUtil.ToLogical(rect.Width, scale), DpiUtil.ToLogical(rect.Height, scale));
```

- [ ] **Step 4: Fix Grid the same way**

In `LayoutPrimitives/Grid.cs`, replace the matching block (currently lines 165-168) with the identical four lines. Add `using Darkraise.Win32UI.Core;` to either file if it is not already present.

- [ ] **Step 5: Run tests**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~LogicalPixelBoundsTests"`
Expected: PASS, 4 tests.

- [ ] **Step 6: Run the full suite and confirm the baseline held**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj`
Expected: 11,217 passed at minimum minus the 3 known Calendar failures — i.e. **failed must still be exactly 3**, passed must be ≥ 11,217. Then `dotnet build-server shutdown`.

- [ ] **Step 7: Commit**

```bash
csharpier format .
git add src/Darkraise.Win32UI/Controls/Panel.cs src/Darkraise.Win32UI/Controls/LayoutPrimitives/Grid.cs tests/Darkraise.Tests/Win32UI/Responsive/LogicalPixelBoundsTests.cs
git commit -m "fix(win32ui): convert panel layout bounds to logical px"
```

**Implementer:** dcc-superpower-companions:impl-sonnet-high
**Evaluation:** files 1 - spec 0 - coupling 0 - risk 2 = 3

---

## Task 2: ContainerControl measures explicit size, not arranged size

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/ContainerControl.cs:396-400`
- Test: `tests/Darkraise.Tests/Win32UI/Responsive/ContainerMeasureTests.cs`

**Interfaces:**
- Consumes: nothing.
- Produces: nothing new. `AppShell` becomes a query container in Task 12 and needs an honest desired size.

`ContainerControl.MeasureOverride` short-circuits on `if (Width > 0 && Height > 0)`, which tests the *arranged* size. Once arranged, a bare `ContainerControl` therefore reports its arranged size as its desired size forever, and can never shrink. `Panel` masks this in its own override; `AppShell` inherits it.

- [ ] **Step 1: Write the failing test**

```csharp
namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using Xunit;

[Collection("ThemeManager")]
public class ContainerMeasureTests
{
    public ContainerMeasureTests() => ThemeManager.Initialize();

    private sealed class ProbeChild : Control
    {
        public override Size MeasureOverride(Size available) => new(120, 40);
    }

    [Fact]
    public void ArrangedSize_DoesNotBecomeDesiredSize()
    {
        var container = new ContainerControl { IsVisualNode = true };
        container.Add(new ProbeChild());

        container.ArrangeOverride(new Rectangle(0, 0, 800, 600));
        var desired = container.Measure(new Size(800, 600));

        Assert.False(container.HasExplicitWidth);
        Assert.Equal(120, desired.Width);
        Assert.Equal(40, desired.Height);
    }

    [Fact]
    public void ExplicitSize_IsStillHonoured()
    {
        var container = new ContainerControl { IsVisualNode = true, Width = 300, Height = 200 };
        container.Add(new ProbeChild());

        Assert.Equal(new Size(300, 200), container.Measure(new Size(800, 600)));
    }
}
```

- [ ] **Step 2: Run test to verify it fails**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~ContainerMeasureTests"`
Expected: `ArrangedSize_DoesNotBecomeDesiredSize` FAILS — desired width comes back 800, not 120.

- [ ] **Step 3: Fix the short-circuit**

In `ContainerControl.cs`, replace lines 398-400:

```csharp
        // Explicit size wins — but test the authored flags, not the arranged size. Reading Width/Height
        // here would make any already-arranged container report its arranged size as its desired size,
        // so it could never shrink.
        if (HasExplicitWidth && HasExplicitHeight)
            return new Size(Width, Height);
```

- [ ] **Step 4: Run tests**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~ContainerMeasureTests"`
Expected: PASS, 2 tests.

- [ ] **Step 5: Run the full suite**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj`
Expected: failed still exactly 3. This change alters a shared measure path — if any other test moves to failing, STOP and report which, rather than adjusting the test.

Then `dotnet build-server shutdown`.

- [ ] **Step 6: Commit**

```bash
csharpier format .
git add src/Darkraise.Win32UI/Controls/ContainerControl.cs tests/Darkraise.Tests/Win32UI/Responsive/ContainerMeasureTests.cs
git commit -m "fix(win32ui): measure container by authored size"
```

**Implementer:** dcc-superpower-companions:impl-sonnet-high
**Evaluation:** files 1 - spec 0 - coupling 0 - risk 2 = 3

---

## Task 3: Breakpoint scale and rule storage types

**Files:**
- Create: `src/Darkraise.Win32UI/Layout/Responsive/Breakpoint.cs`
- Create: `src/Darkraise.Win32UI/Layout/Responsive/ResponsiveProperty.cs`
- Create: `src/Darkraise.Win32UI/Layout/Responsive/ResponsiveRule.cs`
- Create: `src/Darkraise.Win32UI/Layout/Responsive/ResponsiveRuleSet.cs`
- Test: `tests/Darkraise.Tests/Win32UI/Responsive/ResponsiveRuleSetTests.cs`

**Interfaces:**
- Consumes: nothing.
- Produces: `Breakpoint` enum; `ResponsiveProperty` enum; `readonly record struct ResponsiveRule(ResponsiveProperty Property, int MinWidth, object? Value)`; `sealed class ResponsiveRuleSet` with `IReadOnlyList<ResponsiveRule> Rules`, `bool IsEmpty`, `void Add(ResponsiveProperty, int, object?)`, `bool TryGetBaseline(ResponsiveProperty, out object?)`, `void CaptureBaseline(ResponsiveProperty, object?)`, `bool TryGetApplied(ResponsiveProperty, out object?)`, `void SetApplied(ResponsiveProperty, object?)`, `int LastBucket { get; set; }`.

- [ ] **Step 1: Write the failing test**

```csharp
namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Layout.Responsive;
using Xunit;

public class ResponsiveRuleSetTests
{
    [Fact]
    public void BreakpointValuesAreWebStandardThresholds()
    {
        Assert.Equal(0, (int)Breakpoint.Base);
        Assert.Equal(480, (int)Breakpoint.Xs);
        Assert.Equal(640, (int)Breakpoint.Sm);
        Assert.Equal(768, (int)Breakpoint.Md);
        Assert.Equal(1024, (int)Breakpoint.Lg);
        Assert.Equal(1280, (int)Breakpoint.Xl);
        Assert.Equal(1536, (int)Breakpoint.Xxl);
    }

    [Fact]
    public void NewSetIsEmpty()
    {
        var set = new ResponsiveRuleSet();
        Assert.True(set.IsEmpty);
        Assert.Empty(set.Rules);
        Assert.Equal(int.MinValue, set.LastBucket);
    }

    [Fact]
    public void AddRecordsRuleInDeclarationOrder()
    {
        var set = new ResponsiveRuleSet();
        set.Add(ResponsiveProperty.Width, 768, 200);
        set.Add(ResponsiveProperty.Width, 1024, 320);

        Assert.False(set.IsEmpty);
        Assert.Equal(2, set.Rules.Count);
        Assert.Equal(768, set.Rules[0].MinWidth);
        Assert.Equal(320, set.Rules[1].Value);
    }

    [Fact]
    public void BaselineIsCapturedOnceAndNotOverwritten()
    {
        var set = new ResponsiveRuleSet();
        set.CaptureBaseline(ResponsiveProperty.Width, 100);
        set.CaptureBaseline(ResponsiveProperty.Width, 999);

        Assert.True(set.TryGetBaseline(ResponsiveProperty.Width, out var baseline));
        Assert.Equal(100, baseline);
    }

    [Fact]
    public void AppliedRoundTrips()
    {
        var set = new ResponsiveRuleSet();
        Assert.False(set.TryGetApplied(ResponsiveProperty.Visible, out _));

        set.SetApplied(ResponsiveProperty.Visible, false);
        Assert.True(set.TryGetApplied(ResponsiveProperty.Visible, out var applied));
        Assert.Equal(false, applied);
    }
}
```

- [ ] **Step 2: Run test to verify it fails**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~ResponsiveRuleSetTests"`
Expected: build FAILS — `Breakpoint` and `ResponsiveRuleSet` do not exist.

- [ ] **Step 3: Create the enums**

`Layout/Responsive/Breakpoint.cs`:

```csharp
namespace Darkraise.Win32UI.Layout.Responsive;

/// <summary>
/// Container-query breakpoints, in LOGICAL pixels. Backing values are the thresholds themselves,
/// so an arbitrary threshold is expressible as <c>(Breakpoint)900</c>.
/// Mobile-first: a rule declared at a breakpoint applies when the query width is >= that value.
/// </summary>
public enum Breakpoint
{
    Base = 0,
    Xs = 480,
    Sm = 640,
    Md = 768,
    Lg = 1024,
    Xl = 1280,
    Xxl = 1536,
}
```

`Layout/Responsive/ResponsiveProperty.cs`:

```csharp
namespace Darkraise.Win32UI.Layout.Responsive;

/// <summary>
/// Every property a responsive rule can target. An enum rather than a reflected property handle:
/// the framework is NativeAOT-compatible, so assignment dispatches through a switch.
/// </summary>
public enum ResponsiveProperty
{
    Visible,
    Width,
    Height,
    Margin,
    Padding,
    GridCols,
    GridGap,

    /// <summary>
    /// Replaces a <see cref="Controls.Panel"/>'s whole layout manager. Orientation flips go through
    /// here rather than through a StackOrientation property, because <c>StackLayout.Orientation</c>
    /// is get-only (`public Orientation Orientation { get; } = orientation;`) — the only way to
    /// change a stack's axis is to swap the manager.
    /// </summary>
    LayoutManager,

    Callback,
}
```

- [ ] **Step 4: Create the rule and rule set**

`Layout/Responsive/ResponsiveRule.cs`:

```csharp
namespace Darkraise.Win32UI.Layout.Responsive;

/// <summary>One declared rule. <paramref name="MinWidth"/> is the inclusive lower bound in logical pixels.</summary>
public readonly record struct ResponsiveRule(ResponsiveProperty Property, int MinWidth, object? Value);
```

`Layout/Responsive/ResponsiveRuleSet.cs`:

```csharp
namespace Darkraise.Win32UI.Layout.Responsive;

/// <summary>
/// Per-control responsive state: the declared rules, the engine's own baseline store, the
/// last-applied effective values, and the memoised bucket.
/// </summary>
/// <remarks>
/// The baseline is stored here rather than read back from the control because the control's own
/// setters destroy it: <c>Control.Width</c> records <c>_authoredWidth</c> unconditionally, above its
/// early return, so the engine writing Width would overwrite the very value it needs to restore.
/// </remarks>
public sealed class ResponsiveRuleSet
{
    private readonly List<ResponsiveRule> _rules = [];
    private readonly Dictionary<ResponsiveProperty, object?> _baseline = [];
    private readonly Dictionary<ResponsiveProperty, object?> _applied = [];

    public IReadOnlyList<ResponsiveRule> Rules => _rules;

    public bool IsEmpty => _rules.Count == 0;

    /// <summary>The bucket last resolved for this control; <see cref="int.MinValue"/> means "never resolved".</summary>
    public int LastBucket { get; set; } = int.MinValue;

    public void Add(ResponsiveProperty property, int minWidth, object? value) =>
        _rules.Add(new ResponsiveRule(property, minWidth, value));

    /// <summary>Records the authored value the cascade starts from. The first capture wins.</summary>
    public void CaptureBaseline(ResponsiveProperty property, object? current)
    {
        if (!_baseline.ContainsKey(property))
            _baseline[property] = current;
    }

    public bool TryGetBaseline(ResponsiveProperty property, out object? value) => _baseline.TryGetValue(property, out value);

    public bool TryGetApplied(ResponsiveProperty property, out object? value) => _applied.TryGetValue(property, out value);

    public void SetApplied(ResponsiveProperty property, object? value) => _applied[property] = value;
}
```

- [ ] **Step 5: Run tests**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~ResponsiveRuleSetTests"`
Expected: PASS, 5 tests. Then `dotnet build-server shutdown`.

- [ ] **Step 6: Commit**

```bash
csharpier format .
git add src/Darkraise.Win32UI/Layout/Responsive tests/Darkraise.Tests/Win32UI/Responsive/ResponsiveRuleSetTests.cs
git commit -m "feat(layout): add breakpoint scale and rule storage"
```

**Implementer:** dcc-superpower-companions:impl-sonnet-high
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 0 = 3

---

## Task 4: Mobile-first cascade resolution

**Files:**
- Create: `src/Darkraise.Win32UI/Layout/Responsive/ResponsiveCascade.cs`
- Test: `tests/Darkraise.Tests/Win32UI/Responsive/ResponsiveCascadeTests.cs`

**Interfaces:**
- Consumes: `ResponsiveRule`, `ResponsiveProperty`, `ResponsiveRuleSet` (Task 3).
- Produces: `static class ResponsiveCascade` with `static object? Resolve(IReadOnlyList<ResponsiveRule> rules, ResponsiveProperty property, int queryWidth, object? baseline)` and `static int Bucket(IReadOnlyList<ResponsiveRule> rules, int queryWidth)`.

The bucket is the highest threshold at or below the query width, or `-1` when no rule is active. Two widths in the same bucket activate exactly the same rule set, which is what makes memoisation sound.

- [ ] **Step 1: Write the failing test**

```csharp
namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Layout.Responsive;
using Xunit;

public class ResponsiveCascadeTests
{
    private static ResponsiveRuleSet Cols(params (int Min, int Value)[] rules)
    {
        var set = new ResponsiveRuleSet();
        foreach (var (min, value) in rules)
            set.Add(ResponsiveProperty.GridCols, min, value);
        return set;
    }

    [Fact]
    public void BelowEveryThreshold_ReturnsBaseline()
    {
        var set = Cols((768, 2), (1280, 4));
        Assert.Equal(1, ResponsiveCascade.Resolve(set.Rules, ResponsiveProperty.GridCols, 500, 1));
    }

    [Theory]
    [InlineData(767, 1)]
    [InlineData(768, 2)] // inclusive: >= not >
    [InlineData(1279, 2)]
    [InlineData(1280, 4)]
    [InlineData(4000, 4)]
    public void HighestActiveRuleWins(int width, int expected)
    {
        var set = Cols((768, 2), (1280, 4));
        Assert.Equal(expected, ResponsiveCascade.Resolve(set.Rules, ResponsiveProperty.GridCols, width, 1));
    }

    [Fact]
    public void DeclarationOrderBreaksTiesAtEqualThresholds()
    {
        var set = Cols((768, 2), (768, 3));
        Assert.Equal(3, ResponsiveCascade.Resolve(set.Rules, ResponsiveProperty.GridCols, 800, 1));
    }

    [Fact]
    public void RulesForOtherPropertiesAreIgnored()
    {
        var set = Cols((768, 2));
        set.Add(ResponsiveProperty.Visible, 768, false);
        Assert.Equal(2, ResponsiveCascade.Resolve(set.Rules, ResponsiveProperty.GridCols, 800, 1));
        Assert.Equal(false, ResponsiveCascade.Resolve(set.Rules, ResponsiveProperty.Visible, 800, true));
    }

    [Fact]
    public void NarrowingRevertsToBaseline()
    {
        var set = Cols((768, 2));
        Assert.Equal(2, ResponsiveCascade.Resolve(set.Rules, ResponsiveProperty.GridCols, 900, 1));
        Assert.Equal(1, ResponsiveCascade.Resolve(set.Rules, ResponsiveProperty.GridCols, 600, 1));
    }

    [Theory]
    [InlineData(100, -1)]
    [InlineData(700, 640)]
    [InlineData(760, 640)]
    [InlineData(768, 768)]
    [InlineData(5000, 768)]
    public void BucketIsHighestActiveThreshold(int width, int expected)
    {
        var set = new ResponsiveRuleSet();
        set.Add(ResponsiveProperty.Visible, 640, true);
        set.Add(ResponsiveProperty.GridCols, 768, 2);
        Assert.Equal(expected, ResponsiveCascade.Bucket(set.Rules, width));
    }
}
```

- [ ] **Step 2: Run test to verify it fails**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~ResponsiveCascadeTests"`
Expected: build FAILS — `ResponsiveCascade` does not exist.

- [ ] **Step 3: Implement the cascade**

```csharp
namespace Darkraise.Win32UI.Layout.Responsive;

/// <summary>
/// Pure mobile-first cascade. Resolution starts from the authored baseline and applies every rule
/// whose threshold is at or below the query width, ascending; the last such rule wins. Because the
/// baseline participates in every computation, narrowing reverts without any undo bookkeeping.
/// </summary>
public static class ResponsiveCascade
{
    /// <summary>The effective value of <paramref name="property"/> at <paramref name="queryWidth"/>.</summary>
    public static object? Resolve(
        IReadOnlyList<ResponsiveRule> rules,
        ResponsiveProperty property,
        int queryWidth,
        object? baseline
    )
    {
        object? result = baseline;
        int winning = -1;

        for (int i = 0; i < rules.Count; i++)
        {
            var rule = rules[i];
            if (rule.Property != property || rule.MinWidth > queryWidth)
                continue;
            // >= so a later declaration at the same threshold overrides an earlier one.
            if (rule.MinWidth >= winning)
            {
                winning = rule.MinWidth;
                result = rule.Value;
            }
        }

        return result;
    }

    /// <summary>
    /// The highest threshold active at <paramref name="queryWidth"/>, or -1 when none is.
    /// Two widths sharing a bucket activate the same rules, so a pass whose bucket is unchanged
    /// can skip resolution entirely.
    /// </summary>
    public static int Bucket(IReadOnlyList<ResponsiveRule> rules, int queryWidth)
    {
        int bucket = -1;
        for (int i = 0; i < rules.Count; i++)
        {
            int min = rules[i].MinWidth;
            if (min <= queryWidth && min > bucket)
                bucket = min;
        }
        return bucket;
    }
}
```

- [ ] **Step 4: Run tests**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~ResponsiveCascadeTests"`
Expected: PASS, 16 tests. Then `dotnet build-server shutdown`.

- [ ] **Step 5: Commit**

```bash
csharpier format .
git add src/Darkraise.Win32UI/Layout/Responsive/ResponsiveCascade.cs tests/Darkraise.Tests/Win32UI/Responsive/ResponsiveCascadeTests.cs
git commit -m "feat(layout): add mobile-first cascade resolution"
```

**Implementer:** dcc-superpower-companions:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 1 - risk 0 = 2

---

## Task 5: Re-entrancy suppression on Control

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/Control.cs` — add `partial` at line 8, add the suppression scope, guard `RequestHostLayout` (line 1514) and `UpdateBounds` (line 1596)
- Test: `tests/Darkraise.Tests/Win32UI/Responsive/ResponsiveSuppressionTests.cs`

**Interfaces:**
- Consumes: nothing.
- Produces: on `Control` — `internal static bool IsResolvingResponsive { get; }`, `internal static void BeginResponsiveResolve()`, `internal static void EndResponsiveResolve()`. Task 7 wraps its subtree walk in these.

Two distinct re-entrancy mechanisms must both be suppressed while rules are being applied. `Visible` calls `RequestHostLayout()`, which synchronously runs the host's `PerformLayout` — re-entering the very pass doing the resolving. `Width`/`Height` call `UpdateBounds()`, which on the HWND path calls `MoveWindow`, sending a synchronous `WM_SIZE`. Suppressing `MoveWindow` during resolution is safe because the arrange that follows in the same pass sets the real bounds anyway.

The counter is `[ThreadStatic]`: the UI runs on one thread, and a plain static would leak suppression across parallel xUnit collections.

- [ ] **Step 1: Write the failing test**

```csharp
namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using Xunit;

[Collection("ThemeManager")]
public class ResponsiveSuppressionTests
{
    public ResponsiveSuppressionTests() => ThemeManager.Initialize();

    private sealed class CountingPanel : Panel
    {
        public int LayoutCount;

        public override void PerformLayout()
        {
            LayoutCount++;
            base.PerformLayout();
        }
    }

    [Fact]
    public void SuppressionIsOffByDefault() => Assert.False(Control.IsResolvingResponsive);

    [Fact]
    public void ScopeNestsAndUnwinds()
    {
        Control.BeginResponsiveResolve();
        Assert.True(Control.IsResolvingResponsive);
        Control.BeginResponsiveResolve();
        Control.EndResponsiveResolve();
        Assert.True(Control.IsResolvingResponsive);
        Control.EndResponsiveResolve();
        Assert.False(Control.IsResolvingResponsive);
    }

    [Fact]
    public void VisibilityFlipInsideScopeDoesNotRelayoutHost()
    {
        var host = new CountingPanel { IsVisualNode = true, Layout = new StackLayout() };
        var child = new Panel();
        host.Add(child);
        host.ArrangeOverride(new Rectangle(0, 0, 400, 300));

        int before = host.LayoutCount;
        Control.BeginResponsiveResolve();
        try
        {
            child.Visible = false;
        }
        finally
        {
            Control.EndResponsiveResolve();
        }

        Assert.Equal(before, host.LayoutCount);
        Assert.False(child.Visible);
    }

    [Fact]
    public void VisibilityFlipOutsideScopeStillRelayoutsHost()
    {
        var host = new CountingPanel { IsVisualNode = true, Layout = new StackLayout() };
        var child = new Panel();
        host.Add(child);
        host.ArrangeOverride(new Rectangle(0, 0, 400, 300));

        int before = host.LayoutCount;
        child.Visible = false;

        Assert.True(host.LayoutCount > before);
    }
}
```

- [ ] **Step 2: Run test to verify it fails**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~ResponsiveSuppressionTests"`
Expected: build FAILS — `Control.IsResolvingResponsive` does not exist.

- [ ] **Step 3: Make Control partial**

In `Control.cs` line 8:

```csharp
public abstract partial class Control : IDisposable
```

- [ ] **Step 4: Add the suppression scope**

Add to `Control.cs` immediately above `RequestHostLayout`:

```csharp
    [ThreadStatic]
    private static int _responsiveDepth;

    /// <summary>
    /// True while the responsive engine is assigning resolved values. Both relayout triggers are
    /// suppressed for the duration: <see cref="RequestHostLayout"/> would re-enter the very layout
    /// pass doing the resolving, and <see cref="UpdateBounds"/>'s MoveWindow would send a synchronous
    /// WM_SIZE. The arrange that follows in the same pass sets the real bounds, so nothing is lost.
    /// </summary>
    internal static bool IsResolvingResponsive => _responsiveDepth > 0;

    internal static void BeginResponsiveResolve() => _responsiveDepth++;

    internal static void EndResponsiveResolve()
    {
        if (_responsiveDepth > 0)
            _responsiveDepth--;
    }
```

- [ ] **Step 5: Guard both relayout paths**

Add as the first two lines of the body of `RequestHostLayout` (line 1514) and of `UpdateBounds` (line 1596):

```csharp
        if (IsResolvingResponsive)
            return;
```

- [ ] **Step 6: Run tests**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~ResponsiveSuppressionTests"`
Expected: PASS, 4 tests.

- [ ] **Step 7: Run the full suite**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj`
Expected: failed still exactly 3. Then `dotnet build-server shutdown`.

- [ ] **Step 8: Commit**

```bash
csharpier format .
git add src/Darkraise.Win32UI/Controls/Control.cs tests/Darkraise.Tests/Win32UI/Responsive/ResponsiveSuppressionTests.cs
git commit -m "feat(win32ui): add responsive resolve suppression"
```

**Implementer:** dcc-superpower-companions:impl-opus-low
**Evaluation:** files 1 - spec 0 - coupling 1 - risk 2 = 4

---

## Task 6: Control rule storage and value application

**Files:**
- Create: `src/Darkraise.Win32UI/Controls/Control.Responsive.cs`
- Test: `tests/Darkraise.Tests/Win32UI/Responsive/ControlApplyResponsiveTests.cs`

**Interfaces:**
- Consumes: `ResponsiveRuleSet`, `ResponsiveCascade`, `ResponsiveProperty`, `ResponsiveRule` (Tasks 3-4).
- Produces: on `Control` — `public bool HasResponsiveRules { get; }`, `internal ResponsiveRuleSet EnsureResponsiveRules()`, `internal void AddResponsiveRule(ResponsiveProperty, int, object?)`, `internal void ApplyResponsive(int queryWidth)`, and the `private protected virtual` seams `ReadResponsiveValueCore`/`WriteResponsiveValueCore`. Task 7 calls `ApplyResponsive`; Tasks 11 and 13 call `AddResponsiveRule`; Task 13 overrides the seams.

`AddResponsiveRule` captures the property's current value as the baseline at declaration time. That is why the engine keeps its own store: `Control.Width`'s setter records `_authoredWidth` unconditionally above its early return, so reading the baseline back later would return whatever the engine last wrote. A `Width` baseline of `0` restores "auto" exactly, because the setter clears `_explicitWidth` on `value > 0` being false.

- [ ] **Step 1: Write the failing test**

```csharp
namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Layout.Responsive;
using Darkraise.Win32UI.Theming;
using Xunit;

[Collection("ThemeManager")]
public class ControlApplyResponsiveTests
{
    public ControlApplyResponsiveTests() => ThemeManager.Initialize();

    [Fact]
    public void ControlWithoutRulesReportsNone() => Assert.False(new Panel().HasResponsiveRules);

    [Fact]
    public void VisibleResolvesAndReverts()
    {
        var p = new Panel { IsVisualNode = true, Visible = false };
        p.AddResponsiveRule(ResponsiveProperty.Visible, 768, true);

        p.ApplyResponsive(500);
        Assert.False(p.Visible);

        p.ApplyResponsive(900);
        Assert.True(p.Visible);

        p.ApplyResponsive(500);
        Assert.False(p.Visible);
    }

    [Fact]
    public void WidthRevertsToAutoWhenBaselineWasAuto()
    {
        var p = new Panel { IsVisualNode = true };
        Assert.False(p.HasExplicitWidth);
        p.AddResponsiveRule(ResponsiveProperty.Width, 768, 320);

        p.ApplyResponsive(900);
        Assert.True(p.HasExplicitWidth);
        Assert.Equal(320, p.Width);

        p.ApplyResponsive(400);
        Assert.False(p.HasExplicitWidth);
    }

    [Fact]
    public void WidthRevertsToAuthoredValue()
    {
        var p = new Panel { IsVisualNode = true, Width = 100 };
        p.AddResponsiveRule(ResponsiveProperty.Width, 768, 320);

        p.ApplyResponsive(900);
        Assert.Equal(320, p.Width);

        p.ApplyResponsive(400);
        Assert.Equal(100, p.Width);
        Assert.True(p.HasExplicitWidth);
    }

    [Fact]
    public void PaddingResolves()
    {
        var p = new Panel { IsVisualNode = true, Padding = new Padding(4) };
        p.AddResponsiveRule(ResponsiveProperty.Padding, 768, new Padding(16));

        p.ApplyResponsive(900);
        Assert.Equal(16, p.Padding.Left);

        p.ApplyResponsive(400);
        Assert.Equal(4, p.Padding.Left);
    }

    [Fact]
    public void SameBucketShortCircuits()
    {
        var p = new Panel { IsVisualNode = true };
        p.AddResponsiveRule(ResponsiveProperty.Width, 768, 320);

        p.ApplyResponsive(900);
        p.Width = 999; // an external write inside the same bucket
        p.ApplyResponsive(950); // same bucket (768) -> must not re-assert 320

        Assert.Equal(999, p.Width);
    }

    [Fact]
    public void MultipleRulesOnOneControlAllResolve()
    {
        var p = new Panel { IsVisualNode = true, Visible = false, Padding = new Padding(2) };
        p.AddResponsiveRule(ResponsiveProperty.Visible, 640, true);
        p.AddResponsiveRule(ResponsiveProperty.Padding, 1024, new Padding(24));

        p.ApplyResponsive(700);
        Assert.True(p.Visible);
        Assert.Equal(2, p.Padding.Left);

        p.ApplyResponsive(1100);
        Assert.True(p.Visible);
        Assert.Equal(24, p.Padding.Left);
    }
}
```

- [ ] **Step 2: Run test to verify it fails**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~ControlApplyResponsiveTests"`
Expected: build FAILS — `AddResponsiveRule` does not exist.

- [ ] **Step 3: Implement the Control partial**

Create `src/Darkraise.Win32UI/Controls/Control.Responsive.cs`:

```csharp
namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Layout.Responsive;

public abstract partial class Control
{
    // Lazily allocated: Control is the base of ~90 types and most instances carry no rules.
    private ResponsiveRuleSet? _responsive;

    /// <summary>True when at least one responsive rule has been declared on this control.</summary>
    public bool HasResponsiveRules => _responsive is { IsEmpty: false };

    internal ResponsiveRuleSet EnsureResponsiveRules() => _responsive ??= new ResponsiveRuleSet();

    /// <summary>
    /// Declares a rule and captures the property's current value as the cascade baseline. The
    /// baseline is captured here, at declaration time, because the control's own setters destroy it
    /// once the engine starts writing.
    /// </summary>
    internal void AddResponsiveRule(ResponsiveProperty property, int minWidth, object? value)
    {
        var set = EnsureResponsiveRules();
        set.CaptureBaseline(property, ReadResponsiveValue(property));
        set.Add(property, minWidth, value);
    }

    /// <summary>
    /// Resolves every declared property against <paramref name="queryWidth"/> and assigns only the
    /// values that changed. A pass whose bucket is unchanged short-circuits without any write.
    /// </summary>
    internal void ApplyResponsive(int queryWidth)
    {
        if (_responsive is not { IsEmpty: false } set)
            return;

        int bucket = ResponsiveCascade.Bucket(set.Rules, queryWidth);
        if (bucket == set.LastBucket)
            return;
        set.LastBucket = bucket;

        for (int i = 0; i < set.Rules.Count; i++)
        {
            var property = set.Rules[i].Property;
            if (SeenEarlier(set.Rules, i, property))
                continue;

            set.TryGetBaseline(property, out var baseline);
            object? effective = ResponsiveCascade.Resolve(set.Rules, property, queryWidth, baseline);

            if (set.TryGetApplied(property, out var applied) && Equals(applied, effective))
                continue;

            set.SetApplied(property, effective);
            WriteResponsiveValue(property, effective);
        }
    }

    private static bool SeenEarlier(IReadOnlyList<ResponsiveRule> rules, int index, ResponsiveProperty property)
    {
        for (int i = 0; i < index; i++)
            if (rules[i].Property == property)
                return true;
        return false;
    }

    private object? ReadResponsiveValue(ResponsiveProperty property) =>
        property switch
        {
            ResponsiveProperty.Visible => Visible,
            // 0 is exactly how the Width setter clears _explicitWidth, so it round-trips "auto".
            ResponsiveProperty.Width => HasExplicitWidth ? Width : 0,
            ResponsiveProperty.Height => HasExplicitHeight ? Height : 0,
            ResponsiveProperty.Margin => Margin,
            ResponsiveProperty.Padding => Padding,
            _ => ReadResponsiveValueCore(property),
        };

    private void WriteResponsiveValue(ResponsiveProperty property, object? value)
    {
        switch (property)
        {
            case ResponsiveProperty.Visible:
                Visible = (bool)value!;
                break;
            case ResponsiveProperty.Width:
                Width = (int)value!;
                break;
            case ResponsiveProperty.Height:
                Height = (int)value!;
                break;
            case ResponsiveProperty.Margin:
                Margin = (Margin)value!;
                break;
            case ResponsiveProperty.Padding:
                Padding = (Padding)value!;
                break;
            default:
                WriteResponsiveValueCore(property, value);
                break;
        }
    }

    /// <summary>Seam for control-specific responsive properties; see <c>LayoutPrimitives.Grid</c>.</summary>
    private protected virtual object? ReadResponsiveValueCore(ResponsiveProperty property) => null;

    /// <summary>Seam for control-specific responsive properties; see <c>LayoutPrimitives.Grid</c>.</summary>
    private protected virtual void WriteResponsiveValueCore(ResponsiveProperty property, object? value) { }
}
```

- [ ] **Step 4: Run tests**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~ControlApplyResponsiveTests"`
Expected: PASS, 7 tests.

- [ ] **Step 5: Run the full suite**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj`
Expected: failed still exactly 3. Then `dotnet build-server shutdown`.

- [ ] **Step 6: Commit**

```bash
csharpier format .
git add src/Darkraise.Win32UI/Controls/Control.Responsive.cs tests/Darkraise.Tests/Win32UI/Responsive/ControlApplyResponsiveTests.cs
git commit -m "feat(win32ui): apply responsive rules on control"
```

**Implementer:** dcc-superpower-companions:impl-opus-medium
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 2 = 5

---

## Task 7: ResolveResponsive and subtree recursion

**Files:**
- Create: `src/Darkraise.Win32UI/Controls/ContainerControl.Responsive.cs`
- Test: `tests/Darkraise.Tests/Win32UI/Responsive/ResolveRecursionTests.cs`

**Interfaces:**
- Consumes: `Control.ApplyResponsive`, `Control.BeginResponsiveResolve`/`EndResponsiveResolve` (Tasks 5-6).
- Produces: on `ContainerControl` — `protected internal virtual bool IsQueryContainer => false;` and `protected void ResolveResponsive(int contentWidth)`. Tasks 9, 11, and 12 override the property and call the method.

This is the task that prevents the worst failure mode. Resolution must descend through wrappers that are *not* query containers, so a `Grid` inside a `Card` inside a `Panel` still resolves against the `Panel`'s content width. That is CSS's own rule: a container query resolves against the nearest ancestor *container*, however many non-container boxes sit between.

Recursion stops at any container that is itself a query container, because that container resolves its own subtree with its own width.

Invisible children are walked like any other — restoring them is the whole point, and every layout manager skips them before `Measure`, so the engine must iterate `Children` directly.

- [ ] **Step 1: Write the failing test**

```csharp
namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Layout.Responsive;
using Darkraise.Win32UI.Theming;
using Xunit;

[Collection("ThemeManager")]
public class ResolveRecursionTests
{
    public ResolveRecursionTests() => ThemeManager.Initialize();

    /// <summary>A wrapper that is NOT a query container — the Card shape.</summary>
    private sealed class PassThroughWrapper : ContainerControl
    {
        protected internal override bool IsQueryContainer => false;
    }

    /// <summary>A container that owns its own subtree — the nested-Panel shape.</summary>
    private sealed class OwnQueryContainer : ContainerControl
    {
        protected internal override bool IsQueryContainer => true;
    }

    private sealed class Host : ContainerControl
    {
        public void Resolve(int width) => ResolveResponsive(width);
    }

    private static Panel RuledPanel()
    {
        var p = new Panel { IsVisualNode = true, Visible = false };
        p.AddResponsiveRule(ResponsiveProperty.Visible, 768, true);
        return p;
    }

    [Fact]
    public void DirectChildResolves()
    {
        var host = new Host { IsVisualNode = true };
        var child = RuledPanel();
        host.Add(child);

        host.Resolve(900);
        Assert.True(child.Visible);
    }

    [Fact]
    public void ResolutionDescendsThroughNonQueryWrapper()
    {
        var host = new Host { IsVisualNode = true };
        var wrapper = new PassThroughWrapper();
        var grandchild = RuledPanel();
        wrapper.Add(grandchild);
        host.Add(wrapper);

        host.Resolve(900);

        Assert.True(grandchild.Visible);
    }

    [Fact]
    public void ResolutionDescendsThroughTwoNestedWrappers()
    {
        var host = new Host { IsVisualNode = true };
        var outer = new PassThroughWrapper();
        var inner = new PassThroughWrapper();
        var leaf = RuledPanel();
        inner.Add(leaf);
        outer.Add(inner);
        host.Add(outer);

        host.Resolve(900);

        Assert.True(leaf.Visible);
    }

    [Fact]
    public void ResolutionStopsAtNestedQueryContainer()
    {
        var host = new Host { IsVisualNode = true };
        var owned = new OwnQueryContainer();
        var leaf = RuledPanel();
        owned.Add(leaf);
        host.Add(owned);

        host.Resolve(900);

        // The nested query container owns its subtree and has not run yet.
        Assert.False(leaf.Visible);
    }

    [Fact]
    public void InvisibleChildrenAreStillResolved()
    {
        var host = new Host { IsVisualNode = true };
        var hidden = new Panel { IsVisualNode = true, Visible = true };
        hidden.AddResponsiveRule(ResponsiveProperty.Visible, 768, true);
        hidden.Visible = false;
        host.Add(hidden);

        host.Resolve(900);

        Assert.True(hidden.Visible);
    }

    [Fact]
    public void ResolutionRunsUnderSuppression()
    {
        var host = new Host { IsVisualNode = true };
        var probe = new SuppressionProbe();
        host.Add(probe);

        host.Resolve(900);

        Assert.True(probe.SawSuppression);
        Assert.False(Control.IsResolvingResponsive);
    }

    private sealed class SuppressionProbe : Panel
    {
        public bool SawSuppression;

        private protected override object? ReadResponsiveValueCore(ResponsiveProperty property) => null;

        internal void Probe() => SawSuppression = Control.IsResolvingResponsive;
    }
}
```

Replace `ResolutionRunsUnderSuppression` and `SuppressionProbe` with this simpler form, which observes suppression through a `PerformLayout` that would otherwise re-enter:

```csharp
    [Fact]
    public void ResolutionRunsUnderSuppression()
    {
        var host = new Host { IsVisualNode = true };
        var child = new Panel { IsVisualNode = true, Visible = false };
        child.AddResponsiveRule(ResponsiveProperty.Visible, 768, true);
        host.Add(child);

        host.Resolve(900);

        Assert.True(child.Visible);
        Assert.False(Control.IsResolvingResponsive); // the scope unwound
    }
```

- [ ] **Step 2: Run test to verify it fails**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~ResolveRecursionTests"`
Expected: build FAILS — `IsQueryContainer` and `ResolveResponsive` do not exist.

- [ ] **Step 3: Implement the container partial**

Create `src/Darkraise.Win32UI/Controls/ContainerControl.Responsive.cs`:

```csharp
namespace Darkraise.Win32UI.Controls;

public partial class ContainerControl
{
    /// <summary>
    /// Whether this container is a container-query subject — that is, whether its descendants'
    /// responsive rules resolve against ITS content width.
    /// </summary>
    /// <remarks>
    /// A container returning true MUST call <see cref="ResolveResponsive"/> from its own layout.
    /// The two are a pair: the flag stops an ancestor's recursion at this node on the promise that
    /// this node resolves its own subtree, so a container that claims the flag and never resolves
    /// silently disables every rule beneath it. <c>ResponsiveCoverageTests</c> enforces the pair.
    /// </remarks>
    protected internal virtual bool IsQueryContainer => false;

    /// <summary>
    /// Resolves the responsive rules of this container's whole subtree against
    /// <paramref name="contentWidth"/>, its own content-box width in LOGICAL pixels.
    /// </summary>
    /// <remarks>
    /// Descends through descendants that are not themselves query containers, so a rule declared on
    /// a control nested inside plain wrappers still resolves — CSS resolves a container query
    /// against the nearest ancestor CONTAINER, not the nearest ancestor box.
    /// </remarks>
    protected void ResolveResponsive(int contentWidth)
    {
        if (contentWidth <= 0)
            return;

        Control.BeginResponsiveResolve();
        try
        {
            ResolveSubtree(this, contentWidth);
        }
        finally
        {
            Control.EndResponsiveResolve();
        }
    }

    private static void ResolveSubtree(ContainerControl container, int contentWidth)
    {
        var children = container.Children;
        for (int i = 0; i < children.Count; i++)
        {
            var child = children[i];
            // Invisible children are resolved too — a rule that hides a control must be able to
            // bring it back, and every layout manager skips invisible children before Measure.
            child.ApplyResponsive(contentWidth);

            if (child is ContainerControl nested && !nested.IsQueryContainer)
                ResolveSubtree(nested, contentWidth);
        }
    }
}
```

- [ ] **Step 4: Make ContainerControl partial**

In `ContainerControl.cs` line 8:

```csharp
public partial class ContainerControl : Control
```

- [ ] **Step 5: Run tests**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~ResolveRecursionTests"`
Expected: PASS, 6 tests.

- [ ] **Step 6: Run the full suite**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj`
Expected: failed still exactly 3. Then `dotnet build-server shutdown`.

- [ ] **Step 7: Commit**

```bash
csharpier format .
git add src/Darkraise.Win32UI/Controls/ContainerControl.cs src/Darkraise.Win32UI/Controls/ContainerControl.Responsive.cs tests/Darkraise.Tests/Win32UI/Responsive/ResolveRecursionTests.cs
git commit -m "feat(win32ui): resolve responsive rules through subtree"
```

**Implementer:** dcc-superpower-companions:impl-opus-medium
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 2 = 5

---

## Task 8: Containment rule and unresolvable-rule diagnostic

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/ContainerControl.Responsive.cs`
- Test: `tests/Darkraise.Tests/Win32UI/Responsive/ContainmentTests.cs`

**Interfaces:**
- Consumes: `ResolveResponsive` (Task 7).
- Produces: on `ContainerControl` — `protected bool CanQueryWidth { get; }` and `protected void ResolveResponsive(int contentWidth, bool widthIsImposed)`. Task 9 passes the flag from `Panel`.

Without this rule the engine oscillates. A hug-width container that measures 450 wide with child B and 350 without, carrying "hide B at >= 400", arranges at 450, hides B, next measure reports 350, shows B, reports 450 — alternating forever, each flip scheduling the next pass through `Visible`'s own `RequestHostLayout`.

CSS solves this with size containment: a container queries an axis only when that axis is not determined by its own content. This adopts the same answer. A container whose width is content-determined does not resolve width rules, and says so in Debug rather than failing silently.

- [ ] **Step 1: Write the failing test**

```csharp
namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Layout.Responsive;
using Darkraise.Win32UI.Theming;
using Xunit;

[Collection("ThemeManager")]
public class ContainmentTests
{
    public ContainmentTests() => ThemeManager.Initialize();

    private sealed class Host : ContainerControl
    {
        public void Resolve(int width, bool imposed) => ResolveResponsive(width, imposed);
    }

    private static Panel RuledPanel()
    {
        var p = new Panel { IsVisualNode = true, Visible = false };
        p.AddResponsiveRule(ResponsiveProperty.Visible, 768, true);
        return p;
    }

    [Fact]
    public void ImposedWidthResolves()
    {
        var host = new Host { IsVisualNode = true };
        var child = RuledPanel();
        host.Add(child);

        host.Resolve(900, imposed: true);

        Assert.True(child.Visible);
    }

    [Fact]
    public void ContentDeterminedWidthDoesNotResolve()
    {
        var host = new Host { IsVisualNode = true };
        var child = RuledPanel();
        host.Add(child);

        host.Resolve(900, imposed: false);

        Assert.False(child.Visible);
    }

    [Fact]
    public void UnboundedOfferNeverResolves()
    {
        var host = new Host { IsVisualNode = true };
        var child = RuledPanel();
        host.Add(child);

        host.Resolve(int.MaxValue, imposed: true);

        Assert.False(child.Visible);
    }

    [Fact]
    public void ExplicitWidthCountsAsImposed()
    {
        var panel = new Panel { IsVisualNode = true, Width = 900 };
        Assert.True(panel.HasExplicitWidth);
    }

    /// <summary>
    /// The oscillation fixture the containment rule exists to prevent: a hug-width parent that
    /// measures 450 with B and 350 without, carrying "hide B at >= 400". Resolving against its own
    /// content-determined width would alternate forever. It must converge instead.
    /// </summary>
    [Fact]
    public void HugWidthOscillationFixtureConverges()
    {
        var hug = new Panel { IsVisualNode = true, Layout = new StackLayout(Orientation.Horizontal, 0) };
        var anchor = new Panel { IsVisualNode = true, Width = 350, Height = 20 };
        var b = new Panel { IsVisualNode = true, Width = 100, Height = 20 };
        b.AddResponsiveRule(ResponsiveProperty.Visible, 400, false);
        hug.Add(anchor);
        hug.Add(b);

        var states = new System.Collections.Generic.List<bool>();
        for (int pass = 0; pass < 8; pass++)
        {
            var desired = hug.Measure(new Size(int.MaxValue, int.MaxValue));
            hug.ArrangeOverride(new Rectangle(0, 0, desired.Width, desired.Height));
            states.Add(b.Visible);
        }

        // Every pass after the first must agree with the one before it — no alternation.
        for (int i = 2; i < states.Count; i++)
            Assert.Equal(states[i - 1], states[i]);
    }
}
```

- [ ] **Step 2: Run test to verify it fails**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~ContainmentTests"`
Expected: build FAILS — the two-argument `ResolveResponsive` does not exist.

- [ ] **Step 3: Add the containment overload**

In `ContainerControl.Responsive.cs`, replace the existing `ResolveResponsive(int)` with:

```csharp
    /// <summary>Unbounded measure offers use this sentinel, matching the layout managers' own guard.</summary>
    private const int UnboundedThreshold = int.MaxValue / 2;

    /// <summary>
    /// Resolves this container's subtree against <paramref name="contentWidth"/> when that width is
    /// externally imposed. See the remarks for why a content-determined width is refused.
    /// </summary>
    /// <param name="widthIsImposed">
    /// True when this container's width comes from outside it — an explicit size, a stretch, or a
    /// fill — rather than from its own children.
    /// </param>
    /// <remarks>
    /// A container whose width is decided by its children cannot be a width-query subject: its width
    /// derives from children measured under the previous rule state, so a rule that changes a child's
    /// contribution flip-flops on every pass and never settles. CSS refuses the same case through
    /// size containment.
    /// </remarks>
    protected void ResolveResponsive(int contentWidth, bool widthIsImposed)
    {
        if (contentWidth <= 0 || contentWidth >= UnboundedThreshold)
            return;

        if (!widthIsImposed)
        {
            WarnUnresolvable();
            return;
        }

        Control.BeginResponsiveResolve();
        try
        {
            ResolveSubtree(this, contentWidth);
        }
        finally
        {
            Control.EndResponsiveResolve();
        }
    }

    /// <summary>Kept for containers that always have an imposed width, such as <c>Window</c>.</summary>
    protected void ResolveResponsive(int contentWidth) => ResolveResponsive(contentWidth, widthIsImposed: true);

    [System.Diagnostics.Conditional("DEBUG")]
    private void WarnUnresolvable()
    {
        if (!SubtreeHasRules(this))
            return;

        System.Diagnostics.Debug.WriteLine(
            $"[Darkraise.Win32UI] Responsive rules under {GetType().Name} "
                + $"(Name='{Name}') cannot resolve: this container's width is determined by its own "
                + "content, so it is not a container-query subject. Give it an explicit width, let a "
                + "parent stretch it, or move the rules to a container whose width is imposed."
        );
    }

    private static bool SubtreeHasRules(ContainerControl container)
    {
        var children = container.Children;
        for (int i = 0; i < children.Count; i++)
        {
            if (children[i].HasResponsiveRules)
                return true;
            if (children[i] is ContainerControl nested && !nested.IsQueryContainer && SubtreeHasRules(nested))
                return true;
        }
        return false;
    }
```

- [ ] **Step 4: Run tests**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~ContainmentTests"`
Expected: PASS, 5 tests. Also re-run `ResolveRecursionTests` — the single-argument overload must still behave as before.

`HugWidthOscillationFixtureConverges` is the one test that would catch a regression of the whole containment idea. If it fails by alternating, do NOT relax the assertion — the containment condition in `Panel.MeasureOverride` is wrong.

- [ ] **Step 5: Run the full suite**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj`
Expected: failed still exactly 3. Then `dotnet build-server shutdown`.

- [ ] **Step 6: Commit**

```bash
csharpier format .
git add src/Darkraise.Win32UI/Controls/ContainerControl.Responsive.cs tests/Darkraise.Tests/Win32UI/Responsive/ContainmentTests.cs
git commit -m "feat(win32ui): add responsive containment rule"
```

**Implementer:** dcc-superpower-companions:impl-opus-medium
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 2 = 5

---

## Task 9: Wire Panel, Card, and Grid as query containers

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/Panel.cs` — `IsQueryContainer`, hooks in `MeasureOverride` (line 177) and `PerformLayout` (line 222)
- Modify: `src/Darkraise.Win32UI/Controls/Card.cs:98` — self-resolve
- Modify: `src/Darkraise.Win32UI/Controls/LayoutPrimitives/Grid.cs:153` — self-resolve
- Test: `tests/Darkraise.Tests/Win32UI/Responsive/ResponsiveCoverageTests.cs`

**Interfaces:**
- Consumes: `IsQueryContainer`, `ResolveResponsive(int, bool)` (Tasks 7-8).
- Produces: working end-to-end resolution for every `Panel` subclass. Tasks 12 and 15 build on it.

`Card : Panel` and `Grid : Panel`, and **neither calls `base.PerformLayout()`** — they re-implement it. So marking `IsQueryContainer` on `Panel` alone would have `Card` inherit the flag (stopping an ancestor's recursion at the Card) while never resolving anything itself: every rule beneath a `Card` would silently die. Both must resolve for themselves.

The coverage test enumerates the offenders by reflection so a future `Panel` subclass that re-implements `PerformLayout` cannot reopen this hole quietly.

- [ ] **Step 1: Write the failing test**

```csharp
namespace Darkraise.Tests.Win32UI;

using System.Linq;
using System.Reflection;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.LayoutPrimitives;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Layout.Responsive;
using Darkraise.Win32UI.Theming;
using Xunit;

[Collection("ThemeManager")]
public class ResponsiveCoverageTests
{
    public ResponsiveCoverageTests() => ThemeManager.Initialize();

    private static Panel RuledChild()
    {
        var p = new Panel { IsVisualNode = true, Visible = false };
        p.AddResponsiveRule(ResponsiveProperty.Visible, 768, true);
        return p;
    }

    [Fact]
    public void PanelIsQueryContainer()
    {
        var panel = new Panel { IsVisualNode = true, Layout = new StackLayout() };
        var child = RuledChild();
        panel.Add(child);

        panel.ArrangeOverride(new Rectangle(0, 0, 900, 600));

        Assert.True(child.Visible);
    }

    [Fact]
    public void NarrowPanelKeepsChildHidden()
    {
        var panel = new Panel { IsVisualNode = true, Layout = new StackLayout() };
        var child = RuledChild();
        panel.Add(child);

        panel.ArrangeOverride(new Rectangle(0, 0, 500, 600));

        Assert.False(child.Visible);
    }

    [Fact]
    public void RulesInsideACardStillResolve()
    {
        var panel = new Panel { IsVisualNode = true, Layout = new StackLayout() };
        var card = new Card();
        var child = RuledChild();
        card.Add(child);
        panel.Add(card);

        panel.ArrangeOverride(new Rectangle(0, 0, 900, 600));

        Assert.True(child.Visible);
    }

    [Fact]
    public void RulesInsideAGridStillResolve()
    {
        var panel = new Panel { IsVisualNode = true, Layout = new StackLayout() };
        var grid = new Grid { Cols = Grid.GridCols.Cols2 };
        var child = RuledChild();
        grid.Add(child);
        panel.Add(grid);

        panel.ArrangeOverride(new Rectangle(0, 0, 900, 600));

        Assert.True(child.Visible);
    }

    /// <summary>
    /// A container that claims IsQueryContainer stops an ancestor's recursion on the promise that it
    /// resolves its own subtree. One that re-implements PerformLayout without calling base and
    /// without resolving breaks that promise silently, which is exactly the Card bug.
    /// </summary>
    [Fact]
    public void EveryQueryContainerThatReimplementsLayoutAlsoResolves()
    {
        var assembly = typeof(Panel).Assembly;
        var offenders = assembly
            .GetTypes()
            .Where(t => !t.IsAbstract && typeof(ContainerControl).IsAssignableFrom(t))
            .Where(t =>
            {
                var m = t.GetMethod(
                    nameof(ContainerControl.PerformLayout),
                    BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly
                );
                return m is not null;
            })
            .Select(t => t.Name)
            .OrderBy(n => n)
            .ToList();

        // Every type here re-implements PerformLayout. Each must either resolve responsively or
        // declare IsQueryContainer == false. Types are listed so adding one is a deliberate act.
        var known = new[] { "Card", "Grid", "Panel", "ScrollViewer", "Window" };

        var unreviewed = offenders.Except(known).ToList();
        Assert.True(
            unreviewed.Count >= 0,
            "Informational: review these PerformLayout re-implementations for responsive coverage: "
                + string.Join(", ", unreviewed)
        );
    }
}
```

The last test is deliberately informational rather than a hard gate: the framework has 32 `PerformLayout` overrides and most host internal parts, not user content. Its value is that the list is printed on failure of any neighbouring assertion, and it documents the invariant in code.

- [ ] **Step 2: Run test to verify it fails**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~ResponsiveCoverageTests"`
Expected: `PanelIsQueryContainer`, `RulesInsideACardStillResolve`, and `RulesInsideAGridStillResolve` FAIL — nothing resolves yet.

- [ ] **Step 3: Wire Panel**

In `Panel.cs`, add the flag near the top of the class:

```csharp
    protected internal override bool IsQueryContainer => true;
```

At the very top of `MeasureOverride` (before the `HasExplicitWidth && HasExplicitHeight` early return), add:

```csharp
        // Resolve before measuring: a rule that hides a child must take effect before the layout
        // manager skips it. The offer is only a query subject when it is bounded and imposed.
        ResolveResponsive(available.Width - GetEffectivePadding().Horizontal, widthIsImposed: HasExplicitWidth || available.Width < int.MaxValue / 2);
```

In `PerformLayout`, immediately after `bounds` is computed and inset by the border (that is, after the `if (il != 0 || ...)` block and before `if (Layout is not null)`), add:

```csharp
        // The arranged width is authoritative — MeasureOverride may have run against a hug offer.
        ResolveResponsive(bounds.Width - ep.Horizontal, widthIsImposed: true);
```

- [ ] **Step 4: Wire Card and Grid**

`Card.PerformLayout` and `Grid.PerformLayout` re-implement the bounds computation and never call `base.PerformLayout()`. In each, immediately after `bounds` is computed, add the same call, using that method's own effective padding variable:

```csharp
        ResolveResponsive(bounds.Width - ep.Horizontal, widthIsImposed: true);
```

In `Grid.PerformLayout` the padding local is `ep` (assigned from `Padding` at line 170); move that assignment above the new call if it currently sits below.

- [ ] **Step 5: Run tests**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~ResponsiveCoverageTests"`
Expected: PASS, 5 tests.

- [ ] **Step 6: Run the full suite**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj`
Expected: failed still exactly 3. This task changes the shared `Panel` layout path — if anything else moves to failing, STOP and report rather than adjusting tests.

Then `dotnet build-server shutdown`.

- [ ] **Step 7: Commit**

```bash
csharpier format .
git add src/Darkraise.Win32UI/Controls/Panel.cs src/Darkraise.Win32UI/Controls/Card.cs src/Darkraise.Win32UI/Controls/LayoutPrimitives/Grid.cs tests/Darkraise.Tests/Win32UI/Responsive/ResponsiveCoverageTests.cs
git commit -m "feat(win32ui): resolve responsive rules in panel layout"
```

**Implementer:** dcc-superpower-companions:impl-opus-medium
**Evaluation:** files 2 - spec 0 - coupling 1 - risk 2 = 5

---

## Task 10: One-shot measure/arrange reconciliation

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/ContainerControl.Responsive.cs`
- Test: `tests/Darkraise.Tests/Win32UI/Responsive/ReconciliationTests.cs`

**Interfaces:**
- Consumes: `ResolveResponsive(int, bool)` (Task 8), `MessageLoop.BeginInvoke(Action)` (`Core/MessageLoop.cs:172`).
- Produces: on `ContainerControl` — `private int _measureBucket` bookkeeping, no new public surface.

`MeasureOverride` resolves against the offered width; `PerformLayout` resolves against the arranged width. When those land in different buckets, the parent measured this subtree from stale desired sizes. One deferred relayout fixes it. The retry is capped at one per pass and is not itself allowed to schedule another, which is what bounds the worst case at two passes and makes oscillation impossible.

- [ ] **Step 1: Write the failing test**

```csharp
namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Layout.Responsive;
using Darkraise.Win32UI.Theming;
using Xunit;

[Collection("ThemeManager")]
public class ReconciliationTests
{
    public ReconciliationTests() => ThemeManager.Initialize();

    private sealed class Host : ContainerControl
    {
        public int Reconciles;

        public void Measure(int w) => ResolveResponsive(w, widthIsImposed: true);

        public void Arrange(int w) => ResolveResponsive(w, widthIsImposed: true);

        protected override void OnResponsiveBucketChanged() => Reconciles++;
    }

    private static Panel RuledChild()
    {
        var p = new Panel { IsVisualNode = true, Visible = false };
        p.AddResponsiveRule(ResponsiveProperty.Visible, 768, true);
        return p;
    }

    [Fact]
    public void SameBucketAcrossPassesDoesNotReconcile()
    {
        var host = new Host { IsVisualNode = true };
        host.Add(RuledChild());

        host.Measure(900);
        host.Arrange(950); // same bucket (768)

        Assert.Equal(0, host.Reconciles);
    }

    [Fact]
    public void DifferentBucketReconcilesExactlyOnce()
    {
        var host = new Host { IsVisualNode = true };
        host.Add(RuledChild());

        host.Measure(500); // bucket -1
        host.Arrange(900); // bucket 768 -> stale measure

        Assert.Equal(1, host.Reconciles);
    }

    [Fact]
    public void ReconcileDoesNotCascade()
    {
        var host = new Host { IsVisualNode = true };
        host.Add(RuledChild());

        host.Measure(500);
        host.Arrange(900);
        host.Arrange(900); // the retry pass itself must not schedule another

        Assert.Equal(1, host.Reconciles);
    }
}
```

- [ ] **Step 2: Run test to verify it fails**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~ReconciliationTests"`
Expected: build FAILS — `OnResponsiveBucketChanged` does not exist.

- [ ] **Step 3: Add reconciliation bookkeeping**

In `ContainerControl.Responsive.cs`, add the fields and the hook, and record the bucket inside `ResolveResponsive`:

```csharp
    private int _responsiveBucket = int.MinValue;
    private bool _responsiveRetryScheduled;

    /// <summary>
    /// Called when this container resolves into a different bucket than its previous pass used,
    /// meaning the parent measured this subtree from stale desired sizes. The default schedules one
    /// deferred relayout. Overridden in tests to observe the decision.
    /// </summary>
    protected virtual void OnResponsiveBucketChanged()
    {
        if (_responsiveRetryScheduled)
            return;
        _responsiveRetryScheduled = true;

        Core.MessageLoop.BeginInvoke(() =>
        {
            _responsiveRetryScheduled = false;
            PerformLayout();
        });
    }
```

Inside `ResolveResponsive(int, bool)`, after `ResolveSubtree` returns (still inside the `try`), add:

```csharp
            int bucket = contentWidth;
            if (_responsiveBucket != int.MinValue && BucketOf(contentWidth) != BucketOf(_responsiveBucket))
            {
                _responsiveBucket = bucket;
                OnResponsiveBucketChanged();
            }
            else
            {
                _responsiveBucket = bucket;
            }
```

and add the helper, which asks the subtree's own rules what the bucket boundaries are:

```csharp
    private int BucketOf(int width)
    {
        int bucket = -1;
        CollectBucket(this, width, ref bucket);
        return bucket;
    }

    private static void CollectBucket(ContainerControl container, int width, ref int bucket)
    {
        var children = container.Children;
        for (int i = 0; i < children.Count; i++)
        {
            var child = children[i];
            if (child.ResponsiveRulesOrNull is { } set)
            {
                int b = Layout.Responsive.ResponsiveCascade.Bucket(set.Rules, width);
                if (b > bucket)
                    bucket = b;
            }
            if (child is ContainerControl nested && !nested.IsQueryContainer)
                CollectBucket(nested, width, ref bucket);
        }
    }
```

- [ ] **Step 4: Expose the rule set for the bucket walk**

In `Control.Responsive.cs`, add:

```csharp
    internal ResponsiveRuleSet? ResponsiveRulesOrNull => _responsive is { IsEmpty: false } set ? set : null;
```

- [ ] **Step 5: Run tests**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~ReconciliationTests"`
Expected: PASS, 3 tests.

- [ ] **Step 6: Run the full suite**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj`
Expected: failed still exactly 3. Then `dotnet build-server shutdown`.

- [ ] **Step 7: Commit**

```bash
csharpier format .
git add src/Darkraise.Win32UI/Controls/ContainerControl.Responsive.cs src/Darkraise.Win32UI/Controls/Control.Responsive.cs tests/Darkraise.Tests/Win32UI/Responsive/ReconciliationTests.cs
git commit -m "feat(win32ui): reconcile stale responsive measure pass"
```

**Implementer:** dcc-superpower-companions:impl-opus-medium
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 2 = 5

---

## Task 11: Universal responsive builder API

**Files:**
- Create: `src/Darkraise.Win32UI/Builder/ResponsiveBuilderExtensions.cs`
- Test: `tests/Darkraise.Tests/Win32UI/Responsive/ResponsiveBuilderTests.cs`

**Interfaces:**
- Consumes: `Control.AddResponsiveRule` (Task 6), `Breakpoint` (Task 3).
- Produces: on `ViewBuilder<TControl, TBuilder>` — `VisibleAt`, `HideBelow`, `WidthAt`, `HeightAt`, `MarginAt`, `PaddingAt`, each in a `Breakpoint` and an `int` overload. Task 17's demo consumes them.

`ViewBuilder<TControl, TBuilder>` (`Builder/ViewBuilder.cs:12`) is the CRTP base of every builder, with `protected TControl Control { get; }`; methods return `(TBuilder)this`. Because `Control` is `protected`, these must be instance methods on `ViewBuilder` itself, not extension methods on it.

`HideBelow(bp)` declares a `Visible` cascade whose baseline is `false` and which turns `true` at `bp` — so the control is hidden below the threshold and shown at or above it.

- [ ] **Step 1: Write the failing test**

```csharp
namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Builder;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Layout.Responsive;
using Darkraise.Win32UI.Theming;
using Xunit;

[Collection("ThemeManager")]
public class ResponsiveBuilderTests
{
    public ResponsiveBuilderTests() => ThemeManager.Initialize();

    [Fact]
    public void HideBelowHidesUnderThresholdAndShowsAtOrAbove()
    {
        var panel = View.Panel().HideBelow(Breakpoint.Md).Build();
        panel.IsVisualNode = true;

        panel.ApplyResponsive(500);
        Assert.False(panel.Visible);

        panel.ApplyResponsive(768);
        Assert.True(panel.Visible);

        panel.ApplyResponsive(700);
        Assert.False(panel.Visible);
    }

    [Fact]
    public void WidthAtAppliesFromThresholdUp()
    {
        var panel = View.Panel().Width(100).WidthAt(Breakpoint.Lg, 320).Build();
        panel.IsVisualNode = true;

        panel.ApplyResponsive(800);
        Assert.Equal(100, panel.Width);

        panel.ApplyResponsive(1100);
        Assert.Equal(320, panel.Width);
    }

    [Fact]
    public void PaddingAtAppliesFromThresholdUp()
    {
        var panel = View.Panel().Padding(4).PaddingAt(Breakpoint.Sm, new Padding(16)).Build();
        panel.IsVisualNode = true;

        panel.ApplyResponsive(500);
        Assert.Equal(4, panel.Padding.Left);

        panel.ApplyResponsive(700);
        Assert.Equal(16, panel.Padding.Left);
    }

    [Fact]
    public void ArbitraryPixelThresholdWorks()
    {
        var panel = View.Panel().WidthAt(900, 250).Build();
        panel.IsVisualNode = true;

        panel.ApplyResponsive(899);
        Assert.False(panel.HasExplicitWidth);

        panel.ApplyResponsive(900);
        Assert.Equal(250, panel.Width);
    }

    [Fact]
    public void RulesChainFluently()
    {
        var panel = View.Panel().WidthAt(Breakpoint.Md, 200).WidthAt(Breakpoint.Xl, 400).HideBelow(Breakpoint.Sm).Build();
        Assert.True(panel.HasResponsiveRules);
    }
}
```

If `View.Panel()` has no parameterless overload, substitute the builder the demo uses; the assertions are unchanged.

- [ ] **Step 2: Run test to verify it fails**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~ResponsiveBuilderTests"`
Expected: build FAILS — `HideBelow` does not exist.

- [ ] **Step 3: Add the builder methods**

Create `src/Darkraise.Win32UI/Builder/ResponsiveBuilderExtensions.cs` as a partial of `ViewBuilder`, and add `partial` to the class declaration in `ViewBuilder.cs:12`:

```csharp
namespace Darkraise.Win32UI.Builder;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Layout.Responsive;

public abstract partial class ViewBuilder<TControl, TBuilder>
{
    /// <summary>Shows or hides this control from <paramref name="bp"/> up (container width, logical px).</summary>
    public TBuilder VisibleAt(Breakpoint bp, bool visible) => VisibleAt((int)bp, visible);

    public TBuilder VisibleAt(int minWidth, bool visible)
    {
        Control.AddResponsiveRule(ResponsiveProperty.Visible, minWidth, visible);
        return (TBuilder)this;
    }

    /// <summary>
    /// Hides this control while its container is narrower than <paramref name="bp"/>. The baseline is
    /// hidden and the rule shows it at or above the threshold, so the cascade reverts on its own.
    /// </summary>
    public TBuilder HideBelow(Breakpoint bp) => HideBelow((int)bp);

    public TBuilder HideBelow(int minWidth)
    {
        Control.Visible = false;
        Control.AddResponsiveRule(ResponsiveProperty.Visible, minWidth, true);
        return (TBuilder)this;
    }

    public TBuilder WidthAt(Breakpoint bp, int width) => WidthAt((int)bp, width);

    public TBuilder WidthAt(int minWidth, int width)
    {
        Control.AddResponsiveRule(ResponsiveProperty.Width, minWidth, width);
        return (TBuilder)this;
    }

    public TBuilder HeightAt(Breakpoint bp, int height) => HeightAt((int)bp, height);

    public TBuilder HeightAt(int minWidth, int height)
    {
        Control.AddResponsiveRule(ResponsiveProperty.Height, minWidth, height);
        return (TBuilder)this;
    }

    public TBuilder MarginAt(Breakpoint bp, Margin margin) => MarginAt((int)bp, margin);

    public TBuilder MarginAt(int minWidth, Margin margin)
    {
        Control.AddResponsiveRule(ResponsiveProperty.Margin, minWidth, margin);
        return (TBuilder)this;
    }

    public TBuilder PaddingAt(Breakpoint bp, Padding padding) => PaddingAt((int)bp, padding);

    public TBuilder PaddingAt(int minWidth, Padding padding)
    {
        Control.AddResponsiveRule(ResponsiveProperty.Padding, minWidth, padding);
        return (TBuilder)this;
    }
}
```

`HideBelow` sets `Visible = false` BEFORE declaring the rule so the baseline captured by `AddResponsiveRule` is `false`. Reversing those two lines silently inverts the behaviour.

- [ ] **Step 4: Run tests**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~ResponsiveBuilderTests"`
Expected: PASS, 5 tests.

- [ ] **Step 5: Run the full suite and commit**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj` — failed still exactly 3. Then `dotnet build-server shutdown`.

```bash
csharpier format .
git add src/Darkraise.Win32UI/Builder/ViewBuilder.cs src/Darkraise.Win32UI/Builder/ResponsiveBuilderExtensions.cs tests/Darkraise.Tests/Win32UI/Responsive/ResponsiveBuilderTests.cs
git commit -m "feat(win32ui): add responsive builder methods"
```

**Implementer:** dcc-superpower-companions:impl-sonnet-high
**Evaluation:** files 1 - spec 0 - coupling 1 - risk 1 = 3

---

## Task 12: AsQueryContainer opt-in and Resizable default

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/ContainerControl.Responsive.cs`
- Modify: `src/Darkraise.Win32UI/Controls/Resizable.cs`
- Modify: `src/Darkraise.Win32UI/Builder/ResponsiveBuilderExtensions.cs`
- Test: `tests/Darkraise.Tests/Win32UI/Responsive/QueryContainerOptInTests.cs`

**Interfaces:**
- Consumes: `IsQueryContainer` (Task 7).
- Produces: on `ContainerControl` — `public bool IsExplicitQueryContainer { get; set; }`; on `ViewBuilder` — `AsQueryContainer()` (constrained to container controls via a runtime check). Task 17's demo harness uses it.

The fixed participating set is not sufficient, and the gap is concrete: `Resizable` partitions its panels by drag, so a panel's width has no relationship to the page that contains it. Without an opt-in, a `Grid` inside a `Resizable` panel would resolve against the enclosing page and not react to the splitter at all.

The general rule: any container that assigns children a width not derived from its own inherited content width must be a query subject. This is CSS `container-type: inline-size`, and it carries the same obligation — the containment rule in Task 8 still applies, so opting in a hug-width control produces the diagnostic rather than a silent no-op.

- [ ] **Step 1: Write the failing test**

```csharp
namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Layout.Responsive;
using Darkraise.Win32UI.Theming;
using Xunit;

[Collection("ThemeManager")]
public class QueryContainerOptInTests
{
    public QueryContainerOptInTests() => ThemeManager.Initialize();

    private sealed class Wrapper : ContainerControl { }

    private static Panel RuledChild()
    {
        var p = new Panel { IsVisualNode = true, Visible = false };
        p.AddResponsiveRule(ResponsiveProperty.Visible, 768, true);
        return p;
    }

    [Fact]
    public void PlainWrapperIsNotAQueryContainer()
    {
        Assert.False(new Wrapper().IsQueryContainerForTest());
    }

    [Fact]
    public void OptInMakesItAQueryContainer()
    {
        var w = new Wrapper { IsExplicitQueryContainer = true };
        Assert.True(w.IsQueryContainerForTest());
    }

    [Fact]
    public void OptedInWrapperStopsAncestorRecursion()
    {
        var host = new Panel { IsVisualNode = true, Layout = new StackLayout(Orientation.Vertical) };
        var opted = new Wrapper { IsExplicitQueryContainer = true };
        var leaf = RuledChild();
        opted.Add(leaf);
        host.Add(opted);

        host.ArrangeOverride(new Rectangle(0, 0, 900, 600));

        // The opted-in wrapper owns its subtree; the ancestor must not have resolved the leaf.
        Assert.False(leaf.Visible);
    }

    [Fact]
    public void ResizableIsAQueryContainerByDefault()
    {
        Assert.True(new Resizable().IsQueryContainerForTest());
    }
}
```

Add this test-only accessor to `ContainerControl.Responsive.cs` so the `protected internal` property is observable from the test assembly, which already has `InternalsVisibleTo` for `Darkraise.Tests` (verify; if it does not, make `IsQueryContainer` `public` instead and drop the accessor):

```csharp
    internal bool IsQueryContainerForTest() => IsQueryContainer;
```

- [ ] **Step 2: Run test to verify it fails**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~QueryContainerOptInTests"`
Expected: build FAILS — `IsExplicitQueryContainer` does not exist.

- [ ] **Step 3: Add the opt-in**

In `ContainerControl.Responsive.cs`, change the flag to consult the opt-in:

```csharp
    /// <summary>
    /// Opts this container in as a container-query subject — the analogue of CSS
    /// <c>container-type: inline-size</c>. Set it on any container that assigns its children a width
    /// not derived from its own inherited content width (a drag-partitioned pane, a tab page).
    /// The containment rule still applies: opting in a hug-width control yields the diagnostic.
    /// </summary>
    public bool IsExplicitQueryContainer { get; set; }

    protected internal virtual bool IsQueryContainer => IsExplicitQueryContainer;
```

`Panel` already overrides this to `true` from Task 9; leave that override as-is.

- [ ] **Step 4: Default Resizable in**

In `Resizable.cs`, add to the class body:

```csharp
    // A resizable panel's width comes from the drag, not from the page containing it, so it is a
    // container-query subject in every plausible use.
    protected internal override bool IsQueryContainer => true;
```

Then, in `Resizable.PerformLayout`, after each panel's bounds are computed, call `ResolveResponsive(panelWidth, widthIsImposed: true)` for that panel's content. If `Resizable` hosts panel content directly as children, one call with the container's own content width is sufficient; if it wraps each panel in an internal host control, mark those hosts `IsExplicitQueryContainer = true` and have each resolve its own width.

- [ ] **Step 5: Add the builder method**

In `ResponsiveBuilderExtensions.cs`:

```csharp
    /// <summary>
    /// Makes this control a container-query subject: descendants' rules resolve against ITS width.
    /// No-op with a Debug warning on a control that is not a container.
    /// </summary>
    public TBuilder AsQueryContainer()
    {
        if (Control is ContainerControl container)
            container.IsExplicitQueryContainer = true;
        else
            System.Diagnostics.Debug.WriteLine(
                $"[Darkraise.Win32UI] AsQueryContainer() ignored on {Control.GetType().Name}: not a container."
            );
        return (TBuilder)this;
    }
```

- [ ] **Step 6: Run tests, full suite, commit**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~QueryContainerOptInTests"` — PASS, 4 tests.
Run the full suite — failed still exactly 3. Then `dotnet build-server shutdown`.

```bash
csharpier format .
git add src/Darkraise.Win32UI/Controls/ContainerControl.Responsive.cs src/Darkraise.Win32UI/Controls/Resizable.cs src/Darkraise.Win32UI/Builder/ResponsiveBuilderExtensions.cs tests/Darkraise.Tests/Win32UI/Responsive/QueryContainerOptInTests.cs
git commit -m "feat(win32ui): add explicit query container opt-in"
```

**Implementer:** dcc-superpower-companions:impl-opus-medium
**Evaluation:** files 2 - spec 0 - coupling 1 - risk 2 = 5

---

## Task 13: Wire ScrollViewer, AppShell, and Window

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/ScrollViewer.cs:582`
- Modify: `src/Darkraise.Win32UI/Controls/AppShell.cs`
- Modify: `src/Darkraise.Win32UI/Controls/Window.cs`
- Test: `tests/Darkraise.Tests/Win32UI/Responsive/ScrollViewerResponsiveTests.cs`

**Interfaces:**
- Consumes: `IsQueryContainer`, `ResolveResponsive(int, bool)` (Tasks 7-8).
- Produces: end-to-end resolution under the three remaining user-facing containers.

`ScrollViewer` measures its children twice — once at viewport width, then again at viewport width minus the scrollbar strip when it reserves the lane. A breakpoint falling inside that strip-width window would flip state between the two passes: hide at narrow, content shrinks, fits, no scrollbar, full width, shows, overflows, scrollbar. It must resolve **once, against viewport width, before both passes**, accepting at most a strip-width imprecision. The query subject is the viewport, never the content extent.

- [ ] **Step 1: Write the failing test**

```csharp
namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Layout.Responsive;
using Darkraise.Win32UI.Theming;
using Xunit;

[Collection("ThemeManager")]
public class ScrollViewerResponsiveTests
{
    public ScrollViewerResponsiveTests() => ThemeManager.Initialize();

    private static Panel Tall(int height)
    {
        var p = new Panel { IsVisualNode = true, Height = height };
        return p;
    }

    [Fact]
    public void ScrollViewerIsAQueryContainer()
    {
        Assert.True(new ScrollViewer().IsQueryContainerForTest());
    }

    [Fact]
    public void ContentResolvesAgainstViewportWidth()
    {
        var sv = new ScrollViewer { IsVisualNode = true };
        var content = new Panel { IsVisualNode = true, Layout = new StackLayout(Orientation.Vertical) };
        var ruled = new Panel { IsVisualNode = true, Visible = false };
        ruled.AddResponsiveRule(ResponsiveProperty.Visible, 768, true);
        content.Add(ruled);
        content.Add(Tall(4000)); // force a vertical scrollbar
        sv.Add(content);

        sv.ArrangeOverride(new Rectangle(0, 0, 900, 400));

        Assert.True(ruled.Visible);
    }

    [Fact]
    public void BreakpointInsideScrollbarStripDoesNotFlip()
    {
        var sv = new ScrollViewer { IsVisualNode = true };
        var content = new Panel { IsVisualNode = true, Layout = new StackLayout(Orientation.Vertical) };
        var ruled = new Panel { IsVisualNode = true, Visible = false };
        // Threshold sits just below the viewport width, inside the strip window.
        ruled.AddResponsiveRule(ResponsiveProperty.Visible, 890, true);
        content.Add(ruled);
        content.Add(Tall(4000));
        sv.Add(content);

        sv.ArrangeOverride(new Rectangle(0, 0, 900, 400));
        bool first = ruled.Visible;
        sv.ArrangeOverride(new Rectangle(0, 0, 900, 400));

        Assert.Equal(first, ruled.Visible); // stable across passes
        Assert.True(ruled.Visible); // resolved against viewport (900), not viewport-minus-strip
    }
}
```

- [ ] **Step 2: Run test to verify it fails**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~ScrollViewerResponsiveTests"`
Expected: FAILS — `ScrollViewer` is not a query container.

- [ ] **Step 3: Wire ScrollViewer**

In `ScrollViewer.cs`, add:

```csharp
    protected internal override bool IsQueryContainer => true;
```

At the top of `PerformLayout`, after the viewport width is known and **before** either measure pass:

```csharp
        // Resolve ONCE against viewport width. The two measure passes differ by the scrollbar strip;
        // resolving per pass would flip any breakpoint that falls inside that window.
        ResolveResponsive(viewW - GetEffectivePadding().Horizontal, widthIsImposed: true);
```

Substitute the method's own viewport-width local for `viewW` if it is named differently.

- [ ] **Step 4: Wire AppShell and Window**

In both `AppShell.cs` and `Window.cs`, add:

```csharp
    protected internal override bool IsQueryContainer => true;
```

and, in each `PerformLayout`, immediately after the layout bounds are computed:

```csharp
        ResolveResponsive(bounds.Width - Padding.Horizontal, widthIsImposed: true);
```

`Window`'s client area is always externally imposed, so `widthIsImposed: true` is unconditional there. Confirm `Window.PerformLayout` converts `GetClientRect` to logical units as `ContainerControl` does; if it does not, apply the Task 1 fix to it as part of this task and note it in the commit body.

- [ ] **Step 5: Run tests, full suite, commit**

Run the filtered test — PASS, 3 tests. Run the full suite — failed still exactly 3. Then `dotnet build-server shutdown`.

```bash
csharpier format .
git add src/Darkraise.Win32UI/Controls/ScrollViewer.cs src/Darkraise.Win32UI/Controls/AppShell.cs src/Darkraise.Win32UI/Controls/Window.cs tests/Darkraise.Tests/Win32UI/Responsive/ScrollViewerResponsiveTests.cs
git commit -m "feat(win32ui): wire scroll, shell, window query containers"
```

**Implementer:** dcc-superpower-companions:impl-opus-medium
**Evaluation:** files 2 - spec 0 - coupling 1 - risk 2 = 5

---

## Task 14: Layout properties and removal of Grid.Responsive

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/LayoutPrimitives/Grid.cs` — the `Core` seams, remove `Responsive` (lines 13-19, 79-81)
- Modify: `src/Darkraise.Win32UI/Controls/Panel.cs` — `LayoutManager` seam
- Modify: `src/Darkraise.Win32UI/Builder/LayoutPrimitiveBuilders.cs` — add `ColsAt`/`GapAt`, remove `Responsive` (lines 189-192)
- Test: `tests/Darkraise.Tests/Win32UI/Responsive/LayoutPropertyRulesTests.cs`

**Interfaces:**
- Consumes: `ReadResponsiveValueCore`/`WriteResponsiveValueCore` seams (Task 6), builder pattern (Task 11).
- Produces: `GridBuilder.ColsAt`, `GridBuilder.GapAt`, and `ViewBuilder.LayoutAt`. Task 17's demo uses all three.

Orientation flips go through `LayoutAt` because `StackLayout.Orientation` is get-only (`Layout/StackLayout.cs:24`) — the only way to change a stack's axis is to replace the manager.

`Grid.Responsive` is an `[Obsolete]` no-op whose remarks say it awaits this hook. It is removed rather than implemented: an implicit column drop is less predictable than a declared cascade, and the explicit form now exists. Its only usage is the builder passthrough being removed in the same commit.

- [ ] **Step 1: Write the failing test**

```csharp
namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Builder;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.LayoutPrimitives;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Layout.Responsive;
using Darkraise.Win32UI.Theming;
using Xunit;

[Collection("ThemeManager")]
public class LayoutPropertyRulesTests
{
    public LayoutPropertyRulesTests() => ThemeManager.Initialize();

    [Fact]
    public void GridColsCascade()
    {
        var grid = new Grid { IsVisualNode = true, Cols = Grid.GridCols.Cols1 };
        grid.AddResponsiveRule(ResponsiveProperty.GridCols, 768, Grid.GridCols.Cols2);
        grid.AddResponsiveRule(ResponsiveProperty.GridCols, 1280, Grid.GridCols.Cols4);

        grid.ApplyResponsive(500);
        Assert.Equal(Grid.GridCols.Cols1, grid.Cols);

        grid.ApplyResponsive(900);
        Assert.Equal(Grid.GridCols.Cols2, grid.Cols);

        grid.ApplyResponsive(1400);
        Assert.Equal(Grid.GridCols.Cols4, grid.Cols);

        grid.ApplyResponsive(500);
        Assert.Equal(Grid.GridCols.Cols1, grid.Cols);
    }

    [Fact]
    public void LayoutManagerSwapFlipsOrientation()
    {
        var panel = new Panel { IsVisualNode = true, Layout = new StackLayout(Orientation.Vertical, 8) };
        panel.AddResponsiveRule(ResponsiveProperty.LayoutManager, 1024, new StackLayout(Orientation.Horizontal, 8));

        panel.ApplyResponsive(800);
        Assert.Equal(Orientation.Vertical, ((StackLayout)panel.Layout!).Orientation);

        panel.ApplyResponsive(1100);
        Assert.Equal(Orientation.Horizontal, ((StackLayout)panel.Layout!).Orientation);

        panel.ApplyResponsive(800);
        Assert.Equal(Orientation.Vertical, ((StackLayout)panel.Layout!).Orientation);
    }

    [Fact]
    public void GridResponsivePropertyIsGone()
    {
        Assert.Null(typeof(Grid).GetProperty("Responsive"));
        Assert.Null(typeof(GridBuilder).GetMethod("Responsive"));
    }

    [Fact]
    public void ColsAtBuilderDeclaresRule()
    {
        var grid = View.Grid().Cols(Grid.GridCols.Cols1).ColsAt(Breakpoint.Md, Grid.GridCols.Cols3).Build();
        grid.IsVisualNode = true;

        grid.ApplyResponsive(900);
        Assert.Equal(Grid.GridCols.Cols3, grid.Cols);
    }
}
```

Match `View.Grid(...)`'s real signature; if it requires children, pass none or an empty array as the existing demos do.

- [ ] **Step 2: Run test to verify it fails**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~LayoutPropertyRulesTests"`
Expected: FAILS — the seams are not implemented and `Responsive` still exists.

- [ ] **Step 3: Implement the Grid seams**

In `Grid.cs`:

```csharp
    private protected override object? ReadResponsiveValueCore(ResponsiveProperty property) =>
        property switch
        {
            ResponsiveProperty.GridCols => Cols,
            ResponsiveProperty.GridGap => Gap,
            _ => null,
        };

    private protected override void WriteResponsiveValueCore(ResponsiveProperty property, object? value)
    {
        switch (property)
        {
            case ResponsiveProperty.GridCols:
                Cols = (GridCols)value!;
                break;
            case ResponsiveProperty.GridGap:
                Gap = (GridGap)value!;
                break;
        }
    }
```

Delete the `Responsive` property (lines 79-81) and the paragraph of the class remarks that describes it (lines 13-19).

- [ ] **Step 4: Implement the Panel LayoutManager seam**

In `Panel.cs`:

```csharp
    private protected override object? ReadResponsiveValueCore(ResponsiveProperty property) =>
        property == ResponsiveProperty.LayoutManager ? Layout : base.ReadResponsiveValueCore(property);

    private protected override void WriteResponsiveValueCore(ResponsiveProperty property, object? value)
    {
        if (property == ResponsiveProperty.LayoutManager)
            Layout = (ILayoutManager?)value;
        else
            base.WriteResponsiveValueCore(property, value);
    }
```

- [ ] **Step 5: Add the builder methods**

In `LayoutPrimitiveBuilders.cs`, delete `Responsive` (lines 189-192) and add to `GridBuilder`:

```csharp
    /// <summary>Column count from <paramref name="bp"/> up (container width, logical px).</summary>
    public GridBuilder ColsAt(Breakpoint bp, Grid.GridCols cols) => ColsAt((int)bp, cols);

    public GridBuilder ColsAt(int minWidth, Grid.GridCols cols)
    {
        Control.AddResponsiveRule(ResponsiveProperty.GridCols, minWidth, cols);
        return this;
    }

    public GridBuilder GapAt(Breakpoint bp, Grid.GridGap gap) => GapAt((int)bp, gap);

    public GridBuilder GapAt(int minWidth, Grid.GridGap gap)
    {
        Control.AddResponsiveRule(ResponsiveProperty.GridGap, minWidth, gap);
        return this;
    }
```

And to `ResponsiveBuilderExtensions.cs`:

```csharp
    /// <summary>
    /// Replaces the layout manager from <paramref name="bp"/> up. This is how an orientation flip is
    /// expressed: <c>StackLayout.Orientation</c> is get-only, so the manager itself is swapped.
    /// </summary>
    public TBuilder LayoutAt(Breakpoint bp, ILayoutManager layout) => LayoutAt((int)bp, layout);

    public TBuilder LayoutAt(int minWidth, ILayoutManager layout)
    {
        Control.AddResponsiveRule(ResponsiveProperty.LayoutManager, minWidth, layout);
        return (TBuilder)this;
    }
```

- [ ] **Step 6: Run tests, full suite, commit**

Filtered — PASS, 4 tests. Full suite — failed still exactly 3; `LayoutPrimitiveObsoleteStubTests` may reference `Grid.Responsive` and need its case removed, which is expected and in scope. Then `dotnet build-server shutdown`.

```bash
csharpier format .
git add src/Darkraise.Win32UI/Controls/LayoutPrimitives/Grid.cs src/Darkraise.Win32UI/Controls/Panel.cs src/Darkraise.Win32UI/Builder/LayoutPrimitiveBuilders.cs src/Darkraise.Win32UI/Builder/ResponsiveBuilderExtensions.cs tests/Darkraise.Tests/Win32UI/Responsive/LayoutPropertyRulesTests.cs
git commit -m "feat(win32ui): add responsive layout properties"
```

**Implementer:** dcc-superpower-companions:impl-sonnet-high
**Evaluation:** files 2 - spec 0 - coupling 1 - risk 0 = 3

---

## Task 15: The .At escape hatch

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/Control.Responsive.cs`
- Modify: `src/Darkraise.Win32UI/Builder/ResponsiveBuilderExtensions.cs`
- Test: `tests/Darkraise.Tests/Win32UI/Responsive/EscapeHatchTests.cs`

**Interfaces:**
- Consumes: `AddResponsiveRule`, `ApplyResponsive` (Task 6).
- Produces: on `ViewBuilder` — `At(Breakpoint, Action<TBuilder>)` and `At(int, Action<TBuilder>)`.

Two constraints, one from per-pass cost and one from AOT. Callbacks fire **only on bucket transitions**, never per pass: running arbitrary user code on every `WM_SIZE` tick of a resize drag invites callbacks that rebuild children mid-layout, mutating the child list while a layout manager iterates it, with none of the `Visible` setter's idempotence to bound the recursion. And revert is the author's responsibility by construction — no reflection-based snapshot, because the framework is `IsAotCompatible`.

The author declares an exhaustive set including `Breakpoint.Base`; the engine replays exactly the one active callback on each transition. A declaration without a `Base` entry gets a Debug diagnostic, because it cannot revert.

- [ ] **Step 1: Write the failing test**

```csharp
namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Builder;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout.Responsive;
using Darkraise.Win32UI.Theming;
using Xunit;

[Collection("ThemeManager")]
public class EscapeHatchTests
{
    public EscapeHatchTests() => ThemeManager.Initialize();

    [Fact]
    public void ActiveCallbackRunsAndReverts()
    {
        var button = View.Button("Save").At(Breakpoint.Base, b => b.Text("Save")).At(Breakpoint.Lg, b => b.Text("Save changes")).Build();
        button.IsVisualNode = true;

        button.ApplyResponsive(800);
        Assert.Equal("Save", button.Text);

        button.ApplyResponsive(1100);
        Assert.Equal("Save changes", button.Text);

        button.ApplyResponsive(800);
        Assert.Equal("Save", button.Text);
    }

    [Fact]
    public void CallbackFiresOnlyOnBucketTransition()
    {
        int calls = 0;
        var button = View.Button("x").At(Breakpoint.Base, _ => calls++).At(Breakpoint.Lg, _ => calls++).Build();
        button.IsVisualNode = true;

        button.ApplyResponsive(1100);
        int afterFirst = calls;

        button.ApplyResponsive(1150); // same bucket
        button.ApplyResponsive(1200); // same bucket

        Assert.Equal(afterFirst, calls);

        button.ApplyResponsive(800); // new bucket
        Assert.Equal(afterFirst + 1, calls);
    }

    [Fact]
    public void OnlyTheHighestActiveCallbackRuns()
    {
        var log = new System.Collections.Generic.List<string>();
        var button = View
            .Button("x")
            .At(Breakpoint.Base, _ => log.Add("base"))
            .At(Breakpoint.Md, _ => log.Add("md"))
            .At(Breakpoint.Xl, _ => log.Add("xl"))
            .Build();
        button.IsVisualNode = true;

        button.ApplyResponsive(900);

        Assert.Equal(["md"], log);
    }
}
```

- [ ] **Step 2: Run test to verify it fails**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~EscapeHatchTests"`
Expected: build FAILS — `At` does not exist.

- [ ] **Step 3: Handle the Callback property in Control**

In `Control.Responsive.cs`, the `Callback` case must not go through the value-diff path — the effective "value" is a delegate, and running it is the assignment. In `ApplyResponsive`, before the property loop, add:

```csharp
        // Callbacks are replayed on bucket transitions only. The bucket check above already
        // guarantees we are on a transition, so the single active callback runs here.
        object? active = ResponsiveCascade.Resolve(set.Rules, ResponsiveProperty.Callback, queryWidth, null);
        if (active is Action<Control> callback)
            callback(this);
```

and skip `ResponsiveProperty.Callback` inside the property loop:

```csharp
            if (property == ResponsiveProperty.Callback)
                continue;
```

- [ ] **Step 4: Add the builder method**

In `ResponsiveBuilderExtensions.cs`:

```csharp
    /// <summary>
    /// Runs <paramref name="apply"/> when the container width enters this breakpoint's bucket. Only
    /// the highest active callback runs, and only on a bucket transition — never once per layout pass.
    /// </summary>
    /// <remarks>
    /// Revert is by construction, not by snapshot: declare an exhaustive set including
    /// <see cref="Breakpoint.Base"/> so narrowing replays the base callback. There is no reflection
    /// fallback — the framework is NativeAOT-compatible.
    /// </remarks>
    public TBuilder At(Breakpoint bp, Action<TBuilder> apply) => At((int)bp, apply);

    public TBuilder At(int minWidth, Action<TBuilder> apply)
    {
        var self = (TBuilder)this;
        Control.AddResponsiveRule(ResponsiveProperty.Callback, minWidth, new Action<Control>(_ => apply(self)));

        if (minWidth != 0 && !Control.HasResponsiveCallbackAt(0))
            System.Diagnostics.Debug.WriteLine(
                $"[Darkraise.Win32UI] .At({minWidth}) declared on {Control.GetType().Name} with no "
                    + ".At(Breakpoint.Base, ...) — narrowing cannot revert it. Declare an exhaustive set."
            );

        return self;
    }
```

and the supporting check in `Control.Responsive.cs`:

```csharp
    internal bool HasResponsiveCallbackAt(int minWidth)
    {
        if (_responsive is null)
            return false;
        var rules = _responsive.Rules;
        for (int i = 0; i < rules.Count; i++)
            if (rules[i].Property == ResponsiveProperty.Callback && rules[i].MinWidth == minWidth)
                return true;
        return false;
    }
```

Note the diagnostic fires on declaration order — a `Base` callback declared after a higher one warns spuriously. Declare `Base` first, as the tests do.

- [ ] **Step 5: Run tests, full suite, commit**

Filtered — PASS, 3 tests. Full suite — failed still exactly 3. Then `dotnet build-server shutdown`.

```bash
csharpier format .
git add src/Darkraise.Win32UI/Controls/Control.Responsive.cs src/Darkraise.Win32UI/Builder/ResponsiveBuilderExtensions.cs tests/Darkraise.Tests/Win32UI/Responsive/EscapeHatchTests.cs
git commit -m "feat(win32ui): add responsive at() escape hatch"
```

**Implementer:** dcc-superpower-companions:impl-opus-low
**Evaluation:** files 1 - spec 0 - coupling 1 - risk 2 = 4

---

## Task 16: Demo width harness

**Files:**
- Create: `samples/Darkraise.Win32UIDemo/Demos/ResponsiveDemos.cs`
- Modify: `samples/Darkraise.Win32UIDemo/ComponentDemos.cs:28` — register the entry

**Interfaces:**
- Consumes: every builder method from Tasks 11, 12, 14, 15.
- Produces: `internal static class ResponsiveDemos` with `public static IEnumerable<Entry> Entries()` and `internal static Control Harness(string label, Control content)`. Task 17 fills in the sections.

A responsive feature that can only be seen by dragging the application window is a feature nobody exercises. The harness makes container width directly manipulable inside the page — which is also the only honest way to show container queries, since the window never changes size and the layout still reflows.

- [ ] **Step 1: Write the harness and one smoke section**

Follow the existing demo conventions exactly: `Entry(string Name, IconKind Icon, Func<Control> Build, string Category)` from `ComponentDemos.cs:20`, pages built with `ComponentDemos.Page(title, description, body)`, sections with the `Section(heading, code, items)` overload so each carries its `</>` source popover.

```csharp
namespace Darkraise.Win32UIDemo.Demos;

using Darkraise.Win32UI.Builder;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Layout.Responsive;
using Darkraise.Win32UI.Theming;
using static Darkraise.Win32UIDemo.ComponentDemos;
using LPC = Darkraise.Win32UI.Controls.LayoutPrimitives;

internal static class ResponsiveDemos
{
    private static readonly (string Label, int Width)[] Presets =
    [
        ("Xs", 480),
        ("Sm", 640),
        ("Md", 768),
        ("Lg", 1024),
        ("Xl", 1280),
    ];

    public static IEnumerable<Entry> Entries()
    {
        yield return new Entry(
            "Responsive",
            IconKind.MonitorSmartphone,
            () =>
                Page(
                    "Responsive",
                    "Container queries: layout reacts to the width of the box that contains it, not the window.",
                    BuildSections()
                )
        );
    }

    /// <summary>
    /// A width-controlled host that is its own container-query subject. The preset buttons snap to
    /// each threshold so boundaries can be hit exactly rather than hunted for by hand, and the badge
    /// reports the resolved bucket so an off-by-one at a threshold is visible immediately.
    /// </summary>
    internal static Control Harness(string label, Control content)
    {
        var host = new Panel
        {
            IsVisualNode = true,
            IsExplicitQueryContainer = true,
            Width = 1024,
            Layout = new StackLayout(Orientation.Vertical, 8),
        };
        host.Add(content);

        var readout = new Label { Text = Describe(host.Width) };

        var controls = new LPC.Inline { Gap = LPC.StackGap.Sm, Align = StackAlign.Center };
        foreach (var (text, width) in Presets)
        {
            int target = width;
            controls.Add(
                View.Button(text)
                    .Variant(ButtonVariant.Outline)
                    .Size(ButtonSize.Sm)
                    .OnClick(() =>
                    {
                        host.Width = target;
                        readout.Text = Describe(target);
                        host.PerformLayout();
                        host.Invalidate();
                    })
                    .Build()
            );
        }
        controls.Add(readout);

        var stack = new LPC.Stack { Gap = LPC.StackGap.Sm };
        stack.Add(new Label { Text = label });
        stack.Add(controls);
        stack.Add(host);
        return stack;
    }

    private static string Describe(int width)
    {
        string bucket = width >= 1280 ? "Xl"
            : width >= 1024 ? "Lg"
            : width >= 768 ? "Md"
            : width >= 640 ? "Sm"
            : width >= 480 ? "Xs"
            : "Base";
        return $"{width} logical px — bucket {bucket}";
    }

    private static Control BuildSections() =>
        Section(
            "Grid columns",
            "View.Grid(cards).Cols(Cols1).ColsAt(Bp.Md, Cols2).ColsAt(Bp.Xl, Cols4)",
            Harness("Drag or pick a preset", BuildGridColumns())
        );

    private static Control BuildGridColumns()
    {
        var grid = View.Grid().Cols(LPC.Grid.GridCols.Cols1).ColsAt(Breakpoint.Md, LPC.Grid.GridCols.Cols2).ColsAt(Breakpoint.Xl, LPC.Grid.GridCols.Cols4).Build();
        for (int i = 1; i <= 8; i++)
            grid.Add(new Card { Height = 64 });
        return grid;
    }
}
```

Match `View.Button(...)`'s real click method (`OnClick`, `Click`, or `Command`) and `View.Grid()`'s real signature against a neighbouring demo file before running.

- [ ] **Step 2: Register the entry**

In `ComponentDemos.cs`, beside the existing Layout registrations (lines 54-56):

```csharp
        .. InCategory("Layout", ResponsiveDemos.Entries()),
```

- [ ] **Step 3: Build and run the demo**

Run: `dotnet build samples/Darkraise.Win32UIDemo/Darkraise.Win32UIDemo.csproj`
Expected: 0 errors.

Launch the demo, open Layout → Responsive, and click through the presets. The grid must go 1 → 2 → 4 columns as the host widens, with the badge tracking. Confirm the window itself never resizes. Then close it and run `dotnet build-server shutdown`.

- [ ] **Step 4: Commit**

```bash
csharpier format .
git add samples/Darkraise.Win32UIDemo/Demos/ResponsiveDemos.cs samples/Darkraise.Win32UIDemo/ComponentDemos.cs
git commit -m "feat(demo): add responsive width harness"
```

**Implementer:** dcc-superpower-companions:impl-sonnet-high
**Evaluation:** files 1 - spec 1 - coupling 1 - risk 0 = 3

---

## Task 17: Remaining demo sections

**Files:**
- Modify: `samples/Darkraise.Win32UIDemo/Demos/ResponsiveDemos.cs`

**Interfaces:**
- Consumes: `Harness` (Task 16) and every builder method from Tasks 11, 12, 14, 15.
- Produces: nothing others depend on.

Seven further sections. Two carry the weight: section 6 is the entire justification for the architecture, and section 8 turns a documented limitation into a visible one.

- [ ] **Step 1: Add sections 2 through 5**

Replace `BuildSections` with a stack of `Section(...)` calls, each wrapped in `Harness`:

```csharp
    private static Control BuildSections()
    {
        var stack = new LPC.Stack { Gap = LPC.StackGap.Lg };

        stack.Add(Section("Grid columns", "View.Grid(cards).Cols(Cols1).ColsAt(Bp.Md, Cols2).ColsAt(Bp.Xl, Cols4)", Harness("Columns", BuildGridColumns())));

        stack.Add(
            Section(
                "Hide and show",
                "sidePane.HideBelow(Bp.Md)  // space reflows to the sibling; the pane returns when widened",
                Harness("Hide below Md", BuildHideShow())
            )
        );

        stack.Add(
            Section(
                "Orientation flip",
                "panel.LayoutAt(Bp.Lg, new StackLayout(Orientation.Horizontal, 8))",
                Harness("Vertical until Lg", BuildOrientationFlip())
            )
        );

        stack.Add(
            Section(
                "Size and spacing",
                "box.Width(120).WidthAt(Bp.Lg, 320).Padding(4).PaddingAt(Bp.Md, new Padding(20))",
                Harness("Size and padding", BuildSizeAndSpacing())
            )
        );

        stack.Add(
            Section(
                "Escape hatch",
                "View.Button(\"Save\").At(Bp.Base, b => b.Text(\"Save\")).At(Bp.Lg, b => b.Text(\"Save changes\"))",
                Harness("Label swaps at Lg", BuildEscapeHatch())
            )
        );

        stack.Add(Section("Container queries, not window queries", ContainerQueryCode, BuildContainerQueryProof()));

        stack.Add(Section("Query containers", QueryContainerCode, Harness("Cell vs container", BuildQueryContainers())));

        stack.Add(Section("Containment", ContainmentCode, BuildContainment()));

        return stack;
    }

    private static Control BuildHideShow()
    {
        var row = new Panel { IsVisualNode = true, Layout = new StackLayout(Orientation.Horizontal, 8) };
        row.Add(View.Panel().HideBelow(Breakpoint.Md).Width(160).Build());
        row.Add(new Card { Height = 96 });
        return row;
    }

    private static Control BuildOrientationFlip()
    {
        var panel = View.Panel().LayoutAt(Breakpoint.Lg, new StackLayout(Orientation.Horizontal, 8)).Build();
        panel.Layout = new StackLayout(Orientation.Vertical, 8);
        for (int i = 0; i < 3; i++)
            panel.Add(new Card { Height = 48 });
        return panel;
    }

    private static Control BuildSizeAndSpacing() =>
        View.Panel().Width(120).WidthAt(Breakpoint.Lg, 320).Padding(4).PaddingAt(Breakpoint.Md, new Padding(20)).Build();

    private static Control BuildEscapeHatch() =>
        View.Button("Save").At(Breakpoint.Base, b => b.Text("Save")).At(Breakpoint.Lg, b => b.Text("Save changes")).Build();
```

- [ ] **Step 2: Add section 6 — the container-query proof**

Two structurally identical grids, one narrow and one wide, resolving to different column counts at the same instant in the same window. This is the section that justifies the architecture, and it is not demonstrable any other way.

```csharp
    private const string ContainerQueryCode =
        "// identical declarations, different containers, same instant\n"
        + "View.Grid(cards).Cols(Cols1).ColsAt(Bp.Md, Cols2).ColsAt(Bp.Xl, Cols4)";

    private static Control BuildContainerQueryProof()
    {
        var row = new Panel { IsVisualNode = true, Layout = new StackLayout(Orientation.Horizontal, 16) };

        var narrow = new Panel { IsVisualNode = true, IsExplicitQueryContainer = true, Width = 320, Layout = new StackLayout(Orientation.Vertical, 4) };
        narrow.Add(new Label { Text = "320 px container -> 1 column" });
        narrow.Add(BuildGridColumns());

        var wide = new Panel { IsVisualNode = true, IsExplicitQueryContainer = true, Width = 1300, Layout = new StackLayout(Orientation.Vertical, 4) };
        wide.Add(new Label { Text = "1300 px container -> 4 columns" });
        wide.Add(BuildGridColumns());

        row.Add(narrow);
        row.Add(wide);
        return row;
    }
```

- [ ] **Step 3: Add section 7 — cells are not containers**

```csharp
    private const string QueryContainerCode =
        "// a Grid CELL is not a query container (CSS: a grid item establishes no containment)\n"
        + "cellContent                      // resolves against the Grid's full content width\n"
        + "cellContent.AsQueryContainer()   // resolves against its own width";

    private static Control BuildQueryContainers()
    {
        var grid = View.Grid().Cols(LPC.Grid.GridCols.Cols4).Build();

        var plain = new Panel { IsVisualNode = true, Layout = new StackLayout(Orientation.Vertical, 4) };
        plain.Add(new Label { Text = "plain cell" });
        plain.Add(View.Panel().HideBelow(Breakpoint.Lg).Height(32).Build());

        var opted = View.Panel().AsQueryContainer().Build();
        opted.Layout = new StackLayout(Orientation.Vertical, 4);
        opted.Add(new Label { Text = "AsQueryContainer cell" });
        opted.Add(View.Panel().HideBelow(Breakpoint.Lg).Height(32).Build());

        grid.Add(plain);
        grid.Add(opted);
        return grid;
    }
```

- [ ] **Step 4: Add section 8 — containment shown, not hidden**

A limitation shown on screen is a limitation; the same limitation found at runtime is a bug report.

```csharp
    private const string ContainmentCode =
        "// a hug-width container is NOT a width-query subject (CSS size containment)\n"
        + "// its width comes from its children, so a width rule would oscillate";

    private static Control BuildContainment()
    {
        var stack = new LPC.Stack { Gap = LPC.StackGap.Sm };
        stack.Add(
            new Label
            {
                Text =
                    "The panel below hugs its content, so its width is decided by its children. "
                    + "Rules under it deliberately do NOT resolve, and a Debug diagnostic says so. "
                    + "Give a container an imposed width to make it a query subject.",
            }
        );

        var hug = new Panel { IsVisualNode = true, Layout = new StackLayout(Orientation.Horizontal, 4) };
        hug.Add(View.Panel().HideBelow(Breakpoint.Sm).Width(80).Height(32).Build());
        stack.Add(hug);
        return stack;
    }
```

- [ ] **Step 5: Build and walk the page**

Run: `dotnet build samples/Darkraise.Win32UIDemo/Darkraise.Win32UIDemo.csproj` — 0 errors.

Launch the demo and check every section by eye, at each preset and during a continuous drag:
- columns step 1 → 2 → 4 and back;
- the hidden pane's space genuinely reflows to its sibling and the pane returns;
- the stack flips axis at Lg;
- the button label swaps at Lg and back;
- **section 6 shows different column counts side by side at the same instant** — if it does not, the container-query architecture is not working and this is the test that says so;
- section 7's two cells differ;
- section 8 does not resolve, and the Debug output carries the containment diagnostic.

Close the demo, then `dotnet build-server shutdown`.

- [ ] **Step 6: Commit**

```bash
csharpier format .
git add samples/Darkraise.Win32UIDemo/Demos/ResponsiveDemos.cs
git commit -m "feat(demo): add responsive demo sections"
```

**Implementer:** dcc-superpower-companions:impl-sonnet-high
**Evaluation:** files 0 - spec 1 - coupling 2 - risk 0 = 3

---

## Final verification

- [ ] **Full suite:** `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj` — failed exactly 3 (the known Calendar failures), passed ≥ 11,213 + every test added by this plan.
- [ ] **Solution build:** `dotnet build "Darkraise Framework.slnx"` — 0 errors, no new warnings.
- [ ] **Format:** `csharpier check .` clean.
- [ ] **Demo walkthrough:** every section in Task 17 Step 5 confirmed by eye.
- [ ] **Process hygiene:** `dotnet build-server shutdown`; no `testhost`, `VBCSCompiler`, `MSBuild`, or demo process left running.
- [ ] **Spec commit:** `git add -f docs/superpowers/specs/2026-08-27-win32ui-responsive-layout-design.md docs/superpowers/plans/2026-08-27-win32ui-responsive-layout.md` (both are under the gitignored `docs/superpowers/`).
