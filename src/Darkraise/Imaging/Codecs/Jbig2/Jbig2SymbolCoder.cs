// Origin: https://pdfium.googlesource.com/pdfium/ (core/fxcodec/jbig2/jbig2_sdd_proc.cpp, jbig2_trd_proc.cpp)
// Version: 5f9b5daac01fad24c0d6604d120922ce10a7b910, ported to C#.
// Licence: BSD-3-Clause (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

namespace Darkraise.Imaging.Codecs.Jbig2;

// Reads the values of one symbol dictionary or text region from its data, arithmetic or Huffman. Both codings give the
// same values in the same order, except where a method says otherwise.
internal ref struct Jbig2SymbolCoder
{
    private readonly ReadOnlyMemory<byte> _data;
    private readonly Jbig2IntegerDecoder? _integers;
    private readonly int _identifierBits;

    // With Huffman.
    public Jbig2BitReader Bits;

    // Without.
    public Jbig2ArithmeticDecoder Arithmetic;

    // identifierBits is the length of a symbol identifier's code, which a text region's own table replaces.
    public Jbig2SymbolCoder(ReadOnlyMemory<byte> data, bool huffman, int identifierBits, Jbig2Work work)
    {
        _data = data;
        _identifierBits = identifierBits;
        if (huffman)
        {
            Bits = new Jbig2BitReader(data.Span);
        }
        else
        {
            _integers = new Jbig2IntegerDecoder(identifierBits, work);
            Arithmetic = new Jbig2ArithmeticDecoder(data.Span);
        }
    }

    // The code table of a text region's symbol identifiers, or null where they all have identifierBits bits.
    public Jbig2HuffmanTable? Identifiers { get; set; }

    // How many bits number count things.
    public static int IdentifierBits(long count) => count <= 1 ? 0 : (int)long.Log2(count - 1) + 1;

    // False for the out-of-band value. The table is null exactly where the coding is arithmetic.
    public bool TryRead(Jbig2Integer integer, Jbig2HuffmanTable? table, out int value) =>
        _integers is null ? table!.TryRead(ref Bits, out value) : _integers.TryRead(ref Arithmetic, integer, out value);

    // A value that cannot be out of band.
    public int Read(Jbig2Integer integer, Jbig2HuffmanTable? table) =>
        TryRead(integer, table, out int value)
            ? value
            : throw new MalformedFileException($"The JBIG2 value {integer} is out of band where none may be.");

    // 6.4.9: strips is above 1.
    public int ReadT(int strips) => _integers is null ? (int)Bits.ReadBits(int.Log2(strips)) : Read(Jbig2Integer.T, null);

    public bool ReadRefined() => _integers is null ? Bits.ReadBits(1) != 0 : Read(Jbig2Integer.Refined, null) != 0;

    // 6.4.10: an index into the symbols there are.
    public Jbig2Bitmap ReadSymbol(IReadOnlyList<Jbig2Bitmap> symbols)
    {
        uint index =
            _integers is not null ? _integers.ReadIdentifier(ref Arithmetic)
            : Identifiers is null ? Bits.ReadBits(_identifierBits)
            : Identifiers.TryRead(ref Bits, out int value) ? (uint)value
            : uint.MaxValue;
        return index < symbols.Count
            ? symbols[(int)index]
            : throw new MalformedFileException($"JBIG2 data names symbol {index} of {symbols.Count}.");
    }

    // The bitmap of a refined symbol. With Huffman its size in bytes comes first and its data begins at the next byte
    // boundary, in an arithmetic coding of its own.
    public Jbig2Bitmap ReadRefinement(
        in Jbig2RefinementCoding coding,
        in Jbig2RefinedBitmap refined,
        Jbig2HuffmanTable? sizeTable,
        Jbig2Work work
    )
    {
        if (_integers is not null)
        {
            return Jbig2RefinementDecoder.Decode(ref Arithmetic, in coding, in refined, typicalPrediction: false, work);
        }

        var decoder = new Jbig2ArithmeticDecoder(ReadBytes(sizeTable!.ReadValue(ref Bits)).Span);
        return Jbig2RefinementDecoder.Decode(ref decoder, in coding, in refined, typicalPrediction: false, work);
    }

    // With Huffman: count bytes from the next byte boundary on.
    public ReadOnlyMemory<byte> ReadBytes(long count)
    {
        Bits.Align();
        return _data.Slice(Bits.TakeBytes(count), (int)count);
    }
}
