using Darkraise.Imaging.Testing;
using Xunit;

namespace Darkraise.Imaging.Tests.Verification;

public sealed class ToleranceTableTests
{
    private static ToleranceTable Load()
    {
        var path = Path.Combine(Path.GetTempPath(), $"tol_{Guid.NewGuid():N}.json");
        File.WriteAllText(
            path,
            """
            {
              "schemaVersion": 1,
              "rows": [
                { "id": "blend/normal", "depth": 8,  "basis": "photoshop", "maxPerChannelDelta": 2, "meanDelta": 0.5 },
                { "id": "blend/normal", "depth": 16, "basis": "photoshop", "maxPerChannelDelta": 514, "meanDelta": 128.5 },
                { "id": "adjust/invert", "depth": "both", "basis": "self", "maxPerChannelDelta": 0 }
              ]
            }
            """
        );
        var t = ToleranceTable.Load(path);
        File.Delete(path);
        return t;
    }

    [Fact]
    public void For_ResolvesDepthSpecificRow()
    {
        var spec = Load().For("blend", "normal", BitDepth.Sixteen);
        Assert.Equal(514, spec.MaxPerChannelDelta);
        Assert.Equal(ReferenceBasis.Photoshop, spec.Basis);
    }

    [Fact]
    public void For_BothDepthRow_AnswersEitherDepth()
    {
        var t = Load();
        Assert.Equal(0, t.For("adjust", "invert", BitDepth.Eight).MaxPerChannelDelta);
        Assert.Equal(0, t.For("adjust", "invert", BitDepth.Sixteen).MaxPerChannelDelta);
        Assert.Equal(ReferenceBasis.Self, t.For("adjust", "invert", BitDepth.Eight).Basis);
    }

    [Fact]
    public void For_MissingRow_ThrowsMissingAsset_NeverDefaults()
    {
        Assert.Throws<MissingAssetException>(() => Load().For("blend", "screen", BitDepth.Eight));
    }
}
