namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Theming;
using Xunit;

/// <summary>
/// Acceptance tests for the CodeDisplay find/replace bar (Phase 7.9, finding C-4) — per the design spec
/// (docs/superpowers/specs/2026-07-14-findreplace-bar-design.md) tests (a)-(i), plus the arrange-path,
/// Esc-order-regression, and editor-metrics-unchanged regressions called out as hard-learned cautions.
/// All HWND-free: the bar's TextBoxes are never attached to a live window, so typing/Enter/Esc are driven
/// through the framework's own established test seams (SimulateTypedTextForTest, RaiseSubmittedForTest,
/// HandleEscapeKey, KeyInterceptor) — the same pattern AdornedInput/NumberInput/TagsInput already use.
/// </summary>
[Collection("ThemeManager")]
public class CodeDisplayFindReplaceBarTests
{
    private const int CtrlF = 0x46;
    private const int CtrlH = 0x48;
    private const int Esc = 0x1B;
    private const int F8 = 0x77; // next diagnostic — used only for the innermost-Esc-order regression

    public CodeDisplayFindReplaceBarTests() => ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);

    private static CodeDisplay Editor(string code = "", bool readOnly = false) =>
        new()
        {
            Code = code,
            Width = 600,
            Height = 400,
            ReadOnly = readOnly,
        };

    /// <summary>Absolute (CodeDisplay-local) center point of a bar-hosted control, from the bar's CURRENT
    /// (post-layout) rect — used to drive a REAL end-to-end click through CodeDisplay's own mouse dispatch.</summary>
    private static (int X, int Y) CenterOf(CodeDisplay cd, Darkraise.Win32UI.Controls.Control control)
    {
        var barRect = cd.FindBarRectForTest;
        return (barRect.X + control.X + control.Width / 2, barRect.Y + control.Y + control.Height / 2);
    }

    private static void Click(CodeDisplay cd, Darkraise.Win32UI.Controls.Control control)
    {
        var (x, y) = CenterOf(cd, control);
        cd.RouteMouseDownForTest(x, y);
        cd.RouteMouseUpForTest(x, y);
    }

    // ── (a) Ctrl+F / UseBuiltInFindBar ──

    [Fact]
    public void CtrlF_ShowsBar_AndFiresFindRequested()
    {
        var cd = Editor("abc");
        bool requested = false;
        cd.FindRequested += () => requested = true;

        cd.HandleKey(CtrlF, ctrl: true, shift: false);

        Assert.True(requested);
        Assert.True(cd.IsFindBarVisible);
    }

    [Fact]
    public void CtrlF_RequestsFocusOnTheFindInput()
    {
        var cd = Editor("abc");
        cd.HandleKey(CtrlF, ctrl: true, shift: false);
        // Real focus is unobservable HWND-free (Focus() relays to the owner window's InputRouter),
        // so the open path records which field it routed focus to — see FindReplaceBar.FocusFindInput.
        var bar = cd.FindBarForTest!;
        Assert.Same(bar.FindInput, bar.LastFocusRequestForTest);
    }

    [Fact]
    public void CtrlH_RequestsFocusOnTheReplaceInput()
    {
        var cd = Editor("abc");
        cd.HandleKey(CtrlH, ctrl: true, shift: false);
        var bar = cd.FindBarForTest!;
        Assert.Same(bar.ReplaceInput, bar.LastFocusRequestForTest);
    }

    [Fact]
    public void UseBuiltInFindBarFalse_CtrlF_FiresEventOnly_BarNeverShows()
    {
        var cd = Editor("abc");
        cd.UseBuiltInFindBar = false;
        bool requested = false;
        cd.FindRequested += () => requested = true;

        cd.HandleKey(CtrlF, ctrl: true, shift: false);

        Assert.True(requested);
        Assert.False(cd.IsFindBarVisible);
        Assert.Null(cd.FindBarForTest);
    }

    // ── (b) Chrome ──

    [Fact]
    public void Bar_UsesOverlayChromeRecipe()
    {
        var cd = Editor("abc");
        cd.ShowFindBar();

        var style = cd.FindBarForTest!.CurrentBoxStyle;

        Assert.Equal(ThemeManager.Current.SurfaceOverlay, style.Background);
        Assert.Equal(ThemeManager.Current.Border, style.BorderColor);
        Assert.Equal(1f, style.BorderWidth);
        Assert.Equal(ThemeManager.Current.RadiusMd, style.Radius.TopLeft);
        Assert.True(style.Shadows.Length > 0); // Raise2
    }

    [Fact]
    public void Bar_PinnedTopRight_InsideContentRect_WithSpacingSmInset()
    {
        var cd = Editor("abc");
        cd.ShowFindBar();
        cd.TickFrameForTest(10_000f); // settle the entrance slide so Y sits at its rest position
        cd.LayoutForTest();

        var rect = cd.FindBarRectForTest;
        // content rect = (BorderW, BorderW, Width-2*BorderW, Height-2*BorderW).
        Assert.Equal(1 + ThemeManager.Current.SpacingSm, rect.Y);
        Assert.Equal(1 + 598 - rect.Width - ThemeManager.Current.SpacingSm, rect.X);
    }

    [Fact]
    public void FindRow_UsesCellSmHeight()
    {
        var cd = Editor("abc");
        cd.ShowFindBar();

        Assert.Equal(ThemeManager.Current.CellSm, cd.FindBarForTest!.FindInput.Height);
    }

    // ── (c) Live typing + toggles ──

    [Fact]
    public void TypingInFindInput_LiveDrivesFind()
    {
        var cd = Editor("foo bar foo");
        cd.ShowFindBar();

        cd.FindBarForTest!.FindInput.SimulateTypedTextForTest("foo");

        Assert.Equal(2, cd.MatchCount);
    }

    [Fact]
    public void CaseToggle_ReRunsSearch_CaseSensitive()
    {
        var cd = Editor("Foo foo FOO");
        cd.ShowFindBar();
        var bar = cd.FindBarForTest!;
        bar.FindInput.SimulateTypedTextForTest("foo");
        Assert.Equal(3, cd.MatchCount);

        bar.CaseToggleForTest.ClickForTest();

        Assert.True(bar.CaseToggleForTest.Checked);
        Assert.Equal(1, cd.MatchCount);
    }

    [Fact]
    public void WordToggle_ReRunsSearch_WholeWord()
    {
        var cd = Editor("foo foobar foo");
        cd.ShowFindBar();
        var bar = cd.FindBarForTest!;
        bar.FindInput.SimulateTypedTextForTest("foo");
        Assert.Equal(3, cd.MatchCount);

        bar.WordToggleForTest.ClickForTest();

        Assert.Equal(2, cd.MatchCount); // excludes "foo" inside "foobar"
    }

    [Fact]
    public void RegexToggle_ReRunsSearch_AsPattern()
    {
        var cd = Editor("a1 b2 c3");
        cd.ShowFindBar();
        var bar = cd.FindBarForTest!;
        bar.FindInput.SimulateTypedTextForTest("[a-z][0-9]");
        Assert.Equal(0, cd.MatchCount); // literal text, no match yet

        bar.RegexToggleForTest.ClickForTest();

        Assert.Equal(3, cd.MatchCount);
    }

    [Fact]
    public void CheckedToggle_UsesPrimary14PercentFill_AndPrimaryIcon()
    {
        var cd = Editor("abc");
        cd.ShowFindBar();
        var toggle = cd.FindBarForTest!.CaseToggleForTest;

        toggle.ClickForTest();

        Assert.Equal(ThemeManager.Current.SelectionFill, toggle.CurrentBoxStyle.Background); // Primary @14%
    }

    // ── (d) Counter ──

    [Fact]
    public void Counter_TracksCurrentMatchIndex()
    {
        var cd = Editor("foo bar foo baz foo");
        cd.ShowFindBar();
        var bar = cd.FindBarForTest!;

        bar.FindInput.SimulateTypedTextForTest("foo");
        Assert.Equal("1 of 3", bar.CounterForTest.Text);

        cd.FindNext();
        Assert.Equal("2 of 3", bar.CounterForTest.Text);
    }

    [Fact]
    public void Counter_ZeroMatches_ReadsNoResults_Muted_NoDestructiveInput()
    {
        var cd = Editor("abc");
        cd.ShowFindBar();
        var bar = cd.FindBarForTest!;

        bar.FindInput.SimulateTypedTextForTest("zzz");

        Assert.Equal("No results", bar.CounterForTest.Text);
        Assert.Equal(ThemeColor.Muted, bar.CounterForTest.TextColor);
        Assert.False(bar.FindInput.HasError); // "the input never turns destructive — no match is not an error"
    }

    // ── (e) prev/next, Enter/Shift+Enter, F3/Shift+F3 ──

    [Fact]
    public void PrevNextButtons_StepMatches_ViaRealMouseDispatch()
    {
        var cd = Editor("x x x");
        cd.ShowFindBar();
        var bar = cd.FindBarForTest!;
        bar.FindInput.SimulateTypedTextForTest("x");
        cd.LayoutForTest();
        Assert.Equal(0, cd.CurrentMatchIndex);

        Click(cd, bar.NextButtonForTest);
        Assert.Equal(1, cd.CurrentMatchIndex);

        Click(cd, bar.PrevButtonForTest);
        Assert.Equal(0, cd.CurrentMatchIndex);
    }

    [Fact]
    public void Enter_StepsNext_ShiftEnter_StepsPrevious()
    {
        var cd = Editor("x x x");
        cd.ShowFindBar();
        var bar = cd.FindBarForTest!;
        bar.FindInput.SimulateTypedTextForTest("x");
        Assert.Equal(0, cd.CurrentMatchIndex);

        bar.SubmitFind(backward: false); // Enter
        Assert.Equal(1, cd.CurrentMatchIndex);

        bar.SubmitFind(backward: true); // Shift+Enter
        Assert.Equal(0, cd.CurrentMatchIndex);
    }

    [Fact]
    public void F3_FromInsideTheBar_StepsMatches_ViaTheRealKeyInterceptor()
    {
        var cd = Editor("x x x");
        cd.ShowFindBar();
        var bar = cd.FindBarForTest!;
        bar.FindInput.SimulateTypedTextForTest("x");
        Assert.Equal(0, cd.CurrentMatchIndex);

        // The REAL wiring: TextBox.KeyInterceptor is what the native EDIT's WM_KEYDOWN branch calls for
        // F3 (TextBox.cs's 9-key allowlist); invoking it directly exercises that wiring without a live EDIT.
        Assert.NotNull(bar.FindInput.KeyInterceptor);
        Assert.True(bar.FindInput.KeyInterceptor!(VirtualKeys.F3));
        Assert.Equal(1, cd.CurrentMatchIndex);
    }

    // ── (f) Ctrl+H / Replace / ReplaceAll / readonly gate ──

    [Fact]
    public void CtrlH_ExpandsReplaceRow()
    {
        var cd = Editor("abc");

        cd.HandleKey(CtrlH, ctrl: true, shift: false);

        Assert.True(cd.IsFindBarVisible);
        Assert.True(cd.FindBarForTest!.IsReplaceExpanded);
    }

    [Fact]
    public void ReplaceButton_CallsTheEngine_ViaRealMouseDispatch()
    {
        var cd = Editor("foo foo");
        cd.ShowReplaceBar();
        var bar = cd.FindBarForTest!;
        bar.FindInput.SimulateTypedTextForTest("foo");
        bar.ReplaceInput.SimulateTypedTextForTest("bar");
        cd.LayoutForTest();

        Click(cd, bar.ReplaceOneButtonForTest);

        Assert.Equal("bar foo", cd.Code);
        Assert.Equal(1, cd.MatchCount);
    }

    [Fact]
    public void ReplaceAllButton_ReplacesEveryMatch_ViaRealMouseDispatch()
    {
        var cd = Editor("foo foo foo");
        cd.ShowReplaceBar();
        var bar = cd.FindBarForTest!;
        bar.FindInput.SimulateTypedTextForTest("foo");
        bar.ReplaceInput.SimulateTypedTextForTest("bar");
        cd.LayoutForTest();

        Click(cd, bar.ReplaceAllButtonForTest);

        Assert.Equal("bar bar bar", cd.Code);
        Assert.Equal(0, cd.MatchCount);
    }

    [Fact]
    public void ReadOnly_CtrlH_StaysInert()
    {
        var cd = Editor("abc", readOnly: true);

        cd.HandleKey(CtrlH, ctrl: true, shift: false);

        Assert.False(cd.IsFindBarVisible);
        Assert.Null(cd.FindBarForTest);
    }

    // ── (g) Esc + close-X, and the editor-innermost Esc order regression ──

    [Fact]
    public void Esc_FromFindInput_HidesBar_AndClearsSearch()
    {
        var cd = Editor("foo foo");
        cd.ShowFindBar();
        var bar = cd.FindBarForTest!;
        bar.FindInput.SimulateTypedTextForTest("foo");
        Assert.Equal(2, cd.MatchCount);

        // TextBox.HandleEscapeKey is the framework's own no-live-EDIT test seam for the VK_ESCAPE branch
        // of EditSubclassProc — a local Cancelled handler (wired in FindReplaceBar's constructor) wins.
        Assert.True(bar.FindInput.HandleEscapeKey());

        Assert.False(cd.IsFindBarVisible);
        Assert.Equal(0, cd.MatchCount);
    }

    [Fact]
    public void CloseButton_HidesBar_AndClearsSearch_ViaRealMouseDispatch()
    {
        var cd = Editor("foo foo");
        cd.ShowFindBar();
        var bar = cd.FindBarForTest!;
        bar.FindInput.SimulateTypedTextForTest("foo");
        cd.LayoutForTest();

        Click(cd, bar.CloseButtonForTest);

        Assert.False(cd.IsFindBarVisible);
        Assert.Equal(0, cd.MatchCount);
    }

    [Fact]
    public void Esc_EditorLevel_BarHideTakesThePlaceOfClearSearch_WhenBarVisible()
    {
        var cd = Editor("foo foo");
        cd.ShowFindBar();
        cd.Find("foo"); // engine call independent of the bar's own live-type wiring
        Assert.Equal(2, cd.MatchCount);

        Assert.True(cd.HandleKey(Esc, ctrl: false, shift: false));

        Assert.False(cd.IsFindBarVisible);
        Assert.Equal(0, cd.MatchCount);
    }

    [Fact]
    public void Esc_EditorLevel_WithoutBar_StillClearsSearch_UseBuiltInFindBarFalse()
    {
        var cd = Editor("foo foo");
        cd.UseBuiltInFindBar = false;
        cd.Find("foo");
        Assert.Equal(2, cd.MatchCount);

        Assert.True(cd.HandleKey(Esc, ctrl: false, shift: false));

        Assert.Equal(0, cd.MatchCount); // the pre-existing events-only Esc contract, unchanged
    }

    [Fact]
    public void Esc_EditorLevel_MultiCaretCollapsesFirst_BeforeBarCloses_InnermostOrderRegression()
    {
        var cd = Editor("aaa\nbbb\nccc");
        cd.ShowFindBar();
        cd.Find("a");
        cd.AddCaretBelow(); // multi-caret active

        Assert.True(cd.CaretCount > 1);
        Assert.True(cd.HandleKey(Esc, ctrl: false, shift: false));

        // Multi-caret collapse is innermost and must fire BEFORE the bar-hide branch — the bar and its
        // search stay exactly as they were; a second Esc is required to close the bar (unchanged order,
        // Input.cs's existing case sequence — this Esc only moved where ClearSearch used to sit).
        Assert.Equal(1, cd.CaretCount);
        Assert.True(cd.IsFindBarVisible);
        Assert.True(cd.MatchCount > 0);
    }

    // ── (h) Motion ──

    [Fact]
    public void Show_StartsSlidingFromAboveTheRestPosition()
    {
        var cd = Editor("abc");
        cd.ShowFindBar();
        cd.LayoutForTest(); // no frame tick yet — progress is still 0

        Assert.True(cd.FindBarRectForTest.Y < cd.FindBarRestRectForTest.Y);
    }

    [Fact]
    public void Show_SettlesAtRestPosition_AfterEnterDuration()
    {
        var cd = Editor("abc");
        cd.ShowFindBar();
        cd.TickFrameForTest(10_000f); // far longer than MotionOpenMs (180ms) — settles
        cd.LayoutForTest();

        Assert.Equal(cd.FindBarRestRectForTest, cd.FindBarRectForTest);
        Assert.False(cd.FindBarMotionAnimatingForTest);
    }

    [Fact]
    public void ReducedMotion_SnapsInsteadOfAnimating()
    {
        using var scope = new MotionSettingsScope(enabled: false); // ThemeTokens.MotionOpenMs clamps to 0
        var cd = Editor("abc");
        cd.ShowFindBar();
        cd.TickFrameForTest(1f); // a single, tiny tick is enough when durations clamp to 0
        cd.LayoutForTest();

        Assert.Equal(cd.FindBarRestRectForTest, cd.FindBarRectForTest);
    }

    // ── (i) Regression surface: editor metrics unchanged with the bar visible ──

    [Fact]
    public void EditorMeasureAndScrollMetrics_AreUnaffectedByTheFindBar()
    {
        string longCode = string.Join("\n", System.Linq.Enumerable.Range(0, 60).Select(i => $"line {i} of content"));
        var cd = Editor(longCode);
        cd.LayoutForTest();
        var measureBefore = cd.Measure(new Darkraise.Win32UI.Layout.Size(600, 400));
        int maxScrollBefore = cd.MaxScrollYForTest;
        Assert.True(maxScrollBefore > 0); // content genuinely overflows — the range assertion below is discriminating

        cd.ShowFindBar();
        cd.TickFrameForTest(10_000f); // settle at rest, where the bar overlaps the most content
        cd.LayoutForTest();

        Assert.Equal(measureBefore, cd.Measure(new Darkraise.Win32UI.Layout.Size(600, 400)));
        // The scroll RANGE (not just the offset) must be unchanged — this fails if the bar ever shrinks
        // the editor's viewport or otherwise leaks into its scroll metrics.
        Assert.Equal(maxScrollBefore, cd.MaxScrollYForTest);
        Assert.Equal(0, cd.ScrollYForTest);
    }

    // ── Caution 1: the arrange-clobber regression (a real arrange pass must not snap a mid-slide bar) ──

    [Fact]
    public void RealArrangePass_MidSlide_PreservesTheInFlightOffset_NotJustStandaloneAssertion()
    {
        var cd = Editor("abc");
        cd.ShowFindBar();
        cd.TickFrameForTest(60f); // partial entrance — somewhere between 0 and MotionOpenMs (180ms)
        cd.LayoutForTest();
        int midY = cd.FindBarRectForTest.Y;
        Assert.True(midY < cd.FindBarRestRectForTest.Y); // genuinely mid-flight, not already settled

        // Drive the REAL arrange path a second time (a resize) WITHOUT advancing the motion clock further —
        // this is exactly the naive-positioning failure mode: a second arrange must not reset Y to rest.
        cd.Width = 620;
        cd.LayoutForTest();

        Assert.True(cd.FindBarRectForTest.Y < cd.FindBarRestRectForTest.Y);
        Assert.Equal(midY, cd.FindBarRectForTest.Y); // same progress, same offset — arrange didn't clobber it
    }

    // ── Theme propagation (fix-round C-1): the persistent bar must resync on a live theme switch ──
    // The bar is a visual-node subtree with no Parent link back into the window's tree, so the host
    // window's RefreshThemeTree walk can never reach it through Children — CodeDisplay itself must
    // propagate. cd.OnThemeChanged() below simulates Window.RefreshThemeTree driving the live switch
    // (the established pattern — see ThemePropagationTests / TabControlSelectionTests).

    [Fact]
    public void ThemeSwitch_WithBarVisible_RefreshesBarChrome()
    {
        try
        {
            var cd = Editor("abc");
            cd.ShowFindBar();
            var darkBg = cd.FindBarForTest!.CurrentBoxStyle.Background;

            ThemeManager.SetTheme(AppTheme.Light);
            cd.OnThemeChanged();

            Assert.NotEqual(darkBg, cd.FindBarForTest.CurrentBoxStyle.Background);
            Assert.Equal(ThemeManager.Current.SurfaceOverlay, cd.FindBarForTest.CurrentBoxStyle.Background);
        }
        finally
        {
            ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);
        }
    }

    [Fact]
    public void ThemeSwitch_HiddenButPersistentBar_AlsoRefreshes()
    {
        // HideFindBar keeps the instance alive — reopening after a theme switch must not show stale chrome.
        try
        {
            var cd = Editor("abc");
            cd.ShowFindBar();
            var darkBg = cd.FindBarForTest!.CurrentBoxStyle.Background;
            cd.HideFindBar();

            ThemeManager.SetTheme(AppTheme.Light);
            cd.OnThemeChanged();

            Assert.NotEqual(darkBg, cd.FindBarForTest.CurrentBoxStyle.Background);
            Assert.Equal(ThemeManager.Current.SurfaceOverlay, cd.FindBarForTest.CurrentBoxStyle.Background);
        }
        finally
        {
            ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);
        }
    }

    // ── Density (fix-round C-4): row height must ride Tokens.CellSm, not a hardcoded 24 ──

    [Fact]
    public void DensitySwitch_WithBarVisible_ResizesRowsToTheNewCellSm()
    {
        try
        {
            var cd = Editor("abc");
            cd.ShowFindBar();
            var bar = cd.FindBarForTest!;
            Assert.Equal(ThemeManager.Current.CellSm, bar.FindInput.Height); // 24 at comfortable

            ThemeManager.SetDensity(Density.Spacious); // CellSm 24 → 28
            cd.OnThemeChanged();

            Assert.Equal(ThemeManager.Current.CellSm, bar.FindInput.Height);
            Assert.Equal(ThemeManager.Current.CellSm, bar.CloseButtonForTest.Height);
        }
        finally
        {
            ThemeManager.SetDensity(Density.Comfortable);
            ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);
        }
    }

    // ── Test-only utility ──

    [Fact]
    public void FindBar_IsNullUntilShown_NoOverheadWhenNeverOpened()
    {
        var cd = Editor("abc");
        cd.LayoutForTest();
        Assert.Null(cd.FindBarForTest);
    }

    // ── ShowFindBar(query) seeding overload (showcase stage 3) ──

    [Fact]
    public void ShowFindBarWithQuery_SeedsTheFieldAndRunsTheSearch()
    {
        var cd = Editor("the first session line\nends the completion Session here");

        cd.ShowFindBar("session");

        var bar = cd.FindBarForTest!;
        Assert.True(cd.IsFindBarVisible);
        Assert.Equal("session", bar.FindInput.Text);
        Assert.Equal("session", cd.SearchQuery);
        Assert.Equal(2, cd.MatchCount); // case-insensitive by default, like typing into the bar
        Assert.Same(bar.FindInput, bar.LastFocusRequestForTest);
    }

    [Fact]
    public void ShowFindBarWithQuery_SelectsTheFirstMatch_CounterReadsOneOfTwo()
    {
        // The search must run exactly once: a second Find with the caret sitting at the end of
        // match 1 would advance to match 2 and the counter would open at "2 of 2".
        var cd = Editor("session one\nsession two");

        cd.ShowFindBar("session");

        Assert.Equal(0, cd.CurrentMatchIndex);
        Assert.Equal("1 of 2", cd.FindBarForTest!.CounterForTest.Text);
    }

    [Fact]
    public void ShowFindBarWithQuery_ReplacesAnEarlierQuery()
    {
        var cd = Editor("alpha beta alpha");
        cd.ShowFindBar("alpha");
        cd.HideFindBar();

        cd.ShowFindBar("beta");

        Assert.Equal("beta", cd.FindBarForTest!.FindInput.Text);
        Assert.Equal(1, cd.MatchCount);
        Assert.Equal("1 of 1", cd.FindBarForTest.CounterForTest.Text);
    }

    [Fact]
    public void ShowFindBarWithQuery_OnAMaterializedEdit_RunsTheSearchExactlyOnce()
    {
        // F2 (stage 3 review): on a live native EDIT, setting the find field's Text raises
        // EN_CHANGE -> TextChanged -> RunSearch already, so SeedQuery must NOT also run the search or
        // the counter opens one match past the first. HWND-free the setter is silent, so opt the field
        // into the live-EDIT echo to exercise the path the three seeding tests above cannot reach.
        var cd = Editor("session one\nsession two");
        cd.ShowFindBar();
        var bar = cd.FindBarForTest!;
        bar.FindInput.EchoTextChangedOnSetForTest = true;

        cd.ShowFindBar("session");

        Assert.Equal(0, cd.CurrentMatchIndex); // exactly one search -> still parked on the first match
        Assert.Equal("1 of 2", bar.CounterForTest.Text);
    }

    // ── Click-to-focus routing (stage 3 live finding): the bar is not in the window's control
    // tree, so InputRouter's click focus lands on the editor; the bar's manual mouse dispatch
    // must redirect focus to the hit field or typing after a click goes into the document ──

    [Fact]
    public void ClickingTheFindField_RoutesInputRouterFocusToIt()
    {
        var window = new Window();
        var router = new Darkraise.Win32UI.Core.InputRouter(window);
        window.SetInputRouterForTest(router);

        var cd = Editor("abc");
        cd.OwnerWindow = window;
        cd.ShowFindBar();
        cd.TickFrameForTest(10_000f);
        cd.LayoutForTest();

        var bar = cd.FindBarForTest!;
        var (x, y) = CenterOf(cd, bar.FindInput);
        cd.RouteMouseDownForTest(x, y);
        cd.RouteMouseUpForTest(x, y);

        Assert.Same(bar.FindInput, router.FocusedControl);
    }

    [Fact]
    public void ClickingTheReplaceField_RoutesInputRouterFocusToIt()
    {
        var window = new Window();
        var router = new Darkraise.Win32UI.Core.InputRouter(window);
        window.SetInputRouterForTest(router);

        var cd = Editor("abc");
        cd.OwnerWindow = window;
        cd.ShowReplaceBar();
        cd.TickFrameForTest(10_000f);
        cd.LayoutForTest();

        var bar = cd.FindBarForTest!;
        var (x, y) = CenterOf(cd, bar.ReplaceInput);
        cd.RouteMouseDownForTest(x, y);
        cd.RouteMouseUpForTest(x, y);

        Assert.Same(bar.ReplaceInput, router.FocusedControl);
    }

    [Fact]
    public void ClickingTheAlreadyFocusedFindField_KeepsFocusOnIt_NotStolenToTheEditor()
    {
        // F1 (stage 3 review): the redirect must survive a REPEAT click on a field that already holds
        // focus. The existing click-focus tests drive OnMouseDown directly, bypassing
        // InputRouter.HandleMouseDown — so its post-OnMouseDown steal guard is never in their path.
        // Here the editor is a real hittable child and the click routes through the actual router: a
        // same-field click must not let the guard steal focus back to the editor (typing into the doc).
        var window = new Window { Width = 600, Height = 400 };
        var router = new Darkraise.Win32UI.Core.InputRouter(window);
        window.SetInputRouterForTest(router);

        var cd = Editor("abc");
        window.Add(cd);
        cd.IsVisualNode = true;
        cd.ArrangeOverride(new Darkraise.Win32UI.Layout.Rectangle(0, 0, 600, 400));
        cd.OwnerWindow = window;

        cd.ShowFindBar();
        cd.TickFrameForTest(10_000f);
        cd.LayoutForTest();

        var bar = cd.FindBarForTest!;
        var (x, y) = CenterOf(cd, bar.FindInput); // cd is arranged at the window origin, so cd-local == window coords

        // First click focuses the field (the different-field path the existing tests already cover).
        router.HandleMouseDown(MouseButton.Left, x, y);
        router.HandleMouseUp(MouseButton.Left, x, y);
        Assert.Same(bar.FindInput, router.FocusedControl);

        // Second click on the SAME already-focused field must keep focus on it.
        router.HandleMouseDown(MouseButton.Left, x, y);
        router.HandleMouseUp(MouseButton.Left, x, y);
        Assert.Same(bar.FindInput, router.FocusedControl);
    }
}
