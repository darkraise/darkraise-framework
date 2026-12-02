using System.Data;
using System.Diagnostics.CodeAnalysis;
using Darkraise.Data.ChangeTracking;
using Darkraise.Data.Drivers;
using Darkraise.Data.Metadata;

namespace Darkraise.Data;

/// <summary>Runs a save: its round trips, the read-back of each statement, then the apply phase after the commit.</summary>
[Experimental("DRDATA001")]
internal static class SaveExecutor
{
    private const int BatchStatements = 1000;
    private const long BatchBytes = 8L * 1024 * 1024;

    public static async Task<int> SaveAsync(DbContext context, CancellationToken cancellationToken)
    {
        StateManager manager = context.StateManager;
        manager.DetectChanges();
        manager.PrepareAddedKeys();
        IReadOnlyList<InternalEntry> pending = manager.Pending();
        if (pending.Count == 0)
            return 0;

        List<SaveCommand> commands = SaveCommandBuilder.Build(context, pending);
        var readBack = new ScalarValue[]?[commands.Count];
        long written = 0;
        if (commands.Count > 0)
        {
            DatabaseConnection connection = await context.Connection.RentAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                written =
                    commands.Count == 1
                        ? await RunAloneAsync(connection, commands[0], readBack, cancellationToken).ConfigureAwait(false)
                        : await RunInTransactionAsync(connection, commands, readBack, cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                await context.Connection.ReturnAsync().ConfigureAwait(false);
            }
        }

        // Read-back values reach the entities only now, after the commit (decision 8).
        for (int i = 0; i < commands.Count; i++)
        {
            if (readBack[i] is not { } values)
                continue;
            SaveCommand command = commands[i];
            for (int j = 0; j < values.Length; j++)
                command.Tracker.Set(command.Entry, command.Returning[j], values[j]);
        }
        foreach (InternalEntry entry in pending)
            manager.AcceptSaved(entry);
        return checked((int)written);
    }

    // One statement is atomic on its own: no BEGIN. Its answer is read to ReadyForQuery before anything is decided,
    // because the implicit transaction commits at the command's Sync.
    private static async Task<long> RunAloneAsync(
        DatabaseConnection connection,
        SaveCommand command,
        ScalarValue[]?[] readBack,
        CancellationToken cancellationToken
    )
    {
        DatabaseCommand databaseCommand = connection.CreateCommand(command.Sql);
        command.WriteParameters(databaseCommand.Parameters);
        RowReader reader = await databaseCommand.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        await using (reader.ConfigureAwait(false))
        {
            long count = await ReadResultAsync(reader, command, readBack, 0, cancellationToken).ConfigureAwait(false);
            while (await reader.NextResultAsync(cancellationToken).ConfigureAwait(false)) { }
            return count;
        }
    }

    private static async Task<long> RunInTransactionAsync(
        DatabaseConnection connection,
        List<SaveCommand> commands,
        ScalarValue[]?[] readBack,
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
                long written = 0;
                int start = 0;
                while (start < commands.Count)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    int end = BatchEnd(commands, start);
                    written += await RunBatchAsync(connection, commands, start, end, readBack, cancellationToken)
                        .ConfigureAwait(false);
                    start = end;
                }
                cancellationToken.ThrowIfCancellationRequested();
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

    // A batch closes at 1,000 statements or at the 8 MiB estimate; a single statement over the estimate goes alone.
    private static int BatchEnd(List<SaveCommand> commands, int start)
    {
        long bytes = commands[start].EstimatedBytes;
        int end = start + 1;
        while (end < commands.Count && end - start < BatchStatements && bytes + commands[end].EstimatedBytes <= BatchBytes)
        {
            bytes += commands[end].EstimatedBytes;
            end++;
        }
        return end;
    }

    private static async Task<long> RunBatchAsync(
        DatabaseConnection connection,
        List<SaveCommand> commands,
        int start,
        int end,
        ScalarValue[]?[] readBack,
        CancellationToken cancellationToken
    )
    {
        DatabaseBatch batch = connection.CreateBatch();
        for (int i = start; i < end; i++)
            commands[i].WriteParameters(batch.Add(commands[i].Sql));
        RowReader reader = await batch.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        await using (reader.ConfigureAwait(false))
        {
            long written = 0;
            for (int i = start; i < end; i++)
            {
                if (i > start && !await reader.NextResultAsync(cancellationToken).ConfigureAwait(false))
                    throw new DatabaseProtocolException($"The batch answered {i - start} of its {end - start} statements.");
                written += await ReadResultAsync(reader, commands[i], readBack, i, cancellationToken).ConfigureAwait(false);
            }
            while (await reader.NextResultAsync(cancellationToken).ConfigureAwait(false)) { }
            return written;
        }
    }

    // Reads one statement's result to its end: its RETURNING row buffered per entry, then its row count.
    private static async Task<long> ReadResultAsync(
        RowReader reader,
        SaveCommand command,
        ScalarValue[]?[] readBack,
        int index,
        CancellationToken cancellationToken
    )
    {
        if (command.ReturningCount > 0 && await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            var values = new ScalarValue[command.ReturningCount];
            for (int j = 0; j < values.Length; j++)
                values[j] = command.Tracker.Read(command.Returning[j], reader, j);
            readBack[index] = values;
        }
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false)) { }
        return Math.Max(0, reader.RecordsAffected);
    }

    // The original failure is the one thrown; a failing ROLLBACK cannot add anything the caller can act on.
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Clean-up after a failure.")]
    private static async Task RollBackQuietlyAsync(DatabaseTransaction transaction)
    {
        try
        {
            await transaction.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception) { }
    }
}
