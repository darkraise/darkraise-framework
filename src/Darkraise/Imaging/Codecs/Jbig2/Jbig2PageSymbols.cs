namespace Darkraise.Imaging.Codecs.Jbig2;

// A decoded symbol dictionary and how it was coded, which a dictionary that takes its contexts must match.
internal sealed record Jbig2PageSymbols(Jbig2SymbolDictionary Dictionary, Jbig2PageSymbols.Coding CodedAs)
{
    internal sealed record Coding(
        bool Huffman,
        bool RefinementAggregate,
        int Template,
        int RefinementTemplate,
        Jbig2At[] Adaptive,
        Jbig2At[] RefinementAdaptive
    )
    {
        public bool Matches(Coding other) =>
            Huffman == other.Huffman
            && RefinementAggregate == other.RefinementAggregate
            && Template == other.Template
            && RefinementTemplate == other.RefinementTemplate
            && Adaptive.AsSpan().SequenceEqual(other.Adaptive)
            && RefinementAdaptive.AsSpan().SequenceEqual(other.RefinementAdaptive);
    }
}
