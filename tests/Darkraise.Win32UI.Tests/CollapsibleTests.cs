using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Win32UI.Tests;

[Collection("ThemeManager")]
public class CollapsibleTests
{
    private const int HeaderHeight = 32;

    // Task 4.4 (CL-12): Accordion panes use Tokens.CellLg (40), not Collapsible's default Tokens.Cell
    // (32) — containers.md: "Pane header: height CellLg (40) for the default reading-oriented accordion."
    private const int AccordionHeaderHeight = 40;

    private sealed class FocusProbe : Control
    {
        public FocusProbe() => Focusable = true;
    }

    private sealed class TestControl(int desiredWidth, int desiredHeight) : Control
    {
        public Rectangle ArrangedBounds { get; private set; }

        public override Size MeasureOverride(Size available) => new(desiredWidth, desiredHeight);

        public override void ArrangeOverride(Rectangle bounds) => ArrangedBounds = bounds;

        protected override string GetWindowClassName() => "CollapsibleTestControl";
    }

    public CollapsibleTests() => ThemeManager.Initialize();

    private static RecordingDrawingContext Render(Control control)
    {
        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(control, ctx, control.Width, control.Height);
        return ctx;
    }

    [Fact]
    public void OpenPane_MeasuresHeaderPlusContent()
    {
        var pane = new Collapsible { IsVisualNode = true, Content = new TestControl(200, 100) };

        var measured = pane.MeasureOverride(new Size(300, int.MaxValue));

        Assert.Equal(HeaderHeight + 100, measured.Height);
        Assert.Equal(200, measured.Width);
    }

    [Fact]
    public void CollapsedPane_MeasuresHeaderOnly()
    {
        var pane = new Collapsible
        {
            IsVisualNode = true,
            Content = new TestControl(200, 100),
            IsOpen = false,
        };

        var measured = pane.MeasureOverride(new Size(300, int.MaxValue));

        Assert.Equal(HeaderHeight, measured.Height);
    }

    [Fact]
    public void Accordion_MeasuredHeight_IsContentDriven_IgnoringExplicitHeight()
    {
        // Regression: Accordion must report the summed pane heights so the host
        // scroll range tracks expansion. A plain Panel would short-circuit to the
        // explicit Height (999) and freeze the layout / spill content unclipped.
        var acc = new Accordion
        {
            IsVisualNode = true,
            Width = 540,
            Height = 999,
        };
        acc.AddPane("Open", new TestControl(200, 100), startOpen: true);
        acc.AddPane("Closed", new TestControl(200, 80)); // collapsed

        var measured = acc.MeasureOverride(new Size(540, int.MaxValue));

        // Open pane: 40 (CellLg) header + 100 content; closed pane: 40 header; + 4px gap.
        Assert.Equal(AccordionHeaderHeight + 100 + 4 + AccordionHeaderHeight, measured.Height);
        Assert.NotEqual(999, measured.Height);
    }

    private sealed class RelayoutSpyHost : Panel
    {
        public int LayoutCount { get; private set; }

        public override void PerformLayout() => LayoutCount++;
    }

    [Fact]
    public void TogglingOpen_AutomaticallyRelayoutsTheRenderHost()
    {
        // The render host is the nearest non-visual-node ancestor. Toggling a
        // pane must walk up past the intervening visual nodes and re-run that
        // host's layout, otherwise a changed pane height never propagates.
        var spy = new RelayoutSpyHost(); // IsVisualNode == false (the host)
        var inner = new Panel { IsVisualNode = true };
        var pane = new Collapsible { Content = new TestControl(200, 100) };

        inner.Add(pane);
        spy.Add(inner);
        // Re-parent links the way the framework would: pane sits under a visual
        // node, which sits under the non-visual host.
        inner.IsVisualNode = true;
        pane.IsVisualNode = true;

        int before = spy.LayoutCount;
        pane.IsOpen = false;

        Assert.True(spy.LayoutCount > before, "Toggling IsOpen should relayout the render host.");
    }

