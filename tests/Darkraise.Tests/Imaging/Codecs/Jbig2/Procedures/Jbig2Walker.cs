using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text.Json;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Jbig2;
using Darkraise.Imaging.Testing;

namespace Darkraise.Tests.Imaging.Codecs.Jbig2.Procedures;

// Takes the segments of a well-formed sequential .jb2 file one after another to the decoding procedures and draws the
// regions on the page: enough of clause 7 for the corpus files that try the procedures, without the codec's own segment
// layer and without a check of any header.
internal sealed class Jbig2Walker(Jbig2Work work)
{
    private readonly Dictionary<uint, object> _results = [];
    private Jbig2Bitmap? _page;

    public Jbig2Work Work { get; set; } = work;

    // What becomes of the data a procedure is given, past the header it is described in.
    public Func<ReadOnlyMemory<byte>, ReadOnlyMemory<byte>> Body { get; set; } = data => data;

    // One segment as the file holds it.
    internal sealed record Segment(uint Number, int Type, uint[] References, ReadOnlyMemory<byte> Data);

    public static string CasesPath => VerificationAssets.Path("conformance/jbig2/cases.json");

    public static byte[] ReadCase(string id) => File.ReadAllBytes(VerificationAssets.Path($"conformance/jbig2/cases/{id}.jb2"));

    // The one-page sequential cases whose id begins with a prefix, with the page's recorded hash.
    public static IEnumerable<(string Id, int Width, int Height, string Sha256)> Cases(params string[] prefixes)
    {
        using JsonDocument document = JsonDocument.Parse(File.ReadAllBytes(CasesPath));
        foreach (JsonElement row in document.RootElement.GetProperty("cases").EnumerateArray())
        {
            string id = row.GetProperty("id").GetString()!;
            if (
                prefixes.Any(prefix => id.StartsWith(prefix, StringComparison.Ordinal))
                && row.TryGetProperty("pages", out var pages)
            )
            {
                JsonElement page = pages.EnumerateArray().Single();
                yield return (
                    id,
                    page.GetProperty("width").GetInt32(),
                    page.GetProperty("height").GetInt32(),
                    page.GetProperty("sha256").GetString()!
                );
            }
        }
    }

    public static string Hash(Jbig2Bitmap bitmap) => Convert.ToHexStringLower(SHA256.HashData(bitmap.Data));

    public static Jbig2Bitmap DecodePage(
        ReadOnlyMemory<byte> file,
        DecodeLimits? limits = null,
        CancellationToken token = default
    )
    {
        var walker = new Jbig2Walker(new Jbig2Work(limits ?? DecodeLimits.Default, token));
        foreach (Segment segment in Segments(file))
        {
            walker.Decode(segment);
        }

        return walker._page!;
    }

    public static IEnumerable<Segment> Segments(ReadOnlyMemory<byte> file)
    {
        int at = (file.Span[8] & 2) != 0 ? 9 : 13;
        while (at < file.Length)
        {
            uint number = U32(file, at);
            byte flags = file.Span[at + 4];
            at += 5;
            int count = file.Span[at] >> 5;
            if (count == 7)
            {
                count = (int)(U32(file, at) & 0x1FFFFFFF);
                at += 4 + (count / 8) + 1;
            }
            else
            {
                at++;
            }

            int size =
                number <= 256 ? 1
                : number <= 65536 ? 2
                : 4;
            var references = new uint[count];
            for (int i = 0; i < count; i++, at += size)
            {
                references[i] =
                    size == 1 ? file.Span[at]
                    : size == 2 ? U16(file, at)
                    : U32(file, at);
            }

            at += (flags & 0x40) != 0 ? 4 : 1;
            int length = (int)U32(file, at);
            at += 4;
            yield return new Segment(number, flags & 63, references, file.Slice(at, length));
            at += length;
        }
    }

    // What the segment decodes to: a bitmap, a dictionary, patterns, a table or, for the page's own segments, null.
    public object? Decode(Segment segment)
    {
        ReadOnlyMemory<byte> data = segment.Data;
        switch (segment.Type)
        {
            case 0:
                return Keep(
                    segment,
                    Jbig2Procedures.SymbolDictionary(SymbolDictionary(segment, out int symbols), Body(data[symbols..]), Work)
                );
            case 16:
                var patterns = new Jbig2PatternParameters(
                    data.Span[1],
                    data.Span[2],
                    U32(data, 3) + 1L,
                    (data.Span[0] & 1) != 0,
                    (data.Span[0] >> 1) & 3
                );
                return Keep(segment, Jbig2Procedures.Patterns(patterns, Body(data[7..]), Work));
            case 48:
                _page = new Jbig2Bitmap((int)U32(data, 0), (int)U32(data, 4));
                _page.Fill((data.Span[16] & 4) != 0);
                return null;
            case 53:
                return Keep(segment, Jbig2HuffmanTable.Read(Body(data).Span, Work));
            case 49 or 50 or 51 or 62:
                return null;
        }

