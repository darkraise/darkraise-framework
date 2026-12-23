using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text.Json;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Jbig2;
using Darkraise.Imaging.Testing;

namespace Darkraise.Imaging.Tests.Codecs.Jbig2;

// Writes JBIG2 segments field by field and reads the files of conformance/jbig2.
internal static class Jbig2TestStream
{
    public const byte Or = 0;
    public const byte And = 1;
    public const byte Xor = 2;
    public const byte Replace = 4;

    // The corpora: the one in the repository, and the one the nightly run materializes.
    public const string Commit = "jbig2";
    public const string Nightly = "jbig2-full";

    public static byte[] Segment(uint number, int type, uint page, uint[] references, params byte[][] data)
    {
        byte[] body = [.. data.SelectMany(part => part)];
        return [.. Header(number, type, page, references, (uint)body.Length), .. body];
    }

    public static byte[] Header(uint number, int type, uint page, uint[] references, uint length)
    {
        int size =
            number <= 256 ? 1
            : number <= 65536 ? 2
            : 4;
        byte[] count =
            references.Length <= 4
                ? [(byte)(references.Length << 5)]
                : [.. U32(0xE000_0000 | (uint)references.Length), .. new byte[references.Length / 8 + 1]];
        return
        [
            .. U32(number),
            (byte)(page > 255 ? type | 0x40 : type),
            .. count,
            .. references.SelectMany(reference => U32(reference)[(4 - size)..]),
            .. page > 255 ? U32(page) : [(byte)page],
            .. U32(length),
        ];
    }

    // A sequential file that does not give its page count.
    public static byte[] File(params byte[][] segments) =>
        [0x97, 0x4A, 0x42, 0x32, 0x0D, 0x0A, 0x1A, 0x0A, 3, .. segments.SelectMany(segment => segment)];

    // flags: 4 for a black page, 8 times the default operator, 0x40 when regions may use others.
    public static byte[] PageInformation(
        uint number,
        uint page,
        uint width,
        uint height,
        byte flags = 0x40,
        bool striped = false
    ) => Segment(number, 48, page, [], U32(width), U32(height), new byte[8], [flags, (byte)(striped ? 0x80 : 0), 0]);

    public static byte[] EndOfStripe(uint number, uint page, uint row) => Segment(number, 50, page, [], U32(row));

    public static byte[] Region(uint width, uint height, int x, int y, byte op) =>
        [.. U32(width), .. U32(height), .. U32((uint)x), .. U32((uint)y), op];

    // An MMR region has no adaptive pixels, so what follows the flags is all coded data.
    public static byte[] Generic(uint number, uint page, byte[] region, byte[] coded, int type = 38) =>
        Segment(number, type, page, [], region, [1], coded);

    // Refinement template 1, which has no adaptive pixels.
    public static byte[] Refinement(uint number, uint page, uint[] references, byte[] region, byte[] coded, int type = 42) =>
        Segment(number, type, page, references, region, [1], coded);

    // Huffman coding with the standard tables, so without adaptive pixels.
    public static byte[] Symbols(uint number, uint page, uint[] references, uint exported, uint created, params byte[] coded) =>
        Segment(number, 0, page, references, [0, 1], U32(exported), U32(created), coded);

    public static byte[] TextRegion(
        uint number,
        uint page,
        uint[] references,
        byte[] region,
        uint instances,
        params byte[] coded
    ) => Segment(number, 6, page, references, region, [0, 0], U32(instances), coded);

    public static byte[] U32(uint value)
    {
        var bytes = new byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(bytes, value);
        return bytes;
    }

    public static Jbig2Document Open(byte[] file, DecodeLimits? limits = null) =>
        Jbig2Document.Open(file, limits ?? DecodeLimits.Default, CancellationToken.None);

    public static List<Jbig2Segment> ReadSegments(byte[] file) =>
        Jbig2SegmentReader.ReadFile(file, new Jbig2Work(DecodeLimits.Default, CancellationToken.None));

    public static byte[] Case(string name) =>
        System.IO.File.ReadAllBytes(VerificationAssets.Path($"conformance/{Commit}/cases/{name}"));

    public static string Hash(Jbig2Bitmap bitmap) => Convert.ToHexStringLower(SHA256.HashData(bitmap.Data));

    public static IReadOnlyList<Row> Rows(string corpus = Commit)
    {
        using JsonDocument cases = JsonDocument.Parse(
            System.IO.File.ReadAllBytes(VerificationAssets.Path($"conformance/{corpus}/cases.json"))
        );
        return
        [
            .. cases
                .RootElement.GetProperty("cases")
                .EnumerateArray()
                .Select(row => new Row(
                    row.GetProperty("id").GetString()!,
                    Path.GetFileName(row.GetProperty("file").GetString()!),
                    row.GetProperty("fileSha256").GetString()!,
                    row.TryGetProperty("globals", out JsonElement globals) && globals.GetString() is { } name
                        ? Path.GetFileName(name)
                        : null,
                    row.TryGetProperty("refuse", out JsonElement refuse) ? refuse.GetString() : null,
                    row.TryGetProperty("pages", out JsonElement pages)
                        ?
                        [
                            .. pages
                                .EnumerateArray()
                                .Select(page => new RowPage(
                                    page.GetProperty("width").GetInt32(),
                                    page.GetProperty("height").GetInt32(),
                                    page.GetProperty("sha256").GetString()!
                                )),
                        ]
                        : []
                )),
        ];
    }

    internal sealed record Row(string Id, string File, string FileSha256, string? Globals, string? Refuse, RowPage[] Pages)
    {
        // The streams of a PDF image, not a file.
        public bool Embedded => Id.StartsWith("embedded-", StringComparison.Ordinal);

        public Jbig2Document Open() =>
            Embedded
                ? Jbig2Document.OpenEmbedded(
                    Globals is null ? default : Case(Globals),
                    Case(File),
                    DecodeLimits.Default,
                    CancellationToken.None
                )
                : Jbig2TestStream.Open(Case(File));
    }

    internal sealed record RowPage(int Width, int Height, string Sha256);
}
