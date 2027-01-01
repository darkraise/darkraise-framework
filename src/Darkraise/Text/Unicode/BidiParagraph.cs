using System.Buffers;

namespace Darkraise.Text.Unicode;

/// <summary>
/// One paragraph resolved by the Unicode Bidirectional Algorithm (UAX #9, Unicode 16.0): its paragraph level, the
/// embedding level of every code unit, and the visual runs of any line of it. Offsets are UTF-16 code-unit indices;
/// the two units of a surrogate pair share their values, and a lone surrogate counts as a character of class L. An
/// instance is immutable and may be shared between threads.
/// </summary>
public sealed class BidiParagraph
{
    private readonly byte[] _levels;
    private readonly BidiClass[] _classes;

    private BidiParagraph(byte paragraphLevel, byte[] levels, BidiClass[] classes)
    {
        ParagraphLevel = paragraphLevel;
        _levels = levels;
        _classes = classes;
    }

    /// <summary>The paragraph embedding level: 0 for a left-to-right paragraph, 1 for a right-to-left one.</summary>
    public byte ParagraphLevel { get; }

    /// <summary>The number of code units in the paragraph.</summary>
    public int Length => _levels.Length;

    /// <summary>
    /// The resolved embedding level of each code unit after rule I2, before rule L1 resets separators and trailing
    /// white space per line (<see cref="GetVisualRuns"/> applies it). A character rule X9 removes (an embedding,
    /// override or pop character, or Bidi_Class BN) has the level of the character before it, or the paragraph level.
    /// </summary>
    public ReadOnlySpan<byte> Levels => _levels;

    /// <summary>Enumerates the paragraphs of a text (rule P1), each to be resolved with <see cref="Create"/>.</summary>
    /// <param name="text">The text.</param>
    public static BidiParagraphEnumerator Split(ReadOnlySpan<char> text) => new(text);

    /// <summary>Resolves the embedding levels of one paragraph, as <see cref="Split"/> gives it.</summary>
    /// <param name="paragraph">The paragraph; a paragraph separator inside it does not end it.</param>
    /// <param name="direction">The paragraph's base direction, or <see cref="BidiDirection.Auto"/> for rules P2 and P3.</param>
    /// <param name="cancellationToken">Checked every 4,096 code units.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="direction"/> is not a defined value.</exception>
    /// <exception cref="OperationCanceledException">The token was cancelled.</exception>
    public static BidiParagraph Create(
        ReadOnlySpan<char> paragraph,
        BidiDirection direction,
        CancellationToken cancellationToken = default
    )
    {
        long steps = 0;
        return CreateCounting(paragraph, direction, ref steps, cancellationToken);
    }

    /// <summary>Bidi_Mirroring_Glyph (rule L4): the character whose glyph mirrors this one's, for a right-to-left run.</summary>
    /// <param name="codePoint">The code point.</param>
    /// <param name="mirror">The mirroring character, or 0.</param>
    /// <returns>Whether BidiMirroring.txt names a mirroring character; a Bidi_Mirrored character without one needs a
    /// mirrored glyph from its font.</returns>
    public static bool TryGetMirror(int codePoint, out int mirror) => UnicodeProperties.TryGetMirror(codePoint, out mirror);

    /// <summary>
    /// The runs of one line of the paragraph in visual order, left to right: rule L1 resets segment and paragraph
    /// separators, and the white space, isolate and X9-removed characters before them or at the line's end, to the
    /// paragraph level; rule L2 reverses the runs.
    /// </summary>
    /// <param name="start">The index of the line's first code unit.</param>
    /// <param name="length">The number of code units in the line.</param>
    /// <exception cref="ArgumentOutOfRangeException">The line does not lie in the paragraph.</exception>
    public BidiRun[] GetVisualRuns(int start, int length)
    {
        long steps = 0;
        return GetVisualRunsCounting(start, length, ref steps);
    }

