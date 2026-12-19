using System.Data;
using System.Diagnostics.CodeAnalysis;
using Darkraise.Data.ChangeTracking;
using Darkraise.Data.Drivers;
using Darkraise.Data.Metadata;
using Darkraise.Data.Sql;

namespace Darkraise.Data;

/// <summary>Runs a save: its round trips, the checks of each statement, then the apply phase after the commit.</summary>
[Experimental("DRDATA001")]
internal static class SaveExecutor
{
    private const int BatchStatements = 1000;
    private const long BatchBytes = 8L * 1024 * 1024;

    public static async Task<int> SaveAsync(DbContext context, CancellationToken cancellationToken)
    {
        try
        {
            return await SaveCoreAsync(context, cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateException error) when (context.Connection.Log is { } log)
        {
            log.SaveFailed(error, OutcomeOf(error));
            throw;
        }
    }

    private static string OutcomeOf(DbUpdateException error) =>
        error.OutcomeUnknown
            ? "outcome unknown"
            : error.Outcome switch
            {
                SaveFailureOutcome.AppliedInTransaction => "applied in the open transaction",
                SaveFailureOutcome.Committed => "committed",
                _ => "rolled back",
            };

    private static async Task<int> SaveCoreAsync(DbContext context, CancellationToken cancellationToken)
    {
        context.Connection.Transaction?.ThrowIfFailed();
        StateManager manager = context.StateManager;
        manager.DetectChanges();
        IReadOnlyList<InternalEntry> pending = manager.Pending();
        // Every refusal that can be judged before the orphans are deleted comes first: a deletion is not taken back.
        List<InternalEntry> orphans = manager.Deletes.CheckBeforeSave(pending);
        if (orphans.Count > 0)
            cancellationToken.ThrowIfCancellationRequested();
        manager.PrepareAddedKeys(orphans.Count > 0 ? [.. orphans] : null);
        if (orphans.Count > 0)
        {
            manager.Deletes.DeleteOrphans(orphans);
            pending = manager.Pending();
        }
        if (pending.Count == 0)
            return 0;

        List<SaveCommand> commands = SaveCommandBuilder.Build(context, pending);
        // PostgreSQL chains the commands connected by read-back values into one statement each; the rest, and every save
        // with chaining off, takes the provider-neutral path: a round trip per dependency level (spec §3.5).
        List<SaveChain> chains =
            context.Options.ChainedSaves && context.Options.Provider!.Dialect is { SupportsChainedSaves: true } dialect
                ? SaveChain.Build(commands, dialect, ChainLimits.Default)
                : [];
        List<int> ends = SaveLevels.Split(commands, BatchStatements, BatchBytes, chains);
        var chainAt = new SaveChain?[commands.Count];
        foreach (SaveChain chain in chains)
            chainAt[chain.Start] = chain;
        var readBack = new ScalarValue[]?[commands.Count];
        var progress = new Progress();
        long written = 0;
        ContextTransaction? user = context.Connection.Transaction;
        // A statement read back by a select of its own, in its text or beside it, runs with it in a transaction, so a failed
        // select undoes it.
        bool alone =
            commands is [{ ReadBackSql: null } lone]
            && !context.Options.Provider!.Dialect.ReadsPastTriggers(lone.Entry.EntityType.HasTriggers, lone.ReturningCount);
        if (commands.Count > 0)
        {
            try
            {
                DatabaseConnection connection = await context
                    .Connection.RentAsync(nameof(DbContext.SaveChangesAsync), cancellationToken)
                    .ConfigureAwait(false);
                progress.Phase =
                    user is not null ? SavePhase.UserTransaction
                    : alone ? SavePhase.LoneStatementWritten
                    : SavePhase.BeforeCommit;
                try
                {
                    // Inside a user transaction the save never begins, commits or rolls back; one statement is a batch.
                    written =
                        user is not null
                            ? await RunInSavepointAsync(
                                    manager,
                                    connection,
                                    user,
                                    context.Options.Provider!.Dialect,
                                    commands,
                                    ends,
                                    chainAt,
                                    readBack,
                                    progress,
                                    cancellationToken
                                )
                                .ConfigureAwait(false)
                        : alone
                            ? await RunAloneAsync(
                                    manager,
                                    connection,
                                    context.Options.Provider!.Dialect,
                                    commands[0],
                                    readBack,
                                    cancellationToken
                                )
                                .ConfigureAwait(false)
                        : await RunInTransactionAsync(
                                manager,
                                connection,
                                context.Options.Provider!.Dialect,
                                commands,
                                ends,
                                chainAt,
                                readBack,
                                progress,
                                cancellationToken
                            )
                            .ConfigureAwait(false);
                }
                finally
                {
                    await context.Connection.ReturnAsync().ConfigureAwait(false);
                }
            }
            catch (DatabaseException error) when (error is not DbUpdateException)
            {
                // A COMMIT that failed without an answer may have committed; one the server answered did not.
                SavePhase phase =
                    progress.Phase == SavePhase.CommitAnswered && error.OutcomeUnknown ? SavePhase.CommitWritten : progress.Phase;
                context.Connection.Log?.FailedOnce(error);
                throw Failure(
                    manager,
                    context.Options.Provider!.Dialect,
                    error,
                    EntriesOf(error, commands, chainAt, progress),
                    SaveOutcome.Classify(phase, error),
                    transactionLost: user?.Transaction.IsLost == true
                );
            }
        }

        // Read-back values reach the entities only now, after the commit (decision 8). A setter that throws fails its
        // entry alone: the phase finishes for every other entry, so none is left to be written twice (spec §3.6).
        // A bumped counter's value is computed from the values the commands sent, so every one is taken before any reaches
        // the tracker.
        var bumps = new (int Property, ScalarValue Value)?[commands.Count];
        for (int i = 0; i < commands.Count; i++)
            bumps[i] = commands[i].Bump(readBack);
        List<(InternalEntry Entry, Exception Error)>? failed = null;
        for (int i = 0; i < commands.Count; i++)
        {
            if (readBack[i] is null && bumps[i] is null)
                continue;
            SaveCommand command = commands[i];
            if (!TryApply(command, readBack[i] ?? [], bumps[i], out Exception? error))
                (failed ??= []).Add((command.Entry, error));
        }
        HashSet<InternalEntry>? detached = failed is null ? null : [.. failed.Select(f => f.Entry)];
        foreach (InternalEntry entry in pending)
        {
            if (detached?.Contains(entry) == true)
                manager.Detach(entry);
            else
                manager.AcceptSaved(entry);
        }
        if (failed is not null)
            throw ApplyFailure(manager, failed, inUserTransaction: user is not null);
        return checked((int)written);
    }

    [SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "An entity's setter may throw anything; the save has committed and must finish its phase."
    )]
    private static bool TryApply(
        SaveCommand command,
        ScalarValue[] values,
        (int Property, ScalarValue Value)? bump,
        [NotNullWhen(false)] out Exception? error
    )
    {
        try
        {
            for (int j = 0; j < values.Length; j++)
                command.Tracker.Set(command.Entry, command.Returning[j], values[j]);
            if (bump is (int property, ScalarValue value))
                command.Tracker.Set(command.Entry, property, value);
            error = null;
            return true;
        }
        catch (Exception exception)
        {
            error = exception;
            return false;
        }
    }

