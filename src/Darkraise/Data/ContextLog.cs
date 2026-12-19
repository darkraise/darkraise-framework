using System.Data;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text;
using Darkraise.Data.Drivers;
using Darkraise.Logging;

namespace Darkraise.Data;

/// <summary>
/// The command log of one context (spec §3.10, C12): every command, batch, <c>BEGIN</c>, <c>COMMIT</c> and <c>ROLLBACK</c>
/// it executes at Information, a failed one at Error, a failed save and each retry at Warning. Parameter values and the
/// server's message text appear only with sensitive data logging on.
/// </summary>
[Experimental("DRDATA001")]
internal sealed class ContextLog(ISimpleLogger logger, bool sensitive)
{
    private const int MaxSqlChars = 4096;
    private const int MaxValueChars = 256;

    // One operation at a time per context (the detector): the round trip in flight, so a failure read after it was
    // answered is logged against it, and once.
    private string? lastText;
    private long lastStart;
    private Exception? lastLogged;

    public bool Sensitive => sensitive;

    public DatabaseConnection Wrap(DatabaseConnection connection) => new LoggingConnection(this, connection);

    /// <summary>Starts an operation: a failure before its first round trip is not logged against an earlier one.</summary>
    public void BeginOperation()
    {
        lastText = null;
        lastLogged = null;
    }

    public void Executed(long start, string text)
    {
        lastText = text;
        lastStart = start;
        logger.Information($"Executed ({Elapsed(start)} ms): {text}");
    }

    public void Failed(long start, string text, Exception error)
    {
        lastLogged = error;
        var line = new StringBuilder($"Failed ({Elapsed(start)} ms) {error.GetType().Name} ");
        if (error is DatabaseServerException server)
        {
            LogText.Append(line, server.SqlState, 16);
            line.Append(": ").Append(text);
            AppendPart(line, "constraint", server.ConstraintName);
            AppendPart(line, "table", server.TableName);
            AppendPart(line, "column", server.ColumnName);
            if (sensitive)
                AppendPart(line, "message", server.MessageText);
        }
        else
        {
            line.Append("-: ").Append(text);
        }
        logger.Error(line.ToString(), error);
    }

    /// <summary>Logs <paramref name="error"/> against the last round trip unless it was logged when the trip failed.</summary>
    public void FailedOnce(DatabaseException error)
    {
        if (ReferenceEquals(error, lastLogged) || lastText is null)
            return;
        Failed(lastStart, lastText, error);
    }

    public void SaveFailed(DbUpdateException error, string outcome)
    {
        string types = string.Join(", ", error.Entries.Select(entry => entry.Entity.GetType().Name).Distinct());
        logger.Warning(
            $"Save of {error.Entries.Count} entries ({types}) failed: {outcome}; IsTransient={error.IsTransient}, "
                + $"OutcomeUnknown={error.OutcomeUnknown}"
        );
    }

    public void Retry(int retry, int max, TimeSpan delay, DatabaseException error)
    {
        DatabaseException cause = error is DbUpdateException { InnerException: DatabaseException inner } ? inner : error;
        string state = cause is DatabaseServerException server ? server.SqlState : "-";
        logger.Warning(
            $"Retry {retry} of {max} in {(long)delay.TotalMilliseconds} ms after {cause.GetType().Name} {state}",
            error
        );
    }

    public void Warning(string message, Exception error) => logger.Warning(message, error);

    private static string Elapsed(long start) =>
        Stopwatch.GetElapsedTime(start).TotalMilliseconds.ToString("0", CultureInfo.InvariantCulture);

    private static void AppendPart(StringBuilder line, string name, string? value)
    {
        if (value is null)
            return;
        line.Append(' ').Append(name).Append('=');
        LogText.Append(line, value, MaxValueChars);
    }

    // The text of one statement: its SQL and the bracket of its parameters, values only when sensitive.
    private string Statement(string sql, RecordingWriter? parameters)
    {
        var line = new StringBuilder();
        LogText.Append(line, sql, MaxSqlChars);
        if (parameters is { Values.Count: > 0 } recorded)
        {
            line.Append(" [Parameters: ");
            for (int i = 0; i < recorded.Values.Count; i++)
            {
                if (i > 0)
                    line.Append(", ");
                if (sensitive)
                    line.Append('$').Append(i + 1).Append('=').Append(recorded.Values[i]);
                else
                    line.Append('?');
            }
            line.Append(']');
        }
        return line.ToString();
    }

