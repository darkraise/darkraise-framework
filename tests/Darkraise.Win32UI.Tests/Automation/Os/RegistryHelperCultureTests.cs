using Darkraise.Win32UI.Automation.Os;

namespace Darkraise.Win32UI.Tests.Automation.Os;

public class RegistryHelperCultureTests
{
    [Fact]
    public void GetValue_NumberStoredAsText_IsReadCultureInvariant()
    {
        var keyPath = $@"HKCU\Software\Darkraise.Tests.{Guid.NewGuid():N}";
        try
        {
            RegistryHelper.SetValue(keyPath, "Ratio", "1.5");
            double ratio = 0;

            TestCulture.RunUnderGerman(() => ratio = RegistryHelper.GetValue<double>(keyPath, "Ratio"));

            Assert.Equal(1.5, ratio);
        }
        finally
        {
            RegistryHelper.DeleteKey(keyPath);
        }
    }
}
