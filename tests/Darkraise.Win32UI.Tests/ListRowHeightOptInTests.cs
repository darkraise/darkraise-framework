namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public sealed class ListRowHeightOptInTests : IDisposable
{
    public ListRowHeightOptInTests() => ThemeManager.Initialize(preset: ThemePreset.Flat, density: Density.Compact);

    public void Dispose() => ThemeManager.Initialize();

    [Fact]
    public void ListBox_rows_follow_ListRowHeight_only_when_opted_in()
    {
        var opted = new ListBox { UseListRowHeight = true };

        Assert.Equal(25, opted.ItemHeight);
        Assert.Equal(ThemeManager.Current.ControlHeight, new ListBox().ItemHeight);
        Assert.Equal(40, new ListBox { UseListRowHeight = true, ItemHeight = 40 }.ItemHeight);

        ThemeManager.SetDensity(Density.Comfortable);

        Assert.Equal(29, opted.ItemHeight);
    }

    [Fact]
    public void TreeView_rows_follow_ListRowHeight_only_when_opted_in()
    {
        var opted = new TreeView { UseListRowHeight = true };

        Assert.Equal(25, opted.RowHeightForTest);
        Assert.Equal(ThemeManager.Current.ControlHeight, new TreeView().RowHeightForTest);
        Assert.Equal(40, new TreeView { UseListRowHeight = true, NodeHeight = 40 }.RowHeightForTest);

        ThemeManager.SetDensity(Density.Comfortable);

        Assert.Equal(29, opted.RowHeightForTest);
    }
}
