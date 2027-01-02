using Darkraise.IO;

namespace Darkraise.Imaging.Codecs.Jbig2;

// Each kind of segment's header fields (T.88 7.4), made into the parameters of its procedure. A value T.88 forbids where
// the coding in use does not read it (a template with MMR, tables without refinement) is passed over, as PDFium does.
internal sealed partial class Jbig2PageDecoder
{
    // The choice of a two-bit field that names a table segment, and of a one-bit field.
    private const int CustomOfFour = 3;
    private const int CustomOfTwo = 1;

    // 7.4.2.
    private Jbig2PageSymbols DecodeSymbols(Jbig2Segment segment)
    {
        var fields = new Jbig2SegmentFields(segment);
        int flags = fields.ReadUInt16();
        bool huffman = (flags & 1) != 0;
        bool aggregate = (flags & 2) != 0;
        int template = huffman ? 0 : flags >> 10 & 3;
        int refinementTemplate = aggregate ? flags >> 12 & 1 : 0;
        Jbig2At[] adaptive = huffman ? [] : fields.ReadAdaptive(template);
        Jbig2At[] refinementAdaptive = aggregate && refinementTemplate == 0 ? fields.ReadRefinementAdaptive() : [];
        uint exported = fields.ReadUInt32();
        uint created = fields.ReadUInt32();
        IReadOnlyList<Jbig2Bitmap> input = JoinSymbols(segment, out Jbig2PageSymbols? last);
        if (exported > (long)input.Count + created)
        {
            throw segment.Malformed($"exports {exported} symbols of {(long)input.Count + created}");
        }

        int next = 0;
        Jbig2HuffmanTable? deltaHeight = null;
        Jbig2HuffmanTable? deltaWidth = null;
        Jbig2HuffmanTable? bitmapSize = null;
        Jbig2HuffmanTable? aggregateInstances = null;
        if (huffman)
        {
            deltaHeight = ChooseTable(segment, ref next, flags >> 2 & 3, CustomOfFour, false, 4, 5);
            deltaWidth = ChooseTable(segment, ref next, flags >> 4 & 3, CustomOfFour, true, 2, 3);
            bitmapSize = ChooseTable(segment, ref next, flags >> 6 & 1, CustomOfTwo, false, 1);
            if (aggregate)
            {
                aggregateInstances = ChooseTable(segment, ref next, flags >> 7 & 1, CustomOfTwo, false, 1);
            }
        }

        // Huffman coding without refinement codes no bitmap in contexts, so it can neither take nor leave any.
        bool contexts = !huffman || aggregate;
        var coding = new Jbig2PageSymbols.Coding(huffman, aggregate, template, refinementTemplate, adaptive, refinementAdaptive);
        Jbig2SymbolDictionary dictionary = procedures.SymbolDictionary(
            new Jbig2SymbolDictionaryParameters
            {
                Huffman = huffman,
                RefinementAggregate = aggregate,
                Input = input,
                New = created,
                Exported = exported,
                Template = template,
                Adaptive = adaptive,
                RefinementTemplate = refinementTemplate,
                RefinementAdaptive = refinementAdaptive,
                DeltaHeight = deltaHeight,
                DeltaWidth = deltaWidth,
                BitmapSize = bitmapSize,
                AggregateInstances = aggregateInstances,
                Inherited = contexts && (flags & 0x100) != 0 ? InheritContexts(segment, last, coding) : null,
                Retain = contexts && (flags & 0x200) != 0,
            },
            fields.Rest,
            work
        );
        return new Jbig2PageSymbols(dictionary, coding);
    }

    // 7.4.2.2 step 3.
    private static Jbig2RetainedContexts InheritContexts(
        Jbig2Segment segment,
        Jbig2PageSymbols? last,
        Jbig2PageSymbols.Coding coding
    )
    {
        if (last is null)
        {
            throw segment.Malformed("takes the coding contexts of a symbol dictionary and refers to none");
        }

        if (last.Dictionary.Contexts is not { } contexts)
        {
            throw segment.Malformed("takes coding contexts its last symbol dictionary did not retain");
        }

        return last.CodedAs.Matches(coding)
            ? contexts
            : throw segment.Malformed("takes the coding contexts of a symbol dictionary with other templates");
    }

