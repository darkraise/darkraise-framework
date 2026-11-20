using Darkraise.Imaging.Editor;
using Darkraise.Imaging.Editor.Input;
using Darkraise.Imaging.Editor.Panels;
using Darkraise.Imaging.Editor.Testing.Fakes;
using Darkraise.Imaging.Editor.Tests.Tools;
using Darkraise.Imaging.Editor.Tools;
using Darkraise.Imaging.Primitives;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests;

using Color = Darkraise.Win32UI.Graphics.Color;

[Collection("ThemeManager")]
public class ToolRailViewTests
{
    public ToolRailViewTests() => ThemeInitializer.Initialize();

    private static ToolManager NewManager()
    {
        var manager = new ToolManager(new CommandDispatcher(), ToolContextTests.EmptyContext());
        manager.Attach();
        return manager;
    }

    [Fact]
    public void EveryRailGroupGetsASlot()
    {
        var manager = NewManager();

        var rail = ToolRailView.Build(manager);

        Assert.Equal(manager.Rail.Count, rail.Slots.Count);
        foreach (var group in manager.Rail)
            Assert.True(rail.Slots.ContainsKey(group.Key), $"no slot for group '{group.Key}'");
    }

    [Fact]
    public void EveryToolHasItsOwnIcon()
    {
        var seen = new Dictionary<IconKind, ToolId>();
        foreach (var id in Enum.GetValues<ToolId>())
        {
            var icon = ToolRailView.IconFor(id);
            Assert.False(seen.TryGetValue(icon, out var other), $"{id} and {other} both use {icon}");
            seen[icon] = id;
        }
    }

    [Fact]
    public void TheBrushShowsTheBrushIcon()
    {
        Assert.Equal(IconKind.Brush, ToolRailView.IconFor(ToolId.Brush));
        Assert.Equal(IconKind.Eraser, ToolRailView.IconFor(ToolId.Eraser));
        Assert.Equal(IconKind.Pipette, ToolRailView.IconFor(ToolId.Eyedropper));
    }

    [Fact]
    public void TheHealingBrushHasItsOwnIconAndName()
    {
        Assert.Equal(IconKind.Pill, ToolRailView.IconFor(ToolId.HealingBrush));
        Assert.Equal("Healing Brush", ToolRailView.ToolNameFor(ToolId.HealingBrush));
    }

    [Fact]
    public void ClickingASlotSelectsThatGroup()
    {
        var manager = NewManager();
        var rail = ToolRailView.Build(manager);
        var brushGroup = manager.Rail.Single(g => g.Primary == ToolId.Brush);

        ToolRailView.ActivateSlotForTest(rail, brushGroup.Key);

        Assert.Equal(ToolId.Brush, manager.Active.Id);
    }

    [Fact]
    public void TheRailFollowsASelectionMadeElsewhere()
    {
        var manager = NewManager();
        var rail = ToolRailView.Build(manager);

        manager.Select(ToolId.Eraser);

        var eraserGroup = manager.Rail.Single(g => g.Variants.Contains(ToolId.Eraser));
        Assert.True(ToolRailView.IsHighlightedForTest(rail, eraserGroup.Key));
    }

    [Fact]
    public void TheSlotsIconAndTooltipFollowANonPrimaryVariantSelection()
    {
        var manager = NewManager();
        var rail = ToolRailView.Build(manager);
        var group = manager.Rail.Single(g => g.Variants.Contains(ToolId.MarqueeEllipse));

        manager.Select(ToolId.MarqueeEllipse);

        // Through v0.5 both were built once from group.Primary and never updated, so selecting the
        // ellipse moved the highlight while the slot went on showing a rectangle and naming the
        // rectangular marquee. Inert then, because Marquee and Lasso were placeholders; real now.
        Assert.Equal(ToolRailView.IconFor(ToolId.MarqueeEllipse), ToolRailView.IconOfSlotForTest(rail, group.Key));
        Assert.Equal("Elliptical Marquee (M)", EditorTooltips.For(rail.Tooltips[group.Key].Target!)!.PlainText);
    }

