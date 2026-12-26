using System.Text.Json;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Heic;
using Darkraise.Imaging.Codecs.Heif;
using Darkraise.Imaging.Testing;
using Darkraise.IO;
using Darkraise.IO.Containers;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.Heic;

// D13, A2, ruling 7: HeicCodec's output equals the layer's rule (grids, alpha joined and rescaled, conversion, clean
// aperture) applied to the reference decoder's raw planes, which a decoder standing in for HEVC hands the layer. No
// second library's RGB is compared.
public sealed class HeicCompositionTests
{
    public static TheoryData<string> Decoded() => HeicCorpus.Decoded();

    [Theory]
    [MemberData(nameof(Decoded))]
    public void The_codecs_output_is_the_layers_rule_over_the_reference_planes(string id)
    {
        JsonElement row = HeicCorpus.Row(id);
        byte[] file = HeicCorpus.File(row);
        var mine = new MemoryPixelSink();
        ImageInfo info = new HeicCodec().Decode(ByteSource.FromMemory(file), new DecodeRequest(), mine, CancellationToken.None);

        var reference = new MemoryPixelSink();
        HeicCorpus.Opened opened = HeicCorpus.Open(file, new ReferenceDecoder(row));
        ImageInfo expected = opened.Composer.Compose(new DecodeRequest(), reference, CancellationToken.None);

        Assert.Equal(expected.IccProfile, info.IccProfile);
        Assert.Equal(expected.Exif, info.Exif);
        Assert.Equal(expected.Xmp, info.Xmp);
        Assert.Equal(expected.Warnings, info.Warnings);
        Assert.Equal(
            expected,
            info with
            {
                Warnings = expected.Warnings,
                IccProfile = expected.IccProfile,
                Exif = expected.Exif,
                Xmp = expected.Xmp,
            }
        );
        Assert.Equal(reference.Header!.IccProfile, mine.Header!.IccProfile);
        Assert.Equal(reference.Header, mine.Header with { IccProfile = reference.Header.IccProfile });
        Assert.Equal(reference.Pixels, mine.Pixels);
    }

    // Headers from the HEVC parameter sets, planes from the corpus's raw reference files.
    private sealed class ReferenceDecoder(JsonElement row) : IHeifCodedImageDecoder
    {
        private readonly HevcCodedImageDecoder _headers = new();

        public YuvHeader ReadHeader(
            HeifItem item,
            ReadOnlyMemory<byte> data,
            ReadOnlyMemory<byte> configuration,
            IReadOnlyList<HeifPropertyAssociation> properties,
            HeifDecodeBudget budget,
            CancellationToken cancellationToken
        ) => _headers.ReadHeader(item, data, configuration, properties, budget, cancellationToken);

        public YuvPlanes Decode(
            HeifItem item,
            ReadOnlyMemory<byte> data,
            ReadOnlyMemory<byte> configuration,
            IReadOnlyList<HeifPropertyAssociation> properties,
            HeifDecodeBudget budget,
            CancellationToken cancellationToken
        )
        {
            YuvHeader header = ReadHeader(item, data, configuration, properties, budget, cancellationToken);
            JsonElement entry = HeicCorpus.Item(row, item.Id);
            string[] raw = [.. entry.GetProperty("raw").EnumerateArray().Select(name => name.GetString()!)];
            return new YuvPlanes(
                header.Width,
                header.Height,
                header.Layout,
                header.LumaDepth,
                header.ChromaDepth,
                HeicCorpus.Raw(row, raw[0]),
                raw.Length > 1 ? HeicCorpus.Raw(row, raw[1]) : null,
                raw.Length > 2 ? HeicCorpus.Raw(row, raw[2]) : null,
                header.BitstreamColour,
                header.FullRange
            );
        }
    }
}
