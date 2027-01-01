using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Darkraise.Inference.Running;
using Darkraise.Inference.Tokenization;
using Darkraise.Translation;

namespace Darkraise.Inference.Translation;

/// <summary>
/// Takes texts to a model and back: keeps their tokens out of it, cuts what is too long, and gives a translation only when it is
/// whole and has every token of its text. Thread-safe.
/// </summary>
internal sealed class TextPipeline
{
    private const string TokensChanged = "The translation did not keep the tags and values of the text.";
    private const string LineBreaks = "\n\r\u0085\u2028\u2029";

    // A shorter text takes well under a millisecond, and on the thread of its caller it gets into a batch sooner.
    private const int MostOnCallersThread = 1000;

    private readonly MarianTokenizer _tokenizer;
    private readonly SearchSizes _sizes;
    private readonly Func<IReadOnlyList<SearchRequest>, Task<SearchResult>[]> _search;
    private readonly MarkerProtection _protection;
    private readonly Dictionary<string, string> _terms = new(StringComparer.Ordinal);
    private readonly MarianPart[] _category;
    private readonly int _mostTokens;

    /// <param name="tokenizer">The tokenizer of the model.</param>
    /// <param name="sizes">How long texts and translations can be.</param>
    /// <param name="search">Searches translations; gives a task for each.</param>
    /// <param name="options">What the caller wants. They are read once.</param>
    /// <exception cref="ArgumentException">
    /// A term is empty, a pattern reads from right to left, or the model does not know the category.
    /// </exception>
    internal TextPipeline(
        MarianTokenizer tokenizer,
        SearchSizes sizes,
        Func<IReadOnlyList<SearchRequest>, Task<SearchResult>[]> search,
        MarianTranslatorOptions options
    )
    {
        _tokenizer = tokenizer;
        _sizes = sizes;
        _search = search;
        _protection = new MarkerProtection(options.Placeholders, options.FormatTags, options.Formulas, tokenizer.Markers);
        // A translation can need more tokens than its text, so a text may not have all that a translation has.
        _mostTokens = sizes.MostTokens / 16 * 15;
        foreach (GlossaryTerm term in options.Glossary)
        {
            if (term.HasEmptyPart)
                throw new ArgumentException("A term of the glossary has an empty source, stem or translation.", nameof(options));
            _terms.TryAdd(term.Source.Trim(), term.Target);
        }

        _category = options.Category is { } category ? [FindCategory(tokenizer, category)] : [];
    }

    /// <summary>Whether tokens go through the model as markers. Without them a text is cut at its tokens.</summary>
    internal bool KnowsMarkers => _protection.KnowsMarkers;

    /// <exception cref="ArgumentException">The text cannot be translated whatever the model does.</exception>
    internal void Validate(MarianText text)
    {
        if (text?.Text is null)
            throw new ArgumentException("A text is null.", nameof(text));
        if (text.Category is { } category)
            FindCategory(_tokenizer, category);
        int end = 0;
        foreach (KnownTranslation part in text.Known.OrderBy(part => part.Start))
        {
            if (part.Length < 1 || part.Start < end || part.Length > text.Text.Length - part.Start)
                throw new ArgumentException("Known parts are empty, outside their text or on each other.", nameof(text));
            ArgumentNullException.ThrowIfNull(part.Translation, nameof(text));
            end = part.Start + part.Length;
        }
    }

    internal async Task<MarianTranslation> TranslateAsync(string text, CancellationToken cancellationToken)
    {
        (Draft draft, SearchRequest[] requests) =
            text.Length <= MostOnCallersThread ? Start() : await Task.Run(Start, cancellationToken).ConfigureAwait(false);
        return await FinishAsync(draft, _search(requests), cancellationToken).ConfigureAwait(false);

        (Draft, SearchRequest[]) Start()
        {
            Draft draft = Prepare(new MarianText(text), cancellationToken);
            return (draft, RequestsOf(draft, cancellationToken));
        }
    }

