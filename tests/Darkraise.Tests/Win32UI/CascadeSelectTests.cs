using System.Linq;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Tests.Win32UI;

/// <summary>
/// Phase 7.7 (finding S-5): CascadeSelect drill-in rebuild. Tests (a)-(i) mirror
/// docs/superpowers/specs/2026-07-13-cascadeselect-drillin-design.md's acceptance list. ALL HWND-free
/// — driven via *ForTest seams (MarkOpenForTest/OverlayForTest), never a real popup HWND.
/// </summary>
[Collection("ThemeManager")]
public class CascadeSelectTests
{
    public CascadeSelectTests() => ThemeManager.Initialize();

    // ── Fixtures ──

    private static CascadeNode Node(string text, params CascadeNode[] children)
    {
        var n = new CascadeNode(text);
        n.Children.AddRange(children);
        return n;
    }

    /// <summary>region -> city -> district, 3 levels deep.</summary>
    private static CascadeSelect RegionCityDistrict()
    {
        var c = new CascadeSelect { Width = 220 };
        var districtA = Node("Downtown");
        var districtB = Node("Uptown");
        var cityNy = Node("New York", districtA, districtB);
        var cityLa = Node("Los Angeles", Node("Hollywood"));
        var usa = Node("United States", cityNy, cityLa);
        var canada = Node("Canada", Node("Toronto"));
        c.Roots.Add(usa);
        c.Roots.Add(canada);
        return c;
    }

    private static Window WireWindow()
    {
        var window = new Window { Width = 400, Height = 400 };
        window.SetFrameSchedulerForTest(new FrameScheduler(window));
        return window;
    }

    // ── CascadeNode (D2) ──

    [Fact]
    public void CascadeNode_HasChildren_TrueForEagerOrLazyChildren()
    {
        Assert.False(new CascadeNode("leaf").HasChildren);
        Assert.True(Node("branch", Node("child")).HasChildren);
        Assert.True(new CascadeNode("lazy") { HasLazyChildren = true }.HasChildren);
    }

    [Fact]
    public void CascadeSelect_RootsAndSelection_DefaultEmpty()
    {
        var c = new CascadeSelect();
        Assert.Empty(c.Roots);
        Assert.Null(c.SelectedNode);
        Assert.Empty(c.SelectedPath);
        Assert.False(c.AllowBranchSelection);
        Assert.False(c.IsOpen);
    }

    // ── (a) Trigger: middle-truncated path, leaf survives, separators muted ──

    [Fact]
    public void Trigger_NoSelection_RendersPlaceholder()
    {
        var c = RegionCityDistrict();
        c.Placeholder = "Select a location";
        var ctx = new RecordingDrawingContext();
        c.IsVisualNode = true;
        c.ArrangeOverride(new Rectangle(0, 0, 220, ThemeManager.Current.ControlHeight));
        VisualTreeRenderer.Render(c, ctx, 220, ThemeManager.Current.ControlHeight);
        Assert.Contains(ctx.Texts, t => t.Text == "Select a location" && t.Color == ThemeManager.Current.ForegroundSubtle);
    }

    [Fact]
    public void Trigger_ShortPath_RendersFullPathWithMutedSeparatorsAndForegroundLeaf()
    {
        var c = RegionCityDistrict();
        c.Width = 500; // plenty of room — the full 3-level path fits with no elision
        var usa = c.Roots[0];
        var ny = usa.Children[0];
        var downtown = ny.Children[0];
        c.SelectedNode = downtown;

        var ctx = new RecordingDrawingContext();
        c.IsVisualNode = true;
        c.ArrangeOverride(new Rectangle(0, 0, 500, ThemeManager.Current.ControlHeight));
        VisualTreeRenderer.Render(c, ctx, 500, ThemeManager.Current.ControlHeight);

        var t = ThemeManager.Current;
        Assert.Contains(ctx.Texts, x => x.Text == "United States / New York / " && x.Color == t.ForegroundMuted);
        Assert.Contains(ctx.Texts, x => x.Text == "Downtown" && x.Color == t.Foreground);
    }

