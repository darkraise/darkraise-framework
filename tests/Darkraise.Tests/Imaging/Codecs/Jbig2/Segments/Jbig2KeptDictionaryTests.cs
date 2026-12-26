using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Jbig2;
using Xunit;
using static Darkraise.Imaging.Tests.Codecs.Jbig2.Jbig2TestStream;

namespace Darkraise.Imaging.Tests.Codecs.Jbig2;

// Dictionaries of no page are decoded once and kept for later pages. A page must not come out differently for it, and
// what is kept has a bound.
public sealed class Jbig2KeptDictionaryTests
{
    private const long Budget = 1_000_000;

    // Dictionaries 1 to 5 belong to no page: 1 costs 200,000 units, 2 refers to 1 and costs 450,000, 3 costs 450,000,
    // 4 fails as malformed after 100,000 units and 5 costs more than a page may. Two pages use the same ones in another order, and
    // the last two use too much together.
    private static readonly byte[] Pages = File(
        Dictionary(1, [], 200_000),
        Dictionary(2, [1], 450_000),
        Dictionary(3, [], 450_000),
        Dictionary(4, [], 100_000, fails: true),
        Dictionary(5, [], 1_500_000),
        [.. Enumerable.Range(1, 9).SelectMany(page => PageInformation((uint)(10 * page), (uint)page, 8, 4))],
        PageText(1, [1]),
        PageText(2, [2]),
        PageText(3, [3]),
        PageText(4, [4]),
        PageText(5, [5]),
        PageText(6, [1, 3]),
        PageText(7, [3, 1]),
        PageText(8, [2, 3]),
        PageText(9, [4, 3])
    );

    [Fact]
    public void Pages_that_share_dictionaries_decode_alike_in_any_order()
    {
        int[] forwards = [.. Enumerable.Range(0, 9)];
        string[] alone = [.. forwards.Select(page => Decode([page])[page])];
        Assert.Equal(
            [
                "01000000",
                "02000000",
                "03000000",
                "MalformedFileException: JBIG2 segment 4 is damaged.",
                "ImageLimitExceededException: The JBIG2 page costs more than 1000000 bytes of decoding.",
                "01030000",
                "03010000",
                "ImageLimitExceededException: The JBIG2 page costs more than 1000000 bytes of decoding.",
                "MalformedFileException: JBIG2 segment 4 is damaged.",
            ],
            alone
        );

        Assert.Equal(alone, Decode(forwards));
        Assert.Equal(alone, Decode([.. forwards.Reverse()]));
        Assert.Equal(alone, Decode([.. forwards, .. forwards]));
        Assert.Equal(alone, Decode([5, 5, 0, 7, 2, 1, 6, 8, 3, 4, 2, 7]));
    }

    [Fact]
    public void What_is_kept_costs_a_pages_budget_at_most()
    {
        Jbig2Document document = Open(Pages, new DecodeLimits { MaxDecompressedBytes = Budget });
        int decoded = 0;
        Jbig2SegmentProcedures procedures = Procedures(() => decoded++);

        document.Decode(0, procedures, CancellationToken.None);
        Assert.Equal(202_048, document.SharedUnits);
        document.Decode(1, procedures, CancellationToken.None);

        // A segment costs 2,048, and dictionary 2 receives one symbol from dictionary 1, 512.
        Assert.Equal(202_048 + 452_560, document.SharedUnits);
        Assert.Equal(2, decoded);

        // Dictionary 3 would pass the bound: it is decoded for each page that uses it.
        document.Decode(2, procedures, CancellationToken.None);
        document.Decode(5, procedures, CancellationToken.None);
        Assert.Equal(202_048 + 452_560, document.SharedUnits);
        Assert.Equal(4, decoded);

        document.Decode(1, procedures, CancellationToken.None);
        Assert.Equal(4, decoded);
    }

    // The cheap dictionary would fit, and would hold the bitmaps of the one before it that does not.
    [Fact]
    public void A_dictionary_is_kept_only_with_those_it_refers_to()
    {
        byte[] file = File(
            Dictionary(1, [], 450_000),
            Dictionary(2, [], 600_000),
            Dictionary(3, [2], 50_000),
            PageInformation(10, 1, 8, 4),
            PageInformation(20, 2, 8, 4),
            PageText(1, [1]),
            PageText(2, [3])
        );
        Jbig2Document document = Open(file, new DecodeLimits { MaxDecompressedBytes = Budget });
        document.Decode(0, Procedures(), CancellationToken.None);
        Assert.Equal(452_048, document.SharedUnits);
        document.Decode(1, Procedures(), CancellationToken.None);
        Assert.Equal(452_048, document.SharedUnits);

        document = Open(file, new DecodeLimits { MaxDecompressedBytes = Budget });
        document.Decode(1, Procedures(), CancellationToken.None);
        Assert.Equal(602_048 + 52_560, document.SharedUnits);
    }