    // The setters' messages are the entity's own and may carry the value, so none is quoted.
    // Inside a user transaction the savepoint stays: the statements are applied in the transaction, which the caller ends.
    private static DbUpdateException ApplyFailure(
        StateManager manager,
        List<(InternalEntry Entry, Exception Error)> failed,
        bool inUserTransaction
    )
    {
        string types = string.Join(", ", failed.Select(f => f.Entry.EntityType.DisplayName).Distinct());
        return new DbUpdateException(
            (
                inUserTransaction
                    ? "The statements ran and were applied in the open transaction, which the caller commits or rolls back"
                    : "The statements ran and the save committed"
            )
                + $", but setting the values read back threw for {Count(failed.Count)} ({types}), so they were detached: "
                + "their entities hold values the context cannot vouch for. Every other entry was saved."
                + manager.KeysOf(failed.Select(f => f.Entry)),
            [.. failed.Select(f => f.Entry.ToEntityEntry())],
            false,
            false,
            failed.Count == 1 ? failed[0].Error : new AggregateException(failed.Select(f => f.Error))
        )
        {
            Outcome = inUserTransaction ? SaveFailureOutcome.AppliedInTransaction : SaveFailureOutcome.Committed,
        };
    }

    /// <summary>A failure of one entry found before or while its statement ran; nothing of the save is applied.</summary>
    internal static DbUpdateException EntryFailure(StateManager manager, string message, InternalEntry entry, Exception inner) =>
        new($"{message}: {inner.Message}{manager.KeysOf([entry])}", [entry.ToEntityEntry()], false, false, inner);

