using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Tests.Win32UI;

/// <summary>
/// The hand cursor belongs to a row, not to the whole control: empty space below the last
/// item is not clickable and must show the normal arrow.
/// </summary>
[Collection("ThemeManager")]
public class ListBoxCursorTests
{
    public ListBoxCursorTests() => ThemeManager.Initialize();

    private static ListBox TwoRowList()
    {
        var list = new ListBox { Width = 200, Height = 300 };
        list.Items.Add("alpha");
        list.Items.Add("beta");
        list.ArrangeOverride(new Rectangle(0, 0, 200, 300));
        return list;
    }

    [Fact]
    public void Cursor_DefaultsToArrowBeforeAnyPointerInput()
    {
        Assert.Equal(CursorType.Arrow, new ListBox().Cursor);
    }

    [Fact]
    public void Cursor_OverARow_IsHand()
    {
        var list = TwoRowList();

        list.OnMouseMove(20, 6);

        Assert.True(list.HoveredIndexForTest >= 0);
        Assert.Equal(CursorType.Hand, list.Cursor);
    }

    [Fact]
    public void Cursor_OverEmptySpaceBelowLastItem_IsArrow()
    {
        var list = TwoRowList();
        list.OnMouseMove(20, 6); // land on a row first

        list.OnMouseMove(20, 280); // far below both rows

        Assert.Equal(-1, list.HoveredIndexForTest);
        Assert.Equal(CursorType.Arrow, list.Cursor);
    }

    [Fact]
    public void Cursor_EmptyList_IsArrowEverywhere()
    {
        var list = new ListBox { Width = 200, Height = 300 };
        list.ArrangeOverride(new Rectangle(0, 0, 200, 300));

        list.OnMouseMove(20, 6);

        Assert.Equal(CursorType.Arrow, list.Cursor);
    }

    [Fact]
    public void Cursor_MouseLeave_ResetsToArrow()
    {
        var list = TwoRowList();
        list.OnMouseMove(20, 6);

        list.OnMouseLeave();

        Assert.Equal(CursorType.Arrow, list.Cursor);
    }
}
