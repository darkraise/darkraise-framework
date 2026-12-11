using Darkraise.Data;
using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.MySql;
using Darkraise.Data.Providers;
using Darkraise.Data.Providers.MySql;
using Darkraise.Data.Sql;
using Darkraise.Data.Testing.Model;
using Darkraise.Logging;
using Darkraise.Tests.Data.Saving.Fakes;

namespace Darkraise.Tests.Data.Sql;

// MySQL's schema creation without transactions (spec §3.8): how table names match the server's, and what a failure after
// the first DDL statement leaves behind.
public sealed class TableNameMatchTests
{
    private const string CurrentDatabase = "SELECT DATABASE()";
    private const string Release = "SELECT RELEASE_ALL_LOCKS()";

    private readonly List<TimeSpan> delays = [];
    private readonly CapturingLogger log = new();

    [Theory]
    [InlineData(0, false)]
    [InlineData(1, true)]
    [InlineData(2, true)]
    public void By_lower_case_table_names(int lowerCaseTableNames, bool match)
    {
        StringComparer comparer = Schema(new MySqlServerSettings("STRICT_TRANS_TABLES", lowerCaseTableNames))
            .TableNameComparer(new MySqlServerSettings("STRICT_TRANS_TABLES", lowerCaseTableNames));

        Assert.Equal(match, comparer.Equals("Jobs", "jobs"));
        Assert.True(comparer.Equals("Jobs", "Jobs"));
        Assert.False(comparer.Equals("Jobs", "Job"));
        Assert.Same(match ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal, comparer);
    }

    [Fact]
    public void Ordinal_before_the_settings_are_read() =>
        Assert.Same(StringComparer.Ordinal, Schema(null).TableNameComparer(null));

    [Theory]
    [InlineData(0, true)]
    [InlineData(1, false)]
    [InlineData(2, false)]
    public async Task Existing_tables_match_by_the_setting(int lowerCaseTableNames, bool creates)
    {
        string[] ddl = Ddl();
        var source = new ScriptedSource([
            Database(),
            Locked(),
            TablesFound(("OFFLINE", "loan"), ("offline", "NOTE"), ("offline", "shelf")),
            .. creates ? ddl.Select(_ => ScriptStep.Ok()) : [],
            ScriptStep.Ok(),
        ]);
        await using SchemaContext context = Context(source, new MySqlServerSettings("STRICT_TRANS_TABLES", lowerCaseTableNames));

        Assert.Equal(creates, await context.Database.EnsureCreatedAsync(TestContext.Current.CancellationToken));

        Assert.Equal(creates ? 3 + ddl.Length + 1 : 4, source.RoundTrips);
        Assert.Equal(0, source.Remaining);
    }

    // A failure after the second table: the cleanup succeeded, so the retrying strategy replays the operation, which
    // finds no table and creates them all.
    [Fact]
    public async Task Retry_rules_replay_after_a_cleanup()
    {
        string[] ddl = Ddl();
        DatabaseServerException deadlock = Errors.Server("40001", null);
        var source = new ScriptedSource([
            Database(),
            Locked(),
            TablesFound(),
            ScriptStep.Ok(),
            ScriptStep.Ok(),
            ScriptStep.Fail(deadlock),
            ScriptStep.Ok(),
            ScriptStep.Ok(),
            Database(),
            Locked(),
            TablesFound(),
            .. ddl.Select(_ => ScriptStep.Ok()),
            ScriptStep.Ok(),
        ]);
        await using SchemaContext context = Context(source, retrying: true);

        Assert.True(await context.Database.EnsureCreatedAsync(TestContext.Current.CancellationToken));

        IReadOnlyList<string> sent = Statements(source);
        Assert.Equal([ddl[0], ddl[1], ddl[2], "DROP TABLE IF EXISTS `Loan`, `Note`", Release], sent.Skip(3).Take(5));
        Assert.Equal([.. ddl, Release], sent.Skip(11));
        Assert.Single(delays);
        Assert.Equal(0, source.Remaining);
        Assert.Equal(0, source.InUse);
        Assert.DoesNotContain(log.Entries, entry => entry.Message.Contains("left:", StringComparison.Ordinal));
    }

