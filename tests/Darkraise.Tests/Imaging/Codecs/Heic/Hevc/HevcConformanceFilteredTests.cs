using System.Text.Json;
using Darkraise.Imaging.Codecs.Heic;
using Darkraise.Imaging.Codecs.Heic.Hevc;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.Heic.Hevc;

// HEIC phase 5: every conformance/hevc stream of the filtered group (deblocking with PPS and slice overrides, chroma QP
// offsets, SAO band and edge at 8 and 10 bits, PCM and bypass CUs exempt from both, 4:0:0) decodes to the MD5s of its
// decoded picture hash SEI and of its cropped output planes, as HevcConformanceUnfilteredTests counts them.
public sealed class HevcConformanceFilteredTests
{
    public static TheoryData<string> Filtered() =>
        HevcStreams.Ids("hevc", row => row.GetProperty("group").GetString() == "filtered");

    [Theory]
    [MemberData(nameof(Filtered))]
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

    // D11's heic.filter-row: each CTB row once in the vertical edge pass, once in the horizontal one, once in SAO.
    [Fact]
    public void The_filters_check_cancellation_once_per_CTB_row_and_pass()
    {
        var rows = new List<long>();
        HeicCheckpoints.Hook = (checkpoint, value) =>
        {
            if (checkpoint == HeicCheckpoint.FilterRow)
                rows.Add(value);
        };
        try
        {
            HevcConformanceUnfilteredTests.Decode(HevcStreams.Row("hevc", "filtered-sao"));
        }
        finally
        {
            HeicCheckpoints.Hook = null;
        }

        // 128x64 in 64x64 CTBs: one row.
        Assert.Equal([0L, 0L, 0L], rows);
    }
}
