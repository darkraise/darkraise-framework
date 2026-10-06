using Darkraise.Imaging.Editor.Panels;
using Darkraise.Imaging.Adjustments;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Panels;

public sealed class AdjustmentFormSpecTests
{
    public static TheoryData<AdjustmentKind> Tier1 => [.. AdjustmentDefaults.Tier1];

    [Theory]
    [MemberData(nameof(Tier1))]
    public void EveryTier1KindHasASpec(AdjustmentKind kind)
    {
        // Invert has no controls at all, and an empty spec is the honest answer for it — but the lookup
        // must still succeed rather than throw.
        var fields = AdjustmentFormSpec.Fields(kind);

        if (kind == AdjustmentKind.Invert)
            Assert.Empty(fields);
        else
            Assert.NotEmpty(fields);
    }

    [Fact]
    public void CurvesOffersTheCurveControlAndItsHistogram()
    {
        var fields = AdjustmentFormSpec.Fields(AdjustmentKind.Curves);

        Assert.Contains(fields, f => f is CurveField);
        Assert.Contains(fields, f => f is HistogramField);
    }

    [Fact]
    public void LevelsOffersItsHistogramUnderlay()
    {
        Assert.Contains(AdjustmentFormSpec.Fields(AdjustmentKind.Levels), f => f is HistogramField);
    }

    /// <summary>
    /// The guard that stops the table drifting from the records it describes. A range typo would be
    /// invisible on screen — a slider that simply stops early, or one that offers a value the engine
    /// rejects on commit. Driving each field to both ends and validating the result is what catches it.
    /// </summary>
    [Theory]
    [MemberData(nameof(Tier1))]
    public void EverySliderRangeIsAcceptedByTheEngineAtBothEnds(AdjustmentKind kind)
    {
        var start = AdjustmentDefaults.For(kind);

        foreach (var field in AdjustmentFormSpec.Fields(kind).OfType<SliderField>())
        {
            Assert.True(field.Min < field.Max, $"{kind}.{field.Label} has an empty range");
            Assert.True(field.Step > 0, $"{kind}.{field.Label} has a non-positive step");

            var atMin = field.Set(start, field.Min);
            var atMax = field.Set(start, field.Max);

            atMin.Validate();
            atMax.Validate();
            Assert.Equal(field.Min, field.Get(atMin), 6);
            Assert.Equal(field.Max, field.Get(atMax), 6);
        }
    }

    [Theory]
    [MemberData(nameof(Tier1))]
    public void EveryFieldReadsBackTheDefaultItStartsFrom(AdjustmentKind kind)
    {
        var start = AdjustmentDefaults.For(kind);

        foreach (var field in AdjustmentFormSpec.Fields(kind).OfType<SliderField>())
        {
            var value = field.Get(start);
            Assert.True(
                value >= field.Min && value <= field.Max,
                $"{kind}.{field.Label} default {value} is outside [{field.Min}, {field.Max}]"
            );
        }
    }

    [Theory]
    [MemberData(nameof(Tier1))]
    public void EverySetterPreservesTheKind(AdjustmentKind kind)
    {
        var start = AdjustmentDefaults.For(kind);

        foreach (var field in AdjustmentFormSpec.Fields(kind).OfType<SliderField>())
            Assert.Equal(kind, field.Set(start, field.Min).Kind);

        foreach (var field in AdjustmentFormSpec.Fields(kind).OfType<CheckField>())
            Assert.Equal(kind, field.Set(start, true).Kind);
    }

    /// <summary>
    /// Levels' cross-field rule: InputWhite must exceed InputBlack, and Validate() throws otherwise. The
    /// form has to clamp at the edit rather than discover this at commit — an exception thrown inside a
    /// live scrub is a crash on a slider drag, which is the worst possible place for one.
    /// </summary>
    [Fact]
    public void LevelsInputBlackClampsBelowInputWhite()
    {
        var levels = AdjustmentFormSpec
            .Fields(AdjustmentKind.Levels)
            .OfType<SliderField>()
            .Single(f => f.Label == "Input black");

        var pushed = levels.Set(AdjustmentDefaults.For(AdjustmentKind.Levels), 1.0);

        pushed.Validate();
        var result = Assert.IsType<LevelsParameters>(pushed);
        Assert.True(result.Composite.InputBlack < result.Composite.InputWhite);
    }

    [Fact]
    public void LevelsInputWhiteClampsAboveInputBlack()
    {
        var fields = AdjustmentFormSpec
            .Fields(AdjustmentKind.Levels)
            .OfType<SliderField>()
            .ToList();
        var black = fields.Single(f => f.Label == "Input black");
        var white = fields.Single(f => f.Label == "Input white");

        var raised = black.Set(AdjustmentDefaults.For(AdjustmentKind.Levels), 0.6);
        var lowered = white.Set(raised, 0.0);

        lowered.Validate();
        var result = Assert.IsType<LevelsParameters>(lowered);
        Assert.True(result.Composite.InputWhite > result.Composite.InputBlack);
    }
}
