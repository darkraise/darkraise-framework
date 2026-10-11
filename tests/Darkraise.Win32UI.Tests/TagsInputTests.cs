namespace Darkraise.Win32UI.Tests;

using System.Linq;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using Xunit;

/// <summary>
/// Phase 7.4 (TI-3, §M #11) TagsInput rebuild acceptance tests — the spec's (a)-(k) matrix
/// (docs/superpowers/specs/2026-07-13-tagsinput-rebuild-design.md). Greenfield: the prior stub had zero
/// tests. HWND-free throughout via the TextBox seam (KeyInterceptor/PasteInterceptor/SimulateTypedTextForTest)
/// and TagChip's own test seams.
/// </summary>
[Collection("ThemeManager")]
public class TagsInputTests
{
    public TagsInputTests() => ThemeManager.Initialize();

    private static Window WireWindow()
    {
        var window = new Window { Width = 400, Height = 400 };
        window.SetFrameSchedulerForTest(new FrameScheduler(window));
        return window;
    }

    // ── (j) Source-compat: Tags/TagsChanged/AddTag/View.TagsInput() unchanged; RemoveTag added ──

    [Fact]
    public void SourceCompat_PublicSurfaceUnchanged_PlusRemoveTag()
    {
        var t = new TagsInput();
        System.Collections.Generic.IReadOnlyList<string> tags = t.Tags; // Tags : IReadOnlyList<string>
        Assert.Empty(tags);

        System.Collections.Generic.IReadOnlyList<string>? fired = null;
        t.TagsChanged += l => fired = l;

        t.AddTag("design");
        Assert.Equal(["design"], t.Tags);
        Assert.Equal(["design"], fired);

        t.RemoveTag("design");
        Assert.Empty(t.Tags);
        Assert.Empty(fired!);

        Assert.IsType<TagsInput>(Darkraise.Win32UI.Builder.View.TagsInput());
    }

    // ── (a) Commit matrix ──

    [Fact]
    public void Enter_CommitsTrimmedNonEmpty()
    {
        var t = new TagsInput();
        t.GhostForTest.Text = "  design  ";
        t.GhostForTest.RaiseSubmittedForTest();

        Assert.Equal(["design"], t.Tags);
        Assert.Equal("", t.GhostForTest.Text);
    }

    [Fact]
    public void Enter_WhitespaceOnly_CommitsNothing()
    {
        var t = new TagsInput();
        t.GhostForTest.Text = "   ";
        t.GhostForTest.RaiseSubmittedForTest();

        Assert.Empty(t.Tags);
    }

    [Fact]
    public void TypedComma_CommitsCompletedSegment_LeavesRemainderInGhost()
    {
        var t = new TagsInput();
        t.GhostForTest.SimulateTypedTextForTest("a,b");

        Assert.Equal(["a"], t.Tags);
        Assert.Equal("b", t.GhostForTest.Text);
    }

    [Fact]
    public void TypedMultipleCommas_CommitsEachOnce_DropsWhitespaceOnlySegments()
    {
        var t = new TagsInput();
        t.GhostForTest.SimulateTypedTextForTest("a,,b,");

        Assert.Equal(["a", "b"], t.Tags);
        Assert.Equal("", t.GhostForTest.Text);
    }

    // ── (b) Paste interceptor ──

    [Fact]
    public void Paste_CommaList_CreatesAllChips_SwallowsAndClearsGhost()
    {
        var t = new TagsInput();
        bool consumed = t.SimulatePasteForTest("a, b, c");

        Assert.True(consumed);
        Assert.Equal(["a", "b", "c"], t.Tags);
        Assert.Equal("", t.GhostForTest.Text);
    }

    [Fact]
    public void Paste_CommaLess_ReturnsFalse_NativeInsertion()
    {
        var t = new TagsInput();
        bool consumed = t.SimulatePasteForTest("hello");

        Assert.False(consumed);
        Assert.Empty(t.Tags);
    }

