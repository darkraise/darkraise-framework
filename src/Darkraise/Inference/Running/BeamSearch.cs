namespace Darkraise.Inference.Running;

/// <summary>
/// Searches the best translations of a batch of texts by the rules of CTranslate2: each step looks at twice as many candidates
/// as there are beams; those among the first half that end are finished, and the next ones that do not end take their places. A
/// text is done when it has as many finished translations as beams, or at its limit. One thread uses it.
/// </summary>
internal sealed unsafe class BeamSearch
{
    private readonly SequenceModel _model;
    private readonly MarkerConstraint? _markers;
    private readonly int[] _columns;
    private readonly int _end;
    private readonly int _beams;
    private readonly Action<int> _choose;

    // What a step works on.
    private readonly List<Text> _texts = [];
    private float* _logits;
    private int _step;

    /// <param name="model">The model.</param>
    /// <param name="end">The end token.</param>
    /// <param name="markers">Every marker that the model knows; a translation only gets those of its request.</param>
    internal BeamSearch(SequenceModel model, int end, IEnumerable<int> markers)
    {
        _model = model;
        _beams = model.Sizes.Beams;
        _columns = new int[model.OutputTokens.Max() + 1];
        Array.Fill(_columns, -1);
        for (int i = 0; i < model.OutputTokens.Count; i++)
            _columns[model.OutputTokens[i]] = i;
        _end = ColumnOf(end);
        int[] columns = [.. markers.Select(ColumnOf)];
        _markers = columns.Length == 0 ? null : new MarkerConstraint(columns, _end);
        _choose = Choose;
    }

    /// <summary>Translates texts together. Each gets the result that it would get alone.</summary>
    /// <param name="requests">As many texts as the sizes of the model allow.</param>
    /// <param name="cancellationToken">Ends the whole search.</param>
    /// <returns>A result for each; null for one whose own token has ended it.</returns>
    /// <exception cref="NotFiniteNumberException">The model computed something that is no number.</exception>
    internal SearchResult?[] Run(IReadOnlyList<SearchRequest> requests, CancellationToken cancellationToken)
    {
        SearchResult?[] results = new SearchResult?[requests.Count];
        _texts.Clear();
        int sourceRow = 0;
        for (int i = 0; i < requests.Count; i++)
        {
            SearchRequest request = requests[i];
            OpenMarkers open =
                request.Values.Count + request.Tags.Count == 0
                    ? OpenMarkers.None
                    : new OpenMarkers([.. request.Values.Select(ColumnOf)], [.. request.Tags.Select(ColumnOf)], 0);
            _texts.Add(new Text(request, i, sourceRow, _beams, open));
            sourceRow += request.Source.Length;
        }

        _model.Encode([.. requests.Select(request => request.Source)], cancellationToken);
        int cacheRow = 0;
        for (_step = 0; ; _step++)
        {
            _texts.RemoveAll(text => text.Request.CancellationToken.IsCancellationRequested);
            if (_texts.Count == 0)
                return results;
            int rows = FillInputs(ref cacheRow, out int history);
            fixed (float* logits = _model.Decode(rows, history, cancellationToken))
            {
                _logits = logits;
                _model.RunOnHost(_texts.Count, _choose);
            }

            for (int i = _texts.Count - 1; i >= 0; i--)
            {
                Text text = _texts[i];
                if (!Advance(text))
                    continue;
                results[text.Index] = text.ToResult(_beams);
                _texts.RemoveAt(i);
            }
        }
    }

    private int ColumnOf(int token) =>
        (uint)token < (uint)_columns.Length && _columns[token] is >= 0 and int column
            ? column
            : throw new ArgumentException($"A translation cannot have the token {token}.");

    // Each beam reads its last token into a new row of the cache, and sees the rows of all its tokens.
    private int FillInputs(ref int cacheRow, out int history)
    {
        int rows = 0;
        foreach (Text text in _texts)
        {
            text.FirstRow = rows;
            rows += text.Beams.Count;
        }

        DecoderInputs inputs = _model.InputsFor(rows);
        int row = 0;
        history = 0;
        foreach (Text text in _texts)
        {
            foreach (Beam beam in text.Beams)
            {
                beam.Last.CacheRow = cacheRow;
                inputs.Ids[row] = beam.Last.Column < 0 ? -1 : _model.OutputTokens[beam.Last.Column];
                inputs.Positions[row] = _step;
                inputs.CacheRows[row] = cacheRow++;
                inputs.Ranges[2 * row] = history;
                inputs.Ranges[2 * row + 1] = _step + 1;
                inputs.SourceRanges[2 * row] = text.SourceRow;
                inputs.SourceRanges[2 * row + 1] = text.Request.Source.Length;
                row++;
                int place = history += _step + 1;
                for (Written? token = beam.Last; token is not null; token = token.Previous)
                    inputs.Table[--place] = token.CacheRow;
            }
        }

        return rows;
    }

    // The best candidates of a text. Several threads do this for different texts.
    private void Choose(int index)
    {
        Text text = _texts[index];
        text.Candidates.Clear();
        int columns = _model.OutputTokens.Count;
        for (int b = 0; b < text.Beams.Count; b++)
        {
            Beam beam = text.Beams[b];
            Span<float> logits = new(_logits + (text.FirstRow + b) * (long)columns, columns);
            if (_step == 0)
                logits[_end] = float.NegativeInfinity;
            if (text.Request.BansRepetition)
                RepetitionBan.Apply(logits, beam.Last, _step);
            _markers?.Apply(logits, beam.Open);
            text.Candidates.Add(logits, beam.Score, b);
        }
    }

