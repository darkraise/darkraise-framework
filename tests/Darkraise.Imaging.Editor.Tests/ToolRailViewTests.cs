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
            Assert.False(
                seen.TryGetValue(icon, out var other),
                $"{id} and {other} both use {icon}"
            );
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
        Assert.Equal(
            ToolRailView.IconFor(ToolId.MarqueeEllipse),
            ToolRailView.IconOfSlotForTest(rail, group.Key)
        );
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

        Assert.Equal(
            ToolRailView.IconFor(ToolId.MarqueeRect),
            ToolRailView.IconOfSlotForTest(rail, group.Key)
        );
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
        var toggle = new QuickMaskToggle(
            () => port,
            () => new QuickMaskSettings(),
            () => false,
            _ => { }
        );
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
}