    [Fact]
    public void PasteInterceptor_NullOnPlainTextBox()
    {
        Assert.Null(new TextBox().PasteInterceptor);
    }

    // ── (c) Duplicate: silent reject + pulse on the existing chip; Tags unchanged ──

    [Fact]
    public void Duplicate_RejectedSilently_TagsUnchanged()
    {
        var t = new TagsInput();
        t.AddTag("design");
        t.AddTag("design");

        Assert.Equal(["design"], t.Tags);
        Assert.Single(t.ChipsForTest);
    }

    [Fact]
    public void Duplicate_PulsesExistingChip()
    {
        var t = new TagsInput();
        t.AddTag("design");
        var chip = t.ChipsForTest[0];

        t.AddTag("design");

        Assert.True(chip.IsPulsingForTest);
    }

    [Fact]
    public void Duplicate_OfInvalidChipText_PulsesExistingInvalidChip_NoStacking()
    {
        var t = new TagsInput { TagValidator = s => s != "bad" };
        t.AddTag("bad");
        var invalidChip = t.ChipsForTest[0];

        t.AddTag("bad"); // re-entering the rejected value must not stack a second invalid chip

        Assert.Single(t.ChipsForTest);
        Assert.Same(invalidChip, t.ChipsForTest[0]);
        Assert.True(invalidChip.IsPulsingForTest);
        Assert.Empty(t.Tags);
    }

    // ── (d) Validator: failing value kept visible as invalid chip; HasError; removal clears ──

    [Fact]
    public void Validator_RejectedValue_KeptAsInvalidChip_ExcludedFromTags_SetsHasError()
    {
        var t = new TagsInput { TagValidator = s => s != "bad" };

        t.AddTag("bad");

        Assert.Empty(t.Tags);
        Assert.Single(t.ChipsForTest);
        Assert.True(t.ChipsForTest[0].IsInvalid);
        Assert.True(t.HasError);
        Assert.Equal(ThemeManager.Current.Destructive.Base, t.CurrentBoxStyle.BorderColor);
    }

    [Fact]
    public void Validator_RemovingInvalidChip_ClearsDerivedError()
    {
        var t = new TagsInput { TagValidator = s => s != "bad" };
        t.AddTag("bad");
        var chip = t.ChipsForTest[0];

        chip.RequestRemoveForTest();

        Assert.False(t.HasError);
        Assert.Empty(t.ChipsForTest);
    }

    [Fact]
    public void Validator_AcceptedValue_CommitsNormally()
    {
        var t = new TagsInput { TagValidator = s => s != "bad" };
        t.AddTag("good");

        Assert.Equal(["good"], t.Tags);
        Assert.False(t.ChipsForTest[0].IsInvalid);
        Assert.False(t.HasError);
    }

    [Fact]
    public void Validator_Throwing_TreatedAsInvalid_FailClosed_NoEscape()
    {
        // The typed-comma commit path runs inside the EDIT subclass proc frame — a throwing consumer
        // validator must be contained (fail-closed to an invalid chip), never escape toward native code.
        var t = new TagsInput { TagValidator = _ => throw new InvalidOperationException("consumer bug") };

        t.GhostForTest.SimulateTypedTextForTest("boom,");

        Assert.Empty(t.Tags);
        Assert.Single(t.ChipsForTest);
        Assert.True(t.ChipsForTest[0].IsInvalid);
        Assert.True(t.HasError);
    }

    // ── (e) Keyboard matrix ──

    [Fact]
    public void Backspace_OnEmptyGhost_SelectsLastChip_ThenDeletesOnSecondPress()
    {
        var t = new TagsInput();
        t.AddTag("a");
        t.AddTag("b");

        bool consumed1 = t.SimulateKeyForTest(VirtualKeys.Back);
        Assert.True(consumed1);
        Assert.Equal(1, t.SelectedChipIndexForTest); // "b"

        bool consumed2 = t.SimulateKeyForTest(VirtualKeys.Back);
        Assert.True(consumed2);
        Assert.Equal(["a"], t.Tags);
    }

