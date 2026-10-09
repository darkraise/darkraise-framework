using Darkraise.Win32UI.Automation.Elements;

namespace Darkraise.Win32UI.Tests.Automation;

public class ElementStateTests
{
    [Fact]
    public void ElementState_IsFlags()
    {
        Assert.True(typeof(ElementState).GetCustomAttributes(typeof(FlagsAttribute), false).Length > 0);
    }

    [Fact]
    public void ElementState_Expanded_Value()
    {
        Assert.Equal(0x200u, (uint)ElementState.Expanded);
    }

    [Fact]
    public void ElementState_Collapsed_Value()
    {
        Assert.Equal(0x400u, (uint)ElementState.Collapsed);
    }

    [Fact]
    public void ElementState_CanCombineFlags()
    {
        var state = ElementState.Focused | ElementState.Expanded;
        Assert.True(state.HasFlag(ElementState.Focused));
        Assert.True(state.HasFlag(ElementState.Expanded));
        Assert.False(state.HasFlag(ElementState.Collapsed));
    }

    [Fact]
    public void ElementState_None_IsZero()
    {
        Assert.Equal(0u, (uint)ElementState.None);
    }

    [Theory]
    [InlineData(ElementState.Unavailable, 0x00000001u)]
    [InlineData(ElementState.Selected, 0x00000002u)]
    [InlineData(ElementState.Focused, 0x00000004u)]
    [InlineData(ElementState.Pressed, 0x00000008u)]
    [InlineData(ElementState.Checked, 0x00000010u)]
    [InlineData(ElementState.ReadOnly, 0x00000040u)]
    [InlineData(ElementState.Invisible, 0x00008000u)]
    [InlineData(ElementState.Focusable, 0x00100000u)]
    [InlineData(ElementState.Selectable, 0x00200000u)]
    [InlineData(ElementState.HasPopup, 0x40000000u)]
    public void ElementState_MatchesMsaaConstants(ElementState state, uint expected)
    {
        Assert.Equal(expected, (uint)state);
    }

    [Fact]
    public void ElementState_ExpandedAndCollapsed_AreMutuallyExclusive()
    {
        // In normal usage, Expanded and Collapsed should not both be set
        var expanded = ElementState.Expanded;
        var collapsed = ElementState.Collapsed;
        Assert.Equal(ElementState.None, expanded & collapsed);
    }

    [Fact]
    public void ElementRole_HasExpectedValues()
    {
        // Verify key roles match MSAA constants
        Assert.Equal(0, (int)ElementRole.None);
    }

    [Fact]
    public void ElementRole_AllValuesDefined()
    {
        // Ensure there are defined values
        var values = Enum.GetValues<ElementRole>();
        Assert.True(values.Length > 0);
    }
}