    [Fact]
    public void ASlotGoesBackToNamingItsPrimaryWhenThePrimaryIsChosenAgain()
    {
        var manager = NewManager();
        var rail = ToolRailView.Build(manager);
        var group = manager.Rail.Single(g => g.Variants.Contains(ToolId.MarqueeEllipse));

        manager.Select(ToolId.MarqueeEllipse);
        manager.Select(ToolId.MarqueeRect);

        Assert.Equal(ToolRailView.IconFor(ToolId.MarqueeRect), ToolRailView.IconOfSlotForTest(rail, group.Key));
        Assert.Equal("Rectangular Marquee (M)", EditorTooltips.For(rail.Tooltips[group.Key].Target!)!.PlainText);
    }

    [Fact]
    public void ASlotKeepsNamingItsVariantAfterTheGroupLosesTheActiveTool()
    {
        var manager = NewManager();
        var rail = ToolRailView.Build(manager);
        var group = manager.Rail.Single(g => g.Variants.Contains(ToolId.MarqueeEllipse));

        manager.Select(ToolId.MarqueeEllipse);
        manager.Select(ToolId.Brush);

        // Photoshop's behaviour: the slot remembers what it was last left on, which is also what the
        // group's own chord will select next time.
        Assert.False(ToolRailView.IsHighlightedForTest(rail, group.Key));
        Assert.Equal("Elliptical Marquee (M)", EditorTooltips.For(rail.Tooltips[group.Key].Target!)!.PlainText);
    }

    [Fact]
    public void TheRailFollowsANonPrimaryVariantSelection()
    {
        var manager = NewManager();
        var rail = ToolRailView.Build(manager);

        manager.Select(ToolId.MarqueeEllipse);

        var marqueeGroup = manager.Rail.Single(g => g.Variants.Contains(ToolId.MarqueeEllipse));
        Assert.NotEqual(ToolId.MarqueeEllipse, marqueeGroup.Primary);
        Assert.True(ToolRailView.IsHighlightedForTest(rail, marqueeGroup.Key));
    }

    [Fact]
    public void MultiWordToolsGetSpacedDisplayNames()
    {
        Assert.Equal("Rectangular Marquee", ToolRailView.ToolNameFor(ToolId.MarqueeRect));
        Assert.Equal("Elliptical Marquee", ToolRailView.ToolNameFor(ToolId.MarqueeEllipse));
        Assert.Equal("Polygon Lasso", ToolRailView.ToolNameFor(ToolId.PolygonLasso));
        Assert.Equal("Spot Healing", ToolRailView.ToolNameFor(ToolId.SpotHeal));
        Assert.Equal("Gradient", ToolRailView.ToolNameFor(ToolId.Gradient));
        Assert.Equal("Paint Bucket", ToolRailView.ToolNameFor(ToolId.PaintBucket));
    }

    [Fact]
    public void NoCompoundToolNameIsLeftAsItsRawEnumMember()
    {
        // A compound ToolId (an internal capital past index 0, e.g. "MarqueeRect") is exactly the
        // shape id.ToString() would silently pass through if ToolNameFor ever regressed to the
        // catch-all fallback — single-word ids (e.g. "Move") coincide with their display name by
        // construction, so they can't tell such a regression apart from the real mapping.
        foreach (var id in Enum.GetValues<ToolId>())
        {
            var raw = id.ToString();
            if (raw.Skip(1).Any(char.IsUpper))
                Assert.NotEqual(raw, ToolRailView.ToolNameFor(id));
        }
    }

    [Fact]
    public void QuickMaskIsNotARailGroup()
    {
        var manager = NewManager();

        Assert.DoesNotContain(manager.Rail, g => g.Command == CommandId.ToolQuickMask);
        Assert.Null(ToolRailView.Build(manager).QuickMaskButton);
    }

    private static (ToolRail Rail, FakeSelectionPort Port, QuickMaskToggle Toggle) RailWithToggle()
    {
        var port = new FakeSelectionPort();
        var toggle = new QuickMaskToggle(() => port, () => new QuickMaskSettings(), () => false, _ => { });
        return (ToolRailView.Build(NewManager(), toggle), port, toggle);
    }

    [Fact]
    public void TheQuickMaskToggle_FollowsTheMode()
    {
        var (rail, port, toggle) = RailWithToggle();
        Assert.NotNull(rail.QuickMaskButton);
        Assert.False(ToolRailView.IsQuickMaskHighlightedForTest(rail));

        port.IsQuickMask = true;
        toggle.NotifyChanged();
        Assert.True(ToolRailView.IsQuickMaskHighlightedForTest(rail));

        rail.Subscription.Dispose();
        port.IsQuickMask = false;
        toggle.NotifyChanged();
        Assert.True(ToolRailView.IsQuickMaskHighlightedForTest(rail));
    }