    [Fact]
    public void Backspace_WithGhostText_IsNotIntercepted_NativeDeleteContinues()
    {
        var t = new TagsInput();
        t.AddTag("a");
        t.GhostForTest.Text = "typing";

        bool consumed = t.SimulateKeyForTest(VirtualKeys.Back);

        Assert.False(consumed); // EDIT-native behavior preserved (caret-mid-text Backspace)
    }

    [Fact]
    public void Left_AtCaretZero_SelectsLastChip()
    {
        var t = new TagsInput();
        t.AddTag("a");
        t.AddTag("b");
        t.GhostForTest.SelectionOverrideForTest = (0, 0);

        bool consumed = t.SimulateKeyForTest(VirtualKeys.Left);

        Assert.True(consumed);
        Assert.Equal(1, t.SelectedChipIndexForTest);
    }

    [Fact]
    public void Left_NotAtCaretZero_IsNotIntercepted()
    {
        var t = new TagsInput();
        t.AddTag("a");
        t.GhostForTest.SelectionOverrideForTest = (3, 3);

        bool consumed = t.SimulateKeyForTest(VirtualKeys.Left);

        Assert.False(consumed);
    }

    [Fact]
    public void Right_PastLastChip_ReturnsSelectionToGhost()
    {
        var t = new TagsInput();
        t.AddTag("a");
        t.GhostForTest.SelectionOverrideForTest = (0, 0);
        t.SimulateKeyForTest(VirtualKeys.Left); // select "a" (the only / last chip)
        Assert.Equal(0, t.SelectedChipIndexForTest);

        bool consumed = t.SimulateKeyForTest(VirtualKeys.Right);

        Assert.True(consumed);
        Assert.Equal(-1, t.SelectedChipIndexForTest);
    }

    [Fact]
    public void Delete_RemovesSelectedChip_MovesSelectionToNeighbor()
    {
        var t = new TagsInput();
        t.AddTag("a");
        t.AddTag("b");
        t.AddTag("c");
        t.GhostForTest.SelectionOverrideForTest = (0, 0);
        t.SimulateKeyForTest(VirtualKeys.Left); // selects "c" (index 2)
        t.SimulateKeyForTest(VirtualKeys.Left); // selects "b" (index 1)

        bool consumed = t.SimulateKeyForTest(VirtualKeys.Delete);

        Assert.True(consumed);
        Assert.Equal(["a", "c"], t.Tags);
        Assert.Equal(1, t.SelectedChipIndexForTest); // neighbor — now "c"
    }

    [Fact]
    public void Delete_OnlyChip_ReturnsSelectionToGhost()
    {
        var t = new TagsInput();
        t.AddTag("a");
        t.GhostForTest.SelectionOverrideForTest = (0, 0);
        t.SimulateKeyForTest(VirtualKeys.Left);

        t.SimulateKeyForTest(VirtualKeys.Delete);

        Assert.Empty(t.Tags);
        Assert.Equal(-1, t.SelectedChipIndexForTest);
    }

    [Fact]
    public void Typing_ClearsChipSelection()
    {
        var t = new TagsInput();
        t.AddTag("a");
        t.GhostForTest.SelectionOverrideForTest = (0, 0);
        t.SimulateKeyForTest(VirtualKeys.Left);
        Assert.Equal(0, t.SelectedChipIndexForTest);

        t.GhostForTest.SimulateTypedTextForTest("x");

        Assert.Equal(-1, t.SelectedChipIndexForTest);
    }

    // ── (f) Chip recipe render ops ──

    [Fact]
    public void Chip_Rest_IsSurface2_NoBorder()
    {
        var chip = new TagChip("a");
        Assert.Equal(ThemeManager.Current.Surface2, chip.CurrentBoxStyle.Background);
        Assert.Null(chip.CurrentBoxStyle.BorderColor);
    }

