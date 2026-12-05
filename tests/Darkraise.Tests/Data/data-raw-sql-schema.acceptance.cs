#pragma warning disable CA1859, CA2000 // the contexts under test are disposed by their sources
using System.Buffers.Binary;
using System.Data;
using System.Net;
using System.Net.Sockets;
using System.Text;
using Darkraise.Data;
using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.Postgres;
using Darkraise.Tests.Data.Drivers.Postgres;
using Darkraise.Tests.Data.Saving.Fakes;
using Xunit;

namespace Darkraise.Tests.Data;

public sealed class RsxBook
{
    public int Id { get; set; }

    public string Title { get; set; } = "";
}

public sealed class RsxRow
{
    public string Title { get; set; } = "";
}

public sealed class RsxNoTable
{
    public string Title { get; set; } = "";
}

public sealed class RsxKeyThenNoKey
{
    public int Id { get; set; }
}

public sealed class RsxNoKeyThenKey
{
    public int Id { get; set; }
}

public sealed class RsxKeylessGenerated
{
    public int Id { get; set; }

    public string Label { get; set; } = "";
}

public sealed class RsxDb(DbContextOptions<RsxDb> options) : DbContext(options)
{
    public DbSet<RsxBook> Books => Set<RsxBook>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<RsxRow>(row => row.HasNoKey().ToView("RsxView"));
        modelBuilder.Entity<RsxNoTable>(row => row.HasNoKey().ToView(null));
    }
}

public sealed class RsxBadModelDb(DbContextOptions<RsxBadModelDb> options) : DbContext(options)
{
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<RsxKeyThenNoKey>(e =>
        {
            e.HasKey(nameof(RsxKeyThenNoKey.Id));
            e.HasNoKey();
        });
        modelBuilder.Entity<RsxNoKeyThenKey>(e =>
        {
            e.HasNoKey();
            e.HasKey(nameof(RsxNoKeyThenKey.Id));
        });
        modelBuilder.Entity<RsxKeylessGenerated>(e =>
        {
            e.HasNoKey();
            e.Property(x => x.Id).ValueGeneratedOnAdd();
        });
    }
}

public sealed class RsxScriptedDb(DbContextOptions<RsxScriptedDb> options) : DbContext(options);