    internal async Task<IReadOnlyList<MarianTranslation>> TranslateManyAsync(
        IReadOnlyList<MarianText> texts,
        IProgress<int>? progress,
        CancellationToken cancellationToken
    )
    {
        // All texts go to the model at once, so that it can put those of the same length together.
        List<Draft> drafts = [];
        List<SearchRequest> requests = [];
        await Task.Run(
                () =>
                {
                    foreach (MarianText text in texts)
                    {
                        Draft draft = Prepare(text, cancellationToken);
                        drafts.Add(draft);
                        requests.AddRange(RequestsOf(draft, cancellationToken));
                    }
                },
                cancellationToken
            )
            .ConfigureAwait(false);
        Task<SearchResult>[] searches = _search(requests);

        Task<MarianTranslation>[] translations = new Task<MarianTranslation>[drafts.Count];
        int first = 0;
        for (int i = 0; i < translations.Length; i++)
        {
            int count = drafts[i].Pieces.Count(piece => piece.IsOpen);
            translations[i] = FinishAsync(drafts[i], searches[first..(first + count)], cancellationToken);
            first += count;
        }

        if (progress is not null)
        {
            int done = 0;
            await foreach (Task _ in Task.WhenEach(translations).ConfigureAwait(false))
                progress.Report(++done);
        }

        return await Task.WhenAll(translations).ConfigureAwait(false);
    }

    private static MarianPart FindCategory(MarianTokenizer tokenizer, string category)
    {
        const string start = "⦃#";
        if (tokenizer.Markers.TryGetValue($"{start}{category}⦄", out int marker))
            return new MarianPart("", marker);
        string[] known =
        [
            .. tokenizer
                .Markers.Keys.Where(text => text.StartsWith(start, StringComparison.Ordinal))
                .Select(text => text[start.Length..^1])
                .Order(StringComparer.Ordinal),
        ];
        throw new ArgumentException(
            known.Length == 0
                ? "The model knows no categories of texts."
                : $"The model does not know the category '{category}', only {string.Join(", ", known)}.",
            nameof(category)
        );
    }

    private Draft Prepare(MarianText text, CancellationToken cancellationToken)
    {
        Draft draft = new(text.Text, text.Category is { } category ? [FindCategory(_tokenizer, category)] : _category);
        try
        {
            KeptToken[] tokens = _protection.Find(text.Text);
            if (text.Known.Count > 0 && !TryAddKnown(ref tokens, text.Known))
            {
                draft.Error = "A part with a known translation lies on a tag or value of the text.";
                return draft;
            }

            Passage whole = new Passage(text.Text, 0, text.Text.Length, tokens).Trim();
            if (TryAddTerm(draft, whole))
                return draft;
            foreach (Passage line in Lines(whole))
                AddLine(draft, line.Trim(), cancellationToken);
        }
        catch (RegexMatchTimeoutException e)
        {
            draft.Error = e.Message;
        }

        if (draft.Error is not null)
            draft.Pieces.Clear();
        return draft;
    }

    private static bool TryAddKnown(ref KeptToken[] tokens, IReadOnlyList<KnownTranslation> parts)
    {
        tokens =
        [
            .. tokens
                .Concat(parts.Select(part => new KeptToken(part.Start, part.Length, TokenKind.Value, part.Translation)))
                .OrderBy(token => token.Start),
        ];
        for (int i = 1; i < tokens.Length; i++)
        {
            if (tokens[i].Start < tokens[i - 1].End)
                return false;
        }

        return true;
    }

    private static IEnumerable<Passage> Lines(Passage whole)
    {
        int start = whole.Start;
        foreach ((int from, int to) in whole.Gaps)
        {
            for (int i = from; i < to; i++)
            {
                if (!LineBreaks.Contains(whole.Text[i]))
                    continue;
                yield return whole.Slice(start, i);
                start = i + 1;
            }
        }

        yield return whole.Slice(start, whole.End);
    }