    [Fact]
    public void ReopeningCollapsedPane_RestoresContentHeightAndArrangesContent()
    {
        // Regression: a pane that starts collapsed must regain full height and
        // re-arrange its content when reopened. Previously toggling IsOpen never
        // re-ran layout, so the pane stayed header-only and the content had no
        // room to render.
        var content = new TestControl(200, 100);
        var host = new Panel
        {
            Layout = new StackLayout(Orientation.Vertical, 0),
            Width = 300,
            Height = 400,
            IsVisualNode = true,
        };
        var pane = new Collapsible { Content = content };
        host.Add(pane);

        pane.IsOpen = false;
        host.PerformLayout();
        Assert.Equal(HeaderHeight, pane.Height);

        pane.IsOpen = true;
        host.PerformLayout();

        Assert.Equal(HeaderHeight + 100, pane.Height);
        // Content is arranged below the reserved header strip at its full height.
        Assert.Equal(HeaderHeight, content.ArrangedBounds.Y);
        Assert.Equal(100, content.ArrangedBounds.Height);
    }

    [Fact]
    public void SingleExpansion_OpeningOnePane_ClosesSiblingsImmediately()
    {
        // Regression: opening a pane must collapse its siblings as a direct result
        // of the open-state change. Previously the Accordion coordinated on
        // MouseExited, so a sibling stayed open until the mouse later left the
        // just-opened pane ("doesn't collapse until I move my mouse").
        var acc = new Accordion { IsVisualNode = true, Width = 540 };
        acc.AddPane("First", new TestControl(200, 100), startOpen: true);
        acc.AddPane("Second", new TestControl(200, 80));

        var first = (Collapsible)acc.Children[0];
        var second = (Collapsible)acc.Children[1];
        Assert.True(first.IsOpen);
        Assert.False(second.IsOpen);

        second.IsOpen = true;

        Assert.True(second.IsOpen);
        Assert.False(first.IsOpen);
    }

    [Fact]
    public void HeaderHeight_TracksTokensCell_AcrossDensitySwitch()
    {
        // Regression: HeaderHeight used to be a frozen 32px const. Reading Tokens.Cell
        // at each use site makes the reserved header strip react live to a density change.
        try
        {
            ThemeManager.SetDensity(Density.Compact);
            int compactCell = ThemeManager.Current.Cell;
            var compactPane = new Collapsible { IsVisualNode = true, IsOpen = false };
            Assert.Equal(compactCell, compactPane.MeasureOverride(new Size(300, int.MaxValue)).Height);

            ThemeManager.SetDensity(Density.Spacious);
            int spaciousCell = ThemeManager.Current.Cell;
            var spaciousPane = new Collapsible { IsVisualNode = true, IsOpen = false };
            Assert.Equal(spaciousCell, spaciousPane.MeasureOverride(new Size(300, int.MaxValue)).Height);

            Assert.NotEqual(compactCell, spaciousCell);

            // Live switch on an ALREADY-CONSTRUCTED pane, not a fresh instance: Padding.Top
            // (the layout input StackLayout uses to reserve the header strip) is snapshotted
            // once in the constructor, while ReportedHeight()/MeasureOverride() re-read
            // Tokens.Cell live on every call. A live density switch must resync Padding too,
            // or the header paints at the new height while the content area still starts at
            // the stale padding offset.
            var livePane = spaciousPane; // constructed under Spacious; still holds spaciousCell padding
            ThemeManager.SetDensity(Density.Compact);
            livePane.OnThemeChanged(); // simulates Window.RefreshThemeTree driving the live switch

            Assert.Equal(compactCell, livePane.Padding.Top);
            Assert.Equal(compactCell, livePane.MeasureOverride(new Size(300, int.MaxValue)).Height);
        }
        finally
        {
            ThemeManager.Initialize();
        }
    }

