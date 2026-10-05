using System.Text.Json;
using Darkraise.Imaging.Develop;
using Darkraise.Imaging.Tests.Develop;
using Xunit;

namespace Darkraise.Imaging.Tests.Formats;

public sealed class DfpDevelopDetailRoundTripTests
{
    private static DevelopParameters Detailed =>
        DevelopParameters.Defaults with
        {
            Tone = new ToneSettings { ExposureEv = 0.25 },
            Presence = new PresenceSettings
            {
                Vibrance = 10,
                Clarity = 35,
                Dehaze = -20,
            },
            Detail = new DetailSettings
            {
                Sharpening = new SharpeningSettings
                {
                    Amount = 60,
                    Radius = 1.4,
                    Detail = 40,
                    Masking = 15,
                },
                NoiseReduction = new NoiseReductionSettings { Luminance = 30, Color = 25 },
            },
        };

    private static DevelopParameters Plain =>
        DevelopParameters.Defaults with
        {
            Tone = new ToneSettings { ExposureEv = -0.5 },
        };

    private static async Task<JsonElement> SavedParametersAsync(string path)
    {
        string section =
            await DevelopTestHarness.ReadManifestDevelopAsync(path)
            ?? throw new InvalidOperationException("no develop section was written");
        using var doc = JsonDocument.Parse(section);
        return doc.RootElement.GetProperty("parameters").Clone();
    }

    [Fact]
    public async Task DetailClarityAndDehaze_SurviveASaveAndOpen()
    {
        using var h = DevelopTestHarness.SingleLayerDocument(256, 256);
        await h.CommitDevelopAsync(Detailed);
        string path = h.TempDfpPath();
        await h.SaveAsync(path);

        var reopened = await h.OpenAsync(path);

        Assert.Equal(Detailed, reopened.CurrentRevision.Develop!.Parameters);
    }

    [Fact]
    public async Task AnUntouchedDocument_WritesNoNewMembers()
    {
        using var h = DevelopTestHarness.SingleLayerDocument(256, 256);
        await h.CommitDevelopAsync(Plain);
        string path = h.TempDfpPath();
        await h.SaveAsync(path);

        var parameters = await SavedParametersAsync(path);

        Assert.Equal(
            ["whiteBalance", "tone", "presence", "isIdentity"],
            parameters.EnumerateObject().Select(m => m.Name).ToArray()
        );
        Assert.Equal(
            ["vibrance", "saturation"],
            parameters.GetProperty("presence").EnumerateObject().Select(m => m.Name).ToArray()
        );
    }

    [Fact]
    public async Task ResettingDetail_AfterAReopen_RemovesItFromTheFile()
    {
        using var h = DevelopTestHarness.SingleLayerDocument(256, 256);
        await h.CommitDevelopAsync(Detailed);
        string first = h.TempDfpPath();
        await h.SaveAsync(first);

        var reopened = await h.OpenAsync(first);
        await DevelopTestHarness.CommitDevelopOnAsync(reopened, Plain);
        string second = h.TempDfpPath();
        await h.SaveAsync(reopened, second);

        var parameters = await SavedParametersAsync(second);
        Assert.False(parameters.TryGetProperty("detail", out _));
        Assert.False(parameters.GetProperty("presence").TryGetProperty("clarity", out _));
        var again = await h.OpenAsync(second);
        Assert.Equal(Plain, again.CurrentRevision.Develop!.Parameters);
    }
}
