using Darkraise.Text.Shaping;

namespace Darkraise.Imaging.Testing.Fuzzing;

/// <summary>
/// The <c>text-paragraph</c> target: the whole input is UTF-16 text, little-endian, run through graphemes, bidi paragraphs
/// at two base directions, line breaks and script runs, then laid out in a block over two fonts built in code.
/// </summary>
public static class TextParagraphTarget
{
    public static FuzzTarget Target { get; } =
        new(
            "text-paragraph",
            TextRun.Prefixes,
            TextRun.Sources("TextParagraphTarget.cs"),
            TextRun.TextBudgets,
            "text-paragraph.dict",
            false,
            Run,
            TextRun.IsExpected
        );

    private static void Run(ReadOnlyMemory<byte> input, FuzzContext context)
    {
        CancellationToken token = context.CancellationToken;
        string text = TextRun.Utf16(input.Span);
        context.MarkIdentifyDone();
        TextRun.CheckSegments(text, token);
        var fonts = new FontFallback([TextRun.Load(TextRun.LatinFont, token), TextRun.Load(TextRun.EveryCharacterFont, token)]);
        TextRun.LayOut(text, fonts, LineOverflow.BreakClusters, token);
    }
}