    [Fact]
    public void Trigger_NarrowWidth_ElidesAncestorsFirst_LeafSurvives()
    {
        var c = RegionCityDistrict(); // Width = 220 — too narrow for the full 3-level path
        var downtown = c.Roots[0].Children[0].Children[0];
        c.SelectedNode = downtown;

        var ctx = new RecordingDrawingContext();
        c.IsVisualNode = true;
        c.ArrangeOverride(new Rectangle(0, 0, 220, ThemeManager.Current.ControlHeight));
        VisualTreeRenderer.Render(c, ctx, 220, ThemeManager.Current.ControlHeight);

        // The leaf itself must always survive whole — only the ancestor ("United States") elides.
        Assert.Contains(ctx.Texts, x => x.Text == "Downtown" && x.Color == ThemeManager.Current.Foreground);
        Assert.Contains(ctx.Texts, x => x.Color == ThemeManager.Current.ForegroundMuted && x.Text.Contains('…'));
    }

    [Fact]
    public void Trigger_ExtremelyNarrow_TruncatesLeafItself_WithTrailingEllipsis()
    {
        var c = RegionCityDistrict();
        c.Width = 20;
        var downtown = c.Roots[0].Children[0].Children[0];
        c.SelectedNode = downtown;

        var ctx = new RecordingDrawingContext();
        c.IsVisualNode = true;
        c.ArrangeOverride(new Rectangle(0, 0, 20, ThemeManager.Current.ControlHeight));
        VisualTreeRenderer.Render(c, ctx, 20, ThemeManager.Current.ControlHeight);

        var t = ThemeManager.Current;
        var leafRun = ctx.Texts.Last(x => x.Color == t.Foreground);
        Assert.EndsWith("…", leafRun.Text);
    }

    // ── (b) Drill/back level stack ──

    [Fact]
    public void DrillInto_PushesStack_HighlightsFirstRow()
    {
        var c = RegionCityDistrict();
        c.MarkOpenForTest();
        var overlay = c.OverlayForTest!;
        var usa = c.Roots[0];

        Assert.True(overlay.DrillInto(usa));
        Assert.Single(overlay.StackForTest);
        Assert.Same(usa, overlay.StackForTest[0]);
        Assert.Equal(0, overlay.PrimaryForTest.HighlightedIndex);
        Assert.Same(usa.Children[0], overlay.PrimaryForTest.ItemAt(0));
    }

    [Fact]
    public void LazyLoader_InvokedOnce_Cached()
    {
        var c = new CascadeSelect();
        var lazyBranch = new CascadeNode("Lazy") { HasLazyChildren = true };
        c.Roots.Add(lazyBranch);
        int calls = 0;
        c.LoadChildren = n =>
        {
            calls++;
            return [Node("Loaded A"), Node("Loaded B")];
        };

        c.MarkOpenForTest();
        var overlay = c.OverlayForTest!;
        Assert.True(overlay.DrillInto(lazyBranch));
        Assert.Equal(1, calls);
        Assert.Equal(2, lazyBranch.Children.Count);

        overlay.GoBack();
        Assert.True(overlay.DrillInto(lazyBranch)); // second drill — cached, no re-invoke
        Assert.Equal(1, calls);
    }

    [Fact]
    public void GoBack_PopsStack_RestoresHighlightToExitedBranch()
    {
        var c = RegionCityDistrict();
        c.MarkOpenForTest();
        var overlay = c.OverlayForTest!;
        var usa = c.Roots[0];
        overlay.DrillInto(usa);

        Assert.True(overlay.GoBack());
        Assert.Empty(overlay.StackForTest);
        Assert.Equal(0, overlay.PrimaryForTest.HighlightedIndex); // usa is index 0 among roots
        Assert.Same(usa, overlay.PrimaryForTest.ItemAt(overlay.PrimaryForTest.HighlightedIndex));
    }

    [Fact]
    public void GoBack_AtLevel1_IsNoOp()
    {
        var c = RegionCityDistrict();
        c.MarkOpenForTest();
        var overlay = c.OverlayForTest!;
        Assert.False(overlay.GoBack());
        Assert.Empty(overlay.StackForTest);
    }

