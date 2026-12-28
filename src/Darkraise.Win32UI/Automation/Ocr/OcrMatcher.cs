using System.Text;
using System.Text.RegularExpressions;
using Darkraise.Win32UI.Automation.Types;

namespace Darkraise.Win32UI.Automation.Ocr;

/// <summary>Finds the places of an <see cref="OcrText"/> in the words of a picture.</summary>
internal sealed class OcrMatcher
{
    private static readonly TimeSpan RegexLimit = TimeSpan.FromSeconds(1);

    private readonly Wanted[] _texts;
    private readonly Regex[] _patterns;
    private readonly bool _lettersOnly;
    private readonly bool _wholeWords;

    /// <exception cref="ArgumentException">A text is empty, or is no regular expression where it should be one.</exception>
    public OcrMatcher(OcrText text)
    {
        var regex = text.Mode == OcrMatchMode.Regex;
        _wholeWords = text.Mode == OcrMatchMode.WholeWords;
        _lettersOnly = !regex && !text.Exact;
        string[] texts = [text.Text, .. text.AlternativeTexts ?? []];
        if (texts.Any(string.IsNullOrWhiteSpace))
            throw new ArgumentException("The text to find is empty.", nameof(text));

        _texts = [.. texts.Select(t => new Wanted(t, _lettersOnly))];
        _patterns = regex ? [.. texts.Select(t => new Regex(t, RegexOptions.CultureInvariant, RegexLimit))] : [];
    }

    /// <summary>Every place where the text stands, in reading order: top to bottom, and from left to right in a row.</summary>
    /// <exception cref="RegexMatchTimeoutException">The regular expression took longer than a second.</exception>
    public OcrResult[] FindAll(OcrWord[] words, AutoPoint screenOrigin, CancellationToken cancellationToken)
    {
        var page = new Page(words, _lettersOnly);
        var spans = _patterns.Length > 0 ? RegexSpans(page, cancellationToken) : TextSpans(page, cancellationToken);
        var results = new List<OcrResult>();
        var end = 0;
        foreach (var (start, length) in spans.OrderBy(s => s.Start).ThenByDescending(s => s.Length))
        {
            // Another spelling of a place already taken.
            if (start < end)
                continue;
            if (page.WordsOf(start, length) is not { Length: > 0 } found)
                continue;
            end = start + length;
            results.Add(OcrResult.FromMatch(found, screenOrigin));
        }
        return InReadingOrder(results);
    }