    [Fact]
    public void Chip_Hover_IsSurface3()
    {
        var chip = new TagChip("a") { IsHovered = true };
        Assert.Equal(ThemeManager.Current.Surface3, chip.CurrentBoxStyle.Background);
    }

    [Fact]
    public void Chip_Selected_UsesSelectionFillAndBorderFocusOutline()
    {
        var chip = new TagChip("a") { IsSelected = true };
        Assert.Equal(ThemeManager.Current.SelectionFill, chip.CurrentBoxStyle.Background);
        Assert.Equal(ThemeManager.Current.BorderFocus, chip.CurrentBoxStyle.BorderColor);
    }

    [Fact]
    public void Chip_Invalid_UsesDestructive14PercentFillAndBorder()
    {
        var chip = new TagChip("a") { IsInvalid = true };
        Assert.Equal(ThemeManager.Current.Destructive.Base.WithAlpha(36), chip.CurrentBoxStyle.Background);
        Assert.Equal(ThemeManager.Current.Destructive.Base, chip.CurrentBoxStyle.BorderColor);
    }

    [Fact]
    public void Chip_Invalid_Pulse_FlashesBorderHover_KeepsDestructiveFill()
    {
        // Re-committing a rejected value pulses the EXISTING invalid chip (TagsInput.CommitTag) —
        // the flash must be visible there too, or the rejected re-entry is silent. The invalid
        // identity stays in the fill + glyph; the transient pulse rides the border.
        var chip = new TagChip("a") { IsInvalid = true };
        chip.PulseDuplicate();

        Assert.Equal(ThemeManager.Current.BorderHover, chip.CurrentBoxStyle.BorderColor);
        Assert.Equal(ThemeManager.Current.Destructive.Base.WithAlpha(36), chip.CurrentBoxStyle.Background);
    }

    [Fact]
    public void Chip_Invalid_Selected_ShowsBorderFocusOutline_KeepsDestructiveFill()
    {
        // Backspace/Left/Right keyboard selection lands on invalid chips too (deleting them is the
        // keyboard path to clear the error) — the selection outline must survive the invalid
        // recipe (§10 color-alone rule: selection must never be invisible).
        var chip = new TagChip("a") { IsInvalid = true, IsSelected = true };

        Assert.Equal(ThemeManager.Current.BorderFocus, chip.CurrentBoxStyle.BorderColor);
        Assert.Equal(ThemeManager.Current.Destructive.Base.WithAlpha(36), chip.CurrentBoxStyle.Background);
    }

    [Fact]
    public void Chip_Invalid_PaintsCircleAlertGlyph()
    {
        var chip = new TagChip("a")
        {
            IsInvalid = true,
            Width = 80,
            Height = 24,
        };
        var ctx = new RecordingDrawingContext();
        chip.PaintContentForTest(ctx, new Rectangle(0, 0, 80, 24));

        Assert.True(ctx.Rects.Any(r => r.Op == "StrokePath")); // circle-alert + X glyphs are stroked paths
    }

    // Router-driven: calling chip.OnMouseDown/OnMouseUp directly (the old shape of this test) is a
    // false green — InputRouter.HandleMouseUp clears IsPressed BEFORE dispatching OnMouseUp, so a
    // fix gated on IsPressed inside OnMouseUp never observes that in real routing. Going through
    // InputRouter reproduces the actual press/release/click sequence the app dispatches.
    private static (TagChip Chip, InputRouter Router) WireRoutedChip()
    {
        var window = new Window { Width = 400, Height = 400 };
        var chip = new TagChip("a") { Width = 60, Height = 24 };
        window.Add(chip);
        chip.IsVisualNode = true;
        chip.ArrangeOverride(new Rectangle(0, 0, 60, 24));
        return (chip, new InputRouter(window));
    }

    [Fact]
    public void Chip_XZone_ClickRemoves()
    {
        var (chip, router) = WireRoutedChip();
        bool removed = false;
        chip.RemoveRequested += () => removed = true;

        int xZoneX = chip.Width - 4; // inside the right-region hit strip
        router.HandleMouseDown(MouseButton.Left, xZoneX, 12);
        router.HandleMouseUp(MouseButton.Left, xZoneX, 12);

        Assert.True(removed);
    }

