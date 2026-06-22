namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Theming;
using Xunit;

[Collection("ThemeManager")]
public class CheckBoxThreeStateTests
{
    public CheckBoxThreeStateTests() => ThemeManager.Initialize();

    [Fact]
    public void IsThreeState_DefaultsFalse()
    {
        Assert.False(new CheckBox().IsThreeState);
    }

    [Fact]
    public void TwoState_Click_TogglesCheckedOnly_NeverIndeterminate()
    {
        var cb = new CheckBox(); // IsThreeState = false (default)
        cb.OnClick();
        Assert.True(cb.IsChecked);
        Assert.False(cb.IsIndeterminate);
        cb.OnClick();
        Assert.False(cb.IsChecked);
        Assert.False(cb.IsIndeterminate);
    }

    [Fact]
    public void TwoState_Click_FromIndeterminate_GoesChecked()
    {
        // Programmatic indeterminate + a normal (two-state) click resolves to checked — unchanged behavior.
        var cb = new CheckBox { IsIndeterminate = true };
        cb.OnClick();
        Assert.True(cb.IsChecked);
        Assert.False(cb.IsIndeterminate);
    }

    [Fact]
    public void ThreeState_Click_CyclesUnchecked_Checked_Indeterminate()
    {
        var cb = new CheckBox { IsThreeState = true };

        cb.OnClick(); // unchecked → checked
        Assert.True(cb.IsChecked);
        Assert.False(cb.IsIndeterminate);

        cb.OnClick(); // checked → indeterminate
        Assert.False(cb.IsChecked);
        Assert.True(cb.IsIndeterminate);

        cb.OnClick(); // indeterminate → unchecked
        Assert.False(cb.IsChecked);
        Assert.False(cb.IsIndeterminate);
    }

    [Fact]
    public void ThreeState_CheckedChanged_FiresForDefiniteStates_NotIndeterminate()
    {
        var cb = new CheckBox { IsThreeState = true };
        var events = new List<bool>();
        cb.CheckedChanged += v => events.Add(v);

        cb.OnClick(); // → checked: fires true
        cb.OnClick(); // → indeterminate: no CheckedChanged (not a definite checked/unchecked)
        cb.OnClick(); // → unchecked: fires false

        Assert.Equal(new[] { true, false }, events);
    }
}