    [Fact]
    public void ClickingTheQuickMaskToggle_TogglesTheMode()
    {
        var (rail, port, _) = RailWithToggle();

        ToolRailView.ActivateQuickMaskForTest(rail);

        Assert.Equal(["EnterQuickMask"], port.Globals);
        Assert.True(ToolRailView.IsQuickMaskHighlightedForTest(rail));
    }

    [Fact]
    public void TheQuickMaskToggle_CarriesARichTooltipWithItsQChord()
    {
        var (rail, _, _) = RailWithToggle();

        Assert.Same(rail.QuickMaskButton, rail.Tooltips["Q"].Target);
        var tip = EditorTooltips.For(rail.QuickMaskButton!)!;
        Assert.Equal("Quick Mask", tip.Title);
        Assert.Equal("Q", tip.Chord);
        Assert.Equal(EditorTooltips.DescriptionFor(CommandId.ToolQuickMask), tip.Description);
        Assert.Equal("Quick Mask (Q)", tip.PlainText);
    }

    private static string Sequence(ToolRail rail)
    {
        var keyOf = rail.Slots.ToDictionary(p => p.Value, p => p.Key);
        return string.Concat(
            ToolRailView
                .ColumnForTest(rail)
                .Where(c => c.Visible)
                .Select(c =>
                    keyOf.TryGetValue(c, out var key) ? key
                    : rail.Separators.Contains(c) ? "|"
                    : "?"
                )
        );
    }

    private static (ToolManager Manager, ToolRail Rail, List<Popover> Opened) RailWithFlyouts()
    {
        var manager = NewManager();
        var opened = new List<Popover>();
        var rail = ToolRailView.Build(manager, null, opened.Add);
        return (manager, rail, opened);
    }

    [Fact]
    public void TheRailRunsInSevenGroups_SplitByHairlines()
    {
        var rail = ToolRailView.Build(NewManager());

        Assert.Equal("V|MLW|CK|BEG|JS|TU|IHZ", Sequence(rail));
        Assert.Equal(6, rail.Separators.Count);
    }

    [Fact]
    public void AReducedRail_DropsTheHairlinesOfEmptyGroups()
    {
        var manager = new ToolManager(
            new CommandDispatcher(),
            ToolContextTests.EmptyContext(),
            selection: new ToolSelection(EditorFeatures.Eraser)
        );
        manager.Attach();

        Assert.Equal("V|C|E|HZ", Sequence(ToolRailView.Build(manager)));
    }

    [Fact]
    public void TheHairlines_AreRailSeparatorWideInBorderSubtle()
    {
        var rail = ToolRailView.Build(NewManager());
        var ctx = new RecordingDrawingContext();

        ToolRailView.PaintSeparatorForTest(rail.Separators[0], ctx);

        var line = Assert.Single(ctx.Fills);
        Assert.Equal((float)EditorMetrics.RailSeparator, line.W);
        Assert.Equal(1f, line.H);
        Assert.Equal(ThemeManager.Current.BorderSubtle, line.Color);
    }

    [Fact]
    public void EverySlot_IsAToolSlotSquare()
    {
        var rail = ToolRailView.Build(NewManager());

        Assert.All(
            rail.Slots.Values,
            slot =>
            {
                Assert.Equal(EditorMetrics.ToolSlot, slot.Width);
                Assert.Equal(EditorMetrics.ToolSlot, slot.Height);
            }
        );
    }

    [Fact]
    public void TheActiveSlot_SitsOnSurface3_WithAForegroundGlyph()
    {
        var manager = NewManager();
        var rail = ToolRailView.Build(manager);

        manager.Select(ToolId.Brush);

        var brush = (Button)rail.Slots["B"];
        var move = (Button)rail.Slots["V"];
        Assert.Equal(ButtonVariant.Ghost, brush.Variant);
        Assert.Equal(ThemeManager.Current.Surface3, ToolRailView.SlotStyleForTest(rail, "B").Background);
        Assert.Equal(ThemeManager.Current.Foreground, brush.IconColor);
        Assert.Null(ToolRailView.SlotStyleForTest(rail, "V").Background);
        Assert.Null(move.IconColor);
    }

