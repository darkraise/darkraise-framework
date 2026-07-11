namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Theming;

/// <summary>
/// <see cref="CodeDisplay.FontFamily"/> defaults to the framework's <c>FontFamilyMono</c> token rather
/// than a hardcoded family (design-system.md §4), and resolves it lazily so construction never requires
/// <see cref="ThemeManager"/> to already be initialized.
/// </summary>
[Collection("ThemeManager")]
public class CodeDisplayFontFamilyTests
{
    public CodeDisplayFontFamilyTests() => ThemeManager.Initialize();

    [Fact]
    public void FontFamily_Default_IsFontFamilyMonoToken()
    {
        var cd = new CodeDisplay();
        Assert.Equal(ThemeManager.Current.FontFamilyMono, cd.FontFamily);
    }

    [Fact]
    public void FontFamily_SetToWhitespace_FallsBackToFontFamilyMonoToken()
    {
        var cd = new CodeDisplay { FontFamily = "Custom Mono" };
        cd.FontFamily = "   ";
        Assert.Equal(ThemeManager.Current.FontFamilyMono, cd.FontFamily);
    }
}