    private async ValueTask<T> RunAsync<T>(LoggingConnection connection, Func<string> text, Func<ValueTask<T>> run)
    {
        long start = Stopwatch.GetTimestamp();
        T result;
        try
        {
            result = await run().ConfigureAwait(false);
        }
        catch (DatabaseException error)
        {
            // A pending BEGIN travelled with the failed round trip, so the ROLLBACK that follows is sent and logged.
            connection.BeginPending = false;
            Failed(start, text(), error);
            throw;
        }
        if (connection.BeginPending)
        {
            connection.BeginPending = false;
            Executed(start, "BEGIN");
        }
        Executed(start, text());
        return result;
    }

    private sealed class LoggingConnection(ContextLog log, DatabaseConnection inner) : DatabaseConnection
    {
        public bool BeginPending { get; set; }

        // A session the driver found broken: its disposal of a transaction then sends nothing.
        internal override bool IsBroken => inner.IsBroken;

        internal override DatabaseConnection? Inner => inner;

        public override DatabaseCommand CreateCommand(string sql)
        {
            DatabaseCommand command = inner.CreateCommand(sql);
            return new LoggingCommand(log, this, sql, command, new RecordingWriter(command.Parameters, log.Sensitive));
        }

        public override DatabaseBatch CreateBatch() => new LoggingBatch(log, this, inner.CreateBatch());

        // The driver sends BEGIN with the next command or batch, so it is logged when that one is answered.
        public override async ValueTask<DatabaseTransaction> BeginTransactionAsync(
            IsolationLevel isolationLevel,
            CancellationToken cancellationToken = default
        )
        {
            DatabaseTransaction transaction = await inner
                .BeginTransactionAsync(isolationLevel, cancellationToken)
                .ConfigureAwait(false);
            BeginPending = true;
            return new LoggingTransaction(log, this, transaction);
        }

        internal override ValueTask<long> ExecuteScriptAsync(
            string sql,
            bool mayCommitUnseen,
            CancellationToken cancellationToken
        ) =>
            log.RunAsync(
                this,
                () => log.Statement(sql, null),
                () => inner.ExecuteScriptAsync(sql, mayCommitUnseen, cancellationToken)
            );

        public override ValueTask DisposeAsync() => inner.DisposeAsync();
    }

    private sealed class LoggingCommand(
        ContextLog log,
        LoggingConnection connection,
        string sql,
        DatabaseCommand inner,
        RecordingWriter parameters
    ) : DatabaseCommand
    {
        public override ParameterWriter Parameters => parameters;

        internal override void MayCommitUnseen() => inner.MayCommitUnseen();

        public override ValueTask<long> ExecuteAsync(CancellationToken cancellationToken = default) =>
            log.RunAsync(connection, Text, () => inner.ExecuteAsync(cancellationToken));

        public override ValueTask<RowReader> ExecuteReaderAsync(CancellationToken cancellationToken = default) =>
            log.RunAsync(connection, Text, () => inner.ExecuteReaderAsync(cancellationToken));

        private string Text() => log.Statement(sql, parameters);
    }

    private sealed class LoggingBatch(ContextLog log, LoggingConnection connection, DatabaseBatch inner) : DatabaseBatch
    {
        private readonly List<(string Sql, RecordingWriter Parameters)> statements = [];

        public override ParameterWriter Add(string sql)
        {
            var parameters = new RecordingWriter(inner.Add(sql), log.Sensitive);
            statements.Add((sql, parameters));
            return parameters;
        }

        internal override void MakeAtomic() => inner.MakeAtomic();

        public override ValueTask<long> ExecuteAsync(CancellationToken cancellationToken = default) =>
            log.RunAsync(connection, Text, () => inner.ExecuteAsync(cancellationToken));

        public override ValueTask<RowReader> ExecuteReaderAsync(CancellationToken cancellationToken = default) =>
            log.RunAsync(connection, Text, () => inner.ExecuteReaderAsync(cancellationToken));

        private string Text() => string.Join("; ", statements.Select(s => log.Statement(s.Sql, s.Parameters)));
    }