    // The connection broke on the third table, so the cleanup fails too: the original failure is thrown with no replay
    // although it is transient, and a Warning names the tables left.
    [Fact]
    public async Task Retry_rules_no_replay_after_a_failed_cleanup()
    {
        DatabaseConnectionException refused = Errors.Transient();
        var source = new ScriptedSource(
            Database(),
            Locked(),
            TablesFound(),
            ScriptStep.Ok(),
            ScriptStep.Ok(),
            ScriptStep.Fail(refused)
        );
        await using SchemaContext context = Context(source, retrying: true);

        DatabaseConnectionException thrown = await Assert.ThrowsAsync<DatabaseConnectionException>(() =>
            context.Database.EnsureCreatedAsync(TestContext.Current.CancellationToken)
        );

        Assert.Same(refused, thrown);
        Assert.Empty(delays);
        Assert.Equal(6, source.RoundTrips);
        Assert.DoesNotContain(Statements(source), statement => statement.StartsWith("DROP", StringComparison.Ordinal));
        (LogLevel _, string message, Exception? cause) = Assert.Single(log.Entries, entry => entry.Level == LogLevel.Warning);
        Assert.Contains("left: `Loan`, `Note`.", message, StringComparison.Ordinal);
        Assert.Contains("DROP TABLE IF EXISTS `Loan`, `Note`", message, StringComparison.Ordinal);
        Assert.IsAssignableFrom<DatabaseException>(cause);
        Assert.Equal(0, source.InUse);
    }

    // The caller's token is cancelled with the failing statement: the cleanup still runs, so it takes no token.
    [Fact]
    public async Task Retry_rules_cleanup_takes_no_token()
    {
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        DatabaseServerException badDefault = Errors.Server("42000", null);
        var source = new ScriptedSource(
            Database(),
            Locked(),
            TablesFound(),
            ScriptStep.Ok(),
            ScriptStep.CancelThen(cancel, ScriptStep.Fail(badDefault)),
            ScriptStep.Ok(),
            ScriptStep.Ok()
        );
        await using SchemaContext context = Context(source);

        DatabaseServerException thrown = await Assert.ThrowsAsync<DatabaseServerException>(() =>
            context.Database.EnsureCreatedAsync(cancel.Token)
        );

        Assert.Same(badDefault, thrown);
        Assert.Equal("DROP TABLE IF EXISTS `Loan`", Statements(source)[5]);
        Assert.Equal(0, source.Remaining);
    }

    // The first table failed: nothing was created, so nothing is dropped.
    [Fact]
    public async Task Retry_rules_no_cleanup_before_a_table_exists()
    {
        DatabaseServerException badDefault = Errors.Server("42000", null);
        var source = new ScriptedSource(Database(), Locked(), TablesFound(), ScriptStep.Fail(badDefault), ScriptStep.Ok());
        await using SchemaContext context = Context(source);

        Assert.Same(
            badDefault,
            await Assert.ThrowsAsync<DatabaseServerException>(() =>
                context.Database.EnsureCreatedAsync(TestContext.Current.CancellationToken)
            )
        );

        Assert.Equal([Ddl()[0], Release], Statements(source).Skip(3));
    }

    [Fact]
    public async Task Partial_set_refusal_holds_the_drop_text()
    {
        var source = new ScriptedSource(
            Database(),
            Locked(),
            TablesFound(("offline", "Loan"), ("offline", "Shelf")),
            ScriptStep.Ok()
        );
        await using SchemaContext context = Context(source);

        InvalidOperationException error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            context.Database.EnsureCreatedAsync(TestContext.Current.CancellationToken)
        );

