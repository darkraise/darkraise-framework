namespace Darkraise.Imaging.Codecs.Jbig2;

// What the page decoder calls for each segment's coded data. Tests replace a procedure to see its parameters or to do
// without coded data.
internal sealed record Jbig2SegmentProcedures
{
    public static Jbig2SegmentProcedures Default { get; } = new();

    public Func<Jbig2GenericParameters, ReadOnlyMemory<byte>, Jbig2Work, Jbig2Bitmap> Generic { get; init; } =
        Jbig2Procedures.Generic;

    public Func<Jbig2RefinementParameters, ReadOnlyMemory<byte>, Jbig2Work, Jbig2Bitmap> Refinement { get; init; } =
        Jbig2Procedures.Refinement;

    public Func<
        Jbig2SymbolDictionaryParameters,
        ReadOnlyMemory<byte>,
        Jbig2Work,
        Jbig2SymbolDictionary
    > SymbolDictionary { get; init; } = Jbig2Procedures.SymbolDictionary;

    public Func<Jbig2TextParameters, ReadOnlyMemory<byte>, Jbig2Work, Jbig2Bitmap> Text { get; init; } = Jbig2Procedures.Text;

    public Func<Jbig2PatternParameters, ReadOnlyMemory<byte>, Jbig2Work, IReadOnlyList<Jbig2Bitmap>> Patterns { get; init; } =
        Jbig2Procedures.Patterns;

    public Func<Jbig2HalftoneParameters, ReadOnlyMemory<byte>, Jbig2Work, Jbig2Bitmap> Halftone { get; init; } =
        Jbig2Procedures.Halftone;

    public Func<ReadOnlyMemory<byte>, Jbig2Work, Jbig2HuffmanTable> Table { get; init; } =
        (data, work) => Jbig2HuffmanTable.Read(data.Span, work);

    // The table of Annex B by its number.
    public Func<int, Jbig2HuffmanTable> StandardTable { get; init; } = Jbig2HuffmanTable.Standard;
}
