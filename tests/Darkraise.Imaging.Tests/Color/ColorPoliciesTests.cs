using Darkraise.Imaging;
using Darkraise.Imaging.Color;
using Xunit;

namespace Darkraise.Imaging.Tests.Color;

public sealed class ColorPoliciesTests
{
    private static readonly ColorProfileId Working = ColorProfileId.SRgb;
    private static readonly ColorProfileId Embedded = new("Adobe RGB (1998) compatible");

    [Theory]
    [InlineData(ImportColorPolicy.PreserveEmbedded)]
    [InlineData(ImportColorPolicy.ConvertToWorking)]
    [InlineData(ImportColorPolicy.DiscardEmbedded)]
    public void PlanImport_UntaggedFile_AlwaysAssumesWorkingWithoutConversionOrWarning(
        ImportColorPolicy policy
    )
    {
        var decision = ColorPolicies.PlanImport(embedded: null, Working, policy);

        Assert.Equal(Working, decision.Working);
        Assert.False(decision.NeedsConversion);
        Assert.Null(decision.Warning);
    }

    [Fact]
    public void PlanImport_TaggedFile_PreserveEmbedded_KeepsEmbeddedProfileUnconverted()
    {
        var decision = ColorPolicies.PlanImport(
            Embedded,
            Working,
            ImportColorPolicy.PreserveEmbedded
        );

        Assert.Equal(Embedded, decision.Working);
        Assert.False(decision.NeedsConversion);
        Assert.Null(decision.Warning);
    }

    [Fact]
    public void PlanImport_TaggedFile_ConvertToWorking_ConvertsWithoutWarning()
    {
        var decision = ColorPolicies.PlanImport(
            Embedded,
            Working,
            ImportColorPolicy.ConvertToWorking
        );

        Assert.Equal(Working, decision.Working);
        Assert.True(decision.NeedsConversion);
        Assert.Null(decision.Warning);
    }

    [Fact]
    public void PlanImport_TaggedFile_DiscardEmbedded_AssumesWorkingAndWarnsNamingBothProfiles()
    {
        var decision = ColorPolicies.PlanImport(
            Embedded,
            Working,
            ImportColorPolicy.DiscardEmbedded
        );

        Assert.Equal(Working, decision.Working);
        Assert.False(decision.NeedsConversion);
        Assert.NotNull(decision.Warning);
        Assert.Equal(ImportWarningKind.ProfileDiscarded, decision.Warning!.Kind);
        Assert.Contains(Embedded.Name, decision.Warning.Message, StringComparison.Ordinal);
        Assert.Contains(Working.Name, decision.Warning.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(ImportColorPolicy.PreserveEmbedded)]
    [InlineData(ImportColorPolicy.ConvertToWorking)]
    [InlineData(ImportColorPolicy.DiscardEmbedded)]
    public void PlanImport_EmbeddedEqualsWorking_NeverNeedsConversion(ImportColorPolicy policy)
    {
        var decision = ColorPolicies.PlanImport(Working, Working, policy);

        Assert.False(decision.NeedsConversion);
    }

    [Fact]
    public void PlanImport_EmbeddedEqualsWorking_DiscardEmbedded_ProducesNoWarning()
    {
        var decision = ColorPolicies.PlanImport(
            Working,
            Working,
            ImportColorPolicy.DiscardEmbedded
        );

        Assert.Null(decision.Warning);
    }

    [Fact]
    public void PlanExport_ConvertToSRgb_FromNonSRgbDocument_TargetsSRgbAndNeedsConversion()
    {
        var decision = ColorPolicies.PlanExport(Embedded, ExportColorMode.ConvertToSRgb);

        Assert.Equal(ColorProfileId.SRgb, decision.Target);
        Assert.True(decision.NeedsConversion);
    }

    [Fact]
    public void PlanExport_ConvertToSRgb_FromSRgbDocument_NeedsNoConversion()
    {
        var decision = ColorPolicies.PlanExport(ColorProfileId.SRgb, ExportColorMode.ConvertToSRgb);

        Assert.Equal(ColorProfileId.SRgb, decision.Target);
        Assert.False(decision.NeedsConversion);
    }

    [Fact]
    public void PlanExport_KeepWorkingProfile_TargetsDocumentProfileWithoutConversion()
    {
        var decision = ColorPolicies.PlanExport(Embedded, ExportColorMode.KeepWorkingProfile);

        Assert.Equal(Embedded, decision.Target);
        Assert.False(decision.NeedsConversion);
    }
}
