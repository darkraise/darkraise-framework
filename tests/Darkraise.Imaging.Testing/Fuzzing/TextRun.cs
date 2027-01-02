using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Text;
using Darkraise.Text.Fonts;
using Darkraise.Text.Shaping;
using Darkraise.Text.Unicode;

namespace Darkraise.Imaging.Testing.Fuzzing;

/// <summary>
/// What the two text targets share: the cut shaping limits, two small fonts built in code, and the promises a run checks.
/// A run fails when a cluster leaves its text or breaks its cluster level's order, a glyph is placed at no number, a bidi
/// level passes 126, or a grapheme, break, script run or line leaves the text.
/// </summary>
internal static class TextRun
{
    /// <summary>The deepest a bidi level goes: max_depth (125) and one implicit step.</summary>
    public const int MaxBidiLevel = 126;

    /// <summary>The size of an em in the blocks the targets lay out, and the width of their lines.</summary>
    public const float Size = 16;

    public const float LineWidth = 160;

    internal static IReadOnlyList<string> Prefixes { get; } = ["Darkraise.Text.Shaping", "Darkraise.Text.Unicode"];

    // A font and short texts: the font targets' budgets hold.
    internal static FuzzBudgets FontBudgets => FontRun.Budgets;

    // A text of up to 524,288 code units: the shaping buffer asks for about 114 bytes a code unit at once, and a block
    // shapes the text about five times over; TextTargetTests measures the peak input against these.
    internal static FuzzBudgets TextBudgets { get; } =
        new(MaxRequest: 64L << 20, IdentifyBudget: 1L << 20, BufferBudget: 512L << 20, HeapCeiling: 4L << 30);

    // Cut so the costliest inputs stay inside the campaign's 20 s; TextTargetTests measures them. Built on each use,
    // not in the static initializer: the constructor is instrumented code, and the fuzz host runs the initializers
    // while it looks up the target, before SharpFuzz maps its coverage memory (an access violation in every campaign).
    internal static ShapingLimits Limits => new() { MaxOperationFactor = 1_024, MaxMetricWork = 1_048_576 };

    internal static bool IsExpected(Exception error) => FontRun.IsExpected(error);

