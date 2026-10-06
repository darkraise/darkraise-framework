// tests/Darkraise.Imaging.Editor.Tests/Input/TextInputFocusTests.cs
using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Imaging.Editor.Input;
using Darkraise.Imaging.Editor.Tools;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Testing;
using Darkraise.Win32UI.Controls;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Input;

/// <summary>
/// <see cref="ShortcutScope.TextEditSuppressed"/> has been on every tool chord since the table was
/// written, and <see cref="ShortcutManager.Process"/> has honoured it just as long — but the predicate
/// it hangs off was <c>() =&gt; false</c> in the shipped composition, so it had never suppressed
/// anything. Every bare-letter tool chord fired through the Color panel's hex field and through every
/// dialog's text and number fields while someone was typing into them.
/// </summary>
public sealed class TextInputFocusTests
{
    [Fact]
    public void AFocusedTextBox_ConsumesTypedCharacters()
    {
        Assert.True(TextInputFocus.ConsumesTypedCharacters(new TextBox()));
    }

    [Fact]
    public void ATextarea_IsATextBox_AndSoIsANumberFieldsInnerField()
    {
        // Neither is named in the predicate: Textarea derives from TextBox, and NumberInput is a Panel
        // whose inner TextBox is what focus actually lands on. Asserted rather than trusted, because
        // the predicate's coverage of every number field in every dialog rests on it.
        Assert.True(TextInputFocus.ConsumesTypedCharacters(new Textarea()));

        var field = Assert.Single(new NumberInput().Children.OfType<TextBox>());
        Assert.True(TextInputFocus.ConsumesTypedCharacters(field));
    }

    [Fact]
    public void AButtonAPanelAComboBoxAndNothingAtAll_DoNot()
    {
        // The ComboBox is the interesting one: it overrides OnChar, but only for type-ahead while a
        // Searchable list is open (Darkraise.Win32UI/Controls/ComboBox.cs:465), and every combo the
        // tool options bar builds leaves Searchable at its default. Suppressing a tool chord for one
        // would cost the chord and buy nothing.
        Assert.False(TextInputFocus.ConsumesTypedCharacters(new Button()));
        Assert.False(TextInputFocus.ConsumesTypedCharacters(new Panel()));
        Assert.False(TextInputFocus.ConsumesTypedCharacters(new ComboBox()));
        Assert.False(TextInputFocus.ConsumesTypedCharacters(null));
    }

    [Fact]
    public void ThePredicateReadsFocusEveryTime_RatherThanCapturingItOnce()
    {
        Control? focused = null;
        var predicate = TextInputFocus.PredicateFor(() => focused);

        Assert.False(predicate());
        focused = new TextBox();
        Assert.True(predicate());
    }

    [Fact]
    public void TheCanvasHalfIsReadEveryTime_AndDefaultsToNever()
    {
        bool typing = false;
        var predicate = TextInputFocus.PredicateFor(() => null, () => typing);

        Assert.False(predicate());
        typing = true;
        Assert.True(predicate());

        // Omitting it entirely is what held before the type tool existed.
        Assert.False(TextInputFocus.PredicateFor(() => null)());
    }
}