    [Fact]
    public void Chip_BodyPressAndRelease_ThroughRouter_DoesNotRemove()
    {
        var (chip, router) = WireRoutedChip();
        bool removed = false;
        chip.RemoveRequested += () => removed = true;

        int bodyX = 2; // far left — the label area, not the X
        router.HandleMouseDown(MouseButton.Left, bodyX, 12);
        router.HandleMouseUp(MouseButton.Left, bodyX, 12);

        Assert.False(removed);
    }

    [Fact]
    public void Chip_ClickOutsideXZone_DoesNotRemove()
    {
        var chip = new TagChip("a") { Width = 60, Height = 24 };
        bool removed = false;
        chip.RemoveRequested += () => removed = true;

        chip.OnMouseDown(MouseButton.Left, 2, 12); // far left — the label area, not the X
        chip.OnMouseUp(MouseButton.Left, 2, 12);

        Assert.False(removed);
    }

    [Fact]
    public void Chip_Disabled_HidesX_AndXZoneNoLongerHitTests()
    {
        var chip = new TagChip("a")
        {
            Width = 60,
            Height = 24,
            Enabled = false,
        };
        bool removed = false;
        chip.RemoveRequested += () => removed = true;

        int xZoneX = chip.Width - 4;
        chip.OnMouseDown(MouseButton.Left, xZoneX, 12);
        chip.OnMouseUp(MouseButton.Left, xZoneX, 12);

        Assert.False(removed);
    }

    [Fact]
    public void Chip_LongLabel_CapsWidthAndTrims()
    {
        var longLabel = new string('m', 60);
        var chip = new TagChip(longLabel);
        var shortChip = new TagChip("a");

        var longSize = chip.MeasureOverride(new Size(int.MaxValue, int.MaxValue));
        var shortSize = shortChip.MeasureOverride(new Size(int.MaxValue, int.MaxValue));

        // The 60-char label must be capped well short of its full width, not measured verbatim.
        Assert.True(longSize.Width < shortSize.Width + 400);
        Assert.Equal(ThemeManager.Current.CellSm, longSize.Height);
    }

    // ── (g) Wrap: bounded width → row count grows; RequestHostLayout fires only on row delta ──

    [Fact]
    public void Wrap_BoundedWidth_HeightGrowsByWholeRows()
    {
        var t = new TagsInput { Width = 120 };
        int height1Row = t.MeasureOverride(new Size(120, int.MaxValue)).Height;

        for (int i = 0; i < 6; i++)
            t.AddTag($"tag{i}");

        int heightManyRows = t.MeasureOverride(new Size(120, int.MaxValue)).Height;
        Assert.True(heightManyRows > height1Row);

        // Whole-row growth: the increment is a multiple of one wrapped row (CellSm + VSpacing).
        int rowStep = ThemeManager.Current.CellSm + ThemeManager.Current.SpacingXs;
        Assert.Equal(0, (heightManyRows - height1Row) % rowStep);
    }

    // Mirrors TransitionThemeRelayoutCycleTests' RelayoutSpyHost idiom: a non-visual-node
    // ContainerControl ancestor is exactly what RequestHostLayout()'s parent-walk calls into.
    private sealed class RelayoutSpyHost : ContainerControl
    {
        public int PerformLayoutCallCount;

        public override void PerformLayout() => PerformLayoutCallCount++;
    }

    [Fact]
    public void Wrap_RequestHostLayout_DoesNotFireAgain_WhenStillOneRow()
    {
        var t = new TagsInput { Width = 1000 }; // wide enough that two short tags never wrap
        var host = new RelayoutSpyHost();
        host.Add(t);
        host.PerformLayoutCallCount = 0;

        t.AddTag("a"); // establishes the baseline height — at least one request
        int afterFirst = host.PerformLayoutCallCount;
        Assert.True(afterFirst >= 1);

        t.AddTag("b"); // still fits on the same row — no additional row, no extra request
        Assert.Equal(afterFirst, host.PerformLayoutCallCount);
    }

