using Darkraise.IO.Compression;

namespace Darkraise.Imaging.Testing.Fuzzing;

/// <summary>
/// The <c>ccitt-fax</c> target: a selector byte, then compressed fax data. <c>selector % 4</c> is the coding (Modified
/// Huffman, Group 3 one-dimensional, Group 3 two-dimensional, Group 4); <c>(selector / 4) % 2</c> splits the data at its
/// middle into two strips, the second begun with <see cref="CcittFaxDecoder.Restart"/> as a TIFF page begins its next
/// strip; <c>selector / 8</c> is the line width, an entry of <see cref="Widths"/>. The data is decoded twice, as
/// lines that follow each other bit by bit and as lines that each begin on a byte (PDF's <c>EncodedByteAlign</c>), each
/// time until it ends or a strip holds <see cref="MaxLines"/> lines or <see cref="MaxPixels"/> pixels. The decoder
/// recovers from any damage, so every exception fails the run, and so does a line that breaks
/// <see cref="CcittFaxDecoder.ReadLine"/>'s contract: a write past its bytes or past its width, a damaged line without a
/// problem or a whole one with one, a line after the end that is not zero samples, or a line after the end that is not
/// past it. After every line, <see cref="CcittFaxDecoder.FinishBlock"/> must give a length inside the strip.
/// </summary>
/// <remarks>
/// A strip's work is bounded by its lines, each at most one run a pixel, so <see cref="MaxLines"/> and
/// <see cref="MaxPixels"/> bound a run; a line that consumes no data is read as damaged again and again, as libtiff
/// reads it, each with its problem's text, so <see cref="MaxLines"/> also bounds the heap. Group 4 codes a line equal
/// to the line above in one bit a change, and the slowest input, <c>seeds/fuzz-worst.ccitt</c>, is such lines of
/// alternating pixels at 1,024 a line: about eight million runs from one MiB. The figures:
/// <list type="bullet">
/// <item><c>MaxRequest</c>, 1 MiB: one run array of the widest line, 131,073 entries of 4 bytes in a two-dimensional
/// coding, which doubles libtiff's 65,536 runs, and one entry more for the run a line may append.</item>
/// <item><c>IdentifyBudget</c> equals <c>BufferBudget</c>, 2,097,168 bytes: the widest two-dimensional line's two run
/// arrays in each of the two decodes, all an input requests; there is no identify phase.</item>
/// <item><c>HeapCeiling</c>, 32 MiB: the arrays, the target's one row and the problem texts of up to
/// <see cref="MaxLines"/> damaged lines in each of two strips, read twice.</item>
/// </list>
/// Measured in Release on 2026-12-23: the worst seed's 8,186 lines ran in 0.1 s and requested 33,808 bytes, the largest
/// request 8,452, with 43 KB on the heap; the corpus input with the most damaged lines left 18 MB on it.
/// </remarks>
public static class CcittFaxTarget
{
    /// <summary>libfuzzer-dotnet's input ceiling: more data returns before the decoder.</summary>
    public const int MaxDataBytes = 1_048_576;

    /// <summary>The most lines a strip is read for.</summary>
    public const int MaxLines = 65_536;

    /// <summary>The most pixels a strip is read for.</summary>
    public const long MaxPixels = 16_777_216;

    /// <summary>
    /// The line widths <c>selector / 8</c> picks: each side of the byte and 32-run boundaries, the conformance cases'
    /// widths (32, 64, 200 and 2,700), the fax page widths (1,728, 2,048, 2,432 and 3,456) and TIFF's widest.
    /// </summary>
    public static IReadOnlyList<int> Widths { get; } =
    [
        1,
        2,
        7,
        8,
        9,
        15,
        16,
        17,
        31,
        32,
        33,
        63,
        64,
        65,
        127,
        128,
        200,
        255,
        256,
        257,
        511,
        512,
        1_024,
        1_025,
        1_728,
        2_048,
        2_432,
        2_700,
        3_456,
        4_096,
        8_192,
        65_535,
    ];

    internal static FuzzBudgets Budgets { get; } =
        new(MaxRequest: 1_048_576, IdentifyBudget: 2_097_168, BufferBudget: 2_097_168, HeapCeiling: 33_554_432);

