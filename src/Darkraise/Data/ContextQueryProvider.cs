using System.Diagnostics.CodeAnalysis;
using System.Linq.Expressions;
using Darkraise.Data.Drivers;
using Darkraise.Data.Query;
using Darkraise.Data.Sql;

namespace Darkraise.Data;

/// <summary>The query provider of a context: it composes queries and refuses to execute them synchronously.</summary>
[Experimental("DRDATA001")]
internal sealed class ContextQueryProvider : IQueryProvider
{
    // The operators Execute refuses by naming their asynchronous counterpart (spec §3.1).
    private static readonly HashSet<string> AsyncCounterparts =
    [
        nameof(Queryable.First),
        nameof(Queryable.FirstOrDefault),
        nameof(Queryable.Single),
        nameof(Queryable.SingleOrDefault),
        nameof(Queryable.Any),
        nameof(Queryable.All),
        nameof(Queryable.Count),
        nameof(Queryable.LongCount),
        nameof(Queryable.Sum),
        nameof(Queryable.Average),
        nameof(Queryable.Min),
        nameof(Queryable.Max),
    ];

    /// <summary>A provider over <paramref name="context"/>.</summary>
    /// <param name="context">The context whose sets the queries read.</param>
    // A query over decimal binds decimal's operator methods, which trimming would otherwise remove (architecture §3.5).
    [DynamicDependency(DynamicallyAccessedMemberTypes.PublicMethods, typeof(decimal))]
    public ContextQueryProvider(DbContext context)
    {
        Context = context;
        executor = new QueryExecutor(context);
        Bulk = new BulkExecutor(context);
    }

    private readonly QueryExecutor executor;

    /// <summary>The executor of <c>ExecuteUpdateAsync</c> and <c>ExecuteDeleteAsync</c> (spec §3.3).</summary>
    internal BulkExecutor Bulk { get; }

    /// <summary>The context the queries run on.</summary>
    internal DbContext Context { get; }

    /// <inheritdoc/>
    public IQueryable CreateQuery(Expression expression) =>
        throw new NotSupportedException(
            "CreateQuery(Expression) is not supported by Darkraise.Data queries: compose them with the generic operators of System.Linq.Queryable."
        );

    /// <inheritdoc/>
    public IQueryable<TElement> CreateQuery<TElement>(Expression expression)
    {
        ArgumentNullException.ThrowIfNull(expression);
        return new ContextQueryable<TElement>(this, expression);
    }

    /// <summary>Executes <paramref name="source"/> under <paramref name="terminal"/> (spec §3.8).</summary>
    /// <typeparam name="TElement">The query's element type.</typeparam>
    /// <typeparam name="TResult"><c>List&lt;TElement&gt;</c> or <c>TElement[]</c> for the list terminals, the element or the aggregate's type otherwise.</typeparam>
    public Task<TResult> ExecuteAsync<TElement, TResult>(
        Expression source,
        TerminalOperator terminal,
        CancellationToken cancellationToken
    ) => executor.ExecuteAsync<TElement, TResult>(source, terminal, cancellationToken);

    /// <summary>The rows of <paramref name="source"/>, read one at a time; each enumeration executes it again (spec §3.9).</summary>
    /// <typeparam name="T">The query's element type.</typeparam>
    public IAsyncEnumerable<T> Stream<T>(Expression source)
    {
        ArgumentNullException.ThrowIfNull(source);
        return new QueryStream<T>(Context, source);
    }

    /// <summary>The executor of this provider's queries, whose preparation and failure handling a stream shares.</summary>
    internal QueryExecutor Executor => executor;

    public object? Execute(Expression expression) => throw ExecutionRefused(expression);

    /// <inheritdoc/>
    public TResult Execute<TResult>(Expression expression) => throw ExecutionRefused(expression);

    /// <summary>
    /// Test seam: the SQL text of <paramref name="tree"/> executed by <paramref name="terminal"/>, and the values its
    /// placeholders take, in placeholder order after their transforms. The tree's captured queries are spliced first, with
    /// the splice's own checks; no text is cached and no connection is opened.
    /// </summary>
    internal (string Sql, IReadOnlyList<object?> Values) TranslateForTest(Expression tree, TerminalOperator terminal) =>
        StatementsForTest(tree, terminal)[0];

