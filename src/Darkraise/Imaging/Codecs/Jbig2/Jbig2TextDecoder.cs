// Origin: https://pdfium.googlesource.com/pdfium/ (core/fxcodec/jbig2/jbig2_trd_proc.cpp, jbig2_context.cpp)
// Version: 5f9b5daac01fad24c0d6604d120922ce10a7b910, ported to C#.
// Licence: BSD-3-Clause (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.IO;

namespace Darkraise.Imaging.Codecs.Jbig2;

// The text region decoding procedure (6.4).
internal static class Jbig2TextDecoder
{
    private const int RunCodes = 35;

    // A text region segment's data.
    public static Jbig2Bitmap Decode(Jbig2TextParameters parameters, ReadOnlyMemory<byte> data, Jbig2Work work)
    {
        var refinement = new Jbig2RefinementCoding(
            parameters.Refinement
                ? Jbig2ArithmeticDecoder.NewContexts(Jbig2RefinementDecoder.ContextCount(parameters.RefinementTemplate), work)
                : [],
            parameters.RefinementTemplate,
            parameters.RefinementAdaptive
        );
        int identifierBits = Jbig2SymbolCoder.IdentifierBits(parameters.Symbols.Count);
        var coder = new Jbig2SymbolCoder(data, parameters.Huffman, identifierBits, work);
        if (parameters.Huffman)
        {
            coder.Identifiers = ReadIdentifiers(ref coder.Bits, parameters.Symbols.Count, work);
        }

        return Decode(parameters, ref coder, in refinement, work);
    }

    // Also the aggregate-coded symbols of a dictionary, whose coder and contexts go on from one symbol to the next.
    public static Jbig2Bitmap Decode(
        Jbig2TextParameters parameters,
        ref Jbig2SymbolCoder coder,
        in Jbig2RefinementCoding refinement,
        Jbig2Work work
    )
    {
        work.ChargeSteps(parameters.Instances);
        Jbig2Bitmap region = Jbig2GenericDecoder.White(parameters.Width, parameters.Height, work);
        if (parameters.Black)
        {
            region.Fill(black: true);
        }

        long strip = -(long)coder.Read(Jbig2Integer.DeltaT, parameters.DeltaT) * parameters.Strips;
        long firstS = 0;
        uint instance = 0;
        while (instance < parameters.Instances)
        {
            strip = Place(strip + ((long)coder.Read(Jbig2Integer.DeltaT, parameters.DeltaT) * parameters.Strips));
            firstS = Place(firstS + coder.Read(Jbig2Integer.FirstS, parameters.FirstS));
            long s = firstS;

            // Until the strip's out-of-band value, which stands after its last instance; an instance past the declared
            // number ends the region too.
            do
            {
                work.Check(Jbig2Checkpoint.Instance, instance);
                int t = Place(strip + (parameters.Strips == 1 ? 0 : coder.ReadT(parameters.Strips)));
                Jbig2Bitmap symbol = coder.ReadSymbol(parameters.Symbols);
                if (parameters.Refinement && coder.ReadRefined())
                {
                    symbol = ReadRefined(parameters, ref coder, in refinement, symbol, work);
                }

                s = DrawInstance(region, symbol, s, t, parameters, work);
                instance++;
                if (!coder.TryRead(Jbig2Integer.DeltaS, parameters.DeltaS, out int deltaS))
                {
                    break;
                }

                s = Place(s + deltaS + parameters.SOffset);
            } while (instance < parameters.Instances);
        }

        return region;
    }

