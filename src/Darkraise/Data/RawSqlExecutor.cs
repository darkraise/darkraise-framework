using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using Darkraise.Data.ChangeTracking;
using Darkraise.Data.Drivers;
using Darkraise.Data.Query;
using Darkraise.Data.Sql;
using Darkraise.Logging;

namespace Darkraise.Data;

/// <summary>
/// Runs the text of <c>ExecuteSqlAsync</c> (spec §3.7): one extended-protocol command when it has holes, a simple-query
/// script when it has none. It is retried, classified and logged as a one-statement save, and inside a user transaction
/// it runs in the save savepoint, rolled back to on failure, so the transaction stays usable. A bulk statement runs
/// through <see cref="RunAsync"/> by the same rules.
/// </summary>
[Experimental("DRDATA001")]
internal sealed class RawSqlExecutor(DbContext context)
{
    private const string Operation = "ExecuteSqlAsync";

    private SqlDialect Dialect => context.Options.Provider!.Dialect;

    /// <summary>Runs <paramref name="format"/> with <paramref name="arguments"/> as its holes.</summary>
    /// <param name="format">The text; <c>{n}</c> is the hole of <paramref name="arguments"/>[n].</param>
    /// <param name="arguments">The holes' values, each sent as a parameter.</param>
    /// <param name="cancellationToken">Cancels the statement.</param>
    /// <returns>The rows affected, the sum of every statement's for a script, at most <see cref="int.MaxValue"/>.</returns>
    public async Task<int> ExecuteAsync(string format, object?[] arguments, CancellationToken cancellationToken)
    {
        RawStatement statement = Prepare(format, arguments);
        ConcurrencyDetector.Scope scope = context.StateManager.EnterAsyncOperation(Operation);
        try
        {
            Action<ParameterWriter>? write =
                statement.Plans.Length == 0 ? null : writer => WriteHoles(writer, statement, arguments);
            return await RunAsync(Operation, statement.Sql, write, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            scope.Dispose();
            await context.LeaveAsync().ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Runs one statement that writes, inside the detector scope its caller entered: through the retrying strategy
    /// outside a user transaction, in the save savepoint inside one, classified as a one-statement save.
    /// </summary>
    /// <param name="operation">The public method's name, for the refusals, the failure messages and the Warning.</param>
    /// <param name="sql">The statement's text.</param>
    /// <param name="write">Writes the statement's parameters; null for a script, sent as one simple query.</param>
    /// <param name="cancellationToken">Cancels the statement.</param>
    /// <param name="ownCount">
    /// Whether the statement answers one row holding its own count (<see cref="SqlDialect.RowCountStatement"/>).
    /// </param>
    /// <returns>The rows affected, at most <see cref="int.MaxValue"/>.</returns>
    internal async Task<int> RunAsync(
        string operation,
        string sql,
        Action<ParameterWriter>? write,
        CancellationToken cancellationToken,
        bool ownCount = false
    )
    {
        long count = context.OperationRetries is { } retrying
            ? await retrying
                .RetryOperationAsync(token => AttemptAsync(operation, sql, write, ownCount, token), cancellationToken)
                .ConfigureAwait(false)
            : await AttemptAsync(operation, sql, write, ownCount, cancellationToken).ConfigureAwait(false);
        if (count <= int.MaxValue)
            return (int)count;
        context.Options.Logger?.Warning(
            string.Create(
                CultureInfo.InvariantCulture,
                $"{operation} affected {count} rows, more than int.MaxValue; the result is int.MaxValue."
            )
        );
        return int.MaxValue;
    }

    // The text and the hole plans in placeholder order; every refusal is thrown here, before any rent.
    private RawStatement Prepare(string format, object?[] arguments)
    {
        RawSqlText text = RawSqlText.Parse(format, arguments.Length);
        var plans = new ParameterPlan[arguments.Length];
        var holes = new SqlParameter[arguments.Length];
        for (int i = 0; i < arguments.Length; i++)
        {
            Type type = arguments[i]?.GetType() ?? typeof(object);
            ParameterPlan plan = ParameterPlan.ForRawHole(i, type, $"Hole {i} of the SQL text");
            ParameterPlan.CheckRawHole(plan, context.Options.Provider!.Dialect);
            plan.Check(arguments, context.Options.SensitiveDataLogging);
            plans[i] = plan;
            holes[i] = new SqlParameter(plan.Key, plan.Kind, plan.StoreType, type == typeof(object));
        }
        GeneratedQuery generated = context.Options.Provider!.Dialect.GenerateRaw(new SqlRawSource(text.Segments, holes, "t0"));
        return new RawStatement(generated.Sql, [.. generated.Placeholders.Select(hole => plans[hole.Key.Slot])]);
    }

    // One attempt, classified as a one-statement save: Renting until the rent returns, then the statement's phase.
    private async Task<long> AttemptAsync(
        string operation,
        string sql,
        Action<ParameterWriter>? write,
        bool ownCount,
        CancellationToken cancellationToken
    )
    {
        context.Connection.Transaction?.ThrowIfFailed();
        ContextTransaction? user = context.Connection.Transaction;
        SavePhase phase = SavePhase.Renting;
        try
        {
            DatabaseConnection connection = await context
                .Connection.RentAsync(operation, cancellationToken)
                .ConfigureAwait(false);
            phase = user is null ? SavePhase.LoneStatementWritten : SavePhase.UserTransaction;
            try
            {
                return user is null
                    ? await SendAsync(connection, sql, write, ownCount, null, cancellationToken).ConfigureAwait(false)
                    : await RunInSavepointAsync(connection, user, sql, write, ownCount, cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                await context.Connection.ReturnAsync().ConfigureAwait(false);
            }
        }
        catch (DatabaseException error)
        {
            if (context.QueryProvider.Executor.Classify(error, operation, phase) is { } wrapped)
                throw wrapped;
            throw;
        }
    }

    // As a save inside a user transaction: its RELEASE is left pending for the next command.
    private async Task<long> RunInSavepointAsync(
        DatabaseConnection connection,
        ContextTransaction user,
        string sql,
        Action<ParameterWriter>? write,
        bool ownCount,
        CancellationToken cancellationToken
    )
    {
        string savepoint = user.NextSavepoint();
        var sent = new SavepointSent();
        try
        {
            long count = await SendAsync(connection, sql, write, ownCount, (savepoint, sent), cancellationToken)
                .ConfigureAwait(false);
            user.LeaveRelease(savepoint);
            user.RecordAcceptedSave();
            return count;
        }
        catch (Exception cause)
        {
            if (sent.Value)
                await SaveExecutor.RollBackToSavepointAsync(connection, user, Dialect, savepoint, cause).ConfigureAwait(false);
            throw;
        }
    }

    private async Task<long> SendAsync(
        DatabaseConnection connection,
        string sql,
        Action<ParameterWriter>? write,
        bool ownCount,
        (string Name, SavepointSent Sent)? savepoint,
        CancellationToken cancellationToken
    )
    {
        bool unseen = savepoint is null && !ownCount && Dialect.RawTextMayCommitInParts(sql);
        if (write is null)
        {
            string script =
                savepoint is { } open && Dialect.SavepointLeadsScript ? $"{Dialect.CreateSavepoint(open.Name)};\n{sql}" : sql;
            MarkSent(savepoint, cancellationToken);
            if (savepoint is { } alone && !Dialect.SavepointLeadsScript)
            {
                await connection
                    .CreateCommand(Dialect.CreateSavepoint(alone.Name))
                    .ExecuteAsync(cancellationToken)
                    .ConfigureAwait(false);
            }
            return await connection.ExecuteScriptAsync(script, unseen, cancellationToken).ConfigureAwait(false);
        }
        if (savepoint is null && !ownCount && Dialect.RawTextRunsInDriverTransaction)
        {
            DatabaseBatch alone = connection.CreateBatch();
            alone.MakeAtomic();
            write(alone.Add(sql));
            return await alone.ExecuteAsync(cancellationToken).ConfigureAwait(false);
        }
        if (savepoint is not { } named)
        {
            DatabaseCommand command = connection.CreateCommand(sql);
            if (unseen)
                command.MayCommitUnseen();
            write(command.Parameters);
            return ownCount
                ? await CountedAsync(
                        await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false),
                        0,
                        cancellationToken
                    )
                    .ConfigureAwait(false)
                : await command.ExecuteAsync(cancellationToken).ConfigureAwait(false);
        }
        DatabaseBatch batch = connection.CreateBatch();
        batch.Add(Dialect.CreateSavepoint(named.Name));
        write(batch.Add(sql));
        MarkSent(savepoint, cancellationToken);
        return ownCount
            ? await CountedAsync(await batch.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false), 1, cancellationToken)
                .ConfigureAwait(false)
            : await batch.ExecuteAsync(cancellationToken).ConfigureAwait(false);
    }

    // The one row of the result at index `result`, read with the rest of the answer before it is returned: a statement the
    // server refused answers a count too, and its error comes at the answer's end.
    private static async Task<long> CountedAsync(RowReader reader, int result, CancellationToken cancellationToken)
    {
        await using (reader.ConfigureAwait(false))
        {
            long? count = null;
            int at = 0;
            do
            {
                while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                {
                    if (at == result)
                        count ??= reader.GetInt64(0);
                }
                at++;
            } while (await reader.NextResultAsync(cancellationToken).ConfigureAwait(false));
            return count ?? throw new DatabaseProtocolException("The statement answered no row holding its count.");
        }
    }

    // The driver writes nothing for a token cancelled before its write, so the savepoint exists only past this check.
    private static void MarkSent((string Name, SavepointSent Sent)? savepoint, CancellationToken cancellationToken)
    {
        if (savepoint is not { } open)
            return;
        cancellationToken.ThrowIfCancellationRequested();
        open.Sent.Value = true;
    }

    private void WriteHoles(ParameterWriter writer, RawStatement statement, object?[] arguments)
    {
        foreach (ParameterPlan plan in statement.Plans)
            plan.Write(writer, arguments, context.Options.SensitiveDataLogging);
    }

    private sealed record RawStatement(string Sql, ParameterPlan[] Plans);

    private sealed class SavepointSent
    {
        public bool Value { get; set; }
    }
}
