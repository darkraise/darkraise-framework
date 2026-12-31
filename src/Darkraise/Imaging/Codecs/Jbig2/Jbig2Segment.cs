using System.Buffers.Binary;

namespace Darkraise.Imaging.Codecs.Jbig2;

// T.88 7.3, by the numbers segment headers give them. Every other number is reserved.
internal enum Jbig2SegmentType : byte
{
    SymbolDictionary = 0,
    IntermediateText = 4,
    ImmediateText = 6,
    ImmediateLosslessText = 7,
    PatternDictionary = 16,
    IntermediateHalftone = 20,
    ImmediateHalftone = 22,
    ImmediateLosslessHalftone = 23,
    IntermediateGeneric = 36,
    ImmediateGeneric = 38,
    ImmediateLosslessGeneric = 39,
    IntermediateRefinement = 40,
    ImmediateRefinement = 42,
    ImmediateLosslessRefinement = 43,
    PageInformation = 48,
    EndOfPage = 49,
    EndOfStripe = 50,
    EndOfFile = 51,
    Profiles = 52,
    Tables = 53,
    Extension = 62,
}

// A segment's header (7.2) and where its data lies. References keeps the file's own bytes, so a segment that refers to
// millions of others costs no memory of its own. The retention flags are not kept: files give them wrongly.
internal sealed class Jbig2Segment
{
    // The segment's place in the document, the globals of an embedded stream first.
    public required int Index { get; init; }

    public required uint Number { get; init; }

    public required Jbig2SegmentType Type { get; init; }

    // The page association, 0 for a segment of no page.
    public required uint Page { get; init; }

    public required ReadOnlyMemory<byte> References { get; init; }

    // Without the row count that ends a region of unknown length.
    public ReadOnlyMemory<byte> Data { get; set; }

    // The row count of a region whose header gave no length (7.2.7), else null.
    public uint? RowCount { get; set; }

    // The segments the references lead to, each once, from the first time a page needs them and finds them right.
    public Jbig2Segment[]? Targets { get; set; }

    public int ReferenceCount => References.Length / ReferenceSize(Number);

    // Only after the document has refused the reserved types.
    public bool IsRegion =>
        Type
            is >= Jbig2SegmentType.IntermediateText
                and <= Jbig2SegmentType.ImmediateLosslessRefinement
                and not Jbig2SegmentType.PatternDictionary;

    public bool IsIntermediate => IsIntermediateRegion(Type);

    // 7.2.5: how many bytes each reference of a segment takes.
    public static int ReferenceSize(uint number) =>
        number <= 256 ? 1
        : number <= 65536 ? 2
        : 4;

    public uint Reference(int index)
    {
        int size = ReferenceSize(Number);
        ReadOnlySpan<byte> bytes = References.Span.Slice(index * size, size);
        return size switch
        {
            1 => bytes[0],
            2 => BinaryPrimitives.ReadUInt16BigEndian(bytes),
            _ => BinaryPrimitives.ReadUInt32BigEndian(bytes),
        };
    }

    // 7.3.1: how many references the segment's type decodes from, or null where the header's count is not one the type
    // allows. The references of every other type mean nothing to the decoder.
    public int? DecodedReferences =>
        Type switch
        {
            Jbig2SegmentType.SymbolDictionary
            or Jbig2SegmentType.IntermediateText
            or Jbig2SegmentType.ImmediateText
            or Jbig2SegmentType.ImmediateLosslessText => ReferenceCount,
            Jbig2SegmentType.IntermediateHalftone
            or Jbig2SegmentType.ImmediateHalftone
            or Jbig2SegmentType.ImmediateLosslessHalftone
            or Jbig2SegmentType.IntermediateRefinement => ReferenceCount == 1 ? 1 : null,
            Jbig2SegmentType.ImmediateRefinement or Jbig2SegmentType.ImmediateLosslessRefinement => ReferenceCount <= 1
                ? ReferenceCount
                : null,
            _ => 0,
        };

    public bool MayReferTo(Jbig2SegmentType target) =>
        Type switch
        {
            Jbig2SegmentType.SymbolDictionary
            or Jbig2SegmentType.IntermediateText
            or Jbig2SegmentType.ImmediateText
            or Jbig2SegmentType.ImmediateLosslessText => target is Jbig2SegmentType.SymbolDictionary or Jbig2SegmentType.Tables,
            Jbig2SegmentType.IntermediateHalftone
            or Jbig2SegmentType.ImmediateHalftone
            or Jbig2SegmentType.ImmediateLosslessHalftone => target is Jbig2SegmentType.PatternDictionary,
            _ => IsIntermediateRegion(target),
        };

    public MalformedFileException Malformed(string what) => new($"JBIG2 segment {Number} {what}.");

    private static bool IsIntermediateRegion(Jbig2SegmentType type) =>
        type
            is Jbig2SegmentType.IntermediateText
                or Jbig2SegmentType.IntermediateHalftone
                or Jbig2SegmentType.IntermediateGeneric
                or Jbig2SegmentType.IntermediateRefinement;
}
