using System.Diagnostics.CodeAnalysis;
using System.Linq.Expressions;
using Darkraise.Data.ChangeTracking;
using Darkraise.Data.Drivers;
using Darkraise.Data.Query;
using Darkraise.Data.Sql;
using Darkraise.Logging;

namespace Darkraise.Data;

/// <summary>
/// Runs a query to completion on the context's connection, as <c>FindAsync</c> runs (plan C8): the detector is entered,
/// the text is found or translated, every value is checked before a connection is rented, then the rows are read, shaped
/// and reduced by the terminal operator. A failure is classified, wrapped and retried as <c>FindAsync</c>'s is.
/// </summary>
[Experimental("DRDATA001")]
internal sealed class QueryExecutor(DbContext context)
{
    public async Task<TResult> ExecuteAsync<TElement, TResult>(
        Expression tree,
        TerminalOperator terminal,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(tree);
        string operation = terminal + "Async";
        ConcurrencyDetector.Scope scope = context.StateManager.EnterAsyncOperation(operation);
        try
        {
            return await ExecuteCoreAsync<TElement, TResult>(tree, terminal, operation, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            scope.Dispose();
            await context.LeaveAsync().ConfigureAwait(false);
        }
    }

    private async Task<TResult> ExecuteCoreAsync<TElement, TResult>(
        Expression tree,
        TerminalOperator terminal,
        string operation,
        CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();
        QueryText text = Prepare<TElement, TResult>(tree, terminal, out object?[] slots);
        return context.OperationRetries is { } retrying
            ? await retrying
                .RetryOperationAsync(
                    token => RunAsync<TElement, TResult>(text, slots, terminal, operation, token),
                    cancellationToken
                )
                .ConfigureAwait(false)
            : await RunAsync<TElement, TResult>(text, slots, terminal, operation, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// The text of <paramref name="tree"/>, found or translated, with its slot values: every value is checked and the
    /// paging Warning logged once per text, by the first context that runs it with a logger that takes Warnings, before any
    /// connection is rented. The text is shared by every context of the model, so what differs between contexts (sensitive data
    /// logging, the logger) is read from this one, never from the text. The tree's captured queries are spliced first, and
    /// the text is the final tree's (spec §3.7).
    /// </summary>
    internal QueryText Prepare<TElement, TResult>(Expression tree, TerminalOperator terminal, out object?[] slots) =>
        Prepare(tree, terminal, (key, pattern) => Translate<TElement, TResult>(key, pattern, terminal), out slots);

    /// <summary>
    /// <see cref="Prepare{TElement, TResult}"/> for any text: <paramref name="translate"/> writes the text of a shape and
    /// null pattern that the cache does not hold yet.
    /// </summary>
    internal QueryText Prepare(
        Expression tree,
        TerminalOperator terminal,
        Func<ShapeKey, ulong[], QueryText> translate,
        out object?[] slots
    )
    {
        QueryCache cache = context.GetQueries();
        Expression final = QuerySplicer.Splice(tree, terminal, cache, context.QueryProvider, out QueryCache.ShapeMatch match);
        slots = match.SlotValues;
        // A cached text is shared by every context of the model; each set must be one this context owns. Checked before
        // the text is found, so a query that fails here caches no text.
        foreach (int slot in match.SetSlots)
        {
            var set = slots[slot] as IQueryable;
            if (set is null || !ReferenceEquals(set.Provider, context.QueryProvider))
                throw ForeignSet(
                    set is null ? "DbSet that is null" : $"DbSet<{set.ElementType.Name}> of another context instance"
                );
        }
        // A Join's inner set, and a set a captured query reads, is a root in the final tree itself, which the shape key
        // does not tell apart from this context's: walked on every execution.
        if (ForeignRoots.Find(final, context) is { } root)
        {
            throw ForeignSet(
                root is RawQueryRootExpression raw
                    ? $"{raw.Origin} query of another context instance"
                    : $"DbSet<{root.EntityType.Name}> of another context instance"
            );
        }
        // An entity value of another type fails before its text is cached (spec §3.10).
        object?[] values = slots;
        QueryText text = cache.GetOrAdd(
            match,
            final,
            (key, pattern) =>
            {
                QueryText translated = translate(key, pattern);
                foreach (ParameterPlan plan in translated.Parameters)
                {
                    if (plan.Entity is not null)
                        plan.Check(values, context.Options.SensitiveDataLogging);
                }
                return translated;
            }
        );
        foreach (ParameterPlan plan in text.Parameters)
            plan.Check(slots, context.Options.SensitiveDataLogging);
        foreach ((_, IReadOnlyList<ParameterPlan> parameters) in text.Split?.Statements ?? [])
        {
            foreach (ParameterPlan plan in parameters)
                plan.Check(slots, context.Options.SensitiveDataLogging);
        }
        if (context.Options.Logger is { } logger && logger.IsEnabled(LogLevel.Warning))
        {
            if (text.ClaimPagingWarning())
                logger.Warning(text.PagingWarning!);
            if (text.ClaimIncludeWarning())
                logger.Warning(text.IncludeWarning!);
            if (text.ClaimCollectionWarning())
                logger.Warning(text.CollectionWarning!);
        }
        return text.HasLists ? PaddedLists.Finish(text, slots, context.Options.Provider!.Dialect) : text;
    }

    /// <summary>The shaper of <paramref name="text"/>'s elements and the shaping context of this context.</summary>
    internal (QueryShaper<TElement> Shaper, ShapingContext Context) ShaperOf<TElement>(QueryText text)
    {
        var shaping = (CachedShaper)text.Shaper;
        return ((QueryShaper<TElement>)shaping.Shaper, Shaping(shaping));
    }

    /// <summary>
    /// Logs <paramref name="error"/> once and classifies it in <paramref name="phase"/> (spec §3.9, decision 19): the
    /// exception to throw in its place, carrying the changed flags, a message naming <paramref name="operation"/> and the
    /// driver's exception as its inner exception, or null when the classification changes neither flag and the driver's
    /// exception is rethrown.
    /// </summary>
    internal DatabaseException? Classify(DatabaseException error, string operation, SavePhase phase)
    {
        context.Connection.Log?.FailedOnce(error);
        (bool transient, bool unknown) = SaveOutcome.Classify(phase, error);
        if (transient == error.IsTransient && unknown == error.OutcomeUnknown)
            return null;
        string message = $"{operation} failed: {error.Message}";
        return error is DatabaseTimeoutException
            ? new DatabaseTimeoutException(message, transient, unknown, error)
            : new DatabaseConnectionException(message, transient, unknown, error);
    }

    /// <summary>The phase of an attempt until its rent returns.</summary>
    internal static SavePhase RentPhase(QueryText text) => text.UncomposedRaw ? SavePhase.Renting : SavePhase.Find;

    /// <summary>
    /// The phase of an attempt once its rent has returned. An uncomposed raw text is the one form in which a
    /// data-modifying statement can run, so it is classified as a one-statement save; every other query writes nothing
    /// and is classified as a find.
    /// </summary>
    internal static SavePhase SentPhase(QueryText text, bool inUserTransaction) =>
        !text.UncomposedRaw ? SavePhase.Find
        : inUserTransaction ? SavePhase.UserTransaction
        : SavePhase.LoneStatementWritten;

    /// <summary>The command that runs <paramref name="text"/> with the values of <paramref name="slots"/>.</summary>
    internal DatabaseCommand CommandOf(DatabaseConnection connection, QueryText text, object?[] slots)
    {
        DatabaseCommand command = connection.CreateCommand(text.Sql);
        if (text.UncomposedRaw && context.Options.Provider!.Dialect.RawTextMayCommitInParts(text.Sql))
            command.MayCommitUnseen();
        foreach (ParameterPlan plan in text.Parameters)
            plan.Write(command.Parameters, slots, context.Options.SensitiveDataLogging);
        return command;
    }

    /// <summary>
    /// Reads the results after the first of an uncomposed raw text and drops their rows, so that the error of a statement
    /// behind the first result set is thrown: the reader's disposal drops it.
    /// </summary>
    internal static async Task ReadLaterResultsAsync(RowReader reader, CancellationToken cancellationToken)
    {
        while (await reader.NextResultAsync(cancellationToken).ConfigureAwait(false)) { }
    }

    // One attempt: it builds its own result, so a retried attempt never returns rows of a failed one twice.
    private async Task<TResult> RunAsync<TElement, TResult>(
        QueryText text,
        object?[] slots,
        TerminalOperator terminal,
        string operation,
        CancellationToken cancellationToken
    )
    {
        context.Connection.Transaction?.ThrowIfFailed();
        bool inUserTransaction = context.Connection.Transaction is not null;
        SavePhase phase = RentPhase(text);
        try
        {
            DatabaseConnection connection = await context
                .Connection.RentAsync(operation, cancellationToken)
                .ConfigureAwait(false);
            phase = SentPhase(text, inUserTransaction);
            try
            {
                if (text.Split is not null)
                {
                    var split = (CachedShaper)text.Shaper;
                    List<object> roots = await SplitQueryExecutor
                        .ReadAsync(context, connection, text, slots, Shaping(split), cancellationToken)
                        .ConfigureAwait(false);
                    return Reduce<TElement, TResult>(roots, terminal);
                }
                DatabaseCommand command = CommandOf(connection, text, slots);
                RowReader reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                await using (reader.ConfigureAwait(false))
                {
                    var shaping = (CachedShaper)text.Shaper;
                    TResult result = await ReadAsync<TElement, TResult>(
                            reader,
                            terminal,
                            text.Binder?.ShaperFor(reader) ?? shaping.Shaper,
                            Shaping(shaping),
                            cancellationToken
                        )
                        .ConfigureAwait(false);
                    if (text.UncomposedRaw)
                        await ReadLaterResultsAsync(reader, cancellationToken).ConfigureAwait(false);
                    return result;
                }
            }
            finally
            {
                await context.Connection.ReturnAsync().ConfigureAwait(false);
            }
        }
        catch (DatabaseException error)
        {
            if (Classify(error, operation, phase) is { } wrapped)
                throw wrapped;
            throw;
        }
    }

    /// <summary>
    /// The elements of a split query, read as a list terminal reads them and retried as a whole (spec §3.8): a stream over
    /// a split query yields once every statement has run.
    /// </summary>
    internal Task<List<T>> BufferAsync<T>(
        QueryText text,
        object?[] slots,
        string operation,
        CancellationToken cancellationToken
    ) =>
        context.OperationRetries is { } retrying
            ? retrying.RetryOperationAsync(
                token => RunAsync<T, List<T>>(text, slots, TerminalOperator.ToList, operation, token),
                cancellationToken
            )
            : RunAsync<T, List<T>>(text, slots, TerminalOperator.ToList, operation, cancellationToken);

    // A split query's entities reduced by the terminal operator, as the element reader's are.
    private static TResult Reduce<TElement, TResult>(List<object> roots, TerminalOperator terminal)
    {
        switch (terminal)
        {
            case TerminalOperator.ToList or TerminalOperator.Stream:
                return (TResult)(object)roots.ConvertAll(root => (TElement)root);
            case TerminalOperator.ToArray:
                return (TResult)(object)roots.Select(root => (TElement)root).ToArray();
            case TerminalOperator.Single or TerminalOperator.SingleOrDefault when roots.Count > 1:
                throw new InvalidOperationException("Sequence contains more than one element");
            case TerminalOperator.First or TerminalOperator.Single when roots.Count == 0:
                throw NoElements();
            default:
                return roots.Count == 0 ? default! : (TResult)roots[0];
        }
    }

    private ShapingContext Shaping(CachedShaper shaping) =>
        new(context.StateManager, shaping.Tracking, context.Options.SensitiveDataLogging);

    /// <summary>
    /// The text of a bulk statement's shape: the statement, its parameters and the source's paging Warning. It reads no
    /// row, so its shaper is <see cref="BulkResult.Instance"/>.
    /// </summary>
    internal QueryText TranslateBulk(ShapeKey key, ulong[] pattern)
    {
        SqlDialect dialect = context.Options.Provider!.Dialect;
        TranslatedQuery translated = Translated(key, pattern, dialect);
        GeneratedQuery generated = Generate(dialect, translated);
        return new QueryText(
            generated.Sql,
            translated.InPlaceholderOrder(generated),
            BulkResult.Instance,
            translated.PagingWarning
        )
        {
            Lists = generated.Lists,
        };
    }

    private TranslatedQuery Translated(ShapeKey key, ulong[] pattern, SqlDialect dialect) =>
        QueryTranslator.Translate(
            key,
            pattern,
            context.GetModel(),
            context.GetRowTypes(),
            dialect,
            context.Options.SensitiveDataLogging
        );

    private QueryText Translate<TElement, TResult>(ShapeKey key, ulong[] pattern, TerminalOperator terminal)
    {
        if (terminal is TerminalOperator.ExecuteUpdate or TerminalOperator.ExecuteDelete)
            return TranslateBulk(key, pattern);
        SqlDialect dialect = context.Options.Provider!.Dialect;
        TranslatedQuery translated = Translated(key, pattern, dialect);
        GeneratedQuery generated = Generate(dialect, translated);
        SplitText? split = null;
        if (translated.Split is { } splitting)
        {
            List<(string, IReadOnlyList<ParameterPlan>)> statements = [];
            List<IReadOnlyList<SqlListHole>> lists = [];
            foreach ((SelectExpression select, _) in splitting.Statements)
            {
                GeneratedQuery statement = dialect.Generate(select);
                statements.Add((statement.Sql, translated.InPlaceholderOrder(statement)));
                lists.Add(statement.Lists);
            }
            var splitShaper = new SplitShaper(
                splitting.Root,
                (EntityProjection)translated.Projection,
                [.. splitting.Statements.Select(statement => statement.Plan)]
            );
            split = new SplitText(statements, splitShaper) { Lists = lists.Any(list => list.Count > 0) ? lists : [] };
        }
        bool uncomposedRaw = translated.Select.Source is SqlRawSource && !translated.Composed;
        object shaper = terminal switch
        {
            TerminalOperator.Count or TerminalOperator.LongCount => ShaperFactory.Create<long>(
                (ScalarProjection)translated.Projection with
                {
                    ResultType = typeof(long),
                }
            ),
            _ when ReadsElements(terminal) => ShaperFactory.Create<TElement>(translated.Projection),
            _ => ShaperFactory.Create<TResult>(translated.Projection),
        };
        return new QueryText(
            generated.Sql,
            translated.InPlaceholderOrder(generated),
            new CachedShaper(shaper, key.Tracking && !translated.Untracked),
            translated.PagingWarning
        )
        {
            Binder = uncomposedRaw ? Binder<TElement>(dialect, translated) : null,
            IncludeWarning = translated.IncludeWarning,
            CollectionWarning = translated.CollectionWarning,
            Split = split,
            Lists = generated.Lists,
        };
    }

    // Only a list, an array or a stream leaves a raw text uncomposed, so its shaper reads elements.
    private static RawBinder Binder<TElement>(SqlDialect dialect, TranslatedQuery translated)
    {
        string[] columns = [.. translated.Select.Projection.Select(item => ((SqlColumnRef)item.Expression).Name)];
        ProjectionPlan plan = translated.Projection;
        return new RawBinder(dialect, columns, ordinals => ShaperFactory.Create<TElement>(RawBinder.Remap(plan, ordinals)));
    }

    /// <summary>
    /// The text of a translation: a bulk statement's own; a raw SQL source with nothing composed on it is sent as its text
    /// alone.
    /// </summary>
    /// <param name="dialect">The provider's dialect.</param>
    /// <param name="translated">The translation.</param>
    /// <returns>The text and its placeholders.</returns>
    internal static GeneratedQuery Generate(SqlDialect dialect, TranslatedQuery translated) =>
        translated.Update is { } update ? dialect.Generate(update)
        : translated.Delete is { } delete ? dialect.Generate(delete)
        : translated.Select.Source is SqlRawSource raw && !translated.Composed ? dialect.GenerateRaw(raw)
        : dialect.Generate(translated.Select);

    private static async Task<TResult> ReadAsync<TElement, TResult>(
        RowReader reader,
        TerminalOperator terminal,
        object shaper,
        ShapingContext context,
        CancellationToken cancellationToken
    )
    {
        if (ReadsElements(terminal))
        {
            var elements = new ElementReader<TElement>(reader, (QueryShaper<TElement>)shaper, context);
            if (terminal is TerminalOperator.ToList or TerminalOperator.ToArray)
            {
                List<TElement> list = [];
                while (await elements.MoveNextAsync(cancellationToken).ConfigureAwait(false))
                    list.Add(elements.Current);
                return terminal == TerminalOperator.ToArray ? (TResult)(object)list.ToArray() : (TResult)(object)list;
            }

            if (!await elements.MoveNextAsync(cancellationToken).ConfigureAwait(false))
                return terminal is TerminalOperator.First or TerminalOperator.Single ? throw NoElements() : default!;
            TElement first = elements.Current;
            if (
                terminal is TerminalOperator.Single or TerminalOperator.SingleOrDefault
                && await elements.MoveNextAsync(cancellationToken).ConfigureAwait(false)
            )
                throw new InvalidOperationException("Sequence contains more than one element");
            return (TResult)(object)first!;
        }

        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            throw new InvalidOperationException($"The {terminal} query returned no row.");
        switch (terminal)
        {
            case TerminalOperator.Count:
                return (TResult)(object)checked((int)((QueryShaper<long>)shaper).Shape(reader, context));
            case TerminalOperator.LongCount:
                return (TResult)(object)((QueryShaper<long>)shaper).Shape(reader, context);
            case TerminalOperator.Sum when reader.IsNull(0):
                return Zero<TResult>();
            case TerminalOperator.Average or TerminalOperator.Min or TerminalOperator.Max when reader.IsNull(0):
                return default(TResult) is null ? default! : throw NoElements();
            default:
                return ((QueryShaper<TResult>)shaper).Shape(reader, context);
        }
    }

    private static bool ReadsElements(TerminalOperator terminal) =>
        terminal
            is TerminalOperator.ToList
                or TerminalOperator.ToArray
                or TerminalOperator.First
                or TerminalOperator.FirstOrDefault
                or TerminalOperator.Single
                or TerminalOperator.SingleOrDefault
                or TerminalOperator.Stream;

    // SUM of no rows is NULL in SQL and 0 in LINQ, for the nullable forms too.
    private static TResult Zero<TResult>()
    {
        Type type = Nullable.GetUnderlyingType(typeof(TResult)) ?? typeof(TResult);
        object zero =
            type == typeof(int) ? 0
            : type == typeof(long) ? 0L
            : type == typeof(float) ? 0f
            : type == typeof(double) ? 0d
            : type == typeof(decimal) ? 0m
            : throw new NotSupportedException($"Sum of {type.Name} is not supported.");
        return (TResult)zero;
    }

    private static InvalidOperationException NoElements() => new("Sequence contains no elements");

    // The shaper of a text and whether its shape tracks, both fixed by the shape.
    private sealed record CachedShaper(object Shaper, bool Tracking);

    /// <summary>The refusal of a query that reads <paramref name="name"/>, a set or query of another context.</summary>
    internal static InvalidOperationException ForeignSet(string name) =>
        new($"The query reads a {name}; a query reads only the sets of the context that runs it.");

    // The first root of the tree whose set belongs to another context.
    private sealed class ForeignRoots(DbContext context) : ExpressionVisitor
    {
        private QueryRootExpression? found;

        public static QueryRootExpression? Find(Expression tree, DbContext context)
        {
            var walker = new ForeignRoots(context);
            walker.Visit(tree);
            return walker.found;
        }

        protected override Expression VisitExtension(Expression node)
        {
            if (node is QueryRootExpression root && root.IsForeign(context))
                found ??= root;
            return node;
        }
    }
}