        Jbig2Bitmap region = Region(segment);
        if (segment.Type is 4 or 20 or 36 or 40)
        {
            return Keep(segment, region);
        }

        _page!.Compose(region, (int)U32(data, 8), (int)U32(data, 12), (Jbig2Operator)(data.Span[16] & 7));
        return region;
    }

    public Jbig2Bitmap Region(Segment segment)
    {
        ReadOnlyMemory<byte> data = segment.Data;
        int width = (int)U32(data, 0);
        int height = (int)U32(data, 4);
        byte flags = data.Span[17];
        int body;
        switch (segment.Type)
        {
            case 4 or 6 or 7:
                return Jbig2Procedures.Text(Text(segment, width, height, out body), Body(data[body..]), Work);
            case 20 or 22 or 23:
                var halftone = new Jbig2HalftoneParameters
                {
                    Width = width,
                    Height = height,
                    Mmr = (flags & 1) != 0,
                    Template = (flags >> 1) & 3,
                    Skip = (flags & 8) != 0,
                    Operator = (Jbig2Operator)((flags >> 4) & 7),
                    Black = (flags & 0x80) != 0,
                    GridWidth = U32(data, 18),
                    GridHeight = U32(data, 22),
                    X = (int)U32(data, 26),
                    Y = (int)U32(data, 30),
                    VectorX = (int)U16(data, 34),
                    VectorY = (int)U16(data, 36),
                    Patterns = Referred<IReadOnlyList<Jbig2Bitmap>>(segment).Single(),
                };
                return Jbig2Procedures.Halftone(halftone, Body(data[38..]), Work);
            case 36 or 38 or 39:
                Jbig2GenericParameters generic = Generic(segment, out body);
                return Jbig2Procedures.Generic(generic, Body(data[body..]), Work);
            default:
                Jbig2Bitmap? reference = Referred<Jbig2Bitmap>(segment).SingleOrDefault();
                if (reference is null)
                {
                    reference = new Jbig2Bitmap(width, height);
                    reference.Compose(_page!, -(int)U32(data, 8), -(int)U32(data, 12), Jbig2Operator.Replace);
                }

                Jbig2At[] adaptive = (flags & 1) == 0 ? Adaptive(data, 18, 2) : [];
                return Jbig2Procedures.Refinement(
                    new Jbig2RefinementParameters(reference, flags & 1, (flags & 2) != 0, adaptive),
                    Body(data[(18 + (2 * adaptive.Length))..]),
                    Work
                );
        }
    }

    public static Jbig2GenericParameters Generic(Segment segment, out int body)
    {
        ReadOnlyMemory<byte> data = segment.Data;
        byte flags = data.Span[17];
        bool mmr = (flags & 1) != 0;
        int template = (flags >> 1) & 3;
        Jbig2At[] adaptive = mmr ? [] : Adaptive(data, 18, template == 0 ? 4 : 1);
        body = 18 + (2 * adaptive.Length);
        return new Jbig2GenericParameters((int)U32(data, 0), (int)U32(data, 4), mmr, template, (flags & 8) != 0, adaptive);
    }

    public Jbig2SymbolDictionaryParameters SymbolDictionary(Segment segment, out int body)
    {
        ReadOnlyMemory<byte> data = segment.Data;
        uint flags = U16(data, 0);
        bool huffman = (flags & 1) != 0;
        bool aggregate = (flags & 2) != 0;
        int template = (int)(flags >> 10) & 3;
        int refinementTemplate = (int)(flags >> 12) & 1;
        Jbig2At[] adaptive = huffman ? [] : Adaptive(data, 2, template == 0 ? 4 : 1);
        body = 2 + (2 * adaptive.Length);
        Jbig2At[] refinementAdaptive = aggregate && refinementTemplate == 0 ? Adaptive(data, body, 2) : [];
        body += (2 * refinementAdaptive.Length) + 8;
        Jbig2SymbolDictionary[] dictionaries = [.. Referred<Jbig2SymbolDictionary>(segment)];
        var tables = new Queue<Jbig2HuffmanTable>(Referred<Jbig2HuffmanTable>(segment));
        return new Jbig2SymbolDictionaryParameters
        {
            Huffman = huffman,
            RefinementAggregate = aggregate,
            Input = [.. dictionaries.SelectMany(dictionary => dictionary.Exported)],
            Exported = U32(data, body - 8),
            New = U32(data, body - 4),
            Template = template,
            Adaptive = adaptive,
            RefinementTemplate = refinementTemplate,
            RefinementAdaptive = refinementAdaptive,
            DeltaHeight = huffman ? Table((flags >> 2) & 3, tables, 4, 5) : null,
            DeltaWidth = huffman ? Table((flags >> 4) & 3, tables, 2, 3) : null,
            BitmapSize = huffman ? Table((flags >> 6) & 1, tables, 1) : null,
            AggregateInstances = huffman && aggregate ? Table((flags >> 7) & 1, tables, 1) : null,
            Inherited = (flags & 0x100) != 0 ? dictionaries[^1].Contexts : null,
            Retain = (flags & 0x200) != 0,
        };
    }