    // The font module's files, as the font targets name them, and every file of the shaping and Unicode modules.
    internal static IReadOnlyList<string> Sources(string target) =>
        [
            .. FontRun.Sources(target),
            "src/Darkraise/Text/Shaping/ArabicPuaMap.g.cs",
            "src/Darkraise/Text/Shaping/Directions.cs",
            "src/Darkraise/Text/Shaping/FeatureMap.cs",
            "src/Darkraise/Text/Shaping/FontFallback.cs",
            "src/Darkraise/Text/Shaping/FontFeature.cs",
            "src/Darkraise/Text/Shaping/GlyphInfo.cs",
            "src/Darkraise/Text/Shaping/GlyphMetrics.cs",
            "src/Darkraise/Text/Shaping/GlyphRun.cs",
            "src/Darkraise/Text/Shaping/LineOverflow.cs",
            "src/Darkraise/Text/Shaping/LineRun.cs",
            "src/Darkraise/Text/Shaping/NominalGlyphs.cs",
            "src/Darkraise/Text/Shaping/Normalizer.cs",
            "src/Darkraise/Text/Shaping/OpenType",
            "src/Darkraise/Text/Shaping/OpenTypeLanguageTags.g.cs",
            "src/Darkraise/Text/Shaping/OpenTypeTags.cs",
            "src/Darkraise/Text/Shaping/ShapePlan.cs",
            "src/Darkraise/Text/Shaping/ShapedGlyph.cs",
            "src/Darkraise/Text/Shaping/Shapers",
            "src/Darkraise/Text/Shaping/ShapingBudget.cs",
            "src/Darkraise/Text/Shaping/ShapingBuffer.cs",
            "src/Darkraise/Text/Shaping/ShapingClusterLevel.cs",
            "src/Darkraise/Text/Shaping/ShapingDirection.cs",
            "src/Darkraise/Text/Shaping/ShapingFallback.cs",
            "src/Darkraise/Text/Shaping/ShapingFlags.cs",
            "src/Darkraise/Text/Shaping/ShapingFont.cs",
            "src/Darkraise/Text/Shaping/ShapingLimits.cs",
            "src/Darkraise/Text/Shaping/ShapingOptions.cs",
            "src/Darkraise/Text/Shaping/ShapingPipeline.cs",
            "src/Darkraise/Text/Shaping/ShapingWarning.cs",
            "src/Darkraise/Text/Shaping/TextBlock.cs",
            "src/Darkraise/Text/Shaping/TextLine.cs",
            "src/Darkraise/Text/Shaping/TextShaper.cs",
            "src/Darkraise/Text/Shaping/TextStyleRun.cs",
            "src/Darkraise/Text/Shaping/UnicodeFunctions.cs",
            "src/Darkraise/Text/Unicode/BidiDirection.cs",
            "src/Darkraise/Text/Unicode/BidiParagraph.cs",
            "src/Darkraise/Text/Unicode/BidiParagraphEnumerator.cs",
            "src/Darkraise/Text/Unicode/BidiReordering.cs",
            "src/Darkraise/Text/Unicode/BidiResolver.cs",
            "src/Darkraise/Text/Unicode/BidiRun.cs",
            "src/Darkraise/Text/Unicode/Data",
            "src/Darkraise/Text/Unicode/GraphemeEnumerator.cs",
            "src/Darkraise/Text/Unicode/Graphemes.cs",
            "src/Darkraise/Text/Unicode/LineBreakEnumerator.cs",
            "src/Darkraise/Text/Unicode/LineBreakOpportunity.cs",
            "src/Darkraise/Text/Unicode/LineBreaks.cs",
            "src/Darkraise/Text/Unicode/Normalization.cs",
            "src/Darkraise/Text/Unicode/ScriptExtensions.cs",
            "src/Darkraise/Text/Unicode/ScriptRun.cs",
            "src/Darkraise/Text/Unicode/ScriptRunEnumerator.cs",
            "src/Darkraise/Text/Unicode/ScriptRuns.cs",
            "src/Darkraise/Text/Unicode/SpecialCasing.g.cs",
            "src/Darkraise/Text/Unicode/TextRange.cs",
            "src/Darkraise/Text/Unicode/UnicodeProperties.cs",
            "src/Darkraise/Text/Unicode/UnicodePropertyValues.cs",
            "src/Darkraise/Text/Unicode/UnicodeScript.g.cs",
            "src/Darkraise/Text/Unicode/Utf16.cs",
            "tests/Darkraise.Imaging.Testing/Fuzzing/TextRun.cs",
        ];

    /// <summary>Printable ASCII, U+0020 to U+007E, to glyphs 1 to 95, each 600 units wide.</summary>
    internal static byte[] LatinFont { get; } = Font(96, 600, Groups(12, 0x20, 0x7E, 1));

    /// <summary>Every code point to glyph 1 (a format 13 subtable), 1,000 units wide.</summary>
    internal static byte[] EveryCharacterFont { get; } = Font(2, 1_000, Groups(13, 0, 0x10FFFF, 1));

    internal static ShapingFont Load(byte[] font, CancellationToken cancellationToken) =>
        ShapingFont.Create(
            FontFile.Read(font, cancellationToken: cancellationToken).Faces[0].DefaultInstance,
            Limits,
            cancellationToken
        );

    /// <summary>The bytes as UTF-16 code units, little-endian; an odd last byte is left out.</summary>
    internal static string Utf16(ReadOnlySpan<byte> bytes) => new(MemoryMarshal.Cast<byte, char>(bytes[..(bytes.Length & ~1)]));

