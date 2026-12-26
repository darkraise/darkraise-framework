using System.Diagnostics.CodeAnalysis;
using System.Linq.Expressions;
using Darkraise.Data.ChangeTracking;
using Darkraise.Data.Query;

namespace Darkraise.Data;

/// <summary>
/// Runs <c>ExecuteUpdateAsync</c> and <c>ExecuteDeleteAsync</c> (spec §3.3). The statement's text is found or translated
/// as a query's is, by <see cref="QueryExecutor"/>'s preparation, and sent as <c>ExecuteSqlAsync</c>'s is, by
/// <see cref="RawSqlExecutor.RunAsync"/>: retried outside a user transaction, in the save savepoint inside one. The tracker
/// is neither read nor changed.
/// </summary>
[Experimental("DRDATA001")]
internal sealed class BulkExecutor(DbContext context)
{
    private readonly RawSqlExecutor statements = new(context);

    /// <summary>Runs the bulk statement of <paramref name="tree"/>.</summary>
    /// <param name="tree">The source's expression, wrapped in the setters' markers for an update.</param>
    /// <param name="terminal"><see cref="TerminalOperator.ExecuteUpdate"/> or <see cref="TerminalOperator.ExecuteDelete"/>.</param>
    /// <param name="operation">The public method's name.</param>
    /// <param name="cancellationToken">Cancels the statement.</param>
    /// <returns>The rows affected, at most <see cref="int.MaxValue"/>.</returns>
    public async Task<int> ExecuteAsync(
        Expression tree,
        TerminalOperator terminal,
        string operation,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(tree);
        ConcurrencyDetector.Scope scope = context.StateManager.EnterAsyncOperation(operation);
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            QueryExecutor queries = context.QueryProvider.Executor;
            QueryText text = queries.Prepare(tree, terminal, queries.TranslateBulk, out object?[] slots);
            return await statements
                .RunAsync(
                    operation,
                    text.Sql,
                    writer =>
                    {
                        foreach (ParameterPlan plan in text.Parameters)
                            plan.Write(writer, slots, context.Options.SensitiveDataLogging);
                    },
                    cancellationToken,
                    ownCount: context.Options.Provider!.Dialect.RowCountStatement is not null
                )
                .ConfigureAwait(false);
        }
        finally
        {
            scope.Dispose();
            await context.LeaveAsync().ConfigureAwait(false);
        }
    }
}
