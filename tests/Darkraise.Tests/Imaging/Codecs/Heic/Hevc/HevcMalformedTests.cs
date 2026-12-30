using System.Text.Json;
using Darkraise.Imaging.Codecs.Heic.Hevc;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.Heic.Hevc;

// D11 (A5): each malformed conformance/hevc stream whose fault lies in a NAL unit header, a parameter set, an SEI or a
// slice segment header fails with its expected type at its expected stage, and each whose fault lies in slice data fails
// with its expected type once its picture is decoded.
public sealed class HevcMalformedTests
{
    public static TheoryData<string> HeaderFaults() =>
        HevcStreams.Ids(
            "hevc",
            row =>
                row.GetProperty("group").GetString() == "malformed"
                && Expected(row).GetProperty("stage").GetString() != "slice-data"
        );

    [Theory]
    [MemberData(nameof(HeaderFaults))]
    public void A_header_fault_fails_with_its_type_at_its_stage(string id)
    {
        JsonElement row = HevcStreams.Row("hevc", id);
        HevcRun run = HevcStreams.Run(HevcStreams.Read("hevc", row));

        Exception error = Assert.IsAssignableFrom<Exception>(run.Error);
        Assert.Equal(Expected(row).GetProperty("exception").GetString(), error.GetType().Name);
        Assert.Equal(Expected(row).GetProperty("stage").GetString(), run.Stage);
    }

    public static TheoryData<string> SliceDataFaults() =>
        HevcStreams.Ids(
            "hevc",
            row =>
                row.GetProperty("group").GetString() == "malformed"
                && Expected(row).GetProperty("stage").GetString() == "slice-data"
        );

    // Every header reads, so the fault is the slice data's, and decoding the picture fails with the expected type.
    [Theory]
    [MemberData(nameof(SliceDataFaults))]
    public void A_slice_data_fault_fails_with_its_type(string id)
    {
        JsonElement row = HevcStreams.Row("hevc", id);
        Assert.Null(HevcStreams.Run(HevcStreams.Read("hevc", row)).Error);

        Exception? error = Record.Exception(() => HevcConformanceUnfilteredTests.Decode(row));
        Assert.NotNull(error);
        Assert.Equal(Expected(row).GetProperty("exception").GetString(), error.GetType().Name);
    }

    private static JsonElement Expected(JsonElement row) => row.GetProperty("expected");

    // A picture of one CTB (unfiltered-tiny), then structure-slices' parameter sets under the same ids and its second
    // slice segment, at CTB address 5: the segment parses against the new PPS but belongs to the old picture.
    [Fact]
    public void Parameter_sets_sent_again_inside_a_picture_are_malformed()
    {
        List<byte[]> tiny = HevcStreams.Split(HevcStreams.Read("hevc", HevcStreams.Row("hevc", "unfiltered-tiny")));
        List<byte[]> slices = HevcStreams.Split(HevcStreams.Read("hevc", HevcStreams.Row("hevc", "structure-slices")));
        static int Type(byte[] unit) => (unit[0] >> 1) & 63;
        byte[][] units =
        [
            .. tiny.Where(unit => Type(unit) is 32 or 33 or 34),
            tiny.First(unit => Type(unit) < 32),
            .. slices.Where(unit => Type(unit) is 33 or 34),
            slices.Where(unit => Type(unit) < 32).ElementAt(1),
        ];

        MalformedFileException error = Assert.Throws<MalformedFileException>(() =>
            new HevcDecoder().DecodePicture(units.Select(unit => (ReadOnlyMemory<byte>)unit), CancellationToken.None)
        );
        Assert.Contains("parameter sets change", error.Message, StringComparison.Ordinal);
    }
}
