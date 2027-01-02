using System.Buffers;
using System.Globalization;
using System.Text;
using Darkraise.Css;
using Darkraise.Css.Values;
using Darkraise.Layout.Text;
using Darkraise.Text.Html.Core;

namespace Darkraise.Layout;

// font-variant-caps: small-caps, petite-caps and both for all letters, made as Chrome makes them where a font has no such letters: capitals
// in a smaller size. The text itself keeps its letters, for lines, selection and search; only its measure and its paint
// see the capitals.
internal static class SmallCaps
{
    private const float Scale = 0.7f;

    private static readonly CssProperty Caps = CssProperties.Find("font-variant-caps")!;

    // Whether a style has small capitals, and whether all its characters are small.
    internal static bool Has(ComputedStyle style, out bool all)
    {
        string value = style.Keyword(Caps);
        all = value is "all-small-caps" or "all-petite-caps";
        return all || value is "small-caps" or "petite-caps";
    }

    internal static FontQuery QueryOf(ComputedStyle style)
    {
        FontQuery query = LayoutContext.QueryOf(style);
        // Chrome rounds the size to whole device pixels.
        float ratio = (float)style.Lengths.DevicePixelRatio;
        float size = MathF.Round(query.Size * ratio * Scale, MidpointRounding.AwayFromZero) / ratio;
        return new FontQuery(query.Families, size, query.Weight, query.Slant) { Traits = query.Traits };
    }

    // The end of the characters from a place on that have one size. A mark has that of its letter.
    internal static int RunEnd(ReadOnlySpan<char> text, int start, bool all, out bool isSmall)
    {
        isSmall = all;
        if (all)
            return text.Length;
        int at = start;
        while (at < text.Length)
        {
            int length = 1;
            bool small;
            char c = text[at];
            if (char.IsAscii(c))
                small = char.IsAsciiLetterLower(c);
            else
            {
                if (Rune.DecodeFromUtf16(text[at..], out Rune rune, out length) != OperationStatus.Done)
                    small = false;
                else if (at > start && Rune.GetUnicodeCategory(rune) is UnicodeCategory.NonSpacingMark)
                    small = isSmall;
                else
                    small = HasCapital(rune);
            }
            if (at == start)
                isSmall = small;
            else if (small != isSmall)
                return at;
            at += length;
        }
        return at;
    }

    private static bool HasCapital(Rune rune)
    {
        if (Rune.ToUpperInvariant(rune) != rune)
            return true;
        if (Rune.GetUnicodeCategory(rune) != UnicodeCategory.LowercaseLetter)
            return false;
        string letter = rune.ToString();
        return TextCase.ToUpper(letter, CaseLanguage.None, out _) != letter;
    }

    // The caret offsets of a text's own characters, each as wide as the capitals shown for it. Around: the
    // context of the text, null for none, which starts at a place in the joining one; each size has its own there, but upright
    // letters, which join nothing, have one for all.
    internal static void Measure(
        string text,
        bool all,
        FontHandle font,
        FontHandle smallFont,
        HtmlElement? element,
        Span<float> carets,
        LayoutContext context,
        TextRunContext? around,
        JoiningText? joining,
        int first
    )
    {
        float x = 0;
        carets[0] = 0;
        for (int start = 0; start < text.Length; )
        {
            int end = RunEnd(text, start, all, out bool isSmall);
            string part = text[start..end];
            string shown = isSmall ? context.Capitals(part, element, out int[]? origins) : Plain(part, out origins);
            float[] offsets = new float[shown.Length + 1];
            context.Step(shown.Length);
            FontHandle used = isSmall ? smallFont : font;
            TextRunContext? beside = around is null or { IsUpright: true }
                ? around
                : joining!.ContextOf(first + start, end - start, around.IsRightToLeft);
            if (beside is not null)
                context.Measurer.MeasureRun(used, shown, beside, offsets, out _);
            else
                context.Measurer.MeasureRun(used, shown, offsets, out _);
            int at = 0;
            for (int i = 0; i < part.Length; i++)
            {
                while (at < shown.Length && (origins?[at] ?? at) <= i)
                    at++;
                carets[start + i + 1] = x + offsets[at];
            }
            x += offsets[shown.Length];
            start = end;
        }
    }

    private static string Plain(string text, out int[]? origins)
    {
        origins = null;
        return text;
    }

    // The capitals of characters that take the small size, with the advance of each and the character it stands for: those of
    // one that has several share its advance as the font has them, and the last one has its spacing.
    internal static string Show(
        string text,
        FontHandle smallFont,
        HtmlElement? element,
        ref float[] advances,
        out int[]? origins,
        LayoutContext context,
        bool isUpright = false
    )
    {
        string shown = context.Capitals(text, element, out origins);
        if (origins is null)
            return shown;
        float[] offsets = new float[shown.Length + 1];
        context.Step(shown.Length);
        if (isUpright)
            context.Measurer.MeasureRun(smallFont, shown, TextRunContext.Upright, offsets, out _);
        else
            context.Measurer.MeasureRun(smallFont, shown, offsets, out _);
        float[] spread = new float[shown.Length];
        for (int start = 0; start < shown.Length; )
        {
            int end = start + 1;
            while (end < shown.Length && origins[end] == origins[start])
                end++;
            for (int i = start; i < end; i++)
                spread[i] = offsets[i + 1] - offsets[i];
            spread[end - 1] += advances[origins[start]] - (offsets[end] - offsets[start]);
            start = end;
        }
        advances = spread;
        return shown;
    }
}
