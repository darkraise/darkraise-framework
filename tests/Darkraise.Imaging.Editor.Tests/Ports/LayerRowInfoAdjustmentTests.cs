using Darkraise.Imaging.Editor.Ports;
using Darkraise.Imaging.Adjustments;
using Darkraise.Imaging.Documents;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Ports;

public sealed class LayerRowInfoAdjustmentTests
{
    private static LayerRowInfo Row(
        AdjustmentKind? kind = null,
        AdjustmentParameters? parameters = null
    ) =>
        new(
            new LayerId(7),
            LayerId.Root,
            0,
            "row",
            true,
            1f,
            BlendMode.Normal,
            LayerLocks.None,
            HasMask: false,
            ClipsToBelow: false,
            EffectCount: 0,
            IsGroup: false,
            Adjustment: kind,
            Parameters: parameters
        );

    [Fact]
    public void APlainRowIsNotAnAdjustment()
    {
        var row = Row();

        Assert.Null(row.Adjustment);
        Assert.Null(row.Parameters);
        Assert.False(row.IsAdjustment);
    }

    [Fact]
    public void AnAdjustmentRowCarriesItsKindAndParameters()
    {
        var parameters = new BrightnessContrastParameters(12, -4);

        var row = Row(AdjustmentKind.BrightnessContrast, parameters);

        Assert.True(row.IsAdjustment);
        Assert.Equal(AdjustmentKind.BrightnessContrast, row.Adjustment);
        Assert.Same(parameters, row.Parameters);
    }

    /// <summary>
    /// IsAdjustment reads the kind, not the parameters. A row that somehow carried parameters without a
    /// kind is malformed, and treating it as an adjustment would send the panel looking for a form spec
    /// it has no key for.
    /// </summary>
    [Fact]
    public void IsAdjustmentFollowsTheKind()
    {
        Assert.False(Row(parameters: new InvertParameters()).IsAdjustment);
        Assert.True(Row(AdjustmentKind.Invert, new InvertParameters()).IsAdjustment);
    }
}