    // The symbols of every dictionary the segment refers to, in that order. The charge covers the repeats, which cost a
    // file one byte each.
    private IReadOnlyList<Jbig2Bitmap> JoinSymbols(Jbig2Segment segment, out Jbig2PageSymbols? last)
    {
        last = null;
        long count = 0;
        int dictionaries = 0;
        for (int i = 0; i < segment.ReferenceCount; i++)
        {
            CheckAt(i);
            if (Result(segment, i) is Jbig2PageSymbols symbols)
            {
                last = symbols;
                count += symbols.Dictionary.Exported.Count;
                dictionaries++;
            }
        }

        work.ChargeSteps(count, Jbig2Work.EntryUnits);
        if (dictionaries == 1)
        {
            return last!.Dictionary.Exported;
        }

        if (count > Array.MaxLength)
        {
            throw new LimitExceededException($"JBIG2 segment {segment.Number} refers to {count} symbols.");
        }

        var joined = new Jbig2Bitmap[count];
        int filled = 0;
        for (int i = 0; filled < joined.Length; i++)
        {
            CheckAt(i);
            if (Result(segment, i) is Jbig2PageSymbols symbols)
            {
                foreach (Jbig2Bitmap symbol in symbols.Dictionary.Exported)
                {
                    joined[filled++] = symbol;
                }
            }
        }

        return joined;
    }

    // 7.4.2.1.6 and 7.4.3.1.6: a standard table, or the next table segment in the order of the references. next counts
    // the references looked at, over all of a segment's choices.
    private Jbig2HuffmanTable ChooseTable(
        Jbig2Segment segment,
        ref int next,
        int choice,
        int custom,
        bool outOfBand,
        params ReadOnlySpan<int> standard
    )
    {
        if (choice < standard.Length)
        {
            return procedures.StandardTable(standard[choice]);
        }

        if (choice != custom)
        {
            throw segment.Malformed($"chooses Huffman table {choice}, which its field does not define");
        }

        while (next < segment.ReferenceCount)
        {
            if (Result(segment, next++) is Jbig2HuffmanTable table)
            {
                return table.HasOutOfBand == outOfBand
                    ? table
                    : throw segment.Malformed(
                        outOfBand
                            ? "uses a Huffman table without an out-of-band line where it needs one"
                            : "uses a Huffman table with an out-of-band line where none may be"
                    );
            }
        }

        throw segment.Malformed("chooses more Huffman tables of its own than it refers to");
    }

    // 7.4.4. The largest gray value is one less than the count.
    private IReadOnlyList<Jbig2Bitmap> DecodePatterns(Jbig2Segment segment)
    {
        var fields = new Jbig2SegmentFields(segment);
        int flags = fields.ReadByte();
        int width = fields.ReadByte();
        int height = fields.ReadByte();
        long count = fields.ReadUInt32() + 1L;
        if (width == 0 || height == 0)
        {
            throw segment.Malformed($"codes patterns of {width}x{height} pixels");
        }

        bool mmr = (flags & 1) != 0;
        int template = mmr ? 0 : flags >> 1 & 3;
        return procedures.Patterns(new Jbig2PatternParameters(width, height, count, mmr, template), fields.Rest, work);
    }

