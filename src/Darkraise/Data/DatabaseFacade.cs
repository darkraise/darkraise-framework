using System.Data;
using System.Diagnostics.CodeAnalysis;
using Darkraise.Data.ChangeTracking;
using Darkraise.Data.Query;

namespace Darkraise.Data;

/// <summary>
/// The database side of a <see cref="DbContext"/>: its user transactions, its execution strategy and raw SQL queries.
/// EF Core's <c>DatabaseFacade</c>.
/// </summary>
[Experimental("DRDATA001")]
public sealed class DatabaseFacade
{
    private readonly DbContext context;

    internal DatabaseFacade(DbContext context) => this.context = context;

    /// <summary>The open transaction begun through this context, or null.</summary>
    public IDbContextTransaction? CurrentTransaction => context.Connection.Transaction;

    /// <summary>
    /// The context's execution strategy: with <c>EnableRetryOnFailure</c> it runs a delegate again after a transient
    /// failure, and only inside its delegate may a transaction begin; without it, it runs a delegate once.
    /// </summary>
    /// <returns>The strategy, the same one on every call.</returns>
    /// <exception cref="ObjectDisposedException">The context is disposed.</exception>
    public IExecutionStrategy CreateExecutionStrategy()
    {
        context.ThrowIfDisposed();
        return context.ExecutionStrategy;
    }

    /// <summary>
    /// A query over the rows of a SQL text, each row a <typeparamref name="T"/>: a scalar (the text returns one column),
    /// an entity type of the model, or a class with a public parameterless constructor and settable properties, read
    /// by column name. Operators composed on it wrap the text as a derived table; each interpolated value is sent as a
    /// parameter. EF Core's <c>SqlQuery</c>.
    /// </summary>
    /// <typeparam name="T">The row type.</typeparam>
    /// <param name="sql">The text; each <c>{value}</c> is a parameter.</param>
    /// <returns>The query; it runs when executed by an asynchronous operator.</returns>
    /// <exception cref="ArgumentException">A hole of <paramref name="sql"/> has an alignment or format.</exception>
    public IQueryable<T> SqlQuery<
        [DynamicallyAccessedMembers(
            DynamicallyAccessedMemberTypes.PublicProperties | DynamicallyAccessedMemberTypes.PublicParameterlessConstructor
        )]
            T
    >(FormattableString sql)
    {
        ArgumentNullException.ThrowIfNull(sql);
        return Raw<T>(sql.Format, sql.GetArguments());
    }

    /// <summary>
    /// A query over the rows of a SQL text, as <see cref="SqlQuery"/>, with the holes written <c>{0}</c>, <c>{1}</c>…
    /// and their values given apart; EF Core's <c>SqlQueryRaw</c>.
    /// </summary>
    /// <typeparam name="T">The row type.</typeparam>
    /// <param name="sql">The text; <c>{n}</c> is the parameter <paramref name="parameters"/>[n], and <c>{{</c>/<c>}}</c> a literal brace.</param>
    /// <param name="parameters">The values of the holes; every one is used.</param>
    /// <returns>The query; it runs when executed by an asynchronous operator.</returns>
    /// <exception cref="ArgumentException">
    /// A hole has an alignment or format or refers past <paramref name="parameters"/>, a brace is unmatched, or a value is
    /// used by no hole.
    /// </exception>
    public IQueryable<T> SqlQueryRaw<
        [DynamicallyAccessedMembers(
            DynamicallyAccessedMemberTypes.PublicProperties | DynamicallyAccessedMemberTypes.PublicParameterlessConstructor
        )]
            T
    >(string sql, params object?[] parameters)
    {
        ArgumentNullException.ThrowIfNull(sql);
        ArgumentNullException.ThrowIfNull(parameters);
        return Raw<T>(sql, parameters);
    }

    /// <summary>
    /// Runs a SQL statement that returns no rows the caller reads; each interpolated value is sent as a parameter. With
    /// holes the text is one statement; without, it runs as a script of any number of statements. A transient failure
    /// before the statement was sent is retried under <c>EnableRetryOnFailure</c>; inside a user transaction the
    /// statement runs in a savepoint, rolled back to on failure. EF Core's <c>ExecuteSqlAsync</c>.
    /// </summary>
    /// <param name="sql">The text; each <c>{value}</c> is a parameter.</param>
    /// <param name="cancellationToken">Cancels the statement.</param>
    /// <returns>The rows affected (a script's sum), at most <see cref="int.MaxValue"/>.</returns>
    /// <exception cref="ArgumentException">A hole of <paramref name="sql"/> has an alignment or format.</exception>
    /// <exception cref="NotSupportedException">A value is not a supported parameter type.</exception>
    /// <exception cref="ObjectDisposedException">The context is disposed.</exception>
    /// <exception cref="Drivers.DatabaseException">The statement failed; its flags say whether it may be retried.</exception>
    public Task<int> ExecuteSqlAsync(FormattableString sql, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(sql);
        context.ThrowIfDisposed();
        return new RawSqlExecutor(context).ExecuteAsync(sql.Format, sql.GetArguments(), cancellationToken);
    }

