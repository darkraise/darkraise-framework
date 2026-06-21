namespace Darkraise.Tests.Win32UI;

using System.Linq;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class MultiSelectTagHoverTests
{
    public MultiSelectTagHoverTests() => ThemeManager.Initialize();

    private static MultiSelect MakeMultiSelect()
    {
        var ms = new MultiSelect { Width = 400, Height = 36 };
        ms.Items.AddRange(["Red", "Green", "Blue"]);
        ms.Select(0);
        ms.Select(1);
        ms.Select(2);
        return ms;
    }

    private static List<RecordingDrawingContext.RecordedRect> Paint(MultiSelect ms)
    {
        var ctx = new RecordingDrawingContext();
        ms.PaintContentForTest(ctx, new Rectangle(0, 0, 400, 36));
        return ctx.Rects.Where(r => r.Op == "FillRoundedRect").ToList();
    }

    [Fact]
    public void Tags_RenderWithSurface3_WhenNotHovered()
    {
        var ms = MakeMultiSelect();

        var tags = Paint(ms);

        Assert.Equal(3, tags.Count);
        Assert.All(tags, t => Assert.Equal(ThemeManager.Current.Surface3, t.Color));
    }

    [Fact]
    public void HoveringATag_LiftsThatTagOnly()
    {
        var ms = MakeMultiSelect();

        // Paint once to populate the tag hit areas, then hover the first tag's centre.
        var firstPaint = Paint(ms);
        var tag0 = firstPaint[0];
        ms.OnMouseMove((int)(tag0.X + tag0.W / 2f), (int)(tag0.Y + tag0.H / 2f));

        var tags = Paint(ms);

        var lifted = Color.Lerp(ThemeManager.Current.Surface3, ThemeManager.Current.Foreground, 0.10f);
        Assert.NotEqual(ThemeManager.Current.Surface3, tags[0].Color);
        Assert.Equal(lifted, tags[0].Color);
        Assert.Equal(ThemeManager.Current.Surface3, tags[1].Color);
        Assert.Equal(ThemeManager.Current.Surface3, tags[2].Color);
    }

    [Fact]
    public void MovingOffTheTags_ClearsTheLift()
    {
        var ms = MakeMultiSelect();

        var firstPaint = Paint(ms);
        var tag0 = firstPaint[0];
        ms.OnMouseMove((int)(tag0.X + tag0.W / 2f), (int)(tag0.Y + tag0.H / 2f));
        ms.OnMouseLeave();

        var tags = Paint(ms);

        Assert.All(tags, t => Assert.Equal(ThemeManager.Current.Surface3, t.Color));
    }
}