    [Fact]
    public void HeaderClick_GoesBackOneLevel()
    {
        var c = RegionCityDistrict();
        c.MarkOpenForTest();
        var overlay = c.OverlayForTest!;
        overlay.DrillInto(c.Roots[0]);
        Assert.Single(overlay.StackForTest);

        overlay.SimulateHeaderClickForTest();
        Assert.Empty(overlay.StackForTest);
    }

    // ── (c) Commit semantics ──

    [Fact]
    public void LeafClick_Commits_ClosesAndFiresSelectionChanged()
    {
        var c = RegionCityDistrict();
        c.MarkOpenForTest();
        var overlay = c.OverlayForTest!;
        overlay.DrillInto(c.Roots[0]); // level 2: New York, Los Angeles (both branches)
        overlay.DrillInto(overlay.PrimaryForTest.ItemAt(0)!); // level 3: Downtown, Uptown (leaves)

        CascadeNode? seen = null;
        c.SelectionChanged += n => seen = n;

        overlay.SimulateRowActivatedForTest(0, chevronZone: false); // Downtown
        Assert.Equal("Downtown", seen?.Text);
        Assert.Equal("Downtown", c.SelectedNode?.Text);
        Assert.False(c.IsOpen);
    }

    [Fact]
    public void EnterOnLeaf_Commits()
    {
        var c = RegionCityDistrict();
        c.MarkOpenForTest();
        var overlay = c.OverlayForTest!;
        overlay.DrillInto(c.Roots[1]); // Canada -> Toronto (leaf)
        overlay.MoveToFirst();

        Assert.True(c.OnKeyDown(Darkraise.Win32UI.Core.VirtualKeys.Return));
        Assert.Equal("Toronto", c.SelectedNode?.Text);
        Assert.False(c.IsOpen);
    }

    [Fact]
    public void EnterOnBranch_WithoutAllowBranchSelection_Drills_DoesNotCommit()
    {
        var c = RegionCityDistrict();
        c.AllowBranchSelection = false;
        c.MarkOpenForTest();
        var overlay = c.OverlayForTest!;
        overlay.MoveToFirst(); // "United States" — a branch

        Assert.True(c.OnKeyDown(Darkraise.Win32UI.Core.VirtualKeys.Return));
        Assert.Null(c.SelectedNode);
        Assert.True(c.IsOpen);
        Assert.Single(overlay.StackForTest);
    }

    [Fact]
    public void EnterOnBranch_WithAllowBranchSelection_Commits()
    {
        var c = RegionCityDistrict();
        c.AllowBranchSelection = true;
        c.MarkOpenForTest();
        var overlay = c.OverlayForTest!;
        overlay.MoveToFirst(); // "United States"

        Assert.True(c.OnKeyDown(Darkraise.Win32UI.Core.VirtualKeys.Return));
        Assert.Equal("United States", c.SelectedNode?.Text);
        Assert.False(c.IsOpen);
    }

    [Fact]
    public void BranchClick_ChevronZone_AlwaysDrills_EvenWithAllowBranchSelection()
    {
        var c = RegionCityDistrict();
        c.AllowBranchSelection = true;
        c.MarkOpenForTest();
        var overlay = c.OverlayForTest!;

        overlay.SimulateRowActivatedForTest(0, chevronZone: true); // "United States" chevron
        Assert.Single(overlay.StackForTest);
        Assert.Null(c.SelectedNode);
    }

    [Fact]
    public void BranchClick_NonChevronZone_WithAllowBranchSelection_Commits()
    {
        var c = RegionCityDistrict();
        c.AllowBranchSelection = true;
        c.MarkOpenForTest();
        var overlay = c.OverlayForTest!;

        overlay.SimulateRowActivatedForTest(0, chevronZone: false);
        Assert.Equal("United States", c.SelectedNode?.Text);
        Assert.Empty(overlay.StackForTest); // never drilled
    }

    [Fact]
    public void BranchClick_NonChevronZone_WithoutAllowBranchSelection_Drills()
    {
        var c = RegionCityDistrict();
        c.AllowBranchSelection = false;
        c.MarkOpenForTest();
        var overlay = c.OverlayForTest!;

        overlay.SimulateRowActivatedForTest(0, chevronZone: false);
        Assert.Single(overlay.StackForTest);
        Assert.Null(c.SelectedNode);
    }