    // Dictionary 2 refers to dictionary 1 a hundred times. A page costs 640 + 64 for itself and as much for its text, 17
    // for each of the four rows the text draws on it, 2,048 for each of the file's six segments when it is opened and for
    // the page's four, the two dictionaries among them, 64 for each of their 1 + 100 references, 512 for each of the 1 +
    // 100 symbols those bring, and 1,000 for each dictionary's data.
    [Fact]
    public void The_references_of_a_kept_dictionary_cost_every_page_the_same()
    {
        const long cost = 2 * 704 + 4 * 17 + (6 + 4) * 2_048 + 101 * (64 + 512) + 2 * 1_000;
        byte[] file = TwoPagesOfRepeats();
        Assert.Equal([null, null, null], Failures(cost));
        Assert.Equal(
            [typeof(ImageLimitExceededException), typeof(ImageLimitExceededException), typeof(ImageLimitExceededException)],
            Failures(cost - 1)
        );

        Type?[] Failures(long budget)
        {
            Jbig2Document document = Open(file, new DecodeLimits { MaxDecompressedBytes = budget });
            return
            [
                .. new[] { 0, 1, 0 }.Select(page =>
                    Record.Exception(() => document.Decode(page, Procedures(), CancellationToken.None))?.GetType()
                ),
            ];
        }
    }

    // Once the first page is decoded, the list names a segment the file does not hold: a later page that read it would fail.
    [Fact]
    public void The_references_of_a_kept_dictionary_are_read_once_a_document()
    {
        byte[] file = TwoPagesOfRepeats();
        Jbig2Document document = Open(file);
        byte[] first = document.Decode(0, Procedures(), CancellationToken.None).Data;
        int list = file.AsSpan().IndexOf(Enumerable.Repeat((byte)1, 100).ToArray());
        file.AsSpan(list, 100).Fill(99);
        Assert.Equal(first, document.Decode(1, Procedures(), CancellationToken.None).Data);
        Assert.Throws<MalformedFileException>(() => Open(file).Decode(1, Procedures(), CancellationToken.None));
    }

    [Fact]
    public void A_failed_decode_and_a_pages_own_dictionary_are_not_kept()
    {
        Jbig2Document document = Open(Pages, new DecodeLimits { MaxDecompressedBytes = Budget });
        Assert.Throws<MalformedFileException>(() => document.Decode(3, Procedures(), CancellationToken.None));
        Assert.Throws<ImageLimitExceededException>(() => document.Decode(4, Procedures(), CancellationToken.None));
        Assert.Equal(0, document.SharedUnits);

        document = Open(
            File(PageInformation(0, 1, 8, 4), Symbols(1, 1, [], 1, 1), TextRegion(2, 1, [1], Region(8, 4, 0, 0, Or), 1))
        );
        document.Decode(0, new Jbig2StandIn().Procedures, CancellationToken.None);
        Assert.Equal(0, document.SharedUnits);
    }

    private static byte[] TwoPagesOfRepeats() =>
        File(
            Dictionary(1, [], 1_000),
            Dictionary(2, [.. Enumerable.Repeat(1u, 100)], 1_000),
            PageInformation(10, 1, 8, 4),
            PageInformation(20, 2, 8, 4),
            PageText(1, [2]),
            PageText(2, [2])
        );

    // The coded data of a dictionary here is its number, whether it fails, and its cost.
    private static byte[] Dictionary(uint number, uint[] references, uint cost, bool fails = false) =>
        Symbols(number, 0, references, 1, 1, [(byte)number, (byte)(fails ? 1 : 0), .. U32(cost)]);

    private static byte[] PageText(uint page, uint[] references) =>
        TextRegion(10 * page + 1, page, references, Region(8, 4, 0, 0, Or), 1);

    // A dictionary's symbol is its number as a row of eight pixels; a text region draws its symbols one below the other.
    private static Jbig2SegmentProcedures Procedures(Action? decoded = null) =>
        new()
        {
            SymbolDictionary = (_, data, work) =>
            {
                ReadOnlySpan<byte> coded = data.Span;
                work.Charge(System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(coded[2..]));
                if (coded[1] != 0)
                {
                    throw new MalformedFileException($"JBIG2 segment {coded[0]} is damaged.");
                }

                decoded?.Invoke();
                return new Jbig2SymbolDictionary([Jbig2StandIn.Rows(8, 1, data)], null);
            },
            Text = (parameters, _, work) =>
            {
                work.ChargeBitmap(parameters.Width, parameters.Height);
                var bitmap = new Jbig2Bitmap(parameters.Width, parameters.Height);
                for (int i = 0; i < parameters.Symbols.Count; i++)
                {
                    bitmap.Compose(parameters.Symbols[i], 0, i, Jbig2Operator.Or);
                }

                return bitmap;
            },
        };

    // Each page's rows, or the exception it fails with, by page. A page decoded twice must give the same both times.
    private static string[] Decode(int[] order)
    {
        Jbig2Document document = Open(Pages, new DecodeLimits { MaxDecompressedBytes = Budget });
        var outcomes = new string[9];
        foreach (int page in order)
        {
            string outcome;
            try
            {
                outcome = Convert.ToHexString(document.Decode(page, Procedures(), CancellationToken.None).Data);
            }
            catch (FileFormatException failure)
            {
                outcome = $"{failure.GetType().Name}: {failure.Message}";
            }

            Assert.InRange(document.SharedUnits, 0, Budget);
            Assert.Equal(outcomes[page] ?? outcome, outcome);
            outcomes[page] = outcome;
        }

        return outcomes;
    }
}