    // Whether the text is done.
    private bool Advance(Text text)
    {
        ReadOnlySpan<Candidate> candidates = text.Candidates.Best;
        bool isLast = _step + 1 == text.Request.Limit;
        int spare = _beams;
        List<Beam> next = new(_beams);
        for (int i = 0; i < Math.Min(_beams, candidates.Length); i++)
        {
            Candidate candidate = candidates[i];
            if (candidate.Column == _end || isLast)
            {
                text.Finished.Add(ToHypothesis(text.Beams[candidate.Beam], candidate));
                while (spare < candidates.Length && candidates[spare].Column == _end)
                    spare++;
                if (spare >= candidates.Length)
                    continue;
                candidate = candidates[spare++];
            }

            Beam from = text.Beams[candidate.Beam];
            next.Add(
                new Beam(
                    new Written(from.Last, candidate.Column),
                    candidate.Score,
                    from.Open.IsEmpty ? from.Open : from.Open.After(candidate.Column)
                )
            );
        }

        text.Beams = next;
        return isLast || next.Count == 0 || text.Finished.Count >= _beams;
    }

    private Hypothesis ToHypothesis(Beam beam, Candidate candidate)
    {
        bool isComplete = candidate.Column == _end;
        int[] tokens = new int[_step + (isComplete ? 0 : 1)];
        int place = tokens.Length;
        if (!isComplete)
            tokens[--place] = _model.OutputTokens[candidate.Column];
        for (Written token = beam.Last; token.Previous is { } previous; token = previous)
            tokens[--place] = _model.OutputTokens[token.Column];
        return new Hypothesis(tokens, candidate.Score / (_step + 1), isComplete);
    }

    /// <summary>A translation that is followed.</summary>
    /// <param name="Last">Its last token.</param>
    /// <param name="Score">The sum of the log-probabilities of its tokens.</param>
    /// <param name="Open">The markers that it still has to write.</param>
    private sealed record Beam(Written Last, float Score, OpenMarkers Open);

    private sealed class Text(SearchRequest request, int index, int sourceRow, int beams, OpenMarkers open)
    {
        internal SearchRequest Request { get; } = request;

        internal int Index { get; } = index;

        internal int SourceRow { get; } = sourceRow;

        /// <summary>The row of its first beam in the step.</summary>
        internal int FirstRow { get; set; }

        internal List<Beam> Beams { get; set; } = [new Beam(new Written(null, -1), 0, open)];

        internal BestCandidates Candidates { get; } = new(2 * beams);

        internal List<Hypothesis> Finished { get; } = [];

        // The last step can finish more translations than there are beams.
        internal SearchResult ToResult(int most) =>
            Finished.Count == 0
                ? new SearchResult([], "The model gave no translation.")
                : new SearchResult([.. Finished.OrderByDescending(hypothesis => hypothesis.Score).Take(most)]);
    }
}

/// <summary>A token of a translation. Translations that begin alike share their first ones.</summary>
/// <param name="previous">The token before it; null for the start, which is no token of the vocabulary.</param>
/// <param name="column">Its column of the logits; -1 for the start.</param>
internal sealed class Written(Written? previous, int column)
{
    internal Written? Previous { get; } = previous;

    internal int Column { get; } = column;

    /// <summary>Where the cache holds its keys and values, once it was read.</summary>
    internal int CacheRow { get; set; }
}

/// <summary>A token that a translation can go on with.</summary>
/// <param name="Score">The score of the translation with it.</param>
/// <param name="Beam">The translation.</param>
/// <param name="Column">The token's column of the logits.</param>
internal readonly record struct Candidate(float Score, int Beam, int Column);

/// <summary>The best candidates of some beams, the best one first. Of equal ones the first that came stays in front.</summary>
internal sealed class BestCandidates(int capacity)
{
    private readonly Candidate[] _best = new Candidate[capacity];
    private int _count;

    internal ReadOnlySpan<Candidate> Best => _best.AsSpan(0, _count);

    internal void Clear() => _count = 0;

    /// <summary>Adds every token of a beam that is good enough.</summary>
    /// <param name="logits">The logits, in which a token that is not allowed is negative infinity.</param>
    /// <param name="score">The score of the beam.</param>
    /// <param name="beam">The beam's number.</param>
    internal void Add(ReadOnlySpan<float> logits, float score, int beam)
    {
        float sum = HostKernels.LogSum(logits);
        for (int i = HostKernels.FindAbove(logits, 0, Bound()); i < logits.Length; )
        {
            float reached = score + (logits[i] - sum);
            if (_count < _best.Length || reached > _best[^1].Score)
                Insert(new Candidate(reached, beam, i));
            i = HostKernels.FindAbove(logits, i + 1, Bound());
        }

        // The logit that gives the lowest score of the list, less what rounding can take away.
        float Bound()
        {
            if (_count < _best.Length)
                return float.NegativeInfinity;
            float lowest = _best[^1].Score;
            float slack = (MathF.Abs(lowest) + MathF.Abs(score) + MathF.Abs(sum)) * 1e-6f;
            return lowest - score + sum - slack;
        }
    }

    private void Insert(Candidate candidate)
    {
        int place = _count < _best.Length ? _count++ : _best.Length - 1;
        for (; place > 0 && _best[place - 1].Score < candidate.Score; place--)
            _best[place] = _best[place - 1];
        _best[place] = candidate;
    }
}
