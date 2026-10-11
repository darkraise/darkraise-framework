namespace Darkraise.Win32UI.Tests.Draml;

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
}
