namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Input;

public class DragEffectRulesTests
{
    public static TheoryData<DragEffects, KeyModifiers, DragEffects> Choices =>
        new()
        {
            { DragEffects.None, KeyModifiers.None, DragEffects.None },
            { DragEffects.None, KeyModifiers.Ctrl, DragEffects.None },
            { DragEffects.Copy | DragEffects.Move | DragEffects.Link, KeyModifiers.None, DragEffects.Move },
            { DragEffects.Copy | DragEffects.Link, KeyModifiers.None, DragEffects.Copy },
            { DragEffects.Link, KeyModifiers.None, DragEffects.Link },
            { DragEffects.Copy | DragEffects.Move, KeyModifiers.Ctrl, DragEffects.Copy },
            { DragEffects.Copy | DragEffects.Move, KeyModifiers.Shift, DragEffects.Move },
            { DragEffects.Copy | DragEffects.Move | DragEffects.Link, KeyModifiers.Ctrl | KeyModifiers.Shift, DragEffects.Link },
            { DragEffects.Copy | DragEffects.Move | DragEffects.Link, KeyModifiers.Alt, DragEffects.Link },
            // A modifier asking for an effect the target does not offer falls back to the default order.
            { DragEffects.Move, KeyModifiers.Ctrl, DragEffects.Move },
            { DragEffects.Copy | DragEffects.Move, KeyModifiers.Alt, DragEffects.Move },
        };

    [Theory]
    [MemberData(nameof(Choices))]
    public void Modifiers_choose_among_the_offered_effects(DragEffects candidates, KeyModifiers modifiers, DragEffects expected)
    {
        Assert.Equal(expected, DragEffectRules.Resolve(candidates, modifiers));
    }

    [Fact]
    public void The_pinned_test_keyboard_holds_no_modifier()
    {
        Assert.Equal(KeyModifiers.None, DragEffectRules.Current());
    }

    [Fact]
    public void Drag_data_needs_a_format_and_a_payload()
    {
        var data = new DragData("test/branch", "main");

        Assert.Equal(("test/branch", (object)"main"), (data.Format, data.Payload));
        Assert.Throws<ArgumentException>(() => new DragData("", "main"));
        Assert.Throws<ArgumentNullException>(() => new DragData("test/branch", null!));
    }
}
