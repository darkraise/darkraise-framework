using System.Text.Json;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.Heic.Hevc;

// D11 (A5): each malformed conformance/hevc stream whose fault lies in a NAL unit header, a parameter set, an SEI or a
// slice segment header fails with its expected type at its expected stage. The slice-data faults are HEIC phase 4b's.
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

    private static JsonElement Expected(JsonElement row) => row.GetProperty("expected");
}
