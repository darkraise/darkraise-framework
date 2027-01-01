using System.Runtime.CompilerServices;
using Darkraise.Css.Cascade;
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

    [Fact]
    public void The_stock_does_not_keep_a_font_that_nothing_else_has()
    {
        var stock = new OutlineStock(1000);
        WeakReference font = Drawn(stock);
        for (int i = 0; i < 10 && font.IsAlive; i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }
        Assert.False(font.IsAlive);
        Assert.InRange(stock.Points, 1, 1000);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference Drawn(OutlineStock stock)
    {
        FontInstance font = FontFile.Load(TestFont.Of("abcd", 600).Bytes()).Faces[0].DefaultInstance;
        new GlyphPainter(font, null, null, stock).GetOutline(1);
        return new WeakReference(font);
    }

    // A measurer keeps each font that it is asked for.
    [Fact]
    public void A_style_that_changes_its_size_without_end_asks_for_so_many_fonts()
    {
        int asked = 0;
        var units = new FontUnits(null);
        units.Use(
            new object(),
            font =>
            {
                asked++;
                return (font.Size * 0.4, font.Size * 0.6);
            }
        );
        for (int i = 1; i <= 20_000; i++)
        {
            var font = new ElementFont(units, CssKeyword.Normal, i, CssKeyword.Normal, CssKeyword.Normal, CssKeyword.Normal);
            Assert.Equal(i * 0.4, font.ExHeight, tolerance: 1e-6);
            Assert.Equal(i * 0.6, font.ChWidth, tolerance: 1e-6);
        }
        Assert.InRange(asked, 1, 8192);
    }
}