    // ── (d) Esc: pending drill discarded, pre-open value restored ──

    [Fact]
    public void NonCommitClose_RestoresPreOpenSelection_AfterDrilling()
    {
        var c = RegionCityDistrict();
        var downtown = c.Roots[0].Children[0].Children[0];
        c.SelectedNode = downtown;

        c.MarkOpenForTest();
        var overlay = c.OverlayForTest!;
        overlay.DrillInto(c.Roots[1]); // wander off into Canada — never commits

        c.PopoverForTest!.IsOpen = false; // any non-commit close (Esc, click-away)

        Assert.Same(downtown, c.SelectedNode);
    }

    [Fact]
    public void NonCommitClose_WithNoPriorSelection_StaysUnselected()
    {
        var c = RegionCityDistrict();
        c.MarkOpenForTest();
        var overlay = c.OverlayForTest!;
        overlay.DrillInto(c.Roots[0]);
        overlay.DrillInto(overlay.PrimaryForTest.ItemAt(0)!);

        c.PopoverForTest!.IsOpen = false;

        Assert.Null(c.SelectedNode);
    }

    [Fact]
    public void NonCommitClose_DoesNotFireSelectionChanged_WhenValueUnchanged()
    {
        var c = RegionCityDistrict();
        c.MarkOpenForTest();
        bool fired = false;
        c.SelectionChanged += _ => fired = true;

        c.PopoverForTest!.IsOpen = false;

        Assert.False(fired);
    }

    // ── (e) Deep-open on reopen ──

    [Fact]
    public void Reopen_DeepOpensToCommittedLeafsLevel_WithHighlightAndOnPathAncestor()
    {
        var c = RegionCityDistrict();
        var usa = c.Roots[0];
        var ny = usa.Children[0];
        var downtown = ny.Children[0];
        c.SelectedNode = downtown;

        c.MarkOpenForTest();
        var overlay = c.OverlayForTest!;

        Assert.Equal(2, overlay.StackForTest.Count);
        Assert.Same(usa, overlay.StackForTest[0]);
        Assert.Same(ny, overlay.StackForTest[1]);
        Assert.Same(downtown, overlay.PrimaryForTest.ItemAt(overlay.PrimaryForTest.HighlightedIndex));
    }

    [Fact]
    public void Reopen_AncestorLevel_MarksOnPathBranch()
    {
        var c = RegionCityDistrict();
        var usa = c.Roots[0];
        var ny = usa.Children[0];
        var downtown = ny.Children[0];
        c.SelectedNode = downtown;

        c.MarkOpenForTest();
        var overlay = c.OverlayForTest!;
        overlay.GoBack(); // back up to level 2 (New York's siblings) -> then to level 1
        overlay.GoBack();

        Assert.Empty(overlay.StackForTest); // level 1 (Roots)
        // "United States" is the on-path ancestor for the committed downtown leaf.
        var ctx = new RecordingDrawingContext();
        overlay.PrimaryForTest.IsVisualNode = true;
        overlay.PrimaryForTest.ArrangeOverride(new Rectangle(0, 0, 220, 8 * ThemeManager.Current.Cell));
        VisualTreeRenderer.Render(overlay.PrimaryForTest, ctx, 220, 8 * ThemeManager.Current.Cell);
        Assert.Contains(ctx.Texts, t => t.Text == "United States" && t.Color == ThemeManager.Current.Primary.Base);
    }

    // ── (f) Empty branch + loading skeleton rows ──

    [Fact]
    public void EmptyLazyBranch_ShowsEmptyMessage_HeaderStaysInteractive()
    {
        var c = new CascadeSelect();
        var empty = new CascadeNode("Empty") { HasLazyChildren = true };
        c.Roots.Add(empty);
        c.LoadChildren = _ => [];

        c.MarkOpenForTest();
        var overlay = c.OverlayForTest!;
        overlay.DrillInto(empty);

        var ctx = new RecordingDrawingContext();
        overlay.PrimaryForTest.IsVisualNode = true;
        overlay.PrimaryForTest.ArrangeOverride(new Rectangle(0, 0, 220, ThemeManager.Current.Cell));
        VisualTreeRenderer.Render(overlay.PrimaryForTest, ctx, 220, ThemeManager.Current.Cell);
        Assert.Contains(ctx.Texts, t => t.Text == "No options at this level");

        // Header stays interactive — GoBack still works from an empty level.
        Assert.True(overlay.GoBack());
        Assert.Empty(overlay.StackForTest);
    }

