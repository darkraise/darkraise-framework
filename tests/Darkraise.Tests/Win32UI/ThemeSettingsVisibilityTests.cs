namespace Darkraise.Tests.Win32UI;

using System.Collections.Generic;
using Darkraise.Win32UI.Builder;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Theming;
using Xunit;

[Collection("ThemeManager")]
public class ThemeSettingsVisibilityTests
{
    public ThemeSettingsVisibilityTests() => ThemeManager.Initialize();

    private static List<string> LabelTexts(Control c)
    {
        var list = new List<string>();
        void Walk(Control ctrl)
        {
            if (ctrl is Label l && !string.IsNullOrEmpty(l.Text))
                list.Add(l.Text);
            if (ctrl is ContainerControl cc)
                foreach (var child in cc.Children)
                    Walk(child);
        }
        Walk(c);
        return list;
    }

    [Theory]
    [InlineData(ThemeAxis.Mode, "Mode")]
    [InlineData(ThemeAxis.Preset, "Preset")]
    [InlineData(ThemeAxis.Background, "Background")]
    [InlineData(ThemeAxis.Accent, "Accent Color")]
    [InlineData(ThemeAxis.Radius, "Radius")]
    [InlineData(ThemeAxis.WindowBorderSize, "Border size")]
    [InlineData(ThemeAxis.WindowBorderIntensity, "Border intensity")]
    [InlineData(ThemeAxis.AccentTitleBar, "Accent title bar")]
    public void HideAxis_RemovesOnlyThatRow(ThemeAxis axis, string label)
    {
        var settings = new ThemeSettings();
        Assert.Contains(label, LabelTexts(settings));
        settings.HideAxis(axis);
        Assert.DoesNotContain(label, LabelTexts(settings));
        Assert.Equal(ThemeAxis.All & ~axis, settings.VisibleAxes);
        Assert.Contains(axis == ThemeAxis.Mode ? "Preset" : "Mode", LabelTexts(settings));
    }

    [Fact]
    public void DefaultVisibleAxes_IsAll()
    {
        var settings = new ThemeSettings();
        Assert.Equal(ThemeAxis.All, settings.VisibleAxes);
    }

    [Fact]
    public void None_HidesEveryRowAndHeading()
    {
        var settings = new ThemeSettings { VisibleAxes = ThemeAxis.None };
        var texts = LabelTexts(settings);
        Assert.DoesNotContain("Mode", texts);
        Assert.DoesNotContain("Window", texts);
        Assert.DoesNotContain("Border size", texts);
    }

    [Fact]
    public void WindowHeading_AppearsOnlyWithAWindowAxis()
    {
        var settings = new ThemeSettings { VisibleAxes = ThemeAxis.WindowBorderSize };
        Assert.Contains("Window", LabelTexts(settings));
        settings.VisibleAxes = ThemeAxis.Mode;
        Assert.DoesNotContain("Window", LabelTexts(settings));
    }

    [Fact]
    public void ShowAxis_ReaddsHiddenRow()
    {
        var settings = new ThemeSettings();
        settings.HideAxis(ThemeAxis.AccentTitleBar);
        Assert.DoesNotContain("Accent title bar", LabelTexts(settings));
        settings.ShowAxis(ThemeAxis.AccentTitleBar);
        Assert.Contains("Accent title bar", LabelTexts(settings));
    }

    [Fact]
    public void Builder_ConfiguresSameVisibilityAsControl()
    {
        var built = View.ThemeSettings().HideAxis(ThemeAxis.Preset, ThemeAxis.AccentTitleBar).Build();
        var texts = LabelTexts(built);
        Assert.DoesNotContain("Preset", texts);
        Assert.DoesNotContain("Accent title bar", texts);
        Assert.Contains("Mode", texts);
        Assert.Equal(ThemeAxis.All & ~ThemeAxis.Preset & ~ThemeAxis.AccentTitleBar, built.VisibleAxes);
    }
}