    [Fact]
    public void OpenChanged_FiresWithNewState_OnEachToggle()
    {
        var pane = new Collapsible { IsVisualNode = true, Content = new TestControl(200, 100) };
        var states = new List<bool>();
        pane.OpenChanged += isOpen => states.Add(isOpen);

        pane.IsOpen = false;
        pane.IsOpen = true;
        pane.IsOpen = true; // no-op: already open, must not raise again

        Assert.Equal([false, true], states);
    }

    // ── §7 open/close tempo (Task 5.2a, M-29): FrameScheduler-driven, HWND-free ──

    private static Window WireWindow()
    {
        var window = new Window { Width = 800, Height = 600 };
        window.SetFrameSchedulerForTest(new FrameScheduler(window));
        return window;
    }

    [Fact]
    public void FrameTick_CloseSettlesAt_MotionOpenTimesExitFactor_NotBefore()
    {
        var pane = new Collapsible { IsVisualNode = true, Content = new TestControl(200, 100) };
        pane.OwnerWindow = WireWindow();
        pane.ArrangeOverride(new Rectangle(0, 0, 300, HeaderHeight + 100));

        float closeMs = ThemeTokens.MotionOpenMs * ThemeTokens.MotionExitFactor;

        pane.IsOpen = false; // starts closed -> CanAnimate() now true (real window + FrameScheduler)
        var fx = (IFrameTickable)pane;

        fx.OnFrameTick(closeMs - 1f);
        Assert.True(
            pane.MeasureOverride(new Size(300, int.MaxValue)).Height > HeaderHeight,
            "close must not settle a frame before its 60%-rule duration"
        );

        fx.OnFrameTick(1f); // total == closeMs
        Assert.Equal(HeaderHeight, pane.MeasureOverride(new Size(300, int.MaxValue)).Height);
    }

    [Fact]
    public void FrameTick_OpenSettlesAt_MotionOpenToken_NotAtTheShorterCloseDuration()
    {
        var pane = new Collapsible
        {
            IsVisualNode = true,
            Content = new TestControl(200, 100),
            IsOpen = false, // start collapsed (settles synchronously - no window yet)
        };
        pane.OwnerWindow = WireWindow();
        pane.ArrangeOverride(new Rectangle(0, 0, 300, HeaderHeight));

        float openMs = ThemeTokens.MotionOpenMs;
        float closeMs = ThemeTokens.MotionOpenMs * ThemeTokens.MotionExitFactor;
        Assert.True(openMs > closeMs); // the two tempi must actually differ for this test to mean anything

        pane.IsOpen = true;
        var fx = (IFrameTickable)pane;

        fx.OnFrameTick(closeMs); // past the (shorter) close duration, short of the open duration
        Assert.True(
            pane.MeasureOverride(new Size(300, int.MaxValue)).Height < HeaderHeight + 100,
            "open must run its own (longer) 180ms tempo, not settle at the 108ms close tempo"
        );

        fx.OnFrameTick(openMs - closeMs); // total == openMs
        Assert.Equal(HeaderHeight + 100, pane.MeasureOverride(new Size(300, int.MaxValue)).Height);
    }

    // ── Reduced motion (Task 5.3, M-27): the token clamp reaches a mid-flight tween ──

    [Fact]
    public void FrameTick_OpeningMidFlight_SettlesOneTickAfterAnimationsAreDisabled()
    {
        var pane = new Collapsible
        {
            IsVisualNode = true,
            Content = new TestControl(200, 100),
            IsOpen = false,
        };
        pane.OwnerWindow = WireWindow();
        pane.ArrangeOverride(new Rectangle(0, 0, 300, HeaderHeight));

        pane.IsOpen = true;
        var fx = (IFrameTickable)pane;
        fx.OnFrameTick(ThemeTokens.MotionOpenMs / 2f); // partway through the open tween
        Assert.True(pane.MeasureOverride(new Size(300, int.MaxValue)).Height < HeaderHeight + 100);

        using var scope = new MotionSettingsScope(false); // OS animations turned off mid-flight
        fx.OnFrameTick(1f); // AnimDurationMs now reads 0 live — one more tick settles fully
        Assert.Equal(HeaderHeight + 100, pane.MeasureOverride(new Size(300, int.MaxValue)).Height);
    }