    private sealed class LoggingTransaction(ContextLog log, LoggingConnection connection, DatabaseTransaction inner)
        : DatabaseTransaction
    {
        private bool ended;

        internal override bool IsLost => inner.IsLost;

        public override async ValueTask CommitAsync(CancellationToken cancellationToken = default)
        {
            ended = true;
            bool sent = !connection.BeginPending;
            connection.BeginPending = false;
            if (!sent)
            {
                await inner.CommitAsync(cancellationToken).ConfigureAwait(false);
                return;
            }
            await log.RunAsync(
                    connection,
                    () => "COMMIT",
                    async () =>
                    {
                        await inner.CommitAsync(cancellationToken).ConfigureAwait(false);
                        return true;
                    }
                )
                .ConfigureAwait(false);
        }

        public override async ValueTask RollbackAsync(CancellationToken cancellationToken = default)
        {
            ended = true;
            bool sent = !connection.BeginPending;
            connection.BeginPending = false;
            if (!sent)
            {
                await inner.RollbackAsync(cancellationToken).ConfigureAwait(false);
                return;
            }
            await log.RunAsync(
                    connection,
                    () => "ROLLBACK",
                    async () =>
                    {
                        await inner.RollbackAsync(cancellationToken).ConfigureAwait(false);
                        return true;
                    }
                )
                .ConfigureAwait(false);
        }

        // Disposal rolls back a transaction neither committed nor rolled back, once its BEGIN was sent on a connection
        // the driver has not found broken.
        public override async ValueTask DisposeAsync()
        {
            bool sent = !connection.BeginPending;
            connection.BeginPending = false;
            if (ended || !sent || connection.IsBroken)
            {
                await inner.DisposeAsync().ConfigureAwait(false);
                return;
            }
            ended = true;
            await log.RunAsync(
                    connection,
                    () => "ROLLBACK",
                    async () =>
                    {
                        await inner.DisposeAsync().ConfigureAwait(false);
                        return true;
                    }
                )
                .ConfigureAwait(false);
        }
    }

    // Forwards every value to the driver's writer and keeps its log text: the value only when sensitive, else nothing.
    private sealed class RecordingWriter(ParameterWriter inner, bool sensitive) : ParameterWriter
    {
        public List<string> Values { get; } = [];

        public override void Add(bool value) => Record(() => inner.Add(value), sensitive ? (value ? "true" : "false") : null);

        public override void Add(short value) => Record(() => inner.Add(value), Invariant(value));

        public override void Add(int value) => Record(() => inner.Add(value), Invariant(value));

        public override void Add(long value) => Record(() => inner.Add(value), Invariant(value));

        public override void Add(float value) => Record(() => inner.Add(value), Invariant(value));

        public override void Add(double value) => Record(() => inner.Add(value), Invariant(value));

        public override void Add(decimal value) => Record(() => inner.Add(value), Invariant(value));

        public override void Add(string value) => Record(() => inner.Add(value), sensitive ? Quoted(value) : null);

        public override void Add(byte[] value) =>
            Record(() => inner.Add(value), sensitive ? $"<{value?.Length ?? 0} bytes>" : null);

        public override void Add(Guid value) => Record(() => inner.Add(value), Invariant(value));

        public override void Add(DateOnly value) =>
            Record(() => inner.Add(value), sensitive ? value.ToString("O", CultureInfo.InvariantCulture) : null);

        public override void Add(TimeOnly value) =>
            Record(() => inner.Add(value), sensitive ? value.ToString("O", CultureInfo.InvariantCulture) : null);

        public override void Add(DateTime value) =>
            Record(() => inner.Add(value), sensitive ? value.ToString("O", CultureInfo.InvariantCulture) : null);

        public override void Add(DateTimeOffset value) =>
            Record(() => inner.Add(value), sensitive ? value.ToString("O", CultureInfo.InvariantCulture) : null);

        public override void Add(TimeSpan value) =>
            Record(() => inner.Add(value), sensitive ? value.ToString("c", CultureInfo.InvariantCulture) : null);

        public override void AddNull(ScalarKind kind) => Record(() => inner.AddNull(kind), sensitive ? "NULL" : null);

        public override void AddNull() => Record(inner.AddNull, sensitive ? "NULL" : null);

        public override void AddArray<T>(ReadOnlySpan<T> values)
        {
            inner.AddArray(values);
            Values.Add(sensitive ? $"<array of {values.Length}>" : "?");
        }

        private string? Invariant<TValue>(TValue value)
            where TValue : IFormattable => sensitive ? value.ToString(null, CultureInfo.InvariantCulture) : null;

        private static string Quoted(string value)
        {
            var text = new StringBuilder();
            LogText.AppendQuoted(text, value, MaxValueChars);
            return text.ToString();
        }

        private void Record(Action add, string? text)
        {
            add();
            Values.Add(text ?? "?");
        }
    }
}
