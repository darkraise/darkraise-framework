using Darkraise.Layout.Painting;
using Darkraise.Win32UI.Graphics;
using static Darkraise.Win32UI.Tests.WebViewPainting;

namespace Darkraise.Win32UI.Tests;

// A background with background-clip: text is drawn through the outlines of the letters. The box font's letters are
// squares of an em, 0.8 of it above the baseline.
public sealed class WebViewTextClipPainterTests
{
    [Fact]
    public void A_background_clipped_to_text_is_clipped_to_the_letters()
    {
        using var page = new Page(
            "<div style='font-size:20px;line-height:20px;color:transparent;background:blue;background-clip:text'>a b</div><p>c</p>"
        );
        RecordingDrawingContext context = page.Paint();

        NearRect(new DisplayRect(0, 0, 60, 20), Assert.Single(context.PathClips));
        (float X, float Y)[] corners = [.. Assert.Single(context.ClipPathPoints).Distinct()];
        Assert.Equal(8, corners.Length);
        Assert.Equal([0f, 20, 40, 60], corners.Select(point => point.X).Distinct().Order());
        Assert.Contains(context.Rects, rect => rect.Color == Blue);
        Assert.True(Assert.Single(context.PathClips).Sequence < context.Rects.First(rect => rect.Color == Blue).Sequence);
    }

    [Fact]
    public void The_layers_of_a_background_share_the_clip_of_its_text()
    {
        using var page = new Page(
            "<div style='font-size:20px;line-height:20px;background:linear-gradient(red,red),linear-gradient(red,red),blue;background-clip:text'>a b</div>"
        );
        RecordingDrawingContext context = page.Paint();

        Assert.True(context.PathClips.Count > 1);
        Assert.Equal(1, context.PathsCreated);
    }

    [Fact]
    public void Letters_out_of_sight_are_left_out_of_the_clip()
    {
        using var page = new Page(
            "<div style='font-size:20px;line-height:20px;background:blue;background-clip:text'>a<div style='margin-top:5000px'>b</div></div>"
        );

        Assert.Equal(4, Assert.Single(page.Paint().ClipPathPoints).Distinct().Count());
    }
}
