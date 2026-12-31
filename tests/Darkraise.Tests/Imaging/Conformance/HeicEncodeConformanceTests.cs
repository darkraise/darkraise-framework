using Darkraise.Imaging.Codecs.Heic.Encoding;
using Darkraise.Imaging.Codecs.Heic.Hevc.Encoding;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Tests.Codecs.Heic.Encoding;
using Darkraise.Imaging.Tests.Codecs.Heic.Encoding.Files;
using Xunit;

namespace Darkraise.Imaging.Tests.Conformance;

// conformance/heic-encode from the source picture to the slice: libavif's planes of avif-encode's pictures, and
// Kvazaar's slice of every case.
[Trait("Category", "Conformance")]
public sealed class HeicEncodeConformanceTests
{
    private const string AssetId = "conformance.heic-encode";
    private const string SourcesAssetId = "conformance.avif-encode";

    public static TheoryData<string> Cases() => HeicEncodeCorpus.Ids(_ => true);

    // The smooth picture has no source file: its planes are a formula's. A 4:0:0 case of a colour source has its luma.
    [Theory]
    [MemberData(nameof(Cases))]
    public void Planes_and_slice(string id)
    {
        HeicEncodeCase row = HeicEncodeCorpus.Case(id);
        CorpusGate.SkipOrFail(AssetId, HeicEncodeCorpus.PathOf, row.Planes, row.Stream);
        HevcEncoderInput input = HeicEncodeCorpus.Input(row);
        if (row.Source != "smooth")
        {
            HeicPlanes planes = Planes(row.Source, row.Depth);
            Assert.Equal((input.Width, input.Height), (planes.Width, planes.Height));
            Assert.Equal(input.Y, planes.Y);
            if (row.HasChroma)
            {
                Assert.Equal(input.Cb, planes.Cb);
                Assert.Equal(input.Cr, planes.Cr);
            }
        }

        byte[] slice = HevcPictureEncoder.Encode(input, row.Settings, CancellationToken.None).Slice;

        Assert.Equal(HeicEncodeCorpus.Slice(row), slice);
    }

    [Theory]
    [InlineData(8)]
    [InlineData(10)]
    public void Alpha_plane(int depth)
    {
        CorpusGate.SkipOrFail(AssetId, HeicEncodeCorpus.PathOf, $"references/alpha-{depth}-alpha.yuv");
        (int width, int height, ushort[] expected) = HeicEncodeCorpus.Alpha(depth);

        HeicPlanes planes = Planes("alpha", depth);

        Assert.Equal((width, height), (planes.Width, planes.Height));
        Assert.Equal(expected, planes.Alpha);
    }

    private static HeicPlanes Planes(string source, int depth)
    {
        CorpusGate.SkipOrFail(SourcesAssetId, AvifEncodeCorpus.Path, $"sources/{source}.png");
        using PixelBuffer picture = HeicStills.Source(source);
        return HeicStillEncoder.ToPlanes(picture, depth, CancellationToken.None);
    }
}
