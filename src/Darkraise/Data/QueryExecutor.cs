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
        QueryText text = context
            .GetQueries()
            .GetOrAdd(
                tree,
                terminal,
                (key, pattern) => Translate<TElement, TResult>(key, pattern, terminal),
                out object?[] slots
            );
        foreach (ParameterPlan plan in text.Parameters)
            plan.Check(slots);
        if (text.ClaimPagingWarning())
            context.Options.Logger?.Warning(text.PagingWarning!);

        return context.OperationRetries is { } retrying
            ? await retrying
                .RetryOperationAsync(
                    token => RunAsync<TElement, TResult>(text, slots, terminal, operation, token),
                    cancellationToken
                )
                .ConfigureAwait(false)
            : await RunAsync<TElement, TResult>(text, slots, terminal, operation, cancellationToken).ConfigureAwait(false);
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
        var shaping = (CachedShaper)text.Shaper;
        try
        {
            DatabaseConnection connection = await context
                .Connection.RentAsync(operation, cancellationToken)
                .ConfigureAwait(false);
            try
            {
                DatabaseCommand command = connection.CreateCommand(text.Sql);
                foreach (ParameterPlan plan in text.Parameters)
                    plan.Write(command.Parameters, slots);
                RowReader reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                await using (reader.ConfigureAwait(false))
                {
                    ShapingContext shapingContext = new(
                        context.StateManager,
                        shaping.Tracking,
                        context.Options.SensitiveDataLogging
                    );
                    return await ReadAsync<TElement, TResult>(reader, terminal, shaping.Shaper, shapingContext, cancellationToken)
                        .ConfigureAwait(false);
                }
            }
            finally
            {
                await context.Connection.ReturnAsync().ConfigureAwait(false);
            }
        }
        catch (DatabaseException error)
        {
            context.Connection.Log?.FailedOnce(error);
            // A query writes nothing, so it is classified as a find is (spec §3.9).
            (bool transient, bool unknown) = SaveOutcome.Classify(SavePhase.Find, error);
            if (transient == error.IsTransient && unknown == error.OutcomeUnknown)
                throw;
            string message = $"{operation} failed: {error.Message}";
            throw error is DatabaseTimeoutException
                ? new DatabaseTimeoutException(message, transient, unknown, error)
                : new DatabaseConnectionException(message, transient, unknown, error);
        }
    }

    private QueryText Translate<TElement, TResult>(ShapeKey key, ulong[] pattern, TerminalOperator terminal)
    {
        SqlDialect dialect = context.Options.Provider!.Dialect;
        TranslatedQuery translated = QueryTranslator.Translate(
            key,
            pattern,
            context.GetModel(),
            dialect,
            context.Options.SensitiveDataLogging
        );
        GeneratedQuery generated = dialect.Generate(translated.Select);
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
            new CachedShaper(shaper, key.Tracking),
            translated.PagingWarning
        );
    }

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
            var elements = (QueryShaper<TElement>)shaper;
            if (terminal is TerminalOperator.ToList or TerminalOperator.ToArray)
            {
                List<TElement> list = [];
                while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                    list.Add(elements.Shape(reader, context));
                return terminal == TerminalOperator.ToArray ? (TResult)(object)list.ToArray() : (TResult)(object)list;
            }

            if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                return terminal is TerminalOperator.First or TerminalOperator.Single ? throw NoElements() : default!;
            TElement first = elements.Shape(reader, context);
            if (
                terminal is TerminalOperator.Single or TerminalOperator.SingleOrDefault
                && await reader.ReadAsync(cancellationToken).ConfigureAwait(false)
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
                or TerminalOperator.SingleOrDefault;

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
}
