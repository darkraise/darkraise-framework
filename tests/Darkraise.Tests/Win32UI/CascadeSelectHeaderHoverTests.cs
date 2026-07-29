using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Tests.Win32UI;

/// <summary>
/// The pinned back header on levels >= 2 is clickable (GoBack), so it must carry the same
/// affordances the drill-in rows already have: a hand cursor and a hover fill.
/// HWND-free — driven via the MarkOpenForTest / OverlayForTest seams.
/// </summary>
[Collection("ThemeManager")]
public class CascadeSelectHeaderHoverTests
{
    public CascadeSelectHeaderHoverTests() => ThemeManager.Initialize();

    private static CascadeNode Node(string text, params CascadeNode[] children)
    {
        var n = new CascadeNode(text);
        n.Children.AddRange(children);
        return n;
    }

    /// <summary>Opens the overlay and drills one level in, so a back header exists.</summary>
    private static CascadeOverlay DrilledOverlay()
    {
        var select = new CascadeSelect { Width = 220 };
        select.Roots.Add(Node("United States", Node("New York"), Node("Los Angeles")));
        select.MarkOpenForTest();

        var overlay = select.OverlayForTest!;
        overlay.ArrangeOverride(new Rectangle(0, 0, 220, 240));
        overlay.SimulateRowActivatedForTest(0, chevronZone: false); // drill into "United States"
        overlay.ForceSettle();
        return overlay;
    }

    [Fact]
    public void Header_PointerOverHeaderStrip_ShowsHandCursorAndHoverFlag()
    {
        var overlay = DrilledOverlay();

        overlay.OnMouseMove(40, 4); // inside the header strip

        Assert.Equal(CursorType.Hand, overlay.Cursor);
        Assert.True(overlay.HeaderHoveredForTest);
    }

    [Fact]
    public void Header_PointerBelowHeaderStrip_ShowsArrowCursorAndClearsHover()
    {
        var overlay = DrilledOverlay();
        overlay.OnMouseMove(40, 4);

        overlay.OnMouseMove(40, 200); // down in the rows area

        Assert.Equal(CursorType.Arrow, overlay.Cursor);
        Assert.False(overlay.HeaderHoveredForTest);
    }

    [Fact]
    public void Header_MouseLeave_ClearsHover()
    {
        var overlay = DrilledOverlay();
        overlay.OnMouseMove(40, 4);

        overlay.OnMouseLeave();

        Assert.False(overlay.HeaderHoveredForTest);
    }

    [Fact]
    public void Header_LevelOneHasNoHeader_NeverHoversOrShowsHand()
    {
        var select = new CascadeSelect { Width = 220 };
        select.Roots.Add(Node("United States", Node("New York")));
        select.MarkOpenForTest();
        var overlay = select.OverlayForTest!;
        overlay.ArrangeOverride(new Rectangle(0, 0, 220, 240));

        overlay.OnMouseMove(40, 4); // level 1: this y is a ROW, not a header

        Assert.False(overlay.HeaderHoveredForTest);
        Assert.Equal(CursorType.Arrow, overlay.Cursor);
    }
}