    [Fact]
    public void AnAccentBar_MarksTheActiveSlot_AtTheRailsLeftEdge()
    {
        var manager = NewManager();
        var rail = ToolRailView.Build(manager);
        manager.Select(ToolId.Eraser);
        var eraser = rail.Slots["E"];
        eraser.Y = 200;
        var ctx = new RecordingDrawingContext();

        ToolRailView.PaintColumnForegroundForTest(rail, ctx);

        var bar = Assert.Single(ctx.Fills, f => f.Color == ThemeManager.Current.Primary.Base);
        Assert.Equal(0f, bar.X);
        Assert.Equal((float)EditorMetrics.RailAccentBarWidth, bar.W);
        Assert.Equal((float)EditorMetrics.RailAccentBarLength, bar.H);
        Assert.Equal(eraser.Y + (eraser.Height - EditorMetrics.RailAccentBarLength) / 2f, bar.Y);
        Assert.Equal(208f, bar.Y);
    }

    [Fact]
    public void OnlySlotsWithVariants_CarryACornerMark()
    {
        var rail = ToolRailView.Build(NewManager());
        var subtle = ThemeManager.Current.ForegroundSubtle;

        var marquee = new RecordingDrawingContext();
        ToolRailView.PaintSlotForegroundForTest(rail, "M", marquee);
        var rows = marquee.Fills.Where(f => f.Color == subtle).ToList();
        Assert.Equal(EditorMetrics.VariantMark, rows.Count);
        Assert.Equal((float)EditorMetrics.VariantMark, rows.Max(r => r.W));
        Assert.All(rows, r => Assert.Equal(1f, r.H));

        var move = new RecordingDrawingContext();
        ToolRailView.PaintSlotForegroundForTest(rail, "V", move);
        Assert.DoesNotContain(move.Fills, f => f.Color == subtle);
    }

    [Fact]
    public void EverySlot_CarriesACornerMark_ExactlyWhenItsGroupHasVariants()
    {
        var manager = NewManager();
        var rail = ToolRailView.Build(manager);
        var subtle = ThemeManager.Current.ForegroundSubtle;

        foreach (var group in manager.Rail)
        {
            var ctx = new RecordingDrawingContext();
            ToolRailView.PaintSlotForegroundForTest(rail, group.Key, ctx);
            int markRows = ctx.Fills.Count(f => f.Color == subtle);
            Assert.Equal((group.Key, group.Variants.Length > 1 ? EditorMetrics.VariantMark : 0), (group.Key, markRows));
        }
    }

    [Fact]
    public void RetouchSlotsAndQuickMask_PaintTheImagingGlyphs()
    {
        var manager = NewManager();
        var port = new FakeSelectionPort();
        var toggle = new QuickMaskToggle(() => port, () => new QuickMaskSettings(), () => false, _ => { });
        var rail = ToolRailView.Build(manager, toggle);

        Assert.Same(EditorGlyphs.CloneStamp, ((Button)rail.Slots["S"]).CustomIcon);
        Assert.Same(EditorGlyphs.Healing, ((Button)rail.Slots["J"]).CustomIcon);
        Assert.Same(EditorGlyphs.QuickMask, ((Button)rail.QuickMaskButton!).CustomIcon);
        Assert.Null(((Button)rail.Slots["V"]).CustomIcon);
        Assert.Equal(IconKind.Stamp, ToolRailView.IconOfSlotForTest(rail, "S"));

        manager.Select(ToolId.HealingBrush);
        Assert.Same(EditorGlyphs.Healing, ((Button)rail.Slots["J"]).CustomIcon);
        Assert.Equal(IconKind.Pill, ToolRailView.IconOfSlotForTest(rail, "J"));
    }

    [Fact]
    public void FlyoutRows_PaintTheSameGlyphsAsTheirSlots()
    {
        var (_, rail, opened) = RailWithFlyouts();

        ToolRailView.RightClickSlotForTest(rail, "J");
        Assert.Same(EditorGlyphs.Healing, ToolRailView.FlyoutGlyphForTest(opened[0], ToolId.SpotHeal));
        Assert.Same(EditorGlyphs.Healing, ToolRailView.FlyoutGlyphForTest(opened[0], ToolId.HealingBrush));

        ToolRailView.RightClickSlotForTest(rail, "M");
        Assert.Null(ToolRailView.FlyoutGlyphForTest(opened[1], ToolId.MarqueeEllipse));
    }

