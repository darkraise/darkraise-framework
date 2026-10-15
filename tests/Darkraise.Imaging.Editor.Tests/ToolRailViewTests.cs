using Darkraise.Imaging.Editor;
using Darkraise.Imaging.Editor.Input;
using Darkraise.Imaging.Editor.Testing.Fakes;
using Darkraise.Imaging.Editor.Tests.Tools;
using Darkraise.Imaging.Editor.Tools;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Theming;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests;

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
        Assert.Equal("Elliptical Marquee (M)", rail.Tooltips[group.Key].Text);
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
        Assert.Equal("Rectangular Marquee (M)", rail.Tooltips[group.Key].Text);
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
        Assert.Equal("Elliptical Marquee (M)", rail.Tooltips[group.Key].Text);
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

        Assert.Equal("V|MLW|C|BEG|JS|TU|IHZ", Sequence(rail));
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
            (ToolId.MarqueeEllipse, "Elliptical Marquee", "M"),
        ];
        Assert.Equal(expected, ToolRailView.FlyoutRowsForTest(flyout));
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
        Assert.Equal("Polygon Lasso (L)", rail.Tooltips["L"].Text);
        Assert.True(ToolRailView.IsHighlightedForTest(rail, "L"));
    }
}
