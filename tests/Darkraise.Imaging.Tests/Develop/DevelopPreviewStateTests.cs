using Darkraise.Imaging.Develop;
using Darkraise.Imaging.Primitives;
using Xunit;

namespace Darkraise.Imaging.Tests.Develop;

public sealed class DevelopPreviewStateTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static DevelopParameters Sharpened =>
        DevelopParameters.Defaults with
        {
            Detail = new DetailSettings
            {
                Sharpening = new SharpeningSettings { Amount = 90, Masking = 20 },
            },
        };

    [Fact]
    public async Task APreviewPost_CarriesTheModeIntoTheState()
    {
        using var h = DevelopTestHarness.SingleLayerDocument(256, 256);
        await using var session = await h.Document.BeginDevelopAsync(Ct);

        await session.UpdateAsync(new DevelopSessionValue(Sharpened, Preview: SharpeningPreview.Masking), Ct);
        Assert.Equal(SharpeningPreview.Masking, h.Document.CurrentRevision.Develop!.Preview);

        await session.UpdateAsync(new DevelopSessionValue(Sharpened), Ct);
        Assert.Equal(SharpeningPreview.None, h.Document.CurrentRevision.Develop!.Preview);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task APreviewPostWithACrop_CarriesTheMode(bool cropMode)
    {
        using var h = DevelopTestHarness.SingleLayerDocument(256, 256);
        var size = h.Document.CurrentRevision.CanvasSize;
        var shift = DevelopCrop.SquareShift(size);
        var whole = new DevelopCrop(0, new RectD(shift.X, shift.Y, size.Width, size.Height));
        await using var session = await h.Document.BeginDevelopAsync(Ct);

        await session.UpdateAsync(new DevelopSessionValue(Sharpened, whole, cropMode, SharpeningPreview.Radius), Ct);

        Assert.Equal(SharpeningPreview.Radius, h.Document.CurrentRevision.Develop!.Preview);
    }

    private static async Task<byte[]> BakeAfterAsync(SharpeningPreview mode)
    {
        using var h = DevelopTestHarness.SingleLayerDocument(256, 256);
        await using var session = await h.Document.BeginDevelopAsync(Ct);
        await session.UpdateAsync(new DevelopSessionValue(Sharpened, Preview: mode), Ct);
        var result = await session.CommitAsync(Ct);
        Assert.True(result.Succeeded, result.Failure?.Message);
        Assert.Equal(SharpeningPreview.None, h.Document.CurrentRevision.Develop!.Preview);
        return DevelopTestHarness.SampleBaseTileOf(h.Document);
    }

    [Theory]
    [InlineData(SharpeningPreview.Amount)]
    [InlineData(SharpeningPreview.Radius)]
    [InlineData(SharpeningPreview.Detail)]
    [InlineData(SharpeningPreview.Masking)]
    public async Task ACommitAfterAPreview_BakesThePhotograph_AndClearsTheMode(SharpeningPreview mode) =>
        Assert.Equal(await BakeAfterAsync(SharpeningPreview.None), await BakeAfterAsync(mode));

    [Fact]
    public async Task ACommitRunOverAPreviewingRevision_DropsTheMode()
    {
        using var h = DevelopTestHarness.SingleLayerDocument(256, 256);
        await using var session = await h.Document.BeginDevelopAsync(Ct);
        await session.UpdateAsync(new DevelopSessionValue(Sharpened, Preview: SharpeningPreview.Masking), Ct);
        Assert.Equal(SharpeningPreview.Masking, h.Document.CurrentRevision.Develop!.Preview);

        var result = await h.Document.ExecuteAsync(new CommitDevelopCommand(Sharpened), ct: Ct);

        Assert.True(result.Succeeded, result.Failure?.Message);
        Assert.Equal(SharpeningPreview.None, h.Document.CurrentRevision.Develop!.Preview);
    }

    [Fact]
    public async Task SavingDuringAPreview_WritesNoPreviewMember()
    {
        using var h = DevelopTestHarness.SingleLayerDocument(256, 256);
        await h.CommitDevelopAsync(Sharpened);
        await using var session = await h.Document.BeginDevelopAsync(Ct);
        await session.UpdateAsync(new DevelopSessionValue(Sharpened, Preview: SharpeningPreview.Masking), Ct);
        string path = h.TempDfpPath();

        await h.SaveAsync(path);

        string section = await DevelopTestHarness.ReadManifestDevelopAsync(path) ?? "";
        Assert.DoesNotContain("preview", section, StringComparison.OrdinalIgnoreCase);
    }
}