    [Fact]
    public void RightClickingASlotWithVariants_OpensItsFlyoutBesideTheSlot()
    {
        var (_, rail, opened) = RailWithFlyouts();

        ToolRailView.RightClickSlotForTest(rail, "M");

        var flyout = Assert.Single(opened);
        Assert.Same(rail.Slots["M"], flyout.Target);
        Assert.Equal(PopoverPlacement.RightStart, flyout.Placement);
        (ToolId, string, string)[] expected =
        [
            (ToolId.MarqueeRect, "Rectangular Marquee", "M"),
            (ToolId.MarqueeRoundedRect, "Rounded Rectangle Marquee", "M"),
            (ToolId.MarqueeEllipse, "Elliptical Marquee", "M"),
        ];
        Assert.Equal(expected, ToolRailView.FlyoutRowsForTest(flyout));
    }

    [Fact]
    public void ARightReleaseOutsideASlot_OpensNoFlyout()
    {
        var (_, rail, opened) = RailWithFlyouts();

        ToolRailView.RightReleaseSlotOutsideForTest(rail, "M");

        Assert.Empty(opened);

        // Positive control: the outside release left the slot able to open its flyout.
        ToolRailView.RightClickSlotForTest(rail, "M");

        Assert.Same(rail.Slots["M"], Assert.Single(opened).Target);
    }

    [Fact]
    public void TheFlyout_MarksOnlyTheSlotsCurrentVariant()
    {
        var (manager, rail, opened) = RailWithFlyouts();
        manager.Select(ToolId.MarqueeEllipse);

        ToolRailView.RightClickSlotForTest(rail, "M");

        Assert.Equal([ToolId.MarqueeEllipse], ToolRailView.FlyoutCurrentRowsForTest(Assert.Single(opened)));
    }

    [Fact]
    public void TheFlyout_MarksTheCurrentVariantWhileAnotherGroupIsActive()
    {
        var (manager, rail, opened) = RailWithFlyouts();
        manager.Select(ToolId.MarqueeEllipse);
        manager.Select(ToolId.Brush);

        ToolRailView.RightClickSlotForTest(rail, "M");

        Assert.Equal([ToolId.MarqueeEllipse], ToolRailView.FlyoutCurrentRowsForTest(Assert.Single(opened)));
    }

    [Theory]
    [InlineData(ToolId.MarqueeRect)]
    [InlineData(ToolId.MarqueeRoundedRect)]
    [InlineData(ToolId.MarqueeEllipse)]
    public void AFlyoutRow_SpacesItsGlyphNameAndChord(ToolId tool)
    {
        var (_, rail, opened) = RailWithFlyouts();

        ToolRailView.RightClickSlotForTest(rail, "M");

        var gaps = ToolRailView.FlyoutRowGapsForTest(Assert.Single(opened), tool);
        Assert.Equal(gaps.Small, gaps.GlyphToName);
        Assert.True(gaps.NameToChord >= gaps.Large, $"{gaps.NameToChord} px between the name and its chord");
    }

    [Fact]
    public void ASlotWithOneTool_OpensNoFlyout()
    {
        var (_, rail, opened) = RailWithFlyouts();

        ToolRailView.RightClickSlotForTest(rail, "V");
        ToolRailView.PressSlotForTest(rail, "V");
        ToolRailView.AdvancePressClockForTest(rail, "V", ToolRailView.LongPressMs + 1);

        Assert.Empty(opened);
    }

    [Fact]
    public void HoldingASlot_OpensTheFlyoutAt400ms_AndTheReleaseSelectsNothing()
    {
        Assert.Equal(400f, ToolRailView.LongPressMs);
        var (manager, rail, opened) = RailWithFlyouts();

        ToolRailView.PressSlotForTest(rail, "L");
        ToolRailView.AdvancePressClockForTest(rail, "L", ToolRailView.LongPressMs - 1);
        Assert.Empty(opened);

        ToolRailView.AdvancePressClockForTest(rail, "L", 1);
        Assert.Single(opened);

        ToolRailView.ReleaseSlotForTest(rail, "L");
        Assert.Equal(ToolId.Move, manager.Active.Id);
    }

    [Fact]
    public void ALongPressReleasedOffTheSlot_LeavesTheNextKeyboardActivationAlone()
    {
        var (manager, rail, opened) = RailWithFlyouts();

        ToolRailView.PressSlotForTest(rail, "L");
        ToolRailView.AdvancePressClockForTest(rail, "L", ToolRailView.LongPressMs);
        Assert.Single(opened);
        ToolRailView.ReleaseSlotOutsideForTest(rail, "L");

        ToolRailView.ActivateSlotForTest(rail, "L");

        Assert.Equal(ToolId.Lasso, manager.Active.Id);
    }

