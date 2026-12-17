using System.Security.Cryptography;
using System.Text.Json;
using Darkraise.Imaging.Codecs.Heic.Hevc.Bitstream;
using Darkraise.Imaging.Testing;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.Heic.Hevc;

// A stream's NAL units read in order, and where the first failure happened: "nal" for the unit itself, else the
// stage of the unit that failed (D13's expected stages).
internal sealed record HevcRun(HevcHeaderReader Reader, List<HevcSliceSegment> Segments, Exception? Error, string? Stage);

// The conformance/hevc and conformance/hevc-jctvc rows and their Annex B streams.
internal static class HevcStreams
{
    private static readonly Dictionary<string, JsonDocument> s_corpora = [];

    public static IEnumerable<JsonElement> Cases(string corpus)
    {
        lock (s_corpora)
        {
            if (!s_corpora.TryGetValue(corpus, out JsonDocument? document))
            {
                string path = VerificationAssets.Path(Path.Combine("conformance", corpus, "cases.json"));
                s_corpora[corpus] = document = JsonDocument.Parse(File.ReadAllBytes(path));
            }

            return document.RootElement.GetProperty("cases").EnumerateArray().ToArray();
        }
    }

    public static TheoryData<string> Ids(string corpus, Func<JsonElement, bool> where)
    {
        var ids = new TheoryData<string>();
        foreach (JsonElement row in Cases(corpus).Where(where))
            ids.Add(row.GetProperty("id").GetString()!);
        return ids;
    }

    public static JsonElement Row(string corpus, string id) =>
        Cases(corpus).Single(row => row.GetProperty("id").GetString() == id);

    // A row's stream. hevc-jctvc is materialized by generate.py, never committed: as AvifCorpus.ReadFile rules, its
    // rows skip when the nightly gate is not selected or, with no gate named, when the corpus is absent.
    public static byte[] Read(string corpus, JsonElement row)
    {
        string path = Path.Combine(
            VerificationAssets.Path(Path.Combine("conformance", corpus)),
            row.GetProperty("file").GetString()!
        );
        if (corpus == "hevc")
            return File.ReadAllBytes(
                VerificationAssets.Path(Path.Combine("conformance", corpus, row.GetProperty("file").GetString()!))
            );
        ConformanceGates gates = ConformanceGates.Parse(Environment.GetEnvironmentVariable("DARKRAISE_CONFORMANCE_GATES"));
        if (gates is ConformanceGates.Unknown unknown)
            Assert.Fail($"unknown gate {unknown.Name} in DARKRAISE_CONFORMANCE_GATES");
        if (gates is ConformanceGates.Only only && !only.Gates.Contains(AssetGate.Nightly))
            Assert.Skip("gate nightly not selected");
        if (!File.Exists(path))
        {
            if (gates is ConformanceGates.Only)
                Assert.Fail($"corpus not generated: {corpus}/{row.GetProperty("file").GetString()}");
            Assert.Skip($"corpus not generated: {corpus}");
        }

        byte[] file = File.ReadAllBytes(path);
        Assert.Equal(row.GetProperty("sha256").GetString(), Convert.ToHexStringLower(SHA256.HashData(file)));
        return file;
    }

    // Annex B byte stream, B.2: units between start codes, trailing zero bytes dropped.
    public static List<byte[]> Split(byte[] stream)
    {
        var starts = new List<int>();
        for (int i = 0; i + 2 < stream.Length; i++)
        {
            if (stream[i] == 0 && stream[i + 1] == 0 && stream[i + 2] == 1)
            {
                starts.Add(i + 3);
                i += 2;
            }
        }

        var units = new List<byte[]>();
        for (int k = 0; k < starts.Count; k++)
        {
            int end = k + 1 < starts.Count ? starts[k + 1] - 3 : stream.Length;
            while (end > starts[k] && stream[end - 1] == 0)
                end--;
            units.Add(stream[starts[k]..end]);
        }

        return units;
    }

    // Access units, 7.4.2.4.4: one starts at each slice segment with first_slice_segment_in_pic_flag. Units after a
    // picture's last slice segment belong to it while they are suffix units (end of sequence or bitstream, filler data,
    // suffix SEI); the parameter sets and prefix SEI that follow lead the next access unit.
    public static List<List<byte[]>> AccessUnits(List<byte[]> units)
    {
        var accessUnits = new List<List<byte[]>>();
        List<byte[]>? current = null;
        var pending = new List<byte[]>();
        foreach (byte[] unit in units)
        {
            int type = (unit[0] >> 1) & 63;
            if (HevcNalTypes.IsSlice(type))
            {
                if (current is null || (unit[2] & 0x80) != 0)
                    accessUnits.Add(current = []);
                current.AddRange(pending);
                pending.Clear();
                current.Add(unit);
            }
            else if (current is not null && pending.Count == 0 && type is 36 or 37 or 38 or HevcNalTypes.SuffixSei)
            {
                current.Add(unit);
            }
            else
            {
                pending.Add(unit);
            }
        }

        current?.AddRange(pending);
        return accessUnits;
    }

    public static HevcRun Run(byte[] stream, HevcSyntaxTrace? trace = null)
    {
        var reader = new HevcHeaderReader(trace);
        var segments = new List<HevcSliceSegment>();
        foreach (byte[] bytes in Split(stream))
        {
            HevcNalUnit unit;
            try
            {
                unit = HevcNalUnit.Parse(bytes);
            }
            catch (Exception error)
            {
                return new HevcRun(reader, segments, error, "nal");
            }

            try
            {
                if (reader.Accept(unit, CancellationToken.None) is { } segment)
                    segments.Add(segment);
            }
            catch (Exception error)
            {
                return new HevcRun(reader, segments, error, Stage(unit.Type));
            }
        }

        return new HevcRun(reader, segments, null, null);
    }

    private static string Stage(int type) =>
        type switch
        {
            HevcNalTypes.Vps => "vps",
            HevcNalTypes.Sps => "sps",
            HevcNalTypes.Pps => "pps",
            HevcNalTypes.PrefixSei or HevcNalTypes.SuffixSei => "sei",
            _ when HevcNalTypes.IsSlice(type) => "slice-header",
            _ => $"nal type {type}",
        };
}