    private IEnumerable<(int Start, int Length)> TextSpans(Page page, CancellationToken cancellationToken)
    {
        foreach (var text in _texts)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var start = 0;
            while (start <= page.Text.Length - text.Letters.Length)
            {
                if (IsAt(page, text, start))
                {
                    yield return (start, text.Letters.Length);
                    start += text.Letters.Length;
                }
                else
                {
                    start++;
                }
            }
        }
    }

    private List<(int Start, int Length)> RegexSpans(Page page, CancellationToken cancellationToken)
    {
        var spans = new List<(int, int)>();
        foreach (var pattern in _patterns)
        {
            // The limit of a Regex holds for one match; this one holds for all of them.
            var deadline = Environment.TickCount64 + (long)RegexLimit.TotalMilliseconds;
            for (var match = pattern.Match(page.Text); match.Success; match = match.NextMatch())
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (Environment.TickCount64 > deadline)
                    throw new RegexMatchTimeoutException(page.Text, pattern.ToString(), RegexLimit);
                spans.Add((match.Index, match.Length));
            }
        }
        return spans;
    }

    private bool IsAt(Page page, Wanted text, int start)
    {
        var letters = text.Letters;
        var joinsWords = false;
        for (var i = 0; i < letters.Length; i++)
        {
            var read = page.Text[start + i];
            if (_lettersOnly ? !LooksLike(letters[i], read) : letters[i] != read)
                return false;
            joinsWords |= i > 0 && !text.HasSpaceBefore(i) && page.StartsWord(start + i);
        }
        // Whole words may hold a space too many, as in "Vi ew"; the end of one and the start of the next, as "OK" in
        // "Go Kart", are not the text.
        return !(_wholeWords || joinsWords)
            || (page.IsBoundary(start, start - 1) && page.IsBoundary(start + letters.Length - 1, start + letters.Length));
    }

    // Letter by letter, and never by folding both texts first: one class for I, l, 1, i and L would make Mail equal Mall.
    private static bool LooksLike(char wanted, char read) =>
        wanted == read
        || char.ToUpperInvariant(wanted) == char.ToUpperInvariant(read)
        || (wanted is 'I' or 'l' or '1' or '|' && read is 'I' or 'l' or '1' or '|')
        || (wanted is 'O' or 'o' or '0' && read is 'O' or 'o' or '0');

    private static string WithoutSpaces(string text) => string.Concat(text.Where(c => !char.IsWhiteSpace(c)));

    private static OcrResult[] InReadingOrder(List<OcrResult> results)
    {
        var rows = new List<List<OcrResult>>();
        foreach (var result in results.OrderBy(r => Middle(r.Rect)))
        {
            if (rows.Count > 0 && IsSameRow(rows[^1][0].Rect, result.Rect))
                rows[^1].Add(result);
            else
                rows.Add([result]);
        }
        return [.. rows.SelectMany(row => row.OrderBy(r => r.Rect.Left))];
    }

    private static bool IsSameRow(AutoRect a, AutoRect b) => Middle(b) - Middle(a) < Math.Min(a.Height, b.Height) / 2.0;

    private static double Middle(AutoRect rect) => (rect.Top + rect.Bottom) / 2.0;

    /// <summary>A text to find, and where a space stands in it.</summary>
    private sealed class Wanted
    {
        private readonly HashSet<int> _afterSpace = [];

        public Wanted(string text, bool lettersOnly)
        {
            Letters = lettersOnly ? WithoutSpaces(text) : text;
            var letter = 0;
            for (var i = 0; i < text.Length; i++)
            {
                if (i > 0 && char.IsWhiteSpace(text[i - 1]))
                    _afterSpace.Add(letter);
                if (!lettersOnly || !char.IsWhiteSpace(text[i]))
                    letter++;
            }
        }

        public string Letters { get; }

        public bool HasSpaceBefore(int letter) => _afterSpace.Contains(letter);
    }

    /// <summary>The words as one text, with the word each letter belongs to.</summary>
    private sealed class Page
    {
        private readonly OcrWord[] _words;
        private readonly List<int> _wordAt = [];

        public Page(OcrWord[] words, bool lettersOnly)
        {
            _words = words;
            var text = new StringBuilder();
            for (var i = 0; i < words.Length; i++)
            {
                if (!lettersOnly)
                    Append(OcrResult.OnOneLine(words[i].Separator), -1);
                Append(lettersOnly ? WithoutSpaces(words[i].Text) : words[i].Text, i);
            }
            Text = text.ToString();

            void Append(string part, int word)
            {
                text.Append(part);
                _wordAt.AddRange(Enumerable.Repeat(word, part.Length));
            }
        }

        public string Text { get; }

        /// <summary>
        /// Whether a letter follows the last one of another word, though the text does not show it: a space was read there and
        /// left out, or none was read because the language has none and the two words are of one that does.
        /// </summary>
        public bool StartsWord(int letter) =>
            _wordAt[letter - 1] >= 0
            && _wordAt[letter] > _wordAt[letter - 1]
            && (
                !string.IsNullOrEmpty(_words[_wordAt[letter]].Separator)
                || (UsesSpaces(Text[letter - 1]) && UsesSpaces(Text[letter]))
            );

        // The scripts of China and Japan begin here.
        private static bool UsesSpaces(char letter) => char.IsLetter(letter) && letter < '\u2E80';

        /// <summary>Whether a whole word may end at <paramref name="inner"/>, with <paramref name="outer"/> beside it.</summary>
        public bool IsBoundary(int inner, int outer) =>
            outer < 0
            || outer >= Text.Length
            || _wordAt[outer] != _wordAt[inner]
            || !char.IsLetterOrDigit(Text[outer])
            || !char.IsLetterOrDigit(Text[inner]);

        public OcrWord[] WordsOf(int start, int length)
        {
            var words = _wordAt.GetRange(start, length).Where(w => w >= 0).ToList();
            return words.Count == 0 ? [] : _words[words[0]..(words[^1] + 1)];
        }
    }
}