    [Fact]
    public void AShortPress_StillSelectsTheGroup()
    {
        var (manager, rail, opened) = RailWithFlyouts();

        ToolRailView.PressSlotForTest(rail, "L");
        ToolRailView.AdvancePressClockForTest(rail, "L", 100);
        ToolRailView.ReleaseSlotForTest(rail, "L");

        Assert.Empty(opened);
        Assert.Equal(ToolId.Lasso, manager.Active.Id);
    }

    [Fact]
    public void PickingAFlyoutRow_MakesItTheSlotsTool()
    {
        var (manager, rail, opened) = RailWithFlyouts();
        ToolRailView.RightClickSlotForTest(rail, "L");

        ToolRailView.PickFlyoutRowForTest(opened[0], ToolId.PolygonLasso);

        Assert.Equal(ToolId.PolygonLasso, manager.Active.Id);
        Assert.Equal(ToolRailView.IconFor(ToolId.PolygonLasso), ToolRailView.IconOfSlotForTest(rail, "L"));
        Assert.Equal("Polygon Lasso (L)", EditorTooltips.For(rail.Tooltips["L"].Target!)!.PlainText);
        Assert.True(ToolRailView.IsHighlightedForTest(rail, "L"));
    }

    [Fact]
    public void TheFlyoutTakesItsInsetsFromTheDensityItOpensUnder()
    {
        var (_, rail, opened) = RailWithFlyouts();
        var density = ThemeManager.Density;
        try
        {
            ThemeManager.SetDensity(Density.Spacious);

            ToolRailView.RightClickSlotForTest(rail, "L");

            Assert.Equal(new Padding(ThemeManager.Current.SpacingXs), Assert.Single(opened).ContentInsets);
        }
        finally
        {
            ThemeManager.SetDensity(density);
        }
    }

    private static (
        ToolManager Manager,
        ToolRail Rail,
        ToolColorState Colors,
        List<CommandId> Invoked,
        List<ColorWell> Opened
    ) RailWithFoot(bool picker = true)
    {
        var manager = NewManager();
        var colors = new ToolColorState();
        var invoked = new List<CommandId>();
        var opened = new List<ColorWell>();
        var rail = ToolRailView.Build(manager, null, new ToolRailOptions(colors, invoked.Add, picker ? opened.Add : null));
        return (manager, rail, colors, invoked, opened);
    }

    private static Control ChipsOf(ToolRail rail) => ((Panel)rail.Foot!).Children.Single(c => c.GetType().Name == "ColorChips");

    [Fact]
    public void ARailShorterThanItsTools_KeepsTheToolsAboveTheFoot_InAScrollingRegion()
    {
        var (_, rail, _, _, _) = RailWithFoot();
        var root = (ContainerControl)rail.Root;
        root.Layout!.Arrange(root.Children, new Rectangle(0, 0, ToolRailView.RailWidthPx, 300), root.Padding);

        var foot = rail.Foot!;
        Assert.Equal(300, foot.Y + foot.Height);
        Control region = ToolRailView.ColumnForTest(rail)[0].Parent!;
        while (!ReferenceEquals(region.Parent, root))
            region = region.Parent!;
        Assert.True(region.Y + region.Height <= foot.Y, $"tools end at {region.Y + region.Height}, foot starts at {foot.Y}");
        Assert.IsType<ScrollViewer>(region);
    }

    [Fact]
    public void TheFoot_StartsWithAHairline_SoAToolCutOffAboveItReadsAsScrolled()
    {
        var (_, rail, _, _, _) = RailWithFoot();

        var first = ((Panel)rail.Foot!).Children[0];
        var ctx = new RecordingDrawingContext();
        ToolRailView.PaintSeparatorForTest(first, ctx);

        var line = Assert.Single(ctx.Fills);
        Assert.Equal(1, line.H);
        Assert.Equal(ThemeManager.Current.BorderSubtle, line.Color);
    }

    [Fact]
    public void AnUnscrolledRail_DrawsNoHeadHairline()
    {
        var (_, rail, _, _, _) = RailWithFoot();
        var ctx = new RecordingDrawingContext();

        ToolRailView.PaintRootForegroundForTest(rail, ctx);

        Assert.Empty(ctx.Fills);
    }

