using System.Collections.Immutable;
using System.Text.Json;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Documents.Commands;
using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Imaging.Editor.Input;
using Darkraise.Imaging.Editor.Testing.Fakes;
using Darkraise.Imaging.Primitives;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests;

public sealed class SlicesFeatureTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static Slice S(uint id, string name, int x, int y, int w, int h) => new(new SliceId(id), name, new RectI(x, y, w, h));

    [EditorFact]
    public async Task TheCanvasHasAnOverlayOnlyWithTheSlicesFlag()
    {
        await using (var with = new EditorTestHost(features: EditorFeatures.Slices))
            Assert.NotNull(with.AddWorkspace().Canvas.Slices);

        await using var without = new EditorTestHost(features: FeatureExpectations.Without(EditorFeatures.Slices));
        Assert.Null(without.AddWorkspace().Canvas.Slices);
    }

    [EditorFact]
    public async Task TheOverlayReadsTheActiveDocumentsSlices()
    {
        await using var h = new EditorTestHost(features: EditorFeatures.Slices);
        var workspace = h.AddWorkspace();
        var document = await h.OpenAsync(MinimalHostTests.Fixture());
        var overlay = workspace.Canvas.Slices!;
        Assert.Empty(overlay.Source());

        await document.Surface.Edit.ExecuteAsync(new AddSliceCommand(S(1, "a", 1, 1, 2, 2)), Ct);

        Assert.Equal("a", Assert.Single(overlay.Source()).Name);
    }

    [EditorFact]
    public async Task ViewSlicesTogglesTheOverlay_AndIsCheckedWhileItIsOn()
    {
        await using var h = new EditorTestHost(features: EditorFeatures.Slices);
        var workspace = h.AddWorkspace();
        var overlay = workspace.Canvas.Slices!;
        Assert.True(h.Settings.Current.View.SlicesVisible);
        Assert.True(workspace.IsChecked(CommandId.ToggleSlices));
        Assert.True(overlay.Visible());

        await workspace.Commands.InvokeAsync(CommandId.ToggleSlices);

        Assert.False(h.Settings.Current.View.SlicesVisible);
        Assert.False(workspace.IsChecked(CommandId.ToggleSlices));
        Assert.False(overlay.Visible());
    }

    [EditorFact]
    public void TheViewMenuHasASlicesRowRightAfterGrid_OnlyWithTheFlag()
    {
        static ImmutableArray<EditorMenuItem> View(EditorFeatures features) =>
            EditorMenus
                .Build(new EditorMenuSource(new CommandDispatcher(), _ => null, features, null, null))
                .Single(m => m.Text == "View")
                .Children;

        var with = View(EditorFeatures.All);
        var commands = with.Select(c => c.Command).ToList();
        int slices = commands.IndexOf(CommandId.ToggleSlices);
        Assert.Equal(commands.IndexOf(CommandId.ToggleGrid) + 1, slices);
        Assert.Equal("Slices", with[slices].Text);

        Assert.DoesNotContain(View(EditorFeatures.All & ~EditorFeatures.Slices), c => c.Command == CommandId.ToggleSlices);
    }

    [EditorFact]
    public void AnOldSettingsFileLoadsWithTheOverlayOn()
    {
        var old = JsonSerializer.Deserialize<ViewSettings>("""{"RulerUnits":"Pixels"}""")!;

        Assert.True(old.SlicesVisible);
    }

    [EditorFact]
    public async Task ThePaintedCanvasOutlinesTheDocumentsSlices()
    {
        await using var h = new EditorTestHost(features: EditorFeatures.Slices);
        var workspace = h.AddWorkspace();
        var document = await h.OpenAsync(MinimalHostTests.Fixture());
        await document.Surface.Edit.ExecuteAsync(new AddSliceCommand(S(1, "a", 0, 0, 2, 2)), Ct);

        var ctx = new RecordingDrawingContext();
        workspace.Canvas.PaintForegroundForTest(ctx, new Rectangle(0, 0, workspace.Canvas.Width, workspace.Canvas.Height));

        Assert.Contains(
            ctx.Outlines,
            o => o.Color.Equals(SliceOverlay.Palette(ThemeManager.Current).Border) && o.Thickness == 1f
        );
    }
}