    /// <summary>
    /// Test seam: as <see cref="TranslateForTest"/>, every statement of <paramref name="tree"/>: one, or a split query's
    /// first statement followed by one per collection include.
    /// </summary>
    internal IReadOnlyList<(string Sql, IReadOnlyList<object?> Values)> StatementsForTest(
        Expression tree,
        TerminalOperator terminal
    )
    {
        bool? splitDefault = Context.Options.Provider?.SplitQuery;
        Expression final = QuerySplicer.Splice(tree, terminal, Context.GetQueries(), this);
        ShapeKey key = ShapeKey.Capture(final, terminal, splitDefault);
        if (!key.TryMatch(final, terminal, out object?[] slotValues, splitDefault))
            throw new InvalidOperationException("A tree does not match its own shape.");
        SqlDialect dialect = Context.Options.Provider!.Dialect;
        TranslatedQuery translated = QueryTranslator.Translate(
            key,
            NullPattern.Of(key.Slots, slotValues),
            Context.GetModel(),
            Context.GetRowTypes(),
            dialect,
            Context.Options.SensitiveDataLogging
        );
        List<GeneratedQuery> statements = [QueryExecutor.Generate(dialect, translated)];
        foreach ((SelectExpression select, _) in translated.Split?.Statements ?? [])
            statements.Add(dialect.Generate(select));
        List<(string, IReadOnlyList<object?>)> written = [];
        foreach (GeneratedQuery generated in statements)
        {
            var writer = new RecordingWriter();
            IReadOnlyList<ParameterPlan> plans = translated.InPlaceholderOrder(generated);
            foreach (ParameterPlan plan in plans)
                plan.Check(slotValues, Context.Options.SensitiveDataLogging);
            (string sql, plans) = PaddedLists.Statement(generated.Sql, plans, generated.Lists, slotValues, dialect);
            foreach (ParameterPlan plan in plans)
                plan.Write(writer, slotValues, Context.Options.SensitiveDataLogging);
            written.Add((sql, writer.Values));
        }
        return written;
    }

    /// <summary>The refusal of enumerating a query.</summary>
    internal static NotSupportedException EnumerationRefused() =>
        new(
            "Queries of a Darkraise.Data context execute asynchronously: use ToListAsync or AsAsyncEnumerable instead of enumerating the query."
        );

    private static NotSupportedException ExecutionRefused(Expression expression)
    {
        ArgumentNullException.ThrowIfNull(expression);
        string op = expression is MethodCallExpression call ? call.Method.Name : nameof(Execute);
        return AsyncCounterparts.Contains(op)
            ? new NotSupportedException(
                $"Queries of a Darkraise.Data context execute asynchronously: use {op}Async instead of {op}."
            )
            : new NotSupportedException($"{op} is not supported by Darkraise.Data queries.");
    }

    private sealed class RecordingWriter : ParameterWriter
    {
        public List<object?> Values { get; } = [];

        public override void Add(bool value) => Values.Add(value);

        public override void Add(short value) => Values.Add(value);

        public override void Add(int value) => Values.Add(value);

        public override void Add(long value) => Values.Add(value);

        public override void Add(float value) => Values.Add(value);

        public override void Add(double value) => Values.Add(value);

        public override void Add(decimal value) => Values.Add(value);

        public override void Add(string value) => Values.Add(value);

        public override void Add(byte[] value) => Values.Add(value);

        public override void Add(Guid value) => Values.Add(value);

        public override void Add(DateOnly value) => Values.Add(value);

        public override void Add(TimeOnly value) => Values.Add(value);

        public override void Add(DateTime value) => Values.Add(value);

        public override void Add(DateTimeOffset value) => Values.Add(value);

        public override void Add(TimeSpan value) => Values.Add(value);

        public override void AddNull(ScalarKind kind) => Values.Add(null);

        public override void AddNull() => Values.Add(null);

        public override void AddArray<T>(ReadOnlySpan<T> values) => Values.Add(values.ToArray());
    }
}
