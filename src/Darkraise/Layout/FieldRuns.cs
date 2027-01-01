using Darkraise.Css;
using Darkraise.Layout.Text;
using Darkraise.Text.Unicode;

namespace Darkraise.Layout;

/// <summary>
/// The parts of a line of a form field's text, each of one direction, as they are seen from the left (UAX #9): a field shows its
/// text without boxes for it, so its paragraphs are resolved here.
/// </summary>
internal static class FieldRuns
{
    // A line of more parts stays one run, so that a text of ever changing direction makes no item for each letter.
    internal const int MostParts = 64;

    internal readonly record struct Part(int Start, string Text, float[] Advances, TextRunContext? Context);

    // Null for a line that is one run from left to right, or that has too many parts.
    internal static List<Part>? Of(LayoutContext context, ComputedStyle style, FontInfo font, string text)
    {
        bool isRightToLeft = style.Flow.IsRightToLeft;
        if (text.Length == 0 || !isRightToLeft && !Characters.MayJoin(text))
            return null;
        long steps = text.Length;
        BidiRun[]? runs = Resolve(text, isRightToLeft, ref steps);
        context.Step((int)Math.Min(steps, int.MaxValue));
        if (runs is null)
            return null;
        var spacing = TextSpacing.Of(style);
        // Digits go with the letters around them, which can stand in another part.
        bool[]? kept = spacing.KeptTogether(text);
        var joining = new JoiningText(text, []);
        var parts = new List<Part>(runs.Length);
        foreach (BidiRun run in runs)
        {
            string part = text.Substring(run.Start, run.Length);
            TextRunContext? around = joining.ContextOf(run.Start, run.Length, run.IsRightToLeft);
            float[] carets = new float[part.Length + 1];
            context.Measurer.MeasureRun(font.Handle, part, around, carets, out _);
            ReadOnlySpan<bool> keptPart = kept is null ? default : kept.AsSpan(run.Start, run.Length);
            parts.Add(new Part(run.Start, part, spacing.Advances(part, carets, keptPart), around));
        }
        return parts;
    }

    // The runs of a line from the left; null for a line that is one from left to right, or that has too many.
    internal static BidiRun[]? Resolve(string text, bool isRightToLeft, ref long steps)
    {
        if (text.Length == 0 || !isRightToLeft && !Characters.MayJoin(text))
            return null;
        var paragraph = BidiParagraph.CreateCounting(
            text,
            isRightToLeft ? BidiDirection.RightToLeft : BidiDirection.LeftToRight,
            ref steps,
            CancellationToken.None
        );
        if (!paragraph.Levels.ContainsAnyExcept((byte)0))
            return null;
        BidiRun[] runs = paragraph.GetVisualRunsCounting(0, text.Length, ref steps);
        return runs.Length > MostParts ? null : runs;
    }
}
