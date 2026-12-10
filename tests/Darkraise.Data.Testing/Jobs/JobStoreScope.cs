#if DATA_DRIVER_POSTGRES
using System.Text.RegularExpressions;
using Darkraise.Data.Testing.Behaviour.Postgres;
using Darkraise.Jobs.Storage.Database;
using Darkraise.Logging;

namespace Darkraise.Data.Testing.Jobs;

/// <summary>A clock a job store test moves by hand.</summary>
public sealed class ContractClock : TimeProvider
{
    private long ticks = new DateTime(2031, 2, 3, 4, 5, 6, DateTimeKind.Utc).Ticks;

    public override DateTimeOffset GetUtcNow() => new(Interlocked.Read(ref ticks), TimeSpan.Zero);

    public void Advance(TimeSpan by) => Interlocked.Add(ref ticks, by.Ticks);

    /// <summary>Sets the instant; a <c>Local</c> value is converted and any other kind is taken as UTC.</summary>
    public void SetUtcNow(DateTime utcNow) =>
        Interlocked.Exchange(ref ticks, (utcNow.Kind == DateTimeKind.Local ? utcNow.ToUniversalTime() : utcNow).Ticks);
}

/// <summary>
/// A database job store in a schema of its own. It records every command text its stores' contexts executed and every
/// line the stores log, and disposing it fails when one of those texts is a conditional write in the keyed form, then
/// drops the schema.
/// </summary>
public sealed partial class JobStoreScope : IAsyncDisposable
{
    private readonly Action<DatabaseJobStorageOptions>? configure;
    private readonly DbContextOptions<JobStorageContext> options;
    private readonly List<string> commandTexts = [];
    private readonly StoreLogger storeLog = new();
    private readonly bool ownsSchema;

    private JobStoreScope(SchemaScope schema, Action<DatabaseJobStorageOptions>? configure, bool ownsSchema)
    {
        Schema = schema;
        this.configure = configure;
        this.ownsSchema = ownsSchema;
        options = new DbContextOptionsBuilder<JobStorageContext>()
            .UsePostgres(schema.Source)
            .UseLogger(new CommandLogger(this))
            .Options;
        Store = NewStore();
    }

    /// <summary>The schema the store's connections search first; the store's own options name it only when a test's delegate does.</summary>
    public SchemaScope Schema { get; }

    public DatabaseJobStorage Store { get; }

    public ContractClock Clock { get; } = new();

    /// <summary>
    /// The text of every command the stores' contexts logged, executed or failed, in order and without its parameter
    /// list; <c>BEGIN</c>, <c>COMMIT</c> and <c>ROLLBACK</c> included.
    /// </summary>
    public IReadOnlyList<string> CommandTexts
    {
        get
        {
            lock (commandTexts)
                return [.. commandTexts];
        }
    }

    /// <summary>Called with each command text as it is recorded, on the thread that executed the command.</summary>
    public Action<string>? OnCommandText { get; set; }

    /// <summary>Every line the stores wrote to their <c>Jobs.Storage</c> logger.</summary>
    public IReadOnlyList<(string Level, string Message)> StoreLog => storeLog.Lines;

