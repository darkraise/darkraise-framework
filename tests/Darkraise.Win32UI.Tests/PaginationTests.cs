namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class PaginationTests
{
    public PaginationTests() => ThemeManager.Initialize();

    private static Pagination Padded() =>
        new()
        {
            TotalPages = 5,
            Padding = new Padding(40, 6, 4, 6),
            BorderThickness = new BorderThickness(2f),
        };

    [Fact]
    public void Padding_HoverAndClickOnThePaintedPage_SelectIt()
    {
        var p = Padded();
        p.ArrangeOverride(new Rectangle(0, 0, 600, 60));
        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(p, ctx, 600, 60);

        var three = Assert.Single(ctx.Texts, t => t.Text == "3");
        p.OnMouseMove((int)(three.X + three.W / 2f), (int)(three.Y + three.H / 2f));
        p.OnClick();

        Assert.Equal(3, p.CurrentPage);
    }

    [Fact]
    public void Padding_MeasureGrowsByTheInsets()
    {
        var plain = new Pagination { TotalPages = 5 }.MeasureOverride(new Size(int.MaxValue, int.MaxValue));

        var padded = Padded().MeasureOverride(new Size(int.MaxValue, int.MaxValue));

        Assert.Equal(plain.Width + 48, padded.Width); // 40 + 4 + 2 * 2
        Assert.Equal(plain.Height + 16, padded.Height); // 6 + 6 + 2 * 2
    }
}
