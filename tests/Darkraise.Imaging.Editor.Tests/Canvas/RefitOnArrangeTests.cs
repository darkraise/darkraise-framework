using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Imaging.Editor.Testing.Fakes;
using Darkraise.Imaging.Primitives;
using Darkraise.Win32UI.Layout;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Canvas;

/// <summary>
/// The canvas refits a picture nobody has zoomed when its own width changes, and leaves a picture
/// somebody has zoomed or panned exactly where they put it. The right-hand panel region takes layout
/// space rather than overlaying, so opening it narrows the canvas — and the arrange below is the only
/// place that is observable from, which is also why every one of these drives
/// <see cref="CanvasControl.ArrangeOverride"/> directly.
/// </summary>
public sealed class RefitOnArrangeTests
{
    private static readonly SizeI Picture = new(4000, 3000);
    private static readonly SizeI OpenedAt = new(1200, 800);
    private static readonly SizeI Narrowed = new(900, 800);

    [Fact]
    public async Task ANeverZoomedPictureRefitsWhenTheCanvasNarrows()
    {
        using var canvas = NewCanvasShowing(pictureSize: Picture, canvasSize: OpenedAt);
        await using var workspace = canvas.Workspace!;
        var before = workspace.View.Scale;
        // The fixture has to discriminate. If the two widths fitted at the same ladder rung, a canvas
        // that never refits would satisfy the equality below without doing anything at all.
        Assert.NotEqual(ZoomLadder.Fit(Picture, OpenedAt), ZoomLadder.Fit(Picture, Narrowed));

        canvas.ArrangeOverride(new Rectangle(0, 0, Narrowed.Width, Narrowed.Height));

        Assert.NotEqual(before, workspace.View.Scale);
        Assert.Equal(ZoomLadder.Fit(Picture, Narrowed), workspace.View.Scale, 3);
    }

    [Fact]
    public async Task AZoomChosenByTheUserSurvivesTheCanvasNarrowing()
    {
        // This is the regression the refit is most likely to introduce, and it is silent: the picture
        // would simply snap back to fit every time a panel opened, undoing a zoom the user set
        // deliberately.
        using var canvas = NewCanvasShowing(pictureSize: Picture, canvasSize: OpenedAt);
        await using var workspace = canvas.Workspace!;
        canvas.ApplyView(new CanvasViewState(4.0, workspace.View.DocumentOrigin));

        canvas.ArrangeOverride(new Rectangle(0, 0, Narrowed.Width, Narrowed.Height));

        Assert.Equal(4.0, workspace.View.Scale, 3);
    }

    [Fact]
    public async Task APictureTheUserHasPannedIsLeftWhereTheyPutIt()
    {
        using var canvas = NewCanvasShowing(pictureSize: Picture, canvasSize: OpenedAt);
        await using var workspace = canvas.Workspace!;
        var fitted = workspace.View.Scale;
        canvas.ApplyView(new CanvasViewState(fitted, new PointD(120, 40)));

        canvas.ArrangeOverride(new Rectangle(0, 0, Narrowed.Width, Narrowed.Height));

        // A pan keeps the fitted scale, so the scale alone cannot tell a panned picture from a fitted
        // one. The origin is what a refit throws away, and it is the assertion that fails if the
        // opt-out is keyed on the scale still matching the fit rather than on who chose the view.
        Assert.Equal(new PointD(120, 40), workspace.View.DocumentOrigin);
        Assert.Equal(fitted, workspace.View.Scale, 3);
    }

    [Fact]
    public async Task AskingToFitAgainAfterAZoom_RestoresTheRefitting()
    {
        using var canvas = NewCanvasShowing(pictureSize: Picture, canvasSize: OpenedAt);
        await using var workspace = canvas.Workspace!;
        canvas.ApplyView(new CanvasViewState(4.0, workspace.View.DocumentOrigin));

        canvas.FitToWindow(); // Ctrl+0
        canvas.ArrangeOverride(new Rectangle(0, 0, Narrowed.Width, Narrowed.Height));

        // Ctrl+0 asks for the picture to be fitted, so it goes on being fitted as the canvas changes
        // width rather than freezing at the rung that fitted the width it happened to have then.
        Assert.Equal(ZoomLadder.Fit(Picture, Narrowed), workspace.View.Scale, 3);
    }

    [Fact]
    public async Task AnArrangeThatDoesNotResizeTheCanvasChangesNothing()
    {
        using var canvas = NewCanvasShowing(pictureSize: Picture, canvasSize: OpenedAt);
        await using var workspace = canvas.Workspace!;
        var frames = ((FakeDocumentSurface)workspace.Surface).Frames!;
        var specs = frames.UpdateCount;
        var raised = 0;
        canvas.ViewChanged += (_, _) => raised++;

        canvas.ArrangeOverride(new Rectangle(0, 0, OpenedAt.Width, OpenedAt.Height));

        // Layout runs this on every pass, and most passes change nothing. A refit hoisted above the
        // resized guard would re-spec the engine and raise ViewChanged on every one of them.
        Assert.Equal(specs, frames.UpdateCount);
        Assert.Equal(0, raised);
    }

    [Fact]
    public void AnEmptyCanvasArrangingIsHarmless()
    {
        using var canvas = new CanvasControl(post: _ => { });

        canvas.ArrangeOverride(new Rectangle(0, 0, Narrowed.Width, Narrowed.Height));

        Assert.Null(canvas.Workspace);
    }

    /// <summary>
    /// A canvas showing a picture the way the shell shows one: the workspace attached and then fitted,
    /// because ShellWindowBuilder fits a document the first time it reaches the canvas (FR-UI-01). The
    /// fit is what makes these tests about the state a picture on screen is actually in, rather than
    /// about a workspace still sitting at the constructor's 100% placeholder, which no displayed
    /// picture ever is.
    /// </summary>
    private static CanvasControl NewCanvasShowing(SizeI pictureSize, SizeI canvasSize)
    {
        var canvas = new CanvasControl(post: _ => { })
        {
            Width = canvasSize.Width,
            Height = canvasSize.Height,
        };
        canvas.Workspace = new EditorDocument(
            new FakeDocumentSurface { CanvasSize = pictureSize },
            "photo.jpg",
            post: action => action()
        );
        canvas.FitToWindow();
        return canvas;
    }
}