    private void AddLine(Draft draft, Passage line, CancellationToken cancellationToken)
    {
        if (TryAddTerm(draft, line))
            return;
        if (line.Tokens.Length > 0 && !KnowsMarkers)
        {
            int token = 0;
            foreach ((int from, int to) in line.Gaps)
            {
                AddLine(draft, line.Slice(from, to).Trim(), cancellationToken);
                if (token == line.Tokens.Length)
                    break;
                KeptToken kept = line.Tokens[token++];
                if (!kept.IsTag)
                    draft.Pieces.Add(
                        new Piece(line.Slice(kept.Start, kept.End), [], [])
                        {
                            Translation = kept.Translation ?? line.Text.Substring(kept.Start, kept.Length),
                        }
                    );
            }

            return;
        }

        if (!line.HasLetters)
        {
            AddKnown(draft.Pieces, line);
            return;
        }

        int before = draft.Pieces.Count;
        if (!TryAdd(draft, line, way: 0, cancellationToken))
            draft.Error ??= "The text cannot be cut into parts that are short enough for the model.";
        draft.WasSplit |= draft.Pieces.Count > before + 1;
    }

    // What the model does not read keeps its characters, but for the parts with a known translation.
    private static void AddKnown(List<Piece> pieces, Passage passage)
    {
        foreach (KeptToken token in passage.Tokens)
        {
            if (token.Translation is { } translation)
                pieces.Add(new Piece(passage.Slice(token.Start, token.End), [], []) { Translation = translation });
        }
    }

    private bool TryAddTerm(Draft draft, Passage passage)
    {
        if (
            !_terms
                .GetAlternateLookup<ReadOnlySpan<char>>()
                .TryGetValue(passage.Text.AsSpan(passage.Start, passage.End - passage.Start), out string? translation)
        )
            return false;
        draft.Pieces.Add(new Piece(passage, [], []) { Translation = translation });
        return true;
    }

    // Whole if the model can take it, else in parts as long as possible, cut in the best way that gives parts which fit.
    private bool TryAdd(Draft draft, Passage passage, int way, CancellationToken cancellationToken)
    {
        if (!passage.HasLetters)
        {
            AddKnown(draft.Pieces, passage);
            return true;
        }

        if (MakePiece(draft, passage, bansRepetition: false, cancellationToken) is { } piece)
        {
            draft.Pieces.Add(piece);
            return true;
        }

        if (way == PassageCutter.Ways.Count)
            return false;
        Passage? open = null;
        Cost openCost = default;
        foreach (Passage part in PassageCutter.Ways[way](passage))
        {
            Cost cost = CostOf(part, cancellationToken);
            Cost together = openCost + cost;
            if (open is not null && Fits(draft, together))
            {
                (open, openCost) = (passage.Slice(open.Start, part.End), together);
                continue;
            }

            if (open is not null && !TryAdd(draft, open, way + 1, cancellationToken))
                return false;
            (open, openCost) = (part, cost);
        }

        return open is null || TryAdd(draft, open, way + 1, cancellationToken);
    }

    private Piece? MakePiece(Draft draft, Passage passage, bool bansRepetition, CancellationToken cancellationToken)
    {
        if (_protection.ChooseMarkers(passage) is not { } markers)
            return null;
        int[] source = _tokenizer.Encode([.. draft.Category, .. MarkerProtection.Write(passage, markers)], cancellationToken);
        return source.Length > _mostTokens ? null : new Piece(passage, markers, source) { BansRepetition = bansRepetition };
    }

    private Cost CostOf(Passage passage, CancellationToken cancellationToken)
    {
        MarianPart[] text = [.. passage.Gaps.Select(gap => new MarianPart(passage.Text[gap.Start..gap.End]))];
        int tags = passage.Tokens.Count(token => token.IsTag),
            formulas = passage.Tokens.Count(token => token.Kind == TokenKind.Formula);
        int tokens = _tokenizer.Encode(text, cancellationToken).Length - 1 + passage.Tokens.Length;
        return new Cost(tokens, tags, formulas, passage.Tokens.Length - tags - formulas);
    }