    [Theory]
    [InlineData(0, 30, 0, 100, 0)]
    [InlineData(80, 110, 0, 100, 10)]
    [InlineData(200, 230, 0, 100, 130)]
    [InlineData(20, 50, 40, 100, 20)]
    [InlineData(60, 90, 40, 100, 40)]
    public void TheActiveSlot_IsRevealedByTheSmallestScroll(int top, int bottom, int scrollY, int view, int expected) =>
        Assert.Equal(expected, ToolRailView.RevealOffset(top, bottom, scrollY, view));

    [Fact]
    public void WithoutColoursOrQuickMask_TheRailHasNoFoot() => Assert.Null(ToolRailView.Build(NewManager()).Foot);

    [Fact]
    public void TheChips_PaintTheBackgroundThenTheForeground_AtChipSize()
    {
        var (_, rail, colors, _, _) = RailWithFoot();
        colors.Foreground = new ColorRgba(200, 30, 40, 255);
        colors.Background = new ColorRgba(10, 120, 220, 255);
        var ctx = new RecordingDrawingContext();

        ToolRailView.PaintChipsForTest(rail, ctx);

        int offset = EditorMetrics.IconButton - EditorMetrics.ChipSize;
        int size = EditorMetrics.ChipSize;
        Assert.Equal(2, ctx.Fills.Count);
        Assert.Equal(new RecordingDrawingContext.Fill(offset, offset, size, size, new Color(10, 120, 220, 255)), ctx.Fills[0]);
        Assert.Equal(new RecordingDrawingContext.Fill(0, 0, size, size, new Color(200, 30, 40, 255)), ctx.Fills[1]);
        var ink = ThemeManager.Current.Foreground;
        var inset = ThemeManager.Current.SurfaceBase;
        RecordingDrawingContext.Outline[] expected =
        [
            new(offset + 0.5f, offset + 0.5f, size - 1, size - 1, ink, 1f),
            new(offset + 1.5f, offset + 1.5f, size - 3, size - 3, inset, 1f),
            new(0.5f, 0.5f, size - 1, size - 1, ink, 1f),
            new(1.5f, 1.5f, size - 3, size - 3, inset, 1f),
        ];
        Assert.Equal(expected, ctx.Outlines);
    }

    [Fact]
    public void TheChipOverlap_GoesToTheForeground_AndTheEdgesArePinned()
    {
        var (_, rail, _, _, opened) = RailWithFoot();
        int o = EditorMetrics.IconButton - EditorMetrics.ChipSize;
        int s = EditorMetrics.ChipSize;

        ToolRailView.ClickChipForTest(rail, 0, s - 1);
        ToolRailView.ClickChipForTest(rail, s - 1, 0);
        ToolRailView.ClickChipForTest(rail, o, o);
        ToolRailView.ClickChipForTest(rail, s - 1, s - 1);
        ToolRailView.ClickChipForTest(rail, s, o);
        ToolRailView.ClickChipForTest(rail, o, s);
        ToolRailView.ClickChipForTest(rail, o - 1, s);

        Assert.Equal(
            [
                ColorWell.Foreground,
                ColorWell.Foreground,
                ColorWell.Foreground,
                ColorWell.Foreground,
                ColorWell.Background,
                ColorWell.Background,
            ],
            opened
        );
    }

    [Fact]
    public void ClickingAChip_OpensThePickerOnThatWell()
    {
        var (_, rail, _, _, opened) = RailWithFoot();

        ToolRailView.ClickChipForTest(rail, 2, 2);
        ToolRailView.ClickChipForTest(rail, EditorMetrics.IconButton - 2, EditorMetrics.IconButton - 2);

        Assert.Equal([ColorWell.Foreground, ColorWell.Background], opened);
    }

    [Fact]
    public void WithoutAPicker_TheChipsStillShow_AndSwapAndResetStillRun()
    {
        var (_, rail, _, invoked, _) = RailWithFoot(picker: false);
        var ctx = new RecordingDrawingContext();

        ToolRailView.PaintChipsForTest(rail, ctx);
        ToolRailView.ClickChipForTest(rail, 2, 2);
        ((Button)rail.Tooltips["X"].Target!).Command!.Execute(null);
        ((Button)rail.Tooltips["D"].Target!).Command!.Execute(null);

        Assert.Equal(2, ctx.Fills.Count);
        Assert.Equal(CursorType.Arrow, ChipsOf(rail).Cursor);
        Assert.Equal(CursorType.Hand, ChipsOf(RailWithFoot().Rail).Cursor);
        Assert.Equal([CommandId.SwapColors, CommandId.ResetColors], invoked);
    }

