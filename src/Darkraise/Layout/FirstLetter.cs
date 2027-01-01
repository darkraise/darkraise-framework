using System.Buffers;
using System.Globalization;
using System.Text;
using Darkraise.Css;
using Darkraise.Text.Html.Core;

namespace Darkraise.Layout;

// What a text has of the first letter that a ::first-letter asks for.
internal enum LetterKind : byte
{
    // Spaces alone: the search goes on behind them.
    Nothing,

    // Punctuation alone, which is the letter if a letter follows.
    Punctuation,

    Letter,

    // What comes first is no letter: there is none at all.
    None,
}

/// <summary>
/// The search for the first letter of an element with a <c>::first-letter</c> rule (CSS Pseudo-Elements 4 §2.2), while the boxes
/// in it are built: the letter with the punctuation around it, as Chrome takes it from the first text alone.
/// </summary>
internal sealed class FirstLetter(HtmlElement element)
{
    internal HtmlElement Element { get; } = element;

    // Found, or something else came first.
    internal bool IsOver { get; set; }

    // Punctuation found in front of an inline box or a comment, and the box that holds it.
    internal (LayoutBox Parent, LayoutBox Text)? Waiting { get; set; }

    // The boxes around that punctuation which are built already, innermost first.
    private readonly List<LayoutBox> _closed = [];

    internal void Close(LayoutBox box)
    {
        if (Waiting is { } waiting && (_closed is [.., var inner] ? box.Children.Contains(inner) : box == waiting.Parent))
            _closed.Add(box);
    }

    // The letter floats, and the boxes that were built before it was found do not know it.
    internal void HoldFloat()
    {
        foreach (LayoutBox box in _closed)
            box.HoldsFloats = true;
    }

    // Length: of the letter with the spaces in front of it.
    internal static LetterKind Find(string text, ComputedStyle style, LayoutBudget budget, out int length)
    {
        length = 0;
        bool keepsNewlines = style.KeepsNewlines();
        int at = 0;
        for (; at < text.Length && IsSpace(text[at]); at++)
        {
            budget.Step(1);
            if (keepsNewlines && text[at] is '\n' or '\r')
                return LetterKind.None;
        }
        if (at == text.Length)
            return LetterKind.Nothing;
        int start = at;
        at = PastPunctuation(text, at, budget);
        if (at == text.Length)
            return LetterKind.Punctuation;
        if (at > start && IsSpace(text[at]))
            return LetterKind.None;
        at += Characters.LengthAt(text, at);
        length = PastPunctuation(text, at, budget);
        return LetterKind.Letter;
    }

    internal static bool StartsWithSpace(string text) => text.Length > 0 && IsSpace(text[0]);

    private static bool IsSpace(char c) => c is ' ' or '\t' or '\n' or '\r' or '\f' or '\u00A0' or '\u3000';

    private static int PastPunctuation(string text, int at, LayoutBudget budget)
    {
        while (
            at < text.Length
            && Rune.DecodeFromUtf16(text.AsSpan(at), out Rune rune, out int units) == OperationStatus.Done
            && Rune.GetUnicodeCategory(rune)
                is UnicodeCategory.OpenPunctuation
                    or UnicodeCategory.ClosePunctuation
                    or UnicodeCategory.InitialQuotePunctuation
                    or UnicodeCategory.FinalQuotePunctuation
                    or UnicodeCategory.OtherPunctuation
        )
        {
            budget.Step(1);
            at += units;
        }
        return at;
    }
}
