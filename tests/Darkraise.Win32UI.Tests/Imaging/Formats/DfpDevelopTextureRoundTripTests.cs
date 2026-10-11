using System.Text.Json;
using Darkraise.Imaging.Develop;
using Darkraise.Imaging.Tests.Develop;
using Xunit;

namespace Darkraise.Imaging.Tests.Formats;

public sealed class DfpDevelopTextureRoundTripTests
{
    private static DevelopParameters Textured =>
        DevelopParameters.Defaults with
        {
            Presence = new PresenceSettings { Texture = 45 },
            Detail = new DetailSettings
            {
                NoiseReduction = new NoiseReductionSettings
                {
                    Luminance = 30,
                    Color = 20,
                    LuminanceDetail = 25,
                    LuminanceContrast = 60,
                    ColorDetail = 35,
                    ColorSmoothness = 75,
                },
            },
        };

    private static DevelopParameters NoiseOnly =>
        DevelopParameters.Defaults with
        {
            Detail = new DetailSettings
            {
                NoiseReduction = new NoiseReductionSettings { Luminance = 30, Color = 20 },
            },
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
    public async Task TextureAndTheSubSliders_SurviveASaveAndOpen()
    {
        using var h = DevelopTestHarness.SingleLayerDocument(256, 256);
        await h.CommitDevelopAsync(Textured);
        string path = h.TempDfpPath();
        await h.SaveAsync(path);

        var reopened = await h.OpenAsync(path);

        Assert.Equal(Textured, reopened.CurrentRevision.Develop!.Parameters);
    }

    [Fact]
    public async Task NoiseReductionAlone_WritesWhatV036Wrote()
    {
        using var h = DevelopTestHarness.SingleLayerDocument(256, 256);
        await h.CommitDevelopAsync(NoiseOnly);
        string path = h.TempDfpPath();
        await h.SaveAsync(path);

        var parameters = await SavedParametersAsync(path);

        Assert.Equal(
            ["luminance", "color"],
            parameters.GetProperty("detail").GetProperty("noiseReduction").EnumerateObject().Select(m => m.Name).ToArray()
        );
        Assert.False(parameters.GetProperty("presence").TryGetProperty("texture", out _));
    }
}
