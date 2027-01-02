using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Darkraise.Inference.Tokenization;

namespace Darkraise.Inference.Translation;

/// <summary>
/// Keeps parts of a text from the model: finds them, puts the model's markers in their places, and puts them back. A model knows
/// markers <c>⦃T0⦄</c> for tags, whose order stays, and <c>⦃V0⦄</c> for values, and some have <c>⦃F0⦄</c> for formulas.
/// </summary>
internal sealed class MarkerProtection
{
    private const string Opening = "([{«“„‘";
    private const string Closing = ".,;:!?…)]}»”%";
    private const string Joining = "-–—/";
    private const char Quote = '"';

    // Of no width, and in no vocabulary: the word around it would fall apart.
    private const string SoftHyphen = "\u00AD";

    private readonly Regex? _values;
    private readonly Regex? _tags;
    private readonly Regex? _formulas;
    private readonly int[][] _markers;

    /// <param name="values">Finds the values.</param>
    /// <param name="tags">Finds the tags.</param>
    /// <param name="formulas">Finds the formulas, which are values for a model without markers for them.</param>
    /// <param name="markers">The markers of the model with their tokens.</param>
    /// <exception cref="ArgumentException">A pattern reads from right to left.</exception>
    internal MarkerProtection(Regex? values, Regex? tags, Regex? formulas, IReadOnlyDictionary<string, int> markers)
    {
        if (Array.Exists([values, tags, formulas], pattern => pattern is { RightToLeft: true }))
            throw new ArgumentException("A pattern for the parts of a text that stay cannot read from right to left.");
        _values = values;
        _tags = tags;
        _formulas = formulas;
        _markers = [MarkersOf('T'), MarkersOf('F'), MarkersOf('V')];

        int[] MarkersOf(char kind)
        {
            List<int> found = [];
            while (markers.TryGetValue(string.Create(CultureInfo.InvariantCulture, $"⦃{kind}{found.Count}⦄"), out int token))
                found.Add(token);
            return [.. found];
        }
    }

    /// <summary>Whether the model has markers of tags and values.</summary>
    internal bool KnowsMarkers => MostOf(TokenKind.Tag) > 0 && MostOf(TokenKind.Value) > 0;

    /// <summary>The most tokens of a kind that a passage can have.</summary>
    internal int MostOf(TokenKind kind) => _markers[(int)kind].Length;

    /// <summary>
    /// Finds the tokens of a text. Of tokens that overlap, the one that begins first counts, and then the longest; what the other
    /// pattern finds behind it counts again.
    /// </summary>
    /// <exception cref="RegexMatchTimeoutException">A pattern has a timeout, which ran out.</exception>
    internal KeptToken[] Find(string text)
    {
        (Regex? Pattern, TokenKind Kind)[] patterns =
        [
            (_tags, TokenKind.Tag),
            (_formulas, MostOf(TokenKind.Formula) > 0 ? TokenKind.Formula : TokenKind.Value),
            (_values, TokenKind.Value),
        ];
        KeptToken?[] next = [Next(0, 0), Next(1, 0), Next(2, 0)];
        List<KeptToken> tokens = [];
        while (true)
        {
            KeptToken? first = null;
            foreach (KeptToken? token in next)
            {
                if (
                    first is null
                    || token?.Start < first?.Start
                    || (token?.Start == first?.Start && token?.Length > first?.Length)
                )
                    first = token;
            }

            if (first is not { } found)
                return [.. tokens];
            tokens.Add(found);
            for (int i = 0; i < next.Length; i++)
            {
                if (next[i]?.Start < found.End)
                    next[i] = Next(i, found.End);
            }
        }

        KeptToken? Next(int pattern, int start)
        {
            if (patterns[pattern].Pattern is not { } regex)
                return null;
            foreach (ValueMatch match in regex.EnumerateMatches(text, start))
            {
                if (match.Length > 0)
                    return new KeptToken(match.Index, match.Length, patterns[pattern].Kind);
            }

            return null;
        }
    }

    /// <summary>Whether a translation has exactly the tokens of its source, the tags in their order.</summary>
    /// <exception cref="RegexMatchTimeoutException">A pattern has a timeout, which ran out.</exception>
    internal bool AreKept(string source, string translation)
    {
        KeptToken[] wanted = Find(source),
            written = Find(translation);
        return wanted.Length == written.Length
            && Texts(source, wanted, areTags: true).SequenceEqual(Texts(translation, written, areTags: true))
            && Texts(source, wanted, areTags: false)
                .Order(StringComparer.Ordinal)
                .SequenceEqual(Texts(translation, written, areTags: false).Order(StringComparer.Ordinal));

        static IEnumerable<string> Texts(string text, KeptToken[] tokens, bool areTags) =>
            tokens.Where(token => token.IsTag == areTags).Select(token => text.Substring(token.Start, token.Length));
    }

    /// <summary>
    /// The marker for each token of a passage. Each kind counts from 0, and a token that stands there twice gets two, as in the
    /// texts that models are trained with. Null when the model has too few.
    /// </summary>
    internal int[]? ChooseMarkers(Passage passage)
    {
        int[] markers = new int[passage.Tokens.Length];
        int[] counts = new int[_markers.Length];
        for (int i = 0; i < markers.Length; i++)
        {
            int kind = (int)passage.Tokens[i].Kind;
            int[] known = _markers[kind];
            int number = counts[kind]++;
            if (number == known.Length)
                return null;
            markers[i] = known[number];
        }

        return markers;
    }

