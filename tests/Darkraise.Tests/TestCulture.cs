using System.Globalization;

namespace Darkraise.Tests;

/// <summary>Runs code under a German culture whose negative sign and time separator differ from the invariant ones.</summary>
internal static class TestCulture
{
    public static void RunUnderGerman(Action action)
    {
        var culture = (CultureInfo)CultureInfo.GetCultureInfo("de-DE").Clone();
        culture.NumberFormat.NegativeSign = "~";
        culture.DateTimeFormat.TimeSeparator = ".";
        var previous = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = culture;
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
