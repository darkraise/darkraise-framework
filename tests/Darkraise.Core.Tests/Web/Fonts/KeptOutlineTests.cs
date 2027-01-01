using Darkraise.Css.Values;
using Darkraise.Graphics.Text;
using Darkraise.Layout.Text;
using Darkraise.Text.Fonts;

namespace Darkraise.Tests.Web.Fonts;

/// <summary>What the fonts of a page may hold and cost together.</summary>
[Trait("Category", "Webview")]
public sealed class KeptOutlineTests
{
    private static GlyphPainter Painter(OutlineStock stock) =>
        new(FontFile.Load(TestFont.Of("abcd", 600).Bytes()).Faces[0].DefaultInstance, null, null, stock);

    [Fact]
    public void The_painters_of_a_page_keep_so_many_points_together()
    {
        var stock = new OutlineStock(100);
        GlyphPainter[] painters = [Painter(stock), Painter(stock), Painter(stock), Painter(stock)];
        var first = painters[0].GetOutline(1);
        Assert.Same(first, painters[0].GetOutline(1));

        foreach (GlyphPainter painter in painters)
            for (ushort glyph = 1; glyph <= 4; glyph++)
            {
                Assert.Equal(4, painter.GetOutline(glyph).Points.Length);
                Assert.InRange(stock.Points, 1, 100);
            }

        Assert.NotSame(first, painters[0].GetOutline(1));
    }

    [Fact]
    public void A_style_keeps_the_last_of_very_many_settings()
    {
        string text = string.Join(',', Enumerable.Range(0, 1000).Select(i => $"'x{i:000}' {i}"));
        string kept = FontTraits.Settings(CssDescriptors.Parse("font-feature-settings", text)!);
        Assert.Equal(256, FontTraits.Read(kept).Count());
        Assert.Equal(("x999", 999d), FontTraits.Read(kept).Last());
    }
}