    // One statement is atomic on its own: no BEGIN. Its answer is read to ReadyForQuery before anything is decided,
    // because the implicit transaction commits at the command's Sync. A check that fails once the statement wrote a
    // row is a failure after the commit (spec §3.6): the entry is detached so a retry cannot write it twice.
    private static async Task<long> RunAloneAsync(
        StateManager manager,
        DatabaseConnection connection,
        SqlDialect dialect,
        SaveCommand command,
        ScalarValue[]?[] readBack,
        CancellationToken cancellationToken
    )
    {
        DatabaseCommand databaseCommand = connection.CreateCommand(command.Sql);
        command.WriteParameters(databaseCommand.Parameters, readBack);
        RowReader reader = await databaseCommand.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        await using (reader.ConfigureAwait(false))
        {
            DbUpdateException? failure = null;
            var reads = new LoneReads(reader, cancellationToken);
            long? own = dialect.RowCountStatement is null ? null : 0;
            long count;
            try
            {
                if (own is not null && command.ReturningCount == 0 && await reads.ReadAsync().ConfigureAwait(false))
                    own = reader.GetInt64(0);
                if (command.ReturningCount > 0 && !command.KeyFromInsertId && await reads.ReadAsync().ConfigureAwait(false))
                {
                    own++;
                    try
                    {
                        readBack[0] = ReadBack(manager, reader, command);
                    }
                    catch (DbUpdateException error)
                    {
                        failure = error;
                    }
                }
                while (await reads.ReadAsync().ConfigureAwait(false))
                    own += command.ReturningCount > 0 ? 1 : 0;
                count = own ?? reader.RecordsAffected;
                if (command.KeyFromInsertId && count == 1)
                {
                    try
                    {
                        readBack[0] = InsertedKey(manager, reader, command);
                    }
                    catch (DbUpdateException error)
                    {
                        failure = error;
                    }
                }
                while (await reads.NextResultAsync().ConfigureAwait(false)) { }
            }
            catch (DatabaseException error) when (reads.Held)
            {
                throw new OperationCanceledException(
                    "The save was cancelled, and the answer read after the cancel was a failure; the inner exception says "
                        + "whether the statement may have run.",
                    error,
                    cancellationToken
                );
            }

            if (count <= 0)
                throw ConcurrencyFailure(manager, command, count, readBack);
            if (count != 1)
                failure ??= ConcurrencyFailure(manager, command, count, readBack, committed: true);
            if (failure is null)
                return count;
            manager.Detach(command.Entry);
            throw failure is DbUpdateConcurrencyException
                ? failure
                : new DbUpdateException(
                    "The statement ran and the save committed, but a check of what it read back failed, so the entry was "
                        + $"detached: its entity no longer matches what the context knows of its row. {failure.Message}",
                    failure.Entries,
                    false,
                    false,
                    failure.InnerException
                )
                {
                    Outcome = SaveFailureOutcome.Committed,
                };
        }
    }

