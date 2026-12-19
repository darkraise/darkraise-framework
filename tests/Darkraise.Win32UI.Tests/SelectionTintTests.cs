using System.Collections;
using System.Reflection;
using Darkraise.Win32UI.Application;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Win32UI.Tests;

/// <summary>
/// The <see cref="SelectionTint"/> axis: Neutral greys <see cref="ThemeTokens.SelectionFill"/> and touches no other
/// token, Accent restores it, and the axis flows through configuration, state and capture like the other axes.
/// </summary>
[Collection("ThemeManager")]
public sealed class SelectionTintTests : IDisposable
{
    public SelectionTintTests() => ThemeManager.Initialize();

    public void Dispose() => ThemeManager.Initialize();

    public static TheoryData<AppTheme, AccentPreset, SurfacePalette> Palettes =>
        new()
        {
            { AppTheme.Dark, AccentPreset.Default, SurfacePalette.Neutral },
            { AppTheme.Light, AccentPreset.Default, SurfacePalette.Neutral },
            { AppTheme.Dark, AccentPreset.Rose, SurfacePalette.Slate },
            { AppTheme.Light, AccentPreset.Emerald, SurfacePalette.Sand },
        };

    [Fact]
    public void Default_IsAccent_WithTheAccentRowFill()
    {
        Assert.Equal(SelectionTint.Accent, ThemeManager.SelectionTint);
        Assert.Equal(ThemeManager.Current.Primary.Base.WithAlpha(36), ThemeManager.Current.SelectionFill);
    }

    [Theory]
    [MemberData(nameof(Palettes))]
    public void Neutral_ChangesSelectionFillOnly(AppTheme theme, AccentPreset accent, SurfacePalette surface)
    {
        ThemeManager.Initialize(theme, accent, surface);
        var tinted = ThemeManager.Current;

        ThemeManager.SetSelectionTint(SelectionTint.Neutral);
        var neutral = ThemeManager.Current;

        Assert.Equal(SelectionTint.Neutral, ThemeManager.SelectionTint);
        Assert.Equal(neutral.Foreground.WithAlpha(48), neutral.SelectionFill);
        Assert.NotEqual(tinted.SelectionFill, neutral.SelectionFill);
        foreach (var property in typeof(ThemeTokens).GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (property.Name == nameof(ThemeTokens.SelectionFill))
                continue;
            Assert.True(Same(property.GetValue(tinted), property.GetValue(neutral)), $"{property.Name} differs");
        }
    }

    [Fact]
    public void Neutral_LeavesSelectionFillForOnTheVariant()
    {
        ThemeManager.SetSelectionTint(SelectionTint.Neutral);
        var tokens = ThemeManager.Current;

        Assert.Equal(tokens.Primary.Base.WithAlpha(36), ThemeTokens.SelectionFillFor(tokens.Primary));
        Assert.NotEqual(tokens.SelectionFill, ThemeTokens.SelectionFillFor(tokens.Primary));
    }

    [Fact]
    public void SwitchingBackToAccent_RestoresTheAccentFill()
    {
        var accent = ThemeManager.Current.SelectionFill;
        ThemeManager.SetSelectionTint(SelectionTint.Neutral);

        ThemeManager.SetSelectionTint(SelectionTint.Accent);

        Assert.Equal(SelectionTint.Accent, ThemeManager.SelectionTint);
        Assert.Equal(accent, ThemeManager.Current.SelectionFill);
    }

    [Fact]
    public void Neutral_SurvivesAnAccentChange()
    {
        ThemeManager.SetSelectionTint(SelectionTint.Neutral);

        ThemeManager.SetAccent(AccentPreset.Rose);

        Assert.Equal(ThemeManager.Current.Foreground.WithAlpha(48), ThemeManager.Current.SelectionFill);
    }

    [Fact]
    public void SetSelectionTint_RaisesTokensChangedAndBumpsGeneration()
    {
        int raised = 0;
        int before = ThemeManager.Generation;
        void Handler() => raised++;
        ThemeManager.TokensChanged += Handler;
        try
        {
            ThemeManager.SetSelectionTint(SelectionTint.Neutral);
        }
        finally
        {
            ThemeManager.TokensChanged -= Handler;
        }

        Assert.Equal(1, raised);
        Assert.True(ThemeManager.Generation > before);
    }

    [Fact]
    public void Initialize_ResetsToAccent()
    {
        ThemeManager.SetSelectionTint(SelectionTint.Neutral);

        ThemeManager.Initialize();

        Assert.Equal(SelectionTint.Accent, ThemeManager.SelectionTint);
    }

    [Fact]
    public void CaptureAndApply_RoundTripTheTint()
    {
        ThemeManager.SetSelectionTint(SelectionTint.Neutral);
        var saved = ThemeManager.CaptureState();
        ThemeManager.Initialize();

        ThemeManager.Apply(saved, notify: false);

        Assert.Equal(SelectionTint.Neutral, saved.SelectionTint);
        Assert.Equal(SelectionTint.Neutral, ThemeManager.SelectionTint);
        Assert.Equal(ThemeManager.Current.Foreground.WithAlpha(48), ThemeManager.Current.SelectionFill);
    }

    [Fact]
    public void ThemeState_DefaultsToAccent_AndCopiesTheTint()
    {
        var target = new ThemeState();
        Assert.Equal(SelectionTint.Accent, target.SelectionTint);

        target.CopyFrom(new ThemeState { SelectionTint = SelectionTint.Neutral });

        Assert.Equal(SelectionTint.Neutral, target.SelectionTint);
    }

    [Fact]
    public void Configuration_FlowsIntoStateAndIntoTheManager()
    {
        var config = new ApplicationConfiguration { SelectionTint = SelectionTint.Neutral };
        Assert.Equal(SelectionTint.Accent, new ApplicationConfiguration().SelectionTint);

        Assert.Equal(SelectionTint.Neutral, ThemeState.FromConfiguration(config).SelectionTint);
        ThemeBootstrap.InitializeFromConfiguration(config);
        Assert.Equal(SelectionTint.Neutral, ThemeManager.SelectionTint);
    }

    private static bool Same(object? a, object? b) =>
        (a, b) switch
        {
            (ReadOnlyMemory<BoxShadow> x, ReadOnlyMemory<BoxShadow> y) => x.Span.SequenceEqual(y.Span),
            (IEnumerable x, IEnumerable y) when a is not string => x.Cast<object>().SequenceEqual(y.Cast<object>()),
            _ => Equals(a, b),
        };
}