        Assert.Equal(
            "EnsureCreatedAsync found only some of the model's tables. Existing: `Loan`, `Shelf`. Missing: `Note`. Drop the "
                + "existing ones or create the missing ones. If an interrupted EnsureCreatedAsync left them, drop them with: "
                + "DROP TABLE IF EXISTS `Loan`, `Shelf`",
            error.Message
        );
        Assert.Equal(4, source.RoundTrips);
        Assert.Equal(Release, Statements(source)[^1]);
    }

    private static ScriptStep Database() =>
        ScriptStep.Rows(
            new StatementResult(
                0,
                [
                    ["offline"],
                ]
            )
        );

    private static ScriptStep Locked() =>
        ScriptStep.Rows(
            new StatementResult(
                0,
                [
                    [1L],
                ]
            )
        );

    private static ScriptStep TablesFound(params (string Schema, string Name)[] tables) =>
        ScriptStep.Rows(new StatementResult(0, [.. tables.Select(table => new object?[] { table.Schema, table.Name })]));

    // SchemaContext's MySQL DDL: Loan, Note and Shelf, then the indexes.
    private static string[] Ddl()
    {
        using var context = new SchemaContext(MySqlOffline.Options<SchemaContext>());
        DatabaseProvider provider = context.Options.Provider!;
        return [.. SchemaOperations.Create(context.GetModel(), provider.Mapping).Select(provider.Dialect.Generate)];
    }

    private static List<string> Statements(ScriptedSource source) => [.. source.Sent.SelectMany(trip => trip)];

    private static MySqlSchema Schema(MySqlServerSettings? settings) =>
        new(new MySqlSource("Server=offline.invalid;Database=offline;User ID=u"), () => settings);

    private SchemaContext Context(ScriptedSource source, MySqlServerSettings? settings = null, bool retrying = false)
    {
        DbContextOptionsBuilder<SchemaContext> builder = new DbContextOptionsBuilder<SchemaContext>()
            .UseProvider(new ScriptedMySqlProvider(source, Schema(settings)))
            .UseLogger(log);
        if (retrying)
        {
            builder
                .EnableRetryOnFailure(3)
                .UseRetryClock(
                    () => 0.5,
                    (delay, _) =>
                    {
                        delays.Add(delay);
                        return Task.CompletedTask;
                    }
                );
        }
        return new SchemaContext(builder.Options);
    }

    // MySQL's dialect, mapping and schema statements over a scripted source; it reads no server settings itself.
    private sealed class ScriptedMySqlProvider(ScriptedSource source, MySqlSchema schema) : DatabaseProvider
    {
        public override DatabaseSource Source => source;

        public override StoreTypeMapping Mapping => MySqlStoreTypeMapping.For(MySqlGuidFormat.Char36);

        public override SqlDialect Dialect => MySqlSqlDialect.Instance;

        public override string UseCall => "UseMySql";

        public override object ModelKey => typeof(ScriptedMySqlProvider);

        public override DatabaseSchema Schema => schema;

        public override bool ChainedSaves => false;
    }

    private sealed class CapturingLogger : ISimpleLogger
    {
        private readonly List<(LogLevel Level, string Message, Exception? Exception)> entries = [];

        public IReadOnlyList<(LogLevel Level, string Message, Exception? Exception)> Entries
        {
            get
            {
                lock (entries)
                    return [.. entries];
            }
        }

        public string CategoryName => "test";

        public bool IsEnabled(LogLevel level) => true;

        public void Log(LogLevel level, string message, Exception? exception = null)
        {
            lock (entries)
                entries.Add((level, message, exception));
        }

        public void Log(
            LogLevel level,
            string message,
            IReadOnlyList<LogEventProperty> properties,
            Exception? exception = null
        ) => Log(level, message, exception);

        public void Log(LogEvent logEvent) => Log(logEvent.Level, logEvent.RenderedMessage, logEvent.Exception);
    }
}