    private static async Task<long> RunInTransactionAsync(
        StateManager manager,
        DatabaseConnection connection,
        SqlDialect dialect,
        List<SaveCommand> commands,
        IReadOnlyList<int> ends,
        SaveChain?[] chainAt,
        ScalarValue[]?[] readBack,
        Progress progress,
        CancellationToken cancellationToken
    )
    {
        DatabaseTransaction transaction = await connection
            .BeginTransactionAsync(IsolationLevel.Unspecified, cancellationToken)
            .ConfigureAwait(false);
        await using (transaction.ConfigureAwait(false))
        {
            try
            {
                long written = await RunBatchesAsync(
                        manager,
                        connection,
                        dialect,
                        commands,
                        ends,
                        chainAt,
                        readBack,
                        progress,
                        cancellationToken
                    )
                    .ConfigureAwait(false);
                cancellationToken.ThrowIfCancellationRequested();
                progress.Phase = SavePhase.CommitAnswered;
                await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
                return written;
            }
            catch
            {
                await RollBackQuietlyAsync(transaction).ConfigureAwait(false);
                throw;
            }
        }
    }

    // Inside a user transaction a save runs under a savepoint of its own (spec §3.6). Any failure rolls back to it, naming
    // only this save's savepoint, so the transaction holds nothing of the failed save and stays usable; when that rollback
    // fails too, the transaction is marked failed. Its RELEASE is left pending for the next command either way.
    private static async Task<long> RunInSavepointAsync(
        StateManager manager,
        DatabaseConnection connection,
        ContextTransaction user,
        SqlDialect dialect,
        List<SaveCommand> commands,
        IReadOnlyList<int> ends,
        SaveChain?[] chainAt,
        ScalarValue[]?[] readBack,
        Progress progress,
        CancellationToken cancellationToken
    )
    {
        string savepoint = user.NextSavepoint();
        progress.Prefix = user.PendingRelease is null ? 1 : 2;
        try
        {
            long written = await RunBatchesAsync(
                    manager,
                    connection,
                    dialect,
                    commands,
                    ends,
                    chainAt,
                    readBack,
                    progress,
                    cancellationToken,
                    dialect.CreateSavepoint(savepoint)
                )
                .ConfigureAwait(false);
            user.LeaveRelease(savepoint);
            user.RecordAcceptedSave();
            return written;
        }
        catch (Exception cause)
        {
            if (progress.SavepointSent)
                await RollBackToSavepointAsync(connection, user, dialect, savepoint, cause).ConfigureAwait(false);
            throw;
        }
    }