    /// <summary>Runs a SQL text with no parameters as a script, as <see cref="ExecuteSqlAsync"/>; <c>{{</c>/<c>}}</c> is a literal brace.</summary>
    /// <param name="sql">The text.</param>
    /// <param name="cancellationToken">Cancels the script.</param>
    /// <returns>The sum of the rows every statement affected, at most <see cref="int.MaxValue"/>.</returns>
    /// <exception cref="ArgumentException">The text has a hole or an unmatched brace.</exception>
    /// <exception cref="ObjectDisposedException">The context is disposed.</exception>
    /// <exception cref="Drivers.DatabaseException">The script failed; its flags say whether it may be retried.</exception>
    public Task<int> ExecuteSqlRawAsync(string sql, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(sql);
        context.ThrowIfDisposed();
        return new RawSqlExecutor(context).ExecuteAsync(sql, [], cancellationToken);
    }

    /// <summary>Runs a SQL statement as <see cref="ExecuteSqlAsync"/>, with the holes written <c>{0}</c>, <c>{1}</c>… and their values given apart.</summary>
    /// <param name="sql">The text; <c>{n}</c> is the parameter <paramref name="parameters"/>[n], and <c>{{</c>/<c>}}</c> a literal brace.</param>
    /// <param name="parameters">The values of the holes; every one is used.</param>
    /// <returns>The rows affected, at most <see cref="int.MaxValue"/>.</returns>
    /// <exception cref="ArgumentException">
    /// A hole has an alignment or format or refers past <paramref name="parameters"/>, a brace is unmatched, or a value is
    /// used by no hole.
    /// </exception>
    /// <exception cref="NotSupportedException">A value is not a supported parameter type.</exception>
    /// <exception cref="ObjectDisposedException">The context is disposed.</exception>
    /// <exception cref="Drivers.DatabaseException">The statement failed; its flags say whether it may be retried.</exception>
    public Task<int> ExecuteSqlRawAsync(string sql, params object?[] parameters)
    {
        ArgumentNullException.ThrowIfNull(sql);
        ArgumentNullException.ThrowIfNull(parameters);
        context.ThrowIfDisposed();
        return new RawSqlExecutor(context).ExecuteAsync(sql, parameters, CancellationToken.None);
    }

    /// <summary>Runs a SQL statement as <see cref="ExecuteSqlRawAsync(string, object[])"/>, with a cancellation token.</summary>
    /// <param name="sql">The text; <c>{n}</c> is the n-th value of <paramref name="parameters"/>.</param>
    /// <param name="parameters">The values of the holes, read once; every one is used.</param>
    /// <param name="cancellationToken">Cancels the statement.</param>
    /// <returns>The rows affected, at most <see cref="int.MaxValue"/>.</returns>
    /// <exception cref="ArgumentException">
    /// A hole has an alignment or format or refers past <paramref name="parameters"/>, a brace is unmatched, or a value is
    /// used by no hole.
    /// </exception>
    /// <exception cref="NotSupportedException">A value is not a supported parameter type.</exception>
    /// <exception cref="ObjectDisposedException">The context is disposed.</exception>
    /// <exception cref="Drivers.DatabaseException">The statement failed; its flags say whether it may be retried.</exception>
    public Task<int> ExecuteSqlRawAsync(
        string sql,
        IEnumerable<object?> parameters,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(sql);
        ArgumentNullException.ThrowIfNull(parameters);
        context.ThrowIfDisposed();
        return new RawSqlExecutor(context).ExecuteAsync(sql, [.. parameters], cancellationToken);
    }