    [Fact]
    public void Wrap_RequestHostLayout_FiresAgain_WhenANewRowIsForced()
    {
        var t = new TagsInput { Width = 60 }; // narrower than a single chip — forces new rows
        var host = new RelayoutSpyHost();
        host.Add(t);
        host.PerformLayoutCallCount = 0;

        t.AddTag("alpha");
        int afterFirstRow = host.PerformLayoutCallCount;

        t.AddTag("beta");
        t.AddTag("gamma");

        Assert.True(host.PerformLayoutCallCount > afterFirstRow);
    }

    // ── (h) SingleRow ──

    [Fact]
    public void SingleRow_HeightIsFixedAtCell_RegardlessOfChipCount()
    {
        var t = new TagsInput { SingleRow = true, Width = 100 };
        int emptyHeight = t.MeasureOverride(new Size(100, int.MaxValue)).Height;

        for (int i = 0; i < 8; i++)
            t.AddTag($"tag{i}");

        int manyChipsHeight = t.MeasureOverride(new Size(100, int.MaxValue)).Height;

        Assert.Equal(ThemeManager.Current.Cell, emptyHeight);
        Assert.Equal(ThemeManager.Current.Cell, manyChipsHeight);
    }

    [Fact]
    public void SingleRow_GhostStaysLastChild_AfterManyChips()
    {
        var t = new TagsInput { SingleRow = true, Width = 100 };
        for (int i = 0; i < 5; i++)
            t.AddTag($"tag{i}");

        Assert.Same(t.GhostForTest, t.Children[^1]);
    }

    // ── (i) Motion: chip enter at 150/Pop, removal 90; reduced-motion snaps ──

    [Fact]
    public void Chip_EntersOverMotionStateMs_ViaEntranceEasing()
    {
        var window = WireWindow();
        var chip = new TagChip("a") { IsVisualNode = true, OwnerWindow = window };
        chip.ArrangeOverride(new Rectangle(0, 0, 60, 24));

        Assert.Equal(0f, chip.OpacityForTest);
        chip.TickForTest(75f); // half of 150ms
        Assert.InRange(chip.OpacityForTest, 0.01f, 0.99f);
        chip.TickForTest(75f);
        Assert.Equal(1f, chip.OpacityForTest);
        Assert.False(chip.IsAnimatingForTest);
    }

    [Fact]
    public void Chip_RemovalFadesOver90ms_ThenSettles()
    {
        var window = WireWindow();
        var chip = new TagChip("a") { IsVisualNode = true, OwnerWindow = window };
        chip.ArrangeOverride(new Rectangle(0, 0, 60, 24));
        chip.TickForTest(200f); // settle the enter first

        bool settled = false;
        chip.BeginExit(() => settled = true);
        Assert.False(settled);
        chip.TickForTest(90f); // MotionStateMs(150) * MotionExitFactor(0.6) = 90ms
        Assert.True(settled);
        Assert.Equal(0f, chip.OpacityForTest);
    }

    [Fact]
    public void Chip_ReducedMotion_EnterSnapsImmediately()
    {
        using var scope = new MotionSettingsScope(false);
        var window = WireWindow();
        var chip = new TagChip("a") { IsVisualNode = true, OwnerWindow = window };

        chip.ArrangeOverride(new Rectangle(0, 0, 60, 24));

        Assert.Equal(1f, chip.OpacityForTest);
        Assert.False(chip.IsAnimatingForTest);
    }

    [Fact]
    public void Chip_Headless_EnterSnapsImmediately_NoOwnerWindow()
    {
        var chip = new TagChip("a");
        Assert.Equal(1f, chip.OpacityForTest); // default Opacity, never entered a scheduler-driven fade
    }

