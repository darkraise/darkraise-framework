namespace Darkraise.Tests.Win32UI;

using System.Text.Json;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class DensityTests
{
    public DensityTests() => ThemeManager.Initialize();

    [Fact]
    public void Comfortable_ReproducesHistoricalLiterals()
    {
        var m = DensityMetrics.For(Density.Comfortable);

        Assert.Equal(4, m.SpacingXs);
        Assert.Equal(8, m.SpacingSm);
        Assert.Equal(12, m.SpacingMd);
        Assert.Equal(16, m.SpacingLg);
        Assert.Equal(24, m.SpacingXl);
        Assert.Equal(32, m.Cell);
        Assert.Equal(28, m.CellSm);
        Assert.Equal(40, m.CellLg);
        Assert.Equal(16, m.ContainerPadding);
        Assert.Equal(6, m.RowPaddingY);
        Assert.Equal(8, m.StackGap);
        Assert.Equal(14f, m.FontSizeMd);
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
