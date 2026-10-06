using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Theming;
using Xunit;

namespace Darkraise.Tests.Win32UI;

[Collection("ThemeManager")]
public class RadioGroupReadOnlyTests
{
    private const int VkDown = 0x28;
    private const int VkSpace = 0x20;

    public RadioGroupReadOnlyTests() => ThemeManager.Initialize();

    private static RadioGroup Group() =>
        new RadioGroup().AddOption("Units", "units").AddOption("Value", "value").AddOption("Interest", "interest");

    private static RadioButton Option(RadioGroup group, int index) => (RadioButton)group.Children[index];

    [Fact]
    public void Select_ChecksTheMatchingOption_WithoutRaisingSelectionChanged()
    {
        var group = Group();
        int raised = 0;
        group.SelectionChanged += _ => raised++;

        group.Select("value");

        Assert.Equal("value", group.SelectedValue);
        Assert.False(Option(group, 0).IsSelected);
        Assert.True(Option(group, 1).IsSelected);
        Assert.Equal(0, raised);
    }

    [Fact]
    public void Select_UnknownValue_ClearsTheSelection()
    {
        var group = Group().Select("value");

        group.Select("missing");

        Assert.Equal("", group.SelectedValue);
        Assert.All(new[] { 0, 1, 2 }, i => Assert.False(Option(group, i).IsSelected));
    }

    [Fact]
    public void IsReadOnly_Click_LeavesTheSelectionUntouched()
    {
        var group = Group().Select("units");
        group.IsReadOnly = true;
        int raised = 0;
        group.SelectionChanged += _ => raised++;

        Option(group, 2).OnClick();

        Assert.Equal("units", group.SelectedValue);
        Assert.True(Option(group, 0).IsSelected);
        Assert.False(Option(group, 2).IsSelected);
        Assert.Equal(0, raised);
    }

    [Fact]
    public void IsReadOnly_ArrowAndSpace_ChangeNothing()
    {
        var group = Group().Select("units");
        group.IsReadOnly = true;

        bool down = group.OnKeyDown(VkDown);
        bool space = group.OnKeyDown(VkSpace);

        Assert.False(down);
        Assert.False(space);
        Assert.Equal("units", group.SelectedValue);
    }

    [Fact]
    public void IsReadOnly_KeepsTheGroupFocusableAndEnabled_AndReachesOptionsAddedLater()
    {
        var group = new RadioGroup { IsReadOnly = true }.AddOption("Show", "show");

        Assert.True(group.Focusable);
        Assert.True(group.Enabled);
        Assert.True(Option(group, 0).GroupReadOnly);
    }

    [Fact]
    public void ClearingIsReadOnly_RestoresClickSelection()
    {
        var group = Group().Select("units");
        group.IsReadOnly = true;
        group.IsReadOnly = false;

        Option(group, 1).OnClick();

        Assert.Equal("value", group.SelectedValue);
    }
}
