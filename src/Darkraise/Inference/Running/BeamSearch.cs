namespace Darkraise.Inference.Running;

/// <summary>
/// Searches the best translations of texts by the rules of CTranslate2: each step looks at twice as many candidates as there are
/// beams; those among the first half that end are finished, and the next ones that do not end take their places. A text is done
/// when it has as many finished translations as beams, or at its limit. Then a text that waits takes its place, so that the steps
/// stay as large as the sizes of the model allow. One thread uses it.
/// </summary>
internal sealed unsafe class BeamSearch
{
    private readonly SequenceModel _model;
    private readonly SearchSizes _sizes;
    private readonly MarkerConstraint? _markers;
    private readonly int[] _columns;
    private readonly int _end;
    private readonly int _beams;
    private readonly Action<int> _choose;

    // What a step works on, and the rows that its texts have.
    private readonly List<Text> _texts = [];
    private RowSpace _cacheRows;
    private RowSpace _sourceRows;
    private List<Text> _step = [];
    private float* _logits;

    /// <param name="model">The model.</param>
    /// <param name="end">The end token.</param>
    /// <param name="markers">Every marker that the model knows; a translation only gets those of its request.</param>
    /// <exception cref="ArgumentException">They are not among the tokens whose logits are always there.</exception>
    internal BeamSearch(SequenceModel model, int end, IEnumerable<int> markers)
    {
        _model = model;
        _sizes = model.Sizes;
        _beams = _sizes.Beams;
        _cacheRows = new RowSpace(_sizes.CacheRows);
        _sourceRows = new RowSpace(_sizes.SourceRows);
        _columns = new int[model.OutputTokens.Max() + 1];
        Array.Fill(_columns, -1);
        for (int i = 0; i < model.OutputTokens.Count; i++)
            _columns[model.OutputTokens[i]] = i;
        _end = ColumnOf(end);
        int[] columns = [.. markers.Select(ColumnOf)];
        if (model.Selection is { } selection && columns.Append(_end).Any(column => column >= selection.Kept))
            throw new ArgumentException(
                "The model was not told to keep the logits of its markers and of the end.",
                nameof(model)
            );
        _markers = columns.Length == 0 ? null : new MarkerConstraint(columns, _end);
        _choose = Choose;
    }

    /// <summary>
    /// Translates texts until none is left. Each gets the result that it would get alone, as far as the backend gives a row the
    /// same numbers whatever shares its batch, and an error when its numbers are not finite. A text that its own token has ended
    /// gets none.
    /// </summary>
    /// <param name="work">What waits. Each text has to be one that the sizes of the model allow.</param>
    /// <param name="cancellationToken">Ends the whole search.</param>
    internal void Run(IWork<SearchRequest, SearchResult> work, CancellationToken cancellationToken)
    {
        // Another run can have ended in the middle.
        _texts.Clear();
        _cacheRows = new RowSpace(_sizes.CacheRows);
        _sourceRows = new RowSpace(_sizes.SourceRows);
        while (true)
        {
            for (int i = _texts.Count - 1; i >= 0; i--)
            {
                if (_texts[i].Request.CancellationToken.IsCancellationRequested)
                    End(_texts[i], null);
            }

            // Reading a few texts together is faster than each alone.
            if (_texts.Count <= _sizes.Texts - _sizes.Texts / 4)
                TakeMore(work, cancellationToken);
            if (_texts.Count == 0)
                return;
            SharedStep.Run([.. _texts], texts => Step(texts, cancellationToken), Fail);
        }
    }

    private void Step(List<Text> texts, CancellationToken cancellationToken)
    {
        _step = texts;
        int rows = FillInputs(out int history);
        fixed (float* logits = _model.Decode(rows, history, cancellationToken))
        {
            _logits = logits;
            _model.RunOnHost(texts.Count, _choose);
        }

        foreach (Text text in texts)
        {
            if (Advance(text))
                End(text, text.ToResult(_beams));
        }
    }

