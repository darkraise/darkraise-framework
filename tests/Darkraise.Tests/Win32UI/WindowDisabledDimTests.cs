using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Tests.Win32UI;

[Collection("ThemeManager")]
public class WindowDisabledDimTests
{
    public WindowDisabledDimTests() => ThemeManager.Initialize();

    [Fact]
    public void DisabledWindow_PaintsFullAreaDimScrim()
    {
        var window = new Window();
        window.SetDisabledDimForTest(true);

        var ctx = new RecordingDrawingContext();
        window.OnPaintForeground(ctx, new Rectangle(0, 0, 800, 600));

        Assert.Contains(
            ctx.Rects,
            r => r.Op == "FillRectangle" && r.W == 800 && r.H == 600 && r.Color.R == 0 && r.Color.A == 100
        );
    }

    [Fact]
    public void EnabledWindow_PaintsNoScrim()
    {
        var window = new Window();

        var ctx = new RecordingDrawingContext();
        window.OnPaintForeground(ctx, new Rectangle(0, 0, 800, 600));

        Assert.DoesNotContain(ctx.Rects, r => r.Op == "FillRectangle" && r.W == 800 && r.Color.R == 0 && r.Color.A == 100);
    }
}