    // One token more is the end.
    private bool Fits(Draft draft, Cost cost) =>
        cost.Tokens + draft.Category.Length + 1 <= _mostTokens
        && cost.Tags <= _protection.MostOf(TokenKind.Tag)
        && cost.Formulas <= _protection.MostOf(TokenKind.Formula)
        && cost.Values <= _protection.MostOf(TokenKind.Value);

    private SearchRequest[] RequestsOf(Draft draft, CancellationToken cancellationToken) =>
        [.. draft.Pieces.Where(piece => piece.IsOpen).Select(piece => RequestOf(piece, cancellationToken))];

    private SearchRequest RequestOf(Piece piece, CancellationToken cancellationToken) =>
        new(piece.Source, _sizes.LimitFor(piece.Source.Length))
        {
            Tags = MarkersOf(piece, areTags: true),
            Values = MarkersOf(piece, areTags: false),
            BansRepetition = piece.BansRepetition,
            CancellationToken = cancellationToken,
        };

    private static int[] MarkersOf(Piece piece, bool areTags) =>
        [.. piece.Markers.Where((_, i) => piece.Passage.Tokens[i].IsTag == areTags)];

    private async Task<MarianTranslation> FinishAsync(
        Draft draft,
        Task<SearchResult>[] searches,
        CancellationToken cancellationToken
    )
    {
        SearchResult[] results = await Task.WhenAll(searches).ConfigureAwait(false);
        if (draft.Error is { } error)
            return Failed(draft, error);
        try
        {
            string? problem = Judge(draft, results, out bool canRepair);
            if (problem is not null && canRepair && TryCut(draft, PassageCutter.Sentences, cancellationToken))
            {
                results = await Task.WhenAll(_search(RequestsOf(draft, cancellationToken))).ConfigureAwait(false);
                problem = Judge(draft, results, out canRepair);
                // A table or list has no sentences, only lines that end with a tag.
                if (
                    problem is not null
                    && canRepair
                    && draft.Pieces.TrueForAll(piece => !piece.IsOpen || piece.HasTags)
                    && TryCut(draft, PassageCutter.BetweenTags, cancellationToken)
                )
                {
                    results = await Task.WhenAll(_search(RequestsOf(draft, cancellationToken))).ConfigureAwait(false);
                    problem = Judge(draft, results, out _);
                }
            }

            if (problem is not null)
                return Failed(draft, problem);
            await RepairLossesAsync(draft, cancellationToken).ConfigureAwait(false);
            return Join(draft);
        }
        catch (RegexMatchTimeoutException e)
        {
            return Failed(draft, e.Message);
        }
    }

    // Models sometimes write another number than the text has, and cannot write a sign that is not in the vocabulary. As a value
    // neither can change, but the sentence can become a little worse, so only the pieces that lost one are translated again.
    // Where that fails the first translation stays.
    private async Task RepairLossesAsync(Draft draft, CancellationToken cancellationToken)
    {
        if (!KnowsMarkers)
            return;
        List<(int Place, Piece Piece)> repairs = [];
        for (int i = 0; i < draft.Pieces.Count; i++)
        {
            Piece piece = draft.Pieces[i];
            if (
                piece.IsRead
                && TryMarkLosses(piece, out Passage? marked)
                && MakePiece(draft, marked, piece.BansRepetition, cancellationToken) is { } repair
            )
                repairs.Add((i, repair));
        }

        if (repairs.Count == 0)
            return;
        SearchResult[] results = await Task.WhenAll(
                _search([.. repairs.Select(repair => RequestOf(repair.Piece, cancellationToken))])
            )
            .ConfigureAwait(false);
        for (int i = 0; i < results.Length; i++)
        {
            if (results[i].Error is null && Judge(repairs[i].Piece, results[i].Hypotheses[0]) is null)
                draft.Pieces[repairs[i].Place] = repairs[i].Piece;
        }
    }

