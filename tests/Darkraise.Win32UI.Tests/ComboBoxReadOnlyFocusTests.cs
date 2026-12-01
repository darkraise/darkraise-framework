namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Theming;
using Xunit;

[Collection("ThemeManager")]
public class ComboBoxReadOnlyFocusTests
{
    public ComboBoxReadOnlyFocusTests() => ThemeManager.Initialize();

    private static ComboBox Make()
    {
        var cb = new ComboBox { IsReadOnly = true };
        cb.Items.AddRange(["Alpha", "Beta", "Gamma"]);
        cb.SelectedIndex = 0;
        return cb;
    }

    [Fact]
    public void ReadOnlyBox_WithFocus_UsesTheReadOnlyColours()
    {
        var unfocused = Make().CurrentBoxStyle;
        var cb = Make();

        cb.IsFocused = true;
        cb.IsFocusVisible = true;
        cb.OnGotFocus();
        var focused = cb.CurrentBoxStyle;

        Assert.Equal(unfocused.BorderColor, focused.BorderColor);
        Assert.Equal(unfocused.Background, focused.Background);
        Assert.NotNull(focused.FocusRing);
    }
}
