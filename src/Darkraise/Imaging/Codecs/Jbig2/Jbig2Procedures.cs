namespace Darkraise.Imaging.Codecs.Jbig2;

// T.88's decoding procedures, each over the coded data of one segment: the bytes after the segment's own header fields,
// to the segment's end, and nothing past them. Arithmetic data that ends early reads as it does after a marker (T.88
// E.3.4); Huffman and MMR data that ends early is malformed.
//
// Each charges work before it allocates or decodes, checks it at every Jbig2Checkpoint it passes, and fails with
// MalformedFileException or ImageLimitExceededException only. A result is new and owned by the caller. The methods hold
// no state and may run on several threads, each with its own Jbig2Work.
internal static class Jbig2Procedures
{
    // 6.2: a bitmap of the parameters' size.
    public static Jbig2Bitmap Generic(Jbig2GenericParameters parameters, ReadOnlyMemory<byte> data, Jbig2Work work)
    {
        if (parameters.Mmr)
        {
            return Jbig2GenericDecoder.DecodeMmr(
                data,
                Jbig2GenericDecoder.White(parameters.Width, parameters.Height, work),
                work
            );
        }

        byte[] contexts = Jbig2ArithmeticDecoder.NewContexts(Jbig2GenericDecoder.ContextCount(parameters.Template), work);
        var decoder = new Jbig2ArithmeticDecoder(data.Span);
        var region = new Jbig2GenericDecoder.Region(
            parameters.Width,
            parameters.Height,
            parameters.Template,
            Jbig2GenericDecoder.Convert(parameters.Adaptive),
            parameters.TypicalPrediction
        );
        return Jbig2GenericDecoder.Decode(ref decoder, contexts, in region, work);
    }

    // 6.3: a bitmap of the reference's size. The reference is left as it is.
    public static Jbig2Bitmap Refinement(Jbig2RefinementParameters parameters, ReadOnlyMemory<byte> data, Jbig2Work work)
    {
        var coding = new Jbig2RefinementCoding(
            Jbig2ArithmeticDecoder.NewContexts(Jbig2RefinementDecoder.ContextCount(parameters.Template), work),
            parameters.Template,
            parameters.Adaptive
        );
        Jbig2Bitmap reference = parameters.Reference;
        var refined = new Jbig2RefinedBitmap(reference, reference.Width, reference.Height, OffsetX: 0, OffsetY: 0);
        var decoder = new Jbig2ArithmeticDecoder(data.Span);
        return Jbig2RefinementDecoder.Decode(ref decoder, in coding, in refined, parameters.TypicalPrediction, work);
    }

    // 6.5.
    public static Jbig2SymbolDictionary SymbolDictionary(
        Jbig2SymbolDictionaryParameters parameters,
        ReadOnlyMemory<byte> data,
        Jbig2Work work
    ) => Jbig2SymbolDecoder.Decode(parameters, data, work);

    // 6.4.
    public static Jbig2Bitmap Text(Jbig2TextParameters parameters, ReadOnlyMemory<byte> data, Jbig2Work work) =>
        Jbig2TextDecoder.Decode(parameters, data, work);

    // 6.7: Count patterns of Width by Height.
    public static IReadOnlyList<Jbig2Bitmap> Patterns(
        Jbig2PatternParameters parameters,
        ReadOnlyMemory<byte> data,
        Jbig2Work work
    ) => Jbig2HalftoneDecoder.Patterns(parameters, data, work);

    // 6.6. A gray value past the last pattern draws the last pattern.
    public static Jbig2Bitmap Halftone(Jbig2HalftoneParameters parameters, ReadOnlyMemory<byte> data, Jbig2Work work) =>
        Jbig2HalftoneDecoder.Halftone(parameters, data, work);
}