    [Fact]
    public void LoadingBranch_ShowsSkeletonRows_DoesNotInvokeLoadChildren()
    {
        var c = new CascadeSelect();
        var loading = new CascadeNode("Loading") { HasLazyChildren = true, IsLoading = true };
        c.Roots.Add(loading);
        int calls = 0;
        c.LoadChildren = _ =>
        {
            calls++;
            return [Node("Should not appear")];
        };

        c.MarkOpenForTest();
        var overlay = c.OverlayForTest!;
        overlay.DrillInto(loading);

        Assert.Equal(0, calls);

        var ctx = new RecordingDrawingContext();
        overlay.PrimaryForTest.IsVisualNode = true;
        overlay.PrimaryForTest.ArrangeOverride(new Rectangle(0, 0, 220, 3 * ThemeManager.Current.Cell));
        VisualTreeRenderer.Render(overlay.PrimaryForTest, ctx, 220, 3 * ThemeManager.Current.Cell);
        // 3 static skeleton bars, no row text.
        Assert.Equal(3, ctx.Rects.Count(r => r.Op == "FillRoundedRect" && r.Color == ThemeManager.Current.Surface3));
        Assert.DoesNotContain(ctx.Texts, t => t.Text == "Should not appear");

        Assert.True(overlay.GoBack());
    }

    // ── (g) Row recipes ──

    [Fact]
    public void BranchRow_RendersMutedChevron()
    {
        var c = RegionCityDistrict();
        c.MarkOpenForTest(); // level 1 — both roots ("United States", "Canada") are branches

        var view = c.OverlayForTest!.PrimaryForTest;
        view.IsVisualNode = true;
        view.ArrangeOverride(new Rectangle(0, 0, 220, 2 * ThemeManager.Current.Cell));

        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(view, ctx, 220, 2 * ThemeManager.Current.Cell);

        Assert.Contains(ctx.Rects, r => r.Op == "StrokePath" && r.Color == ThemeManager.Current.ForegroundMuted);
    }

    [Fact]
    public void LeafRow_Selected_RendersSelectionFillAndPrimaryCheck()
    {
        var c = RegionCityDistrict();
        var downtown = c.Roots[0].Children[0].Children[0];
        c.SelectedNode = downtown;

        c.MarkOpenForTest();
        var overlay = c.OverlayForTest!;
        var view = overlay.PrimaryForTest; // deep-opened to Downtown's level
        view.IsVisualNode = true;
        view.ArrangeOverride(new Rectangle(0, 0, 220, 2 * ThemeManager.Current.Cell));

        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(view, ctx, 220, 2 * ThemeManager.Current.Cell);

        var t = ThemeManager.Current;
        Assert.Contains(ctx.Rects, r => r.Op == "FillRectangle" && r.Color == t.SelectionFill);
        Assert.Contains(ctx.Rects, r => r.Op == "StrokePath" && r.Color == t.Primary.Base);
    }

    [Fact]
    public void OnPathBranch_RendersSelectionFill()
    {
        var c = RegionCityDistrict();
        var usa = c.Roots[0];
        var ny = usa.Children[0];
        var downtown = ny.Children[0];
        c.SelectedNode = downtown;

        c.MarkOpenForTest();
        var overlay = c.OverlayForTest!;
        overlay.GoBack();
        overlay.GoBack(); // level 1 (Roots) — "United States" is on-path

        var view = overlay.PrimaryForTest;
        view.IsVisualNode = true;
        view.ArrangeOverride(new Rectangle(0, 0, 220, 2 * ThemeManager.Current.Cell));

        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(view, ctx, 220, 2 * ThemeManager.Current.Cell);

        Assert.Contains(ctx.Rects, r => r.Op == "FillRectangle" && r.Color == ThemeManager.Current.SelectionFill);
    }

