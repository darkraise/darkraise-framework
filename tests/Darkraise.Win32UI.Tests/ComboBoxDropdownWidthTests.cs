namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using Xunit;

/// <summary>
/// A ComboBox that is deliberately narrow — the modder's catalog picker is 132px beside a text box
/// that takes the rest of the row — must still be able to open a dropdown wide enough to read. The
/// list measured itself at the owner's width and nothing could override that.
/// </summary>
[Collection("ThemeManager")]
public class ComboBoxDropdownWidthTests
{
    // ComboBoxList.ItemHeight reads Control.Tokens, which throws outright until the theme is
    // initialised — measuring a dropdown is a themed operation even headless.
    public ComboBoxDropdownWidthTests() => ThemeManager.Initialize();

    private static Size MeasureDropdown(ComboBox combo)
    {
        var list = combo.EnableHwndFreeDropdownForTest().Content!;
        return list.MeasureOverride(new Size(combo.Width, 1000));
    }

    [Fact]
    public void NarrowOwner_DropdownTakesTheRequestedMinimumWidth()
    {
        var combo = new ComboBox { Width = 132, DropdownMinWidth = 420 };
        combo.Items.AddRange(["one", "two", "three"]);

        Assert.Equal(420, MeasureDropdown(combo).Width);
    }

    [Fact]
    public void NoMinimum_DropdownStillMatchesItsOwner()
    {
        // Paired positive. Without this the assertion above would also pass for a list that had
        // simply stopped reading its owner at all, which would resize every other ComboBox in the app.
        var combo = new ComboBox { Width = 132 };
        combo.Items.AddRange(["one", "two", "three"]);

        Assert.Equal(132, MeasureDropdown(combo).Width);
    }

    [Fact]
    public void MinimumBelowTheOwner_DoesNotShrinkTheDropdown()
    {
        var combo = new ComboBox { Width = 300, DropdownMinWidth = 120 };
        combo.Items.AddRange(["one", "two", "three"]);

        Assert.Equal(300, MeasureDropdown(combo).Width);
    }

    [Fact]
    public void ChangingTheMinimumWhileOpen_TellsTheLivePopupToResize()
    {
        var combo = new ComboBox { Width = 132 };
        combo.Items.AddRange(["one", "two", "three"]);
        var popover = combo.EnableHwndFreeDropdownForTest();
        combo.MarkOpenForTest();
        int before = popover.SyncContentSizeCallsForTest;

        combo.DropdownMinWidth = 420;

        Assert.Equal(before + 1, popover.SyncContentSizeCallsForTest);

        // Paired positive: the same value written again must NOT notify, or the counter is only
        // recording that somebody touched the property.
        combo.DropdownMinWidth = 420;
        Assert.Equal(before + 1, popover.SyncContentSizeCallsForTest);
    }
}
