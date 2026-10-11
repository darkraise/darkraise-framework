using System.Globalization;

namespace Darkraise.Win32UI.Tests;

/// <summary>Runs code with German as the current culture, whose decimal separator is a comma.</summary>
internal static class TestCulture
{
    public static void RunUnderGerman(Action action)
    {
        var previous = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");
        try
        {
            action();
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }
}