    [Fact]
    public void OnPathBranch_RendersCheckGlyphLeftOfChevron_BothPresentNonOverlapping()
    {
        var c = RegionCityDistrict();
        var usa = c.Roots[0];
        var ny = usa.Children[0];
        var downtown = ny.Children[0];
        c.SelectedNode = downtown;

        c.MarkOpenForTest();
        var overlay = c.OverlayForTest!;
        overlay.GoBack();
        overlay.GoBack(); // level 1 (Roots): row 0 "United States" (on-path), row 1 "Canada" (plain branch)

        var view = overlay.PrimaryForTest;
        view.IsVisualNode = true;
        int cell = ThemeManager.Current.Cell;
        view.ArrangeOverride(new Rectangle(0, 0, 220, 2 * cell));

        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(view, ctx, 220, 2 * cell);

        var t = ThemeManager.Current;
        // Scope to row 0 ("United States") — row 1 ("Canada") also draws a muted chevron of its own.
        var chevron = Assert.Single(ctx.Rects, r => r.Op == "StrokePath" && r.Color == t.ForegroundMuted && r.Y < cell);
        var check = Assert.Single(ctx.Rects, r => r.Op == "StrokePath" && r.Color == t.Primary.Base && r.Y < cell);

        // The check glyph (the non-color cue) sits entirely to the LEFT of the chevron — the two
        // never share horizontal space, so neither glyph nor the label ever collides.
        Assert.True(check.X + check.W <= chevron.X);
    }

    [Fact]
    public void NonOnPathBranch_RendersNeitherSelectionFillNorCheck()
    {
        var c = RegionCityDistrict();
        var downtown = c.Roots[0].Children[0].Children[0];
        c.SelectedNode = downtown;

        c.MarkOpenForTest();
        var overlay = c.OverlayForTest!;
        overlay.GoBack();
        overlay.GoBack(); // level 1 (Roots): row 1 "Canada" is a plain, non-selected branch

        var view = overlay.PrimaryForTest;
        view.IsVisualNode = true;
        int cell = ThemeManager.Current.Cell;
        view.ArrangeOverride(new Rectangle(0, 0, 220, 2 * cell));

        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(view, ctx, 220, 2 * cell);

        var t = ThemeManager.Current;
        // Scope to row 1's band — row 0 ("United States") IS on-path and legitimately carries both.
        Assert.DoesNotContain(ctx.Rects, r => r.Op == "FillRectangle" && r.Color == t.SelectionFill && r.Y >= cell);
        Assert.DoesNotContain(ctx.Rects, r => r.Op == "StrokePath" && r.Color == t.Primary.Base && r.Y >= cell);
        // "Canada" still gets its own drill chevron — the row isn't blanked, just unselected.
        Assert.Contains(ctx.Rects, r => r.Op == "StrokePath" && r.Color == t.ForegroundMuted && r.Y >= cell);
    }

    [Fact]
    public void HoveredRow_RendersSurface3Fill()
    {
        var c = RegionCityDistrict();
        c.MarkOpenForTest();
        var overlay = c.OverlayForTest!;
        var view = overlay.PrimaryForTest;
        view.IsVisualNode = true;
        view.ArrangeOverride(new Rectangle(0, 0, 220, 2 * ThemeManager.Current.Cell));
        view.OnMouseMove(10, 5); // hovers row 0

        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(view, ctx, 220, 2 * ThemeManager.Current.Cell);

        Assert.Contains(ctx.Rects, r => r.Op == "FillRectangle" && r.Color == ThemeManager.Current.Surface3);
    }

    // ── (h) Drill motion ──

    [Fact]
    public void Overlay_ClipsChildrenToRoundedPanel()
    {
        var c = RegionCityDistrict();
        c.MarkOpenForTest();
        var style = c.OverlayForTest!.CurrentBoxStyle;
        Assert.True(style.ClipChildren);
        Assert.True(style.Radius.HasRounding);
    }

