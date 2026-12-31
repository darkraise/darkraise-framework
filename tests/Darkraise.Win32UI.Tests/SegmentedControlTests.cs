namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Builder;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class SegmentedControlTests
{
    public SegmentedControlTests() => ThemeManager.Initialize();

    private static SegmentedControl Elevated()
    {
        var seg = new SegmentedControl { Width = 300, Variant = SegmentedVariant.Elevated };
        seg.AddItem("Day");
        seg.AddItem("Week");
        seg.AddItem("Month");
        seg.SelectedIndex = 1;
        return seg;
    }

    private static RecordingDrawingContext Render(SegmentedControl seg, int w = 300, int h = 36)
    {
        seg.IsVisualNode = true;
        seg.ArrangeOverride(new Rectangle(0, 0, w, h));
        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(seg, ctx, w, h);
        return ctx;
    }

    [Fact]
    public void MeasureOverride_FitsTheSelectedSegmentsBoldLabel()
    {
        const string label = "High confidence (85% and above)";
        var control = new SegmentedControl();
        control.AddItem(label);

        int width = control.MeasureOverride(new Darkraise.Win32UI.Layout.Size(2000, 100)).Width;

        var tokens = Darkraise.Win32UI.Theming.ThemeManager.Current;
        float bold = Darkraise.Win32UI.Graphics.ThemeRenderer.MeasureText(label, tokens.FontSizeMd, tokens.FontWeightBold).Width;
        Assert.True(
            width >= bold + tokens.SpacingMd * 2,
            $"{width} px is less than the bold label and its padding ({bold} px + padding)"
        );
    }

    [Fact]
    public void Elevated_Track_UsesSurface1Background()
    {
        var ctx = Render(Elevated());
        Assert.Contains(ctx.Rects, r => r.Op == "FillRoundedRect" && r.Color == ThemeManager.Current.Surface1);
    }

    [Fact]
    public void Elevated_SelectedChip_FillsPrimaryBase()
    {
        var ctx = Render(Elevated());
        Assert.Contains(ctx.Rects, r => r.Op == "FillRoundedRect" && r.Color == ThemeManager.Current.Primary.Base);
    }

    [Fact]
    public void Elevated_SelectedChip_FloatsInsetWithinItsCell()
    {
        // The defining trait of the design: the accent chip floats with a small gap on every side
        // rather than filling the segment flush. 3 items across 300px → 100px cells; a 2px inset.
        var ctx = Render(Elevated(), 300, 36);
        var chip = ctx.Rects.First(r => r.Op == "FillRoundedRect" && r.Color == ThemeManager.Current.Primary.Base);
        Assert.True(chip.Y >= 2, $"chip should have a top gap (Y={chip.Y})");
        Assert.True(chip.Y + chip.H <= 36 - 2, $"chip should have a bottom gap (bottom={chip.Y + chip.H})");
        Assert.True(chip.X >= 100 + 2, $"chip should be inset from the cell's left edge (X={chip.X})");
        Assert.True(chip.X + chip.W <= 200 - 2, $"chip should be inset from the cell's right edge (right={chip.X + chip.W})");
    }

    [Fact]
    public void Elevated_SelectedText_UsesPrimaryForeground()
    {
        var ctx = Render(Elevated());
        Assert.Equal(ThemeManager.Current.Primary.Foreground, ctx.Texts.Single(t => t.Text == "Week").Color);
    }

    [Fact]
    public void Elevated_UnselectedText_UsesMutedForeground()
    {
        var ctx = Render(Elevated());
        Assert.Equal(ThemeManager.Current.ForegroundMuted, ctx.Texts.First(t => t.Text == "Day").Color);
    }

    [Fact]
    public void Elevated_DrawsNoSeparators()
    {
        // Four items with the first selected would draw separators in the other variants; Elevated
        // must draw none (its selection is a floating chip, not an inline fill needing dividers).
        var seg = new SegmentedControl { Width = 400, Variant = SegmentedVariant.Elevated };
        seg.AddItem("A");
        seg.AddItem("B");
        seg.AddItem("C");
        seg.AddItem("D");
        seg.SelectedIndex = 0;
        var ctx = Render(seg, 400, 36);
        Assert.DoesNotContain(ctx.Rects, r => r.Op == "FillRectangle" && r.Color == ThemeManager.Current.Border);
    }

    private static SegmentedControl ElevatedOutline()
    {
        var seg = new SegmentedControl { Width = 300, Variant = SegmentedVariant.ElevatedOutline };
        seg.AddItem("Day");
        seg.AddItem("Week");
        seg.AddItem("Month");
        seg.SelectedIndex = 1;
        return seg;
    }

    [Fact]
    public void ElevatedOutline_Track_UsesSurface1Background()
    {
        var ctx = Render(ElevatedOutline());
        Assert.Contains(ctx.Rects, r => r.Op == "FillRoundedRect" && r.Color == ThemeManager.Current.Surface1);
    }

    [Fact]
    public void ElevatedOutline_SelectedChip_FillsSurface2WithContrastGuaranteedStroke()
    {
        // The stroke routes through ColorHelper.EnsureContrast (≥3:1 UI-boundary floor) rather than
        // painting Primary.Base directly — raw Primary.Base on Surface2 bottoms out ~2.12:1 on some
        // palette/accent/mode combinations. See ElevatedOutlineChipStroke_ClearsUiGlyphFloor_AgainstSurface2
        // below for the full matrix pin.
        var ctx = Render(ElevatedOutline());
        var t = ThemeManager.Current;
        var chip = Assert.Single(ctx.Rects, r => r.Op == "FillRoundedRectWithBorder");
        Assert.Equal(t.Surface2, chip.Color);
        Assert.Equal(ColorHelper.EnsureContrast(t.Primary.Base, t.Surface2, 3.0), chip.BorderColor);
    }

    [Fact]
    public void ElevatedOutline_SelectedChip_FloatsInsetWithinItsCell()
    {
        // Same floating-chip geometry as Elevated: 3 items across 300px -> 100px cells, 2px inset.
        var ctx = Render(ElevatedOutline(), 300, 36);
        var chip = ctx.Rects.Single(r => r.Op == "FillRoundedRectWithBorder");
        Assert.True(chip.Y >= 2, $"chip should have a top gap (Y={chip.Y})");
        Assert.True(chip.Y + chip.H <= 36 - 2, $"chip should have a bottom gap (bottom={chip.Y + chip.H})");
        Assert.True(chip.X >= 100 + 2, $"chip should be inset from the cell's left edge (X={chip.X})");
        Assert.True(chip.X + chip.W <= 200 - 2, $"chip should be inset from the cell's right edge (right={chip.X + chip.W})");
    }

    [Fact]
    public void ElevatedOutline_SelectedText_UsesContrastGuaranteedPrimaryBase()
    {
        var ctx = Render(ElevatedOutline());
        var t = ThemeManager.Current;
        var expected = ColorHelper.EnsureContrast(t.Primary.Base, t.Surface2, 4.5);
        Assert.Equal(expected, ctx.Texts.Single(x => x.Text == "Week").Color);
    }

    [Fact]
    public void ElevatedOutline_UnselectedText_UsesMutedForeground()
    {
        var ctx = Render(ElevatedOutline());
        Assert.Equal(ThemeManager.Current.ForegroundMuted, ctx.Texts.First(t => t.Text == "Day").Color);
    }

    [Fact]
    public void ElevatedOutline_DrawsNoSeparators()
    {
        var seg = new SegmentedControl { Width = 400, Variant = SegmentedVariant.ElevatedOutline };
        seg.AddItem("A");
        seg.AddItem("B");
        seg.AddItem("C");
        seg.AddItem("D");
        seg.SelectedIndex = 0;
        var ctx = Render(seg, 400, 36);
        Assert.DoesNotContain(ctx.Rects, r => r.Op == "FillRectangle" && r.Color == ThemeManager.Current.Border);
    }

    [Fact]
    public void Builder_ElevatedOutline_RoundTripsThroughVariantProperty()
    {
        // Belt-and-suspenders coverage alongside the dedicated ElevatedOutline() builder shortcut
        // below: the generic Variant property must keep working too.
        var seg = new SegmentedControlBuilder().Items("A", "B").Build();
        seg.Variant = SegmentedVariant.ElevatedOutline;
        Assert.Equal(SegmentedVariant.ElevatedOutline, seg.Variant);
    }

    [Fact]
    public void Builder_ElevatedOutline_SetsVariant()
    {
        var seg = new SegmentedControlBuilder().Items("A", "B").ElevatedOutline().Build();
        Assert.Equal(SegmentedVariant.ElevatedOutline, seg.Variant);
    }

    [Fact]
    public void Filled_DrawsSeparators()
    {
        // Guards that Elevated_DrawsNoSeparators is a real difference: Filled still draws dividers
        // between non-selected segments (here, between B|C and C|D with A selected).
        var seg = new SegmentedControl { Width = 400, Variant = SegmentedVariant.Filled };
        seg.AddItem("A");
        seg.AddItem("B");
        seg.AddItem("C");
        seg.AddItem("D");
        seg.SelectedIndex = 0;
        var ctx = Render(seg, 400, 36);
        Assert.Contains(ctx.Rects, r => r.Op == "FillRectangle" && r.Color == ThemeManager.Current.Border);
    }

    [Fact]
    public void Filled_UnselectedText_StaysFullForeground()
    {
        // Guards that Elevated's muted labels are variant-specific and don't leak into Filled.
        var seg = new SegmentedControl { Width = 300, Variant = SegmentedVariant.Filled };
        seg.AddItem("Day");
        seg.AddItem("Week");
        seg.AddItem("Month");
        seg.SelectedIndex = 1;
        var ctx = Render(seg);
        Assert.Equal(ThemeManager.Current.Foreground, ctx.Texts.First(t => t.Text == "Day").Color);
    }

    [Fact]
    public void Outlined_RingColors_Unchanged()
    {
        // Guards that the elevated rework left Outlined's accent border + Surface2 inner fill intact
        // (a middle selection uses the FillRectangle ring path).
        var seg = new SegmentedControl { Width = 300, Variant = SegmentedVariant.Outlined };
        seg.AddItem("Day");
        seg.AddItem("Week");
        seg.AddItem("Month");
        seg.SelectedIndex = 1;
        var ctx = Render(seg);
        Assert.Contains(ctx.Rects, r => r.Op == "FillRectangle" && r.Color == ThemeManager.Current.Primary.Base);
        Assert.Contains(ctx.Rects, r => r.Op == "FillRectangle" && r.Color == ThemeManager.Current.Surface2);
    }

    [Fact]
    public void Outlined_SelectedText_UsesContrastGuaranteedPrimaryBase()
    {
        // Same T-5.12 cleanup gap as ElevatedOutline: Outlined's selected label sits on the Surface2
        // inner ring fill, not the accent's own solid fill, so it needs the same floor guarantee.
        var seg = new SegmentedControl { Width = 300, Variant = SegmentedVariant.Outlined };
        seg.AddItem("Day");
        seg.AddItem("Week");
        seg.AddItem("Month");
        seg.SelectedIndex = 1;
        var ctx = Render(seg);
        var t = ThemeManager.Current;
        var expected = ColorHelper.EnsureContrast(t.Primary.Base, t.Surface2, 4.5);
        Assert.Equal(expected, ctx.Texts.Single(x => x.Text == "Week").Color);
    }

    // At the default theme (Dark/Default/Neutral), EnsureContrast is an identity for this pair, so
    // the test above would keep passing even if the guard were deleted. Dark/Neutral/Red is a
    // measured adjusting combination (raw Primary.Base vs Surface2 = 3.8965:1, under the 4.5:1
    // floor) that pins the paint actually ROUTES through EnsureContrast rather than painting
    // Primary.Base directly, mirroring ToggleSwitchTests.Outlined_On_Rest_UnderAdjustingCombination_RoutesThroughEnsureContrast.
    [Fact]
    public void Outlined_SelectedText_UnderAdjustingCombination_RoutesThroughEnsureContrast()
    {
        ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Red, SurfacePalette.Neutral);
        var seg = new SegmentedControl { Width = 300, Variant = SegmentedVariant.Outlined };
        seg.AddItem("Day");
        seg.AddItem("Week");
        seg.AddItem("Month");
        seg.SelectedIndex = 1;
        var ctx = Render(seg);
        var t = ThemeManager.Current;

        var painted = ctx.Texts.Single(x => x.Text == "Week").Color;
        Assert.NotEqual(t.Primary.Base, painted);
        Assert.Equal(ColorHelper.EnsureContrast(t.Primary.Base, t.Surface2, 4.5), painted);

        double ratio = ColorHelper.GetContrastRatio(ColorHelper.GetLuminance(painted), ColorHelper.GetLuminance(t.Surface2));
        Assert.True(ratio >= 4.5, $"painted Outlined selected label vs Surface2 = {ratio:F4}:1 < 4.5:1 floor");
    }

    [Fact]
    public void Builder_Elevated_SetsVariant()
    {
        var seg = new SegmentedControlBuilder().Items("A", "B").Elevated().Build();
        Assert.Equal(SegmentedVariant.Elevated, seg.Variant);
    }

    [Fact]
    public void Measure_CoversContent_NotClampedToAvailable()
    {
        var seg = new SegmentedControl();
        seg.AddItem("Comfortable");
        seg.AddItem("Spacious");
        seg.AddItem("Compact");
        // A container must report its full content width even when the parent offers far less; it
        // overflows rather than clipping its labels.
        var measured = seg.MeasureOverride(new Size(20, 200));
        Assert.True(measured.Width > 20, $"measured {measured.Width} must exceed the tiny available 20");
    }

    [Fact]
    public void Measure_WidthIsWidestSegmentTimesCount()
    {
        // Every segment is equal width, so min-content is the widest item's width times the count —
        // otherwise the widest label clips. Two configs with the same widest item measure equal.
        var mixed = new SegmentedControl();
        mixed.AddItem("A");
        mixed.AddItem("Comfortable");

        var uniform = new SegmentedControl();
        uniform.AddItem("Comfortable");
        uniform.AddItem("Comfortable");

        Assert.Equal(
            uniform.MeasureOverride(new Size(int.MaxValue, 200)).Width,
            mixed.MeasureOverride(new Size(int.MaxValue, 200)).Width
        );
    }

    [Fact]
    public void Measure_ScalesLinearlyWithItemCount()
    {
        var one = new SegmentedControl();
        one.AddItem("Comfortable");
        var three = new SegmentedControl();
        three.AddItem("Comfortable");
        three.AddItem("Comfortable");
        three.AddItem("Comfortable");

        int w1 = one.MeasureOverride(new Size(int.MaxValue, 200)).Width;
        int w3 = three.MeasureOverride(new Size(int.MaxValue, 200)).Width;
        Assert.Equal(w1 * 3, w3); // font-independent: same item, 3× the count
    }

    [Fact]
    public void Measure_IconAddsWidth()
    {
        var plain = new SegmentedControl();
        plain.AddItem("Light");
        var withIcon = new SegmentedControl();
        withIcon.AddItem("Light", IconKind.Sun);

        int plainW = plain.MeasureOverride(new Size(int.MaxValue, 200)).Width;
        int iconW = withIcon.MeasureOverride(new Size(int.MaxValue, 200)).Width;
        Assert.True(iconW > plainW, $"icon variant {iconW} must be wider than text-only {plainW}");
    }

    // ── T-5.12 cleanup: the ElevatedOutline floating-chip stroke and the Outlined/ElevatedOutline
    // selected label both paint an accent value on a Surface2 background instead of on the accent's
    // own solid fill, so neither is covered by the §3.4 on-color rule. Both now route through
    // ColorHelper.EnsureContrast — the stroke against design-system.md §10's ≥3:1 UI-boundary floor
    // (raw Primary.Base on Surface2 measured as low as ~2.12:1), the label against the ≥4.5:1 text
    // floor. Locked in here across every built-in palette x accent x mode combination, mirroring
    // ToggleSwitchTests.AllThemeCombinations / OutlinedAccentStroke_ClearsUiGlyphFloor_AgainstSurfaceSunken
    // so a future palette/accent edit cannot silently reopen the gap. ──

    public static TheoryData<AppTheme, SurfacePalette, AccentPreset> AllThemeCombinations()
    {
        var data = new TheoryData<AppTheme, SurfacePalette, AccentPreset>();
        foreach (var mode in new[] { AppTheme.Dark, AppTheme.Light })
        foreach (var palette in ContrastFloorTests.AllPalettes)
        foreach (var accent in ContrastFloorTests.AllAccents)
            data.Add(mode, palette, accent);
        return data;
    }

    [Theory]
    [MemberData(nameof(AllThemeCombinations))]
    public void ElevatedOutlineChipStroke_ClearsUiGlyphFloor_AgainstSurface2(
        AppTheme mode,
        SurfacePalette palette,
        AccentPreset accent
    )
    {
        ThemeManager.Initialize(mode, accent, palette);
        var t = ThemeManager.Current;
        var guaranteed = ColorHelper.EnsureContrast(t.Primary.Base, t.Surface2, 3.0);
        double ratio = ColorHelper.GetContrastRatio(ColorHelper.GetLuminance(guaranteed), ColorHelper.GetLuminance(t.Surface2));
        Assert.True(ratio >= 3.0, $"{mode}/{palette}/{accent}: chip stroke vs Surface2 = {ratio:F4}:1 < 3.0:1 floor");
    }

    [Theory]
    [MemberData(nameof(AllThemeCombinations))]
    public void OutlinedAndElevatedOutlineSelectedLabel_ClearsBodyTextFloor_AgainstSurface2(
        AppTheme mode,
        SurfacePalette palette,
        AccentPreset accent
    )
    {
        ThemeManager.Initialize(mode, accent, palette);
        var t = ThemeManager.Current;
        var guaranteed = ColorHelper.EnsureContrast(t.Primary.Base, t.Surface2, 4.5);
        double ratio = ColorHelper.GetContrastRatio(ColorHelper.GetLuminance(guaranteed), ColorHelper.GetLuminance(t.Surface2));
        Assert.True(ratio >= 4.5, $"{mode}/{palette}/{accent}: selected label vs Surface2 = {ratio:F4}:1 < 4.5:1 floor");
    }

    // ── Per-segment tooltips ──
    // Icon-only segments carry no visible label, so the tooltip IS the label. One tooltip instance
    // re-targeted per hover would cancel its own dwell (SidebarItem's rule), so the control keeps a
    // single tip anchored to itself and swaps only the text as the pointer crosses segments.

    private static SegmentedControl IconOnlyPair()
    {
        // A tooltip another test has just closed would make this one open at once, as a real window.
        Tooltip.ResetWarmChainForTest();
        var seg = new SegmentedControl { Width = 200 };
        seg.AddItem("", IconKind.LayoutGrid, "Grid view");
        seg.AddItem("", IconKind.LayoutList, "List view");
        seg.IsVisualNode = true;
        seg.ArrangeOverride(new Rectangle(0, 0, 200, 36));
        return seg;
    }

    [Fact]
    public void HoveringASegment_ShowsThatSegmentsTooltip()
    {
        var seg = IconOnlyPair();

        seg.OnMouseMove(50, 18); // first segment
        Assert.Equal("Grid view", seg.TooltipForTest?.Text);

        seg.OnMouseMove(150, 18); // second segment
        Assert.Equal("List view", seg.TooltipForTest?.Text);
    }

    [Fact]
    public void HoveringKeepsOneTooltipAnchoredToTheControl()
    {
        var seg = IconOnlyPair();

        seg.OnMouseMove(50, 18);
        var first = seg.TooltipForTest;
        seg.OnMouseMove(150, 18);

        Assert.Same(first, seg.TooltipForTest); // not rebuilt per segment
        Assert.Same(seg, seg.TooltipForTest!.Target); // and never re-targeted mid-hover
    }

    [Fact]
    public void LeavingTheControl_DetachesTheTooltip()
    {
        var seg = IconOnlyPair();
        seg.OnMouseMove(50, 18);

        seg.OnMouseLeave();

        Assert.Null(seg.TooltipForTest?.Target);
    }

    [Fact]
    public void SegmentsWithoutATooltip_ShowNone()
    {
        var seg = new SegmentedControl { Width = 200 };
        seg.AddItem("Day");
        seg.AddItem("Week");
        seg.IsVisualNode = true;
        seg.ArrangeOverride(new Rectangle(0, 0, 200, 36));

        seg.OnMouseMove(50, 18);

        Assert.Null(seg.TooltipForTest?.Target);
    }

    // ── Padding: segments paint inside the content box, and hover/press map within the same box ──

    private static SegmentedControl ThreeItems(Orientation orientation, Padding padding)
    {
        var seg = new SegmentedControl { Orientation = orientation, Padding = padding };
        seg.AddItem("A");
        seg.AddItem("B");
        seg.AddItem("C");
        return seg;
    }

    [Fact]
    public void Padding_Horizontal_PaintsAtTheContentOrigin_AndAPressOnBSelectsB()
    {
        var seg = ThreeItems(Orientation.Horizontal, new Padding(60, 4, 0, 4));
        var ctx = Render(seg, 300, 44); // content box (60, 4, 240, 36): 80px segments

        var b = Assert.Single(ctx.Texts, t => t.Text == "B");
        Assert.Equal(140f, b.X); // 60 + 1 * 80
        seg.OnMouseMove((int)b.X + 2, (int)(b.Y + b.H / 2f));
        seg.OnClick();

        Assert.Equal(1, seg.SelectedIndex);
    }

    [Fact]
    public void Padding_Vertical_PaintsAtTheContentOrigin_AndAPressOnBSelectsB()
    {
        var seg = ThreeItems(Orientation.Vertical, new Padding(4, 60, 4, 0));
        var ctx = Render(seg, 120, 300); // content box (4, 60, 112, 240): 80px segments

        var b = Assert.Single(ctx.Texts, t => t.Text == "B");
        Assert.Equal(140f, b.Y); // 60 + 1 * 80
        seg.OnMouseMove((int)(b.X + b.W / 2f), (int)b.Y + 2);
        seg.OnClick();

        Assert.Equal(1, seg.SelectedIndex);
    }

    [Theory]
    [InlineData(Orientation.Horizontal)]
    [InlineData(Orientation.Vertical)]
    public void Padding_MeasureGrowsByTheInsets(Orientation orientation)
    {
        var plain = ThreeItems(orientation, new Padding(0)).MeasureOverride(new Size(int.MaxValue, int.MaxValue));

        var padded = ThreeItems(orientation, new Padding(60, 4, 0, 5)).MeasureOverride(new Size(int.MaxValue, int.MaxValue));

        Assert.Equal(plain.Width + 60, padded.Width);
        Assert.Equal(plain.Height + 9, padded.Height);
    }

    [Theory]
    [InlineData(Orientation.Horizontal, 30, 22)] // the left padding, on the segment row
    [InlineData(Orientation.Horizontal, 150, 1)] // the top padding, above segment B
    [InlineData(Orientation.Vertical, 60, 30)] // the top padding, above segment A
    public void Padding_APressInThePadding_SelectsNothing(Orientation orientation, int x, int y)
    {
        bool vertical = orientation == Orientation.Vertical;
        var seg = ThreeItems(orientation, vertical ? new Padding(4, 60, 4, 0) : new Padding(60, 4, 0, 4));
        Render(seg, vertical ? 120 : 300, vertical ? 300 : 44);
        seg.SelectedIndex = 2;

        seg.OnMouseMove(x, y);
        seg.OnClick();

        Assert.Equal(2, seg.SelectedIndex);
    }

    [Fact]
    public void ThePixelsLeftOverByTheSegmentDivision_BelongToTheLastSegment()
    {
        var seg = ThreeItems(Orientation.Horizontal, new Padding(0));
        Render(seg, 301, 36); // three 100 px segments and one pixel left over at the right edge
        seg.SelectedIndex = 0;

        seg.OnMouseMove(300, 18);
        seg.OnClick();

        Assert.Equal(2, seg.SelectedIndex);
    }

    [Fact]
    public void PaddingAndABorder_APressAtThePaintedFirstSegmentsRightEnd_SelectsIt()
    {
        var seg = ThreeItems(Orientation.Horizontal, new Padding(60, 4, 0, 4));
        seg.BorderThickness = new BorderThickness(20f);
        var ctx = Render(seg, 300, 68); // content box (80, 24, 200, 20): 66 px segments
        seg.SelectedIndex = 2;

        var a = Assert.Single(ctx.Texts, t => t.Text == "A");
        Assert.Equal(80f, a.X);
        seg.OnMouseMove((int)(a.X + a.W) - 2, (int)(a.Y + a.H / 2f));
        seg.OnClick();

        Assert.Equal(0, seg.SelectedIndex);
    }
}