    [Fact]
    public void Chip_DisposedMidEnter_UnregistersFromScheduler_NoDanglingTick()
    {
        // ContainerControl.DisposeTree clears OwnerWindow to null BEFORE calling Dispose(), so a naive
        // OnDisposing that re-derives the scheduler from OwnerWindow would leave a mid-animation chip's
        // registration dangling (the CheckBox._registeredScheduler precedent this mirrors).
        var window = WireWindow();
        var scheduler = window.FrameScheduler!;
        var chip = new TagChip("a") { IsVisualNode = true, OwnerWindow = window };
        chip.ArrangeOverride(new Rectangle(0, 0, 60, 24)); // starts the Pop enter — still mid-flight

        Assert.True(chip.IsAnimatingForTest);
        Assert.Equal(1, scheduler.ContinuousRegistrationCountForTest);

        chip.OwnerWindow = null; // mirrors DisposeTree's ordering
        chip.Dispose();

        Assert.Equal(0, scheduler.ContinuousRegistrationCountForTest);
    }

    // ── (k) Flat ghost: exactly ONE border painted (§M #11 regression pin) ──

    [Fact]
    public void FlatGhost_PaintsZeroBorder_OnlyTheOuterWellBorders()
    {
        var t = new TagsInput();

        Assert.True(t.GhostForTest.Flat);
        Assert.Equal(0f, t.GhostForTest.CurrentBoxStyle.BorderWidth);
        Assert.Null(t.GhostForTest.CurrentBoxStyle.Background);

        Assert.Equal(1f, t.CurrentBoxStyle.BorderWidth);
        Assert.NotNull(t.CurrentBoxStyle.BorderColor);
    }

    // ── Well recipe basics ──

    [Fact]
    public void Well_FillsSurfaceSunken_NotPageBackground()
    {
        var t = new TagsInput();
        Assert.Equal(ThemeManager.Current.SurfaceSunken, t.CurrentBoxStyle.Background);
    }

    [Fact]
    public void Well_FocusWithin_UsesBorderFocusToken_NotPrimaryBase()
    {
        // BorderFocus and Primary.Base are numerically identical today; this pins the SEMANTIC token so
        // the well stays contract-correct if they ever diverge. Chip selection is one of the two
        // focus-within triggers (decision 3) and the headless-reachable one.
        var t = new TagsInput();
        t.AddTag("a");
        t.GhostForTest.SelectionOverrideForTest = (0, 0);
        t.SimulateKeyForTest(VirtualKeys.Left); // selects the chip → focus-within

        Assert.Equal(ThemeManager.Current.BorderFocus, t.CurrentBoxStyle.BorderColor);
    }

    [Fact]
    public void Enabled_False_PropagatesToGhostAndChips()
    {
        var t = new TagsInput { Enabled = false };
        t.AddTag("a");
        t.ArrangeOverride(new Rectangle(0, 0, 200, 60));

        Assert.False(t.GhostForTest.Enabled);
        Assert.False(t.ChipsForTest[0].Enabled);
    }

    // ── §6/TI-6: the well halo is keyboard-only ──

    [Fact]
    public void WellHalo_KeyboardOnly()
    {
        var tk = ThemeManager.Current;
        var t = new TagsInput();

        t.GhostForTest.IsFocused = true; // the router sets this before OnGotFocus
        t.GhostForTest.OnGotFocus(); // pointer focus-within: border recolors, no ring
        Assert.Equal(tk.BorderFocus, t.CurrentBoxStyle.BorderColor);
        Assert.Null(t.CurrentBoxStyle.FocusRing);

        t.GhostForTest.IsFocusVisible = true;
        var ring = t.CurrentBoxStyle.FocusRing;
        Assert.NotNull(ring);
        Assert.Equal(tk.Primary.Base.WithAlpha((byte)(255 * ThemeTokens.FocusHaloAlpha)), ring!.Value.Color);
        Assert.Equal(ThemeTokens.FocusHaloWidth, ring.Value.Width);
    }
}