    [Fact]
    public void Drill_RegistersExactlyOnce_SettleUnregisters()
    {
        var window = WireWindow();
        var scheduler = window.FrameScheduler!;
        var c = RegionCityDistrict();
        c.IsVisualNode = true;
        c.OwnerWindow = window;
        c.ArrangeOverride(new Rectangle(0, 0, 220, ThemeManager.Current.ControlHeight));
        c.MarkOpenForTest();

        var overlay = c.OverlayForTest!;
        overlay.IsVisualNode = true;
        overlay.OwnerWindow = window;
        overlay.ArrangeOverride(new Rectangle(0, 0, 220, 8 * ThemeManager.Current.Cell));

        overlay.DrillInto(c.Roots[0]);
        Assert.True(overlay.IsAnimatingForTest);
        Assert.Equal(1, scheduler.ContinuousRegistrationCountForTest); // ONE registration drives both levels

        overlay.TickForTest(1000f); // past 150ms — settles
        Assert.False(overlay.IsAnimatingForTest);
        Assert.Null(overlay.OutgoingForTest);
        Assert.Equal(0, scheduler.ContinuousRegistrationCountForTest);
    }

    [Fact]
    public void Drill_MidTransition_BothLevelsPositioned_OutgoingFadesOut_IncomingFadesIn()
    {
        var window = WireWindow();
        var c = RegionCityDistrict();
        c.IsVisualNode = true;
        c.OwnerWindow = window;
        c.ArrangeOverride(new Rectangle(0, 0, 220, ThemeManager.Current.ControlHeight));
        c.MarkOpenForTest();

        var overlay = c.OverlayForTest!;
        overlay.IsVisualNode = true;
        overlay.OwnerWindow = window;
        overlay.ArrangeOverride(new Rectangle(0, 0, 220, 8 * ThemeManager.Current.Cell));

        overlay.DrillInto(c.Roots[0]);
        overlay.TickForTest(75f); // half of the 150ms default

        Assert.True(overlay.OutgoingForTest!.X < 0); // outgoing travels left when drilling forward
        Assert.True(overlay.PrimaryForTest.X > 0); // incoming still short of its resting x=0
        Assert.True(overlay.OutgoingForTest!.Opacity < 1f);
        Assert.True(overlay.PrimaryForTest.Opacity < 1f);
    }

    [Fact]
    public void ReducedMotion_DrillSnapsInstantly_NoLingeringOutgoing()
    {
        using var scope = new MotionSettingsScope(false);
        var window = WireWindow();
        var c = RegionCityDistrict();
        c.IsVisualNode = true;
        c.OwnerWindow = window;
        c.ArrangeOverride(new Rectangle(0, 0, 220, ThemeManager.Current.ControlHeight));
        c.MarkOpenForTest();

        var overlay = c.OverlayForTest!;
        overlay.IsVisualNode = true;
        overlay.OwnerWindow = window;
        overlay.ArrangeOverride(new Rectangle(0, 0, 220, 8 * ThemeManager.Current.Cell));

        overlay.DrillInto(c.Roots[0]);

        Assert.False(overlay.IsAnimatingForTest);
        Assert.Null(overlay.OutgoingForTest);
        Assert.Single(overlay.StackForTest);
        Assert.Equal(0, window.FrameScheduler!.ContinuousRegistrationCountForTest);
    }

    // ── Panel width / max height (D3) ──

    [Fact]
    public void Overlay_MeasuresToTriggerWidth()
    {
        var c = RegionCityDistrict(); // Width = 220
        c.MarkOpenForTest();
        var size = c.OverlayForTest!.Measure(new Size(9999, 9999));
        Assert.Equal(220, size.Width);
    }

    // ── (C1) Real arrange path: Popover.Open/SyncContentSize call Content.ArrangeOverride, which
    // re-runs the overlay's layout — manual row offsets must survive it, not get filled back to (0,0) ──

    [Fact]
    public void RealArrange_AfterDeepOpenSync_KeepsRowsBelowHeader()
    {
        var c = RegionCityDistrict();
        var downtown = c.Roots[0].Children[0].Children[0];
        c.SelectedNode = downtown;
        c.MarkOpenForTest(); // deep-opens to level 3 — header "New York" visible

        var overlay = c.OverlayForTest!;
        overlay.IsVisualNode = true;
        ContainerControl.PropagateVisualMode(overlay);
        // The exact call Popover.Open makes on its Content AFTER SyncToSelection already ran.
        overlay.ArrangeOverride(new Rectangle(0, 0, 220, 8 * ThemeManager.Current.Cell));

        Assert.Equal(ThemeManager.Current.Cell, overlay.PrimaryForTest.Y);
    }

