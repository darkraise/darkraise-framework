using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Imaging.Editor.Testing.Fakes;
using Darkraise.Imaging.Primitives;
using Darkraise.Win32UI.Controls;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Canvas;

/// <summary>Spec §7.1: the menu a right-click on the surround opens, and what its rows write.</summary>
public sealed class CanvasSurroundMenuTests
{
    private static ContextMenu Build(
        ViewSettings view,
        List<ViewSettings> written,
        Action? pickCustom = null,
        Action? toggleRulers = null
    )
    {
        var current = view;
        return CanvasSurroundMenu.Build(
            view,
            change =>
            {
                current = change(current);
                written.Add(current);
            },
            pickCustom ?? (() => { }),
            toggleRulers
        );
    }

    [Fact]
    public void TheMenuOffersTheSurroundsWithACheck_ThenTheToggles()
    {
        var menu = Build(new ViewSettings(), [], toggleRulers: () => { });

        Assert.Equal(
            ["Follow Theme", "Black", "Dark Gray", "Medium Gray", "Light Gray", "Custom Color…", "", "Pixel Grid", "Rulers"],
            menu.Items.Select(i => i.Text)
        );
        Assert.Equal([true, false, false, false, false, false], menu.Items.Take(6).Select(i => i.IsChecked));
        Assert.True(menu.Items[6].IsSeparator);
        Assert.True(menu.Items[7].IsChecked);
        Assert.True(menu.Items[8].IsChecked);
    }

    [Fact]
    public void PickingASurround_WritesIt()
    {
        var written = new List<ViewSettings>();
        var menu = Build(new ViewSettings(), written);

        menu.Items[1].Command!.Execute(null);

        Assert.Equal(CanvasSurround.Black, Assert.Single(written).Surround);
    }

    [Fact]
    public void ThePixelGridRow_TogglesIt()
    {
        var written = new List<ViewSettings>();
        var menu = Build(new ViewSettings(), written);

        menu.Items.Single(i => i.Text == CanvasSurroundMenu.PixelGridText).Command!.Execute(null);

        Assert.False(Assert.Single(written).PixelGrid);
    }

    [Fact]
    public void TheCustomRow_AsksForAColor_AndIsCheckedWhileACustomSurroundShows()
    {
        int asked = 0;
        var menu = Build(new ViewSettings { Surround = CanvasSurround.Custom }, [], pickCustom: () => asked++);
        var custom = menu.Items.Single(i => i.Text == CanvasSurroundMenu.CustomText);

        custom.Command!.Execute(null);

        Assert.Equal(1, asked);
        Assert.True(custom.IsChecked);
        Assert.False(menu.Items[0].IsChecked);
    }

    [Fact]
    public void WithoutRulers_TheRowIsLeftOut()
    {
        var menu = Build(new ViewSettings(), []);

        Assert.DoesNotContain(menu.Items, i => i.Text == CanvasSurroundMenu.RulersText);
        Assert.Equal(CanvasSurroundMenu.PixelGridText, menu.Items[^1].Text);
    }

    [Fact]
    public async Task ARightClickOnTheSurround_OpensTheMenuOnRelease_AndOneOnTheDocumentDoesNot()
    {
        using var canvas = new CanvasControl(post: _ => { }) { Width = 800, Height = 600 };
        int opened = 0;
        canvas.SurroundMenu = () => opened++;
        Assert.False(canvas.IsOnSurround(10, 10));

        await using var document = new EditorDocument(
            new FakeDocumentSurface { CanvasSize = new SizeI(400, 300) },
            "photo.jpg",
            post: action => action()
        );
        canvas.Workspace = document;
        canvas.ApplyView(new CanvasViewState(1.0, new PointD(-200, -150)));

        Assert.True(canvas.IsOnSurround(10, 10));
        Assert.False(canvas.IsOnSurround(400, 300));

        canvas.HandleMouseDown(MouseButton.Right, 10, 10);
        Assert.Equal(0, opened);
        canvas.HandleMouseUp(MouseButton.Right, 10, 10);
        Assert.Equal(1, opened);

        canvas.HandleMouseDown(MouseButton.Right, 400, 300);
        canvas.HandleMouseUp(MouseButton.Right, 400, 300);
        Assert.Equal(1, opened);
    }

    [Fact]
    public async Task AStrandedSurroundPress_DoesNotEatTheNextRightReleaseOnTheDocument()
    {
        using var canvas = new CanvasControl(post: _ => { }) { Width = 800, Height = 600 };
        int opened = 0;
        canvas.SurroundMenu = () => opened++;

        await using var document = new EditorDocument(
            new FakeDocumentSurface { CanvasSize = new SizeI(400, 300) },
            "photo.jpg",
            post: action => action()
        );
        canvas.Workspace = document;
        canvas.ApplyView(new CanvasViewState(1.0, new PointD(-200, -150)));

        canvas.HandleMouseDown(MouseButton.Right, 10, 10);
        canvas.HandleMouseDown(MouseButton.Right, 400, 300);
        canvas.HandleMouseUp(MouseButton.Right, 400, 300);

        Assert.Equal(0, opened);
    }

    [Fact]
    public async Task TheWorkspace_PaintsTheCanvasFromTheHostsViewSettings_AndGivesItTheMenu()
    {
        await using var h = new EditorTestHost();
        var workspace = h.AddWorkspace();

        h.Settings.Update(s => s with { View = s.View with { Surround = CanvasSurround.Black } });

        Assert.Same(h.Settings.Current.View, workspace.Canvas.ViewOptions!());
        Assert.NotNull(workspace.Canvas.SurroundMenu);
    }
}
