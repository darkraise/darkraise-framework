namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class DashedStrokeCacheBoundTests
{
    public DashedStrokeCacheBoundTests() => ThemeManager.Initialize();

    [Fact]
    public void ThousandDistinctOffsets_NeverExceed32NativeStyles()
    {
        D2DOffscreenHarness.Render(
            64,
            ctx =>
            {
                using var path = ctx.CreatePath();
                path.AddLine(0, 0, 40, 0);
                for (int i = 0; i < 1000; i++)
                    ctx.StrokePath(path, Color.Black, 1f, DashStyle.Dash(4, 4, offset: i * 0.1f));
                Assert.True(ctx.NativeStrokeStyleCount <= 32, $"held {ctx.NativeStrokeStyleCount} native styles, cap is 32");
            }
        );
    }
}