    /// <summary>Lays the text out with one style over the fonts and checks its lines.</summary>
    internal static void LayOut(string text, FontFallback fonts, LineOverflow overflow, CancellationToken cancellationToken)
    {
        TextStyleRun[] runs = text.Length == 0 ? [] : [new TextStyleRun(0, text.Length, fonts, Size, [], null)];
        TextBlock block = TextBlock.Create(text, runs, BidiDirection.Auto, cancellationToken);
        Promise(block.Text == text, "A block holds another text.");
        CheckLines(block.BreakLines(LineWidth, overflow, cancellationToken), text.Length);
    }

    /// <summary>Clusters stay in the run and, at a monotone level, in the direction's order; positions are numbers.</summary>
    internal static void CheckRun(GlyphRun run, ShapingClusterLevel level)
    {
        ReadOnlySpan<ShapedGlyph> glyphs = run.Glyphs.Span;
        bool backward = run.Direction is ShapingDirection.RightToLeft or ShapingDirection.BottomToTop;
        bool monotone = level is ShapingClusterLevel.MonotoneGraphemes or ShapingClusterLevel.MonotoneCharacters;
        int end = run.Start + run.Length;
        for (int i = 0; i < glyphs.Length; i++)
        {
            ShapedGlyph glyph = glyphs[i];
            Promise(glyph.Cluster >= run.Start && glyph.Cluster < end, $"The cluster {glyph.Cluster} leaves the run.");
            Promise(
                float.IsFinite(glyph.XAdvance)
                    && float.IsFinite(glyph.YAdvance)
                    && float.IsFinite(glyph.XOffset)
                    && float.IsFinite(glyph.YOffset),
                "A glyph is placed at no number."
            );
            if (monotone && i > 0)
            {
                int previous = glyphs[i - 1].Cluster;
                Promise(backward ? glyph.Cluster <= previous : glyph.Cluster >= previous, $"The clusters break {level}'s order.");
            }
        }
    }

    /// <summary>The graphemes, bidi paragraphs, breaks and script runs of the text each cover it in order.</summary>
    internal static void CheckSegments(string text, CancellationToken cancellationToken)
    {
        int at = 0;
        foreach (TextRange grapheme in Graphemes.Enumerate(text, cancellationToken))
        {
            Promise(grapheme.Start == at && grapheme.Length > 0, "A grapheme leaves its place.");
            at += grapheme.Length;
        }

        Promise(at == text.Length, "The graphemes do not cover the text.");

        at = 0;
        foreach (TextRange range in BidiParagraph.Split(text))
        {
            Promise(range.Start == at && range.Length > 0, "A bidi paragraph leaves its place.");
            at += range.Length;
            foreach (BidiDirection direction in (BidiDirection[])[BidiDirection.Auto, BidiDirection.RightToLeft])
            {
                BidiParagraph paragraph = BidiParagraph.Create(
                    text.AsSpan(range.Start, range.Length),
                    direction,
                    cancellationToken
                );
                Promise(paragraph.Length == range.Length, "A bidi paragraph has another length.");
                foreach (byte level in paragraph.Levels)
                {
                    Promise(level <= MaxBidiLevel, $"A bidi level is {level}.");
                }

                int covered = 0;
                foreach (BidiRun run in paragraph.GetVisualRuns(0, paragraph.Length))
                {
                    Promise(run.Length > 0 && run.Level <= MaxBidiLevel, "A visual run is empty or too deep.");
                    covered += run.Length;
                }

                Promise(covered == paragraph.Length, "The visual runs do not cover the line.");
            }
        }

        Promise(at == text.Length, "The bidi paragraphs do not cover the text.");

        int last = 0;
        foreach (LineBreakOpportunity opportunity in LineBreaks.Enumerate(text, cancellationToken))
        {
            Promise(
                opportunity.Index > last && opportunity.Index <= text.Length,
                $"The break at {opportunity.Index} leaves the text."
            );
            last = opportunity.Index;
        }

        Promise(last == text.Length, "The text does not end in a break.");

        at = 0;
        foreach (ScriptRun run in ScriptRuns.Enumerate(text, cancellationToken))
        {
            Promise(run.Start == at && run.Length > 0, "A script run leaves its place.");
            at += run.Length;
        }

        Promise(at == text.Length, "The script runs do not cover the text.");
    }

