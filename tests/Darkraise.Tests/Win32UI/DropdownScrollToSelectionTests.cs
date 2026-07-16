namespace Darkraise.Tests.Win32UI;

using System;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Theming;

/// <summary>
/// A dropdown list scrolls its current selection into view every time it opens. The list control is built
/// once and reused across opens, so a one-shot "already scrolled" latch would strand a reopened list wherever
/// the last open left it — the roadmap's stale-state-across-close→reopen class.
/// </summary>
[Collection("ThemeManager")]
public class DropdownScrollToSelectionTests
{
    private const int Count = 30;

    public DropdownScrollToSelectionTests() => ThemeManager.Initialize();

    private static ComboBox Combo()
    {
        var cb = new ComboBox { Width = 200, Height = 32 };
        for (int i = 0; i < Count; i++)
            cb.Items.Add($"Item {i}");
        cb.SelectedIndex = 0;
        return cb;
    }

    private static MultiSelect Multi()
    {
        var ms = new MultiSelect { Width = 200, Height = 32 };
        for (int i = 0; i < Count; i++)
            ms.Items.Add($"Item {i}");
        return ms;
    }

    /// <summary>Paint the live dropdown list — the open-time scroll happens as the rows are drawn.</summary>
    private static void Paint(Control list)
    {
        list.IsVisualNode = true;
        VisualTreeRenderer.Render(list, new RecordingDrawingContext(), 200, 8 * ThemeManager.Current.ControlHeight);
    }

    [Fact]
    public void ComboBox_Reopening_ScrollsToTheNewSelection()
    {
        var cb = Combo();
        var popover = cb.EnableHwndFreeDropdownForTest();

        cb.OnClick(); // open — selection 0 is already at the top
        Assert.True(popover.IsOpen);
        Assert.Equal(IntPtr.Zero, popover.Handle); // the seam held: no thread-affine popup HWND
        var list = cb.DropdownListForTest!;
        Paint(list);
        Assert.Equal(0, list.ScrollOffsetForTest);

        cb.OnClick(); // close
        Assert.False(popover.IsOpen);
        cb.SelectedIndex = Count - 1;

        cb.OnClick(); // reopen — the last item must be scrolled into view
        Paint(list);
        Assert.True(list.ScrollOffsetForTest > 0, "reopening after the selection moved must scroll it back into view");
        Assert.Equal(IntPtr.Zero, popover.Handle);
    }

    [Fact]
    public void ComboBox_ReopeningWithAnUnchangedSelection_StaysPut()
    {
        var cb = Combo();
        cb.SelectedIndex = Count - 1;
        _ = cb.EnableHwndFreeDropdownForTest();

        cb.OnClick();
        var list = cb.DropdownListForTest!;
        Paint(list);
        int first = list.ScrollOffsetForTest;

        cb.OnClick();
        cb.OnClick();
        Paint(list);
        Assert.Equal(first, list.ScrollOffsetForTest);
    }

    [Fact]
    public void MultiSelect_Reopening_ScrollsToTheNewCheck()
    {
        var ms = Multi();
        var popover = ms.EnableHwndFreeDropdownForTest();

        ms.OnClick(); // open with nothing checked
        Assert.Equal(IntPtr.Zero, popover.Handle);
        var list = ms.DropdownListForTest!;
        Paint(list);
        Assert.Equal(0, list.ScrollOffsetForTest);

        ms.OnClick(); // close
        ms.Select(Count - 1);

        ms.OnClick(); // reopen — the checked item must be scrolled into view
        Paint(list);
        Assert.True(list.ScrollOffsetForTest > 0, "reopening after a check moved must scroll the first check into view");
        Assert.Equal(IntPtr.Zero, popover.Handle);
    }
}
