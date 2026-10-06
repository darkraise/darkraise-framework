using Darkraise.Imaging.Editor.Panels;
using Darkraise.Imaging.Primitives;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Panels;

public sealed class ColorPanelViewModelTests
{
    [Fact]
    public void Defaults_AreBlackForegroundOnWhiteBackground()
    {
        var vm = new ColorPanelViewModel();

        Assert.Equal(new ColorRgba(0, 0, 0, 255), vm.Foreground.Rgba);
        Assert.Equal(new ColorRgba(255, 255, 255, 255), vm.Background.Rgba);
        Assert.Equal(ColorWell.Foreground, vm.ActiveWell);
        Assert.Same(vm.Foreground, vm.Active);
    }

    [Fact]
    public void Swap_ExchangesWells_AndPublishesOnce()
    {
        var vm = new ColorPanelViewModel();
        var published = new List<(ColorRgba Fore, ColorRgba Back)>();
        vm.ColorsChanged += (f, b) => published.Add((f, b));

        vm.Swap();

        Assert.Equal(new ColorRgba(255, 255, 255, 255), vm.Foreground.Rgba);
        Assert.Equal(new ColorRgba(0, 0, 0, 255), vm.Background.Rgba);
        Assert.Single(published);
        Assert.Equal(new ColorRgba(255, 255, 255, 255), published[0].Fore);
    }

    [Fact]
    public void SyncFrom_DoesNotEchoBackToTheToolRail()
    {
        var vm = new ColorPanelViewModel();
        int published = 0;
        vm.ColorsChanged += (_, _) => published++;

        vm.SyncFrom(new ColorRgba(10, 20, 30, 255), new ColorRgba(40, 50, 60, 255));

        Assert.Equal(0, published); // echoing here feeds the tool rail its own value back forever
        Assert.Equal(new ColorRgba(10, 20, 30, 255), vm.Foreground.Rgba);
        Assert.Equal(new ColorRgba(40, 50, 60, 255), vm.Background.Rgba);
    }

    [Fact]
    public void ApplySample_WritesTheActiveWell_AndPublishes()
    {
        var vm = new ColorPanelViewModel { ActiveWell = ColorWell.Background };
        var published = new List<(ColorRgba Fore, ColorRgba Back)>();
        vm.ColorsChanged += (f, b) => published.Add((f, b));

        vm.ApplySample(new ColorRgba(46, 138, 230, 255));

        Assert.Equal(new ColorRgba(46, 138, 230, 255), vm.Background.Rgba);
        Assert.Equal(new ColorRgba(0, 0, 0, 255), vm.Foreground.Rgba);
        Assert.Single(published);
        Assert.Equal(210.0, vm.Background.H, 3); // sampled colours land as HSV, not as an RGB override
    }

    [Fact]
    public void Recent_IsMostRecentFirst_Deduplicated_AndCapped()
    {
        var vm = new ColorPanelViewModel();

        for (int i = 0; i < ColorPanelViewModel.RecentCapacity + 2; i++)
        {
            vm.ApplySample(new ColorRgba((byte)(i + 1), 0, 0, 255));
            vm.CommitRecent();
        }
        vm.ApplySample(new ColorRgba(3, 0, 0, 255)); // already in the ring
        vm.CommitRecent();

        Assert.Equal(ColorPanelViewModel.RecentCapacity, vm.Recent.Count);
        Assert.Equal(new ColorRgba(3, 0, 0, 255), vm.Recent[0]); // re-picking promotes, never duplicates
        Assert.Equal(1, vm.Recent.Count(c => c.R == 3));
        Assert.DoesNotContain(new ColorRgba(1, 0, 0, 255), vm.Recent); // the oldest fell off the end
    }

    [Fact]
    public void Recent_RePickingAnEntryThatIsNotTheOldest_PromotesItWithoutDuplicating()
    {
        var vm = new ColorPanelViewModel();

        for (int i = 0; i < ColorPanelViewModel.RecentCapacity; i++)
        {
            vm.ApplySample(new ColorRgba((byte)(i + 1), 0, 0, 255));
            vm.CommitRecent();
        }

        // The ring is now 12..1 and exactly full. Re-picking the OLDEST entry cannot distinguish
        // deduplication from the capacity trim, because the trim evicts the stale copy anyway; this
        // fixture re-picks a mid-ring entry, where only an explicit remove keeps the count at one.
        vm.ApplySample(new ColorRgba(8, 0, 0, 255));
        vm.CommitRecent();

        Assert.Equal(ColorPanelViewModel.RecentCapacity, vm.Recent.Count);
        Assert.Equal(new ColorRgba(8, 0, 0, 255), vm.Recent[0]);
        Assert.Equal(1, vm.Recent.Count(c => c.R == 8));
        Assert.Contains(new ColorRgba(1, 0, 0, 255), vm.Recent); // the trim did not run
    }

    [Fact]
    public void ResetToDefaults_RestoresBlackOnWhite_AndPublishesOnce()
    {
        var vm = new ColorPanelViewModel();
        // SyncFrom rather than Swap, so the setup leans on the silent inbound path and the publish
        // count below can only come from ResetToDefaults itself.
        vm.SyncFrom(new ColorRgba(10, 20, 30, 40), new ColorRgba(50, 60, 70, 80));
        var published = new List<(ColorRgba Fore, ColorRgba Back)>();
        vm.ColorsChanged += (f, b) => published.Add((f, b));

        vm.ResetToDefaults();

        Assert.Equal(new ColorRgba(0, 0, 0, 255), vm.Foreground.Rgba);
        Assert.Equal(new ColorRgba(255, 255, 255, 255), vm.Background.Rgba);
        Assert.Single(published);
        Assert.Equal(new ColorRgba(0, 0, 0, 255), published[0].Fore);
        Assert.Equal(new ColorRgba(255, 255, 255, 255), published[0].Back);
    }

    [Fact]
    public void ActiveWell_RaisesForItselfAndForActive_AndOnlyWhenItChanges()
    {
        var vm = new ColorPanelViewModel();
        var raised = new List<string?>();
        vm.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        vm.ActiveWell = ColorWell.Background;

        // Active is a computed property with no backing field, so it reaches the UI only through this
        // second raise; without it the panel keeps editing the well the user just switched away from.
        Assert.Equal(new[] { "ActiveWell", "Active" }, raised);

        raised.Clear();
        vm.ActiveWell = ColorWell.Background;
        Assert.Empty(raised);
    }

    [Fact]
    public void CommitRecent_RaisesRecent()
    {
        var vm = new ColorPanelViewModel();
        vm.ApplySample(new ColorRgba(46, 138, 230, 255));
        var raised = new List<string?>();
        vm.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        vm.CommitRecent();

        Assert.Equal(new[] { "Recent" }, raised);
    }
}
