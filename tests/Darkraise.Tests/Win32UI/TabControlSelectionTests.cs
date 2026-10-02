namespace Darkraise.Tests.Win32UI;

using System.Collections.Generic;
using System.Linq;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.Tabs;
using Darkraise.Win32UI.Controls.Tabs.Animation;
using Darkraise.Win32UI.Controls.Tabs.Input;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class TabControlSelectionTests
{
    public TabControlSelectionTests()
    {
        ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);
    }

    [Fact]
    public void NewControl_HasNoActiveTab()
    {
        var tc = new TabControl();
        Assert.Equal(-1, tc.ActiveTabIndex);
        Assert.Null(tc.ActiveTab);
    }

    [Fact]
    public void ActiveTabIndex_NoOp_WhenSameValue()
    {
        var tc = new TabControl();
        tc.AddTab(new TabItem("A"));
        int fires = 0;
        tc.ActiveTabChanged += _ => fires++;

        tc.ActiveTabIndex = 0;

        Assert.Equal(0, fires);
    }

    [Fact]
    public void ActiveTabIndex_OutOfRange_Throws()
    {
        var tc = new TabControl();
        tc.AddTab(new TabItem("A"));
        Assert.Throws<ArgumentOutOfRangeException>(() => tc.ActiveTabIndex = 5);
        Assert.Throws<ArgumentOutOfRangeException>(() => tc.ActiveTabIndex = -2);
    }

    [Fact]
    public void ActiveTabIndex_MinusOne_OnlyAllowedWhenEmpty()
    {
        var tc = new TabControl();
        tc.AddTab(new TabItem("A"));
        Assert.Throws<ArgumentOutOfRangeException>(() => tc.ActiveTabIndex = -1);
    }

    [Fact]
    public void ContentFactory_CalledOncePerTab_AcrossReActivations()
    {
        var tc = new TabControl();
        int callsA = 0,
            callsB = 0;
        tc.AddTab(
            new TabItem(
                "A",
                () =>
                {
                    callsA++;
                    return new Label();
                }
            )
        );
        tc.AddTab(
            new TabItem(
                "B",
                () =>
                {
                    callsB++;
                    return new Label();
                }
            )
        );

        Assert.Equal(1, callsA);
        Assert.Equal(0, callsB);

        tc.ActiveTabIndex = 1;
        Assert.Equal(1, callsA);
        Assert.Equal(1, callsB);

        tc.ActiveTabIndex = 0;
        Assert.Equal(1, callsA);
        Assert.Equal(1, callsB);

        tc.ActiveTabIndex = 1;
        Assert.Equal(1, callsA);
        Assert.Equal(1, callsB);
    }

    [Fact]
    public void TabSwitch_WithFadeEnabled_BeginsTransition()
    {
        var tc = new TabControl { ContentAnimation = TabContentAnimation.Fade };
        tc.AddTab(new TabItem("A", new Label()));
        tc.AddTab(new TabItem("B", new Label()));

        tc.ActiveTabIndex = 1;

        Assert.False(tc.GetTransitionIsCompleteForTests());
    }

    [Fact]
    public void TabSwitch_WithNoneAnimation_SwapsInstantly()
    {
        var tc = new TabControl { ContentAnimation = TabContentAnimation.None };
        tc.AddTab(new TabItem("A", new Label()));
        tc.AddTab(new TabItem("B", new Label()));

        tc.ActiveTabIndex = 1;

        Assert.True(tc.GetTransitionIsCompleteForTests());
    }

    // Reduced motion (Task 5.3, M-27): the shouldAnimate gate requires MotionSettings.AnimationsEnabled
    // too, so a reduced-motion switch takes the existing "instant swap" branch outright — not a
    // one-tick settle, since there is no separate per-tick read point to clamp here.
    [Fact]
    public void TabSwitch_WithFadeEnabled_ButAnimationsDisabled_SwapsInstantly()
    {
        using var scope = new MotionSettingsScope(false);
        var tc = new TabControl { ContentAnimation = TabContentAnimation.Fade };
        tc.AddTab(new TabItem("A", new Label()));
        tc.AddTab(new TabItem("B", new Label()));

        tc.ActiveTabIndex = 1;

        Assert.True(tc.GetTransitionIsCompleteForTests());
    }

    [Fact]
    public void MouseWheel_ScrollsOverflowingStrip()
    {
        var tc = new TabControl { OverflowMode = TabOverflowMode.Scroll };
        for (int i = 0; i < 10; i++)
            tc.AddTab(new TabItem($"Tab{i}"));

        tc.SimulateLayoutForTests(
            new Rectangle(0, 0, 200, 40),
            Enumerable.Range(0, 10).Select(i => new Rectangle(i * 100, 0, 100, 40)).ToArray(),
            overflowAmount: 800
        );

        int before = tc.GetScrollOffsetForTests();
        tc.SimulateMouseWheelForTests(delta: -120);
        int after = tc.GetScrollOffsetForTests();
        Assert.True(after > before);
    }

    [Fact]
    public void MenuChevron_Click_InvokesOverflowMenuHook_WithHiddenIndices()
    {
        var tc = new TabControl { OverflowMode = TabOverflowMode.Menu };
        for (int i = 0; i < 5; i++)
            tc.AddTab(new TabItem($"Tab{i}"));

        tc.SimulateLayoutForTests(
            new Rectangle(0, 0, 250, 40),
            new[]
            {
                new Rectangle(0, 0, 100, 40),
                new Rectangle(100, 0, 100, 40),
                new Rectangle(200, 0, 100, 40),
                new Rectangle(300, 0, 100, 40),
                new Rectangle(400, 0, 100, 40),
            },
            overflowAmount: 250
        );

        IReadOnlyList<int>? captured = null;
        tc.OverflowMenuInvokedForTests = list => captured = list;

        tc.SimulateMenuChevronClickForTests(new Rectangle(0, 0, 250, 40));

        Assert.NotNull(captured);
        Assert.Contains(3, captured!);
        Assert.Contains(4, captured!);
    }

    [Fact]
    public void MouseWheel_DoesNothing_WhenMenuMode()
    {
        var tc = new TabControl { OverflowMode = TabOverflowMode.Menu };
        for (int i = 0; i < 10; i++)
            tc.AddTab(new TabItem($"Tab{i}"));

        tc.SimulateLayoutForTests(
            new Rectangle(0, 0, 200, 40),
            Enumerable.Range(0, 10).Select(i => new Rectangle(i * 100, 0, 100, 40)).ToArray(),
            overflowAmount: 800
        );

        int before = tc.GetScrollOffsetForTests();
        tc.SimulateMouseWheelForTests(delta: -120);
        Assert.Equal(before, tc.GetScrollOffsetForTests());
    }

    [Fact]
    public void ActiveTabIndex_ScrollsIntoView_WhenMenuModeAndTabHidden()
    {
        var tc = new TabControl { OverflowMode = TabOverflowMode.Menu, Width = 250 };
        for (int i = 0; i < 5; i++)
            tc.AddTab(new TabItem($"Tab{i}"));

        tc.SimulateLayoutForTests(
            new Rectangle(0, 0, 250, 40),
            new[]
            {
                new Rectangle(0, 0, 100, 40),
                new Rectangle(100, 0, 100, 40),
                new Rectangle(200, 0, 100, 40),
                new Rectangle(300, 0, 100, 40),
                new Rectangle(400, 0, 100, 40),
            },
            overflowAmount: 250
        );

        int before = tc.GetScrollOffsetForTests();
        tc.ActiveTabIndex = 4;

        Assert.True(tc.GetScrollOffsetForTests() > before);
    }

    [Fact]
    public void ActiveTabIndex_ScrollsIntoView_ClearOfMenuChevron_WhenLastTabSelected()
    {
        var tc = new TabControl { OverflowMode = TabOverflowMode.Menu, Width = 250 };
        for (int i = 0; i < 5; i++)
            tc.AddTab(new TabItem($"Tab{i}"));

        tc.SimulateLayoutForTests(
            new Rectangle(0, 0, 250, 40),
            new[]
            {
                new Rectangle(0, 0, 100, 40),
                new Rectangle(100, 0, 100, 40),
                new Rectangle(200, 0, 100, 40),
                new Rectangle(300, 0, 100, 40),
                new Rectangle(400, 0, 100, 40),
            },
            overflowAmount: 250
        );

        tc.ActiveTabIndex = 4;

        // Tab4's raw position (400) minus the scroll offset gives its rendered X in strip space.
        // The menu chevron always occupies the trailing ChevronSize px of the strip, so the revealed
        // tab's right edge must land at or left of that boundary for its close button to stay clickable.
        int renderedRight = 400 + 100 - tc.GetScrollOffsetForTests();
        int chevronLeft = 250 - TabOverflowController.ChevronSize;
        Assert.True(
            renderedRight <= chevronLeft,
            $"Tab4 right edge at {renderedRight} overlaps the menu chevron starting at {chevronLeft}"
        );
    }

    [Fact]
    public void ActiveTabIndex_DoesNotSpuriouslyScroll_WhenTabsExactlyFillStripInMenuMode()
    {
        // 5 tabs at 50px exactly fill the 250px strip: no real overflow, so the menu chevron never
        // paints (PaintMenuChevron only runs when GetHiddenTabIndices reports hidden tabs). Reserving
        // a chevron gutter here would scroll the strip for a chevron that will never appear.
        var tc = new TabControl { OverflowMode = TabOverflowMode.Menu, Width = 250 };
        for (int i = 0; i < 5; i++)
            tc.AddTab(new TabItem($"Tab{i}"));

        tc.SimulateLayoutForTests(
            new Rectangle(0, 0, 250, 40),
            new[]
            {
                new Rectangle(0, 0, 50, 40),
                new Rectangle(50, 0, 50, 40),
                new Rectangle(100, 0, 50, 40),
                new Rectangle(150, 0, 50, 40),
                new Rectangle(200, 0, 50, 40),
            },
            overflowAmount: 0
        );

        tc.ActiveTabIndex = 4;

        Assert.Equal(0, tc.GetScrollOffsetForTests());
    }

    [Fact]
    public void ActiveTabIndex_SkipsScrollIntoView_WhenLastLayoutBoundsAreStale()
    {
        var tc = new TabControl { OverflowMode = TabOverflowMode.Menu, Width = 250 };
        tc.AddTab(new TabItem("A"));
        tc.AddTab(new TabItem("B"));

        tc.SimulateLayoutForTests(
            new Rectangle(0, 0, 250, 40),
            new[] { new Rectangle(0, 0, 100, 40), new Rectangle(100, 0, 100, 40) },
            overflowAmount: 0
        );

        int before = tc.GetScrollOffsetForTests();

        // Mutate the tab collection without a fresh layout pass, so _lastLayout.TabBounds (2 entries)
        // is shorter than the tab count (3) — the setter must not index past the stale bounds list.
        tc.AddTab(new TabItem("C"));
        var ex = Record.Exception(() => tc.ActiveTabIndex = 2);

        Assert.Null(ex);
        Assert.Equal(before, tc.GetScrollOffsetForTests());
    }

    [Fact]
    public void TabSwitch_InterruptsPreviousTransition()
    {
        var tc = new TabControl { ContentAnimation = TabContentAnimation.Fade };
        tc.AddTab(new TabItem("A", new Label()));
        tc.AddTab(new TabItem("B", new Label()));
        tc.AddTab(new TabItem("C", new Label()));

        tc.ActiveTabIndex = 1;
        Assert.False(tc.GetTransitionIsCompleteForTests());

        tc.ActiveTabIndex = 2;
        Assert.Equal(0f, tc.GetTransitionProgressForTests());
    }

    [Fact]
    public void Fade_Midpoint_AppliesOpacityToBothPanels()
    {
        var tc = new TabControl
        {
            ContentAnimation = TabContentAnimation.Fade,
            ContentAnimationDuration = TimeSpan.FromMilliseconds(150),
        };
        tc.AddTab(new TabItem("A", new Label()));
        tc.AddTab(new TabItem("B", new Label()));

        tc.ActiveTabIndex = 1;

        tc.AdvanceTransitionForTests(TimeSpan.FromMilliseconds(75));

        float activeOpacity = tc.GetActiveContentOpacityForTests();
        float outgoingOpacity = tc.GetOutgoingContentOpacityForTests();
        Assert.InRange(activeOpacity, 0.4f, 0.6f);
        Assert.InRange(outgoingOpacity, 0.4f, 0.6f);
    }

    [Fact]
    public void Fade_Complete_RestoresOpacityAndClearsOutgoing()
    {
        var tc = new TabControl
        {
            ContentAnimation = TabContentAnimation.Fade,
            ContentAnimationDuration = TimeSpan.FromMilliseconds(150),
        };
        tc.AddTab(new TabItem("A", new Label()));
        tc.AddTab(new TabItem("B", new Label()));

        tc.ActiveTabIndex = 1;
        tc.AdvanceTransitionForTests(TimeSpan.FromMilliseconds(200));

        Assert.Equal(1f, tc.GetActiveContentOpacityForTests());
        Assert.Null(tc.GetOutgoingContentForTests());
    }

    [Fact]
    public void Fade_Complete_RestoresOutgoingContentOpacity()
    {
        var tc = new TabControl
        {
            ContentAnimation = TabContentAnimation.Fade,
            ContentAnimationDuration = TimeSpan.FromMilliseconds(150),
        };
        tc.AddTab(new TabItem("A", new Label()));
        tc.AddTab(new TabItem("B", new Label()));

        tc.ActiveTabIndex = 1; // A -> B; A's content is the outgoing layer
        var outgoing = tc.GetOutgoingContentForTests();
        Assert.NotNull(outgoing);

        tc.AdvanceTransitionForTests(TimeSpan.FromMilliseconds(75)); // fades partway out
        Assert.True(outgoing!.Opacity < 1f);

        tc.AdvanceTransitionForTests(TimeSpan.FromMilliseconds(200)); // completes + detaches
        Assert.Null(tc.GetOutgoingContentForTests());
        Assert.Equal(1f, outgoing.Opacity); // restored on detach, not left at the faded-out 0
    }

    [Fact]
    public void SlideHorizontal_OffsetsActiveContentMidTransition_ThenSettles()
    {
        var tc = new TabControl
        {
            ContentAnimation = TabContentAnimation.SlideHorizontal,
            ContentAnimationDuration = TimeSpan.FromMilliseconds(150),
            Width = 400,
            Height = 300,
        };
        tc.IsVisualNode = true; // so ComputeContentBounds uses Width/Height (no HWND in tests)
        tc.AddTab(new TabItem("A", new Label()));
        tc.AddTab(new TabItem("B", new Label()));

        tc.ActiveTabIndex = 1; // A -> B
        Assert.False(tc.GetTransitionIsCompleteForTests());

        tc.AdvanceTransitionForTests(TimeSpan.FromMilliseconds(75)); // midpoint
        int midX = tc.GetActiveContentForTests()!.X;

        tc.AdvanceTransitionForTests(TimeSpan.FromMilliseconds(200)); // settle
        Assert.True(tc.GetTransitionIsCompleteForTests());
        int settledX = tc.GetActiveContentForTests()!.X;

        Assert.NotEqual(settledX, midX); // the incoming content slid in horizontally before settling
    }

    [Fact]
    public void Opacity_SetOnControl_ClampedAndInvalidates()
    {
        var label = new Label { Opacity = 0.5f };
        Assert.Equal(0.5f, label.Opacity);

        label.Opacity = 1.5f;
        Assert.Equal(1f, label.Opacity);

        label.Opacity = -0.2f;
        Assert.Equal(0f, label.Opacity);
    }

    [Fact]
    public void TabHeight_Negative_ClampsToAuto()
    {
        var tc = new TabControl();
        tc.TabHeight = -50;
        Assert.Equal(0, tc.TabHeight);
    }

    [Fact]
    public void TabHeight_LargeValue_SetsStripHeight()
    {
        var tc = new TabControl
        {
            Variant = TabVariant.Elevated,
            TabHeight = 64,
            Width = 400,
            Height = 200,
        };
        tc.IsVisualNode = true;
        tc.AddTab(new TabItem("Overview", new Label()));

        tc.PaintContentForTest(new RecordingDrawingContext(), new Rectangle(0, 0, 400, 200));

        Assert.Equal(64, tc.GetStripHeightForTests());
    }

    [Fact]
    public void TabHeight_TooSmall_ClampedToFitText()
    {
        var tc = new TabControl
        {
            Variant = TabVariant.Elevated,
            TabHeight = 10, // far too short for the header
            Width = 400,
            Height = 200,
        };
        tc.IsVisualNode = true;
        tc.AddTab(new TabItem("Overview", new Label()));

        tc.PaintContentForTest(new RecordingDrawingContext(), new Rectangle(0, 0, 400, 200));

        // Floored to at least the header height (vertical padding + >= minTextHeight), never the bare 10.
        Assert.True(tc.GetStripHeightForTests() >= 32);
    }

    [Fact]
    public void StripHeight_TracksTokensCell_WhenLargerThanTheHeaderFloor()
    {
        // Regression: TopStripHeight used to be a frozen 32px const. Reading Tokens.Cell live
        // means a taller (Spacious) density strip grows past the label's fixed header floor.
        try
        {
            var tcDefault = new TabControl { Width = 400, Height = 200 };
            tcDefault.IsVisualNode = true;
            tcDefault.AddTab(new TabItem("A", new Label()));
            tcDefault.PaintContentForTest(new RecordingDrawingContext(), new Rectangle(0, 0, 400, 200));
            int defaultStrip = tcDefault.GetStripHeightForTests();

            ThemeManager.SetDensity(Density.Spacious);
            var tcSpacious = new TabControl { Width = 400, Height = 200 };
            tcSpacious.IsVisualNode = true;
            tcSpacious.AddTab(new TabItem("A", new Label()));
            tcSpacious.PaintContentForTest(new RecordingDrawingContext(), new Rectangle(0, 0, 400, 200));
            int spaciousStrip = tcSpacious.GetStripHeightForTests();

            Assert.Equal(ThemeManager.Current.Cell, spaciousStrip);
            Assert.True(spaciousStrip > defaultStrip, $"spacious strip {spaciousStrip} must exceed default {defaultStrip}");

            // Live switch on an ALREADY-CONSTRUCTED control, not a fresh instance: _currentStripHeight
            // is a cached field only reassigned inside OnPaintContent's needsLayout branch, while the
            // strip itself is painted from that same cached field. If a density switch didn't mark
            // layout dirty, the strip and the active content's arranged position would stay pinned to
            // the pre-switch height even though Tokens.Cell already reports the new one.
            ThemeManager.SetDensity(Density.Compact);
            var live = new TabControl { Width = 400, Height = 200 };
            live.IsVisualNode = true;
            live.AddTab(new TabItem("A", new Label()));
            live.PaintContentForTest(new RecordingDrawingContext(), new Rectangle(0, 0, 400, 200));
            int compactStrip = live.GetStripHeightForTests();

            ThemeManager.SetDensity(Density.Spacious);
            live.OnThemeChanged(); // simulates Window.RefreshThemeTree driving the live density switch
            live.PaintContentForTest(new RecordingDrawingContext(), new Rectangle(0, 0, 400, 200));

            int liveSpaciousStrip = live.GetStripHeightForTests();
            int liveContentY = live.GetActiveContentForTests()!.Y;

            Assert.NotEqual(compactStrip, liveSpaciousStrip);
            Assert.Equal(ThemeManager.Current.Cell, liveSpaciousStrip);
            // The active content's arranged top must track the refreshed strip height, not the
            // pre-switch snapshot, or the strip paints taller while the content stays positioned
            // under the old (shorter) strip, causing overlap.
            Assert.Equal(liveSpaciousStrip + live.ContentPadding.Top, liveContentY);
        }
        finally
        {
            ThemeManager.Initialize();
        }
    }

    [Fact]
    public void Elevated_ContentBorder_RoundsBottomCornersWithAPath()
    {
        var tc = new TabControl
        {
            Variant = TabVariant.Elevated,
            Width = 400,
            Height = 200,
        };
        tc.IsVisualNode = true;
        tc.AddTab(new TabItem("Overview", new Label()));

        var ctx = new RecordingDrawingContext();
        tc.PaintContentForTest(ctx, new Rectangle(0, 0, 400, 200)); // populates layout + strip height
        tc.PaintForegroundForTest(ctx, new Rectangle(0, 0, 400, 200));

        // The content border is now traced as a path (rounded bottom corners), not only straight lines.
        Assert.Contains(ctx.Rects, r => r.Op == "StrokePath");
    }

    [Fact]
    public void ContentPadding_Default_InsetsTheActiveContent()
    {
        var tc = new TabControl
        {
            Variant = TabVariant.Elevated,
            Width = 400,
            Height = 200,
        };
        tc.IsVisualNode = true;
        tc.AddTab(new TabItem("Overview", new Label()));

        tc.PaintContentForTest(new RecordingDrawingContext(), new Rectangle(0, 0, 400, 200));

        var content = tc.GetActiveContentForTests();
        Assert.NotNull(content);
        Assert.True(content!.X > 0); // left padding
        Assert.True(content.Y > tc.GetStripHeightForTests()); // below the strip + top padding
    }

    [Fact]
    public void ContentPadding_Zero_RendersFlush()
    {
        var tc = new TabControl
        {
            Variant = TabVariant.Elevated,
            Width = 400,
            Height = 200,
            ContentPadding = Padding.Zero,
        };
        tc.IsVisualNode = true;
        tc.AddTab(new TabItem("Overview", new Label()));

        tc.PaintContentForTest(new RecordingDrawingContext(), new Rectangle(0, 0, 400, 200));

        Assert.Equal(0, tc.GetActiveContentForTests()!.X);
    }

    [Fact]
    public void TabHeight_Left_AppliesPerRow()
    {
        var tc = new TabControl
        {
            Position = TabPosition.Left,
            Variant = TabVariant.Underline,
            TabHeight = 56,
            Width = 400,
            Height = 300,
        };
        tc.IsVisualNode = true;
        tc.AddTab(new TabItem("General", new Label()));
        tc.AddTab(new TabItem("Security", new Label()));

        tc.PaintContentForTest(new RecordingDrawingContext(), new Rectangle(0, 0, 400, 300));

        Assert.Equal(56, tc.GetTabBoundsHeightForTests(0));
        Assert.Equal(56, tc.GetTabBoundsHeightForTests(1));
    }

    [Fact]
    public void ScrollChevronClick_DoesNotSelectTabBehindIt()
    {
        var tc = new TabControl
        {
            OverflowMode = TabOverflowMode.Scroll,
            Width = 200,
            Height = 40,
        };
        for (int i = 0; i < 5; i++)
            tc.AddTab(new TabItem($"Tab {i}"));
        // active defaults to 0

        var strip = new Rectangle(0, 0, 200, 40);
        var tabBounds = new[]
        {
            new Rectangle(0, 0, 100, 40),
            new Rectangle(100, 0, 100, 40),
            new Rectangle(200, 0, 100, 40),
            new Rectangle(300, 0, 100, 40),
            new Rectangle(400, 0, 100, 40),
        };
        tc.SimulateLayoutForTests(strip, tabBounds, overflowAmount: 300);

        // The forward chevron (right 24px of the strip) overlaps Tab 1 (bounds 100..200). Clicking it must
        // scroll, not select the tab behind it.
        tc.SimulateMouseDownForTests(MouseButton.Left, 188, 15);
        tc.SimulateMouseUpForTests(MouseButton.Left, 188, 15);

        Assert.Equal(0, tc.ActiveTabIndex);
    }

    // TabControl content is the same "Detach (not Remove) because these content panels are
    // cached for re-activation" pattern as NavigationHost — the same staleness class hits it.
    // Switching away from tab A detaches its content; a theme switch while it's hidden must
    // still reach it when the tab is reactivated (cache hit).
    [Fact]
    public void ReactivatedTab_AfterThemeSwitchWhileHidden_ResyncsContentBoxStyle()
    {
        try
        {
            ThemeManager.SetTheme(AppTheme.Dark);

            var window = new Window();
            var tc = new TabControl { OwnerWindow = window, ContentAnimation = TabContentAnimation.None };
            var contentA = new Panel { Surface = SurfaceLevel.Overlay };
            tc.AddTab(new TabItem("A", contentA));
            tc.AddTab(new TabItem("B", new Label()));

            var darkBg = contentA.CurrentBoxStyle.Background;

            tc.ActiveTabIndex = 1; // A's content detaches (cached), B becomes active
            ThemeManager.SetTheme(AppTheme.Light); // real TokensChanged while A's content is detached

            tc.ActiveTabIndex = 0; // reactivate A — cache hit reattach

            Assert.NotEqual(darkBg, contentA.CurrentBoxStyle.Background);
            Assert.Equal(ThemeManager.Current.SurfaceOverlay, contentA.CurrentBoxStyle.Background);
        }
        finally
        {
            ThemeManager.Initialize();
        }
    }

    // ── Preview tabs (italic header) ──

    private static TabControl PreviewStrip(bool preview)
    {
        var tc = new TabControl
        {
            Variant = TabVariant.Elevated,
            Width = 400,
            Height = 200,
        };
        tc.IsVisualNode = true;
        tc.AddTab(new TabItem("Overview", new Label()) { IsPreview = preview });
        return tc;
    }

    [Fact]
    public void PreviewTab_DrawsItsHeaderItalic()
    {
        var ctx = new RecordingDrawingContext();
        PreviewStrip(preview: true).PaintContentForTest(ctx, new Rectangle(0, 0, 400, 200));
        Assert.Contains(ctx.Texts, t => t.Text == "Overview" && (t.FontStyle & 2) == 2);
    }

    [Fact]
    public void OrdinaryTab_DrawsItsHeaderUpright()
    {
        var ctx = new RecordingDrawingContext();
        PreviewStrip(preview: false).PaintContentForTest(ctx, new Rectangle(0, 0, 400, 200));
        Assert.Contains(ctx.Texts, t => t.Text == "Overview" && (t.FontStyle & 2) == 0);
    }

    /// <summary>The slant is wider than the upright it replaces, so a preview tab that measured as an
    /// ordinary one would clip its own label on the trailing edge.</summary>
    [Fact]
    public void PreviewTab_ReservesAtLeastTheUprightWidth()
    {
        var italic = PreviewStrip(preview: true);
        var upright = PreviewStrip(preview: false);
        italic.PaintContentForTest(new RecordingDrawingContext(), new Rectangle(0, 0, 400, 200));
        upright.PaintContentForTest(new RecordingDrawingContext(), new Rectangle(0, 0, 400, 200));

        Assert.True(italic.TabBoundsForTest[0].Width >= upright.TabBoundsForTest[0].Width);
    }

    // ── Double-click on a tab header ──

    private static TabControl DoubleClickStrip(out List<int> raised)
    {
        var tc = new TabControl { Width = 400, Height = 200 };
        tc.IsVisualNode = true;
        tc.AddTab(new TabItem("A", new Label()));
        tc.AddTab(new TabItem("B", new Label()));
        tc.PaintContentForTest(new RecordingDrawingContext(), new Rectangle(0, 0, 400, 200)); // populate TabBoundsForTest
        var seen = new List<int>();
        tc.TabDoubleClicked += seen.Add;
        raised = seen;
        return tc;
    }

    private static void ClickTab(TabControl tc, int index)
    {
        var b = tc.TabBoundsForTest[index];
        // Left of the close button and clear of the chevron zones: the label itself.
        int x = b.X + 8;
        int y = b.Y + b.Height / 2;
        tc.SimulateMouseDownForTests(MouseButton.Left, x, y);
        tc.SimulateMouseUpForTests(MouseButton.Left, x, y);
    }

    [Fact]
    public void TabDoubleClicked_FiresOnceForTwoClicksOnTheSameTab()
    {
        var tc = DoubleClickStrip(out var raised);
        ClickTab(tc, 1);
        ClickTab(tc, 1);
        Assert.Equal([1], raised);
    }

    [Fact]
    public void TabDoubleClicked_IgnoresTwoClicksOnDifferentTabs()
    {
        var tc = DoubleClickStrip(out var raised);
        ClickTab(tc, 0);
        ClickTab(tc, 1);
        Assert.Empty(raised);
    }

    /// <summary>Three clicks are one pair and a fresh start, not two overlapping pairs.</summary>
    [Fact]
    public void TabDoubleClicked_DoesNotFireAgainOnAThirdClick()
    {
        var tc = DoubleClickStrip(out var raised);
        ClickTab(tc, 0);
        ClickTab(tc, 0);
        ClickTab(tc, 0);
        Assert.Equal([0], raised);
    }
}
