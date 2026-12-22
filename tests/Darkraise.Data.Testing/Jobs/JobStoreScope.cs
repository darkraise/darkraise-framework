#if DATA_DRIVER_POSTGRES || DATA_DRIVER_MYSQL || DATA_DRIVER_SQLSERVER
using System.Globalization;
using System.Text.RegularExpressions;
using Darkraise.Data.Testing.Behaviour.Orm;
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
/// A database job store in a server scope of its own (a PostgreSQL schema or a MySQL database). It records every command text its stores' contexts executed and every
/// line the stores log, and disposing it fails when one of those texts is a conditional write in the keyed form, then
/// drops the scope.
/// </summary>
public sealed partial class JobStoreScope : IAsyncDisposable
{
    private readonly Action<DatabaseJobStorageOptions>? configure;
    private readonly DbContextOptions<JobStorageContext> options;
    private readonly List<string> commandTexts = [];
    private readonly StoreLogger storeLog = new();
    private readonly bool ownsServer;

    private JobStoreScope(ServerScope server, Action<DatabaseJobStorageOptions>? configure, bool ownsServer)
    {
        Server = server;
        this.configure = configure;
        this.ownsServer = ownsServer;
        DbContextOptionsBuilder<JobStorageContext> builder = Use(new DbContextOptionsBuilder<JobStorageContext>(), server)
            .UseLogger(new CommandLogger(this));
        // Without READ_COMMITTED_SNAPSHOT, off in the test databases, a candidate read and a claim often deadlock on SQL
        // Server, so the rows need the retries UseDatabaseStorage turns on. The waits are short to keep a row within its
        // limit, and the count is higher because short waits meet more deadlocks.
        if (server.By(postgres: false, mysql: false, sqlserver: true))
            builder.EnableRetryOnFailure(20, TimeSpan.FromMilliseconds(200));
        options = builder.Options;
        Store = NewStore();
    }

    /// <summary>The scope the store's connections work in; the store's own options name it only when a test's delegate does.</summary>
    public ServerScope Server { get; }

    /// <summary>The scope's home: the schema the connections search first on PostgreSQL, the database on MySQL.</summary>
    public string Home => HomeOf(Server);

    /// <summary>The provider of the scope's server: <c>postgres</c> or <c>mysql</c>.</summary>
    public string Provider => Server.Provider;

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
        ServerScope home = await ServerScope.OpenAsync(server, cancellation).ConfigureAwait(false);
        try
        {
            var scope = new JobStoreScope(home, configure, ownsServer: true);
            if (createTables)
                await scope.Store.EnsureCreatedAsync(cancellation).ConfigureAwait(false);
            return scope;
        }
        catch
        {
            await home.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>
    /// A scope on a server scope the caller opened and disposes, for a test that makes its own objects in it: disposing
    /// this scope checks the logged texts and leaves the server scope to the caller.
    /// </summary>
    public static async Task<JobStoreScope> CreateAsync(
        ServerScope server,
        CancellationToken cancellation,
        Action<DatabaseJobStorageOptions>? configure = null,
        bool createTables = true
    )
    {
        var scope = new JobStoreScope(server, configure, ownsServer: false);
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

    /// <summary>A context on the store's default tables whose commands the scope records, as the store's are.</summary>
    public JobStorageContext CreateContext() => new(options, "", null);

    /// <summary>Names the scope's provider and source on a job store's options builder.</summary>
    public static DbContextOptionsBuilder<JobStorageContext> Use(
        DbContextOptionsBuilder<JobStorageContext> builder,
        ServerScope server
    )
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(server);
        return server.Source switch
        {
#if DATA_DRIVER_POSTGRES
            Darkraise.Data.Drivers.Postgres.PostgresSource postgres => builder.UsePostgres(postgres),
#endif
#if DATA_DRIVER_MYSQL
            Darkraise.Data.Drivers.MySql.MySqlSource mysql => builder.UseMySql(mysql),
#endif
#if DATA_DRIVER_SQLSERVER
            Darkraise.Data.Drivers.SqlServer.SqlServerSource sqlserver => builder.UseSqlServer(sqlserver),
#endif
            _ => throw new ArgumentException($"No job store options for the provider {server.Provider}.", nameof(server)),
        };
    }

    /// <summary>The home of a server scope: its schema, or on MySQL its database.</summary>
    public static string HomeOf(ServerScope server)
    {
        ArgumentNullException.ThrowIfNull(server);
        return server.Home;
    }

    /// <summary><paramref name="sql"/> with its double-quoted identifiers quoted as the scope's provider writes them.</summary>
    public static string Q(ServerScope server, string sql)
    {
        ArgumentNullException.ThrowIfNull(server);
        return server.Quoted(sql);
    }

    /// <inheritdoc cref="Q(ServerScope, string)"/>
    public string Q(string sql) => Q(Server, sql);

    /// <summary>
    /// <paramref name="names"/> as information_schema reports table names: in lower case on a MySQL server at
    /// <c>lower_case_table_names</c> 1 (Windows' default), as written everywhere else.
    /// </summary>
    public async Task<string> StoredNamesAsync(string names, CancellationToken cancellation)
    {
        if (Server.By(postgres: true, mysql: false, sqlserver: true))
            return names;
        IReadOnlyList<object?[]> setting = await Server
            .ReadAsync("SELECT @@lower_case_table_names", cancellation)
            .ConfigureAwait(false);
        return Convert.ToInt64(setting[0][0], CultureInfo.InvariantCulture) == 1 ? names.ToLowerInvariant() : names;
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
            if (ownsServer)
                await Server.DisposeAsync().ConfigureAwait(false);
        }
    }

    // The two keyed forms of src/Darkraise/Data/README.md §Bulk updates and deletes, as a text's first statement or
    // after the savepoint a transaction puts before it: PostgreSQL's FROM or USING a subquery, MySQL's join to one.
    [GeneratedRegex(
        @"(?:^|; )(?:UPDATE|DELETE)\b.*\b(?:FROM|USING|INNER JOIN) \(SELECT",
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
