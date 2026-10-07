using Darkraise.Imaging.Editor.Input;
using Darkraise.Imaging.Editor.Tools;
using Darkraise.Imaging.Primitives;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests;

public sealed class ImageEditorSessionTests
{
    [Fact]
    public async Task AFaultingCommandIsReportedThroughTheHost()
    {
        await using var h = new EditorTestHost();
        h.Session.Commands.Register(CommandId.Exit, () => Task.FromException(new InvalidOperationException("boom")));

        await h.Session.Commands.InvokeAsync(CommandId.Exit);

        Assert.Equal(["Couldn't finish Exit: boom"], h.Errors);
    }

    [Fact]
    public async Task DisposingReleasesTheColorWiring()
    {
        await using var h = new EditorTestHost();
        var red = new ColorRgba(200, 10, 10, 255);
        var blue = new ColorRgba(10, 10, 200, 255);

        h.Session.ToolColors.Foreground = red;
        Assert.Equal(red, h.Session.ColorModel.Foreground.Rgba);

        h.Session.Dispose();
        h.Session.ToolColors.Foreground = blue;

        Assert.Equal(red, h.Session.ColorModel.Foreground.Rgba);
        Assert.False(h.Session.Commands.IsRegistered(CommandId.ImageSize));
    }

    [Fact]
    public async Task TheSessionLoadsEveryToolOptionWhenItIsCreated()
    {
        await using var h = new EditorTestHost(settings =>
            settings.Update(s => s with { ToolOptions = s.ToolOptions with { Brush = new BrushOptions(37, 1, 1, 1) } })
        );

        var brush = Assert.IsType<BrushOptionsViewModel>(h.Session.ToolSelection.OptionsFor(ToolId.Brush));
        Assert.Equal(37, brush.Size);
    }

    [Fact]
    public async Task DisposingTheSessionPersistsEveryToolOption()
    {
        await using var h = new EditorTestHost();
        var brush = Assert.IsType<BrushOptionsViewModel>(h.Session.ToolSelection.OptionsFor(ToolId.Brush));
        brush.Size = 61;

        h.Session.Dispose();

        Assert.Equal(61, h.Settings.Current.ToolOptions.Brush.Size);
    }

    [Fact]
    public async Task BuildingAWorkspace_NeitherReloadsNorReplacesTheSessionsOptions()
    {
        await using var h = new EditorTestHost();
        var brush = Assert.IsType<BrushOptionsViewModel>(h.Session.ToolSelection.OptionsFor(ToolId.Brush));
        brush.Size = 42;

        var workspace = h.AddWorkspace();

        Assert.Same(brush, workspace.Tools.OptionsFor(ToolId.Brush));
        Assert.Equal(42, brush.Size);
        Assert.Same(h.Session.ToolSelection.SelectionModes, workspace.Tools.SelectionModes);
    }
}
