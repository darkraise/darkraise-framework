namespace Darkraise.Win32UI.Tests;

using System.Globalization;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class NumberInputTests
{
    public NumberInputTests() => ThemeManager.Initialize();

    [Fact]
    public void Step_Increment_RoundsAwayBinaryFloatNoise()
    {
        var ni = new NumberInput { Step1 = 0.1 };
        ni.Value = 1.1;
        ni.StepForTest(1);
        Assert.Equal(1.2d, ni.Value); // not 1.2000000000000002
    }

    [Fact]
    public void Step_ClampsToMinAndMax()
    {
        var ni = new NumberInput
        {
            Step1 = 5,
            Min = 0,
            Max = 10,
        };
        ni.Value = 8;

        ni.StepForTest(1); // 8 + 5 = 13 → clamp to 10
        Assert.Equal(10d, ni.Value);

        ni.StepForTest(-1); // 5
        ni.StepForTest(-1); // 0
        ni.StepForTest(-1); // -5 → clamp to 0
        Assert.Equal(0d, ni.Value);
    }

    [Fact]
    public void Well_FillsSurfaceSunken_NotPageBackground()
    {
        var ni = new NumberInput();
        Assert.Equal(ThemeManager.Current.SurfaceSunken, ni.CurrentBoxStyle.Background);
    }

    [Theory]
    [InlineData("Min")]
    [InlineData("Max")]
    [InlineData("Format")]
    public void TheBoundAndFormatSetters_Repaint(string property)
    {
        var ni = new NumberInput { Value = 5 };
        int before = ni.InvalidateCountForTest;

        switch (property)
        {
            case "Min":
                ni.Min = 0;
                break;
            case "Max":
                ni.Max = 10;
                break;
            default:
                ni.Format = v => v.ToString("0", CultureInfo.InvariantCulture) + " px";
                break;
        }

        Assert.True(ni.InvalidateCountForTest > before, $"setting {property} must repaint the field");
    }
}