    /// <summary>Makes values of the numbers of a piece if its translation lacks one of them, and of signs that the model cannot write.</summary>
    private bool TryMarkLosses(Piece piece, [NotNullWhen(true)] out Passage? marked)
    {
        Passage passage = piece.Passage;
        IEnumerable<KeptToken> numbers = PlainNumbers
            .FindUnlessKept(new string(passage.WithoutTokens()), piece.Written)
            .Select(number => new KeptToken(passage.Start + number.Start, number.Length, TokenKind.Value));
        IEnumerable<KeptToken> signs = piece.Source.Contains(_tokenizer.UnknownToken) ? FindUnknownSigns(passage) : [];
        KeptToken[] tokens = [.. passage.Tokens.Concat(numbers).Concat(signs).OrderBy(token => token.Start)];
        marked = tokens.Length > passage.Tokens.Length ? new Passage(passage.Text, passage.Start, passage.End, tokens) : null;
        return marked is not null;
    }

    // Only symbols: the model can write a word or a quotation mark that it does not know in its own way.
    private List<KeptToken> FindUnknownSigns(Passage passage)
    {
        List<KeptToken> signs = [];
        foreach ((int from, int to) in passage.Gaps)
        {
            int end = -1;
            int place = from;
            foreach (Rune rune in passage.Text.AsSpan(from, to - from).EnumerateRunes())
            {
                int next = place + rune.Utf16SequenceLength;
                UnicodeCategory category = Rune.GetUnicodeCategory(rune);
                bool isSign =
                    category is UnicodeCategory.OtherSymbol or UnicodeCategory.CurrencySymbol or UnicodeCategory.MathSymbol
                    && _tokenizer.Encode(rune.ToString()).Contains(_tokenizer.UnknownToken);
                // An emoji can be several, with marks and joiners between them.
                bool isPart =
                    place == end
                    && (
                        isSign
                        || category is UnicodeCategory.NonSpacingMark or UnicodeCategory.ModifierSymbol
                        || rune.Value == 0x200D
                    );
                if (isPart)
                    signs[^1] = signs[^1] with { Length = next - signs[^1].Start };
                else if (isSign)
                    signs.Add(new KeptToken(place, next - place, TokenKind.Value));
                if (isPart || isSign)
                    end = next;
                place = next;
            }
        }

        return signs;
    }

    /// <summary>Gives the open pieces their translations. Those whose translation cannot be used stay open.</summary>
    /// <param name="draft">The text.</param>
    /// <param name="results">What the model found for the open pieces.</param>
    /// <param name="canRepair">Whether another try can help, because the model itself did not fail.</param>
    /// <returns>What is wrong; null when no piece is open.</returns>
    private string? Judge(Draft draft, SearchResult[] results, out bool canRepair)
    {
        canRepair = true;
        string? problem = null;
        int next = 0;
        foreach (Piece piece in draft.Pieces.Where(piece => piece.IsOpen))
        {
            SearchResult result = results[next++];
            if (result.Error is not null)
            {
                canRepair = false;
                return result.Error;
            }

            problem = Judge(piece, result.Hypotheses[0]) ?? problem;
        }

        return problem;
    }

    private string? Judge(Piece piece, Hypothesis best)
    {
        if (!best.IsComplete)
            return "The model repeated itself, or its translation is too long.";
        List<MarianPart> written = _tokenizer.Decode(best.Tokens);
        if (written.TrueForAll(part => part.IsMarker || string.IsNullOrWhiteSpace(part.Text)))
            return "The model gave an empty translation.";
        if (
            MarkerProtection.Restore(piece.Passage, piece.Markers, written) is not { } translation
            || !_protection.AreKept(piece.Passage.ToString(), translation)
        )
            return TokensChanged;
        piece.Translation = translation;
        piece.Written = string.Concat(written.Select(part => part.IsMarker ? "⦄" : part.Text));
        piece.Score = best.Score;
        piece.Tokens = best.Tokens.Length + 1;
        return null;
    }

