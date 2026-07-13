namespace Darkraise.Tests.Win32UI;

using System.Text.Json;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class DensityTests
{
    public DensityTests() => ThemeManager.Initialize();

    [Fact]
    public void Comfortable_MatchesContractValues()
    {
        var m = DensityMetrics.For(Density.Comfortable);

        Assert.Equal(4, m.SpacingXs);
        Assert.Equal(8, m.SpacingSm);
        Assert.Equal(12, m.SpacingMd);
        Assert.Equal(16, m.SpacingLg);
        Assert.Equal(24, m.SpacingXl);
        Assert.Equal(32, m.Cell);
        Assert.Equal(24, m.CellSm); // §5: CellSm 28 -> 24
        Assert.Equal(40, m.CellLg);
        Assert.Equal(16, m.ContainerPadding);
        Assert.Equal(6, m.RowPaddingY);
        Assert.Equal(12, m.StackGap); // §5: StackGap 8 -> 12
        Assert.Equal(13f, m.FontSizeMd); // G2: body size 14 -> 13 (design-system.md §4)
    }

    [Fact]
    public void Comfortable_ButtonPaddingXLg_MatchesSpacingLg()
    {
        // A-9 token correction (Phase 7.2): ButtonPaddingXLg was 20, drifting from the actions.md
        // Lg horizontal-padding cell (SpacingLg, 16) — nothing consumed it before the Button size
        // ramp existed, so the fix was behavior-inert until Button.Size == Lg.
        var m = DensityMetrics.For(Density.Comfortable);
        Assert.Equal(16, m.ButtonPaddingXLg);
        Assert.Equal(m.SpacingLg, m.ButtonPaddingXLg);
    }

    [Fact]
    public void Comfortable_TypeRamp_MatchesSevenStepScale()
    {
        var m = DensityMetrics.For(Density.Comfortable);

        Assert.Equal(11f, m.FontSizeCaption);
        Assert.Equal(12f, m.FontSizeSmall);
        Assert.Equal(13f, m.FontSizeBody);
        Assert.Equal(14f, m.FontSizeEmphasis);
        Assert.Equal(16f, m.FontSizeTitle);
        Assert.Equal(20f, m.FontSizeHeading);
        Assert.Equal(28f, m.FontSizeDisplay);
    }

    [Theory]
    [InlineData(Density.Compact)]
    [InlineData(Density.Comfortable)]
    [InlineData(Density.Spacious)]
    public void LegacyFontSizeAliases_PointAtRampSteps(Density density)
    {
        var m = DensityMetrics.For(density);

        Assert.Equal(m.FontSizeSmall, m.FontSizeSm);
        Assert.Equal(m.FontSizeBody, m.FontSizeMd);
        Assert.Equal(m.FontSizeTitle, m.FontSizeLg);
        Assert.Equal(m.FontSizeHeading, m.FontSizeXl);
    }

    [Theory]
    [InlineData(Density.Compact, Density.Comfortable)]
    [InlineData(Density.Comfortable, Density.Spacious)]
    public void Density_IsMonotonic_AcrossRepresentativeTokens(Density smaller, Density larger)
    {
        var s = DensityMetrics.For(smaller);
        var l = DensityMetrics.For(larger);

        Assert.True(s.Cell < l.Cell, $"Cell {s.Cell} !< {l.Cell}");
        Assert.True(s.SpacingLg < l.SpacingLg, $"SpacingLg {s.SpacingLg} !< {l.SpacingLg}");
        Assert.True(s.ContainerPadding < l.ContainerPadding, $"ContainerPadding {s.ContainerPadding} !< {l.ContainerPadding}");
        Assert.True(s.FontSizeMd < l.FontSizeMd, $"FontSizeMd {s.FontSizeMd} !< {l.FontSizeMd}");
    }

    [Fact]
    public void SetDensity_RebuildsTokens()
    {
        ThemeManager.SetDensity(Density.Compact);
        Assert.Equal(Density.Compact, ThemeManager.Density);
        Assert.Equal(DensityMetrics.For(Density.Compact).Cell, ThemeManager.Current.ControlHeight);
        Assert.Equal(DensityMetrics.For(Density.Compact).FontSizeMd, ThemeManager.Current.FontSizeMd);

        ThemeManager.SetDensity(Density.Spacious);
        Assert.Equal(DensityMetrics.For(Density.Spacious).Cell, ThemeManager.Current.ControlHeight);
    }

    [Fact]
    public void ControlHeight_AliasesCell_PerDensity()
    {
        ThemeManager.SetDensity(Density.Spacious);
        Assert.Equal(ThemeManager.Current.Cell, ThemeManager.Current.ControlHeight);
        Assert.Equal(ThemeManager.Current.CellSm, ThemeManager.Current.ControlHeightSm);
        Assert.Equal(ThemeManager.Current.CellLg, ThemeManager.Current.ControlHeightLg);
    }

    [Fact]
    public void Density_RoundTripsThroughThemeState()
    {
        ThemeManager.SetDensity(Density.Spacious);
        var captured = ThemeManager.CaptureState();
        Assert.Equal(Density.Spacious, captured.Density);

        ThemeManager.Apply(new ThemeState { Density = Density.Compact });
        Assert.Equal(Density.Compact, ThemeManager.Density);
    }

    [Fact]
    public void ThemeState_DefaultsToComfortable_WhenAbsent()
    {
        // A pre-density save (no density field) deserializes to a ThemeState with the field default.
        var state = new ThemeState();
        Assert.Equal(Density.Comfortable, state.Density);
    }

    [Fact]
    public void ThemeState_DeserializesAbsentDensity_AsComfortable()
    {
        // The real back-compat load path: a legacy JSON payload that omits the density field must
        // keep the field-initializer default rather than zero-init to Compact.
        var state = JsonSerializer.Deserialize<ThemeState>("{}");
        Assert.Equal(Density.Comfortable, state!.Density);
    }
}
