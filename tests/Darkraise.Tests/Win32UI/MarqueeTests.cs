namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class MarqueeTests
{
    public MarqueeTests() => ThemeManager.Initialize();

    [Fact]
    public void OnPaintContent_ClipsScrollingTextToTheContentArea()
    {
        var marquee = new Marquee
        {
            Width = 500,
            Height = 24,
            Text = "Deploy succeeded • 4 jobs queued • Cache warmed • All systems nominal.    ",
        };
        var ctx = new RecordingDrawingContext();
        var content = new Rectangle(0, 0, 500, 24);

        marquee.PaintContentForTest(ctx, content);

        // The scrolling copies run past the box edges; the clip is what keeps them inside.
        var clip = Assert.Single(ctx.Clips);
        Assert.Equal(content.X, clip.X, 1f);
        Assert.Equal(content.Y, clip.Y, 1f);
        Assert.Equal(content.Width, clip.W, 1f);
        Assert.Equal(content.Height, clip.H, 1f);
    }
}