    private void Fail(Text text, NotFiniteNumberException failure) => End(text, BatchQueue.ToResult(failure));

    private void End(Text text, SearchResult? result)
    {
        _texts.Remove(text);
        _cacheRows.Free(text.CacheRow);
        _sourceRows.Free(text.SourceRow);
        text.Item.Finish(result);
    }

    private void TakeMore(IWork<SearchRequest, SearchResult> work, CancellationToken cancellationToken)
    {
        int texts = _texts.Count,
            sourceRows = 0;
        List<(int Source, int Cache)> places = [];
        IReadOnlyList<WorkItem<SearchRequest, SearchResult>> items = work.Take(request =>
        {
            int length = request.Source.Length;
            if (texts == _sizes.Texts || sourceRows + length > _sizes.SourceRows)
                return false;
            int source = _sourceRows.Take(length);
            if (source < 0)
                return false;
            int cache = _cacheRows.Take(_beams * request.Limit);
            if (cache < 0)
            {
                _sourceRows.Free(source);
                return false;
            }

            texts++;
            sourceRows += length;
            places.Add((source, cache));
            return true;
        });
        if (items.Count == 0)
            return;

        foreach ((WorkItem<SearchRequest, SearchResult> item, (int source, int cache)) in items.Zip(places))
        {
            SearchRequest request = item.Request;
            OpenMarkers open =
                request.Values.Count + request.Tags.Count == 0
                    ? OpenMarkers.None
                    : new OpenMarkers([.. request.Values.Select(ColumnOf)], [.. request.Tags.Select(ColumnOf)], 0);
            _texts.Add(new Text(item, source, cache, _beams, open));
        }

        SharedStep.Run(
            _texts.GetRange(_texts.Count - items.Count, items.Count),
            some => _model.Encode([.. some.Select(text => (text.Request.Source, text.SourceRow))], cancellationToken),
            Fail
        );
    }

    private int ColumnOf(int token) =>
        (uint)token < (uint)_columns.Length && _columns[token] is >= 0 and int column
            ? column
            : throw new ArgumentException($"A translation cannot have the token {token}.");

    // Each beam reads its last token into a new row of the cache, and sees the rows of all its tokens.
    private int FillInputs(out int history)
    {
        int rows = 0;
        foreach (Text text in _step)
        {
            text.FirstRow = rows;
            rows += text.Beams.Count;
        }

        DecoderInputs inputs = _model.InputsFor(rows);
        int row = 0;
        history = 0;
        foreach (Text text in _step)
        {
            foreach (Beam beam in text.Beams)
            {
                // A step that is made again keeps its rows.
                if (beam.Last.CacheRow < 0)
                    beam.Last.CacheRow = text.CacheRow + text.UsedCacheRows++;
                inputs.Ids[row] = beam.Last.Column < 0 ? -1 : _model.OutputTokens[beam.Last.Column];
                inputs.Positions[row] = text.Step;
                inputs.CacheRows[row] = beam.Last.CacheRow;
                inputs.Ranges[2 * row] = history;
                inputs.Ranges[2 * row + 1] = text.Step + 1;
                inputs.SourceRanges[2 * row] = text.SourceRow;
                inputs.SourceRanges[2 * row + 1] = text.Request.Source.Length;
                row++;
                int place = history += text.Step + 1;
                for (Written? token = beam.Last; token is not null; token = token.Previous)
                    inputs.Table[--place] = token.CacheRow;
            }
        }

        return rows;
    }

    // The best candidates of a text. Several threads do this for different texts.
    private void Choose(int index)
    {
        Text text = _step[index];
        text.Candidates.Clear();
        int columns = _model.Selection?.Columns ?? _model.OutputTokens.Count;
        for (int b = 0; b < text.Beams.Count; b++)
        {
            Beam beam = text.Beams[b];
            Span<float> numbers = new(_logits + (text.FirstRow + b) * (long)columns, columns);
            LogitRow logits = _model.Selection is { } selection ? new(numbers, selection) : new(numbers);
            if (text.Step == 0)
                logits.Ban(_end);
            if (text.Request.BansRepetition)
                RepetitionBan.Apply(logits, beam.Last, text.Step);
            _markers?.Apply(ref logits, beam.Open);
            text.Candidates.Add(logits, beam.Score, b);
        }
    }