    [Fact]
    public void RealArrange_MidDrill_PreservesSlideOffsets()
    {
        var window = WireWindow();
        var c = RegionCityDistrict();
        c.IsVisualNode = true;
        c.OwnerWindow = window;
        c.ArrangeOverride(new Rectangle(0, 0, 220, ThemeManager.Current.ControlHeight));
        c.MarkOpenForTest();

        var overlay = c.OverlayForTest!;
        overlay.IsVisualNode = true;
        overlay.OwnerWindow = window;
        overlay.ArrangeOverride(new Rectangle(0, 0, 220, 8 * ThemeManager.Current.Cell));

        overlay.DrillInto(c.Roots[0]);
        overlay.TickForTest(75f); // mid-flight of the 150ms slide
        int primaryX = overlay.PrimaryForTest.X;
        int outgoingX = overlay.OutgoingForTest!.X;
        Assert.True(primaryX > 0);
        Assert.True(outgoingX < 0);

        // The height-easing resize path (Popover.SyncContentSize) re-arranges the content EVERY
        // frame of a level-1→2 drill — the in-flight slide offsets must survive the arrange.
        overlay.ArrangeOverride(new Rectangle(0, 0, 220, overlay.Height));

        Assert.Equal(primaryX, overlay.PrimaryForTest.X);
        Assert.Equal(outgoingX, overlay.OutgoingForTest!.X);
        Assert.Equal(ThemeManager.Current.Cell, overlay.PrimaryForTest.Y); // level 2 shows a header
    }

    // ── (M2) Header click via the REAL hit-test path (deepest-hit rule), not the GoBack shortcut ──

    [Fact]
    public void HeaderRegion_RealHitTest_ResolvesToOverlay_AndClickNavigatesBack()
    {
        var c = RegionCityDistrict();
        var downtown = c.Roots[0].Children[0].Children[0];
        c.SelectedNode = downtown;
        c.MarkOpenForTest(); // stack [United States, New York] — header showing

        var overlay = c.OverlayForTest!;
        var host = new Panel();
        host.IsVisualNode = true;
        host.Add(overlay);
        ContainerControl.PropagateVisualMode(host);
        host.ArrangeOverride(new Rectangle(0, 0, 220, 8 * ThemeManager.Current.Cell));

        int cell = ThemeManager.Current.Cell;
        // Deepest-hit: with the rows correctly offset below the header, a header-strip point must
        // resolve to the overlay itself — not to the row view painted underneath at y=0.
        var headerHit = Darkraise.Win32UI.Core.HitTestEngine.HitTest(host, 10, cell / 2);
        Assert.Same(overlay, headerHit);

        overlay.OnMouseDown(MouseButton.Left, 10, cell / 2);
        overlay.OnClick();
        Assert.Single(overlay.StackForTest); // backed out one level (was 2 deep)
    }

    [Fact]
    public void RowJustBelowHeader_RealHitTest_ResolvesToRows_AndActivatesRow0()
    {
        var c = RegionCityDistrict();
        var downtown = c.Roots[0].Children[0].Children[0];
        c.SelectedNode = downtown;
        c.MarkOpenForTest();

        var overlay = c.OverlayForTest!;
        var host = new Panel();
        host.IsVisualNode = true;
        host.Add(overlay);
        ContainerControl.PropagateVisualMode(host);
        host.ArrangeOverride(new Rectangle(0, 0, 220, 8 * ThemeManager.Current.Cell));

        int cell = ThemeManager.Current.Cell;
        var rowHit = Darkraise.Win32UI.Core.HitTestEngine.HitTest(host, 10, cell + 1);
        Assert.Same(overlay.PrimaryForTest, rowHit);

        // Drive the hit child at its local coordinates (the popover's ToLocal conversion):
        // y = (cell + 1) - rows.Y = 1 → row 0 ("Downtown", a leaf) → commits.
        var rows = overlay.PrimaryForTest;
        rows.OnMouseDown(MouseButton.Left, 10, 1);
        rows.OnClick();
        Assert.Equal("Downtown", c.SelectedNode?.Text);
        Assert.False(c.IsOpen);
    }
}