    [SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "Clean-up after a failure; a failed rollback marks the transaction failed instead."
    )]
    internal static async Task RollBackToSavepointAsync(
        DatabaseConnection connection,
        ContextTransaction user,
        SqlDialect dialect,
        string savepoint,
        Exception cause
    )
    {
        // A transaction the server ended under the statement (MySQL's deadlock) holds no savepoint any more, and its driver
        // refuses every command until the caller's rollback: nothing is sent, and that refusal is what the next command meets.
        if (user.Transaction.IsLost)
        {
            user.PendingRelease = null;
            return;
        }
        try
        {
            await connection
                .CreateCommand(dialect.RollbackToSavepoint(savepoint))
                .ExecuteAsync(CancellationToken.None)
                .ConfigureAwait(false);
            user.LeaveRelease(savepoint);
        }
        catch (Exception rollback)
        {
            user.FailedRollback = rollback;
            user.FailedCause = cause;
        }
    }

    private static async Task<long> RunBatchesAsync(
        StateManager manager,
        DatabaseConnection connection,
        SqlDialect dialect,
        List<SaveCommand> commands,
        IReadOnlyList<int> ends,
        SaveChain?[] chainAt,
        ScalarValue[]?[] readBack,
        Progress progress,
        CancellationToken cancellationToken,
        string? takeSavepoint = null
    )
    {
        long written = 0;
        int start = 0;
        foreach (int end in ends)
        {
            cancellationToken.ThrowIfCancellationRequested();
            progress.Batch(start, end);
            written += await RunBatchAsync(
                    manager,
                    connection,
                    dialect,
                    commands,
                    chainAt,
                    start,
                    end,
                    readBack,
                    start == 0 ? takeSavepoint : null,
                    progress,
                    cancellationToken
                )
                .ConfigureAwait(false);
            progress.Outside();
            start = end;
        }
        return written;
    }

    private static async Task<long> RunBatchAsync(
        StateManager manager,
        DatabaseConnection connection,
        SqlDialect dialect,
        List<SaveCommand> commands,
        SaveChain?[] chainAt,
        int start,
        int end,
        ScalarValue[]?[] readBack,
        string? takeSavepoint,
        Progress progress,
        CancellationToken cancellationToken
    )
    {
        DatabaseBatch batch = connection.CreateBatch();
        if (takeSavepoint is not null)
            batch.Add(takeSavepoint);
        int statements = 0;
        for (int i = start; i < end; i = chainAt[i]?.End ?? i + 1)
        {
            if (chainAt[i] is { } chain)
            {
                chain.WriteParameters(commands, batch.Add(chain.Sql), readBack);
                statements++;
                continue;
            }
            commands[i].WriteParameters(batch.Add(commands[i].Sql), readBack);
            if (commands[i].ReadBackSql is { } select)
                commands[i].WriteReadBackParameters(batch.Add(select), readBack);
            statements += commands[i].Statements;
        }
        if (takeSavepoint is not null)
        {
            // The driver writes nothing for a token cancelled before its write, so the savepoint exists only past this check.
            cancellationToken.ThrowIfCancellationRequested();
            progress.SavepointSent = true;
        }
        RowReader reader = await batch.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        await using (reader.ConfigureAwait(false))
        {
            if (takeSavepoint is not null)
            {
                while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false)) { }
                if (!await reader.NextResultAsync(cancellationToken).ConfigureAwait(false))
                    throw new DatabaseProtocolException("The batch answered its SAVEPOINT and none of its statements.");
            }
            long written = 0;
            int answered = 0;
            // Where each statement reads its own count, one that failed on the server answers 0 rows and the statements behind
            // it run on, so a check that fails is thrown only once the whole answer held no error of the server's but one
            // of a later statement: that one may only follow from the write the failed check found missing.
            bool ownCounts = dialect.RowCountStatement is not null;
            DbUpdateException? failure = null;
            int failedAt = 0;
            try
            {
                for (int i = start; i < end; i = chainAt[i]?.End ?? i + 1)
                {
                    if (i > start && !await reader.NextResultAsync(cancellationToken).ConfigureAwait(false))
                        throw new DatabaseProtocolException($"The batch answered {answered} of its {statements} statements.");
                    try
                    {
                        written += chainAt[i] is { } chain
                            ? await ReadChainAsync(manager, reader, commands, chain, readBack, cancellationToken)
                                .ConfigureAwait(false)
                            : await ReadResultAsync(manager, reader, commands[i], ownCounts, readBack, i, cancellationToken)
                                .ConfigureAwait(false);
                    }
                    catch (DbUpdateException error) when (ownCounts && failure is null)
                    {
                        failure = error;
                        failedAt = answered + (takeSavepoint is null ? 0 : 1);
                    }
                    catch (DbUpdateException) when (ownCounts) { }
                    answered += chainAt[i] is null ? commands[i].Statements : 1;
                }
                while (await reader.NextResultAsync(cancellationToken).ConfigureAwait(false)) { }
            }
            catch (DatabaseServerException error)
                when (failure is not null && !error.IsTransient && !error.OutcomeUnknown && error.StatementIndex > failedAt)
            {
                throw failure;
            }
            return failure is null ? written : throw failure;
        }
    }

    // Reads one statement's result to its end and checks it: its RETURNING row buffered per entry (each value fitting
    // its property, a read-back key free in the identity map), then a row count of exactly one; then the row of its
    // read-back select, checked as a RETURNING row is.
    private static async Task<long> ReadResultAsync(
        StateManager manager,
        RowReader reader,
        SaveCommand command,
        bool ownCount,
        ScalarValue[]?[] readBack,
        int index,
        CancellationToken cancellationToken
    )
    {
        // A statement that reads its own count answers it as a row; one that returns values is counted by its rows.
        long? own = ownCount ? 0 : null;
        if (ownCount && command.ReturningCount == 0 && await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            own = reader.GetInt64(0);
        if (
            command.ReturningCount > 0
            && !command.KeyFromInsertId
            && command.ReadBackSql is null
            && await reader.ReadAsync(cancellationToken).ConfigureAwait(false)
        )
        {
            own++;
            readBack[index] = ReadBack(manager, reader, command);
        }
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            own += command.ReturningCount > 0 ? 1 : 0;
        long count = own ?? reader.RecordsAffected;
        if (count != 1)
            throw ConcurrencyFailure(manager, command, count, readBack);
        if (command.KeyFromInsertId)
            readBack[index] = InsertedKey(manager, reader, command);
        if (command.ReadBackSql is null)
            return count;
        if (!await reader.NextResultAsync(cancellationToken).ConfigureAwait(false))
            throw new DatabaseProtocolException("The batch answered a statement and not the select that reads its values back.");
        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            RuntimeEntityType type = command.Entry.EntityType;
            throw EntryFailure(
                manager,
                $"The values generated for {type.DisplayName} were not read back",
                command.Entry,
                new InvalidOperationException(
                    $"The select that reads back the {type.DisplayName} row the statement wrote found no row: a trigger may "
                        + "have changed its key."
                )
            );
        }
        readBack[index] = ReadBack(manager, reader, command);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false)) { }
        return count;
    }

    // Reads a chain's one row: for each member in order its count, which must be one, then its read-back values, each
    // checked as a statement's are (spec §3.5, R1: every check before the COMMIT or the savepoint's release).
    private static async Task<long> ReadChainAsync(
        StateManager manager,
        RowReader reader,
        List<SaveCommand> commands,
        SaveChain chain,
        ScalarValue[]?[] readBack,
        CancellationToken cancellationToken
    )
    {
        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            throw new DatabaseProtocolException("The chained statement answered no row.");
        long written = 0;
        int ordinal = 0;
        for (int i = chain.Start; i < chain.End; i++)
        {
            SaveCommand command = commands[i];
            long count = reader.IsNull(ordinal) ? 0 : reader.GetInt64(ordinal);
            if (count != 1)
                throw ConcurrencyFailure(manager, command, count, readBack);
            if (command.ReturningCount > 0)
                readBack[i] = ReadBack(manager, reader, command, ordinal + 1);
            ordinal += 1 + command.ReturningCount;
            written += count;
        }
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false)) { }
        return written;
    }

    private static ScalarValue[] ReadBack(StateManager manager, RowReader reader, SaveCommand command, int first = 0)
    {
        RuntimeEntityType type = command.Entry.EntityType;
        var values = new ScalarValue[command.ReturningCount];
        for (int j = 0; j < values.Length; j++)
        {
            RuntimeProperty property = type.Properties[command.Returning[j]];
            try
            {
                values[j] = command.Tracker.Read(property.Index, reader, first + j);
                if (values[j].IsNull && !property.IsNullable)
                {
                    throw new InvalidOperationException(
                        $"{type.DisplayName}.{property.Name}: the column read back holds NULL, but the property is not nullable."
                    );
                }
            }
            catch (Exception exception)
                when (exception is (InvalidOperationException and not ObjectDisposedException) or InvalidCastException)
            {
                throw EntryFailure(
                    manager,
                    $"The value read back into {type.DisplayName}.{property.Name}{RefusedText(manager, reader, first + j, property)} "
                        + "does not fit it",
                    command.Entry,
                    exception
                );
            }

            if (property.Index == 0)
                ThrowIfKeyTaken(manager, command, values[j]);
        }
        return values;
    }

    // Without RETURNING the generated key is the one the insert's own answer reports, read once its result has ended.
    private static ScalarValue[] InsertedKey(StateManager manager, RowReader reader, SaveCommand command)
    {
        RuntimeEntityType type = command.Entry.EntityType;
        RuntimeProperty key = type.Properties[0];
        ScalarValue value;
        try
        {
            long id = reader.LastInsertId;
            if (id == 0)
            {
                throw new InvalidOperationException(
                    $"{type.DisplayName}.{key.Name}: the insert reported no generated key, so its column generates none."
                );
            }
            value = key.Kind switch
            {
                ScalarKind.Int16 => ScalarValue.From(checked((short)id)),
                ScalarKind.Int32 => ScalarValue.From(checked((int)id)),
                _ => ScalarValue.From(id),
            };
        }
        catch (Exception exception)
            when (exception
                    is (InvalidOperationException and not ObjectDisposedException)
                        or InvalidCastException
                        or OverflowException
            )
        {
            throw EntryFailure(
                manager,
                $"The key generated for {type.DisplayName}.{key.Name} does not fit it",
                command.Entry,
                exception
            );
        }
        ThrowIfKeyTaken(manager, command, value);
        return [value];
    }

    private static void ThrowIfKeyTaken(StateManager manager, SaveCommand command, in ScalarValue key)
    {
        RuntimeEntityType type = command.Entry.EntityType;
        if (type.RequiredKey.Properties.Count != 1 || !manager.IsKeyTaken(type, key, command.Entry))
            return;
        throw EntryFailure(
            manager,
            $"The key read back for {type.DisplayName} is taken",
            command.Entry,
            new InvalidOperationException(
                $"Another instance of {type.DisplayName} with the same key ({type.RequiredKey.Properties[0].Name}) is "
                    + "already tracked."
            )
        );
    }

    // The value a property refused, only with sensitive data logging on.
    [SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "A value that cannot be read again leaves the message without it."
    )]
    private static string RefusedText(StateManager manager, RowReader reader, int ordinal, RuntimeProperty property)
    {
        if (!manager.SensitiveDataLogging)
            return "";
        try
        {
            return $" ({ScalarValue.Read(reader, ordinal, property.Kind).ToInvariantText()})";
        }
        catch (Exception)
        {
            return "";
        }
    }

    private static DbUpdateConcurrencyException ConcurrencyFailure(
        StateManager manager,
        SaveCommand command,
        long count,
        ScalarValue[]?[] readBack,
        bool committed = false
    )
    {
        string verb = command.Kind switch
        {
            SaveKind.Insert => "INSERT",
            SaveKind.Update => "UPDATE",
            _ => "DELETE",
        };
        return new DbUpdateConcurrencyException(
            $"The {verb} of {command.Entry.EntityType.DisplayName} affected {Math.Max(0, count)} rows where 1 was expected: "
                + (
                    committed
                        ? "a trigger or rule changed what the statement wrote, and the save committed. The entry was "
                            + "detached: its entity no longer matches what the context knows of its rows."
                        : "the row was changed or deleted since it was read, or a trigger or rule stopped the write. Nothing "
                            + "of the save was written."
                )
                + manager.KeysOf([command.Entry])
                + TokensChecked(manager, command, readBack),
            [command.Entry.ToEntityEntry()],
            false,
            false,
            null
        )
        {
            Outcome = committed ? SaveFailureOutcome.Committed : SaveFailureOutcome.RolledBack,
        };
    }

    // Spec §3.5: an update or a delete names the tokens it checked; the values it sent follow only under sensitive data
    // logging: the original value, or what an earlier command for the row left (a value it set, or one it read back).
    private static string TokensChecked(StateManager manager, SaveCommand command, ScalarValue[]?[] readBack)
    {
        IReadOnlyList<RuntimeProperty> tokens = SaveCommandBuilder.Checked(command.Entry.EntityType);
        if (tokens.Count == 0 || command.Kind == SaveKind.Insert)
            return "";
        string text = $" Concurrency tokens checked: {string.Join(", ", tokens.Select(token => token.Name))}.";
        if (!manager.SensitiveDataLogging)
            return text;
        int first = command.Parameters.Count - tokens.Count;
        IEnumerable<string> sent = tokens.Select(
            (token, j) => $"{token.Name}({command.Sent(first + j, readBack).ToInvariantText()})"
        );
        return text + " Token values sent: " + string.Join(", ", sent) + ".";
    }

    // Spec §3.7: a statement's index, less the first batch's prefix (a pending RELEASE, the SAVEPOINT), maps to its entry,
    // or to every entry of a chain (spec §3.5), a read-back select to its statement's entry; a lone command to its one
    // entry; an index on the prefix, and anything else, to every entry.
    private static List<InternalEntry> EntriesOf(
        DatabaseException error,
        List<SaveCommand> commands,
        SaveChain?[] chainAt,
        Progress progress
    )
    {
        if (commands.Count == 1)
            return [commands[0].Entry];
        if (progress.InBatch && error is DatabaseServerException { StatementIndex: int index })
        {
            int statement = index - (progress.Start == 0 ? progress.Prefix : 0);
            for (int i = progress.Start; statement >= 0 && i < progress.End; i = chainAt[i]?.End ?? i + 1)
            {
                int sent = chainAt[i] is null ? commands[i].Statements : 1;
                if (statement < sent)
                    return [.. commands[i..(chainAt[i]?.End ?? i + 1)].Select(command => command.Entry)];
                statement -= sent;
            }
        }
        return [.. commands.Select(command => command.Entry)];
    }

    private static DbUpdateException Failure(
        StateManager manager,
        SqlDialect dialect,
        DatabaseException cause,
        List<InternalEntry> entries,
        (bool IsTransient, bool OutcomeUnknown) outcome,
        bool transactionLost
    )
    {
        string types = string.Join(", ", entries.Select(entry => entry.EntityType.DisplayName).Distinct());
        string? hint = cause is DatabaseServerException { ErrorNumber: int number } ? dialect.RefusedSaveHint(number) : null;
        return new DbUpdateException(
            (
                transactionLost
                    ? $"The save of {Count(entries.Count)} ({types}) failed and the transaction was rolled back with it, or can "
                        + "only be rolled back: nothing done in it can be committed, and it refuses every command until "
                        + $"RollbackAsync is called: {cause.Message}"
                : outcome.OutcomeUnknown
                    ? $"The save of {Count(entries.Count)} ({types}) failed, and whether it was written is unknown: {cause.Message}"
                : $"The save of {Count(entries.Count)} ({types}) failed and wrote nothing: {cause.Message}"
            )
                + (hint is null ? "" : " " + hint)
                + manager.KeysOf(entries),
            [.. entries.Select(entry => entry.ToEntityEntry())],
            outcome.IsTransient,
            outcome.OutcomeUnknown,
            cause
        );
    }

    private static string Count(int entries) => entries == 1 ? "1 entry" : $"{entries} entries";

    // The original failure is the one thrown; a failing ROLLBACK cannot add anything the caller can act on.
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Clean-up after a failure.")]
    internal static async Task RollBackQuietlyAsync(DatabaseTransaction transaction)
    {
        try
        {
            await transaction.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception) { }
    }

    // Once a lone statement is written, its answer decides the outcome (spec §3.7). A bare cancel at a read (no inner
    // DatabaseException: the driver read nothing) is held, and the answer is read on without the token, which the
    // driver's command timeout and cancellation timeout still bound.
    private sealed class LoneReads(RowReader reader, CancellationToken cancellationToken)
    {
        private CancellationToken token = cancellationToken;

        public bool Held { get; private set; }

        public async ValueTask<bool> ReadAsync()
        {
            while (true)
            {
                try
                {
                    return await reader.ReadAsync(token).ConfigureAwait(false);
                }
                catch (OperationCanceledException error) when (Hold(error)) { }
            }
        }

        public async ValueTask<bool> NextResultAsync()
        {
            while (true)
            {
                try
                {
                    return await reader.NextResultAsync(token).ConfigureAwait(false);
                }
                catch (OperationCanceledException error) when (Hold(error)) { }
            }
        }

        private bool Hold(OperationCanceledException error)
        {
            if (Held || error.InnerException is DatabaseException)
                return false;
            Held = true;
            token = CancellationToken.None;
            return true;
        }
    }

    // Where a transaction's save stands, so a failure maps to the statements of the batch in flight.
    private sealed class Progress
    {
        public SavePhase Phase { get; set; } = SavePhase.Renting;

        public bool InBatch { get; private set; }

        public int Start { get; private set; }

        public int End { get; private set; }

        // Statements the first batch sends ahead of the save's own: a pending RELEASE and the save's SAVEPOINT.
        public int Prefix { get; set; }

        public bool SavepointSent { get; set; }

        public void Batch(int start, int end)
        {
            InBatch = true;
            Start = start;
            End = end;
        }

        public void Outside() => InBatch = false;
    }
}