// Acceptance tests of docs/dforge/specs/2026-12-05-data-raw-sql-schema-design.md that need no server, written from its
// Acceptance section. "Before any I/O" is tested against a source whose port nothing listens on: a call that reached the
// network would throw a DatabaseException, and these throw something else.
public sealed class RawSqlSchemaAcceptanceTests
{
    private static PostgresSource DeadSource()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return new PostgresSource(
            new PostgresSourceOptions
            {
                Host = "127.0.0.1",
                Port = port,
                Username = "user",
                SslMode = PostgresSslMode.Disable,
            }
        );
    }

    private static RsxDb Open(PostgresSource source) => new(new DbContextOptionsBuilder<RsxDb>().UsePostgres(source).Options);

    private static async Task<Exception> FailsBeforeIo(Func<Task> run)
    {
        Exception? error = await Record.ExceptionAsync(run);
        Assert.NotNull(error);
        Assert.False(error is DatabaseException, "the call reached the network: " + error);
        return error;
    }

    [Fact]
    public async Task A7_a_control_call_does_reach_the_network_so_the_other_cases_prove_no_io()
    {
        await using PostgresSource source = DeadSource();
        await using RsxDb db = Open(source);
        int year = 1;
        await Assert.ThrowsAnyAsync<DatabaseException>(() =>
            db
                .Books.FromSql($"SELECT * FROM \"RsxBook\" WHERE \"Id\" > {year}")
                .ToListAsync(TestContext.Current.CancellationToken)
        );
    }

    [Fact]
    public async Task A7_a_hole_of_an_unsupported_type_fails_before_any_io()
    {
        await using PostgresSource source = DeadSource();
        await using RsxDb db = Open(source);
        CancellationToken ct = TestContext.Current.CancellationToken;
        List<int> list = [1, 2];
        var uri = new Uri("http://example.test/");
        object plain = new();

        Assert.IsAssignableFrom<NotSupportedException>(
            await FailsBeforeIo(() => db.Books.FromSql($"SELECT * FROM \"RsxBook\" WHERE \"Id\" = ANY({list})").ToListAsync(ct))
        );
        Assert.IsAssignableFrom<NotSupportedException>(
            await FailsBeforeIo(() => db.Books.FromSqlRaw("SELECT * FROM \"RsxBook\" WHERE \"Title\" = {0}", uri).ToListAsync(ct))
        );
        Assert.IsAssignableFrom<NotSupportedException>(
            await FailsBeforeIo(() =>
                db.Database.SqlQueryRaw<int>("SELECT 1 AS \"Value\" WHERE {0} IS NULL", plain).ToListAsync(ct)
            )
        );
        Assert.IsAssignableFrom<NotSupportedException>(
            await FailsBeforeIo(() => db.Database.SqlQuery<int>($"SELECT 1 AS \"Value\" WHERE {plain} IS NULL").ToListAsync(ct))
        );
        Assert.IsAssignableFrom<NotSupportedException>(
            await FailsBeforeIo(() => db.Database.ExecuteSqlAsync($"DELETE FROM \"RsxBook\" WHERE \"Title\" = {uri}", ct))
        );
        Assert.IsAssignableFrom<NotSupportedException>(
            await FailsBeforeIo(() => db.Database.ExecuteSqlRawAsync("DELETE FROM \"RsxBook\" WHERE \"Title\" = {0}", uri))
        );
    }

    [Fact]
    public async Task A7_a_hole_with_an_alignment_or_format_fails_before_any_io()
    {
        await using PostgresSource source = DeadSource();
        await using RsxDb db = Open(source);
        CancellationToken ct = TestContext.Current.CancellationToken;
        int n = 7;

        Assert.IsAssignableFrom<ArgumentException>(
            await FailsBeforeIo(() => db.Books.FromSqlRaw("SELECT * FROM \"RsxBook\" WHERE \"Id\" = {0,5}", n).ToListAsync(ct))
        );
        Assert.IsAssignableFrom<ArgumentException>(
            await FailsBeforeIo(() => db.Books.FromSqlRaw("SELECT * FROM \"RsxBook\" WHERE \"Id\" = {0:N}", n).ToListAsync(ct))
        );
        Assert.IsAssignableFrom<ArgumentException>(
            await FailsBeforeIo(() => db.Books.FromSql($"SELECT * FROM \"RsxBook\" WHERE \"Id\" = {n, 5}").ToListAsync(ct))
        );
        Assert.IsAssignableFrom<ArgumentException>(
            await FailsBeforeIo(() => db.Database.SqlQuery<int>($"SELECT {n:x} AS \"Value\"").ToListAsync(ct))
        );
        Assert.IsAssignableFrom<ArgumentException>(
            await FailsBeforeIo(() => db.Database.SqlQueryRaw<int>("SELECT {0:x} AS \"Value\"", n).ToListAsync(ct))
        );
        Assert.IsAssignableFrom<ArgumentException>(
            await FailsBeforeIo(() => db.Database.ExecuteSqlAsync($"DELETE FROM \"RsxBook\" WHERE \"Id\" = {n, 3}", ct))
        );
        Assert.IsAssignableFrom<ArgumentException>(
            await FailsBeforeIo(() => db.Database.ExecuteSqlRawAsync("DELETE FROM \"RsxBook\" WHERE \"Id\" = {0:D}", n))
        );
    }

    [Fact]
    public async Task A7_an_index_past_the_arguments_an_unused_argument_or_an_unmatched_brace_fails_before_any_io()
    {
        await using PostgresSource source = DeadSource();
        await using RsxDb db = Open(source);
        CancellationToken ct = TestContext.Current.CancellationToken;

        Assert.IsAssignableFrom<ArgumentException>(
            await FailsBeforeIo(() => db.Books.FromSqlRaw("SELECT * FROM \"RsxBook\" WHERE \"Id\" = {1}", 1).ToListAsync(ct))
        );
        Assert.IsAssignableFrom<ArgumentException>(
            await FailsBeforeIo(() => db.Books.FromSqlRaw("SELECT * FROM \"RsxBook\" WHERE \"Id\" = {0}", 1, 2).ToListAsync(ct))
        );
        Assert.IsAssignableFrom<ArgumentException>(
            await FailsBeforeIo(() =>
                db.Books.FromSqlRaw("SELECT * FROM \"RsxBook\" WHERE \"Title\" = '{' AND \"Id\" = {0}", 1).ToListAsync(ct)
            )
        );
        Assert.IsAssignableFrom<ArgumentException>(
            await FailsBeforeIo(() =>
                db.Books.FromSqlRaw("SELECT * FROM \"RsxBook\" WHERE \"Title\" = '}' AND \"Id\" = {0}", 1).ToListAsync(ct)
            )
        );
        Assert.IsAssignableFrom<ArgumentException>(
            await FailsBeforeIo(() => db.Books.FromSqlRaw("SELECT * FROM \"RsxBook\" WHERE \"Id\" = {0", 1).ToListAsync(ct))
        );
        Assert.IsAssignableFrom<ArgumentException>(
            await FailsBeforeIo(() => db.Database.SqlQueryRaw<int>("SELECT {2} AS \"Value\"", 1).ToListAsync(ct))
        );
        Assert.IsAssignableFrom<ArgumentException>(
            await FailsBeforeIo(() => db.Database.SqlQueryRaw<int>("SELECT 1 AS \"Value\"", 1).ToListAsync(ct))
        );
        Assert.IsAssignableFrom<ArgumentException>(
            await FailsBeforeIo(() => db.Database.ExecuteSqlRawAsync("DELETE FROM \"RsxBook\" WHERE \"Id\" = {1}", 1))
        );
        Assert.IsAssignableFrom<ArgumentException>(
            await FailsBeforeIo(() => db.Database.ExecuteSqlRawAsync("DELETE FROM \"RsxBook\" WHERE \"Id\" = {0}", 1, 2))
        );
        Assert.IsAssignableFrom<ArgumentException>(
            await FailsBeforeIo(() => db.Database.ExecuteSqlRawAsync("DELETE FROM \"RsxBook\" WHERE \"Id\" = {0} AND '}'", 1))
        );
    }

    [Fact]
    public async Task A9_a_keyless_type_refuses_every_write_and_a_view_less_set_refuses_a_plain_query_before_any_io()
    {
        await using PostgresSource source = DeadSource();
        await using RsxDb db = Open(source);
        CancellationToken ct = TestContext.Current.CancellationToken;
        var row = new RsxRow { Title = "x" };
        var nowhere = new RsxNoTable { Title = "x" };

        foreach (
            Action refusal in (Action[])
                [
                    () => db.Set<RsxRow>().Add(row),
                    () => db.Set<RsxRow>().Attach(row),
                    () => db.Set<RsxRow>().Update(row),
                    () => db.Set<RsxRow>().Remove(row),
                    () => db.Set<RsxRow>().AddRange(row),
                    () => db.Set<RsxRow>().RemoveRange(row),
                    () => db.Add(row),
                    () => db.Attach(row),
                    () => db.Update(row),
                    () => db.Remove(row),
                    () => db.AddRange(row),
                    () => db.RemoveRange(row),
                    () => db.Entry(row),
                    () => db.Set<RsxNoTable>().Add(nowhere),
                    () => db.Entry(nowhere),
                ]
        )
        {
            Exception? error = Record.Exception(refusal);
            Assert.IsType<InvalidOperationException>(error);
            Assert.Contains("key", error.Message, StringComparison.OrdinalIgnoreCase);
        }

        Exception find = await FailsBeforeIo(async () => _ = await db.Set<RsxRow>().FindAsync(1));
        Assert.IsType<InvalidOperationException>(find);
        find = await FailsBeforeIo(async () => _ = await db.FindAsync<RsxRow>(1));
        Assert.IsType<InvalidOperationException>(find);

        Exception query = await FailsBeforeIo(() => db.Set<RsxNoTable>().ToListAsync(ct));
        Assert.IsType<InvalidOperationException>(query);
        query = await FailsBeforeIo(() => db.Set<RsxNoTable>().Where(r => r.Title == "x").CountAsync(ct));
        Assert.IsType<InvalidOperationException>(query);

        // Control: a ToView("v") set is read through the network.
        await Assert.ThrowsAnyAsync<DatabaseException>(() => db.Set<RsxRow>().ToListAsync(ct));
        // And a ToView(null) set with raw SQL is too.
        await Assert.ThrowsAnyAsync<DatabaseException>(() =>
            db.Set<RsxNoTable>().FromSql($"SELECT 'x' AS \"Title\"").ToListAsync(ct)
        );
    }

    [Fact]
    public async Task A21_haskey_with_hasnokey_and_a_generated_property_on_a_keyless_type_fail_the_model_build_together()
    {
        await using PostgresSource source = DeadSource();
        await using var db = new RsxBadModelDb(new DbContextOptionsBuilder<RsxBadModelDb>().UsePostgres(source).Options);

        Exception error = await FailsBeforeIo(() => db.Set<RsxKeyThenNoKey>().ToListAsync(TestContext.Current.CancellationToken));
        Assert.IsType<InvalidOperationException>(error);
        Assert.Contains(nameof(RsxKeyThenNoKey), error.Message, StringComparison.Ordinal);
        Assert.Contains(nameof(RsxNoKeyThenKey), error.Message, StringComparison.Ordinal);
        Assert.Contains(nameof(RsxKeylessGenerated), error.Message, StringComparison.Ordinal);
        Assert.Contains(nameof(RsxKeylessGenerated.Id), error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A10_outside_a_user_transaction_a_transient_failure_is_retried_and_an_outcome_unknown_one_is_not()
    {
        DatabaseConnectionException broken = Errors.Broken();
        var source = new ScriptedSource(
            ScriptStep.Fail(Errors.Transient()),
            ScriptStep.Rows(new StatementResult(1)),
            ScriptStep.Fail(broken),
            ScriptStep.Rows(new StatementResult(1))
        );
        await using var db = new RsxScriptedDb(
            new DbContextOptionsBuilder<RsxScriptedDb>()
                .UseProvider(new ScriptedProvider(source))
                .EnableRetryOnFailure(3)
                .UseRetryClock(() => 0.5, (_, _) => Task.CompletedTask)
                .Options
        );
        CancellationToken ct = TestContext.Current.CancellationToken;
        int id = 4;

        Assert.Equal(1, await db.Database.ExecuteSqlAsync($"DELETE FROM \"Stamp\" WHERE \"Id\" = {id}", ct));
        Assert.Equal(2, source.RoundTrips);

        DatabaseConnectionException error = await Assert.ThrowsAsync<DatabaseConnectionException>(() =>
            db.Database.ExecuteSqlAsync($"DELETE FROM \"Stamp\" WHERE \"Id\" = {id}", ct)
        );
        Assert.True(error.OutcomeUnknown);
        Assert.Equal(3, source.RoundTrips);
        Assert.Equal(1, source.Remaining);
    }

    [Fact]
    public void A22_the_readme_raw_sql_sample_equals_the_server_test_that_runs_it() =>
        SampleEqualsTheTest("## Raw SQL", "raw-sql");

    [Fact]
    public void A22_the_readme_schema_creation_sample_equals_the_server_test_that_runs_it() =>
        SampleEqualsTheTest("## Schema creation", "schema");

    private static void SampleEqualsTheTest(string heading, string marker)
    {
        string root = RepositoryRoot();
        string[] readme = File.ReadAllLines(Path.Combine(root, "src", "Darkraise", "Data", "README.md"));
        int section = Array.FindIndex(readme, line => line.Trim() == heading);
        Assert.True(section >= 0, $"the README has no {heading}");
        int next = Array.FindIndex(readme, section + 1, line => line.StartsWith("## ", StringComparison.Ordinal));
        int open = Array.FindIndex(readme, section, line => line.TrimStart().StartsWith("```csharp", StringComparison.Ordinal));
        Assert.True(open >= 0 && (next < 0 || open < next), $"{heading} has no csharp block");
        int close = Array.FindIndex(readme, open + 1, line => line.TrimStart().StartsWith("```", StringComparison.Ordinal));
        string[] sample = Normalize(readme[(open + 1)..close]);

        string folder = Path.Combine(root, "tests", "Darkraise.Data.Testing");
        string[] holders =
        [
            .. Directory
                .GetFiles(folder, "*.cs", SearchOption.AllDirectories)
                .Where(f =>
                    !f.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar, StringComparison.Ordinal)
                )
                .Where(f => File.ReadAllText(f).Contains($"// README:{marker}", StringComparison.Ordinal)),
        ];
        Assert.Single(holders);
        string[] source = File.ReadAllLines(holders[0]);
        int start = Array.FindIndex(source, line => line.Trim() == $"// README:{marker}");
        int end = Array.FindIndex(source, start + 1, line => line.Trim() == "// README:end");
        Assert.True(end > start, "the marker has an end");
        Assert.Equal(sample, Normalize(source[(start + 1)..end]));
        Assert.NotEmpty(sample);
    }

    private static string[] Normalize(string[] lines)
    {
        string[] nonBlank = [.. lines.Where(l => l.Trim().Length > 0)];
        int indent = nonBlank.Length == 0 ? 0 : nonBlank.Min(l => l.Length - l.TrimStart().Length);
        string[] trimmed = [.. lines.Select(l => l.Trim().Length == 0 ? "" : l[indent..].TrimEnd())];
        int last = Array.FindLastIndex(trimmed, l => l.Length > 0);
        return trimmed[..(last + 1)];
    }

    private static string RepositoryRoot()
    {
        string? root = AppContext.BaseDirectory;
        while (root is not null && !File.Exists(Path.Combine(root, "src", "Darkraise", "Darkraise.csproj")))
            root = Path.GetDirectoryName(root);
        Assert.NotNull(root);
        return root;
    }

    // ------------------------------------------------------------------ A33: ExecuteScriptAsync over a scripted wire

    private const string ScriptReset =
        "SET SESSION AUTHORIZATION DEFAULT; RESET ALL; CLOSE ALL; UNLISTEN *; SELECT pg_advisory_unlock_all(); DISCARD SEQUENCES; DISCARD TEMP";

    private static byte[] Complete(string tag) => Backend.Message('C', Backend.CString(tag));

    private static byte[] Ready(char status) => Backend.Message('Z', [(byte)status]);

    private static byte[] ErrorOf(string code, string message) =>
        Backend.Message('E', Backend.Fields(('S', "ERROR"), ('V', "ERROR"), ('C', code), ('M', message)));

    private static (PostgresConnection Connection, ScriptedStream Stream) Connect(byte[] answer)
    {
        var stream = new ScriptedStream(answer);
        var options = new PostgresSourceOptions
        {
            Host = "127.0.0.1",
            Username = "user",
            SslMode = PostgresSslMode.Disable,
        };
        return (PostgresConnection.ForStream(stream, options), stream);
    }

    private static List<(char Type, string Text)> Sent(byte[] written)
    {
        var messages = new List<(char, string)>();
        for (int position = 0; position < written.Length; )
        {
            int length = BinaryPrimitives.ReadInt32BigEndian(written.AsSpan(position + 1));
            byte[] body = written.AsSpan(position + 5, length - 4).ToArray();
            messages.Add(((char)written[position], Encoding.UTF8.GetString(body).TrimEnd('\0')));
            position += 1 + length;
        }
        return messages;
    }

    [Fact]
    public async Task A33_a_script_with_several_results_discards_rows_and_sums_counts_with_a_numberless_tag_counting_zero()
    {
        byte[] answer = Backend.Join(
            Complete("UPDATE 2"),
            Backend.Message('T', Backend.Int16(1), Backend.Column("v", 23, -1)),
            Backend.Message('D', Backend.Int16(1), Backend.Int32(4), Backend.Int32(1)),
            Backend.Message('D', Backend.Int16(1), Backend.Int32(4), Backend.Int32(2)),
            Complete("SELECT 2"),
            Complete("INSERT 0 3"),
            Complete("SET"),
            Ready('I')
        );
        (PostgresConnection connection, ScriptedStream stream) = Connect(answer);
        await using (connection)
        {
            Assert.Equal(
                2 + 2 + 3 + 0,
                await connection.ExecuteScriptAsync("UPDATE a; SELECT b; INSERT c; SET d", TestContext.Current.CancellationToken)
            );
        }
        Assert.Equal([('Q', "UPDATE a; SELECT b; INSERT c; SET d")], Sent(stream.Written).Where(m => m.Type != 'X'));
    }

    [Fact]
    public async Task A33_a_pending_reset_is_sent_before_the_script()
    {
        byte[] answer = Backend.Join(
            Complete("SELECT 0"),
            Ready('I'),
            Complete("SET"),
            Complete("RESET"),
            Complete("CLOSE CURSOR ALL"),
            Complete("UNLISTEN"),
            Backend.Message('T', Backend.Int16(1), Backend.Column("pg_advisory_unlock_all", 2278, -1)),
            Backend.Message('D', Backend.Int16(1), Backend.Int32(-1)),
            Complete("SELECT 1"),
            Complete("DISCARD SEQUENCES"),
            Complete("DISCARD TEMP"),
            Ready('I'),
            Complete("DELETE 4"),
            Ready('I')
        );
        (PostgresConnection connection, ScriptedStream stream) = Connect(answer);
        await using (connection)
        {
            await connection.ExecuteScriptAsync("SELECT 0", TestContext.Current.CancellationToken);
            Assert.True(await connection.ReturnToIdleAsync());
            int before = Sent(stream.Written).Count;

            Assert.Equal(4, await connection.ExecuteScriptAsync("DELETE FROM t", TestContext.Current.CancellationToken));

            List<(char Type, string Text)> after = Sent(stream.Written)[before..];
            Assert.Equal(2, after.Count);
            Assert.Equal('Q', after[0].Type);
            Assert.Equal(ScriptReset, after[0].Text);
            Assert.Equal(('Q', "DELETE FROM t"), after[1]);
        }
    }

    [Fact]
    public async Task A33_a_pending_begin_is_sent_before_the_script()
    {
        byte[] answer = Backend.Join(Complete("BEGIN"), Ready('T'), Complete("UPDATE 1"), Ready('T'));
        (PostgresConnection connection, ScriptedStream stream) = Connect(answer);
        await using (connection)
        {
            await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted);

            Assert.Equal(1, await connection.ExecuteScriptAsync("UPDATE t SET v = 1", TestContext.Current.CancellationToken));

            List<(char Type, string Text)> sent = Sent(stream.Written);
            Assert.Equal(2, sent.Count);
            Assert.StartsWith("BEGIN", sent[0].Text, StringComparison.Ordinal);
            Assert.Equal(('Q', "UPDATE t SET v = 1"), sent[1]);
        }
    }

    [Fact]
    public async Task A33_copy_in_is_refused_with_copyfail_and_the_connection_stays_usable()
    {
        byte[] answer = Backend.Join(
            Backend.Message('G', [0], Backend.Int16(0)),
            ErrorOf("57014", "COPY from stdin failed"),
            Ready('I'),
            Complete("SELECT 1"),
            Ready('I')
        );
        (PostgresConnection connection, ScriptedStream stream) = Connect(answer);
        await using (connection)
        {
            await Assert.ThrowsAsync<DatabaseServerException>(() =>
                connection.ExecuteScriptAsync("COPY t FROM STDIN", TestContext.Current.CancellationToken).AsTask()
            );

            Assert.Equal(['Q', 'f'], Sent(stream.Written).Select(m => m.Type));
            Assert.False(connection.IsBroken);
            Assert.Equal(1, await connection.ExecuteScriptAsync("SELECT 1", TestContext.Current.CancellationToken));
        }
    }

    [Fact]
    public async Task A33_an_error_is_read_through_to_readyforquery_and_the_connection_stays_usable()
    {
        byte[] answer = Backend.Join(
            Complete("CREATE TABLE"),
            ErrorOf("42601", "syntax error at or near \"x\""),
            Ready('I'),
            Complete("SELECT 1"),
            Ready('I')
        );
        (PostgresConnection connection, _) = Connect(answer);
        await using (connection)
        {
            DatabaseServerException error = await Assert.ThrowsAsync<DatabaseServerException>(() =>
                connection.ExecuteScriptAsync("CREATE TABLE a (); x", TestContext.Current.CancellationToken).AsTask()
            );
            Assert.Equal("42601", error.SqlState);
            Assert.False(connection.IsBroken);
            Assert.Equal(1, await connection.ExecuteScriptAsync("SELECT 1", TestContext.Current.CancellationToken));
        }
    }
}