    // ── T-5.14: header hover/press band inset + radius (RecordingDrawingContext op-name/geometry
    // pins). containers.md: "Label ... leading padding SpacingSm (8)" / "Chevron ... trailing-aligned
    // with SpacingSm right padding" — the label/chevron breathe off the header row's true edges,
    // while the hover/press fill itself stays full-bleed (only the CONTENT insets, not the band). ──

    [Fact]
    public void HoverFill_UsesFillRoundedRect_AtRadiusSm_AndStaysFullBleed()
    {
        var pane = new Collapsible { IsVisualNode = true, Title = "Advanced options" };
        pane.OnMouseMove(10, 10); // y < HeaderHeight marks the header row as hovered
        var ctx = new RecordingDrawingContext();
        var contentArea = new Rectangle(5, HeaderHeight, 300, 0);

        pane.OnPaintContent(ctx, contentArea);

        Assert.DoesNotContain(ctx.Rects, r => r.Op == "FillRectangle");
        var band = Assert.Single(ctx.Rects, r => r.Op == "FillRoundedRect");
        Assert.Equal((float)ThemeManager.Current.RadiusSm, band.Radius);
        // The band stays full-bleed edge-to-edge — only the label/chevron painted over it inset.
        Assert.Equal((float)contentArea.X, band.X);
        Assert.Equal((float)contentArea.Width, band.W);
    }

    [Fact]
    public void PressedFill_UsesFillRoundedRect_AtRadiusSm()
    {
        var pane = new Collapsible { IsVisualNode = true, Title = "Advanced options" };
        pane.OnMouseDown(MouseButton.Left, 10, 10); // arms _pressInHeader (y < HeaderHeight)
        pane.IsPressed = true;
        var ctx = new RecordingDrawingContext();

        pane.OnPaintContent(ctx, new Rectangle(0, HeaderHeight, 300, 0));

        var band = Assert.Single(ctx.Rects, r => r.Op == "FillRoundedRect");
        Assert.Equal((float)ThemeManager.Current.RadiusSm, band.Radius);
        Assert.Equal(ThemeManager.Current.Surface2, band.Color);
    }

    [Fact]
    public void Title_TooWideForTheHeader_EndsInAnEllipsis()
    {
        var pane = new Collapsible { IsVisualNode = true, Title = "A section title far too long for a narrow sidebar" };
        var ctx = new RecordingDrawingContext();

        pane.OnPaintContent(ctx, new Rectangle(0, HeaderHeight, 120, 0));

        var text = Assert.Single(ctx.Texts);
        Assert.True(text.Trim, "an overflowing title must trim to an ellipsis, not hard-clip");
    }

