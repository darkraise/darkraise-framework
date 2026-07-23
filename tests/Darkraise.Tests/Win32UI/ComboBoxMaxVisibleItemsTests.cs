namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using Xunit;

/// <summary>
/// T-2.10: <see cref="ComboBox.MaxVisibleItems"/> — the public viewport knob feeding
/// <c>ComboBoxList.VisibleHeight</c>/<c>MeasureOverride</c>, which the owning <see cref="Popover"/>
/// measures. Naming/default mirror <see cref="DropdownMenu.MaxVisibleItems"/>.
/// </summary>
[Collection("ThemeManager")]
public class ComboBoxMaxVisibleItemsTests
{
    public ComboBoxMaxVisibleItemsTests() => ThemeManager.Initialize();

    private static ComboBox MakeWithItems(int count)
    {
        var cb = new ComboBox();
        for (int i = 0; i < count; i++)
            cb.Items.Add($"Item {i}");
        return cb;
    }

    [Fact]
    public void DefaultsToEight()
    {
        var cb = new ComboBox();
        Assert.Equal(8, cb.MaxVisibleItems);
    }

    [Fact]
    public void DrivesVisibleHeight_ViaMeasureOverride()
    {
        var t = ThemeManager.Current;
        var cb = MakeWithItems(20);
        var list = cb.CreateDropdownListForTest();

        Assert.Equal(t.ControlHeight * 8, list.MeasureOverride(new Size(400, 400)).Height);

        cb.MaxVisibleItems = 4;

        Assert.Equal(t.ControlHeight * 4, list.MeasureOverride(new Size(400, 400)).Height);
    }

    [Fact]
    public void ChangingWhileNoPopoverExists_DoesNotThrow()
    {
        var cb = MakeWithItems(20);

        var exception = Record.Exception(() => cb.MaxVisibleItems = 4);

        Assert.Null(exception);
    }

    [Fact]
    public void ChangingWhilePopoverIsOpen_ReMeasuresWithoutThrowing()
    {
        var cb = MakeWithItems(20);
        cb.EnableHwndFreeDropdownForTest();
        cb.MarkOpenForTest();

        var exception = Record.Exception(() => cb.MaxVisibleItems = 3);

        Assert.Null(exception);
        Assert.True(cb.IsOpen);
    }

    [Fact]
    public void SettingSameValue_IsANoOp()
    {
        var cb = MakeWithItems(20);
        cb.MaxVisibleItems = 8; // already the default

        var exception = Record.Exception(() => cb.MaxVisibleItems = 8);

        Assert.Null(exception);
        Assert.Equal(8, cb.MaxVisibleItems);
    }
}
