using Darkraise.Imaging.Editor.Input;
using Darkraise.Imaging.Primitives;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests;

public sealed class ImageEditorSessionTests
{
    [Fact]
    public async Task AFaultingCommandIsReportedThroughTheHost()
    {
        await using var h = new EditorTestHost();
        h.Session.Commands.Register(
            CommandId.Exit,
            () => Task.FromException(new InvalidOperationException("boom"))
        );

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
}