    /// <summary>Lines follow one another inside the text, and each run of a line inside it.</summary>
    internal static void CheckLines(IReadOnlyList<TextLine> lines, int length)
    {
        int end = 0;
        foreach (TextLine line in lines)
        {
            Promise(line.Start >= end && line.Length >= 0 && line.Start + line.Length <= length, "A line leaves the text.");
            end = line.Start + line.Length;
            foreach (LineRun run in line.Runs)
            {
                Promise(run.Level <= MaxBidiLevel, $"A line run's level is {run.Level}.");
                Promise(run.Run.Start >= line.Start && run.Run.Start + run.Run.Length <= end, "A run leaves its line.");
                CheckRun(run.Run, ShapingClusterLevel.MonotoneGraphemes);
            }
        }
    }

    // Whether every character of the cluster is default-ignorable, the one case FontFallback selects no font for.
    internal static bool IsDefaultIgnorable(ReadOnlySpan<char> cluster)
    {
        for (int i = 0; i < cluster.Length; )
        {
            if (!UnicodeFunctions.IsDefaultIgnorable(Darkraise.Text.Unicode.Utf16.Read(cluster, i, out int width)))
            {
                return false;
            }

            i += width;
        }

        return true;
    }

    internal static void Promise(bool holds, string broken)
    {
        if (!holds)
        {
            throw new InvalidOperationException(broken);
        }
    }

    // A face of `glyphs` glyphs without outlines, each `advance` units wide in an em of 1,000 (.notdef 500), whose cmap
    // is one (3, 10) subtable.
    private static byte[] Font(int glyphs, int advance, byte[] subtable)
    {
        var metrics = new List<int> { 500, 0 };
        for (int glyph = 1; glyph < glyphs; glyph++)
        {
            metrics.AddRange([advance, 0]);
        }

        (string Tag, byte[] Data)[] tables =
        [
            ("cmap", [.. Words(0, 1, 3, 10), .. Long(12), .. subtable]),
            ("head", Words([0, 1, .. new int[7], 1_000, .. new int[8], 0, -200, 1_000, 800, 0, 0, 0, 0, 0])),
            ("hhea", Words([1, 0, 800, -200, 0, .. new int[12], glyphs])),
            ("hmtx", Words([.. metrics])),
            ("maxp", Words(0, 0x5000, glyphs)),
        ];
        var directory = new List<byte>([.. Words(1, 0, tables.Length, 0, 0, 0)]);
        var data = new List<byte>();
        int start = 12 + (16 * tables.Length);
        foreach ((string tag, byte[] table) in tables)
        {
            directory.AddRange([.. Encoding.ASCII.GetBytes(tag), 0, 0, 0, 0, .. Long(start + data.Count), .. Long(table.Length)]);
            data.AddRange(table);
            data.AddRange(new byte[data.Count % 4 == 0 ? 0 : 4 - (data.Count % 4)]);
        }

        return [.. directory, .. data];
    }

    // A format 12 or 13 subtable of one group.
    private static byte[] Groups(int format, int first, int last, int glyph) =>
        [.. Words(format, 0), .. Long(28), .. Long(0), .. Long(1), .. Long(first), .. Long(last), .. Long(glyph)];

    private static byte[] Words(params int[] values)
    {
        var bytes = new byte[2 * values.Length];
        for (int i = 0; i < values.Length; i++)
        {
            BinaryPrimitives.WriteUInt16BigEndian(bytes.AsSpan(2 * i), unchecked((ushort)values[i]));
        }

        return bytes;
    }

    private static byte[] Long(int value)
    {
        var bytes = new byte[4];
        BinaryPrimitives.WriteInt32BigEndian(bytes, value);
        return bytes;
    }
}