    // For another try: each part of the open pieces alone, and the model may not repeat itself.
    private bool TryCut(Draft draft, Func<Passage, IEnumerable<Passage>> cut, CancellationToken cancellationToken)
    {
        List<Piece> pieces = [];
        foreach (Piece piece in draft.Pieces)
        {
            if (!piece.IsOpen)
            {
                pieces.Add(piece);
                continue;
            }

            int before = pieces.Count;
            foreach (Passage passage in cut(piece.Passage))
            {
                if (!passage.HasLetters)
                {
                    AddKnown(pieces, passage);
                    continue;
                }

                if (MakePiece(draft, passage, bansRepetition: true, cancellationToken) is not { } part)
                    return false;
                pieces.Add(part);
            }

            draft.WasSplit |= pieces.Count > before + 1;
        }

        draft.Pieces = pieces;
        return true;
    }

    private MarianTranslation Join(Draft draft)
    {
        StringBuilder text = new();
        int place = 0,
            tokens = 0;
        double score = 0;
        Piece? before = null;
        foreach (Piece piece in draft.Pieces)
        {
            text.Append(draft.Text, place, piece.Passage.Start - place);
            if (before is not null && place == piece.Passage.Start && NeedsSpace(before, piece))
                text.Append(' ');
            text.Append(piece.Translation);
            before = piece;
            place = piece.Passage.End;
            score += piece.Score * piece.Tokens;
            tokens += piece.Tokens;
        }

        string translation = text.Append(draft.Text, place, draft.Text.Length - place).ToString();
        // A token can also come to be where two pieces meet.
        if (!_protection.AreKept(draft.Text, translation))
            return Failed(draft, TokensChanged);

        return new MarianTranslation(translation, null, tokens == 0 ? 0 : score / tokens, draft.WasSplit);
    }

    // Whether a word would stand on a part that the model did not read, because its translation lacks the punctuation between them.
    private static bool NeedsSpace(Piece left, Piece right)
    {
        if (left.IsRead == right.IsRead)
            return false;
        (char source, char written) = right.IsRead
            ? (right.Passage.Text[right.Passage.Start], right.Translation![0])
            : (left.Passage.Text[left.Passage.End - 1], left.Translation![^1]);
        return char.IsLetterOrDigit(written) && !char.IsLetterOrDigit(source);
    }

    private static MarianTranslation Failed(Draft draft, string error) => new(null, error, 0, draft.WasSplit);

    /// <summary>What a part of a text takes of the most that the model can read at once.</summary>
    private readonly record struct Cost(int Tokens, int Tags, int Formulas, int Values)
    {
        public static Cost operator +(Cost a, Cost b) =>
            new(a.Tokens + b.Tokens, a.Tags + b.Tags, a.Formulas + b.Formulas, a.Values + b.Values);
    }

    /// <summary>A text that is being translated. What lies between its pieces stays as it is.</summary>
    private sealed class Draft(string text, MarianPart[] category)
    {
        internal string Text { get; } = text;

        /// <summary>What stands before each of its pieces.</summary>
        internal MarianPart[] Category { get; } = category;

        internal List<Piece> Pieces { get; set; } = [];

        internal bool WasSplit { get; set; }

        /// <summary>Why it cannot be given to the model.</summary>
        internal string? Error { get; set; }
    }

    /// <summary>A passage that the model reads at once, or one whose translation is known.</summary>
    private sealed class Piece(Passage passage, int[] markers, int[] source)
    {
        internal Passage Passage { get; } = passage;

        internal int[] Markers { get; } = markers;

        internal int[] Source { get; } = source;

        internal bool BansRepetition { get; init; }

        internal string? Translation { get; set; }

        /// <summary>What the model itself wrote of the translation, with a sign in place of each token.</summary>
        internal string Written { get; set; } = "";

        internal bool IsOpen => Translation is null;

        internal bool IsRead => Source.Length > 0;

        internal bool HasTags => Array.Exists(Passage.Tokens, token => token.IsTag);

        internal double Score { get; set; }

        /// <summary>The tokens of the translation, the end included.</summary>
        internal int Tokens { get; set; }
    }
}
