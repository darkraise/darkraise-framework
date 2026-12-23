// Origin: https://pdfium.googlesource.com/pdfium/ (core/fxcodec/jbig2/jbig2_arith_int_decoder.cpp)
// Version: 5f9b5daac01fad24c0d6604d120922ce10a7b910, ported to C#.
// Licence: BSD-3-Clause (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

namespace Darkraise.Imaging.Codecs.Jbig2;

// The integers symbol dictionaries and text regions code, by the names T.88 gives their arithmetic procedures.
internal enum Jbig2Integer
{
    // IADT
    DeltaT,

    // IAFS
    FirstS,

    // IADS
    DeltaS,

    // IAIT
    T,

    // IARI
    Refined,

    // IARDW
    RefinementDeltaWidth,

    // IARDH
    RefinementDeltaHeight,

    // IARDX
    RefinementX,

    // IARDY
    RefinementY,

    // IADH
    DeltaHeight,

    // IADW
    DeltaWidth,

    // IAAI
    AggregateInstances,

    // IAEX
    ExportRun,
}

// Annex A: the arithmetic integer decoding procedures and the symbol identifier's, each with contexts of its own.
internal sealed class Jbig2IntegerDecoder(int identifierBits, Jbig2Work work)
{
    private const int ContextsPerInteger = 512;

    private readonly byte[] _integers = Jbig2ArithmeticDecoder.NewContexts(
        ContextsPerInteger * ((int)Jbig2Integer.ExportRun + 1),
        work
    );

    private readonly byte[] _identifiers = Jbig2ArithmeticDecoder.NewContexts(1L << identifierBits, work);

    // Table A.1: how many bits follow each prefix, and the least value it stands for.
    private static ReadOnlySpan<byte> Bits => [2, 4, 6, 8, 12, 32];

    private static ReadOnlySpan<ushort> Offsets => [0, 4, 20, 84, 340, 4436];

    // False for the out-of-band value.
    public bool TryRead(ref Jbig2ArithmeticDecoder decoder, Jbig2Integer integer, out int value)
    {
        Span<byte> contexts = _integers.AsSpan((int)integer * ContextsPerInteger, ContextsPerInteger);
        int previous = 1;
        int sign = Next(ref decoder, contexts, ref previous);
        int prefix = 0;
        while (prefix < Bits.Length - 1 && Next(ref decoder, contexts, ref previous) != 0)
        {
            prefix++;
        }

        uint offset = 0;
        for (int i = 0; i < Bits[prefix]; i++)
        {
            offset = (offset << 1) | (uint)Next(ref decoder, contexts, ref previous);
        }

        long magnitude = (long)Offsets[prefix] + offset;
        if (magnitude > int.MaxValue)
        {
            throw new MalformedFileException($"A JBIG2 integer is {magnitude}, past what T.88 codes.");
        }

        value = sign != 0 ? (int)-magnitude : (int)magnitude;
        return sign == 0 || value != 0;
    }

    // A.3 [IAID].
    public uint ReadIdentifier(ref Jbig2ArithmeticDecoder decoder)
    {
        uint previous = 1;
        for (int i = 0; i < identifierBits; i++)
        {
            previous = (previous << 1) | (uint)decoder.Decode(ref _identifiers[previous]);
        }

        return previous - (1u << identifierBits);
    }

    private static int Next(ref Jbig2ArithmeticDecoder decoder, Span<byte> contexts, ref int previous)
    {
        int bit = decoder.Decode(ref contexts[previous]);
        previous = previous < 256 ? (previous << 1) | bit : (((previous << 1) | bit) & 511) | 256;
        return bit;
    }
}
