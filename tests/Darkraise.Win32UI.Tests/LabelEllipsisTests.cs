namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class LabelEllipsisTests
{
    public LabelEllipsisTests() => ThemeManager.Initialize();

    [Fact]
    public void NonWrapping_PassesTrimTrue()
    {
        var label = new Label { Text = "A very long mod name that overflows its card", Wrap = false };
        var ctx = new RecordingDrawingContext();

        label.OnPaintContent(ctx, new Rectangle(0, 0, 120, 20));

        var recorded = Assert.Single(ctx.Texts);
        Assert.True(recorded.Trim);
    }

    [Fact]
    public void Wrapping_PassesTrimFalse()
    {
        var label = new Label { Text = "A very long mod name that overflows its card", Wrap = true };
        var ctx = new RecordingDrawingContext();

        label.OnPaintContent(ctx, new Rectangle(0, 0, 120, 40));

        var recorded = Assert.Single(ctx.Texts);
        Assert.False(recorded.Trim);
    }
}
