namespace Darkraise.Win32UI.Controls;

using Darkraise.Text.Matching;

/// <summary>One ranked result row; <paramref name="GroupHeader"/> is set only on the first row of a group when several groups show.</summary>
internal sealed record CommandPaletteRow(CommandPaletteItem Item, IReadOnlyList<MatchSpan> Spans, string? GroupHeader);

/// <summary>
/// The palette's state for one opening: which source the query selects, that source's items (loaded
/// once), and the ranked rows. Load completions are marshalled through <c>postToUi</c>; a completion
/// whose generation is no longer current is dropped.
/// </summary>
internal sealed class CommandPaletteSession(IReadOnlyList<ICommandPaletteSource> sources, int maxResults, Action<Action> postToUi)
    : IDisposable
{
    private readonly Dictionary<ICommandPaletteSource, IReadOnlyList<CommandPaletteItem>> _items = [];
    private readonly Dictionary<ICommandPaletteSource, string> _errors = [];
    private CancellationTokenSource? _pending;
    private ICommandPaletteSource? _loading;
    private int _generation;

    /// <summary>The full text last given to <see cref="SetQuery"/>, prefix included.</summary>
    internal string Query { get; private set; } = "";

    /// <summary>The source the query currently selects.</summary>
    internal ICommandPaletteSource? ActiveSource { get; private set; }

    /// <summary>The ranked, grouped and capped rows for the active source.</summary>
    internal IReadOnlyList<CommandPaletteRow> Rows { get; private set; } = [];

    /// <summary>The loading, error, no-match or "shown of total" text; empty when the rows speak for themselves.</summary>
    internal string Status { get; private set; } = "";

    /// <summary>Raised after <see cref="Rows"/> and <see cref="Status"/> have been replaced, on every rebuild; it runs on the thread that called <see cref="SetQuery"/> or that <c>postToUi</c> marshals to.</summary>
    internal event Action? Changed;

    /// <summary>Selects the source from the prefix, starts its load if needed, and rebuilds the rows.</summary>
    /// <param name="text">The full query text.</param>
    internal void SetQuery(string text)
    {
        Query = text ?? "";
        var source = Resolve(Query, out _);
        if (!ReferenceEquals(source, ActiveSource))
        {
            ActiveSource = source;
            if (_loading is not null && !ReferenceEquals(_loading, source))
                Cancel();
        }
        if (source is not null && !_items.ContainsKey(source) && !_errors.ContainsKey(source) && _loading is null)
            Load(source);
        Rebuild();
    }

    /// <summary>Cancels the pending load, as <see cref="Cancel"/> does.</summary>
    public void Dispose() => Cancel();

    /// <summary>Cancels the pending load and drops its result if it arrives later.</summary>
    internal void Cancel()
    {
        _generation++;
        _pending?.Cancel();
        _pending?.Dispose();
        _pending = null;
        _loading = null;
    }

    private ICommandPaletteSource? Resolve(string text, out string stripped)
    {
        ICommandPaletteSource? best = null;
        foreach (var source in sources)
        {
            if (
                source.Prefix is { Length: > 0 } prefix
                && text.StartsWith(prefix, StringComparison.Ordinal)
                && (best?.Prefix is null || prefix.Length > best.Prefix.Length)
            )
                best = source;
        }
        if (best is not null)
        {
            stripped = text[best.Prefix!.Length..].Trim();
            return best;
        }
        stripped = text.Trim();
        return sources.FirstOrDefault(source => string.IsNullOrEmpty(source.Prefix));
    }

    private void Load(ICommandPaletteSource source)
    {
        int generation = ++_generation;
        _pending = new CancellationTokenSource();
        _loading = source;
        Task<IReadOnlyList<CommandPaletteItem>> task;
        try
        {
            task = source.GetItemsAsync(_pending.Token);
        }
        catch (Exception ex)
        {
            Finish(source, generation, null, ex);
            return;
        }
        task.ContinueWith(
            completed =>
            {
                Exception? error = null;
                if (completed.Status != TaskStatus.RanToCompletion)
                {
                    try
                    {
                        completed.GetAwaiter().GetResult();
                    }
                    catch (Exception ex)
                    {
                        error = ex;
                    }
                }
                postToUi(() =>
                    Finish(source, generation, completed.Status == TaskStatus.RanToCompletion ? completed.Result : null, error)
                );
            },
            CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default
        );
    }

    private void Finish(ICommandPaletteSource source, int generation, IReadOnlyList<CommandPaletteItem>? items, Exception? error)
    {
        if (generation != _generation)
            return;
        _pending?.Dispose();
        _pending = null;
        _loading = null;
        if (items is not null)
            _items[source] = items;
        else
            _errors[source] = string.IsNullOrEmpty(error?.Message) ? "Loading failed" : error.Message;
        Rebuild();
    }

    private void Rebuild()
    {
        var source = ActiveSource;
        Resolve(Query, out string query);
        if (source is null)
        {
            Publish([], "");
            return;
        }
        if (_errors.TryGetValue(source, out var error))
        {
            Publish([], error);
            return;
        }
        if (!_items.TryGetValue(source, out var items))
        {
            Publish([], "Loading…");
            return;
        }

        var ranked = new List<(CommandPaletteItem Item, int Index, FuzzyMatch Match)>();
        for (int i = 0; i < items.Count; i++)
        {
            if (FuzzyMatcher.Match(query, items[i].Label) is { } match)
                ranked.Add((items[i], i, match));
        }

        var groups = ranked
            .GroupBy(entry => entry.Item.Group ?? source.Title)
            .Select(group =>
                (
                    Name: group.Key,
                    First: group.Min(entry => entry.Index),
                    Best: group.Max(entry => entry.Match.Score),
                    Rows: query.Length == 0
                        ? group.OrderBy(entry => entry.Index).ToList()
                        : group.OrderByDescending(entry => entry.Match.Score).ThenBy(entry => entry.Index).ToList()
                )
            );
        var ordered =
            query.Length == 0
                ? groups.OrderBy(group => group.First).ToList()
                : groups.OrderByDescending(group => group.Best).ThenBy(group => group.First).ToList();
        bool headers = ordered.Count > 1;

        var rows = new List<CommandPaletteRow>();
        int total = ranked.Count;
        foreach (var group in ordered)
        {
            for (int i = 0; i < group.Rows.Count && rows.Count < maxResults; i++)
            {
                var entry = group.Rows[i];
                rows.Add(new CommandPaletteRow(entry.Item, entry.Match.Spans, headers && i == 0 ? group.Name : null));
            }
        }

        string status =
            total == 0 ? "No matching results"
            : total > rows.Count ? $"{rows.Count} of {total}"
            : "";
        Publish(rows, status);
    }

    private void Publish(IReadOnlyList<CommandPaletteRow> rows, string status)
    {
        Rows = rows;
        Status = status;
        Changed?.Invoke();
    }
}