    internal static BidiParagraph CreateCounting(
        ReadOnlySpan<char> paragraph,
        BidiDirection direction,
        ref long steps,
        CancellationToken cancellationToken
    )
    {
        CheckDirection(direction);
        cancellationToken.ThrowIfCancellationRequested();
        int length = paragraph.Length;
        var unitClasses = new BidiClass[length];
        int[] codePointArray = ArrayPool<int>.Shared.Rent(Math.Max(length, 1));
        BidiClass[] classArray = ArrayPool<BidiClass>.Shared.Rent(Math.Max(length, 1));
        byte[] levelArray = ArrayPool<byte>.Shared.Rent(Math.Max(length, 1));
        try
        {
            int count = 0;
            for (int i = 0; i < length; i++)
            {
                if ((i & 4095) == 0)
                    cancellationToken.ThrowIfCancellationRequested();
                int codePoint = paragraph[i];
                bool pair = char.IsHighSurrogate(paragraph[i]) && i + 1 < length && char.IsLowSurrogate(paragraph[i + 1]);
                if (pair)
                    codePoint = 0x10000 + ((codePoint - 0xD800) << 10) + (paragraph[i + 1] - 0xDC00);
                BidiClass type = UnicodeProperties.GetBidiClass(codePoint);
                codePointArray[count] = codePoint;
                classArray[count] = type;
                count++;
                unitClasses[i] = type;
                if (pair)
                    unitClasses[++i] = type;
            }

            byte paragraphLevel = BidiResolver.Resolve(
                classArray.AsSpan(0, count),
                codePointArray.AsSpan(0, count),
                direction,
                levelArray.AsSpan(0, count),
                ref steps,
                cancellationToken
            );

            var levels = new byte[length];
            for (int i = 0, c = 0; i < length; i++, c++)
            {
                levels[i] = levelArray[c];
                if (char.IsHighSurrogate(paragraph[i]) && i + 1 < length && char.IsLowSurrogate(paragraph[i + 1]))
                    levels[++i] = levelArray[c];
            }
            steps += 2L * length;
            return new BidiParagraph(paragraphLevel, levels, unitClasses);
        }
        finally
        {
            ArrayPool<int>.Shared.Return(codePointArray);
            ArrayPool<BidiClass>.Shared.Return(classArray);
            ArrayPool<byte>.Shared.Return(levelArray);
        }
    }

    // A paragraph all at one level, whatever its characters are: a part of another one, whose levels are resolved.
    internal static BidiParagraph AtLevel(int length, byte level)
    {
        var levels = new byte[length];
        levels.AsSpan().Fill(level);
        return new BidiParagraph(level, levels, new BidiClass[length]);
    }

    // A paragraph given as Bidi_Class values, one per character and without paired brackets, as BidiTest.txt gives it.
    internal static BidiParagraph FromClasses(ReadOnlySpan<BidiClass> classes, BidiDirection direction)
    {
        CheckDirection(direction);
        long steps = 0;
        var levels = new byte[classes.Length];
        byte paragraphLevel = BidiResolver.Resolve(classes, [], direction, levels, ref steps, CancellationToken.None);
        return new BidiParagraph(paragraphLevel, levels, classes.ToArray());
    }

    internal BidiRun[] GetVisualRunsCounting(int start, int length, ref long steps)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(start);
        ArgumentOutOfRangeException.ThrowIfNegative(length);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(start, Length);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(length, Length - start);
        if (length == 0)
            return [];

        byte[] lineArray = ArrayPool<byte>.Shared.Rent(length);
        try
        {
            Span<byte> line = lineArray.AsSpan(0, length);
            ApplyLineRule(start, line);
            steps += length;
            return BidiReordering.Reorder(line, start, ref steps);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(lineArray);
        }
    }

    // L1, scanning back from the line's end.
    private void ApplyLineRule(int start, Span<byte> line)
    {
        bool trailing = true;
        for (int i = line.Length - 1; i >= 0; i--)
        {
            BidiClass type = _classes[start + i];
            if (type is BidiClass.S or BidiClass.B)
            {
                line[i] = ParagraphLevel;
                trailing = true;
            }
            else if (trailing && ResetsBeforeSeparator(type))
            {
                line[i] = ParagraphLevel;
            }
            else
            {
                line[i] = _levels[start + i];
                trailing = false;
            }
        }
    }

    // White space and isolate formatting characters, with the characters X9 removes (section 5.2).
    private static bool ResetsBeforeSeparator(BidiClass type) =>
        type
            is BidiClass.WS
                or BidiClass.LRI
                or BidiClass.RLI
                or BidiClass.FSI
                or BidiClass.PDI
                or BidiClass.BN
                or BidiClass.LRE
                or BidiClass.RLE
                or BidiClass.LRO
                or BidiClass.RLO
                or BidiClass.PDF;

    private static void CheckDirection(BidiDirection direction)
    {
        if (direction is < BidiDirection.Auto or > BidiDirection.RightToLeft)
            throw new ArgumentOutOfRangeException(nameof(direction), direction, "The direction is not a defined value.");
    }
}
