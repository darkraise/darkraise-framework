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

    // ── v0.7c Task 17: a no-op IsChecked set must not raise CheckedChanged — asymmetric with
    // Slider.Value, which already returns early on a no-op set, this fired unconditionally and
    // caused a real stack overflow when a panel mirroring model state wrote it back on every
    // CheckedChanged. ──

    [Fact]
    public void SettingIsChecked_ToTheValueItAlreadyHolds_RaisesNothing()
    {
        var box = new CheckBox { IsChecked = true };
        int raised = 0;
        box.CheckedChanged += _ => raised++;
        box.IsChecked = true;
        Assert.Equal(0, raised);
    }

    [Fact]
    public void SettingIsChecked_FromIndeterminate_StillRaises()
    {
        // The guard must compare the CHECKED value only after indeterminate state is accounted for:
        // a box that is indeterminate and is set to false has genuinely changed, even though
        // _isChecked may already be false.
        var box = new CheckBox { IsIndeterminate = true };
        int raised = 0;
        box.CheckedChanged += _ => raised++;
        box.IsChecked = false;
        Assert.Equal(1, raised);
    }
}
