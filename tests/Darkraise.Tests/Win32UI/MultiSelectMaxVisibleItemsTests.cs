namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using Xunit;

/// <summary>
/// T-2.10: <see cref="MultiSelect.MaxVisibleItems"/> — the public viewport knob feeding
/// <c>MultiSelectList.VisibleHeight</c>/<c>MeasureOverride</c>, which the owning <see cref="Popover"/>
/// measures. Naming/default mirror <see cref="DropdownMenu.MaxVisibleItems"/>.
/// </summary>
[Collection("ThemeManager")]
public class MultiSelectMaxVisibleItemsTests
{
    public MultiSelectMaxVisibleItemsTests() => ThemeManager.Initialize();

    private static MultiSelect MakeWithItems(int count)
    {
        var ms = new MultiSelect();
        for (int i = 0; i < count; i++)
            ms.Items.Add($"Item {i}");
        return ms;
    }

    [Fact]
    public void DefaultsToEight()
    {
        var ms = new MultiSelect();
        Assert.Equal(8, ms.MaxVisibleItems);
    }

    [Fact]
    public void DrivesVisibleHeight_ViaMeasureOverride()
    {
        var t = ThemeManager.Current;
        var ms = MakeWithItems(20);
        var list = ms.CreateDropdownListForTest();

        Assert.Equal(t.ControlHeight * 8, list.MeasureOverride(new Size(400, 400)).Height);

        ms.MaxVisibleItems = 5;

        Assert.Equal(t.ControlHeight * 5, list.MeasureOverride(new Size(400, 400)).Height);
    }

    [Fact]
    public void ChangingWhileNoPopoverExists_DoesNotThrow()
    {
        var ms = MakeWithItems(20);

        var exception = Record.Exception(() => ms.MaxVisibleItems = 4);

        Assert.Null(exception);
    }

    [Fact]
    public void ChangingWhilePopoverExists_ReMeasuresWithoutThrowing()
    {
        var ms = MakeWithItems(20);
        ms.EnableHwndFreeDropdownForTest();

        var exception = Record.Exception(() => ms.MaxVisibleItems = 3);

        Assert.Null(exception);
    }

    [Fact]
    public void SettingSameValue_IsANoOp()
    {
        var ms = MakeWithItems(20);
        ms.MaxVisibleItems = 8; // already the default

        var exception = Record.Exception(() => ms.MaxVisibleItems = 8);

        Assert.Null(exception);
        Assert.Equal(8, ms.MaxVisibleItems);
    }
}
