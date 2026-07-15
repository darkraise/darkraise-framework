namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class MenuRenderingEllipsisTests
{
    public MenuRenderingEllipsisTests() => ThemeManager.Initialize();

    [Fact]
    public void ItemText_PaintsWithTrimTrue()
    {
        var items = new List<MenuItem> { new() { Text = "A very long menu item label that overflows its row" } };
        var ctx = new RecordingDrawingContext();

        MenuRendering.Paint(ctx, items, width: 160, startY: 0, highlightedIndex: -1, SurfaceLevel.Overlay);

        var recorded = Assert.Single(ctx.Texts);
        Assert.True(recorded.Trim);
    }
}
