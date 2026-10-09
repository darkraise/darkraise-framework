using System.Globalization;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Theming;
using Xunit;

namespace Darkraise.Win32UI.Tests;

[Collection("ThemeManager")]
public class NumberInputFormatTests
{
    public NumberInputFormatTests() => ThemeManager.Initialize();

    private static NumberInput Px() =>
        new()
        {
            Min = 1,
            Max = 5000,
            Format = v => v.ToString("0", CultureInfo.InvariantCulture) + " px",
            Parse = t =>
                double.TryParse(t.Replace("px", "").Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var v)
                    ? v
                    : null,
        };

    [Fact]
    public void TheFormatterDecidesWhatTheFieldShows()
    {
        var input = Px();
        input.Value = 48;
        Assert.Equal("48 px", input.Text);
    }

    [Fact]
    public void TypedTextGoesThroughTheParser()
    {
        var input = Px();
        input.Value = 48;
        double? seen = null;
        input.ValueChanged += v => seen = v;
        input.SetTextForHostTest("120 px");
        input.BlurForHostTest();
        Assert.Equal(120, input.Value);
        Assert.Equal(120, seen);
        Assert.Equal("120 px", input.Text);
        Assert.False(input.HasError);
    }

    [Fact]
    public void AParserThatReturnsNullMarksAnErrorAndKeepsTheValue()
    {
        var input = Px();
        input.Value = 48;
        input.SetTextForHostTest("lots");
        input.BlurForHostTest();
        Assert.Equal(48, input.Value);
        Assert.True(input.HasError);
    }

    [Fact]
    public void SettingAFormatterReformatsWithoutAChangeEvent()
    {
        var input = new NumberInput { Value = 3.5 };
        bool changed = false;
        input.ValueChanged += _ => changed = true;
        input.Format = v => v.ToString("0.00", CultureInfo.InvariantCulture);
        Assert.Equal("3.50", input.Text);
        Assert.False(changed);
    }

    [Fact]
    public void WithoutHooksBehaviourIsUnchanged()
    {
        var input = new NumberInput { Value = 2.25 };
        Assert.Equal("2.25", input.Text);
        input.SetTextForHostTest("abc");
        input.BlurForHostTest();
        Assert.True(input.HasError);
        Assert.Equal(2.25, input.Value);
    }
}