    private Jbig2TextParameters Text(Segment segment, int width, int height, out int body)
    {
        ReadOnlyMemory<byte> data = segment.Data;
        uint flags = U16(data, 17);
        bool huffman = (flags & 1) != 0;
        bool refinement = (flags & 2) != 0;
        int refinementTemplate = (int)(flags >> 15);
        uint selection = huffman ? U16(data, 19) : 0;
        body = huffman ? 21 : 19;
        Jbig2At[] adaptive = refinement && refinementTemplate == 0 ? Adaptive(data, body, 2) : [];
        body += (2 * adaptive.Length) + 4;
        int offset = (int)(flags >> 10) & 31;
        var tables = new Queue<Jbig2HuffmanTable>(Referred<Jbig2HuffmanTable>(segment));
        return new Jbig2TextParameters
        {
            Width = width,
            Height = height,
            Huffman = huffman,
            Refinement = refinement,
            Symbols = [.. Referred<Jbig2SymbolDictionary>(segment).SelectMany(dictionary => dictionary.Exported)],
            Instances = U32(data, body - 4),
            Strips = 1 << (int)((flags >> 2) & 3),
            Corner = (Jbig2Corner)((flags >> 4) & 3),
            Transposed = (flags & 0x40) != 0,
            Operator = (Jbig2Operator)((flags >> 7) & 3),
            Black = (flags & 0x200) != 0,
            SOffset = offset < 16 ? offset : offset - 32,
            RefinementTemplate = refinementTemplate,
            RefinementAdaptive = adaptive,
            FirstS = huffman ? Table(selection & 3, tables, 6, 7) : null,
            DeltaS = huffman ? Table((selection >> 2) & 3, tables, 8, 9, 10) : null,
            DeltaT = huffman ? Table((selection >> 4) & 3, tables, 11, 12, 13) : null,
            RefinementDeltaWidth = huffman ? Table((selection >> 6) & 3, tables, 14, 15) : null,
            RefinementDeltaHeight = huffman ? Table((selection >> 8) & 3, tables, 14, 15) : null,
            RefinementX = huffman ? Table((selection >> 10) & 3, tables, 14, 15) : null,
            RefinementY = huffman ? Table((selection >> 12) & 3, tables, 14, 15) : null,
            RefinementSize = huffman ? Table((selection >> 14) & 1, tables, 1) : null,
        };
    }

    // The standard table a selection names, or past them the next custom one.
    private static Jbig2HuffmanTable Table(uint selection, Queue<Jbig2HuffmanTable> custom, params int[] standard) =>
        selection < standard.Length ? Jbig2HuffmanTable.Standard(standard[selection]) : custom.Dequeue();

    private IEnumerable<T> Referred<T>(Segment segment) => segment.References.Select(number => _results[number]).OfType<T>();

    private object Keep(Segment segment, object result) => _results[segment.Number] = result;

    private static Jbig2At[] Adaptive(ReadOnlyMemory<byte> data, int at, int count)
    {
        var pixels = new Jbig2At[count];
        for (int i = 0; i < count; i++)
        {
            pixels[i] = new Jbig2At((sbyte)data.Span[at + (2 * i)], (sbyte)data.Span[at + (2 * i) + 1]);
        }

        return pixels;
    }

    private static uint U16(ReadOnlyMemory<byte> data, int at) => BinaryPrimitives.ReadUInt16BigEndian(data.Span[at..]);

    private static uint U32(ReadOnlyMemory<byte> data, int at) => BinaryPrimitives.ReadUInt32BigEndian(data.Span[at..]);
}