    /// <summary>What the model reads of a passage.</summary>
    /// <param name="passage">The passage.</param>
    /// <param name="markers">Those of <see cref="ChooseMarkers"/>.</param>
    internal static List<MarianPart> Write(Passage passage, int[] markers)
    {
        List<MarianPart> parts = [];
        int token = 0;
        foreach ((int from, int to) in passage.Gaps)
        {
            if (to > from)
                parts.Add(new MarianPart(passage.Text[from..to].Replace(SoftHyphen, "", StringComparison.Ordinal)));
            if (token < markers.Length)
                parts.Add(new MarianPart("", markers[token++]));
        }

        return parts;
    }

    /// <summary>
    /// The translation of a passage with its tokens in place of the markers. Null when a marker is missing, stands there twice or
    /// belongs to no token, or when tags changed their order.
    /// </summary>
    /// <param name="passage">The passage.</param>
    /// <param name="markers">Those of <see cref="ChooseMarkers"/>.</param>
    /// <param name="written">What the model wrote.</param>
    internal static string? Restore(Passage passage, int[] markers, IReadOnlyList<MarianPart> written)
    {
        StringBuilder text = new();
        bool[] isDone = new bool[markers.Length];
        int lastTag = -1;
        // The token that the text ends with so far, or -1.
        int before = -1;
        foreach (MarianPart part in written)
        {
            if (!part.IsMarker)
            {
                ReadOnlySpan<char> run = part.Text.AsSpan().Trim();
                if (run.IsEmpty)
                    continue;
                if (before >= 0 && NeedsSpaceAfter(passage, before, run[0]))
                    text.Append(SpaceAfter(passage, passage.Tokens[before].End));
                text.Append(run);
                before = -1;
                continue;
            }

            int index = Array.IndexOf(markers, part.Marker);
            if (index < 0 || isDone[index])
                return null;
            KeptToken token = passage.Tokens[index];
            if (token.IsTag)
            {
                if (index < lastTag)
                    return null;
                lastTag = index;
            }

            if (text.Length > 0 && NeedsSpaceBefore(passage, index, before >= 0 ? null : text[^1]))
                text.Append(SpaceBefore(passage, token.Start));
            if (token.Translation is { } translation)
                text.Append(translation);
            else
                text.Append(passage.Text, token.Start, token.Length);
            isDone[index] = true;
            before = index;
        }

        return Array.TrueForAll(isDone, done => done) ? text.ToString() : null;
    }

    // The white space of the source at that side of a token, such as the tabs of a table, or else one space.
    private static ReadOnlySpan<char> SpaceAfter(Passage passage, int place)
    {
        ReadOnlySpan<char> rest = passage.Text.AsSpan(place, passage.End - place);
        int length = rest.Length - rest.TrimStart().Length;
        return length > 0 ? rest[..length] : " ";
    }

    private static ReadOnlySpan<char> SpaceBefore(Passage passage, int place)
    {
        ReadOnlySpan<char> rest = passage.Text.AsSpan(passage.Start, place - passage.Start);
        int length = rest.TrimEnd().Length;
        return length < rest.Length ? rest[length..] : " ";
    }

    // The model does not see the spaces beside a marker. A side of a token gets one where the source has one, unless what the
    // translation has there forbids it.
    private static bool NeedsSpaceAfter(Passage passage, int index, char next)
    {
        if (Closing.Contains(next))
            return false;
        KeptToken token = passage.Tokens[index];
        // Nothing follows it in the source: the word after a value does not belong to it.
        if (token.End == passage.End)
            return true;
        if (index + 1 < passage.Tokens.Length && passage.Tokens[index + 1].Start == token.End)
            return false;
        char beside = passage.Text[token.End];
        return char.IsWhiteSpace(beside)
            || (!token.IsTag && IsLeftOut(beside, next))
            || !(next == Quote || char.IsLetterOrDigit(beside) || IsBefore(beside));
    }

    /// <param name="passage">The passage.</param>
    /// <param name="index">The number of the token.</param>
    /// <param name="previous">The character before it in the translation; null when a token is there.</param>
    private static bool NeedsSpaceBefore(Passage passage, int index, char? previous)
    {
        KeptToken token = passage.Tokens[index];
        bool isFirst = token.Start == passage.Start;
        char beside = isFirst ? '\0' : passage.Text[token.Start - 1];
        if (previous is not { } last)
            return char.IsWhiteSpace(beside);
        if (Opening.Contains(last))
            return false;
        if (isFirst || char.IsWhiteSpace(beside))
            return true;
        if (token.IsTag)
            return false;
        bool isNextToToken = index > 0 && passage.Tokens[index - 1].End == token.Start;
        if (isNextToToken || IsBefore(last) || last is '\'' or '’' || beside == '+')
            return false;
        return !IsBefore(beside) || IsLeftOut(beside, last);
    }

    // Whether what comes after the character belongs to it. A straight quote can also end something.
    private static bool IsBefore(char c) => IsOpening(c) || Joining.Contains(c);

    private static bool IsOpening(char c) => c == Quote || Opening.Contains(c);

    // Whether a word stands beside a value that has a quote or bracket there in the source. Without a space they would be one.
    private static bool IsLeftOut(char beside, char neighbour) => IsOpening(beside) && char.IsLetterOrDigit(neighbour);
}
