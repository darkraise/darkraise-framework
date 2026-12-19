using System.Text.Json;
using Darkraise.Imaging.Codecs.Heic.Hevc.Bitstream;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.Heic.Hevc;

// HEIC phase 2: every conformance/hevc stream's parameter sets and slice segment headers read to the values the
// reference decoder's trace recorded in cases.json, element by element in order, and its decoded picture hash SEI to
// the recorded hash; every hevc-jctvc stream's headers read (nightly, once materialized).
public sealed class ParameterSetTests
{
    public static TheoryData<string> Traced() => HevcStreams.Ids("hevc", row => row.TryGetProperty("parameterSets", out _));

    public static TheoryData<string> Jctvc() => HevcStreams.Ids("hevc-jctvc", _ => true);

    [Theory]
    [MemberData(nameof(Traced))]
    public void Headers_read_to_the_traced_values(string id)
    {
        JsonElement row = HevcStreams.Row("hevc", id);
        var trace = new HevcSyntaxTrace();
        HevcRun run = HevcStreams.Run(HevcStreams.Read("hevc", row), trace);
        Assert.Null(run.Error);

        JsonElement sets = row.GetProperty("parameterSets");
        foreach (string kind in new[] { "vps", "sps", "pps" })
            Assert.Equal(Expected(sets.GetProperty(kind)), Actual(trace, kind));
        Assert.Equal(Expected(row.GetProperty("sliceHeaders")), Actual(trace, "slice"));
    }

    [Theory]
    [MemberData(nameof(Traced))]
    public void The_picture_hash_SEI_reads_to_the_recorded_hash(string id)
    {
        JsonElement row = HevcStreams.Row("hevc", id);
        HevcRun run = HevcStreams.Run(HevcStreams.Read("hevc", row));
        JsonElement expected = row.GetProperty("pictures")[0].GetProperty("hash");

        HevcPictureHash hash = Assert.IsType<HevcPictureHash>(run.Reader.PictureHash);
        Assert.Equal(expected.GetProperty("type").GetString(), hash.Type.ToString().ToLowerInvariant());
        string[] components = [.. expected.EnumerateObject().Where(p => p.Name != "type").Select(p => p.Value.GetString()!)];
        Assert.Equal(components, hash.Components.Select(Convert.ToHexStringLower));
    }

    [Theory]
    [MemberData(nameof(Jctvc))]
    public void Every_jctvc_stream_s_headers_read(string id)
    {
        JsonElement row = HevcStreams.Row("hevc-jctvc", id);
        HevcRun run = HevcStreams.Run(HevcStreams.Read("hevc-jctvc", row));
        Assert.Null(run.Error);
        Assert.Equal(row.GetProperty("pictures").GetArrayLength(), run.Segments.Count(segment => segment.FirstInPicture));
    }

    // One line per unit: each element name with its values, in the order first read.
    private static string Expected(JsonElement units) =>
        string.Join(
            "\n",
            units.EnumerateArray().Select(unit => Line(unit.EnumerateObject().Select(p => (p.Name, Values(p.Value)))))
        );

    private static string Actual(HevcSyntaxTrace trace, string kind) =>
        string.Join(
            "\n",
            trace
                .Sections.Where(section => section.Kind == kind)
                .Select(section =>
                    Line(
                        section
                            .Elements.GroupBy(element => element.Name)
                            .Select(group => (group.Key, group.Select(element => element.Value).ToArray()))
                    )
                )
        );

    private static long[] Values(JsonElement value) =>
        value.ValueKind == JsonValueKind.Array ? [.. value.EnumerateArray().Select(v => v.GetInt64())] : [value.GetInt64()];

    private static string Line(IEnumerable<(string Name, long[] Values)> elements) =>
        string.Join("; ", elements.Select(e => $"{e.Name}={string.Join(",", e.Values)}"));
}
