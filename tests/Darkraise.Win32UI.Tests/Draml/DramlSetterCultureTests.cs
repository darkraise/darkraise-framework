namespace Darkraise.Win32UI.Tests.Draml;

using System.Globalization;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Draml;
using Darkraise.Win32UI.Theming;
using Xunit;

[Collection("ThemeManager")]
public class DramlSetterCultureTests
{
    public DramlSetterCultureTests() => ThemeManager.Initialize();

    [Fact]
    public void BindableDouble_TextValue_IsReadCultureInvariant()
    {
        double applied = 0;
        var setter = DramlSetter.BindableDouble((_, value) => applied = value);
        var control = new Label();

        TestCulture.RunUnderGerman(() => setter.ApplyValue!(control, "1.5"));

        Assert.Equal(1.5, applied);
    }

    [Fact]
    public void BindableInt_IsReadCultureInvariant()
    {
        int applied = 0;
        var setter = DramlSetter.BindableInt((_, value) => applied = value);
        var control = new Label();
        // German writes integers exactly as the invariant culture does, so it alone cannot tell an invariant read from
        // a current-culture one; German with another minus sign can.
        var culture = (CultureInfo)CultureInfo.GetCultureInfo("de-DE").Clone();
        culture.NumberFormat.NegativeSign = "~";
        var previous = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = culture;
        try
        {
            setter.ApplyValue!(control, "-5");
            Assert.Equal(-5, applied);

            setter.ApplyText(control, "-7");
            Assert.Equal(-7, applied);
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }
}