    [Fact]
    public void TheSwapAndResetButtons_AreSmallSquares()
    {
        var (_, rail, _, _, _) = RailWithFoot();

        foreach (var key in new[] { "X", "D" })
        {
            var button = (Button)rail.Tooltips[key].Target!;
            Assert.Equal(EditorMetrics.SmallIconButton, button.Width);
            Assert.Equal(EditorMetrics.SmallIconButton, button.Height);
            Assert.Equal((float)EditorMetrics.SmallGlyph, button.IconSize);
            Assert.True(string.IsNullOrEmpty(button.Text));
        }
    }

    [Fact]
    public void QuickMask_EndsTheFoot_AndLeavesTheSlotColumn()
    {
        var port = new FakeSelectionPort();
        var toggle = new QuickMaskToggle(() => port, () => new QuickMaskSettings(), () => false, _ => { });

        var rail = ToolRailView.Build(NewManager(), toggle, new ToolRailOptions(new ToolColorState()));

        var foot = Assert.IsAssignableFrom<Panel>(rail.Foot);
        Assert.Same(rail.QuickMaskButton, foot.Children[^1]);
        Assert.Same(EditorGlyphs.QuickMask, ((Button)rail.QuickMaskButton!).CustomIcon);
        Assert.DoesNotContain(rail.QuickMaskButton!, ToolRailView.ColumnForTest(rail));
    }

    [Fact]
    public void TheDevelopView_ShowsOnlyCropHandAndZoom_WithOneHairline()
    {
        var (_, rail, _, _, _) = RailWithFoot();

        rail.SetDevelopView(true);
        Assert.Equal("C|HZ", Sequence(rail));
        Assert.False(rail.Foot!.Visible);

        rail.SetDevelopView(false);
        Assert.Equal("V|MLW|CK|BEG|JS|TU|IHZ", Sequence(rail));
        Assert.True(rail.Foot.Visible);
    }

    [Fact]
    public void InTheDevelopView_TheCropSlotRunsDevelopCrop_AndHandStillSelects()
    {
        var (manager, rail, _, invoked, _) = RailWithFoot();
        rail.SetDevelopView(true);

        ToolRailView.ActivateSlotForTest(rail, "Z");
        ToolRailView.ActivateSlotForTest(rail, "C");
        Assert.Equal([CommandId.ToggleDevelopCrop], invoked);
        Assert.Equal(ToolId.Zoom, manager.Active.Id);

        ToolRailView.ActivateSlotForTest(rail, "H");
        Assert.Equal(ToolId.Hand, manager.Active.Id);
    }

    [Fact]
    public void EnteringTheDevelopView_SwapsAHiddenToolForHand_AndLeavingItRestoresTheEditTool()
    {
        var (manager, rail, _, _, _) = RailWithFoot();
        manager.Select(ToolId.MarqueeRect);

        rail.SetDevelopView(true);
        Assert.Equal(ToolId.Hand, manager.Active.Id);

        ToolRailView.ActivateSlotForTest(rail, "Z");
        rail.SetDevelopView(false);
        Assert.Equal(ToolId.MarqueeRect, manager.Active.Id);
    }

    [Fact]
    public void EnteringTheDevelopView_KeepsAToolItShows()
    {
        var (manager, rail, _, _, _) = RailWithFoot();
        manager.Select(ToolId.Zoom);

        rail.SetDevelopView(true);
        Assert.Equal(ToolId.Zoom, manager.Active.Id);

        rail.SetDevelopView(false);
        Assert.Equal(ToolId.Zoom, manager.Active.Id);
    }

    [Fact]
    public void InTheDevelopView_SelectingAHiddenTool_SwapsItForHand_AndLeavingRestoresIt()
    {
        var (manager, rail, _, _, _) = RailWithFoot();
        rail.SetDevelopView(true);

        // A host can select any tool through the manager, as the Surfaces demo does before each capture state.
        manager.Select(ToolId.Move);
        Assert.Equal(ToolId.Hand, manager.Active.Id);

        rail.SetDevelopView(false);
        Assert.Equal(ToolId.Move, manager.Active.Id);
    }
}
