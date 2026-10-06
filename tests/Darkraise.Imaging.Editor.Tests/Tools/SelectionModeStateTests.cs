using Darkraise.Imaging.Editor.Tools;
using Darkraise.Imaging.Selections;
using Darkraise.Win32UI.Controls;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Tools;

public sealed class SelectionModeStateTests
{
    [Theory]
    [InlineData(KeyModifiers.None, SelectionCombineMode.Replace)]
    [InlineData(KeyModifiers.Shift, SelectionCombineMode.Add)]
    [InlineData(KeyModifiers.Alt, SelectionCombineMode.Subtract)]
    [InlineData(KeyModifiers.Shift | KeyModifiers.Alt, SelectionCombineMode.Intersect)]
    public void ModifiersResolvePerFrSel04(KeyModifiers modifiers, SelectionCombineMode expected)
    {
        Assert.Equal(expected, SelectionModeState.Resolve(SelectionCombineMode.Replace, modifiers));
    }

    [Fact]
    public void WithNoModifierTheOptionsBarModeIsWhatApplies()
    {
        Assert.Equal(
            SelectionCombineMode.Add,
            SelectionModeState.Resolve(SelectionCombineMode.Add, KeyModifiers.None)
        );
    }

    [Fact]
    public void AModifierOverridesTheOptionsBarModeForThatOneGesture()
    {
        // Photoshop's behaviour: the bar says what an unmodified drag does, the modifier says what THIS
        // drag does. A bar set to Subtract with Shift held still adds.
        Assert.Equal(
            SelectionCombineMode.Add,
            SelectionModeState.Resolve(SelectionCombineMode.Subtract, KeyModifiers.Shift)
        );
    }

    [Fact]
    public void CtrlIsNotAModeModifier()
    {
        // Only Shift and Alt carry meaning here. Ctrl belongs to the shortcut layer, and a Ctrl-drag
        // must not silently become a boolean combination.
        Assert.Equal(
            SelectionCombineMode.Replace,
            SelectionModeState.Resolve(SelectionCombineMode.Replace, KeyModifiers.Ctrl)
        );
    }

    [Fact]
    public void TheModeIsLatchedAtPointerDownSoAltCanMeanFromCentreAfterwards()
    {
        var state = new SelectionModeState();

        state.Latch(KeyModifiers.Shift); // Add

        // FR-SEL-02's Alt (draw from centre) and FR-SEL-04's Alt (subtract) are the same physical key.
        // Latching at pointer-down is how Photoshop resolves it, and it is why pressing Alt DURING the
        // drag cannot retroactively turn an Add into an Intersect.
        Assert.Equal(SelectionCombineMode.Add, state.Latched);
    }

    [Fact]
    public void EachGestureLatchesAfresh()
    {
        var state = new SelectionModeState();

        state.Latch(KeyModifiers.Alt);
        Assert.Equal(SelectionCombineMode.Subtract, state.Latched);

        state.Latch(KeyModifiers.None);
        Assert.Equal(SelectionCombineMode.Replace, state.Latched);
    }

    [Fact]
    public void ChangingTheBarModeRaisesPropertyChanged()
    {
        var state = new SelectionModeState();
        var raised = new List<string?>();
        state.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        state.Mode = SelectionCombineMode.Intersect;

        // The four selection tools and the options bar's mode buttons all read this one object, so a
        // silent setter would leave the bar and the tools disagreeing — v0.5's colour-panel defect
        // exactly.
        Assert.Equal(nameof(SelectionModeState.Mode), Assert.Single(raised));
    }
}