    // Whether the text is done.
    private bool Advance(Text text)
    {
        ReadOnlySpan<Candidate> candidates = text.Candidates.Best;
        bool isLast = text.Step + 1 == text.Request.Limit;
        int spare = _beams;
        List<Beam> next = new(_beams);
        for (int i = 0; i < Math.Min(_beams, candidates.Length); i++)
        {
            Candidate candidate = candidates[i];
            if (candidate.Column == _end || isLast)
            {
                text.Finished.Add(ToHypothesis(text, candidate));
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
        text.Step++;
        return isLast || next.Count == 0 || text.Finished.Count >= _beams;
    }

    private Hypothesis ToHypothesis(Text text, Candidate candidate)
    {
        bool isComplete = candidate.Column == _end;
        int[] tokens = new int[text.Step + (isComplete ? 0 : 1)];
        int place = tokens.Length;
        if (!isComplete)
            tokens[--place] = _model.OutputTokens[candidate.Column];
        for (Written token = text.Beams[candidate.Beam].Last; token.Previous is { } previous; token = previous)
            tokens[--place] = _model.OutputTokens[token.Column];
        return new Hypothesis(tokens, candidate.Score / (text.Step + 1), isComplete);
    }

    /// <summary>A translation that is followed.</summary>
    /// <param name="Last">Its last token.</param>
    /// <param name="Score">The sum of the log-probabilities of its tokens.</param>
    /// <param name="Open">The markers that it still has to write.</param>
    private sealed record Beam(Written Last, float Score, OpenMarkers Open);

    private sealed class Text(
        WorkItem<SearchRequest, SearchResult> item,
        int sourceRow,
        int cacheRow,
        int beams,
        OpenMarkers open
    )
    {
        internal WorkItem<SearchRequest, SearchResult> Item { get; } = item;

        internal SearchRequest Request => Item.Request;

        /// <summary>The first row of what the encoder made of it.</summary>
        internal int SourceRow { get; } = sourceRow;

        /// <summary>The first of its rows in the cache, which are enough for all beams up to the limit.</summary>
        internal int CacheRow { get; } = cacheRow;

        internal int UsedCacheRows { get; set; }

        /// <summary>The tokens that each of its beams has.</summary>
        internal int Step { get; set; }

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

    /// <summary>Where the cache holds its keys and values; -1 until it is read.</summary>
    internal int CacheRow { get; set; } = -1;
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
    /// <param name="row">The logits, in which a token that is not allowed is negative infinity.</param>
    /// <param name="score">The score of the beam.</param>
    /// <param name="beam">The beam's number.</param>
    internal void Add(LogitRow row, float score, int beam)
    {
        ReadOnlySpan<float> logits = row.Logits;
        float sum = AddLogarithms(HostKernels.LogSum(logits), row.Rest);
        for (int i = HostKernels.FindAbove(logits, 0, Bound()); i < logits.Length; )
        {
            float reached = score + (logits[i] - sum);
            if (_count < _best.Length || reached > _best[^1].Score)
                Insert(new Candidate(reached, beam, row.ColumnAt(i)));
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

    // The logarithm of the sum of two numbers that are given as theirs.
    private static float AddLogarithms(float a, float b)
    {
        if (float.IsNegativeInfinity(b))
            return a;
        return Math.Max(a, b) + (float)Math.Log(1 + Math.Exp(-Math.Abs((double)a - b)));
    }

    private void Insert(Candidate candidate)
    {
        int place = _count < _best.Length ? _count++ : _best.Length - 1;
        for (; place > 0 && _best[place - 1].Score < candidate.Score; place--)
            _best[place] = _best[place - 1];
        _best[place] = candidate;
    }
}
