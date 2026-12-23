// Origin: https://pdfium.googlesource.com/pdfium/ (core/fxcodec/jbig2/jbig2_sdd_proc.cpp)
// Version: 5f9b5daac01fad24c0d6604d120922ce10a7b910, ported to C#.
// Licence: BSD-3-Clause (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Runtime.InteropServices;

namespace Darkraise.Imaging.Codecs.Jbig2;

// The symbol dictionary decoding procedure (6.5).
internal static class Jbig2SymbolDecoder
{
    public static Jbig2SymbolDictionary Decode(
        Jbig2SymbolDictionaryParameters parameters,
        ReadOnlyMemory<byte> data,
        Jbig2Work work
    )
    {
        work.ChargeSteps(parameters.New, Jbig2Work.EntryUnits);
        long total = (long)parameters.Input.Count + parameters.New;
        byte[] generic = parameters.Huffman
            ? []
            : Jbig2ArithmeticDecoder.NewContexts(
                Jbig2GenericDecoder.ContextCount(parameters.Template),
                parameters.Inherited?.Generic,
                work
            );
        var refinement = new Jbig2RefinementCoding(
            parameters.RefinementAggregate
                ? Jbig2ArithmeticDecoder.NewContexts(
                    Jbig2RefinementDecoder.ContextCount(parameters.RefinementTemplate),
                    parameters.Inherited?.Refinement,
                    work
                )
                : [],
            parameters.RefinementTemplate,
            parameters.RefinementAdaptive
        );

        // 6.5.8.2.3: with Huffman an identifier has a bit even where there is one symbol.
        int identifierBits = Math.Max(Jbig2SymbolCoder.IdentifierBits(total), parameters.Huffman ? 1 : 0);
        var coder = new Jbig2SymbolCoder(data, parameters.Huffman, identifierBits, work);

        // The input symbols, then the new ones as they are decoded, which aggregate-coded symbols refer to.
        var symbols = new List<Jbig2Bitmap>(parameters.Input);
        ReadHeightClasses(parameters, ref coder, generic, in refinement, symbols, total, work);
        List<Jbig2Bitmap> exported = ReadExported(parameters, ref coder, symbols, work);
        if (!parameters.Retain)
        {
            return new Jbig2SymbolDictionary(exported, null);
        }

        // Contexts cost their length where a segment drops them.
        work.Charge((Jbig2Work.UnitsPerByte - 1L) * (generic.Length + refinement.Contexts.Length));
        return new Jbig2SymbolDictionary(exported, new Jbig2RetainedContexts(generic, refinement.Contexts));
    }

    private static void ReadHeightClasses(
        Jbig2SymbolDictionaryParameters parameters,
        ref Jbig2SymbolCoder coder,
        byte[] generic,
        in Jbig2RefinementCoding refinement,
        List<Jbig2Bitmap> symbols,
        long total,
        Jbig2Work work
    )
    {
        int inputs = parameters.Input.Count;
        bool collective = parameters.Huffman && !parameters.RefinementAggregate;
        Jbig2GenericDecoder.Adaptive[] adaptive = Jbig2GenericDecoder.Convert(parameters.Adaptive);
        Jbig2TextParameters? aggregate = parameters.RefinementAggregate ? Aggregate(parameters, symbols) : null;
        List<int> widths = [];
        long height = 0;
        while (symbols.Count < total)
        {
            work.Check(Jbig2Checkpoint.HeightClass, symbols.Count - inputs);
            work.Charge(Jbig2Work.ClassUnits);
            height = Size(height + coder.Read(Jbig2Integer.DeltaHeight, parameters.DeltaHeight));
            long width = 0;
            widths.Clear();
            while (coder.TryRead(Jbig2Integer.DeltaWidth, parameters.DeltaWidth, out int deltaWidth))
            {
                int index = symbols.Count - inputs + widths.Count;
                if (index >= parameters.New)
                {
                    throw new MalformedFileException($"A JBIG2 symbol dictionary codes more than its {parameters.New} symbols.");
                }

                work.Check(Jbig2Checkpoint.Symbol, index);
                width = Size(width + deltaWidth);
                if (collective)
                {
                    work.ChargeBitmap((int)width, (int)height);
                    widths.Add((int)width);
                    continue;
                }

                // A symbol without pixels has none coded, but where symbols are made of others its instances are coded
                // (6.5.8.2, step 1), which the origin passes over.
                var region = new Jbig2GenericDecoder.Region((int)width, (int)height, parameters.Template, adaptive);
                symbols.Add(
                    aggregate is null
                        ? Jbig2GenericDecoder.Decode(ref coder.Arithmetic, generic, in region, work)
                        : ReadAggregate(
                            aggregate with
                            {
                                Width = (int)width,
                                Height = (int)height,
                            },
                            ref coder,
                            in refinement,
                            parameters.AggregateInstances,
                            work
                        )
                );
            }

            if (collective)
            {
                ReadCollective(parameters, ref coder, widths, (int)height, symbols, work);
            }
        }
    }

