namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class WindowTitleBarEllipsisTests
{
    public WindowTitleBarEllipsisTests() => ThemeManager.Initialize();

    [Fact]
    public void Title_PaintsWithTrimTrue()
    {
        var titleBar = new WindowTitleBar { Title = "A very long window title that overflows the caption bar" };
        var ctx = new RecordingDrawingContext();

        titleBar.OnPaintContent(ctx, new Rectangle(0, 0, 300, 32));

        var recorded = Assert.Single(ctx.Texts);
        Assert.True(recorded.Trim);
    }
}