    [Fact]
    public void Title_InsetBySpacingSm_FromHeaderLeftEdge()
    {
        var pane = new Collapsible
        {
            IsVisualNode = true,
            Title = "Advanced options",
            Content = new TestControl(1, 1),
            IsOpen = false, // settles _openFraction to 0 synchronously (unattached) -> chevron unrotated
        };
        var ctx = new RecordingDrawingContext();
        var contentArea = new Rectangle(5, HeaderHeight, 300, 0);

        pane.OnPaintContent(ctx, contentArea);

        var text = Assert.Single(ctx.Texts);
        Assert.Equal((float)(contentArea.X + ThemeManager.Current.SpacingSm), text.X);

        // The title's right CLIP edge (X + W passed to DrawText) must land exactly at the
        // chevron's own left edge — pins the width-bound formula, not just the title's X start. A
        // surgical revert of that width formula alone (back to the old magic "-20" literal) would
        // still pass every other assertion in this file while silently overlapping the chevron for
        // long titles. The chevron's own left edge is recovered from its recorded StrokePath op by
        // subtracting a zero-origin reference paint of the identical icon/size — that strips the
        // icon's own SVG-path-to-box offset without hardcoding it or re-deriving Collapsible's
        // chevronX formula (which would make this assertion tautological against itself).
        var chevronStroke = ctx.Rects.Single(r => r.Op == "StrokePath");
        var reference = new RecordingDrawingContext();
        IconPainter.Stroke(reference, IconKind.ChevronRight, 0f, 0f, 16f, ThemeManager.Current.Foreground);
        float chevronBoxLeftEdge = chevronStroke.X - reference.Rects.Single(r => r.Op == "StrokePath").X;

        Assert.Equal((double)chevronBoxLeftEdge, (double)(text.X + text.W), 3);
    }

    [Fact]
    public void ChevronRightMargin_AndTitleInset_TrackSpacingSm_SymmetricallyAcrossDensity()
    {
        // Regression: the chevron's right margin used to be a hardcoded 4px, independent of density
        // — unlike the title, which now insets by the live Tokens.SpacingSm. Both edges must move by
        // the identical amount (in opposite directions) when the density scale changes, proving the
        // chevron margin resolves from the SAME token as the title inset, not a leftover magic number.
        try
        {
            var contentArea = new Rectangle(0, HeaderHeight, 300, 0);

            ThemeManager.SetDensity(Density.Compact);
            var compactPane = new Collapsible { IsVisualNode = true, Title = "Advanced options" };
            var compactCtx = new RecordingDrawingContext();
            compactPane.OnPaintContent(compactCtx, contentArea);
            float compactTitleX = Assert.Single(compactCtx.Texts).X;
            float compactChevronX = Assert.Single(compactCtx.Rects, r => r.Op == "StrokePath").X;
            int compactSpacingSm = ThemeManager.Current.SpacingSm;

            ThemeManager.SetDensity(Density.Spacious);
            var spaciousPane = new Collapsible { IsVisualNode = true, Title = "Advanced options" };
            var spaciousCtx = new RecordingDrawingContext();
            spaciousPane.OnPaintContent(spaciousCtx, contentArea);
            float spaciousTitleX = Assert.Single(spaciousCtx.Texts).X;
            float spaciousChevronX = Assert.Single(spaciousCtx.Rects, r => r.Op == "StrokePath").X;
            int spaciousSpacingSm = ThemeManager.Current.SpacingSm;

            int spacingDelta = spaciousSpacingSm - compactSpacingSm;
            Assert.NotEqual(0, spacingDelta); // the two densities must actually differ for this test to mean anything

            Assert.Equal((double)spacingDelta, (double)(spaciousTitleX - compactTitleX), 3);
            Assert.Equal((double)-spacingDelta, (double)(spaciousChevronX - compactChevronX), 3);
        }
        finally
        {
            ThemeManager.Initialize();
        }
    }

    [Fact]
    public void FocusRing_RadiusAgreesWith_HeaderBandRadius()
    {
        // The focus ring resolves via BoxStyle.EffectiveRadius (Collapsible.OnPaintContent) — it must
        // round at the SAME Tokens.RadiusSm as the hover/press band, or a focused-but-unhovered header
        // would ring a rounded band with square corners.
        var pane = new Collapsible { IsVisualNode = true, Title = "Advanced options" };
        pane.IsFocusVisible = true;
        var ctx = new RecordingDrawingContext();

        pane.OnPaintContent(ctx, new Rectangle(0, HeaderHeight, 300, 0));

        Assert.DoesNotContain(ctx.Rects, r => r.Op == "DrawRectangle");
        Assert.Contains(ctx.Rects, r => r.Op == "DrawRoundedRect" && r.Radius == (float)ThemeManager.Current.RadiusSm);
    }