    // 7.4.3.
    private Jbig2Bitmap DecodeText(Jbig2Segment segment, Jbig2Region region, ref Jbig2SegmentFields fields)
    {
        int flags = fields.ReadUInt16();
        bool huffman = (flags & 1) != 0;
        bool refinement = (flags & 2) != 0;
        int tables = huffman ? fields.ReadUInt16() : 0;
        int refinementTemplate = refinement ? flags >> 15 : 0;
        Jbig2At[] refinementAdaptive = refinement && refinementTemplate == 0 ? fields.ReadRefinementAdaptive() : [];
        uint instances = fields.ReadUInt32();
        IReadOnlyList<Jbig2Bitmap> symbols = JoinSymbols(segment, out _);
        if (symbols.Count == 0 && instances > 0)
        {
            throw segment.Malformed($"places {instances} symbols and refers to none");
        }

        int next = 0;
        var parameters = new Jbig2TextParameters
        {
            Width = region.Width,
            Height = region.Height,
            Huffman = huffman,
            Refinement = refinement,
            Symbols = symbols,
            Instances = instances,
            Strips = 1 << (flags >> 2 & 3),
            Corner = (Jbig2Corner)(flags >> 4 & 3),
            Transposed = (flags & 0x40) != 0,
            Operator = (Jbig2Operator)(flags >> 7 & 3),
            Black = (flags & 0x200) != 0,
            SOffset = (flags >> 10 & 31 ^ 16) - 16,
            RefinementTemplate = refinementTemplate,
            RefinementAdaptive = refinementAdaptive,
        };
        if (huffman)
        {
            parameters = parameters with
            {
                FirstS = ChooseTable(segment, ref next, tables & 3, CustomOfFour, false, 6, 7),
                DeltaS = ChooseTable(segment, ref next, tables >> 2 & 3, CustomOfFour, true, 8, 9, 10),
                DeltaT = ChooseTable(segment, ref next, tables >> 4 & 3, CustomOfFour, false, 11, 12, 13),
            };
        }

        if (huffman && refinement)
        {
            parameters = parameters with
            {
                RefinementDeltaWidth = ChooseTable(segment, ref next, tables >> 6 & 3, CustomOfFour, false, 14, 15),
                RefinementDeltaHeight = ChooseTable(segment, ref next, tables >> 8 & 3, CustomOfFour, false, 14, 15),
                RefinementX = ChooseTable(segment, ref next, tables >> 10 & 3, CustomOfFour, false, 14, 15),
                RefinementY = ChooseTable(segment, ref next, tables >> 12 & 3, CustomOfFour, false, 14, 15),
                RefinementSize = ChooseTable(segment, ref next, tables >> 14 & 1, CustomOfTwo, false, 1),
            };
        }

        return procedures.Text(parameters, fields.Rest, work);
    }

    // 7.4.5.
    private Jbig2Bitmap DecodeHalftone(Jbig2Segment segment, Jbig2Region region, ref Jbig2SegmentFields fields)
    {
        int flags = fields.ReadByte();
        bool mmr = (flags & 1) != 0;
        int op = flags >> 4 & 7;
        if (op > (int)Jbig2Operator.Replace)
        {
            throw segment.Malformed($"names combination operator {op} for its patterns");
        }

        var parameters = new Jbig2HalftoneParameters
        {
            Width = region.Width,
            Height = region.Height,
            Mmr = mmr,
            Template = mmr ? 0 : flags >> 1 & 3,
            Patterns = (IReadOnlyList<Jbig2Bitmap>)Result(segment, 0),
            Black = (flags & 0x80) != 0,
            Operator = (Jbig2Operator)op,
            Skip = !mmr && (flags & 8) != 0,
            GridWidth = fields.ReadUInt32(),
            GridHeight = fields.ReadUInt32(),
            X = fields.ReadInt32(),
            Y = fields.ReadInt32(),
            VectorX = fields.ReadUInt16(),
            VectorY = fields.ReadUInt16(),
        };
        return procedures.Halftone(parameters, fields.Rest, work);
    }

    // 7.4.6.
    private Jbig2Bitmap DecodeGeneric(Jbig2Segment segment, Jbig2Region region, ref Jbig2SegmentFields fields)
    {
        int flags = fields.ReadByte();
        if ((flags & 0x10) != 0)
        {
            throw new UnsupportedFormatException($"JBIG2 segment {segment.Number} uses the twelve-pixel template.");
        }

        bool mmr = (flags & 1) != 0;
        int template = mmr ? 0 : flags >> 1 & 3;
        bool typical = !mmr && (flags & 8) != 0;
        Jbig2At[] adaptive = mmr ? [] : fields.ReadAdaptive(template);
        return procedures.Generic(
            new Jbig2GenericParameters(region.Width, region.Height, mmr, template, typical, adaptive),
            fields.Rest,
            work
        );
    }

    // 7.4.7.
    private Jbig2Bitmap DecodeRefinement(
        Jbig2Segment segment,
        Jbig2Region region,
        Jbig2Bitmap reference,
        ref Jbig2SegmentFields fields
    )
    {
        if (reference.Width != region.Width || reference.Height != region.Height)
        {
            throw segment.Malformed(
                $"refines a bitmap of {reference.Width}x{reference.Height} pixels as {region.Width}x{region.Height}"
            );
        }

        int flags = fields.ReadByte();
        int template = flags & 1;
        Jbig2At[] adaptive = template == 0 ? fields.ReadRefinementAdaptive() : [];
        return procedures.Refinement(
            new Jbig2RefinementParameters(reference, template, (flags & 2) != 0, adaptive),
            fields.Rest,
            work
        );
    }
}
