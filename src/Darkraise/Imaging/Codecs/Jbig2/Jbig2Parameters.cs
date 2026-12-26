namespace Darkraise.Imaging.Codecs.Jbig2;

// The parameters of T.88's decoding procedures (clause 6), as the segment layer reads them from a segment's header. The
// segment layer has checked every value's range as each comment states it; the procedures check what only the coded data
// shows. Names in brackets are T.88's.

// An adaptive template pixel's place from the pixel being decoded: Y in -128 to 0, and X in -128 to 127, below 0 where Y
// is 0. In a refinement's reference bitmap both are free.
internal readonly record struct Jbig2At(sbyte X, sbyte Y);

// Table 2 [GB*]. Adaptive is empty for MMR, else four pixels for template 0 and one for templates 1 to 3.
internal sealed record Jbig2GenericParameters(
    int Width,
    int Height,
    bool Mmr,
    int Template,
    bool TypicalPrediction,
    Jbig2At[] Adaptive
);

// Table 6 [GR*], with the reference at (0, 0). Reference is the size of the region. Adaptive is the pixel of the coded
// bitmap and the one of the reference for template 0, and empty for template 1.
internal sealed record Jbig2RefinementParameters(Jbig2Bitmap Reference, int Template, bool TypicalPrediction, Jbig2At[] Adaptive);

// The arithmetic coder's states a symbol dictionary leaves for a later one (7.4.2.2 step 7), one byte a context. The
// segment layer passes them only between dictionaries whose templates and adaptive pixels agree. The receiver copies them.
internal sealed record Jbig2RetainedContexts(byte[] Generic, byte[] Refinement);

// Table 13 [SD*]. The Huffman tables are null without Huffman, AggregateInstances also without RefinementAggregate.
// Adaptive is empty with Huffman; RefinementAdaptive is empty without RefinementAggregate and for template 1. The counts
// are as declared, up to uint.MaxValue, checked only for Exported <= Input.Count + New.
//
// Input joins the symbols of every dictionary the segment refers to, repeats included, so a few bytes of references can
// ask for a list without end: the segment layer charges Jbig2Work.EntryUnits a symbol on the sum of their counts before it
// builds the list. The procedures charge New.
internal sealed record Jbig2SymbolDictionaryParameters
{
    public required bool Huffman { get; init; }

    public required bool RefinementAggregate { get; init; }

    public required IReadOnlyList<Jbig2Bitmap> Input { get; init; }

    public required uint New { get; init; }

    public required uint Exported { get; init; }

    public required int Template { get; init; }

    public required Jbig2At[] Adaptive { get; init; }

    public required int RefinementTemplate { get; init; }

    public required Jbig2At[] RefinementAdaptive { get; init; }

    public Jbig2HuffmanTable? DeltaHeight { get; init; }

    public Jbig2HuffmanTable? DeltaWidth { get; init; }

    public Jbig2HuffmanTable? BitmapSize { get; init; }

    public Jbig2HuffmanTable? AggregateInstances { get; init; }

    // The states to start from, or null for zeroes.
    public Jbig2RetainedContexts? Inherited { get; init; }

    // Whether the result carries its final states.
    public required bool Retain { get; init; }
}

// Exported holds the symbols in the order the export flags give; Contexts is null unless Retain was set.
internal sealed record Jbig2SymbolDictionary(IReadOnlyList<Jbig2Bitmap> Exported, Jbig2RetainedContexts? Contexts);

// Which corner of a symbol a text region's coordinates place [REFCORNER], by its number.
internal enum Jbig2Corner : byte
{
    BottomLeft = 0,
    TopLeft = 1,
    BottomRight = 2,
    TopRight = 3,
}

// Table 9 [SB*]. The tables are null without Huffman, the five of a refinement also without Refinement. Strips is 1, 2, 4
// or 8, SOffset -16 to 15. RefinementAdaptive is empty without Refinement and for template 1. Symbols may be empty where
// Instances is 0, and are charged as a symbol dictionary's Input is. With Huffman the symbol identifiers' own code table
// (7.4.3.1.7) is the first thing in the data.
internal sealed record Jbig2TextParameters
{
    public required int Width { get; init; }

    public required int Height { get; init; }

    public required bool Huffman { get; init; }

    public required bool Refinement { get; init; }

    public required IReadOnlyList<Jbig2Bitmap> Symbols { get; init; }

    public required uint Instances { get; init; }

    public required int Strips { get; init; }

    public required bool Black { get; init; }

    public required Jbig2Operator Operator { get; init; }

    public required bool Transposed { get; init; }

    public required Jbig2Corner Corner { get; init; }

    public required int SOffset { get; init; }

    public required int RefinementTemplate { get; init; }

    public required Jbig2At[] RefinementAdaptive { get; init; }

    public Jbig2HuffmanTable? FirstS { get; init; }

    public Jbig2HuffmanTable? DeltaS { get; init; }

    public Jbig2HuffmanTable? DeltaT { get; init; }

    public Jbig2HuffmanTable? RefinementDeltaWidth { get; init; }

    public Jbig2HuffmanTable? RefinementDeltaHeight { get; init; }

    public Jbig2HuffmanTable? RefinementX { get; init; }

    public Jbig2HuffmanTable? RefinementY { get; init; }

    public Jbig2HuffmanTable? RefinementSize { get; init; }
}

// Table 24 [HD*]. Width and Height are 1 to 255; Count is GRAYMAX + 1, so up to 2^32.
internal sealed record Jbig2PatternParameters(int Width, int Height, long Count, bool Mmr, int Template);

// Table 20 [H*]. Patterns holds at least one pattern, all of one size. GridWidth and GridHeight are as declared. X, Y,
// VectorX and VectorY are in 1/256 pixel [HGX, HGY, HRX, HRY].
internal sealed record Jbig2HalftoneParameters
{
    public required int Width { get; init; }

    public required int Height { get; init; }

    public required bool Mmr { get; init; }

    public required int Template { get; init; }

    public required IReadOnlyList<Jbig2Bitmap> Patterns { get; init; }

    public required bool Black { get; init; }

    public required Jbig2Operator Operator { get; init; }

    public required bool Skip { get; init; }

    public required uint GridWidth { get; init; }

    public required uint GridHeight { get; init; }

    public required int X { get; init; }

    public required int Y { get; init; }

    public required int VectorX { get; init; }

    public required int VectorY { get; init; }
}
