using Darkraise.Imaging.Adjustments;
using Darkraise.Imaging.Editor.Panels;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests;

public sealed class EditorTestHostThreadingTests
{
    [Fact]
    public void BuildingTheHostOffTheUiThread_Throws_NamingBothAttributes()
    {
        var ex = Assert.Throws<InvalidOperationException>(() => new EditorTestHost());
        Assert.Contains("[EditorFact]", ex.Message);
        Assert.Contains("[EditorTheory]", ex.Message);
    }

    [EditorFact]
    public async Task APresetApply_DeliversEveryPanelUpdateOnTheTestThread()
    {
        var thread = Environment.CurrentManagedThreadId;
        var seen = new System.Collections.Concurrent.ConcurrentBag<int>();
        await using var h = new EditorTestHost();
        var workspace = h.AddWorkspace();
        var document = await h.OpenAsync(MinimalHostTests.Fixture());
        workspace.LayersModelForTest!.PropertyChanged += (_, _) => seen.Add(Environment.CurrentManagedThreadId);
        workspace.PropertiesModelForTest!.PropertyChanged += (_, _) => seen.Add(Environment.CurrentManagedThreadId);
        // The document's post delivers its dirty update from whichever thread committed the history change.
        document.PropertyChanged += (_, _) => seen.Add(Environment.CurrentManagedThreadId);

        await ApplyExposurePresetAsync(workspace);

        Assert.NotEmpty(seen);
        Assert.All(seen, t => Assert.Equal(thread, t));
        Assert.Equal(
            AdjustmentFormSpec.Fields(AdjustmentKind.Exposure).OfType<SliderField>().Count(),
            PropertiesPanelView.RowsForTest(workspace.Panels.PropertiesHost).Count
        );
    }

    [Fact]
    public async Task AHostTornDownAfterAPresetApply_DropsNoPosts()
    {
        var ui = new EditorUiThread("teardown", EditorUiThread.DefaultWatchdog);

        await ui.RunAsync(() => Body());
        await Task.Delay(200, TestContext.Current.CancellationToken);

        Assert.Equal(0, ui.Context.DroppedPosts);

        static async Task Body()
        {
            await using var h = new EditorTestHost();
            var workspace = h.AddWorkspace();
            await h.OpenAsync(MinimalHostTests.Fixture());
            await ApplyExposurePresetAsync(workspace);
        }
    }

    private static async Task ApplyExposurePresetAsync(ImageEditorWorkspace workspace)
    {
        var ct = TestContext.Current.CancellationToken;
        var host = workspace.Panels.AdjustmentsHost;
        AdjustmentsPanelView.TileForTest(host, AdjustmentKind.Exposure).RightClickForTest();
        var tiles = AdjustmentsPanelView.PresetTilesForTest(host);
        for (int i = 0; i < 500 && !tiles.All(t => t.HasPictureForTest); i++)
            await Task.Delay(10, ct);
        tiles[1].ClickForTest();
        await workspace.AdjustmentPresetApplyForTest.WaitAsync(TimeSpan.FromSeconds(5), ct);
    }
}
