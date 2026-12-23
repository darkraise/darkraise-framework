using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using Darkraise.Imaging.Codecs.Heic.Hevc.Encoding;
using Darkraise.Imaging.Testing;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.Heic.Encoding;

// One row of conformance/heic-encode/encode.json. Width and Height are the source's, CodedWidth and CodedHeight the planes';
// Source is a PNG of avif-encode, or "smooth", which has planes alone.
internal sealed record HeicEncodeCase(
    string Id,
    string Source,
    int Depth,
    bool HasChroma,
    int Qp,
    HevcSearchEffort Effort,
    int Width,
    int Height,
    int CodedWidth,
    int CodedHeight,
    string Planes,
    string Stream,
    string Reconstruction,
    string? Ctus
)
{
    internal HevcEncoderSettings Settings => new(Depth, Qp, Effort);
}

// The corpus tools/conformance/heic_encode_generate.py writes from Kvazaar 2.3.1.
internal static class HeicEncodeCorpus
{
    private static readonly Lazy<JsonElement> s_document = new(() =>
    {
        using JsonDocument document = JsonDocument.Parse(File.ReadAllBytes(PathOf("encode.json")));
        return document.RootElement.Clone();
    });

    private static readonly Lazy<IReadOnlyList<HeicEncodeCase>> s_cases = new(() =>
        [.. s_document.Value.GetProperty("cases").EnumerateArray().Select(Read)]
    );

    internal static IReadOnlyList<HeicEncodeCase> Cases => s_cases.Value;

    // The files of kernel records, with the bit depth of their samples.
    internal static IReadOnlyList<(string File, int Depth)> Kernels =>
        [
            .. s_document
                .Value.GetProperty("kernels")
                .EnumerateArray()
                .Select(e => (e.GetProperty("file").GetString()!, e.GetProperty("depth").GetInt32())),
        ];

    internal static HeicEncodeCase Case(string id) => Cases.Single(c => c.Id == id);

    internal static TheoryData<string> Ids(Func<HeicEncodeCase, bool> where)
    {
        var ids = new TheoryData<string>();
        foreach (HeicEncodeCase row in Cases.Where(where))
            ids.Add(row.Id);
        return ids;
    }

    internal static string PathOf(string relative) =>
        VerificationAssets.Path(Path.Combine("conformance", "heic-encode", relative));

    // The planes the case is coded from.
    internal static HevcEncoderInput Input(HeicEncodeCase row)
    {
        int luma = row.CodedWidth * row.CodedHeight;
        ushort[] samples = Samples(row.Planes, row.Depth);
        Assert.Equal(row.HasChroma ? luma * 3 / 2 : luma, samples.Length);
        return HevcEncoderInput.Whole(
            row.CodedWidth,
            row.CodedHeight,
            samples[..luma],
            row.HasChroma ? samples[luma..(luma * 5 / 4)] : null,
            row.HasChroma ? samples[(luma * 5 / 4)..] : null
        );
    }

    // The straight alpha plane libavif makes of alpha.png, at an even width and height.
    internal static (int Width, int Height, ushort[] Samples) Alpha(int depth)
    {
        JsonElement entry = s_document
            .Value.GetProperty("alpha")
            .EnumerateArray()
            .Single(e => e.GetProperty("depth").GetInt32() == depth);
        return (
            entry.GetProperty("codedWidth").GetInt32(),
            entry.GetProperty("codedHeight").GetInt32(),
            Samples(entry.GetProperty("planes").GetString()!, depth)
        );
    }

    // A references/*.yuv file: a byte a sample at 8 bits, two little-endian ones above.
    internal static ushort[] Samples(string file, int depth)
    {
        byte[] bytes = File.ReadAllBytes(PathOf(file));
        return depth == 8 ? [.. bytes.Select(b => (ushort)b)] : MemoryMarshal.Cast<byte, ushort>(bytes).ToArray();
    }

    // The VPS, SPS, PPS and slice NAL units Kvazaar wrote, without start codes.
    internal static IReadOnlyList<byte[]> Units(HeicEncodeCase row)
    {
        byte[] stream = File.ReadAllBytes(PathOf(row.Stream));
        var units = new List<byte[]>();
        int at = StartCode(stream, 0);
        while (at < stream.Length)
        {
            int next = StartCode(stream, at + 3);
            units.Add(stream.AsSpan((at + 3)..next).TrimEnd((byte)0).ToArray());
            at = next;
        }

        Assert.Equal([32, 33, 34, 19], units.Select(unit => (unit[0] >> 1) & 63));
        return units;
    }

    // The slice NAL unit the encoder must write.
    internal static byte[] Slice(HeicEncodeCase row) => Units(row)[3];

    // The SHA-256 of decoded planes in the corpus's layout, cropped to the coded size, for the case's Reconstruction.
    internal static string Hash(HeicEncodeCase row, params ReadOnlySpan<(ushort[] Samples, int Stride)> planes)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        for (int c = 0; c < planes.Length; c++)
        {
            int width = c == 0 ? row.CodedWidth : row.CodedWidth / 2;
            int height = c == 0 ? row.CodedHeight : row.CodedHeight / 2;
            for (int y = 0; y < height; y++)
            {
                ReadOnlySpan<ushort> line = planes[c].Samples.AsSpan(y * planes[c].Stride, width);
                hash.AppendData(row.Depth == 8 ? [.. line.ToArray().Select(s => (byte)s)] : MemoryMarshal.AsBytes(line));
            }
        }

        return Convert.ToHexStringLower(hash.GetHashAndReset());
    }

    private static int StartCode(ReadOnlySpan<byte> stream, int from)
    {
        int found = stream[from..].IndexOf([(byte)0, (byte)0, (byte)1]);
        return found < 0 ? stream.Length : from + found;
    }

    private static HeicEncodeCase Read(JsonElement row) =>
        new(
            row.GetProperty("id").GetString()!,
            row.GetProperty("source").GetString()!,
            row.GetProperty("depth").GetInt32(),
            row.GetProperty("chroma").GetInt32() == 420,
            row.GetProperty("qp").GetInt32(),
            row.GetProperty("speed").GetString() == "fast" ? HevcSearchEffort.Fast : HevcSearchEffort.Slow,
            row.GetProperty("width").GetInt32(),
            row.GetProperty("height").GetInt32(),
            row.GetProperty("codedWidth").GetInt32(),
            row.GetProperty("codedHeight").GetInt32(),
            row.GetProperty("planes").GetString()!,
            row.GetProperty("stream").GetString()!,
            row.GetProperty("reconstruction").GetString()!,
            row.TryGetProperty("ctus", out JsonElement ctus) ? ctus.GetString() : null
        );
}
