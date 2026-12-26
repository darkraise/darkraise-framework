using System.Text.Json;
using Darkraise.Imaging.Codecs.Heic.Hevc;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.Heic.Hevc;

// HEIC phase 6: every conformance/hevc stream of the structure group (several slices, dependent slice segments, tiles
// of uniform and explicit sizes, wavefront entry points, slice and tile boundaries left unfiltered, partial CTBs,
// conformance windows, extra slice header bits and a header extension) decodes to the MD5s of its decoded picture hash
// SEI and of its cropped output planes, as HevcConformanceUnfilteredTests counts them.
public sealed class HevcConformanceStructureTests
{
    public static TheoryData<string> Structure() =>
        HevcStreams.Ids("hevc", row => row.GetProperty("group").GetString() == "structure");

    [Theory]
    [MemberData(nameof(Structure))]
    public void The_picture_decodes_to_its_hashes(string id)
    {
        JsonElement row = HevcStreams.Row("hevc", id);
        JsonElement expected = row.GetProperty("pictures")[0];
        HevcPicture picture = HevcConformanceUnfilteredTests.Decode(row);

        JsonElement hash = expected.GetProperty("hash");
        Assert.Equal("md5", hash.GetProperty("type").GetString());
        Assert.Equal(HevcConformanceUnfilteredTests.Planes(hash), HevcConformanceUnfilteredTests.Hashes(picture, cropped: false));
        Assert.Equal(
            HevcConformanceUnfilteredTests.Planes(expected.GetProperty("output")),
            HevcConformanceUnfilteredTests.Hashes(picture, cropped: true)
        );
    }
}