    // ── Sidebar sections: compact header, seated actions, a pane that fills ──

    [Fact]
    public void CompactHeader_UsesCellSm()
    {
        var pane = new Collapsible
        {
            IsVisualNode = true,
            HeaderSize = CollapsibleHeaderSize.Compact,
            Content = new TestControl(200, 100),
        };

        var measured = pane.MeasureOverride(new Size(300, int.MaxValue));

        Assert.Equal(ThemeManager.Current.CellSm + 100, measured.Height);
    }

    [Fact]
    public void HeaderActions_AreSeatedInTheHeaderStrip_InboardOfTheChevron()
    {
        var actions = new TestControl(48, 16);
        var pane = new Collapsible
        {
            IsVisualNode = true,
            Width = 300,
            Height = HeaderHeight + 100,
            Title = "Section",
            Content = new TestControl(200, 100),
            HeaderActions = actions,
        };

        pane.PerformLayout();

        Assert.Equal(48, actions.ArrangedBounds.Width);
        // Inside the header strip, vertically centred, and clear of the 16px chevron at the edge.
        Assert.True(actions.ArrangedBounds.Y >= 0 && actions.ArrangedBounds.Y + actions.ArrangedBounds.Height <= HeaderHeight);
        Assert.True(actions.ArrangedBounds.X + actions.ArrangedBounds.Width <= 300 - 16);
    }

    /// <summary>The title stops where the actions start. Painting it under them reads as neither, and
    /// a narrow sidebar header is exactly where both want the same pixels.</summary>
    [Fact]
    public void HeaderTitle_StopsWhereTheSeatedActionsBegin()
    {
        var actions = new TestControl(200, 16);
        var pane = new Collapsible
        {
            IsVisualNode = true,
            Width = 300,
            Height = HeaderHeight + 100,
            Title = "A very long section name",
            Content = new TestControl(200, 100),
            HeaderActions = actions,
        };
        pane.PerformLayout();

        var header = new Rectangle(0, HeaderHeight, 300, 100);
        int titleX = ThemeManager.Current.SpacingSm;
        float withActions = pane.TitleWidth(header, titleX);
        Assert.True(withActions <= actions.ArrangedBounds.X - titleX);

        // Scoped to actions that are actually showing: hidden ones take none of the row.
        actions.Visible = false;
        pane.PerformLayout();
        Assert.True(pane.TitleWidth(header, titleX) > withActions);
    }

    /// <summary>Dividers go BETWEEN panes — never above the first or below the last, where the line
    /// would read as a border the accordion does not have — and they take no height, so turning them
    /// on cannot move a pane.</summary>
    [Fact]
    public void ShowDividers_DrawsBetweenPanesOnly_WithoutChangingLayout()
    {
        static Accordion Build(bool dividers)
        {
            var acc = new Accordion
            {
                IsVisualNode = true,
                SingleExpansion = false,
                ShowDividers = dividers,
                Width = 300,
                Height = 400,
            };
            acc.AddPane("One", new TestControl(200, 60), startOpen: true);
            acc.AddPane("Two", new TestControl(200, 40), startOpen: true);
            acc.AddPane("Three", new TestControl(200, 30), startOpen: true);
            acc.PerformLayout();
            return acc;
        }

        var plain = Build(dividers: false);
        var ruled = Build(dividers: true);

        // Three panes, so two gaps, so two lines.
        var lines = Render(ruled).Rects.Where(r => r.Op == "DrawLine").ToList();
        Assert.Equal(2, lines.Count);
        Assert.DoesNotContain(Render(plain).Rects, r => r.Op == "DrawLine");

        // Each one sits in a gap, above the pane it separates and below the previous pane's bottom.
        for (var i = 0; i < 2; i++)
        {
            var above = ruled.Children[i];
            var below = ruled.Children[i + 1];
            Assert.Contains(lines, l => l.Y > above.Y + above.Height - 1 && l.Y < below.Y);
        }

        // Identical geometry with and without: the line is painted in space the layout already left.
        Assert.Equal(plain.Children.Select(c => (c.Y, c.Height)), ruled.Children.Select(c => (c.Y, c.Height)));
    }