    // 6.4.5, step 3 c) vi) to x): S moves on by the instance's length less a pixel, before it is drawn where its
    // reference corner is at the far end, else after.
    private static long DrawInstance(
        Jbig2Bitmap region,
        Jbig2Bitmap symbol,
        long s,
        int t,
        Jbig2TextParameters parameters,
        Jbig2Work work
    )
    {
        bool right = parameters.Corner is Jbig2Corner.TopRight or Jbig2Corner.BottomRight;
        bool bottom = parameters.Corner is Jbig2Corner.BottomLeft or Jbig2Corner.BottomRight;
        int advance = (parameters.Transposed ? symbol.Height : symbol.Width) - 1;
        bool farEnd = parameters.Transposed ? bottom : right;
        long corner = farEnd ? Place(s + advance) : s;
        long x = parameters.Transposed ? t : corner;
        long y = parameters.Transposed ? corner : t;
        int left = Place(right ? x - symbol.Width + 1 : x);
        int top = Place(bottom ? y - symbol.Height + 1 : y);
        region.Compose(symbol, left, top, parameters.Operator, work);
        return farEnd ? corner : Place(s + advance);
    }

    // 6.4.11: the symbol grows by the two deltas, and the old one lies half the growth, rounded down, and the two offsets
    // from its corner. Table 12 has the half for both codings.
    private static Jbig2Bitmap ReadRefined(
        Jbig2TextParameters parameters,
        ref Jbig2SymbolCoder coder,
        in Jbig2RefinementCoding refinement,
        Jbig2Bitmap symbol,
        Jbig2Work work
    )
    {
        int deltaWidth = coder.Read(Jbig2Integer.RefinementDeltaWidth, parameters.RefinementDeltaWidth);
        int deltaHeight = coder.Read(Jbig2Integer.RefinementDeltaHeight, parameters.RefinementDeltaHeight);
        int x = coder.Read(Jbig2Integer.RefinementX, parameters.RefinementX);
        int y = coder.Read(Jbig2Integer.RefinementY, parameters.RefinementY);
        long width = (long)symbol.Width + deltaWidth;
        long height = (long)symbol.Height + deltaHeight;
        if (width is < 0 or > int.MaxValue || height is < 0 or > int.MaxValue)
        {
            throw new MalformedFileException($"A refined JBIG2 symbol is {width} by {height} pixels.");
        }

        var refined = new Jbig2RefinedBitmap(
            symbol,
            (int)width,
            (int)height,
            Place((deltaWidth >> 1) + (long)x),
            Place((deltaHeight >> 1) + (long)y)
        );
        return coder.ReadRefinement(in refinement, in refined, parameters.RefinementSize, work);
    }

    // 7.4.3.1.7: the code lengths of the symbols' identifiers, in runs that are Huffman coded themselves.
    private static Jbig2HuffmanTable ReadIdentifiers(ref Jbig2BitReader bits, int count, Jbig2Work work)
    {
        Span<byte> runLengths = stackalloc byte[RunCodes];
        foreach (ref byte length in runLengths)
        {
            length = (byte)bits.ReadBits(4);
        }

        work.ChargeSteps(RunCodes + (long)count, Jbig2Work.EntryUnits);
        var runs = Jbig2HuffmanTable.FromPrefixLengths(runLengths, work);
        byte[] lengths = AllocationHook.Allocate<byte>(count);
        int i = 0;
        while (i < count)
        {
            work.Check(Jbig2Checkpoint.Symbol, i);
            int run = runs.ReadValue(ref bits);
            if (run < 32)
            {
                lengths[i++] = (byte)run;
                continue;
            }

            int repeated = run switch
            {
                32 => (int)bits.ReadBits(2) + 3,
                33 => (int)bits.ReadBits(3) + 3,
                _ => (int)bits.ReadBits(7) + 11,
            };
            if (repeated > count - i)
            {
                throw new MalformedFileException("A JBIG2 text region codes more symbol identifiers than it has symbols.");
            }

            // Runs of zeros need no writing. A repetition before the first length has none to repeat, and so gives zeros.
            if (run == 32 && i > 0)
            {
                lengths.AsSpan(i, repeated).Fill(lengths[i - 1]);
            }

            i += repeated;
        }

        bits.Align();
        return Jbig2HuffmanTable.FromPrefixLengths(lengths, work);
    }

    private static int Place(long coordinate) =>
        coordinate == (int)coordinate
            ? (int)coordinate
            : throw new MalformedFileException($"A JBIG2 text region places a symbol at {coordinate}.");
}
