using Darkraise.Win32UI.Theming;

namespace Darkraise.Tests.Win32UI;

[Collection("ThemeManager")]
public sealed class ThemeFontAxisTests : IDisposable
{
    public ThemeFontAxisTests() => ThemeManager.Initialize();

    public void Dispose() => ThemeManager.Initialize();

    [Fact]
    public void Default_IsNull_AndTokensUsePresetFamily()
    {
        Assert.Null(ThemeManager.FontFamilyOverride);
        Assert.Equal("Segoe UI", ThemeManager.Current.FontFamily);
    }

    [Fact]
    public void SetFontFamily_OverridesTheTokenFamily()
    {
        ThemeManager.SetFontFamily("Consolas");

        Assert.Equal("Consolas", ThemeManager.FontFamilyOverride);
        Assert.Equal("Consolas", ThemeManager.Current.FontFamily);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void SetFontFamily_BlankClearsTheOverride(string? blank)
    {
        ThemeManager.SetFontFamily("Consolas");

        ThemeManager.SetFontFamily(blank);

        Assert.Null(ThemeManager.FontFamilyOverride);
        Assert.Equal("Segoe UI", ThemeManager.Current.FontFamily);
    }

    [Fact]
    public void SetFontFamily_TrimsTheFamily()
    {
        ThemeManager.SetFontFamily("  Consolas  ");

        Assert.Equal("Consolas", ThemeManager.FontFamilyOverride);
    }

    [Fact]
    public void SetFontFamily_RaisesTokensChangedAndBumpsGeneration()
    {
        int raised = 0;
        int before = ThemeManager.Generation;
        void Handler() => raised++;
        ThemeManager.TokensChanged += Handler;
        try
        {
            ThemeManager.SetFontFamily("Consolas");
        }
        finally
        {
            ThemeManager.TokensChanged -= Handler;
        }

        Assert.Equal(1, raised);
        Assert.True(ThemeManager.Generation > before);
    }

    [Fact]
    public void Initialize_ClearsTheOverride()
    {
        ThemeManager.SetFontFamily("Consolas");

        ThemeManager.Initialize();

        Assert.Null(ThemeManager.FontFamilyOverride);
    }

    [Fact]
    public void CaptureState_CarriesTheFont()
    {
        ThemeManager.SetFontFamily("Consolas");

        var state = ThemeManager.CaptureState();

        Assert.Equal("Consolas", state.FontFamily);
    }

    [Fact]
    public void CaptureState_CarriesNullWhenUnset()
    {
        Assert.Null(ThemeManager.CaptureState().FontFamily);
    }

    [Fact]
    public void Apply_RestoresTheFont()
    {
        ThemeManager.SetFontFamily("Consolas");
        var saved = ThemeManager.CaptureState();
        ThemeManager.Initialize();
        Assert.Null(ThemeManager.FontFamilyOverride);

        ThemeManager.Apply(saved, notify: false);

        Assert.Equal("Consolas", ThemeManager.FontFamilyOverride);
        Assert.Equal("Consolas", ThemeManager.Current.FontFamily);
    }

    [Fact]
    public void Apply_ClearsTheFontWhenStateHasNone()
    {
        ThemeManager.SetFontFamily("Consolas");
        var stateWithoutFont = new ThemeState();

        ThemeManager.Apply(stateWithoutFont, notify: false);

        Assert.Null(ThemeManager.FontFamilyOverride);
        Assert.Equal("Segoe UI", ThemeManager.Current.FontFamily);
    }

    [Fact]
    public void CopyFrom_CarriesTheFont()
    {
        var source = new ThemeState { FontFamily = "Consolas" };
        var target = new ThemeState();

        target.CopyFrom(source);

        Assert.Equal("Consolas", target.FontFamily);
    }

    [Fact]
    public void SetFontFamily_FallsBackWhenTheFamilyIsNotInstalled()
    {
        ThemeManager.SetFontFamily("No Such Family 9F3C");

        // The override is not kept: a family DirectWrite cannot resolve would render in an arbitrary
        // substitute, so it is treated like a blank.
        Assert.Null(ThemeManager.FontFamilyOverride);
        Assert.Equal("Segoe UI", ThemeManager.Current.FontFamily);
    }

    [Fact]
    public void SetFontFamily_KeepsAnInstalledFamily()
    {
        ThemeManager.SetFontFamily("Segoe UI");

        Assert.Equal("Segoe UI", ThemeManager.FontFamilyOverride);
    }
}