    /// <summary>A press on a seated button must not also collapse the section it sits in.</summary>
    [Fact]
    public void PressOnTheHeaderActions_DoesNotToggleThePane()
    {
        var actions = new TestControl(48, 16);
        var pane = new Collapsible
        {
            IsVisualNode = true,
            Width = 300,
            Height = HeaderHeight + 100,
            Title = "Section",
            Content = new TestControl(200, 100),
            HeaderActions = actions,
            IsOpen = true,
        };
        pane.PerformLayout();

        int insideActions = actions.ArrangedBounds.X + 2;
        pane.OnMouseDown(MouseButton.Left, insideActions, HeaderHeight / 2);
        pane.OnClick();
        Assert.True(pane.IsOpen);

        // The rest of the strip still toggles, so the guard is scoped rather than inert.
        pane.OnMouseDown(MouseButton.Left, 4, HeaderHeight / 2);
        pane.OnClick();
        Assert.False(pane.IsOpen);
    }

    [Fact]
    public void FillingPane_TakesTheHeightLeftOverByItsSiblings()
    {
        var filling = new TestControl(200, 40);
        var fixedContent = new TestControl(200, 60);
        var acc = new Accordion
        {
            IsVisualNode = true,
            SingleExpansion = false,
            Width = 300,
            Height = 400,
        };
        acc.AddPane("Fixed", fixedContent, startOpen: true);
        acc.AddPane("Fills", filling, startOpen: true, fill: true);

        acc.PerformLayout();

        int gap = ThemeManager.Current.SpacingXs;
        int fixedPaneHeight = AccordionHeaderHeight + 60;
        // Everything the fixed pane and the gap did not take.
        Assert.Equal(400 - fixedPaneHeight - gap - AccordionHeaderHeight, filling.ArrangedBounds.Height);
    }

    [Fact]
    public void CollapsingASibling_GivesItsSpaceToTheFillingPane()
    {
        var filling = new TestControl(200, 40);
        var acc = new Accordion
        {
            IsVisualNode = true,
            SingleExpansion = false,
            Width = 300,
            Height = 400,
        };
        acc.AddPane("Fixed", new TestControl(200, 60), startOpen: true);
        acc.AddPane("Fills", filling, startOpen: true, fill: true);
        acc.PerformLayout();
        int before = filling.ArrangedBounds.Height;

        ((Collapsible)acc.Children[0]).IsOpen = false;
        acc.PerformLayout();

        Assert.Equal(before + 60, filling.ArrangedBounds.Height);
    }

    /// <summary>An accordion with no filling pane lays out exactly as it did before filling existed.</summary>
    [Fact]
    public void WithoutAFillingPane_TheStackIsUnchanged()
    {
        var first = new TestControl(200, 60);
        var acc = new Accordion
        {
            IsVisualNode = true,
            SingleExpansion = false,
            Width = 300,
            Height = 400,
        };
        acc.AddPane("One", first, startOpen: true);
        acc.AddPane("Two", new TestControl(200, 60), startOpen: true);

        acc.PerformLayout();

        Assert.Equal(60, first.ArrangedBounds.Height);
    }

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

    [Fact]
    public void AHiddenTitle_PaintsNoText()
    {
        var pane = new Collapsible
        {
            IsVisualNode = true,
            Title = "Layers",
            TitleVisible = false,
        };
        var ctx = new RecordingDrawingContext();

        pane.OnPaintContent(ctx, new Rectangle(0, HeaderHeight, 300, 0));

        Assert.Empty(ctx.Texts);
        Assert.Equal("Layers", pane.Title);
    }
}