    public static async Task<JobStoreScope> CreateAsync(
        DatabaseServer server,
        CancellationToken cancellation,
        Action<DatabaseJobStorageOptions>? configure = null,
        bool createTables = true
    )
    {
        SchemaScope schema = await SchemaScope.CreateAsync(server, cancellation).ConfigureAwait(false);
        try
        {
            var scope = new JobStoreScope(schema, configure, ownsSchema: true);
            if (createTables)
                await scope.Store.EnsureCreatedAsync(cancellation).ConfigureAwait(false);
            return scope;
        }
        catch
        {
            await schema.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>
    /// A scope on a schema the caller created and disposes, for a test that makes its own objects in that schema:
    /// disposing this scope checks the logged texts and leaves the schema to the caller.
    /// </summary>
    public static async Task<JobStoreScope> CreateAsync(
        SchemaScope schema,
        CancellationToken cancellation,
        Action<DatabaseJobStorageOptions>? configure = null,
        bool createTables = true
    )
    {
        var scope = new JobStoreScope(schema, configure, ownsSchema: false);
        if (createTables)
            await scope.Store.EnsureCreatedAsync(cancellation).ConfigureAwait(false);
        return scope;
    }

    /// <summary>
    /// Another store on the same schema, clock and logs; with no delegate it has the options of <see cref="Store"/>.
    /// </summary>
    public DatabaseJobStorage NewStore(Action<DatabaseJobStorageOptions>? configure = null)
    {
        var storageOptions = new DatabaseJobStorageOptions();
        (configure ?? this.configure)?.Invoke(storageOptions);
        return new DatabaseJobStorage(options, storageOptions, storeLog, Clock);
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            foreach (string text in CommandTexts)
                Check.True(!KeyedWrite().IsMatch(text), $"a conditional write was sent in the keyed form: {text}");
        }
        finally
        {
            if (ownsSchema)
                await Schema.DisposeAsync().ConfigureAwait(false);
        }
    }

    // The two keyed forms of src/Darkraise/Data/README.md §Bulk updates and deletes, as a text's first statement or
    // after the savepoint a transaction puts before it.
    [GeneratedRegex(
        @"(?:^|; )(?:UPDATE|DELETE)\b.*\b(?:FROM|USING) \(SELECT",
        RegexOptions.Singleline | RegexOptions.CultureInvariant
    )]
    private static partial Regex KeyedWrite();

    private void Record(string line)
    {
        // "Executed (<n> ms): <text>", or for a command that failed "Failed (<n> ms) <exception> <SQLSTATE or ->: <text>"
        // followed by the server's constraint, table and column.
        int elapsed = line.IndexOf(" ms)", StringComparison.Ordinal);
        bool executed = line.StartsWith("Executed (", StringComparison.Ordinal);
        if (elapsed < 0 || (!executed && !line.StartsWith("Failed (", StringComparison.Ordinal)))
            return;
        string text = line[(line.IndexOf(": ", elapsed, StringComparison.Ordinal) + 2)..];
        int parameters = text.LastIndexOf(" [Parameters: ", StringComparison.Ordinal);
        if (parameters >= 0)
            text = text[..parameters];
        lock (commandTexts)
        {
            // The module logs a save's refused insert as executed when its round trip is answered and as failed when
            // the answer is read: a failed insert that repeats the text just recorded is that same command. Any other
            // failed command is one more command, even with the text of the one before it.
            if (
                !executed
                && text.StartsWith("INSERT ", StringComparison.Ordinal)
                && commandTexts.Count > 0
                && commandTexts[^1] == text
            )
                return;
            commandTexts.Add(text);
        }
        OnCommandText?.Invoke(text);
    }

    private abstract class RecordingLogger : ISimpleLogger
    {
        public abstract string CategoryName { get; }

        public bool IsEnabled(LogLevel level) => true;

        public abstract void Log(LogLevel level, string message, Exception? exception = null);

        public void Log(
            LogLevel level,
            string message,
            IReadOnlyList<LogEventProperty> properties,
            Exception? exception = null
        ) => Log(level, message, exception);

        public void Log(LogEvent logEvent)
        {
            ArgumentNullException.ThrowIfNull(logEvent);
            Log(logEvent.Level, logEvent.RenderedMessage, logEvent.Exception);
        }
    }

    private sealed class CommandLogger(JobStoreScope scope) : RecordingLogger
    {
        public override string CategoryName => "Darkraise.Data.DbContext";

        public override void Log(LogLevel level, string message, Exception? exception = null) => scope.Record(message);
    }

    private sealed class StoreLogger : RecordingLogger
    {
        private readonly List<(string Level, string Message)> lines = [];

        public override string CategoryName => "Jobs.Storage";

        public IReadOnlyList<(string Level, string Message)> Lines
        {
            get
            {
                lock (lines)
                    return [.. lines];
            }
        }

        public override void Log(LogLevel level, string message, Exception? exception = null)
        {
            lock (lines)
                lines.Add((level.ToString(), message));
        }
    }
}
#endif
