namespace Darkraise.Tests.Win32UI;

using System.Collections.Generic;
using System.Linq;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Theming;

/// <summary>
/// The sticky-header band must butt against the top of the text area (below the breadcrumb bar when one is
/// shown) with no extra padding gap above it.
/// </summary>
[Collection("ThemeManager")]
public class CodeDisplayStickyBandGapTests
{
    public CodeDisplayStickyBandGapTests() => ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);

    private static CodeDisplay Editor(bool showBreadcrumbs)
    {
        var lines = new List<string> { "class C", "    def outer" };
        for (int i = 0; i < 50; i++)
            lines.Add("        stmt" + i);
        var cd = new CodeDisplay
        {
            Code = string.Join("\n", lines),
            Width = 600,
            Height = 400,
            StickyScroll = true,
            ShowBreadcrumbs = showBreadcrumbs,
        };
        cd.LayoutForTest();
        cd.GoToLine(30); // deep inside "def outer" so its header is sticky
        return cd;
    }

    [Fact]
    public void StickyBandTop_HasNoTopGap_NoBreadcrumbs()
    {
        var cd = Editor(showBreadcrumbs: false);
        Assert.True(cd.ScrollYForTest > 0); // confirm we actually scrolled into the body
        Assert.Equal(cd.TextAreaTopForTest(), cd.StickyBandTopForTest());
    }

    [Fact]
    public void StickyBandTop_HasNoTopGap_WithBreadcrumbs()
    {
        var withBar = Editor(showBreadcrumbs: true);
        var withoutBar = Editor(showBreadcrumbs: false);

        Assert.Equal(withBar.TextAreaTopForTest(), withBar.StickyBandTopForTest());
        // the breadcrumb bar pushes the band down, not up against the control's bare top edge
        Assert.True(withBar.StickyBandTopForTest() > withoutBar.StickyBandTopForTest());
    }

    // Renders through the real paint pipeline (not just the layout math) and checks the two Surface2
    // fills the paint produces — the breadcrumb bar and the sticky band's first row — are contiguous.
    [Fact]
    public void StickyBand_RendersFlushBelowBreadcrumbBar()
    {
        var cd = Editor(showBreadcrumbs: true);
        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(cd, ctx, cd.Width, cd.Height);

        var tokens = ThemeManager.Current;
        var surface2Fills = ctx
            .Rects.Where(r => r.Op == "FillRectangle" && r.Color == tokens.Surface2)
            .OrderBy(r => r.Y)
            .ToList();
        Assert.True(surface2Fills.Count >= 2); // breadcrumb bar + at least one sticky header row

        var breadcrumbBar = surface2Fills[0];
        var bandRow = surface2Fills[1];

        Assert.Equal((int)cd.StickyBandTopForTest(), (int)bandRow.Y);
        // no seam between the breadcrumb bar's bottom edge and the sticky band's top edge
        Assert.Equal((int)(breadcrumbBar.Y + breadcrumbBar.H), (int)bandRow.Y);
    }
}