    /// <summary>
    /// Creates the model's tables (every entity type with a table, keyless ones included) with their columns, primary
    /// keys and indexes, and the schemas they name, when none of them exists. It runs in one transaction of its own under
    /// advisory locks on the schemas and tables of the model, so a concurrent call on the same model waits and then finds
    /// the tables, and a model sharing a schema never races on creating it; a transient failure replays it whole under
    /// <c>EnableRetryOnFailure</c>. EF Core's <c>EnsureCreatedAsync</c>.
    /// </summary>
    /// <param name="cancellationToken">Cancels the operation.</param>
    /// <returns>True when the tables were created; false when they all existed, or, in tables mode, the model has none.</returns>
    /// <exception cref="InvalidOperationException">
    /// The context has a current transaction; the model's tables cannot be created (a generated property with no default,
    /// a name too long or used twice in a schema); or only some of the tables exist, which the message lists.
    /// </exception>
    /// <exception cref="ObjectDisposedException">The context is disposed.</exception>
    /// <exception cref="Drivers.DatabaseException">A statement failed; nothing was created.</exception>
    public Task<bool> EnsureCreatedAsync(CancellationToken cancellationToken = default)
    {
        context.ThrowIfDisposed();
        return new SchemaManager(context).EnsureCreatedAsync(cancellationToken);
    }

    /// <summary>
    /// Drops the model's tables in one <c>DROP TABLE IF EXISTS</c> statement, never a schema, in one transaction of its
    /// own under the same lock as <see cref="EnsureCreatedAsync"/>. An object the model does not own that depends on one
    /// of the tables makes it fail with nothing dropped. EF Core's <c>EnsureDeletedAsync</c>.
    /// </summary>
    /// <param name="cancellationToken">Cancels the operation.</param>
    /// <returns>True when any of the tables existed and they were dropped; false when none existed.</returns>
    /// <exception cref="InvalidOperationException">The context has a current transaction.</exception>
    /// <exception cref="ObjectDisposedException">The context is disposed.</exception>
    /// <exception cref="Drivers.DatabaseException">A statement failed; nothing was dropped.</exception>
    public Task<bool> EnsureDeletedAsync(CancellationToken cancellationToken = default)
    {
        context.ThrowIfDisposed();
        return new SchemaManager(context).EnsureDeletedAsync(cancellationToken);
    }

    /// <summary>Begins a transaction at the server's default isolation level; see <see cref="BeginTransactionAsync(IsolationLevel, CancellationToken)"/>.</summary>
    /// <param name="cancellationToken">Cancels renting the connection.</param>
    /// <exception cref="InvalidOperationException">A transaction is already open on this context.</exception>
    /// <exception cref="ObjectDisposedException">The context is disposed.</exception>
    public Task<IDbContextTransaction> BeginTransactionAsync(CancellationToken cancellationToken = default) =>
        BeginTransactionAsync(IsolationLevel.Unspecified, cancellationToken);

    /// <summary>
    /// Begins a transaction: the context rents a connection and keeps it until the transaction ends, and every save and
    /// find runs in it. Saves inside it never commit or roll it back. The <c>BEGIN</c> travels with the next command.
    /// </summary>
    /// <param name="isolationLevel">The isolation level; <see cref="IsolationLevel.Unspecified"/> takes the server's default.</param>
    /// <param name="cancellationToken">Cancels renting the connection.</param>
    /// <exception cref="InvalidOperationException">
    /// A transaction is already open on this context, or the context retries failures and this call is outside the delegate
    /// of <see cref="CreateExecutionStrategy"/>'s <c>ExecuteAsync</c>.
    /// </exception>
    /// <exception cref="NotSupportedException">The database does not support <paramref name="isolationLevel"/>.</exception>
    /// <exception cref="ObjectDisposedException">The context is disposed.</exception>
    public async Task<IDbContextTransaction> BeginTransactionAsync(
        IsolationLevel isolationLevel,
        CancellationToken cancellationToken = default
    )
    {
        context.ThrowIfDisposed();
        if (context.ExecutionStrategy is RetryingExecutionStrategy && !ExecutionAttempt.IsInside)
        {
            throw new InvalidOperationException(
                "The context retries transient failures (EnableRetryOnFailure), and a transaction cannot be retried one "
                    + "statement at a time: begin it inside the delegate of Database.CreateExecutionStrategy().ExecuteAsync, "
                    + "which runs the whole delegate again after a transient failure."
            );
        }
        ConcurrencyDetector.Scope scope = context.StateManager.EnterAsyncOperation(nameof(BeginTransactionAsync));
        try
        {
            return await context.Connection.BeginTransactionAsync(isolationLevel, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            scope.Dispose();
            await context.LeaveAsync().ConfigureAwait(false);
        }
    }

    private IQueryable<T> Raw<
        [DynamicallyAccessedMembers(
            DynamicallyAccessedMemberTypes.PublicProperties | DynamicallyAccessedMemberTypes.PublicParameterlessConstructor
        )]
            T
    >(string format, object?[] arguments) =>
        context.QueryProvider.CreateQuery<T>(RawQueryRootExpression.Create<T>(format, arguments, RawOrigin.SqlQuery, context));
}
