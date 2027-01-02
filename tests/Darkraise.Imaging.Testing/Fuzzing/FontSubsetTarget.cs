using System.Buffers.Binary;
using Darkraise.Text.Fonts;
using Darkraise.Text.Fonts.Subsetting;

namespace Darkraise.Imaging.Testing.Fuzzing;

/// <summary>
/// The <c>font-subset</c> target: the whole input is a font, loaded under the font targets' limits. A subset is made of
/// <see cref="MaxGlyphs"/> of its glyphs, from the one its last two bytes name, and read back.
/// </summary>
/// <remarks>
/// A subset that is made must load, and draw every glyph the font draws, in a box no more than a unit away. A glyph too
/// large for the numbers of a font file is not compared.
/// </remarks>
public static class FontSubsetTarget
{
    /// <summary>The most glyphs asked for in a run.</summary>
    public const int MaxGlyphs = 12;

    // Coordinates a glyf table holds, with room for a contour's own way there.
    private const float Largest = 16_000;

    /// <summary>The target.</summary>
    public static FuzzTarget Target { get; } =
        new(
            "font-subset",
            ["Darkraise.Text.Fonts.Subsetting"],
            [
                "src/Darkraise/Text/Fonts/Subsetting",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FontSubsetTarget.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FontRun.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzTarget.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzOracle.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzVerdict.cs",
            ],
            FontRun.Budgets,
            null,
            false,
            Run,
            FontRun.IsExpected
        );

    private static void Run(ReadOnlyMemory<byte> input, FuzzContext context)
    {
        if (input.Length is < 2 or > FontRun.MaxFileBytes)
            return;
        CancellationToken token = context.CancellationToken;
        FontFile file = FontFile.Read(input, new FontReadOptions { Limits = FontRun.Limits }, token);
        context.MarkIdentifyDone();
        FontFace face = file.Faces[0];
        int first = BinaryPrimitives.ReadUInt16BigEndian(input.Span[^2..]);
        ushort[] glyphs =
        [
            .. Enumerable.Range(0, Math.Min(MaxGlyphs, face.GlyphCount)).Select(i => (ushort)((first + i) % face.GlyphCount)),
        ];
        Check(face.DefaultInstance, glyphs, token);
        if (face.Axes.Count > 0)
            Check(face.CreateInstance(FontRun.Settings(face)), glyphs, token);
    }

    private static void Check(FontInstance font, ushort[] glyphs, CancellationToken cancellationToken)
    {
        FontSubset subset;
        try
        {
            subset = FontSubsetter.Create(font, glyphs, cancellationToken);
        }
        catch (FileFormatException error) when (FontRun.IsExpected(error))
        {
            return;
        }

        FontFormat? format = subset.Format == FontSubsetFormat.Cff ? FontFormat.Cff : null;
        FontInstance read;
        try
        {
            read = FontFile
                .Read(subset.Data, new FontReadOptions { Format = format }, cancellationToken)
                .Faces[0]
                .DefaultInstance;
        }
        catch (FileFormatException error)
        {
            throw new InvalidOperationException("The subset does not load.", error);
        }

        if (read.Face.GlyphCount != subset.Glyphs.Count)
            throw new InvalidOperationException($"The subset has {read.Face.GlyphCount} glyphs, not {subset.Glyphs.Count}.");
        for (int i = 0; i < subset.Glyphs.Count; i++)
        {
            FontBounds? expected;
            try
            {
                expected = font.GetOutline(subset.Glyphs[i], Nowhere.Sink, cancellationToken);
            }
            catch (FileFormatException error) when (FontRun.IsExpected(error))
            {
                continue;
            }

            if (expected is { } far && !(Reach(far) < Largest))
                continue;
            FontBounds? actual;
            try
            {
                actual = read.GetOutline((ushort)i, Nowhere.Sink, cancellationToken);
            }
            catch (FileFormatException error)
            {
                throw new InvalidOperationException($"Glyph {subset.Glyphs[i]} is damaged in the subset.", error);
            }

            if (Distance(expected ?? default, actual ?? default) > 1)
                throw new InvalidOperationException(
                    $"Glyph {subset.Glyphs[i]} lies at {expected}, and at {actual} in the subset."
                );
        }
    }

    private static float Reach(FontBounds box) =>
        Math.Max(Math.Max(Math.Abs(box.XMin), Math.Abs(box.YMin)), Math.Max(Math.Abs(box.XMax), Math.Abs(box.YMax)));

    private static float Distance(FontBounds one, FontBounds other) =>
        Reach(new FontBounds(one.XMin - other.XMin, one.YMin - other.YMin, one.XMax - other.XMax, one.YMax - other.YMax));

    // Nested, so that only a run initializes it: FuzzTargets.All does not, before SharpFuzz maps its trace memory.
    private sealed class Nowhere : IGlyphOutlineSink
    {
        internal static readonly Nowhere Sink = new();

        public void MoveTo(float x, float y) { }

        public void LineTo(float x, float y) { }

        public void QuadraticTo(float controlX, float controlY, float x, float y) { }

        public void CubicTo(float control1X, float control1Y, float control2X, float control2Y, float x, float y) { }

        public void Close() { }
    }
}