    // Declared after Widths and Budgets: static properties initialize in text order.
    public static FuzzTarget Target { get; } =
        new(
            "ccitt-fax",
            ["Darkraise.IO"],
            [
                "src/Darkraise/IO/Compression/CcittFaxDecoder.cs",
                "src/Darkraise/IO/Compression/CcittFaxTables.cs",
                "src/Darkraise/IO/AllocationHook.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/CcittFaxTarget.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzTarget.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzOracle.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzVerdict.cs",
            ],
            Budgets,
            "ccitt-fax.dict",
            false,
            Run,
            static _ => false
        );

    /// <summary>The selector byte of <paramref name="coding"/>, read in one strip or two, at <paramref name="width"/>.</summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="width"/> is not one of <see cref="Widths"/>.</exception>
    public static byte Selector(int coding, bool split, int width)
    {
        int index = Widths.ToList().IndexOf(width);
        ArgumentOutOfRangeException.ThrowIfNegative(index, nameof(width));
        return (byte)((coding & 3) | (split ? 4 : 0) | (index << 3));
    }

    // Built per run, never in a static initializer: under a campaign, instrumented code may run only once the
    // fuzzer's trace map exists, and the decoder is instrumented.
    private static void Run(ReadOnlyMemory<byte> input, FuzzContext context)
    {
        if (input.IsEmpty || input.Length - 1 > MaxDataBytes)
            return;
        byte selector = input.Span[0];
        ReadOnlyMemory<byte> data = input[1..];
        var coding = (CcittFaxCoding)(selector & 3);
        bool split = (selector & 4) != 0;
        int width = Widths[selector >> 3];
        int rowBytes = (width + 7) / 8;
        // One byte past the line's bytes, which the decoder must leave alone.
        var row = new byte[rowBytes + 1];

        ReadOnlyMemory<byte> first = split ? data[..(data.Length / 2)] : data;
        foreach (bool byteAligned in (ReadOnlySpan<bool>)[false, true])
        {
            var decoder = new CcittFaxDecoder(first, new CcittFaxOptions(coding, byteAligned), width);
            ReadStrip(decoder, first.Length, row, rowBytes, width, context.CancellationToken);
            if (split)
            {
                ReadOnlyMemory<byte> second = data[(data.Length / 2)..];
                decoder.Restart(second);
                ReadStrip(decoder, second.Length, row, rowBytes, width, context.CancellationToken);
            }
        }
    }

    private static void ReadStrip(
        CcittFaxDecoder decoder,
        int stripBytes,
        byte[] row,
        int rowBytes,
        int width,
        CancellationToken token
    )
    {
        long lines = Math.Min(MaxLines, MaxPixels / width);
        for (long line = 0; line < lines; line++)
        {
            token.ThrowIfCancellationRequested();
            row.AsSpan().Fill(0xA5);
            CcittFaxLine read = decoder.ReadLine(row);
            Check(decoder, stripBytes, row, rowBytes, width, line, read);
            if (read == CcittFaxLine.PastEnd)
            {
                row.AsSpan().Fill(0xA5);
                CcittFaxLine after = decoder.ReadLine(row);
                if (after != CcittFaxLine.PastEnd)
                    throw new InvalidOperationException($"Line {line + 1} is {after} after the end.");
                Check(decoder, stripBytes, row, rowBytes, width, line + 1, after);
                return;
            }
        }
    }

    private static void Check(
        CcittFaxDecoder decoder,
        int stripBytes,
        byte[] row,
        int rowBytes,
        int width,
        long line,
        CcittFaxLine read
    )
    {
        if (row[rowBytes] != 0xA5)
            throw new InvalidOperationException($"Line {line} wrote past its {rowBytes} bytes.");
        int padding = (rowBytes * 8) - width;
        if (padding > 0 && (row[rowBytes - 1] & ((1 << padding) - 1)) != 0)
            throw new InvalidOperationException($"Line {line} set bits past its width of {width}.");
        if ((read == CcittFaxLine.Damaged) != (decoder.Problem is not null))
            throw new InvalidOperationException($"Line {line} is {read} with the problem '{decoder.Problem}'.");
        if (read == CcittFaxLine.PastEnd && row.AsSpan(0, rowBytes).ContainsAnyExcept((byte)0))
            throw new InvalidOperationException($"Line {line} is past the end and not zero samples.");
        int block = decoder.FinishBlock();
        if (block < 0 || block > stripBytes)
            throw new InvalidOperationException($"After line {line} the block ends at {block} of {stripBytes} bytes.");
    }
}