    // 6.5.8.2: a symbol made of refined instances of the symbols before it.
    private static Jbig2Bitmap ReadAggregate(
        Jbig2TextParameters aggregate,
        ref Jbig2SymbolCoder coder,
        in Jbig2RefinementCoding refinement,
        Jbig2HuffmanTable? instancesTable,
        Jbig2Work work
    )
    {
        int instances = coder.Read(Jbig2Integer.AggregateInstances, instancesTable);
        if (instances < 0)
        {
            throw new MalformedFileException($"A JBIG2 symbol is made of {instances} instances.");
        }

        if (instances == 1)
        {
            // 6.5.8.2.2: what is known is not coded.
            Jbig2Bitmap reference = coder.ReadSymbol(aggregate.Symbols);
            int x = coder.Read(Jbig2Integer.RefinementX, aggregate.RefinementX);
            int y = coder.Read(Jbig2Integer.RefinementY, aggregate.RefinementY);
            var refined = new Jbig2RefinedBitmap(reference, aggregate.Width, aggregate.Height, x, y);
            return coder.ReadRefinement(in refinement, in refined, aggregate.RefinementSize, work);
        }

        return instances == 0
            ? Jbig2GenericDecoder.White(aggregate.Width, aggregate.Height, work)
            : Jbig2TextDecoder.Decode(aggregate with { Instances = (uint)instances }, ref coder, in refinement, work);
    }

    // Table 17. symbols is the list that grows.
    private static Jbig2TextParameters Aggregate(Jbig2SymbolDictionaryParameters parameters, List<Jbig2Bitmap> symbols)
    {
        Jbig2HuffmanTable? refinement = parameters.Huffman ? Jbig2HuffmanTable.Standard(15) : null;
        return new Jbig2TextParameters
        {
            Width = 0,
            Height = 0,
            Huffman = parameters.Huffman,
            Refinement = true,
            Symbols = symbols,
            Instances = 0,
            Strips = 1,
            Black = false,
            Operator = Jbig2Operator.Or,
            Transposed = false,
            Corner = Jbig2Corner.TopLeft,
            SOffset = 0,
            RefinementTemplate = parameters.RefinementTemplate,
            RefinementAdaptive = parameters.RefinementAdaptive,
            FirstS = parameters.Huffman ? Jbig2HuffmanTable.Standard(6) : null,
            DeltaS = parameters.Huffman ? Jbig2HuffmanTable.Standard(8) : null,
            DeltaT = parameters.Huffman ? Jbig2HuffmanTable.Standard(11) : null,
            RefinementDeltaWidth = refinement,
            RefinementDeltaHeight = refinement,
            RefinementX = refinement,
            RefinementY = refinement,
            RefinementSize = parameters.Huffman ? Jbig2HuffmanTable.Standard(1) : null,
        };
    }

    // 6.5.9: the symbols of a height class side by side, MMR coded or, where the size is 0, as they are. Their own bitmaps
    // are already charged.
    private static void ReadCollective(
        Jbig2SymbolDictionaryParameters parameters,
        ref Jbig2SymbolCoder coder,
        List<int> widths,
        int height,
        List<Jbig2Bitmap> symbols,
        Jbig2Work work
    )
    {
        long totalWidth = 0;
        foreach (int width in widths)
        {
            totalWidth += width;
        }

        int size = parameters.BitmapSize!.ReadValue(ref coder.Bits);
        ReadOnlyMemory<byte> data = coder.ReadBytes(size == 0 ? ((totalWidth + 7) >> 3) * height : size);
        Jbig2Bitmap all = Jbig2GenericDecoder.WhiteCollective(totalWidth, height, work);
        if (size == 0)
        {
            CopyUncompressed(data.Span, all);
        }
        else
        {
            Jbig2GenericDecoder.DecodeMmr(data, all, work);
        }

        int x = 0;
        foreach (int width in widths)
        {
            work.Check(Jbig2Checkpoint.Symbol, symbols.Count - parameters.Input.Count);
            symbols.Add(all.Columns(x, width));
            x += width;
        }
    }

    private static void CopyUncompressed(ReadOnlySpan<byte> data, Jbig2Bitmap bitmap)
    {
        data.CopyTo(bitmap.Data);
        if ((bitmap.Width & 7) != 0)
        {
            byte mask = (byte)(0xFF00 >> (bitmap.Width & 7));
            for (int y = 0; y < bitmap.Height; y++)
            {
                bitmap.Row(y)[^1] &= mask;
            }
        }
    }

    // 6.5.10: runs of symbols that are not exported and symbols that are, in turn.
    private static List<Jbig2Bitmap> ReadExported(
        Jbig2SymbolDictionaryParameters parameters,
        ref Jbig2SymbolCoder coder,
        List<Jbig2Bitmap> symbols,
        Jbig2Work work
    )
    {
        Jbig2HuffmanTable? runs = parameters.Huffman ? Jbig2HuffmanTable.Standard(1) : null;
        List<Jbig2Bitmap> exported = [];
        bool export = false;
        int index = 0;
        while (index < symbols.Count)
        {
            work.Check(Jbig2Checkpoint.ExportRun, index);
            work.Charge(Jbig2Work.ClassUnits);
            int run = coder.Read(Jbig2Integer.ExportRun, runs);
            if (run < 0 || run > symbols.Count - index || (export && exported.Count + (long)run > parameters.Exported))
            {
                throw new MalformedFileException(
                    $"A JBIG2 symbol dictionary's export flags run {run} symbols on from {index} of {symbols.Count}."
                );
            }

            if (export)
            {
                exported.AddRange(CollectionsMarshal.AsSpan(symbols).Slice(index, run));
            }

            index += run;
            export = !export;
        }

        return exported;
    }

    private static int Size(long size) =>
        size is >= 0 and <= int.MaxValue
            ? (int)size
            : throw new MalformedFileException($"A JBIG2 symbol is {size} pixels large.");
}
