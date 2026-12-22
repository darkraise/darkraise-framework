using System.Text.Json;
using Darkraise.Imaging.Codecs.Heic.Hevc;
using Darkraise.Imaging.Codecs.Heic.Hevc.Syntax;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.Heic.Hevc;

// HEIC phase 4b: syntax-trace.json holds, for each conformance/hevc case cases.json marks "trace": N, the patched
// reference decoder's trace of the CTU layer up to the N+1th CTU; the decoder's own trace of the same stream reads
// the same elements with the same values, line by line.
public sealed class HevcSyntaxTraceTests
{
    public static TheoryData<string> Cases()
    {
        var ids = new TheoryData<string>();
        foreach (JsonElement vector in HevcVectors.Load("syntax-trace"))
            ids.Add(vector.GetProperty("id").GetString()!);
        return ids;
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void The_first_CTUs_read_as_the_reference_decoder_reads_them(string id)
    {
        JsonElement vector = HevcVectors.Load("syntax-trace").Single(v => v.GetProperty("id").GetString() == id);
        JsonElement row = HevcStreams.Row("hevc", id);
        Assert.Equal(row.GetProperty("sha256").GetString(), vector.GetProperty("sha256").GetString());
        int ctus = vector.GetProperty("ctus").GetInt32();
        string[] expected = [.. vector.GetProperty("trace").EnumerateArray().Select(line => line.GetString()!)];

        var trace = new HevcCtuTrace();
        new HevcDecoder { Trace = trace }.DecodePicture(
            HevcStreams.Split(HevcStreams.Read("hevc", row)).Select(unit => (ReadOnlyMemory<byte>)unit),
            CancellationToken.None
        );
        string[] actual = FirstCtus(trace.Lines, ctus);

        for (int i = 0; i < Math.Min(expected.Length, actual.Length); i++)
        {
            if (expected[i] != actual[i])
                Assert.Fail($"line {i}: expected '{expected[i]}', read '{actual[i]}' (after '{(i > 0 ? expected[i - 1] : "")}')");
        }

        Assert.Equal(expected.Length, actual.Length);
    }

    [Fact]
    public void Every_traced_element_kind_is_compared()
    {
        string[] kinds =
        [
            .. HevcVectors
                .Load("syntax-trace")
                .SelectMany(vector => vector.GetProperty("trace").EnumerateArray())
                .Select(line => line.GetString()!.Split(' ')[0])
                .Distinct()
                .Order(StringComparer.Ordinal),
        ];
        Assert.Equal(
            [
                "IntraPredModeY",
                "cbf",
                "coeffs",
                "ctu",
                "cu_qp_delta",
                "cu_transquant_bypass_flag",
                "end_of_slice_segment_flag",
                "intra_chroma_pred_mode",
                "last_sig_coeff",
                "mpm_idx",
                "part_mode",
                "pcm_flag",
                "pcm_sample",
                "prev_intra_luma_pred_flag",
                "rem_intra_luma_pred_mode",
                "sao",
                "slice_segment",
                "split_cu_flag",
                "split_transform_flag",
                "transform_skip_flag",
            ],
            kinds
        );
    }

    // The lines before the ctus+1th "ctu" line, as hevc_vectors.py cuts the reference trace.
    private static string[] FirstCtus(List<string> lines, int ctus)
    {
        int seen = 0;
        var kept = new List<string>();
        foreach (string line in lines)
        {
            if (line.StartsWith("ctu ", StringComparison.Ordinal) && ++seen > ctus)
                break;
            kept.Add(line);
        }

        return [.. kept];
    }
}
