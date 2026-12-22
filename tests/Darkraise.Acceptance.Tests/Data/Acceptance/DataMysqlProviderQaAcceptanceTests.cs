#pragma warning disable CA1859, CA2000, CA1812, CA1822, CA1002, CA2227, CA1819, CS8618 // test contexts and entities are disposed by their scopes
using System.Globalization;
using System.Text;
using Darkraise.Data;
using Darkraise.Data.ChangeTracking;
using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.MySql;
using Darkraise.Data.Drivers.MySql.Protocol;
using Darkraise.Data.Metadata;
using Darkraise.Data.Testing;
using Darkraise.Data.Testing.Behaviour.MySql;
using Darkraise.Data.Testing.Behaviour.Orm;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Testing.Fuzzing;
using Darkraise.Logging;
using Xunit;

namespace Darkraise.Tests.Data.Acceptance;

// Acceptance tests of docs/dforge/specs/2026-12-10-data-mysql-provider-design.md, written by the QA seat from its
// Acceptance section. Server tests run against every announced MySQL server (DARKRAISE_DATA_SERVERS) in a database of
// their own named drt_qa<hex> (the prefix the servers grant), dropped afterwards, and skip where none is announced.
internal static class Qa
{
    public static List<DatabaseServer> MySqlServers() =>
        [.. DatabaseServers.FromEnvironment().Servers.Where(server => server.Provider == "mysql")];

    public static List<DatabaseServer> PostgresServers() =>
        [.. DatabaseServers.FromEnvironment().Servers.Where(server => server.Provider == "postgres")];

    public static List<DatabaseServer> RequireMySql()
    {
        List<DatabaseServer> servers = MySqlServers();
        Assert.SkipUnless(servers.Count > 0, DatabaseServers.NotAnnounced);
        return servers;
    }

    public static string Hex() => Guid.NewGuid().ToString("N")[..16];

    public static string ConnectionString(DatabaseServer server, string database, string extra = "") =>
        $"Server={server.Host};Port={server.Port};Database={database};User ID={server.User};Password={server.Password};"
        + $"SSL Mode=None;Allow Public Key Retrieval=true{extra}";
}

internal sealed class QaLog : ISimpleLogger
{
    private readonly List<(LogLevel Level, string Message)> entries = [];

    public string CategoryName => "qa";

    public List<(LogLevel Level, string Message)> Entries
    {
        get
        {
            lock (entries)
                return [.. entries];
        }
    }

    public List<string> Statements() =>
        [.. Entries.Where(e => e.Message.StartsWith("Executed", StringComparison.Ordinal)).Select(e => e.Message)];

    public string All() => string.Join("\n", Entries.Select(e => e.Message));

    public bool IsEnabled(LogLevel level) => true;

    public void Log(LogLevel level, string message, Exception? exception = null)
    {
        lock (entries)
            entries.Add((level, message + (exception is null ? "" : " | " + exception.Message)));
    }

    public void Log(LogLevel level, string message, IReadOnlyList<LogEventProperty> properties, Exception? exception = null) =>
        Log(level, message, exception);

    public void Log(LogEvent logEvent) => Log(logEvent.Level, logEvent.RenderedMessage, logEvent.Exception);
}

// One MySQL database of the test's own on an announced server, with a pooled source on it.
internal sealed class QaScope : IAsyncDisposable
{
    private QaScope(DatabaseServer server, string database, MySqlSource source)
    {
        Server = server;
        Database = database;
        Source = source;
    }

    public DatabaseServer Server { get; }

    public string Database { get; }

    public MySqlSource Source { get; }

    public static async Task<QaScope> OpenAsync(
        DatabaseServer server,
        string? collation = "utf8mb4_0900_bin",
        Action<MySqlSourceOptions>? tune = null,
        bool create = true
    )
    {
        string database = "drt_qa" + Qa.Hex()[..12];
        // Tracked even when the test creates the database itself, so A45 never takes it for a leak.
        MySqlServerScope.Track(database);
        if (create)
        {
            string clause = collation is null ? "" : " COLLATE " + collation;
            try
            {
                await HomeAsync(server, $"CREATE DATABASE `{database}` DEFAULT CHARACTER SET utf8mb4{clause}");
            }
            catch
            {
                MySqlServerScope.Untrack(database);
                throw;
            }
        }

        MySqlSourceOptions options = MySqlServers.Options(server);
        options.Database = database;
        tune?.Invoke(options);
        return new QaScope(server, database, new MySqlSource(options));
    }

    public static async Task HomeAsync(DatabaseServer server, string sql)
    {
        MySqlSourceOptions options = MySqlServers.Options(server);
        options.Pooling = false;
        await using var home = new MySqlSource(options);
        DatabaseConnection connection = await home.OpenConnectionAsync();
        await using (connection)
            await connection.CreateCommand(sql).ExecuteAsync();
    }

    public MySqlSourceOptions NewOptions(string? database = null)
    {
        MySqlSourceOptions options = MySqlServers.Options(Server);
        options.Database = database ?? Database;
        return options;
    }

    public DbContextOptionsBuilder<T> Builder<T>(QaLog? log = null, Action<MySqlContextOptionsBuilder>? configure = null)
        where T : DbContext
    {
        DbContextOptionsBuilder<T> builder = new DbContextOptionsBuilder<T>().UseMySql(Source, configure);
        if (log is not null)
            builder.UseLogger(log);
        return builder;
    }

    public T Open<T>(QaLog? log = null)
        where T : DbContext => (T)Activator.CreateInstance(typeof(T), Builder<T>(log).Options)!;

    public Task ExecAsync(string sql) => RunAsync(Source, sql);

    public static async Task RunAsync(DatabaseSource source, string sql)
    {
        DatabaseConnection connection = await source.OpenConnectionAsync();
        await using (connection)
            await connection.CreateCommand(sql).ExecuteAsync();
    }

    // Every column of every row as text (NULL as null); select CAST(... AS CHAR) for a non-text column.
    public Task<List<string?[]>> RowsAsync(string sql) => RowsAsync(Source, sql);

    public static async Task<List<string?[]>> RowsAsync(DatabaseSource source, string sql)
    {
        List<string?[]> rows = [];
        DatabaseConnection connection = await source.OpenConnectionAsync();
        await using (connection)
        {
            RowReader reader = await connection.CreateCommand(sql).ExecuteReaderAsync();
            await using (reader)
            {
                while (await reader.ReadAsync())
                {
                    var row = new string?[reader.FieldCount];
                    for (int i = 0; i < row.Length; i++)
                        row[i] = reader.IsNull(i) ? null : reader.GetString(i);
                    rows.Add(row);
                }
            }
        }

        return rows;
    }

    public async Task<string?> ScalarAsync(string sql)
    {
        List<string?[]> rows = await RowsAsync(sql);
        return rows.Count == 0 ? null : rows[0][0];
    }

    // The column types of one table as name -> (COLUMN_TYPE, EXTRA).
    public async Task<Dictionary<string, (string Type, string Extra)>> ColumnsAsync(string table)
    {
        List<string?[]> rows = await RowsAsync(
            "SELECT CAST(COLUMN_NAME AS CHAR), CAST(COLUMN_TYPE AS CHAR), CAST(EXTRA AS CHAR) FROM information_schema.COLUMNS "
                + $"WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME = '{table}'"
        );
        return rows.ToDictionary(r => r[0]!, r => (r[1]!.ToLowerInvariant(), r[2]!.ToLowerInvariant()));
    }

    public async ValueTask DisposeAsync()
    {
        await Source.DisposeAsync();
        await HomeAsync(Server, $"DROP DATABASE IF EXISTS `{Database}`");
        MySqlServerScope.Untrack(Database);
    }
}

// ---------------------------------------------------------------------------------------------------------------------
// A1: the two UseMySql forms
// ---------------------------------------------------------------------------------------------------------------------

public sealed class QaNote
{
    public int Id { get; set; }

    public string Title { get; set; } = "";
}

public sealed class QaNoteDb(DbContextOptions<QaNoteDb> options) : DbContext(options)
{
    public DbSet<QaNote> Notes => Set<QaNote>();

    protected override void OnModelCreating(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<QaNote>().ToTable("qa_note").Property(n => n.Title).HasMaxLength(50);
}

// Rows of the neutral shape of one raw scalar read: the value of the first column named Value.
public sealed class QaValue
{
    public long Value { get; set; }
}

[Collection("DataServers")]
public sealed class QaUseMySqlTests
{
    [Fact]
    public async Task A1_both_UseMySql_forms_save_and_query_share_one_source_per_string_and_never_dispose_a_passed_source()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        foreach (DatabaseServer server in Qa.RequireMySql())
        {
            await using QaScope scope = await QaScope.OpenAsync(server);

            // The connection string form.
            string text = Qa.ConnectionString(server, scope.Database);
            DbContextOptions<QaNoteDb> byString = new DbContextOptionsBuilder<QaNoteDb>().UseMySql(text).Options;
            long first;
            await using (var db = new QaNoteDb(byString))
            {
                await db.Database.EnsureCreatedAsync(ct);
                db.Notes.Add(new QaNote { Title = "by string" });
                await db.SaveChangesAsync(ct);
                Assert.Equal(["by string"], await db.Notes.Select(n => n.Title).ToListAsync(ct));
                first = (await db.Database.SqlQuery<long>($"SELECT CONNECTION_ID() AS Value").ToListAsync(ct)).Single();
            }

            // The same string again shares the pool, so the idle connection the first context returned serves the second.
            long second;
            await using (var db = new QaNoteDb(new DbContextOptionsBuilder<QaNoteDb>().UseMySql(text).Options))
                second = (await db.Database.SqlQuery<long>($"SELECT CONNECTION_ID() AS Value").ToListAsync(ct)).Single();
            Assert.Equal(first, second);

            // A different string (another pool) cannot reuse that connection.
            long other;
            await using (
                var db = new QaNoteDb(
                    new DbContextOptionsBuilder<QaNoteDb>()
                        .UseMySql(Qa.ConnectionString(server, scope.Database, ";Application Name=qa-a1"))
                        .Options
                )
            )
                other = (await db.Database.SqlQuery<long>($"SELECT CONNECTION_ID() AS Value").ToListAsync(ct)).Single();
            Assert.NotEqual(first, other);

            // The source form saves and queries on the same database, and disposing the context leaves the source usable.
            await using (var db = new QaNoteDb(new DbContextOptionsBuilder<QaNoteDb>().UseMySql(scope.Source).Options))
            {
                db.Notes.Add(new QaNote { Title = "by source" });
                await db.SaveChangesAsync(ct);
                Assert.Equal(["by source", "by string"], (await db.Notes.Select(n => n.Title).ToListAsync(ct)).Order().ToList());
            }

            Assert.Equal("2", await scope.ScalarAsync("SELECT CAST(COUNT(*) AS CHAR) FROM qa_note"));
            await using (var db = new QaNoteDb(new DbContextOptionsBuilder<QaNoteDb>().UseMySql(scope.Source).Options))
                Assert.Equal(2, await db.Notes.CountAsync(ct));
        }
    }
}

// ---------------------------------------------------------------------------------------------------------------------
// A5, A6: DDL of the store types
// ---------------------------------------------------------------------------------------------------------------------

public sealed class QaParent
{
    public int Id { get; set; }

    public string Label { get; set; } = "";

    public List<QaWide> Wides { get; set; } = [];
}

public sealed class QaWide
{
    public int Id { get; set; }

    public bool Flag { get; set; }

    public short Small { get; set; }

    public long Big { get; set; }

    public float Real { get; set; }

    public double Dbl { get; set; }

    public decimal Money { get; set; }

    public string Text { get; set; } = "";

    public byte[] Raw { get; set; } = [];

    public Guid Gid { get; set; }

    public DateOnly Day { get; set; }

    public TimeOnly Clock { get; set; }

    public TimeSpan Span { get; set; }

    public DateTime At { get; set; }

    public DateTimeOffset Off { get; set; }

    public uint Version { get; set; }

    public int Tag { get; set; }

    public int ParentId { get; set; }

    public QaParent? Parent { get; set; }
}

public sealed class QaWideDb(DbContextOptions<QaWideDb> options) : DbContext(options)
{
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<QaParent>().ToTable("qa_parent");
        modelBuilder.Entity<QaWide>(wide =>
        {
            wide.ToTable("qa_wide");
            wide.Property(w => w.Version).IsRowVersion();
            wide.HasIndex(w => w.Tag).HasDatabaseName("IX_qa_wide_tag");
            wide.HasIndex(w => w.Big).IsUnique().HasDatabaseName("UX_qa_wide_big");
            wide.HasOne(w => w.Parent).WithMany(p => p.Wides).HasForeignKey(w => w.ParentId);
        });
    }
}

public sealed class QaKeyed
{
    public string Code { get; set; } = "";

    public string Tag { get; set; } = "";

    public byte[] Blob { get; set; } = [];

    public string Free { get; set; } = "";

    public byte[] FreeBlob { get; set; } = [];

    public List<QaKeyedChild> Children { get; set; } = [];
}

public sealed class QaKeyedChild
{
    public int Id { get; set; }

    public string ParentCode { get; set; } = "";

    public QaKeyed? Parent { get; set; }
}

public sealed class QaLengths
{
    public int Id { get; set; }

    public string S100 { get; set; } = "";
}

public sealed class QaLengthMax
{
    public int Id { get; set; }

    public string S16383 { get; set; } = "";
}

public sealed class QaLongString
{
    public int Id { get; set; }

    public string S16384 { get; set; } = "";
}

public sealed class QaBytes65535
{
    public int Id { get; set; }

    public byte[] B { get; set; } = [];
}

public sealed class QaBytes65536
{
    public int Id { get; set; }

    public byte[] B { get; set; } = [];
}

public sealed class QaLengthMaxDb(DbContextOptions<QaLengthMaxDb> options) : DbContext(options)
{
    protected override void OnModelCreating(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<QaLengthMax>(e =>
        {
            e.ToTable("qa_lengthmax");
            e.Property(x => x.S16383).HasMaxLength(16383);
        });
}

public sealed class QaBytesMaxDb(DbContextOptions<QaBytesMaxDb> options) : DbContext(options)
{
    protected override void OnModelCreating(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<QaBytes65535>(e =>
        {
            e.ToTable("qa_bytes65535");
            e.Property(x => x.B).HasMaxLength(65535);
        });
}

public sealed class QaLengthDb(DbContextOptions<QaLengthDb> options) : DbContext(options)
{
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<QaKeyed>(keyed =>
        {
            keyed.ToTable("qa_keyed");
            keyed.HasKey(k => k.Code);
            keyed.HasIndex(k => k.Tag);
            keyed.HasIndex(k => k.Blob);
        });
        modelBuilder.Entity<QaKeyedChild>(child =>
        {
            child.ToTable("qa_keyed_child");
            child.HasOne(c => c.Parent).WithMany(k => k.Children).HasForeignKey(c => c.ParentCode);
        });
        modelBuilder.Entity<QaLengths>(e =>
        {
            e.ToTable("qa_lengths");
            e.Property(x => x.S100).HasMaxLength(100);
        });

        modelBuilder.Entity<QaLongString>(e =>
        {
            e.ToTable("qa_longstring");
            e.Property(x => x.S16384).HasMaxLength(16384);
        });
        modelBuilder.Entity<QaBytes65536>(e =>
        {
            e.ToTable("qa_bytes65536");
            e.Property(x => x.B).HasMaxLength(65536);
        });
    }
}

[Collection("DataServers")]
public sealed class QaStoreTypeDdlTests
{
    [Fact]
    public async Task A5_EnsureCreated_writes_each_column_type_identity_keys_indexes_and_foreign_keys()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        foreach (DatabaseServer server in Qa.RequireMySql())
        {
            await using QaScope scope = await QaScope.OpenAsync(server);
            await using var db = scope.Open<QaWideDb>();
            Assert.True(await db.Database.EnsureCreatedAsync(ct));

            Dictionary<string, (string Type, string Extra)> columns = await scope.ColumnsAsync("qa_wide");
            Assert.Equal("int", columns["Id"].Type);
            Assert.Contains("auto_increment", columns["Id"].Extra);
            Assert.Equal("tinyint(1)", columns["Flag"].Type);
            Assert.Equal("smallint", columns["Small"].Type);
            Assert.Equal("bigint", columns["Big"].Type);
            Assert.Equal("float", columns["Real"].Type);
            Assert.Equal("double", columns["Dbl"].Type);
            Assert.Equal("decimal(65,28)", columns["Money"].Type);
            Assert.Equal("longtext", columns["Text"].Type);
            Assert.Equal("longblob", columns["Raw"].Type);
            Assert.Equal("char(36)", columns["Gid"].Type);
            Assert.Equal("date", columns["Day"].Type);
            Assert.Equal("time(6)", columns["Clock"].Type);
            Assert.Equal("time(6)", columns["Span"].Type);
            Assert.Equal("datetime(6)", columns["At"].Type);
            Assert.Equal("datetime(6)", columns["Off"].Type);
            Assert.Equal("int unsigned", columns["Version"].Type);
            Assert.Equal("longtext", (await scope.ColumnsAsync("qa_parent"))["Label"].Type);

            // The row version column is NOT NULL DEFAULT 0.
            List<string?[]> version = await scope.RowsAsync(
                "SELECT CAST(IS_NULLABLE AS CHAR), CAST(COLUMN_DEFAULT AS CHAR) FROM information_schema.COLUMNS "
                    + "WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME = 'qa_wide' AND COLUMN_NAME = 'Version'"
            );
            Assert.Equal(["NO", "0"], version.Single());

            // The primary key, the two indexes and their uniqueness.
            List<string?[]> indexes = await scope.RowsAsync(
                "SELECT CAST(INDEX_NAME AS CHAR), CAST(COLUMN_NAME AS CHAR), CAST(NON_UNIQUE AS CHAR) FROM information_schema.STATISTICS "
                    + "WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME = 'qa_wide' ORDER BY INDEX_NAME, SEQ_IN_INDEX"
            );
            Assert.Contains(indexes, r => r is ["PRIMARY", "Id", "0"]);
            Assert.Contains(indexes, r => r is ["IX_qa_wide_tag", "Tag", "1"]);
            Assert.Contains(indexes, r => r is ["UX_qa_wide_big", "Big", "0"]);

            // The foreign key from qa_wide.ParentId to qa_parent.Id.
            List<string?[]> foreignKeys = await scope.RowsAsync(
                "SELECT CAST(COLUMN_NAME AS CHAR), CAST(REFERENCED_TABLE_NAME AS CHAR), CAST(REFERENCED_COLUMN_NAME AS CHAR) "
                    + "FROM information_schema.KEY_COLUMN_USAGE WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME = 'qa_wide' "
                    + "AND REFERENCED_TABLE_NAME IS NOT NULL"
            );
            Assert.Equal(["ParentId", "qa_parent", "Id"], foreignKeys.Single());
        }
    }

    [Fact]
    public async Task A6_unbounded_key_columns_are_255_other_unbounded_are_long_and_max_length_has_thresholds()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        foreach (DatabaseServer server in Qa.RequireMySql())
        {
            await using QaScope scope = await QaScope.OpenAsync(server);
            await using var db = scope.Open<QaLengthDb>();
            Assert.True(await db.Database.EnsureCreatedAsync(ct));

            Dictionary<string, (string Type, string Extra)> keyed = await scope.ColumnsAsync("qa_keyed");
            Assert.Equal("varchar(255)", keyed["Code"].Type); // in the primary key
            Assert.Equal("varchar(255)", keyed["Tag"].Type); // in an index
            Assert.Equal("varbinary(255)", keyed["Blob"].Type); // in an index
            Assert.Equal("longtext", keyed["Free"].Type);
            Assert.Equal("longblob", keyed["FreeBlob"].Type);
            Assert.Equal("varchar(255)", (await scope.ColumnsAsync("qa_keyed_child"))["ParentCode"].Type); // in a foreign key

            Dictionary<string, (string Type, string Extra)> lengths = await scope.ColumnsAsync("qa_lengths");
            Assert.Equal("varchar(100)", lengths["S100"].Type);

            // 16,383 characters is the largest varchar; with 4 bytes a character it leaves no room for the key column in the
            // 65,535-byte row (error 1118, which the spec expects), so the DDL text is what shows the type chosen.
            var log = new QaLog();
            await using var max = scope.Open<QaLengthMaxDb>(log);
            DatabaseServerException tooBig = await Assert.ThrowsAsync<DatabaseServerException>(() =>
                max.Database.EnsureCreatedAsync(ct)
            );
            Assert.Equal(1118, tooBig.ErrorNumber);
            Assert.Contains(
                log.Entries,
                e =>
                    e.Message.Contains("CREATE TABLE", StringComparison.Ordinal)
                    && e.Message.Contains("varchar(16383)", StringComparison.Ordinal)
            );
            Assert.Equal("longtext", (await scope.ColumnsAsync("qa_longstring"))["S16384"].Type);
            var bytesLog = new QaLog();
            await using var bytes = scope.Open<QaBytesMaxDb>(bytesLog);
            DatabaseServerException bytesTooBig = await Assert.ThrowsAsync<DatabaseServerException>(() =>
                bytes.Database.EnsureCreatedAsync(ct)
            );
            Assert.Equal(1118, bytesTooBig.ErrorNumber);
            Assert.Contains(
                bytesLog.Entries,
                e =>
                    e.Message.Contains("CREATE TABLE", StringComparison.Ordinal)
                    && e.Message.Contains("varbinary(65535)", StringComparison.Ordinal)
            );
            Assert.Equal("longblob", (await scope.ColumnsAsync("qa_bytes65536"))["B"].Type);
        }
    }
}

// ---------------------------------------------------------------------------------------------------------------------
// A7: model-building refusals on MySQL
// ---------------------------------------------------------------------------------------------------------------------

public sealed class QaIdStr
{
    public string Id { get; set; } = "";
}

public sealed class QaIdComp
{
    public int A { get; set; }

    public int B { get; set; }
}

public sealed class QaIdTwo
{
    public int Id { get; set; }

    public int Seq { get; set; }
}

public sealed class QaGenKey
{
    public int Id { get; set; }
}

public sealed class QaTs
{
    public int Id { get; set; }

    public DateTime At { get; set; }
}

public sealed class QaCollInt
{
    public int Id { get; set; }

    public int Count { get; set; }
}

public sealed class QaFkParent
{
    public string Code { get; set; } = "";

    public List<QaFkChild> Children { get; set; } = [];
}

public sealed class QaFkChild
{
    public int Id { get; set; }

    public string ParentCode { get; set; } = "";

    public QaFkParent? Parent { get; set; }
}

public sealed class QaRv
{
    public int Id { get; set; }

    public uint Version { get; set; }
}

public sealed class QaIdStrDb(DbContextOptions<QaIdStrDb> o) : DbContext(o)
{
    protected override void OnModelCreating(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<QaIdStr>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).ValueGeneratedOnAdd();
        });
}

public sealed class QaIdCompDb(DbContextOptions<QaIdCompDb> o) : DbContext(o)
{
    protected override void OnModelCreating(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<QaIdComp>(e =>
        {
            e.HasKey(nameof(QaIdComp.A), nameof(QaIdComp.B));
            e.Property(x => x.A).ValueGeneratedOnAdd();
        });
}

public sealed class QaIdTwoDb(DbContextOptions<QaIdTwoDb> o) : DbContext(o)
{
    protected override void OnModelCreating(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<QaIdTwo>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).ValueGeneratedOnAdd();
            e.Property(x => x.Seq).ValueGeneratedOnAdd();
        });
}

public sealed class QaGenKeyDb(DbContextOptions<QaGenKeyDb> o) : DbContext(o)
{
    protected override void OnModelCreating(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<QaGenKey>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasDefaultValueSql("7");
        });
}

public sealed class QaTsDb(DbContextOptions<QaTsDb> o) : DbContext(o)
{
    protected override void OnModelCreating(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<QaTs>(e => e.Property(x => x.At).HasColumnType("timestamp"));
}

public sealed class QaCollIntDb(DbContextOptions<QaCollIntDb> o) : DbContext(o)
{
    protected override void OnModelCreating(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<QaCollInt>(e => e.Property(x => x.Count).UseCollation("utf8mb4_bin"));
}

public sealed class QaFkCollDb(DbContextOptions<QaFkCollDb> o) : DbContext(o)
{
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<QaFkParent>(e =>
        {
            e.HasKey(x => x.Code);
            e.Property(x => x.Code).UseCollation("utf8mb4_bin");
        });
        modelBuilder.Entity<QaFkChild>(e =>
        {
            e.HasOne(x => x.Parent).WithMany(p => p.Children).HasForeignKey(x => x.ParentCode);
            e.Property(x => x.ParentCode).UseCollation("utf8mb4_0900_ai_ci");
        });
    }
}

public sealed class QaRvBadDb(DbContextOptions<QaRvBadDb> o) : DbContext(o)
{
    protected override void OnModelCreating(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<QaRv>(e => e.Property(x => x.Version).IsRowVersion().HasColumnType("bigint"));
}

public sealed class QaRvNamedDb(DbContextOptions<QaRvNamedDb> o) : DbContext(o)
{
    protected override void OnModelCreating(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<QaRv>(e =>
        {
            e.ToTable("qa_rv");
            e.Property(x => x.Version).IsRowVersion().HasColumnName("Revision");
        });
}

[Collection("DataServers")]
public sealed class QaModelRefusalTests
{
    private static async Task FailsAsync<T>(string entity, params string[] names)
        where T : DbContext
    {
        foreach (DatabaseServer server in Qa.RequireMySql())
        {
            await using QaScope scope = await QaScope.OpenAsync(server);
            var log = new QaLog();
            await using T db = scope.Open<T>(log);
            Exception error = await Assert.ThrowsAnyAsync<Exception>(() =>
                db.Database.EnsureCreatedAsync(TestContext.Current.CancellationToken)
            );
            Assert.IsType<InvalidOperationException>(error);
            Assert.Contains(entity, error.Message, StringComparison.Ordinal);
            foreach (string name in names)
                Assert.Contains(name, error.Message, StringComparison.Ordinal);
            Assert.Empty(log.Statements());
            Assert.Equal(
                "0",
                await scope.ScalarAsync(
                    "SELECT CAST(COUNT(*) AS CHAR) FROM information_schema.TABLES WHERE TABLE_SCHEMA = DATABASE()"
                )
            );
        }
    }

    [Fact]
    public Task A7_identity_on_a_non_integer_property_fails_model_building() => FailsAsync<QaIdStrDb>("QaIdStr", "Id");

    [Fact]
    public Task A7_identity_on_a_column_that_is_not_the_keys_only_column_fails_model_building() =>
        FailsAsync<QaIdCompDb>("QaIdComp", "A");

    [Fact]
    public Task A7_identity_on_two_properties_of_one_entity_fails_model_building() => FailsAsync<QaIdTwoDb>("QaIdTwo", "Seq");

    [Fact]
    public Task A7_a_database_generated_key_that_is_not_auto_increment_fails_model_building() =>
        FailsAsync<QaGenKeyDb>("QaGenKey", "Id");

    [Fact]
    public Task A7_a_timestamp_column_type_fails_model_building() => FailsAsync<QaTsDb>("QaTs", "At");

    [Fact]
    public Task A7_a_collation_on_a_non_string_property_fails_model_building() => FailsAsync<QaCollIntDb>("QaCollInt", "Count");

    [Fact]
    public Task A7_a_foreign_key_whose_two_collations_differ_fails_model_building() =>
        FailsAsync<QaFkCollDb>("QaFkChild", "ParentCode", "Code");

    [Fact]
    public Task A7_a_row_version_with_a_refused_configuration_fails_model_building() => FailsAsync<QaRvBadDb>("QaRv", "Version");

    [Fact]
    public async Task A7_a_row_version_with_HasColumnName_is_accepted()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        foreach (DatabaseServer server in Qa.RequireMySql())
        {
            await using QaScope scope = await QaScope.OpenAsync(server);
            await using var db = scope.Open<QaRvNamedDb>();
            Assert.True(await db.Database.EnsureCreatedAsync(ct));
            Dictionary<string, (string Type, string Extra)> columns = await scope.ColumnsAsync("qa_rv");
            Assert.Equal("int unsigned", columns["Revision"].Type);
            Assert.False(columns.ContainsKey("Version"));
        }
    }
}

// ---------------------------------------------------------------------------------------------------------------------
// A8, A9: collations
// ---------------------------------------------------------------------------------------------------------------------

public sealed class QaCollRow
{
    public int Id { get; set; }

    public string Plain { get; set; } = "";

    public string Own { get; set; } = "";
}

public sealed class QaCollOwnDb(DbContextOptions<QaCollOwnDb> o) : DbContext(o)
{
    protected override void OnModelCreating(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<QaCollRow>(e =>
        {
            e.ToTable("qa_coll");
            e.Property(x => x.Own).UseCollation("utf8mb4_0900_bin");
        });
}

public sealed class QaCollModelDb(DbContextOptions<QaCollModelDb> o) : DbContext(o)
{
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.UseCollation("utf8mb4_bin");
        modelBuilder.Entity<QaCollRow>(e =>
        {
            e.ToTable("qa_coll");
            e.Property(x => x.Own).UseCollation("utf8mb4_0900_bin");
        });
    }
}

public sealed class QaCollNoneDb(DbContextOptions<QaCollNoneDb> o) : DbContext(o)
{
    protected override void OnModelCreating(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<QaCollRow>(e => e.ToTable("qa_coll"));
}

public sealed class QaPgCollOwnDb(DbContextOptions<QaPgCollOwnDb> o) : DbContext(o)
{
    protected override void OnModelCreating(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<QaCollRow>(e =>
        {
            e.ToTable("qa_coll");
            e.Property(x => x.Own).UseCollation("C");
        });
}

public sealed class QaPgCollModelDb(DbContextOptions<QaPgCollModelDb> o) : DbContext(o)
{
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.UseCollation("C");
        modelBuilder.Entity<QaCollRow>(e => e.ToTable("qa_coll"));
    }
}

public sealed class QaPgCollNoneDb(DbContextOptions<QaPgCollNoneDb> o) : DbContext(o)
{
    protected override void OnModelCreating(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<QaCollRow>(e => e.ToTable("qa_coll"));
}

public sealed class QaCollParent
{
    public string Code { get; set; } = "";

    public List<QaCollChild> Children { get; set; } = [];
}

public sealed class QaCollChild
{
    public int Id { get; set; }

    public string ParentCode { get; set; } = "";

    public QaCollParent? Parent { get; set; }
}

public sealed class QaCollFkDb(DbContextOptions<QaCollFkDb> o) : DbContext(o)
{
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<QaCollParent>(e =>
        {
            e.ToTable("qa_coll_parent");
            e.HasKey(x => x.Code);
            e.Property(x => x.Code).UseCollation("utf8mb4_bin");
        });
        modelBuilder.Entity<QaCollChild>(e =>
        {
            e.ToTable("qa_coll_child");
            e.HasOne(x => x.Parent).WithMany(p => p.Children).HasForeignKey(x => x.ParentCode);
        });
    }
}

public sealed class QaPerson
{
    public int Id { get; set; }

    public string Name { get; set; } = "";
}

public sealed class QaPersonDefaultDb(DbContextOptions<QaPersonDefaultDb> o) : DbContext(o)
{
    protected override void OnModelCreating(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<QaPerson>(e =>
        {
            e.ToTable("qa_person");
            e.Property(x => x.Name).HasMaxLength(50);
        });
}

public sealed class QaPersonBinDb(DbContextOptions<QaPersonBinDb> o) : DbContext(o)
{
    protected override void OnModelCreating(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<QaPerson>(e =>
        {
            e.ToTable("qa_person");
            e.Property(x => x.Name).HasMaxLength(50).UseCollation("utf8mb4_0900_bin");
        });
}

[Collection("DataServers")]
public sealed class QaCollationTests
{
    private static string Create(QaLog log) =>
        string.Join("\n", log.Statements().Where(s => s.Contains("CREATE TABLE", StringComparison.Ordinal)));

    [Fact]
    public async Task A8_UseCollation_writes_COLLATE_on_mysql_per_property_per_model_and_not_at_all_without_either()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        foreach (DatabaseServer server in Qa.RequireMySql())
        {
            // A property's collation only.
            await using (QaScope scope = await QaScope.OpenAsync(server, collation: null))
            {
                var log = new QaLog();
                await using var db = scope.Open<QaCollOwnDb>(log);
                await db.Database.EnsureCreatedAsync(ct);
                Assert.Equal(1, Count(Create(log), "COLLATE"));
                Assert.Equal("utf8mb4_0900_bin", await Collation(scope, "qa_coll", "Own"));
                Assert.Equal("utf8mb4_0900_ai_ci", await Collation(scope, "qa_coll", "Plain"));
            }

            // The model's collation reaches every string column without its own; a property's wins.
            await using (QaScope scope = await QaScope.OpenAsync(server, collation: null))
            {
                var log = new QaLog();
                await using var db = scope.Open<QaCollModelDb>(log);
                await db.Database.EnsureCreatedAsync(ct);
                Assert.Equal("utf8mb4_bin", await Collation(scope, "qa_coll", "Plain"));
                Assert.Equal("utf8mb4_0900_bin", await Collation(scope, "qa_coll", "Own"));
            }

            // Neither: no COLLATE in the DDL at all.
            await using (QaScope scope = await QaScope.OpenAsync(server, collation: null))
            {
                var log = new QaLog();
                await using var db = scope.Open<QaCollNoneDb>(log);
                await db.Database.EnsureCreatedAsync(ct);
                string ddl = Create(log);
                Assert.Contains("CREATE TABLE", ddl, StringComparison.Ordinal);
                Assert.DoesNotContain("COLLATE", ddl, StringComparison.OrdinalIgnoreCase);
            }

            // A foreign key string column with no collation takes its principal column's.
            await using (QaScope scope = await QaScope.OpenAsync(server, collation: null))
            {
                await using var db = scope.Open<QaCollFkDb>();
                await db.Database.EnsureCreatedAsync(ct);
                Assert.Equal("utf8mb4_bin", await Collation(scope, "qa_coll_parent", "Code"));
                Assert.Equal("utf8mb4_bin", await Collation(scope, "qa_coll_child", "ParentCode"));
            }
        }
    }

    [Fact]
    public async Task A8_UseCollation_writes_COLLATE_on_postgresql_too()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        List<DatabaseServer> servers = Qa.PostgresServers();
        Assert.SkipUnless(servers.Count > 0, "no PostgreSQL server announced");
        foreach (DatabaseServer server in servers)
        {
            string schema = "qa_" + Qa.Hex();
            var home = new Darkraise.Data.Drivers.Postgres.PostgresSource(Pg(server, null));
            try
            {
                await QaScope.RunAsync(home, $"CREATE SCHEMA {schema}");
                await using var source = new Darkraise.Data.Drivers.Postgres.PostgresSource(Pg(server, schema));

                async Task<string> Run<T>(Func<DbContextOptions<T>, T> make)
                    where T : DbContext
                {
                    var log = new QaLog();
                    await using T db = make(new DbContextOptionsBuilder<T>().UsePostgres(source).UseLogger(log).Options);
                    await db.Database.EnsureCreatedAsync(ct);
                    await db.Database.ExecuteSqlRawAsync("DROP TABLE qa_coll", ct);
                    return Create(log);
                }

                string own = await Run<QaPgCollOwnDb>(o => new QaPgCollOwnDb(o));
                Assert.Equal(1, Count(own, "COLLATE"));
                Assert.Contains("COLLATE \"C\"", own, StringComparison.Ordinal);

                string model = await Run<QaPgCollModelDb>(o => new QaPgCollModelDb(o));
                Assert.Equal(2, Count(model, "COLLATE \"C\""));

                string none = await Run<QaPgCollNoneDb>(o => new QaPgCollNoneDb(o));
                Assert.Contains("CREATE TABLE", none, StringComparison.Ordinal);
                Assert.DoesNotContain("COLLATE", none, StringComparison.OrdinalIgnoreCase);
            }
            finally
            {
                try
                {
                    await QaScope.RunAsync(home, $"DROP SCHEMA IF EXISTS {schema} CASCADE");
                }
                finally
                {
                    await home.DisposeAsync();
                }
            }
        }
    }

    private static Darkraise.Data.Drivers.Postgres.PostgresSourceOptions Pg(DatabaseServer server, string? searchPath) =>
        new()
        {
            Host = server.Host,
            Port = server.Port,
            Database = server.Database,
            Username = server.User,
            Password = server.Password,
            SslMode = Darkraise.Data.Drivers.Postgres.PostgresSslMode.Disable,
            SearchPath = searchPath,
        };

    private static int Count(string text, string needle) =>
        (text.Length - text.Replace(needle, "", StringComparison.Ordinal).Length) / needle.Length;

    private static async Task<string?> Collation(QaScope scope, string table, string column) =>
        await scope.ScalarAsync(
            "SELECT CAST(COLLATION_NAME AS CHAR) FROM information_schema.COLUMNS WHERE TABLE_SCHEMA = DATABASE() "
                + $"AND TABLE_NAME = '{table}' AND COLUMN_NAME = '{column}'"
        );

    [Fact]
    public async Task A9_a_default_collation_column_compares_case_insensitively_and_a_binary_one_does_not()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        foreach (DatabaseServer server in Qa.RequireMySql())
        {
            await using (QaScope scope = await QaScope.OpenAsync(server, collation: null))
            {
                await using var db = scope.Open<QaPersonDefaultDb>();
                await db.Database.EnsureCreatedAsync(ct);
                db.Add(new QaPerson { Name = "Bob" });
                await db.SaveChangesAsync(ct);
                List<QaPerson> found = await db.Set<QaPerson>().AsNoTracking().Where(p => p.Name == "bob").ToListAsync(ct);
                Assert.Equal(["Bob"], found.Select(p => p.Name));
            }

            await using (QaScope scope = await QaScope.OpenAsync(server, collation: null))
            {
                await using var db = scope.Open<QaPersonBinDb>();
                await db.Database.EnsureCreatedAsync(ct);
                db.Add(new QaPerson { Name = "Bob" });
                await db.SaveChangesAsync(ct);
                Assert.Empty(await db.Set<QaPerson>().AsNoTracking().Where(p => p.Name == "bob").ToListAsync(ct));
                Assert.Single(await db.Set<QaPerson>().AsNoTracking().Where(p => p.Name == "Bob").ToListAsync(ct));
            }
        }
    }
}

// ---------------------------------------------------------------------------------------------------------------------
// A10, A11: DateTime kinds and every scalar kind
// ---------------------------------------------------------------------------------------------------------------------

public sealed class QaStamp
{
    public int Id { get; set; }

    public DateTime At { get; set; }
}

public sealed class QaStampDb(DbContextOptions<QaStampDb> o) : DbContext(o)
{
    protected override void OnModelCreating(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<QaStamp>(e => e.ToTable("qa_stamp"));
}

public sealed class QaScalar
{
    public int Id { get; set; }

    public bool Flag { get; set; }

    public short Small { get; set; }

    public int Number { get; set; }

    public long Big { get; set; }

    public float Real { get; set; }

    public double Dbl { get; set; }

    public decimal Money { get; set; }

    public string Text { get; set; } = "";

    public byte[] Raw { get; set; } = [];

    public Guid Gid { get; set; }

    public DateOnly Day { get; set; }

    public TimeOnly Clock { get; set; }

    public TimeSpan Span { get; set; }

    public DateTime At { get; set; }

    public DateTimeOffset Off { get; set; }
}

public sealed class QaScalarDb(DbContextOptions<QaScalarDb> o) : DbContext(o)
{
    protected override void OnModelCreating(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<QaScalar>(e => e.ToTable("qa_scalar"));
}

public sealed class QaUnsigned
{
    public int Id { get; set; }

    public int Small { get; set; }

    public long Wide { get; set; }
}

public sealed class QaUnsignedDb(DbContextOptions<QaUnsignedDb> o) : DbContext(o)
{
    protected override void OnModelCreating(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<QaUnsigned>(e =>
        {
            e.ToTable("qa_unsigned");
            e.Property(x => x.Small).HasColumnType("int unsigned");
            e.Property(x => x.Wide).HasColumnType("bigint unsigned");
        });
}

[Collection("DataServers")]
public sealed class QaValueTests
{
    [Fact]
    public async Task A10_a_local_or_unspecified_DateTime_is_refused_before_any_io_and_every_read_is_utc()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;

        // A source on a port nothing listens on: any I/O would be a DatabaseException.
        var listener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        listener.Start();
        int port = ((System.Net.IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        await using var dead = new MySqlSource(
            new MySqlSourceOptions
            {
                Server = "127.0.0.1",
                Port = port,
                UserId = "u",
                Password = "p",
                Database = "d",
                SslMode = MySqlSslMode.None,
            }
        );
        foreach (DateTimeKind kind in new[] { DateTimeKind.Local, DateTimeKind.Unspecified })
        {
            await using var db = new QaStampDb(new DbContextOptionsBuilder<QaStampDb>().UseMySql(dead).Options);
            db.Add(new QaStamp { At = new DateTime(2026, 12, 11, 8, 30, 0, kind) });
            Exception error = await Assert.ThrowsAnyAsync<Exception>(() => db.SaveChangesAsync(ct));
            Assert.True(error.InnerException is ArgumentException, "the save was not refused by the value check: " + error);
            Assert.Contains("Kind", error.Message, StringComparison.Ordinal);
        }

        await using (var control = new QaStampDb(new DbContextOptionsBuilder<QaStampDb>().UseMySql(dead).Options))
        {
            control.Add(new QaStamp { At = new DateTime(2026, 12, 11, 8, 30, 0, DateTimeKind.Utc) });
            Exception reached = await Assert.ThrowsAnyAsync<DatabaseException>(() => control.SaveChangesAsync(ct));
            Assert.False(reached.InnerException is ArgumentException, "the control did not reach the network: " + reached);
        }

        foreach (DatabaseServer server in Qa.RequireMySql())
        {
            await using QaScope scope = await QaScope.OpenAsync(server);
            var log = new QaLog();
            await using (var setup = scope.Open<QaStampDb>(log))
                await setup.Database.EnsureCreatedAsync(ct);
            int created = log.Statements().Count;
            foreach (DateTimeKind kind in new[] { DateTimeKind.Local, DateTimeKind.Unspecified })
            {
                await using var db = scope.Open<QaStampDb>(log);
                db.Add(new QaStamp { At = new DateTime(2026, 12, 11, 8, 30, 0, kind) });
                Exception error = await Assert.ThrowsAnyAsync<Exception>(() => db.SaveChangesAsync(ct));
                Assert.True(error.InnerException is ArgumentException, error.ToString());
            }

            Assert.DoesNotContain(log.Statements().Skip(created), s => s.Contains("INSERT", StringComparison.Ordinal));
            Assert.Equal("0", await scope.ScalarAsync("SELECT CAST(COUNT(*) AS CHAR) FROM qa_stamp"));

            await using (var db = scope.Open<QaStampDb>())
            {
                db.Add(new QaStamp { At = new DateTime(2026, 12, 11, 8, 30, 15, 250, DateTimeKind.Utc).AddTicks(10) });
                await db.SaveChangesAsync(ct);
            }

            await scope.ExecAsync("INSERT INTO qa_stamp (At) VALUES ('2020-01-02 03:04:05.678901')");
            await using (var db = scope.Open<QaStampDb>())
            {
                List<QaStamp> all = await db.Set<QaStamp>().AsNoTracking().OrderBy(s => s.Id).ToListAsync(ct);
                Assert.Equal(2, all.Count);
                Assert.All(all, s => Assert.Equal(DateTimeKind.Utc, s.At.Kind));
                Assert.Equal(new DateTime(2020, 1, 2, 3, 4, 5, DateTimeKind.Utc).AddTicks(6789010), all[1].At);
                QaStamp tracked = (await db.Set<QaStamp>().FindAsync([all[0].Id], ct))!;
                Assert.Equal(DateTimeKind.Utc, tracked.At.Kind);
            }
        }
    }

    private static QaScalar Sample(Guid gid) =>
        new()
        {
            Flag = true,
            Small = -12345,
            Number = int.MinValue + 7,
            Big = long.MaxValue - 3,
            Real = 1.5f,
            Dbl = 2.25,
            Money = 1234567890.123456789012345678m,
            Text = "héllo ✓ 日本",
            Raw = [0, 1, 2, 254, 255],
            Gid = gid,
            Day = new DateOnly(2026, 12, 11),
            Clock = new TimeOnly(13, 14, 15, 123).Add(TimeSpan.FromTicks(450)),
            Span = TimeSpan.FromHours(30).Add(TimeSpan.FromTicks(120)),
            At = new DateTime(2026, 12, 11, 8, 30, 15, DateTimeKind.Utc).AddTicks(1234560),
            Off = new DateTimeOffset(2026, 12, 11, 15, 30, 15, TimeSpan.FromHours(7)).AddTicks(1230),
        };

    [Fact]
    public async Task A11_every_scalar_kind_round_trips_through_save_find_and_query_under_both_guid_formats()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        foreach (DatabaseServer server in Qa.RequireMySql())
        foreach (MySqlGuidFormat format in new[] { MySqlGuidFormat.Char36, MySqlGuidFormat.Binary16 })
        {
            await using QaScope scope = await QaScope.OpenAsync(server, tune: o => o.GuidFormat = format);
            await using (var setup = scope.Open<QaScalarDb>())
                await setup.Database.EnsureCreatedAsync(ct);
            Assert.Equal(
                format == MySqlGuidFormat.Char36 ? "char(36)" : "binary(16)",
                (await scope.ColumnsAsync("qa_scalar"))["Gid"].Type
            );

            var expected = Sample(Guid.NewGuid());
            int id;
            await using (var db = scope.Open<QaScalarDb>())
            {
                db.Add(expected);
                await db.SaveChangesAsync(ct);
                id = expected.Id;
            }

            await using (var db = scope.Open<QaScalarDb>())
            {
                QaScalar found = (await db.Set<QaScalar>().FindAsync([id], ct))!;
                AssertSame(expected, found);
            }

            await using (var db = scope.Open<QaScalarDb>())
            {
                QaScalar queried = await db.Set<QaScalar>().AsNoTracking().SingleAsync(x => x.Id == id, ct);
                AssertSame(expected, queried);
            }

            await using (var db = scope.Open<QaScalarDb>())
            {
                IQueryable<QaScalar> set = db.Set<QaScalar>().AsNoTracking();
                Guid gid = expected.Gid;
                decimal money = expected.Money;
                DateTimeOffset off = expected.Off;
                DateTime at = expected.At;
                string text = expected.Text;
                Assert.Equal(id, (await set.Where(x => x.Gid == gid).SingleAsync(ct)).Id);
                Assert.Equal(id, (await set.Where(x => x.Money == money).SingleAsync(ct)).Id);
                Assert.Equal(id, (await set.Where(x => x.Off == off).SingleAsync(ct)).Id);
                Assert.Equal(id, (await set.Where(x => x.At == at).SingleAsync(ct)).Id);
                Assert.Equal(id, (await set.Where(x => x.Text == text).SingleAsync(ct)).Id);
                Assert.Equal(id, (await set.Where(x => x.Flag && x.Big == expected.Big).SingleAsync(ct)).Id);
            }
        }
    }

    private static void AssertSame(QaScalar e, QaScalar f)
    {
        Assert.Equal(e.Flag, f.Flag);
        Assert.Equal(e.Small, f.Small);
        Assert.Equal(e.Number, f.Number);
        Assert.Equal(e.Big, f.Big);
        Assert.Equal(e.Real, f.Real);
        Assert.Equal(e.Dbl, f.Dbl);
        Assert.Equal(e.Money, f.Money);
        Assert.Equal(e.Text, f.Text);
        Assert.Equal(e.Raw, f.Raw);
        Assert.Equal(e.Gid, f.Gid);
        Assert.Equal(e.Day, f.Day);
        Assert.Equal(e.Clock, f.Clock);
        Assert.Equal(e.Span, f.Span);
        Assert.Equal(e.At.Ticks, f.At.Ticks);
        Assert.Equal(DateTimeKind.Utc, f.At.Kind);
        Assert.Equal(e.Off.UtcTicks, f.Off.UtcTicks);
        Assert.Equal(TimeSpan.Zero, f.Off.Offset);
    }

    [Fact]
    public async Task A11_unsigned_columns_read_their_value_arithmetic_returns_csharps_value_and_a_huge_value_fails_naming_the_column()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        foreach (DatabaseServer server in Qa.RequireMySql())
        {
            await using QaScope scope = await QaScope.OpenAsync(server);
            await using var db = scope.Open<QaUnsignedDb>();
            await db.Database.EnsureCreatedAsync(ct);
            Assert.Equal("int unsigned", (await scope.ColumnsAsync("qa_unsigned"))["Small"].Type);
            db.Add(new QaUnsigned { Small = 5, Wide = 7 });
            await db.SaveChangesAsync(ct);

            Assert.Equal([5], await db.Set<QaUnsigned>().Select(x => x.Small).ToListAsync(ct));
            Assert.Equal([-5], await db.Set<QaUnsigned>().Select(x => x.Small - 10).ToListAsync(ct));
            Assert.Equal([-3L], await db.Set<QaUnsigned>().Select(x => x.Wide - 10).ToListAsync(ct));
            Assert.Single(await db.Set<QaUnsigned>().AsNoTracking().Where(x => x.Small - 10 < 0).ToListAsync(ct));

            await scope.ExecAsync("UPDATE qa_unsigned SET Wide = 18446744073709551615");
            Exception error = await Assert.ThrowsAnyAsync<Exception>(() => db.Set<QaUnsigned>().AsNoTracking().ToListAsync(ct));
            Assert.Contains("Wide", error.Message, StringComparison.Ordinal);
        }
    }
}

// ---------------------------------------------------------------------------------------------------------------------
// A12, A13: the row version counter
// ---------------------------------------------------------------------------------------------------------------------

public sealed class QaTea
{
    public int Id { get; set; }

    public string Name { get; set; } = "";

    public uint Version { get; set; }
}

public sealed class QaTeaDb(DbContextOptions<QaTeaDb> o) : DbContext(o)
{
    protected override void OnModelCreating(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<QaTea>(e =>
        {
            e.ToTable("qa_tea");
            e.Property(x => x.Name).HasMaxLength(50);
            e.Property(x => x.Version).IsRowVersion();
        });
}

[Collection("DataServers")]
public sealed class QaRowVersionTests
{
    // The statements of the log since a mark, without the transaction's own.
    private static List<string> Since(QaLog log, int mark) =>
        [
            .. log.Statements()
                .Skip(mark)
                .Select(s => s[(s.IndexOf("): ", StringComparison.Ordinal) + 3)..])
                .Where(s =>
                    !s.StartsWith("BEGIN", StringComparison.Ordinal) && !s.StartsWith("COMMIT", StringComparison.Ordinal)
                ),
        ];

    [Fact]
    public async Task A12_the_counter_is_an_unsigned_default_zero_column_bumped_without_a_read_back_and_wrapping()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        foreach (DatabaseServer server in Qa.RequireMySql())
        {
            await using QaScope scope = await QaScope.OpenAsync(server);
            var log = new QaLog();
            await using (var setup = scope.Open<QaTeaDb>(log))
                await setup.Database.EnsureCreatedAsync(ct);
            Assert.Equal("int unsigned", (await scope.ColumnsAsync("qa_tea"))["Version"].Type);
            Assert.Equal(
                ["NO", "0"],
                (
                    await scope.RowsAsync(
                        "SELECT CAST(IS_NULLABLE AS CHAR), CAST(COLUMN_DEFAULT AS CHAR) FROM information_schema.COLUMNS "
                            + "WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME = 'qa_tea' AND COLUMN_NAME = 'Version'"
                    )
                ).Single()
            );

            // An insert writes the property's own value, with nothing read back.
            var tea = new QaTea { Name = "a", Version = 5 };
            int mark = log.Statements().Count;
            await using var db = scope.Open<QaTeaDb>(log);
            db.Add(tea);
            await db.SaveChangesAsync(ct);
            List<string> sent = Since(log, mark);
            Assert.Single(sent);
            Assert.StartsWith("INSERT", sent[0], StringComparison.Ordinal);
            Assert.Equal("5", await scope.ScalarAsync($"SELECT CAST(Version AS CHAR) FROM qa_tea WHERE Id = {tea.Id}"));
            Assert.Equal(5u, tea.Version);

            // An update writes the next value in the same statement and reads nothing back.
            tea.Name = "b";
            mark = log.Statements().Count;
            await db.SaveChangesAsync(ct);
            sent = Since(log, mark);
            Assert.Single(sent);
            Assert.StartsWith("UPDATE", sent[0], StringComparison.Ordinal);
            Assert.Equal("6", await scope.ScalarAsync($"SELECT CAST(Version AS CHAR) FROM qa_tea WHERE Id = {tea.Id}"));
            Assert.Equal(6u, tea.Version);

            // The counter wraps from uint.MaxValue to 0.
            await scope.ExecAsync($"UPDATE qa_tea SET Version = 4294967295 WHERE Id = {tea.Id}");
            await using (var wrap = scope.Open<QaTeaDb>())
            {
                QaTea loaded = (await wrap.Set<QaTea>().FindAsync([tea.Id], ct))!;
                Assert.Equal(uint.MaxValue, loaded.Version);
                loaded.Name = "wrapped";
                await wrap.SaveChangesAsync(ct);
                Assert.Equal(0u, loaded.Version);
            }

            Assert.Equal("0", await scope.ScalarAsync($"SELECT CAST(Version AS CHAR) FROM qa_tea WHERE Id = {tea.Id}"));

            // A delete adds the condition and writes no SET.
            await using (var del = scope.Open<QaTeaDb>(log))
            {
                QaTea loaded = (await del.Set<QaTea>().FindAsync([tea.Id], ct))!;
                del.Remove(loaded);
                mark = log.Statements().Count;
                await del.SaveChangesAsync(ct);
                sent = Since(log, mark);
                Assert.Single(sent);
                Assert.StartsWith("DELETE", sent[0], StringComparison.Ordinal);
                Assert.DoesNotContain(" SET ", sent[0], StringComparison.OrdinalIgnoreCase);
                Assert.Contains("Version", sent[0], StringComparison.Ordinal);
            }
        }
    }

    [Fact]
    public async Task A12_a_concurrent_change_throws_and_ExecuteUpdateAsync_bumps_the_counter()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        foreach (DatabaseServer server in Qa.RequireMySql())
        {
            await using QaScope scope = await QaScope.OpenAsync(server);
            await using (var setup = scope.Open<QaTeaDb>())
            {
                await setup.Database.EnsureCreatedAsync(ct);
                setup.Add(new QaTea { Name = "x" });
                await setup.SaveChangesAsync(ct);
            }

            await using var first = scope.Open<QaTeaDb>();
            await using var second = scope.Open<QaTeaDb>();
            QaTea a = await first.Set<QaTea>().SingleAsync(ct);
            QaTea b = await second.Set<QaTea>().SingleAsync(ct);
            a.Name = "first";
            await first.SaveChangesAsync(ct);
            b.Name = "second";
            await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => second.SaveChangesAsync(ct));
            Assert.Equal("first", await scope.ScalarAsync("SELECT Name FROM qa_tea"));

            await using (var bulk = scope.Open<QaTeaDb>())
            {
                int before = int.Parse(
                    (await scope.ScalarAsync("SELECT CAST(Version AS CHAR) FROM qa_tea"))!,
                    CultureInfo.InvariantCulture
                );
                Assert.Equal(1, await bulk.Set<QaTea>().ExecuteUpdateAsync(s => s.SetProperty(t => t.Name, "bulk"), ct));
                Assert.Equal(
                    (before + 1).ToString(CultureInfo.InvariantCulture),
                    await scope.ScalarAsync("SELECT CAST(Version AS CHAR) FROM qa_tea")
                );
            }

            await scope.ExecAsync("UPDATE qa_tea SET Version = 4294967295");
            await using (var bulk = scope.Open<QaTeaDb>())
                await bulk.Set<QaTea>().ExecuteUpdateAsync(s => s.SetProperty(t => t.Name, "wrap"), ct);
            Assert.Equal("0", await scope.ScalarAsync("SELECT CAST(Version AS CHAR) FROM qa_tea"));
        }
    }

    [Fact]
    public async Task A13_a_raw_update_that_leaves_the_counter_unchanged_goes_undetected_and_the_porting_guide_names_it()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        foreach (DatabaseServer server in Qa.RequireMySql())
        {
            await using QaScope scope = await QaScope.OpenAsync(server);
            await using var db = scope.Open<QaTeaDb>();
            await db.Database.EnsureCreatedAsync(ct);
            var tea = new QaTea { Name = "orm" };
            db.Add(tea);
            await db.SaveChangesAsync(ct);

            await scope.ExecAsync("UPDATE qa_tea SET Name = 'raw'");
            tea.Name = "orm again";
            await db.SaveChangesAsync(ct); // no DbUpdateConcurrencyException: the counter did not move
            Assert.Equal("orm again", await scope.ScalarAsync("SELECT Name FROM qa_tea"));
        }

        string guide = File.ReadAllText(Path.Combine(RepositoryRoot(), "src", "Darkraise", "Data", "PORTING.md"));
        int start = guide.IndexOf("### MySQL", StringComparison.Ordinal);
        Assert.True(start >= 0, "PORTING.md has no MySQL section");
        string mysql = guide[start..];
        int end = mysql.IndexOf("\n## ", StringComparison.Ordinal);
        mysql = end > 0 ? mysql[..end] : mysql;
        string[] paragraphs = mysql.Split("\n\n");
        Assert.Contains(
            paragraphs,
            p =>
                p.Contains("row version", StringComparison.OrdinalIgnoreCase)
                && p.Contains("raw SQL", StringComparison.Ordinal)
                && p.Contains("not detected", StringComparison.OrdinalIgnoreCase)
        );
    }

    internal static string RepositoryRoot()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !File.Exists(Path.Combine(dir, "Darkraise Framework.slnx")))
            dir = Path.GetDirectoryName(dir);
        return dir ?? throw new InvalidOperationException("repository root not found");
    }
}

// ---------------------------------------------------------------------------------------------------------------------
// A14 to A17: saving, failures, transactions and retries
// ---------------------------------------------------------------------------------------------------------------------

public sealed class QaCustomer
{
    public int Id { get; set; }

    public string Name { get; set; } = "";

    public List<QaOrder> Orders { get; set; } = [];
}

public sealed class QaOrder
{
    public int Id { get; set; }

    public int CustomerId { get; set; }

    public QaCustomer? Customer { get; set; }

    public DateTime CreatedAt { get; set; }

    public List<QaLine> Lines { get; set; } = [];
}

public sealed class QaLine
{
    public int Id { get; set; }

    public int OrderId { get; set; }

    public QaOrder? Order { get; set; }

    public int Qty { get; set; }

    public string? Note { get; set; }
}

public sealed class QaUniq
{
    public int Id { get; set; }

    public string Code { get; set; } = "";
}

public sealed class QaGen
{
    public int Id { get; set; }

    public string Name { get; set; } = "";

    public string? Remark { get; set; }
}

public sealed class QaSaveDb(DbContextOptions<QaSaveDb> options) : DbContext(options)
{
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<QaCustomer>(e => e.ToTable("qa_customer").Property(x => x.Name).HasMaxLength(50));
        modelBuilder.Entity<QaOrder>(e =>
        {
            e.ToTable("qa_order");
            e.Property(x => x.CreatedAt).HasDefaultValueSql("CURRENT_TIMESTAMP(6)");
            e.HasOne(o => o.Customer).WithMany(c => c.Orders).HasForeignKey(o => o.CustomerId);
        });
        modelBuilder.Entity<QaLine>(e =>
        {
            e.ToTable("qa_line");
            e.Property(x => x.Note).HasDefaultValueSql("'n/a'");
            e.HasOne(l => l.Order).WithMany(o => o.Lines).HasForeignKey(l => l.OrderId);
        });
        modelBuilder.Entity<QaUniq>(e =>
        {
            e.ToTable("qa_uniq");
            e.Property(x => x.Code).HasMaxLength(50);
            e.HasIndex(x => x.Code).IsUnique();
        });
        modelBuilder.Entity<QaGen>(e =>
        {
            e.ToTable("qa_gen");
            e.Property(x => x.Name).HasMaxLength(50);
            e.Property(x => x.Remark).HasMaxLength(50).HasDefaultValueSql("'x'");
        });
        modelBuilder.Entity<QaTea>(e =>
        {
            e.ToTable("qa_tea");
            e.Property(x => x.Name).HasMaxLength(50);
            e.Property(x => x.Version).IsRowVersion();
        });
    }
}

[Collection("DataServers")]
public sealed class QaSavingTests
{
    private static List<string> RoundTrips(QaLog log, int mark) =>
        [
            .. log.Statements()
                .Skip(mark)
                .Select(s => s[(s.IndexOf("): ", StringComparison.Ordinal) + 3)..])
                .Where(s =>
                    !s.StartsWith("BEGIN", StringComparison.Ordinal) && !s.StartsWith("COMMIT", StringComparison.Ordinal)
                ),
        ];

    [Fact]
    public async Task A14_a_graph_saves_in_one_round_trip_per_level_with_generated_keys_and_database_defaults()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        foreach (DatabaseServer server in Qa.RequireMySql())
        {
            await using QaScope scope = await QaScope.OpenAsync(server);
            var log = new QaLog();
            await using var db = scope.Open<QaSaveDb>(log);
            await db.Database.EnsureCreatedAsync(ct);
            Assert.Equal("longtext", (await scope.ColumnsAsync("qa_line"))["Note"].Type);

            QaCustomer[] customers =
            [
                .. Enumerable
                    .Range(0, 2)
                    .Select(c => new QaCustomer
                    {
                        Name = "c" + c,
                        Orders =
                        [
                            .. Enumerable
                                .Range(0, 2)
                                .Select(o => new QaOrder
                                {
                                    Lines = [.. Enumerable.Range(0, 2).Select(l => new QaLine { Qty = l + 1 })],
                                }),
                        ],
                    }),
            ];
            db.AddRange(customers);
            int mark = log.Statements().Count;
            Assert.Equal(2 + 4 + 8, await db.SaveChangesAsync(ct));

            List<string> trips = RoundTrips(log, mark);
            Assert.Equal(3, trips.Count); // customers, orders, lines: one round trip per dependency level

            Assert.All(customers, c => Assert.True(c.Id > 0));
            Assert.Equal(2, customers.Select(c => c.Id).Distinct().Count());
            foreach (QaCustomer customer in customers)
            foreach (QaOrder order in customer.Orders)
            {
                Assert.Equal(customer.Id, order.CustomerId);
                Assert.True(order.Id > 0);
                Assert.Equal(DateTimeKind.Utc, order.CreatedAt.Kind);
                Assert.True(
                    DateTime.UtcNow - order.CreatedAt < TimeSpan.FromMinutes(5),
                    "the database's default was not read back"
                );
                foreach (QaLine line in order.Lines)
                {
                    Assert.Equal(order.Id, line.OrderId);
                    Assert.Equal("n/a", line.Note);
                }
            }

            Assert.Equal(
                "8",
                await scope.ScalarAsync("SELECT CAST(COUNT(*) AS CHAR) FROM qa_line WHERE OrderId > 0 AND Note = 'n/a'")
            );
        }
    }

    [Fact]
    public async Task A14_a_lone_insert_whose_read_back_select_fails_commits_no_row()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        foreach (DatabaseServer server in Qa.RequireMySql())
        {
            await using QaScope scope = await QaScope.OpenAsync(server);
            await using (var setup = scope.Open<QaSaveDb>())
                await setup.Database.EnsureCreatedAsync(ct);
            await scope.ExecAsync("ALTER TABLE qa_gen DROP COLUMN Remark");

            await using var db = scope.Open<QaSaveDb>();
            db.Add(new QaGen { Name = "lonely" });
            await Assert.ThrowsAnyAsync<DatabaseException>(() => db.SaveChangesAsync(ct));
            Assert.Equal("0", await scope.ScalarAsync("SELECT CAST(COUNT(*) AS CHAR) FROM qa_gen"));
        }
    }

    [Fact]
    public async Task A15_a_failure_on_the_last_statement_commits_none_of_the_rows_and_keeps_the_original_version()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        foreach (DatabaseServer server in Qa.RequireMySql())
        {
            await using QaScope scope = await QaScope.OpenAsync(server);
            await using var db = scope.Open<QaSaveDb>();
            await db.Database.EnsureCreatedAsync(ct);
            var tea = new QaTea { Name = "before", Version = 3 };
            db.Add(tea);
            await db.SaveChangesAsync(ct);
            Assert.Equal(3u, tea.Version);

            tea.Name = "after";
            db.AddRange(new QaUniq { Code = "a" }, new QaUniq { Code = "b" }, new QaUniq { Code = "a" });
            await Assert.ThrowsAnyAsync<DatabaseException>(() => db.SaveChangesAsync(ct));

            Assert.Equal("0", await scope.ScalarAsync("SELECT CAST(COUNT(*) AS CHAR) FROM qa_uniq"));
            Assert.Equal("before", await scope.ScalarAsync("SELECT Name FROM qa_tea"));
            Assert.Equal("3", await scope.ScalarAsync("SELECT CAST(Version AS CHAR) FROM qa_tea"));
            Assert.Equal(3u, tea.Version);
        }
    }

    [Fact]
    public async Task A16_inside_a_user_transaction_a_constraint_failure_leaves_it_usable()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        foreach (DatabaseServer server in Qa.RequireMySql())
        {
            await using QaScope scope = await QaScope.OpenAsync(server);
            await using var db = scope.Open<QaSaveDb>();
            await db.Database.EnsureCreatedAsync(ct);
            await using IDbContextTransaction transaction = await db.Database.BeginTransactionAsync(ct);
            db.Add(new QaUniq { Code = "one" });
            await db.SaveChangesAsync(ct);

            var duplicate = new QaUniq { Code = "one" };
            db.Add(duplicate);
            await Assert.ThrowsAnyAsync<DbUpdateException>(() => db.SaveChangesAsync(ct));
            db.Entry(duplicate).State = EntityState.Detached;

            db.Add(new QaUniq { Code = "two" });
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);

            Assert.Equal(["one", "two"], (await scope.RowsAsync("SELECT Code FROM qa_uniq ORDER BY Code")).Select(r => r[0]));
        }
    }

    private static async Task<(Exception? Error, T Value)> TryAsync<T>(Func<Task<T>> run)
    {
        try
        {
            return (null, await run());
        }
        catch (Exception error)
        {
            return (error, default!);
        }
    }

    [Fact]
    public async Task A16_a_deadlock_in_a_user_transaction_throws_DbUpdateException_and_the_transaction_refuses_commands_until_rollback()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        foreach (DatabaseServer server in Qa.RequireMySql())
        {
            await using QaScope scope = await QaScope.OpenAsync(server);
            await using (var setup = scope.Open<QaSaveDb>())
            {
                await setup.Database.EnsureCreatedAsync(ct);
                setup.AddRange(new QaTea { Name = "one" }, new QaTea { Name = "two" });
                await setup.SaveChangesAsync(ct);
            }

            await using var a = scope.Open<QaSaveDb>();
            await using var b = scope.Open<QaSaveDb>();
            await using IDbContextTransaction ta = await a.Database.BeginTransactionAsync(ct);
            await using IDbContextTransaction tb = await b.Database.BeginTransactionAsync(ct);
            List<QaTea> teasA = await a.Set<QaTea>().OrderBy(t => t.Id).ToListAsync(ct);
            List<QaTea> teasB = await b.Set<QaTea>().OrderBy(t => t.Id).ToListAsync(ct);

            teasA[0].Name = "a1";
            await a.SaveChangesAsync(ct); // A holds row one
            teasB[1].Name = "b2";
            await b.SaveChangesAsync(ct); // B holds row two

            teasA[1].Name = "a2";
            Task<(Exception? Error, int Value)> waitA = TryAsync(() => a.SaveChangesAsync(ct)); // A waits for B's row
            await Task.Delay(1000, ct);
            teasB[0].Name = "b1";
            Task<(Exception? Error, int Value)> waitB = TryAsync(() => b.SaveChangesAsync(ct)); // B waits for A's row: deadlock
            (Exception? errorA, _) = await waitA;
            (Exception? errorB, _) = await waitB;

            Assert.True((errorA is null) != (errorB is null), $"exactly one save is the deadlock victim: {errorA} / {errorB}");
            DbContext victim = errorA is not null ? a : b;
            Exception error = (errorA ?? errorB)!;
            IDbContextTransaction victimTransaction = errorA is not null ? ta : tb;
            Assert.IsType<DbUpdateException>(error);

            await Assert.ThrowsAsync<InvalidOperationException>(() => victim.Set<QaTea>().CountAsync(ct));
            await victimTransaction.RollbackAsync(ct);
            Assert.True(await victim.Set<QaTea>().CountAsync(ct) >= 2);

            IDbContextTransaction survivor = errorA is null ? ta : tb;
            await survivor.CommitAsync(ct);
        }
    }

    [Fact]
    public async Task A17_the_retrying_strategy_replays_a_deadlocked_save_also_for_a_row_versioned_entity()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        foreach (DatabaseServer server in Qa.RequireMySql())
        {
            await using QaScope scope = await QaScope.OpenAsync(server);
            await using (var setup = scope.Open<QaSaveDb>())
            {
                await setup.Database.EnsureCreatedAsync(ct);
                setup.AddRange(Enumerable.Range(1, 5).Select(i => new QaTea { Name = "t" + i, Version = 10 }));
                await setup.SaveChangesAsync(ct);
            }

            var log = new QaLog();
            DbContextOptions<QaSaveDb> options = scope
                .Builder<QaSaveDb>(log)
                .EnableRetryOnFailure(3, TimeSpan.FromMilliseconds(50))
                .Options;
            await using var db = new QaSaveDb(options);
            List<QaTea> teas = await db.Set<QaTea>().OrderBy(t => t.Id).Take(2).ToListAsync(ct);
            Assert.Equal(10u, teas[0].Version);

            // The other session holds row two and three more (the heavier transaction, so the save is the deadlock victim),
            // then asks for row one.
            DatabaseConnection raw = await scope.Source.OpenConnectionAsync(ct);
            await using (raw)
            {
                DatabaseTransaction rawTransaction = await raw.BeginTransactionAsync(System.Data.IsolationLevel.Unspecified, ct);
                await raw.CreateCommand("UPDATE qa_tea SET Name = 'raw' WHERE Id IN (2, 3, 4, 5)").ExecuteAsync(ct);

                teas[0].Name = "one";
                teas[1].Name = "two";
                Task<int> save = db.SaveChangesAsync(ct); // locks row one, then waits for row two
                await Task.Delay(1500, ct);
                Task<long> rawRowOne = raw.CreateCommand("UPDATE qa_tea SET Name = 'raw' WHERE Id = 1").ExecuteAsync(ct).AsTask(); // deadlock
                await rawRowOne.WaitAsync(TimeSpan.FromSeconds(20), ct).ContinueWith(_ => { }, CancellationToken.None);
                await rawTransaction.CommitAsync(ct);
                Assert.Equal(2, await save.WaitAsync(TimeSpan.FromSeconds(30), ct));
                await rawTransaction.DisposeAsync();
            }

            Assert.Contains(log.Entries, e => e.Message.StartsWith("Retry 1 of 3", StringComparison.Ordinal));
            Assert.Equal(11u, teas[0].Version);
            Assert.Equal(11u, teas[1].Version);
            Assert.Equal(
                ["11", "11"],
                (await scope.RowsAsync("SELECT CAST(Version AS CHAR) FROM qa_tea WHERE Id IN (1, 2) ORDER BY Id")).Select(r =>
                    r[0]
                )
            );
        }
    }
}

// ---------------------------------------------------------------------------------------------------------------------
// A18 to A21: queries
// ---------------------------------------------------------------------------------------------------------------------

public sealed class QaItem
{
    public int Id { get; set; }

    public int Value { get; set; }

    public int? Opt { get; set; }
}

public sealed class QaItemDb(DbContextOptions<QaItemDb> options) : DbContext(options)
{
    protected override void OnModelCreating(ModelBuilder modelBuilder) => modelBuilder.Entity<QaItem>(e => e.ToTable("qa_item"));
}

public sealed class QaMath
{
    public int Id { get; set; }

    public int Age { get; set; }

    public int Divisor { get; set; }

    public long Big { get; set; }

    public decimal Money { get; set; }

    public decimal Share { get; set; }
}

public sealed class QaMathDb(DbContextOptions<QaMathDb> options) : DbContext(options)
{
    protected override void OnModelCreating(ModelBuilder modelBuilder) => modelBuilder.Entity<QaMath>(e => e.ToTable("qa_math"));
}

internal static class QaList
{
    public static List<T> Of<T>(IEnumerable<T> source) => [.. source];
}

internal static class QaDead
{
    // A source on a port nothing listens on: any I/O is a DatabaseException.
    public static MySqlSource Source()
    {
        var listener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        listener.Start();
        int port = ((System.Net.IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return new MySqlSource(
            new MySqlSourceOptions
            {
                Server = "127.0.0.1",
                Port = port,
                UserId = "u",
                Password = "p",
                Database = "d",
                SslMode = MySqlSslMode.None,
            }
        );
    }
}

[Collection("DataServers")]
public sealed class QaQueryTests
{
    private static List<T> L<T>(IEnumerable<T> source) => QaList.Of(source);

    private static List<QaItem> Rows(int count) =>
        [
            .. Enumerable
                .Range(1, count)
                .Select(i => new QaItem
                {
                    Id = i,
                    Value = i,
                    Opt = i % 3 == 0 ? null : i,
                }),
        ];

    private static async Task<QaScope> SeededAsync(DatabaseServer server, int count, CancellationToken ct)
    {
        QaScope scope = await QaScope.OpenAsync(server);
        await using var db = scope.Open<QaItemDb>();
        await db.Database.EnsureCreatedAsync(ct);
        foreach (QaItem[] chunk in Rows(count).Chunk(1000))
        {
            db.AddRange(chunk.Select(r => new QaItem { Value = r.Value, Opt = r.Opt }));
            await db.SaveChangesAsync(ct);
        }

        return scope;
    }

    private static int[] ListOf(int length) => [.. Enumerable.Range(0, length).Select(i => 1 + (i * 7) % 450)];

    private static List<int?> NullableListOf(int length, bool withNull)
    {
        List<int?> list = [.. ListOf(length).Select(i => (int?)i)];
        if (withNull && list.Count > 0)
            list[list.Count / 2] = null;
        return list;
    }

    [Fact]
    public async Task A18_Contains_returns_what_linq_to_objects_returns_for_lists_of_every_length()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        List<QaItem> expectedRows = Rows(300);
        int[] sampled = [.. Enumerable.Range(0, 70), 127, 128, 129, 255, 256, 257, 511, 512, 513, 1000, 1023, 1024];
        foreach (DatabaseServer server in Qa.RequireMySql())
        {
            await using QaScope scope = await SeededAsync(server, 300, ct);
            await using var db = scope.Open<QaItemDb>();
            IQueryable<QaItem> set = db.Set<QaItem>().AsNoTracking();

            for (int length = 0; length <= 1024; length++)
            {
                int[] list = ListOf(length);
                List<int> actual = [.. (await set.Where(x => list.Contains(x.Value)).Select(x => x.Id).ToListAsync(ct)).Order()];
                Assert.Equal([.. expectedRows.Where(r => list.Contains(r.Value)).Select(r => r.Id)], actual);
            }

            foreach (int length in sampled)
            foreach (bool withNull in new[] { false, true })
            {
                List<int?> list = NullableListOf(length, withNull);

                // A nullable column against a list that may hold null: null matches null, as in LINQ to Objects.
                List<int> optActual = [.. (await set.Where(x => list.Contains(x.Opt)).Select(x => x.Id).ToListAsync(ct)).Order()];
                Assert.Equal([.. expectedRows.Where(r => list.Contains(r.Opt)).Select(r => r.Id)], optActual);

                // A non-nullable column against the same list.
                List<int> valueActual =
                [
                    .. (await set.Where(x => list.Contains(x.Value)).Select(x => x.Id).ToListAsync(ct)).Order(),
                ];
                Assert.Equal([.. expectedRows.Where(r => list.Contains(r.Value)).Select(r => r.Id)], valueActual);

                // The negation keeps three-valued logic out of the result.
                List<int> notActual =
                [
                    .. (await set.Where(x => !list.Contains(x.Opt)).Select(x => x.Id).ToListAsync(ct)).Order(),
                ];
                Assert.Equal([.. expectedRows.Where(r => !list.Contains(r.Opt)).Select(r => r.Id)], notActual);
            }

            // Two lists in one query.
            int[] first = ListOf(3);
            int[] second = ListOf(70);
            Assert.Equal(
                L(expectedRows.Where(r => first.Contains(r.Value) || second.Contains(r.Id)).Select(r => r.Id)),
                L(
                    (
                        await set.Where(x => first.Contains(x.Value) || second.Contains(x.Id)).Select(x => x.Id).ToListAsync(ct)
                    ).Order()
                )
            );
        }
    }

    [Fact]
    public async Task A18_lengths_1_to_1024_produce_at_most_11_statement_texts()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        foreach (DatabaseServer server in Qa.RequireMySql())
        {
            await using QaScope scope = await SeededAsync(server, 20, ct);
            var log = new QaLog();
            await using var db = scope.Open<QaItemDb>(log);
            int mark = log.Statements().Count;
            for (int length = 1; length <= 1024; length++)
            {
                int[] list = ListOf(length);
                await db.Set<QaItem>().AsNoTracking().Where(x => list.Contains(x.Value)).Select(x => x.Id).ToListAsync(ct);
            }

            List<string> texts =
            [
                .. log.Statements().Skip(mark).Select(s => s[(s.IndexOf("): ", StringComparison.Ordinal) + 3)..]).Distinct(),
            ];
            Assert.InRange(texts.Count, 1, 11);
        }
    }

    [Fact]
    public async Task A18_a_list_whose_padding_would_pass_65535_placeholders_is_written_at_its_exact_length_and_a_delete_matches()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        foreach (DatabaseServer server in Qa.RequireMySql())
        {
            await using QaScope scope = await SeededAsync(server, 3000, ct);
            var log = new QaLog();
            await using var db = scope.Open<QaItemDb>(log);

            // 65,000 values would pad to 65,536 (one multiple of 1,024 up), over the server's limit: the exact length is sent.
            int[] big = [.. Enumerable.Range(1, 65000).Select(i => i % 2 == 0 ? i : i + 100000)];
            int mark = log.Statements().Count;
            List<int> hits = await db.Set<QaItem>()
                .AsNoTracking()
                .Where(x => big.Contains(x.Value))
                .Select(x => x.Id)
                .ToListAsync(ct);
            Assert.Equal([.. Enumerable.Range(1, 3000).Where(i => big.Contains(i))], [.. hits.Order()]);
            string statement = log.Statements().Skip(mark).Single();
            string bracket = statement[statement.IndexOf("[Parameters: ", StringComparison.Ordinal)..];
            Assert.Equal(65000, bracket.Split(", ").Length);

            // Exactly 65,535 is the most the server takes.
            int[] limit = [.. Enumerable.Range(1, 65535)];
            Assert.Equal(3000, (await db.Set<QaItem>().AsNoTracking().Where(x => limit.Contains(x.Value)).ToListAsync(ct)).Count);

            // A Contains inside ExecuteDeleteAsync deletes what LINQ to Objects selects, for a list that needs padding.
            int[] doomed = [.. Enumerable.Range(0, 1500).Select(i => 1 + (i * 7) % 3500)];
            int expectedDeleted = Enumerable.Range(1, 3000).Count(i => doomed.Contains(i));
            Assert.Equal(expectedDeleted, await db.Set<QaItem>().Where(x => doomed.Contains(x.Id)).ExecuteDeleteAsync(ct));
            Assert.Equal(
                L(Enumerable.Range(1, 3000).Where(i => !doomed.Contains(i))),
                L(
                    (await scope.RowsAsync("SELECT CAST(Id AS CHAR) FROM qa_item"))
                        .Select(r => int.Parse(r[0]!, CultureInfo.InvariantCulture))
                        .Order()
                )
            );
        }
    }

    [Fact]
    public async Task A19_lists_needing_more_than_65535_placeholders_are_refused_before_any_io()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using MySqlSource dead = QaDead.Source();
        await using var db = new QaItemDb(new DbContextOptionsBuilder<QaItemDb>().UseMySql(dead).Options);
        int[] oneList = [.. Enumerable.Range(1, 65536)];
        int[] a = [.. Enumerable.Range(1, 40000)];
        int[] b = [.. Enumerable.Range(1, 30000)];

        foreach (
            Func<Task> run in new Func<Task>[]
            {
                () => db.Set<QaItem>().Where(x => oneList.Contains(x.Value)).ToListAsync(ct),
                () => db.Set<QaItem>().Where(x => a.Contains(x.Value) || b.Contains(x.Id)).ToListAsync(ct),
            }
        )
        {
            NotSupportedException error = await Assert.ThrowsAsync<NotSupportedException>(run);
            Assert.True(
                error.Message.Contains("65535", StringComparison.Ordinal)
                    || error.Message.Contains("65,535", StringComparison.Ordinal),
                error.Message
            );
        }
    }

    [Fact]
    public async Task A20_a_captured_value_used_twice_is_bound_at_each_occurrence()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        List<QaItem> expectedRows = Rows(40);
        foreach (DatabaseServer server in Qa.RequireMySql())
        {
            await using QaScope scope = await SeededAsync(server, 40, ct);
            var log = new QaLog();
            await using var db = scope.Open<QaItemDb>(log);
            int captured = 9;
            int mark = log.Statements().Count;
            List<int> actual = await db.Set<QaItem>()
                .AsNoTracking()
                .Where(x => x.Value == captured || x.Opt == captured || x.Id > captured + 25)
                .Select(x => x.Id)
                .ToListAsync(ct);
            Assert.Equal(
                [.. expectedRows.Where(r => r.Value == captured || r.Opt == captured || r.Id > captured + 25).Select(r => r.Id)],
                [.. actual.Order()]
            );
            string statement = log.Statements().Skip(mark).Single();
            string bracket = statement[statement.IndexOf("[Parameters: ", StringComparison.Ordinal)..];
            Assert.Equal(3, bracket.Split(", ").Length); // captured twice and captured + 25: one parameter per occurrence

            int[] list = [3, 4];
            Assert.Equal(
                L(expectedRows.Where(r => list.Contains(r.Value) && list.Contains(r.Id)).Select(r => r.Id)),
                L(
                    (
                        await db.Set<QaItem>()
                            .AsNoTracking()
                            .Where(x => list.Contains(x.Value) && list.Contains(x.Id))
                            .Select(x => x.Id)
                            .ToListAsync(ct)
                    ).Order()
                )
            );
        }
    }

    [Fact]
    public async Task A21_arithmetic_aggregates_comparisons_and_decimal_division_return_csharp_values()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        QaMath[] seed =
        [
            new()
            {
                Age = -10,
                Divisor = 3,
                Big = 5_000_000_000,
                Money = 10m,
                Share = 3m,
            },
            new()
            {
                Age = 31,
                Divisor = 7,
                Big = 7,
                Money = 1m,
                Share = 3m,
            },
            new()
            {
                Age = 7,
                Divisor = 2,
                Big = 1,
                Money = 2m,
                Share = 7m,
            },
            new()
            {
                Age = 0,
                Divisor = 5,
                Big = 3,
                Money = 22m,
                Share = 3m,
            },
            new()
            {
                Age = 100,
                Divisor = 9,
                Big = 11,
                Money = 5m,
                Share = 13m,
            },
        ];
        foreach (DatabaseServer server in Qa.RequireMySql())
        {
            await using QaScope scope = await QaScope.OpenAsync(server);
            await using var db = scope.Open<QaMathDb>();
            await db.Database.EnsureCreatedAsync(ct);
            db.AddRange(
                seed.Select(s => new QaMath
                {
                    Age = s.Age,
                    Divisor = s.Divisor,
                    Big = s.Big,
                    Money = s.Money,
                    Share = s.Share,
                })
            );
            await db.SaveChangesAsync(ct);
            IQueryable<QaMath> set = db.Set<QaMath>().AsNoTracking();

            Assert.Equal(
                L(seed.Select(s => s.Age / s.Divisor)),
                L(await set.OrderBy(x => x.Id).Select(x => x.Age / x.Divisor).ToListAsync(ct))
            );
            Assert.Equal(L(seed.Select(s => s.Age / 7)), L(await set.OrderBy(x => x.Id).Select(x => x.Age / 7).ToListAsync(ct)));

            int sum = await set.SumAsync(x => x.Age, ct);
            Assert.Equal(seed.Sum(s => s.Age), sum);
            long bigSum = await set.SumAsync(x => x.Big, ct);
            Assert.Equal(seed.Sum(s => s.Big), bigSum);
            double average = await set.AverageAsync(x => x.Age, ct);
            Assert.Equal(seed.Average(s => s.Age), average, 9);
            double bigAverage = await set.AverageAsync(x => x.Big, ct);
            Assert.Equal(seed.Average(s => s.Big), bigAverage, 3);

            List<bool> flags = await set.OrderBy(x => x.Id).Select(x => x.Age > 30).ToListAsync(ct);
            Assert.Equal([.. seed.Select(s => s.Age > 30)], flags);

            Assert.Equal(
                L(seed.Select(s => s.Money / s.Share)),
                L(await set.OrderBy(x => x.Id).Select(x => x.Money / x.Share).ToListAsync(ct))
            );
            Assert.Equal(
                L(seed.Select(s => s.Money / 3m)),
                L(await set.OrderBy(x => x.Id).Select(x => x.Money / 3m).ToListAsync(ct))
            );

            decimal averageMoney = await set.AverageAsync(x => x.Money, ct);
            Assert.Equal(seed.Average(s => s.Money), averageMoney);
            decimal third = await set.Where(x => x.Money < 3m).AverageAsync(x => x.Money, ct); // (1 + 2) / 2 is exact; add a non-terminating one
            Assert.Equal(seed.Where(s => s.Money < 3m).Average(s => s.Money), third);
            decimal nonTerminating = await set.Where(x => x.Money <= 2m || x.Money == 10m).AverageAsync(x => x.Money, ct); // 13 / 3
            Assert.Equal(seed.Where(s => s.Money <= 2m || s.Money == 10m).Average(s => s.Money), nonTerminating);
        }
    }

    private static async Task WideDecimalAsync(Func<IQueryable<QaMath>, CancellationToken, Task> check)
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        foreach (DatabaseServer server in Qa.RequireMySql())
        {
            await using QaScope scope = await QaScope.OpenAsync(server);
            await using var db = scope.Open<QaMathDb>();
            await db.Database.EnsureCreatedAsync(ct);
            db.AddRange(
                new QaMath { Money = 100m, Share = 3m },
                new QaMath { Money = 1234567890.123456789m, Share = 13m },
                new QaMath { Money = 1m, Share = 1m }
            );
            await db.SaveChangesAsync(ct);
            await check(db.Set<QaMath>().AsNoTracking(), ct);
        }
    }

    [Fact]
    public Task A21_decimal_division_with_a_two_digit_quotient_returns_csharps_value() =>
        WideDecimalAsync(
            async (set, ct) =>
                Assert.Equal(100m / 3m, await set.Where(x => x.Money == 100m).Select(x => x.Money / x.Share).SingleAsync(ct))
        );

    [Fact]
    public Task A21_decimal_division_with_a_nine_digit_quotient_returns_csharps_value() =>
        WideDecimalAsync(
            async (set, ct) =>
                Assert.Equal(
                    1234567890.123456789m / 13m,
                    await set.Where(x => x.Money > 1000m).Select(x => x.Money / x.Share).SingleAsync(ct)
                )
        );

    [Fact]
    public Task A21_decimal_average_with_a_wide_non_terminating_result_returns_csharps_value() =>
        WideDecimalAsync(
            async (set, ct) => Assert.Equal((100m + 1234567890.123456789m + 1m) / 3m, await set.AverageAsync(x => x.Money, ct))
        );
}

// ---------------------------------------------------------------------------------------------------------------------
// A22: the Boolean getter over integer columns
// ---------------------------------------------------------------------------------------------------------------------

public sealed class QaFlagRow
{
    public int Id { get; set; }

    public bool Flag { get; set; }
}

public sealed class QaFlagDb(DbContextOptions<QaFlagDb> options) : DbContext(options)
{
    protected override void OnModelCreating(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<QaFlagRow>(e =>
        {
            e.ToTable("qa_flag");
            e.Property(x => x.Flag).HasColumnType("int");
        });
}

[Collection("DataServers")]
public sealed class QaBooleanReadTests
{
    [Fact]
    public async Task A22_Boolean_reads_every_integer_column_in_both_protocols_and_the_fuzz_target_has_the_seeds()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        foreach (DatabaseServer server in Qa.RequireMySql())
        {
            await using QaScope scope = await QaScope.OpenAsync(server);
            await scope.ExecAsync("CREATE TABLE qa_ints (n INT NOT NULL, b BIGINT NOT NULL, s SMALLINT NOT NULL)");
            await scope.ExecAsync(
                "INSERT INTO qa_ints VALUES (0, 0, 0), (1, 1, 1), (2, 2, 2), (-1, -1, -1), (2147483647, 9223372036854775807, 32767)"
            );

            foreach (bool text in new[] { false, true })
            {
                MySqlSourceOptions options = scope.NewOptions();
                options.ForceTextProtocolForTest = text;
                await using var source = new MySqlSource(options);
                DatabaseConnection connection = await source.OpenConnectionAsync(ct);
                await using (connection)
                {
                    foreach (string column in new[] { "n", "b", "s" })
                    {
                        RowReader reader = await connection.CreateCommand($"SELECT {column} FROM qa_ints").ExecuteReaderAsync(ct);
                        await using (reader)
                        {
                            List<bool> read = [];
                            while (await reader.ReadAsync(ct))
                                read.Add(reader.GetBoolean(0));
                            Assert.Equal([false, true, true, true, true], read);
                        }
                    }
                }
            }

            // A bool property over an integer column holding 2 reads true.
            await using var db = scope.Open<QaFlagDb>();
            await db.Database.EnsureCreatedAsync(ct);
            await scope.ExecAsync("INSERT INTO qa_flag (Id, Flag) VALUES (1, 2), (2, 0), (3, -5)");
            Assert.Equal(
                [true, false, true],
                (await db.Set<QaFlagRow>().AsNoTracking().OrderBy(x => x.Id).ToListAsync(ct)).Select(x => x.Flag)
            );
        }

        // The data-mysql-values fuzz target carries seeds that read INT and BIGINT through the Boolean getter, binary and text.
        string root = VerificationAssets.Path("fuzz/data-mysql-values/seeds");
        var found = new List<(bool Text, byte Type)>();
        using var oracle = new FuzzOracle();
        foreach (string file in Directory.EnumerateFiles(root, "boolean-*"))
        {
            byte[] seed = File.ReadAllBytes(file);
            Assert.Equal(ScalarKind.Boolean, (ScalarKind)(seed[0] % Enum.GetValues<ScalarKind>().Length));
            byte type = MySqlValuesTarget.Types[seed[1] % MySqlValuesTarget.Types.Length];
            found.Add(((seed[2] & 1) != 0, type));
            FuzzVerdict verdict = oracle.Evaluate(MySqlValuesTarget.Target, seed, FuzzOracle.TheoryDeadline);
            Assert.True(verdict.Kind == FuzzKind.Pass, $"{Path.GetFileName(file)}: {verdict.Kind}: {verdict.Message}");
        }

        Assert.Contains((false, ColumnTypes.Long), found);
        Assert.Contains((true, ColumnTypes.Long), found);
        Assert.Contains((false, ColumnTypes.LongLong), found);
        Assert.Contains((true, ColumnTypes.LongLong), found);
    }
}

// ---------------------------------------------------------------------------------------------------------------------
// A23: bulk statements
// ---------------------------------------------------------------------------------------------------------------------

public sealed class QaBranch
{
    public int Id { get; set; }

    public string Name { get; set; } = "";

    public List<QaAcct> Accounts { get; set; } = [];
}

public sealed class QaAcct
{
    public int Id { get; set; }

    public int A { get; set; }

    public int B { get; set; }

    public int C { get; set; }

    public string Label { get; set; } = "";

    public int? BranchId { get; set; }

    public QaBranch? Branch { get; set; }

    public uint Version { get; set; }
}

public sealed class QaBulkDb(DbContextOptions<QaBulkDb> options) : DbContext(options)
{
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<QaBranch>(e => e.ToTable("qa_branch").Property(x => x.Name).HasMaxLength(50));
        modelBuilder.Entity<QaAcct>(e =>
        {
            e.ToTable("qa_acct");
            e.Property(x => x.Label).HasMaxLength(50);
            e.Property(x => x.Version).IsRowVersion();
            e.HasOne(a => a.Branch).WithMany(b => b.Accounts).HasForeignKey(a => a.BranchId);
        });
    }
}

internal static class QaPg
{
    public static Darkraise.Data.Drivers.Postgres.PostgresSourceOptions Options(DatabaseServer server, string? searchPath) =>
        new()
        {
            Host = server.Host,
            Port = server.Port,
            Database = server.Database,
            Username = server.User,
            Password = server.Password,
            SslMode = Darkraise.Data.Drivers.Postgres.PostgresSslMode.Disable,
            SearchPath = searchPath,
        };
}

[Collection("DataServers")]
public sealed class QaBulkTests
{
    // The same sequence of bulk statements on any provider: the counts they return and the rows left.
    private static async Task<List<string>> SequenceAsync(Func<QaBulkDb> open, CancellationToken ct)
    {
        List<string> trace = [];
        await using (QaBulkDb db = open())
        {
            await db.Database.EnsureCreatedAsync(ct);
            db.AddRange(new QaBranch { Name = "north" }, new QaBranch { Name = "south" });
            await db.SaveChangesAsync(ct);
            int north = (await db.Set<QaBranch>().AsNoTracking().SingleAsync(b => b.Name == "north", ct)).Id;
            int south = (await db.Set<QaBranch>().AsNoTracking().SingleAsync(b => b.Name == "south", ct)).Id;
            for (int i = 1; i <= 6; i++)
                db.Add(
                    new QaAcct
                    {
                        A = i * 10,
                        B = i,
                        C = 0,
                        Label = "x",
                        BranchId = i <= 3 ? north : south,
                    }
                );
            await db.SaveChangesAsync(ct);
        }

        await using (QaBulkDb db = open())
        {
            IQueryable<QaAcct> set = db.Set<QaAcct>();
            trace.Add(
                "direct "
                    + await set.Where(x => x.Id > 2)
                        .ExecuteUpdateAsync(s => s.SetProperty(x => x.A, x => x.A + 1).SetProperty(x => x.Label, "z"), ct)
            );
            trace.Add(
                "keyed "
                    + await set.Where(x => x.Id > 0)
                        .OrderBy(x => x.Id)
                        .Take(3)
                        .ExecuteUpdateAsync(s => s.SetProperty(x => x.A, x => x.A + 5), ct)
            );
            trace.Add(
                "keyed-join "
                    + await set.Where(x => x.Id > 0)
                        .OrderBy(x => x.Id)
                        .Take(4)
                        .ExecuteUpdateAsync(
                            s => s.SetProperty(x => x.A, x => x.A + 1).SetProperty(x => x.Label, x => x.Branch!.Name),
                            ct
                        )
            );
            trace.Add("delete-none " + await set.Where(x => x.A > 100000).ExecuteDeleteAsync(ct));
            trace.Add("keyed-delete " + await set.OrderBy(x => x.Id).Take(2).ExecuteDeleteAsync(ct));
            trace.Add("delete " + await set.Where(x => x.Id > 5).ExecuteDeleteAsync(ct));
        }

        await using (QaBulkDb db = open())
        {
            foreach (QaAcct row in await db.Set<QaAcct>().AsNoTracking().OrderBy(x => x.Id).ToListAsync(ct))
                trace.Add($"row {row.A} {row.B} {row.Label}");
        }

        return trace;
    }

    [Fact]
    public async Task A23_direct_and_keyed_forms_change_the_rows_and_return_the_counts_postgresql_returns()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        List<DatabaseServer> pg = Qa.PostgresServers();
        Assert.SkipUnless(pg.Count > 0, "no PostgreSQL server announced");
        List<string> expected;
        string schema = "qa_" + Qa.Hex();
        var home = new Darkraise.Data.Drivers.Postgres.PostgresSource(QaPg.Options(pg[0], null));
        try
        {
            await QaScope.RunAsync(home, $"CREATE SCHEMA {schema}");
            await using var source = new Darkraise.Data.Drivers.Postgres.PostgresSource(QaPg.Options(pg[0], schema));
            expected = await SequenceAsync(
                () => new QaBulkDb(new DbContextOptionsBuilder<QaBulkDb>().UsePostgres(source).Options),
                ct
            );
        }
        finally
        {
            try
            {
                await QaScope.RunAsync(home, $"DROP SCHEMA IF EXISTS {schema} CASCADE");
            }
            finally
            {
                await home.DisposeAsync();
            }
        }

        Assert.Equal("direct 4", expected[0]);
        foreach (DatabaseServer server in Qa.RequireMySql())
        {
            await using QaScope scope = await QaScope.OpenAsync(server);
            List<string> actual = await SequenceAsync(() => scope.Open<QaBulkDb>(), ct);
            Assert.Equal(expected, actual);
        }
    }

    private static async Task SeedAsync(QaScope scope, CancellationToken ct)
    {
        await using QaBulkDb db = scope.Open<QaBulkDb>();
        await db.Database.EnsureCreatedAsync(ct);
        db.AddRange(
            Enumerable
                .Range(1, 3)
                .Select(i => new QaAcct
                {
                    A = i * 10,
                    B = i * 100,
                    C = i * 1000,
                    Label = "x",
                    Version = 7,
                })
        );
        await db.SaveChangesAsync(ct);
    }

    private static async Task<List<(int A, int B, int C, string Label, uint Version)>> RowsAsync(
        QaScope scope,
        CancellationToken ct
    )
    {
        await using QaBulkDb db = scope.Open<QaBulkDb>();
        return
        [
            .. (await db.Set<QaAcct>().AsNoTracking().OrderBy(x => x.Id).ToListAsync(ct)).Select(x =>
                (x.A, x.B, x.C, x.Label, x.Version)
            ),
        ];
    }

    [Fact]
    public async Task A23_mysql_orders_setters_so_every_reader_sees_the_old_value()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        foreach (DatabaseServer server in Qa.RequireMySql())
        {
            await using QaScope scope = await QaScope.OpenAsync(server);
            await SeedAsync(scope, ct);

            // Written assigner first: A = A + 1 before B = A would give B the new A on MySQL's left-to-right assignment.
            await using (QaBulkDb db = scope.Open<QaBulkDb>())
                Assert.Equal(
                    3,
                    await db.Set<QaAcct>()
                        .ExecuteUpdateAsync(s => s.SetProperty(x => x.A, x => x.A + 1).SetProperty(x => x.B, x => x.A), ct)
                );
            Assert.Equal([(11, 10, 1000, "x", 8u), (21, 20, 2000, "x", 8u), (31, 30, 3000, "x", 8u)], await RowsAsync(scope, ct));

            // A setter that reads its own column beside others, and a three-setter chain written against the dependency order.
            await using (QaBulkDb db = scope.Open<QaBulkDb>())
                Assert.Equal(
                    3,
                    await db.Set<QaAcct>()
                        .ExecuteUpdateAsync(
                            s =>
                                s.SetProperty(x => x.A, x => x.A + 1)
                                    .SetProperty(x => x.B, x => x.C)
                                    .SetProperty(x => x.C, x => x.A * 2),
                            ct
                        )
                );
            // C = A * 2 reads A, which is assigned: A must be assigned after C; B = C reads C: C after B. Order B, C, A.
            Assert.Equal([(12, 1000, 22, "x", 9u), (22, 2000, 42, "x", 9u), (32, 3000, 62, "x", 9u)], await RowsAsync(scope, ct));

            // A user setter reading the row version reads the old value; the bump comes last.
            await using (QaBulkDb db = scope.Open<QaBulkDb>())
                await db.Set<QaAcct>()
                    .Where(x => x.Id > 0)
                    .ExecuteUpdateAsync(s => s.SetProperty(x => x.B, x => x.Version == 9u ? 1 : 0), ct);
            Assert.Equal([10u, 10u, 10u], (await RowsAsync(scope, ct)).Select(r => r.Version));
            await using (QaBulkDb db = scope.Open<QaBulkDb>())
                Assert.Equal(
                    [1, 1, 1],
                    (await db.Set<QaAcct>().AsNoTracking().OrderBy(x => x.Id).ToListAsync(ct)).Select(r => r.B)
                );

            // A keyed update with a self-reading setter and a setter reading the joined table.
            await using (QaBulkDb db = scope.Open<QaBulkDb>())
            {
                db.Add(new QaBranch { Name = "joined" });
                await db.SaveChangesAsync(ct);
                int branch = (await db.Set<QaBranch>().AsNoTracking().SingleAsync(ct)).Id;
                await db.Set<QaAcct>().ExecuteUpdateAsync(s => s.SetProperty(x => x.BranchId, branch), ct);
                int count = await db.Set<QaAcct>()
                    .OrderBy(x => x.Id)
                    .Take(2)
                    .ExecuteUpdateAsync(
                        s => s.SetProperty(x => x.A, x => x.A + 1).SetProperty(x => x.Label, x => x.Branch!.Name),
                        ct
                    );
                Assert.Equal(2, count);
            }

            Assert.Equal([(13, "joined"), (23, "joined"), (32, "x")], (await RowsAsync(scope, ct)).Select(r => (r.A, r.Label)));
        }
    }

    [Fact]
    public async Task A23_mysql_refuses_a_swap_a_rotation_a_keyed_cross_read_and_a_keyed_row_version_read_before_any_io()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using MySqlSource dead = QaDead.Source();
        await using var db = new QaBulkDb(new DbContextOptionsBuilder<QaBulkDb>().UseMySql(dead).Options);
        IQueryable<QaAcct> set = db.Set<QaAcct>();

        NotSupportedException swap = await Assert.ThrowsAsync<NotSupportedException>(() =>
            set.ExecuteUpdateAsync(s => s.SetProperty(x => x.A, x => x.B).SetProperty(x => x.B, x => x.A), ct)
        );
        Assert.Contains("QaAcct.A", swap.Message, StringComparison.Ordinal);
        Assert.Contains("QaAcct.B", swap.Message, StringComparison.Ordinal);

        NotSupportedException rotation = await Assert.ThrowsAsync<NotSupportedException>(() =>
            set.ExecuteUpdateAsync(
                s => s.SetProperty(x => x.A, x => x.B).SetProperty(x => x.B, x => x.C).SetProperty(x => x.C, x => x.A),
                ct
            )
        );
        Assert.Contains("QaAcct.", rotation.Message, StringComparison.Ordinal);

        NotSupportedException cross = await Assert.ThrowsAsync<NotSupportedException>(() =>
            set.OrderBy(x => x.Id)
                .Take(2)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.A, x => x.B).SetProperty(x => x.B, x => x.C), ct)
        );
        Assert.Contains("QaAcct.A", cross.Message, StringComparison.Ordinal);
        Assert.Contains("QaAcct.B", cross.Message, StringComparison.Ordinal);

        NotSupportedException version = await Assert.ThrowsAsync<NotSupportedException>(() =>
            set.OrderBy(x => x.Id).Take(2).ExecuteUpdateAsync(s => s.SetProperty(x => x.B, x => x.Version == 9u ? 1 : 0), ct)
        );
        Assert.Contains("Version", version.Message, StringComparison.Ordinal);
    }
}

// ---------------------------------------------------------------------------------------------------------------------
// A24 to A28: schema creation
// ---------------------------------------------------------------------------------------------------------------------

public sealed class QaSchOwner
{
    public int Id { get; set; }

    public string Name { get; set; } = "";

    public List<QaSchPet> Pets { get; set; } = [];
}

public sealed class QaSchPet
{
    public int Id { get; set; }

    public int OwnerId { get; set; }

    public QaSchOwner? Owner { get; set; }
}

public sealed class QaSchemaDb(DbContextOptions<QaSchemaDb> options) : DbContext(options)
{
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<QaSchOwner>(e =>
        {
            e.ToTable("qa_sch_owner");
            e.Property(x => x.Name).HasMaxLength(50);
            e.HasIndex(x => x.Name).HasDatabaseName("IX_qa_sch_owner_name");
        });
        modelBuilder.Entity<QaSchPet>(e =>
        {
            e.ToTable("qa_sch_pet");
            e.HasOne(p => p.Owner).WithMany(o => o.Pets).HasForeignKey(p => p.OwnerId);
        });
    }
}

public sealed class QaCrA
{
    public int Id { get; set; }
}

public sealed class QaCrB
{
    public int Id { get; set; }

    public int Score { get; set; }
}

public sealed class QaCrBadDb(DbContextOptions<QaCrBadDb> options) : DbContext(options)
{
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<QaCrA>(e => e.ToTable("qa_cr_1"));
        modelBuilder.Entity<QaCrB>(e =>
        {
            e.ToTable("qa_cr_2");
            e.Property(x => x.Score).HasDefaultValueSql("'oops'");
        });
    }
}

public sealed class QaCrGoodDb(DbContextOptions<QaCrGoodDb> options) : DbContext(options)
{
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<QaCrA>(e => e.ToTable("qa_cr_1"));
        modelBuilder.Entity<QaCrB>(e => e.ToTable("qa_cr_2"));
    }
}

public sealed class QaMgmt
{
    public int Id { get; set; }
}

public sealed class QaMgmtDb(DbContextOptions<QaMgmtDb> options) : DbContext(options)
{
    protected override void OnModelCreating(ModelBuilder modelBuilder) => modelBuilder.Entity<QaMgmt>(e => e.ToTable("qa_mgmt"));
}

public sealed class QaSchemed
{
    public int Id { get; set; }
}

public sealed class QaSchemedDb(DbContextOptions<QaSchemedDb> options) : DbContext(options)
{
    public const string Schema = "drt_qaschema_a";

    protected override void OnModelCreating(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<QaSchemed>(e => e.ToTable("qa_schemed", Schema));
}

public sealed class QaLongNames
{
    public int Id { get; set; }

    public string ALongPropertyNameThatPushesTheIndexNameOverTheLimit { get; set; } = "";
}

public sealed class QaLongNameDb(DbContextOptions<QaLongNameDb> options) : DbContext(options)
{
    protected override void OnModelCreating(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<QaLongNames>(e =>
        {
            e.ToTable("qa_a_table_with_a_rather_long_name_to_push_names_over_the_limit");
            e.Property(x => x.ALongPropertyNameThatPushesTheIndexNameOverTheLimit).HasMaxLength(50);
            e.HasIndex(x => x.ALongPropertyNameThatPushesTheIndexNameOverTheLimit);
        });
}

public sealed class QaExplicitNameDb(DbContextOptions<QaExplicitNameDb> options) : DbContext(options)
{
    public static readonly string IndexName = new('x', 70);

    protected override void OnModelCreating(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<QaLongNames>(e =>
        {
            e.ToTable("qa_explicit_name");
            e.Property(x => x.ALongPropertyNameThatPushesTheIndexNameOverTheLimit).HasMaxLength(50);
            e.HasIndex(x => x.ALongPropertyNameThatPushesTheIndexNameOverTheLimit).HasDatabaseName(IndexName);
        });
}

[Collection("DataServers")]
public sealed class QaSchemaTests
{
    private static string LockName(QaLog log)
    {
        System.Text.RegularExpressions.Match match = System.Text.RegularExpressions.Regex.Match(
            log.All(),
            @"GET_LOCK\('(?<name>[^']+)'"
        );
        Assert.True(match.Success, "no schema lock in the log: " + log.All());
        return match.Groups["name"].Value;
    }

    private static bool Ddl(string statement) =>
        statement.Contains("CREATE ", StringComparison.Ordinal)
        || statement.Contains("ALTER ", StringComparison.Ordinal)
        || statement.Contains("DROP ", StringComparison.Ordinal);

    [Fact]
    public async Task A24_EnsureCreated_creates_tables_indexes_and_foreign_keys_a_second_call_runs_no_ddl_and_two_concurrent_calls_complete()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        foreach (DatabaseServer server in Qa.RequireMySql())
        {
            await using (QaScope scope = await QaScope.OpenAsync(server))
            {
                var log = new QaLog();
                await using var db = scope.Open<QaSchemaDb>(log);
                Assert.True(await db.Database.EnsureCreatedAsync(ct));
                Assert.Equal(
                    ["qa_sch_owner", "qa_sch_pet"],
                    (
                        await scope.RowsAsync(
                            "SELECT CAST(TABLE_NAME AS CHAR) FROM information_schema.TABLES WHERE TABLE_SCHEMA = DATABASE() ORDER BY 1"
                        )
                    ).Select(r => r[0])
                );
                Assert.Contains(
                    await scope.RowsAsync(
                        "SELECT CAST(INDEX_NAME AS CHAR) FROM information_schema.STATISTICS WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME = 'qa_sch_owner'"
                    ),
                    r => r[0] == "IX_qa_sch_owner_name"
                );
                Assert.Single(
                    await scope.RowsAsync(
                        "SELECT CAST(CONSTRAINT_NAME AS CHAR) FROM information_schema.TABLE_CONSTRAINTS WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME = 'qa_sch_pet' AND CONSTRAINT_TYPE = 'FOREIGN KEY'"
                    )
                );

                int mark = log.Statements().Count;
                Assert.False(await db.Database.EnsureCreatedAsync(ct));
                Assert.DoesNotContain(log.Statements().Skip(mark), Ddl);
            }

            await using (QaScope scope = await QaScope.OpenAsync(server))
            {
                await using var a = scope.Open<QaSchemaDb>();
                await using var b = scope.Open<QaSchemaDb>();
                bool[] results = await Task.WhenAll(a.Database.EnsureCreatedAsync(ct), b.Database.EnsureCreatedAsync(ct));
                Assert.Equal([false, true], results.Order());
            }
        }
    }

    [Fact]
    public async Task A24_a_schema_lock_held_past_the_command_timeout_throws_DatabaseTimeoutException_naming_it_and_runs_no_ddl()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        foreach (DatabaseServer server in Qa.RequireMySql())
        {
            await using QaScope scope = await QaScope.OpenAsync(
                server,
                tune: o => o.DefaultCommandTimeout = TimeSpan.FromSeconds(3)
            );
            var learn = new QaLog();
            await using (var first = scope.Open<QaSchemaDb>(learn))
            {
                await first.Database.EnsureCreatedAsync(ct);
                await first.Database.EnsureDeletedAsync(ct);
            }

            string name = LockName(learn);
            Assert.StartsWith("darkraise_schema_", name, StringComparison.Ordinal);
            Assert.True(name.Length <= 64);

            DatabaseConnection holder = await scope.Source.OpenConnectionAsync(ct);
            await using (holder)
            {
                Assert.Equal("1", (await QaScope.RowsAsync(scope.Source, $"SELECT CAST(1 AS CHAR)")).Single()[0]);
                await holder.CreateCommand($"SELECT GET_LOCK('{name}', 0)").ExecuteAsync(ct);
                var log = new QaLog();
                await using var db = scope.Open<QaSchemaDb>(log);
                DatabaseTimeoutException timeout = await Assert.ThrowsAsync<DatabaseTimeoutException>(() =>
                    db.Database.EnsureCreatedAsync(ct)
                );
                Assert.Contains(name, timeout.Message, StringComparison.Ordinal);
                Assert.DoesNotContain(log.Statements(), Ddl);
                Assert.Equal(
                    "0",
                    await scope.ScalarAsync(
                        "SELECT CAST(COUNT(*) AS CHAR) FROM information_schema.TABLES WHERE TABLE_SCHEMA = DATABASE()"
                    )
                );
                await holder.CreateCommand("SELECT RELEASE_ALL_LOCKS()").ExecuteAsync(ct);
            }

            await using var after = scope.Open<QaSchemaDb>();
            Assert.True(await after.Database.EnsureCreatedAsync(ct));
        }
    }

    [Fact]
    public async Task A46_concurrent_EnsureCreated_calls_in_two_databases_do_not_wait_on_each_others_schema_lock()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        foreach (DatabaseServer server in Qa.RequireMySql())
        {
            await using QaScope one = await QaScope.OpenAsync(
                server,
                tune: o => o.DefaultCommandTimeout = TimeSpan.FromSeconds(4)
            );
            await using QaScope two = await QaScope.OpenAsync(
                server,
                tune: o => o.DefaultCommandTimeout = TimeSpan.FromSeconds(4)
            );
            var learnOne = new QaLog();
            var learnTwo = new QaLog();
            foreach ((QaScope scope, QaLog log) in new[] { (one, learnOne), (two, learnTwo) })
            {
                await using var db = scope.Open<QaSchemaDb>(log);
                await db.Database.EnsureCreatedAsync(ct);
                await db.Database.EnsureDeletedAsync(ct);
            }

            string lockOne = LockName(learnOne);
            string lockTwo = LockName(learnTwo);
            Assert.NotEqual(lockOne, lockTwo);

            DatabaseConnection holder = await one.Source.OpenConnectionAsync(ct);
            await using (holder)
            {
                await holder.CreateCommand($"SELECT GET_LOCK('{lockOne}', 0)").ExecuteAsync(ct);
                await using var blocked = one.Open<QaSchemaDb>();
                await using var free = two.Open<QaSchemaDb>();
                var watch = System.Diagnostics.Stopwatch.StartNew();
                Task<bool> blockedRun = blocked.Database.EnsureCreatedAsync(ct);
                Assert.True(await free.Database.EnsureCreatedAsync(ct));
                Assert.True(
                    watch.Elapsed < TimeSpan.FromSeconds(2),
                    "the second database waited on the first one's lock: " + watch.Elapsed
                );
                await Assert.ThrowsAsync<DatabaseTimeoutException>(() => blockedRun);
                await holder.CreateCommand("SELECT RELEASE_ALL_LOCKS()").ExecuteAsync(ct);
            }
        }
    }

    [Fact]
    public async Task A25_a_failed_create_drops_the_tables_it_made_and_keeps_those_that_existed()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        foreach (DatabaseServer server in Qa.RequireMySql())
        {
            await using QaScope scope = await QaScope.OpenAsync(server);
            await scope.ExecAsync("CREATE TABLE qa_other (Id int NOT NULL PRIMARY KEY)");
            var log = new QaLog();
            await using var db = scope.Open<QaCrBadDb>(log);
            await Assert.ThrowsAsync<DatabaseServerException>(() => db.Database.EnsureCreatedAsync(ct));

            Assert.Contains(log.Statements(), s => s.Contains("CREATE TABLE `qa_cr_1`", StringComparison.Ordinal));
            Assert.Contains(
                log.Statements(),
                s =>
                    s.Contains("DROP TABLE IF EXISTS", StringComparison.Ordinal)
                    && s.Contains("qa_cr_1", StringComparison.Ordinal)
            );
            Assert.Equal(
                ["qa_other"],
                (
                    await scope.RowsAsync(
                        "SELECT CAST(TABLE_NAME AS CHAR) FROM information_schema.TABLES WHERE TABLE_SCHEMA = DATABASE() ORDER BY 1"
                    )
                ).Select(r => r[0])
            );
        }
    }

    [Fact]
    public async Task A25_when_the_cleanup_is_denied_the_original_error_is_thrown_a_warning_names_the_tables_and_the_next_call_refuses_the_partial_set()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        foreach (DatabaseServer server in Qa.RequireMySql())
        {
            await using QaScope scope = await QaScope.OpenAsync(server);
            MySqlSourceOptions limitedOptions = MySqlServers.Options(server, "create_only");
            limitedOptions.Database = scope.Database;
            await using var limited = new MySqlSource(limitedOptions);

            var log = new QaLog();
            await using (
                var db = new QaCrBadDb(new DbContextOptionsBuilder<QaCrBadDb>().UseMySql(limited).UseLogger(log).Options)
            )
            {
                DatabaseServerException original = await Assert.ThrowsAsync<DatabaseServerException>(() =>
                    db.Database.EnsureCreatedAsync(ct)
                );
                Assert.Equal(1067, original.ErrorNumber); // the bad default, not the denied DROP
            }

            Assert.Contains(
                log.Entries,
                e => e.Level == LogLevel.Warning && e.Message.Contains("qa_cr_1", StringComparison.Ordinal)
            );
            Assert.Equal(
                "1",
                await scope.ScalarAsync(
                    "SELECT CAST(COUNT(*) AS CHAR) FROM information_schema.TABLES WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME = 'qa_cr_1'"
                )
            );

            var next = new QaLog();
            await using (
                var db = new QaCrBadDb(new DbContextOptionsBuilder<QaCrBadDb>().UseMySql(limited).UseLogger(next).Options)
            )
            {
                Exception refusal = await Assert.ThrowsAnyAsync<Exception>(() => db.Database.EnsureCreatedAsync(ct));
                Assert.IsNotType<DatabaseServerException>(refusal);
                Assert.Contains("DROP TABLE IF EXISTS", refusal.Message, StringComparison.Ordinal);
                Assert.Contains("qa_cr_1", refusal.Message, StringComparison.Ordinal);
                Assert.DoesNotContain(next.Statements(), Ddl);
            }
        }
    }

    [Fact]
    public async Task A25_a_partial_set_made_by_hand_is_refused_the_same_way()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        foreach (DatabaseServer server in Qa.RequireMySql())
        {
            await using QaScope scope = await QaScope.OpenAsync(server);
            await scope.ExecAsync("CREATE TABLE qa_cr_1 (Id int NOT NULL AUTO_INCREMENT PRIMARY KEY)");
            var log = new QaLog();
            await using var db = scope.Open<QaCrGoodDb>(log);
            Exception refusal = await Assert.ThrowsAnyAsync<Exception>(() => db.Database.EnsureCreatedAsync(ct));
            Assert.IsNotType<DatabaseServerException>(refusal);
            Assert.Contains("DROP TABLE IF EXISTS", refusal.Message, StringComparison.Ordinal);
            Assert.Contains("qa_cr_1", refusal.Message, StringComparison.Ordinal);
            Assert.DoesNotContain(log.Statements(), Ddl);
        }
    }

    private static async Task<bool> DatabaseExistsAsync(DatabaseServer server, string name)
    {
        MySqlSourceOptions options = MySqlServers.Options(server);
        options.Pooling = false;
        await using var home = new MySqlSource(options);
        return (
                await QaScope.RowsAsync(
                    home,
                    $"SELECT CAST(COUNT(*) AS CHAR) FROM information_schema.SCHEMATA WHERE SCHEMA_NAME = '{name}'"
                )
            ).Single()[0] == "1";
    }

    [Fact]
    public async Task A26_ManageDatabase_creates_and_drops_the_database_and_without_it_neither_call_does()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        foreach (DatabaseServer server in Qa.RequireMySql())
        {
            string managed = "drt_qamg" + Qa.Hex()[..10];
            string unmanaged = "drt_qaum" + Qa.Hex()[..10];
            try
            {
                var options = new DbContextOptionsBuilder<QaMgmtDb>()
                    .UseMySql(Qa.ConnectionString(server, managed), m => m.ManageDatabase())
                    .Options;
                await using (var db = new QaMgmtDb(options))
                {
                    Assert.False(await DatabaseExistsAsync(server, managed));
                    Assert.True(await db.Database.EnsureCreatedAsync(ct));
                    Assert.True(await DatabaseExistsAsync(server, managed));
                    db.Add(new QaMgmt());
                    await db.SaveChangesAsync(ct);
                    await db.Database.EnsureDeletedAsync(ct);
                    Assert.False(await DatabaseExistsAsync(server, managed));
                }

                // Without ManageDatabase a missing database is not created, ...
                var plain = new DbContextOptionsBuilder<QaMgmtDb>().UseMySql(Qa.ConnectionString(server, unmanaged)).Options;
                await using (var db = new QaMgmtDb(plain))
                {
                    await Assert.ThrowsAnyAsync<Exception>(() => db.Database.EnsureCreatedAsync(ct));
                    Assert.False(await DatabaseExistsAsync(server, unmanaged));
                }

                // ... and an existing one is not dropped.
                await QaScope.HomeAsync(server, $"CREATE DATABASE `{unmanaged}`");
                await using (var db = new QaMgmtDb(plain))
                {
                    Assert.True(await db.Database.EnsureCreatedAsync(ct));
                    await db.Database.EnsureDeletedAsync(ct);
                    Assert.True(await DatabaseExistsAsync(server, unmanaged));
                }
            }
            finally
            {
                await QaScope.HomeAsync(server, $"DROP DATABASE IF EXISTS `{managed}`");
                await QaScope.HomeAsync(server, $"DROP DATABASE IF EXISTS `{unmanaged}`");
            }
        }
    }

    [Fact]
    public async Task A27_a_table_mapped_with_a_schema_is_created_in_that_database_and_EnsureDeleted_never_drops_it()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        foreach (DatabaseServer server in Qa.RequireMySql())
        {
            await QaScope.HomeAsync(server, $"DROP DATABASE IF EXISTS `{QaSchemedDb.Schema}`");
            try
            {
                await using QaScope scope = await QaScope.OpenAsync(server);
                await using var db = scope.Open<QaSchemedDb>();
                Assert.False(await DatabaseExistsAsync(server, QaSchemedDb.Schema));
                Assert.True(await db.Database.EnsureCreatedAsync(ct));
                Assert.True(await DatabaseExistsAsync(server, QaSchemedDb.Schema));
                Assert.Equal(
                    "1",
                    await scope.ScalarAsync(
                        $"SELECT CAST(COUNT(*) AS CHAR) FROM information_schema.TABLES WHERE TABLE_SCHEMA = '{QaSchemedDb.Schema}' AND TABLE_NAME = 'qa_schemed'"
                    )
                );
                Assert.Equal(
                    "0",
                    await scope.ScalarAsync(
                        "SELECT CAST(COUNT(*) AS CHAR) FROM information_schema.TABLES WHERE TABLE_SCHEMA = DATABASE()"
                    )
                );

                await db.Database.EnsureDeletedAsync(ct);
                Assert.True(await DatabaseExistsAsync(server, QaSchemedDb.Schema));
                Assert.Equal(
                    "0",
                    await scope.ScalarAsync(
                        $"SELECT CAST(COUNT(*) AS CHAR) FROM information_schema.TABLES WHERE TABLE_SCHEMA = '{QaSchemedDb.Schema}'"
                    )
                );
            }
            finally
            {
                await QaScope.HomeAsync(server, $"DROP DATABASE IF EXISTS `{QaSchemedDb.Schema}`");
            }
        }
    }

    [Fact]
    public async Task A28_a_long_convention_name_is_shortened_and_an_explicit_one_fails_naming_each_providers_limit()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        foreach (DatabaseServer server in Qa.RequireMySql())
        {
            await using QaScope scope = await QaScope.OpenAsync(server);
            await using (var db = scope.Open<QaLongNameDb>())
            {
                Assert.True(await db.Database.EnsureCreatedAsync(ct));
                List<string?[]> indexes = await scope.RowsAsync(
                    "SELECT CAST(INDEX_NAME AS CHAR) FROM information_schema.STATISTICS WHERE TABLE_SCHEMA = DATABASE() AND INDEX_NAME <> 'PRIMARY'"
                );
                string index = indexes.Single()[0]!;
                Assert.True(index.Length <= 64, index);
                Assert.StartsWith("IX_", index, StringComparison.Ordinal);
            }

            var log = new QaLog();
            await using (var db = scope.Open<QaExplicitNameDb>(log))
            {
                Exception error = await Assert.ThrowsAnyAsync<Exception>(() => db.Database.EnsureCreatedAsync(ct));
                Assert.False(error is DatabaseException, error.ToString());
                Assert.Contains("MySQL's 64 characters", error.Message, StringComparison.Ordinal);
                Assert.Empty(log.Statements());
            }
        }

        List<DatabaseServer> pg = Qa.PostgresServers();
        Assert.SkipUnless(pg.Count > 0, "no PostgreSQL server announced");
        foreach (DatabaseServer server in pg)
        {
            await using var source = new Darkraise.Data.Drivers.Postgres.PostgresSource(QaPg.Options(server, null));
            var log = new QaLog();
            await using var db = new QaExplicitNameDb(
                new DbContextOptionsBuilder<QaExplicitNameDb>().UsePostgres(source).UseLogger(log).Options
            );
            Exception error = await Assert.ThrowsAnyAsync<Exception>(() => db.Database.EnsureCreatedAsync(ct));
            Assert.False(error is DatabaseException, error.ToString());
            Assert.Contains("PostgreSQL's 63 bytes", error.Message, StringComparison.Ordinal);
            Assert.Empty(log.Statements());
        }
    }
}

// ---------------------------------------------------------------------------------------------------------------------
// A29, A30: raw SQL, json and Trim
// ---------------------------------------------------------------------------------------------------------------------

public sealed class QaPat
{
    public int Id { get; set; }

    public string Name { get; set; } = "";

    public int Age { get; set; }

    public DateTime At { get; set; }
}

public sealed class QaPatDb(DbContextOptions<QaPatDb> options) : DbContext(options)
{
    protected override void OnModelCreating(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<QaPat>(e =>
        {
            e.ToTable("qa_pat");
            e.Property(x => x.Name).HasMaxLength(50);
        });
}

public sealed class QaRawStamp
{
    public DateTime At { get; set; }
}

public sealed class QaRawTimestamp
{
    public DateTime T { get; set; }
}

public sealed class QaDoc
{
    public int Id { get; set; }

    public string Payload { get; set; } = "";
}

public sealed class QaDocDb(DbContextOptions<QaDocDb> options) : DbContext(options)
{
    protected override void OnModelCreating(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<QaDoc>(e =>
        {
            e.ToTable("qa_doc");
            e.Property(x => x.Payload).HasColumnType("json");
        });
}

public sealed class QaTrim
{
    public int Id { get; set; }

    public string Text { get; set; } = "";
}

public sealed class QaTrimDb(DbContextOptions<QaTrimDb> options) : DbContext(options)
{
    protected override void OnModelCreating(ModelBuilder modelBuilder) => modelBuilder.Entity<QaTrim>(e => e.ToTable("qa_trim"));
}

[Collection("DataServers")]
public sealed class QaRawSqlTests
{
    private static async Task<(QaScope Scope, QaLog Log, QaPatDb Db)> OpenAsync(DatabaseServer server, CancellationToken ct)
    {
        QaScope scope = await QaScope.OpenAsync(server);
        var log = new QaLog();
        var db = new QaPatDb(scope.Builder<QaPatDb>(log).EnableSensitiveDataLogging().Options);
        await db.Database.EnsureCreatedAsync(ct);
        db.AddRange(
            new QaPat
            {
                Name = "ann",
                Age = 20,
                At = new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc),
            },
            new QaPat
            {
                Name = "bob",
                Age = 30,
                At = new DateTime(2026, 2, 3, 4, 5, 6, DateTimeKind.Utc),
            },
            new QaPat
            {
                Name = "cy",
                Age = 40,
                At = new DateTime(2026, 3, 4, 5, 6, 7, DateTimeKind.Utc),
            },
            new QaPat
            {
                Name = "di",
                Age = 50,
                At = new DateTime(2026, 4, 5, 6, 7, 8, DateTimeKind.Utc),
            }
        );
        await db.SaveChangesAsync(ct);
        return (scope, log, db);
    }

    private static string Last(QaLog log) => log.Statements()[^1];

    [Fact]
    public async Task A29_every_raw_form_sends_each_hole_as_a_question_mark_parameter_in_text_order()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        foreach (DatabaseServer server in Qa.RequireMySql())
        {
            (QaScope scope, QaLog log, QaPatDb db) = await OpenAsync(server, ct);
            await using (scope)
            await using (db)
            {
                int age = 25;
                string name = "cy";
                List<QaPat> a = await db.Set<QaPat>()
                    .FromSql($"SELECT * FROM qa_pat WHERE Age > {age} AND Name <> {name} ORDER BY Id")
                    .AsNoTracking()
                    .ToListAsync(ct);
                Assert.Equal(["bob", "di"], a.Select(p => p.Name));
                Assert.Contains("Age > ? AND Name <> ?", Last(log), StringComparison.Ordinal);
                Assert.Contains("[Parameters: $1=25, $2='cy']", Last(log), StringComparison.Ordinal);

                // The values follow the holes' text order, not their numbers.
                List<QaPat> b = await db.Set<QaPat>()
                    .FromSqlRaw("SELECT * FROM qa_pat WHERE Name = {1} OR Age = {0}", 20, "di")
                    .AsNoTracking()
                    .OrderBy(p => p.Id)
                    .ToListAsync(ct);
                Assert.Equal(["ann", "di"], b.Select(p => p.Name));
                Assert.Contains("[Parameters: $1='di', $2=20]", Last(log), StringComparison.Ordinal);

                int id = 2;
                Assert.Equal(
                    [30],
                    await db
                        .Database.SqlQuery<int>($"SELECT Age AS Value FROM qa_pat WHERE Id = {id} AND Age < {99}")
                        .ToListAsync(ct)
                );
                Assert.Contains("Id = ? AND Age < ?", Last(log), StringComparison.Ordinal);
                Assert.Equal(
                    [40],
                    await db
                        .Database.SqlQueryRaw<int>("SELECT Age AS Value FROM qa_pat WHERE Name = {1} AND Id = {0}", 3, "cy")
                        .ToListAsync(ct)
                );
                Assert.Contains("[Parameters: $1='cy', $2=3]", Last(log), StringComparison.Ordinal);

                string renamed = "zed";
                Assert.Equal(1, await db.Database.ExecuteSqlAsync($"UPDATE qa_pat SET Name = {renamed} WHERE Id = {id}", ct));
                Assert.Contains("[Parameters: $1='zed', $2=2]", Last(log), StringComparison.Ordinal);
                Assert.Equal(1, await db.Database.ExecuteSqlRawAsync("UPDATE qa_pat SET Name = {1} WHERE Id = {0}", [1, "amy"]));
                Assert.Contains("[Parameters: $1='amy', $2=1]", Last(log), StringComparison.Ordinal);

                // A composed raw root is a derived table, and returns what LINQ to Objects returns.
                List<QaPat> all = await db.Set<QaPat>().AsNoTracking().OrderBy(p => p.Id).ToListAsync(ct);
                List<string> composed = await db.Set<QaPat>()
                    .FromSql($"SELECT * FROM qa_pat WHERE Age >= {20}")
                    .Where(p => p.Age > 25)
                    .OrderByDescending(p => p.Id)
                    .Select(p => p.Name)
                    .ToListAsync(ct);
                Assert.Equal([.. all.Where(p => p.Age > 25).OrderByDescending(p => p.Id).Select(p => p.Name)], composed);

                // No argument: the text is a script.
                Assert.True(
                    await db.Database.ExecuteSqlRawAsync(
                        "INSERT INTO qa_pat (Name, Age, At) VALUES ('s1', 1, '2026-01-01 00:00:00'); INSERT INTO qa_pat (Name, Age, At) VALUES ('s2', 2, '2026-01-01 00:00:00')",
                        ct
                    ) >= 0
                );
                Assert.Equal(
                    "2",
                    await scope.ScalarAsync("SELECT CAST(COUNT(*) AS CHAR) FROM qa_pat WHERE Name IN ('s1', 's2')")
                );
            }
        }
    }

    [Fact]
    public async Task A29_an_array_hole_is_refused_before_any_io_naming_the_in_list_form()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using MySqlSource dead = QaDead.Source();
        await using var db = new QaPatDb(new DbContextOptionsBuilder<QaPatDb>().UseMySql(dead).Options);
        int[] ids = [1, 2];
        Exception error = await Assert.ThrowsAnyAsync<Exception>(() =>
            db.Set<QaPat>().FromSql($"SELECT * FROM qa_pat WHERE Id IN {ids}").ToListAsync(ct)
        );
        Assert.False(error is DatabaseException, error.ToString());
        Assert.Contains("IN (?", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A29_a_raw_datetime_read_is_utc_and_a_raw_timestamp_read_follows_the_porting_guide()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        foreach (DatabaseServer server in Qa.RequireMySql())
        {
            (QaScope scope, QaLog log, QaPatDb db) = await OpenAsync(server, ct);
            await using (scope)
            await using (db)
            {
                await scope.ExecAsync("CREATE TABLE qa_ts (Id int NOT NULL PRIMARY KEY, T timestamp(6) NOT NULL)");
                await scope.ExecAsync("INSERT INTO qa_ts VALUES (1, '2026-12-11 08:30:00.500000')");
                List<QaRawStamp> stamps = await db
                    .Database.SqlQuery<QaRawStamp>($"SELECT At FROM qa_pat ORDER BY Id")
                    .ToListAsync(ct);
                Assert.Equal(4, stamps.Count);
                Assert.All(stamps, s => Assert.Equal(DateTimeKind.Utc, s.At.Kind));
                Assert.Equal(new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc), stamps[0].At);

                // §3.9 and the porting guide: a TIMESTAMP read raw is the session zone's wall clock, Kind Unspecified.
                QaRawTimestamp stamp = (
                    await db.Database.SqlQuery<QaRawTimestamp>($"SELECT T FROM qa_ts").ToListAsync(ct)
                ).Single();
                Assert.Equal(DateTimeKind.Unspecified, stamp.T.Kind);
                Assert.Equal(new DateTime(2026, 12, 11, 8, 30, 0, 500, DateTimeKind.Unspecified), stamp.T);
            }
        }
    }

    [Fact]
    public async Task A30_equality_grouping_and_distinct_on_a_json_column_fail_translation_naming_the_column_before_any_io()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using MySqlSource dead = QaDead.Source();
        await using var db = new QaDocDb(new DbContextOptionsBuilder<QaDocDb>().UseMySql(dead).Options);
        string payload = "{}";
        foreach (
            Func<Task> run in new Func<Task>[]
            {
                () => db.Set<QaDoc>().Where(d => d.Payload == payload).ToListAsync(ct),
                () => db.Set<QaDoc>().GroupBy(d => d.Payload).Select(g => g.Key).ToListAsync(ct),
                () => db.Set<QaDoc>().Select(d => d.Payload).Distinct().ToListAsync(ct),
            }
        )
        {
            Exception error = await Assert.ThrowsAnyAsync<Exception>(run);
            Assert.False(error is DatabaseException, error.ToString());
            Assert.Contains("Payload", error.Message, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task A30_Trim_removes_the_characters_csharps_Trim_removes()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        List<string> texts = ["\t x \n", "　y　", " z", "plain", "  ", "", " nb ", "a b"];
        for (int c = 0; c <= 0xFFFF; c++)
        {
            if (char.IsWhiteSpace((char)c))
                texts.Add($"{(char)c}w{(char)c}v{(char)c}");
        }

        foreach (DatabaseServer server in Qa.RequireMySql())
        {
            await using QaScope scope = await QaScope.OpenAsync(server);
            await using var db = scope.Open<QaTrimDb>();
            await db.Database.EnsureCreatedAsync(ct);
            db.AddRange(texts.Select(t => new QaTrim { Text = t }));
            await db.SaveChangesAsync(ct);

            List<QaTrim> rows = await db.Set<QaTrim>().AsNoTracking().OrderBy(x => x.Id).ToListAsync(ct);
            List<string> trimmed = await db.Set<QaTrim>().OrderBy(x => x.Id).Select(x => x.Text.Trim()).ToListAsync(ct);
            Assert.Equal(rows.Count, trimmed.Count);
            for (int i = 0; i < rows.Count; i++)
                Assert.True(
                    rows[i].Text.Trim() == trimmed[i],
                    $"row {i}: expected [{Escape(rows[i].Text.Trim())}], server gave [{Escape(trimmed[i])}] for [{Escape(rows[i].Text)}]"
                );

            Assert.Equal(
                [.. rows.Where(r => r.Text.Trim() == "x").Select(r => r.Id)],
                await db.Set<QaTrim>().Where(x => x.Text.Trim() == "x").OrderBy(x => x.Id).Select(x => x.Id).ToListAsync(ct)
            );
        }
    }

    private static string Escape(string text) =>
        string.Concat(text.Select(c => c is >= ' ' and < '\u007f' ? c.ToString() : $"\\u{(int)c:x4}"));
}

// ---------------------------------------------------------------------------------------------------------------------
// A38, A40 to A43: sensitive logging, refused settings and the snapshot
// ---------------------------------------------------------------------------------------------------------------------

public sealed class QaCapital
{
    public int Id { get; set; }
}

public sealed class QaCapitalDb(DbContextOptions<QaCapitalDb> options) : DbContext(options)
{
    protected override void OnModelCreating(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<QaCapital>(e => e.ToTable("QaCapitalTable"));
}

[Collection("DataServers")]
public sealed class QaSessionTests
{
    private const string Secret = "SECRET-VALUE-4242";

    [Fact]
    public async Task A38_a_failed_save_carries_no_parameter_value_unless_sensitive_logging_is_on()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        foreach (DatabaseServer server in Qa.RequireMySql())
        foreach (bool sensitive in new[] { false, true })
        {
            await using QaScope scope = await QaScope.OpenAsync(server);
            var log = new QaLog();
            DbContextOptionsBuilder<QaSaveDb> builder = scope.Builder<QaSaveDb>(log);
            if (sensitive)
                builder.EnableSensitiveDataLogging();
            await using var db = new QaSaveDb(builder.Options);
            await db.Database.EnsureCreatedAsync(ct);
            db.Add(new QaUniq { Code = Secret });
            await db.SaveChangesAsync(ct);

            await using var second = new QaSaveDb(builder.Options);
            second.Add(new QaUniq { Code = Secret });
            Exception error = await Assert.ThrowsAnyAsync<Exception>(() => second.SaveChangesAsync(ct));
            string everything = error + "\n" + log.All();
            if (sensitive)
                Assert.Contains(Secret, everything, StringComparison.Ordinal);
            else
                Assert.DoesNotContain(Secret, everything, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task A38_a_session_ended_by_the_server_inside_a_context_transaction_disposes_quietly_and_logs_no_unsent_rollback()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        foreach (DatabaseServer server in Qa.RequireMySql())
        {
            await using QaScope scope = await QaScope.OpenAsync(server);
            var log = new QaLog();
            var db = new QaSaveDb(scope.Builder<QaSaveDb>(log).EnableSensitiveDataLogging().Options);
            await db.Database.EnsureCreatedAsync(ct);
            IDbContextTransaction transaction = await db.Database.BeginTransactionAsync(ct);
            db.Add(new QaUniq { Code = "before-kill" });
            await db.SaveChangesAsync(ct);
            long session = (await db.Database.SqlQuery<long>($"SELECT CONNECTION_ID() AS Value").ToListAsync(ct)).Single();

            await scope.ExecAsync($"KILL {session}");
            await Task.Delay(300, ct);
            db.Add(new QaUniq { Code = "after-kill" });
            await Assert.ThrowsAnyAsync<DatabaseException>(() => db.SaveChangesAsync(ct));

            Exception? disposal = await Record.ExceptionAsync(async () =>
            {
                await transaction.DisposeAsync();
                await db.DisposeAsync();
            });
            Assert.Null(disposal);
            Assert.DoesNotContain(log.Statements(), s => s.Contains("ROLLBACK", StringComparison.Ordinal));
        }
    }

    [Fact]
    public async Task A40_Use_Affected_Rows_is_refused_naming_the_keyword_by_both_UseMySql_forms()
    {
        ArgumentException text = Assert.ThrowsAny<ArgumentException>(() =>
            new DbContextOptionsBuilder<QaNoteDb>().UseMySql(
                "Server=127.0.0.1;Port=1;User ID=u;Password=p;Use Affected Rows=true"
            )
        );
        Assert.Contains("Use Affected Rows", text.Message, StringComparison.Ordinal);

        await using var source = new MySqlSource(
            new MySqlSourceOptions
            {
                Server = "127.0.0.1",
                Port = 1,
                UserId = "u",
                Password = "p",
                SslMode = MySqlSslMode.None,
                UseAffectedRows = true,
            }
        );
        ArgumentException fromSource = Assert.ThrowsAny<ArgumentException>(() =>
            new DbContextOptionsBuilder<QaNoteDb>().UseMySql(source)
        );
        Assert.Contains("Use Affected Rows", fromSource.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A41_a_source_whose_session_lost_strict_mode_refuses_every_operation_naming_sql_mode_and_is_checked_again()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        foreach (DatabaseServer server in Qa.RequireMySql())
        {
            await using QaScope scope = await QaScope.OpenAsync(server);
            await using (var setup = scope.Open<QaTeaDb>())
                await setup.Database.EnsureCreatedAsync(ct);
            string globalBefore = (await scope.ScalarAsync("SELECT @@GLOBAL.sql_mode"))!;

            MySqlSourceOptions options = scope.NewOptions();
            options.MaximumPoolSize = 1;
            options.ConnectionReset = false;
            await using var fouled = new MySqlSource(options);

            async Task SetMode(string mode)
            {
                DatabaseConnection connection = await fouled.OpenConnectionAsync(ct);
                await using (connection)
                    await connection.CreateCommand($"SET SESSION sql_mode = {mode}").ExecuteAsync(ct);
            }

            await SetMode("''");
            await using (var db = new QaTeaDb(new DbContextOptionsBuilder<QaTeaDb>().UseMySql(fouled).Options))
            {
                db.Add(new QaTea { Name = "refused" });
                InvalidOperationException refusal = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                    db.SaveChangesAsync(ct)
                );
                Assert.Contains("sql_mode", refusal.Message, StringComparison.Ordinal);
                Assert.Equal("0", await scope.ScalarAsync("SELECT CAST(COUNT(*) AS CHAR) FROM qa_tea"));
                Assert.Equal(globalBefore, await scope.ScalarAsync("SELECT @@GLOBAL.sql_mode"));

                // The refusal is not cached: the next operation reads the session again, and still refuses.
                await Assert.ThrowsAsync<InvalidOperationException>(() => db.Set<QaTea>().ToListAsync(ct));

                // A mode with neither strict flag is refused; STRICT_ALL_TABLES alone is enough.
                await SetMode("'NO_ZERO_DATE,NO_ENGINE_SUBSTITUTION'");
                await Assert.ThrowsAsync<InvalidOperationException>(() => db.Set<QaTea>().ToListAsync(ct));
                await SetMode("'STRICT_ALL_TABLES'");
                Assert.Empty(await db.Set<QaTea>().ToListAsync(ct));
                await db.SaveChangesAsync(ct);
                Assert.Equal("1", await scope.ScalarAsync("SELECT CAST(COUNT(*) AS CHAR) FROM qa_tea"));
            }

            await scope.ExecAsync("DELETE FROM qa_tea");
            await SetMode("'STRICT_TRANS_TABLES'");
            await using (var db = new QaTeaDb(new DbContextOptionsBuilder<QaTeaDb>().UseMySql(fouled).Options))
                Assert.Empty(await db.Set<QaTea>().ToListAsync(ct));
        }
    }

    [Fact]
    public async Task A42_where_the_server_folds_case_a_second_EnsureCreated_with_capitals_in_table_names_returns_false_without_ddl()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        foreach (DatabaseServer server in Qa.RequireMySql())
        {
            await using QaScope scope = await QaScope.OpenAsync(server);
            long folding = long.Parse(
                (await scope.ScalarAsync("SELECT CAST(@@lower_case_table_names AS CHAR)"))!,
                CultureInfo.InvariantCulture
            );
            var log = new QaLog();
            await using var db = scope.Open<QaCapitalDb>(log);
            Assert.True(await db.Database.EnsureCreatedAsync(ct));
            int mark = log.Statements().Count;
            if (folding != 0)
            {
                Assert.False(await db.Database.EnsureCreatedAsync(ct));
                Assert.DoesNotContain(
                    log.Statements().Skip(mark),
                    s => s.Contains("CREATE ", StringComparison.Ordinal) || s.Contains("DROP ", StringComparison.Ordinal)
                );
            }
        }
    }

    [Fact]
    public async Task A43_inside_a_default_level_transaction_ReloadAsync_returns_the_snapshot_and_at_read_committed_it_sees_the_other_session()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        foreach (DatabaseServer server in Qa.RequireMySql())
        foreach (bool readCommitted in new[] { false, true })
        {
            await using QaScope scope = await QaScope.OpenAsync(server);
            await using (var setup = scope.Open<QaTeaDb>())
            {
                await setup.Database.EnsureCreatedAsync(ct);
                setup.Add(new QaTea { Name = "start" });
                await setup.SaveChangesAsync(ct);
            }

            await using var mine = scope.Open<QaTeaDb>();
            await using IDbContextTransaction transaction = await mine.Database.BeginTransactionAsync(
                readCommitted ? System.Data.IsolationLevel.ReadCommitted : System.Data.IsolationLevel.Unspecified,
                ct
            );
            QaTea tea = await mine.Set<QaTea>().SingleAsync(ct);

            await using (var other = scope.Open<QaTeaDb>())
            {
                QaTea theirs = await other.Set<QaTea>().SingleAsync(ct);
                theirs.Name = "theirs";
                await other.SaveChangesAsync(ct);
            }

            tea.Name = "mine";
            await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => mine.SaveChangesAsync(ct));
            await mine.Entry(tea).ReloadAsync(ct);
            if (readCommitted)
            {
                Assert.Equal("theirs", tea.Name);
                Assert.Equal(1u, tea.Version);
                tea.Name = "mine again";
                await mine.SaveChangesAsync(ct);
                await transaction.CommitAsync(ct);
                Assert.Equal("mine again", await scope.ScalarAsync("SELECT Name FROM qa_tea"));
            }
            else
            {
                Assert.Equal("start", tea.Name); // the transaction's snapshot
                Assert.Equal(0u, tea.Version);
                tea.Name = "mine again";
                await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => mine.SaveChangesAsync(ct));
                await transaction.RollbackAsync(ct);
                Assert.Equal("theirs", await scope.ScalarAsync("SELECT Name FROM qa_tea"));
            }
        }
    }
}

// ---------------------------------------------------------------------------------------------------------------------
// A3, A44, A45: the guards
// ---------------------------------------------------------------------------------------------------------------------

[Collection("DataServers")]
public sealed class QaGuardTests
{
    private static string Root()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !File.Exists(Path.Combine(dir, "Darkraise Framework.slnx")))
            dir = Path.GetDirectoryName(dir);
        return dir ?? throw new InvalidOperationException("repository root not found");
    }

    [Fact]
    public void A3_every_neutral_row_is_registered_for_both_providers_and_the_guard_convicts_a_missing_registration()
    {
        // The repository's state, read without the guard's helpers: every public row of Behaviour/Orm is registered once,
        // for postgres and mysql.
        System.Reflection.MethodInfo[] neutral =
        [
            .. typeof(Darkraise.Data.Testing.Behaviour.Orm.ServerScope)
                .Assembly.GetTypes()
                .Where(type => type.Namespace == "Darkraise.Data.Testing.Behaviour.Orm")
                .SelectMany(type =>
                    type.GetMethods(
                        System.Reflection.BindingFlags.Public
                            | System.Reflection.BindingFlags.Static
                            | System.Reflection.BindingFlags.DeclaredOnly
                    )
                )
                .Where(method =>
                    method.ReturnType == typeof(Task)
                    && method
                        .GetParameters()
                        .Select(p => p.ParameterType)
                        .SequenceEqual([typeof(DatabaseServer), typeof(CancellationToken)])
                ),
        ];
        Assert.True(neutral.Length > 100, $"only {neutral.Length} neutral rows");
        foreach (System.Reflection.MethodInfo method in neutral)
        {
            BehaviourTest[] rows = [.. BehaviourSuite.All.Where(row => row.Run.Method == method)];
            Assert.True(rows.Length == 1, $"{method.Name} is registered {rows.Length} times");
            Assert.Contains("postgres", rows[0].Providers);
            Assert.Contains("mysql", rows[0].Providers);
        }

        // Every ORM row still under Behaviour/Postgres is listed with a reason that is not a promise of a move.
        foreach ((string row, string reason) in Darkraise.Data.Testing.Behaviour.Postgres.PostgresOnlyRows.Reasons)
        {
            Assert.False(string.IsNullOrWhiteSpace(reason), row);
            Assert.DoesNotContain("moves in Task", reason, StringComparison.Ordinal);
            Assert.Contains(BehaviourSuite.All, test => test.Name == row && test.Providers.SequenceEqual(["postgres"]));
        }

        // The guard fails on a neutral row registered for one provider, on an unregistered one, and on an unlisted PostgreSQL row.
        System.Reflection.MethodInfo sample = neutral[0];
        string[] both = ["postgres", "mysql"];
        Assert.NotEmpty(
            Behaviour.NeutralInventoryTests.NeutralProblems(
                [sample],
                [BehaviourSuite.Test(Darkraise.Data.Testing.Behaviour.Orm.Scope.Round_trip_through_scope, "postgres")],
                both
            )
        );
        Assert.NotEmpty(
            Behaviour.NeutralInventoryTests.NeutralProblems(
                [
                    typeof(Darkraise.Data.Testing.Behaviour.Orm.Scope).GetMethod(
                        nameof(Darkraise.Data.Testing.Behaviour.Orm.Scope.Round_trip_through_scope)
                    )!,
                ],
                [],
                both
            )
        );
        BehaviourTest isolation = BehaviourSuite.Test(
            Darkraise.Data.Testing.Behaviour.Postgres.ContextTransactions.Isolation_level_and_outcomes,
            "postgres"
        );
        HashSet<string> ormClasses = [nameof(Darkraise.Data.Testing.Behaviour.Postgres.ContextTransactions)];
        Assert.NotEmpty(
            Behaviour.NeutralInventoryTests.ListingProblems([isolation], ormClasses, new Dictionary<string, string>())
        );
        Assert.NotEmpty(
            Behaviour.NeutralInventoryTests.ListingProblems(
                [isolation],
                ormClasses,
                new Dictionary<string, string> { [isolation.Name] = "  " }
            )
        );
        Assert.Empty(
            Behaviour.NeutralInventoryTests.ListingProblems(
                [isolation],
                ormClasses,
                new Dictionary<string, string> { [isolation.Name] = "uses current_setting" }
            )
        );
    }

    private static readonly string[] Products =
    [
        "postgres",
        "mysql",
        "mariadb",
        "sql server",
        "sqlserver",
        "sqlite",
        "npgsql",
        "pomelo",
    ];

    // The string literals of a C# text outside comments: regular, verbatim, interpolated (their literal parts) and raw.
    internal static List<string> Literals(string source)
    {
        string noComments = System.Text.RegularExpressions.Regex.Replace(
            source,
            @"//[^\n]*|/\*.*?\*/|@""(?:[^""]|"""")*""|""""""(?:.|\n)*?""""""|\$?""(?:\\.|[^""\\\n])*""",
            match =>
                match.Value.StartsWith("//", StringComparison.Ordinal) || match.Value.StartsWith("/*", StringComparison.Ordinal)
                    ? ""
                    : "\u0001" + match.Value + "\u0002",
            System.Text.RegularExpressions.RegexOptions.Singleline
        );
        List<string> found = [];
        int at = 0;
        while ((at = noComments.IndexOf('\u0001', at)) >= 0)
        {
            int end = noComments.IndexOf('\u0002', at);
            found.Add(noComments[(at + 1)..end]);
            at = end + 1;
        }

        return found;
    }

    internal static List<string> ProductLiterals(string source) =>
        [
            .. Literals(source)
                .Where(literal => Products.Any(product => literal.Contains(product, StringComparison.OrdinalIgnoreCase))),
        ];

    [Fact]
    public void A44_no_string_literal_of_a_provider_neutral_data_file_names_a_database_product()
    {
        Assert.NotEmpty(ProductLiterals("var a = \"Npgsql says hi\"; // \"MySQL\""));
        Assert.Empty(ProductLiterals("var a = \"hello\"; // \"MySQL\"\n/* \"Postgres\" */"));
        Assert.NotEmpty(ProductLiterals("var a = $\"the {x} PostgreSQL value\";"));

        string data = Path.Combine(Root(), "src", "Darkraise", "Data");
        string[] providerFolders =
        [
            Path.Combine(data, "Providers", "Postgres"),
            Path.Combine(data, "Providers", "MySql"),
            Path.Combine(data, "Providers", "SqlServer"),
            Path.Combine(data, "Drivers", "Postgres"),
            Path.Combine(data, "Drivers", "MySql"),
            Path.Combine(data, "Drivers", "SqlServer"),
            Path.Combine(data, "Providers", "Sqlite"),
            Path.Combine(data, "Drivers", "Sqlite"),
        ];
        string[] providerFiles =
        [
            "PostgresDbContextOptionsExtensions.cs",
            "PostgresContextOptionsBuilder.cs",
            "MySqlDbContextOptionsExtensions.cs",
            "MySqlContextOptionsBuilder.cs",
            "SqlServerDbContextOptionsExtensions.cs",
            "SqlServerContextOptionsBuilder.cs",
        ];
        List<string> faults = [];
        int scanned = 0;
        foreach (string file in Directory.EnumerateFiles(data, "*.cs", SearchOption.AllDirectories))
        {
            if (providerFolders.Any(folder => file.StartsWith(folder + Path.DirectorySeparatorChar, StringComparison.Ordinal)))
                continue;
            if (Path.GetDirectoryName(file) == data && providerFiles.Contains(Path.GetFileName(file)))
                continue;
            scanned++;
            faults.AddRange(
                ProductLiterals(File.ReadAllText(file)).Select(literal => Path.GetRelativePath(data, file) + ": " + literal)
            );
        }

        Assert.True(scanned > 100, $"only {scanned} neutral files scanned");
        Assert.Empty(faults);
    }

    [Fact]
    public void A45_the_isolation_guard_convicts_server_wide_statements_and_unscoped_databases_in_orm_and_mysql_rows()
    {
        foreach (
            Behaviour.BehaviourIsolationTests.Folder folder in new[]
            {
                Behaviour.BehaviourIsolationTests.Folder.Orm,
                Behaviour.BehaviourIsolationTests.Folder.MySql,
            }
        )
        {
            foreach (
                string statement in new[]
                {
                    "SET GLOBAL max_connections = 10",
                    "SET PERSIST max_connections = 10",
                    "CREATE USER 'u'@'%'",
                    "CREATE DATABASE elsewhere",
                }
            )
            {
                string row = $$"""
                    public static async Task Make(DatabaseServer server, CancellationToken cancellation)
                    {
                        await Run("{{statement}}");
                    }
                    """;
                Assert.NotEmpty(Behaviour.BehaviourIsolationTests.Problems("T.cs", row, folder));
            }

            const string scoped = """
                public static async Task Make(DatabaseServer server, CancellationToken cancellation)
                {
                    string database = "drt_" + Hex();
                    await Run($"CREATE DATABASE `{database}`");
                    try { await Run("SELECT 1"); }
                    finally { await Run($"DROP DATABASE IF EXISTS `{database}`"); }
                }
                """;
            Assert.Empty(Behaviour.BehaviourIsolationTests.Problems("T.cs", scoped, folder));
        }

        // The repository's rows: the only files that run such statements are the documented exceptions.
        string behaviour = Path.Combine(Root(), "tests", "Darkraise.Data.Testing", "Behaviour");
        string[] allowed = ["MySqlServerScope.cs", "SqlServerServerScope.cs", "Connecting.cs", "ResetProbe.cs", "Resetting.cs"];
        System.Text.RegularExpressions.Regex serverWide = new(
            @"\b(SET\s+(GLOBAL|PERSIST)|CREATE\s+USER)\b",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase
        );
        foreach (
            string file in new[] { "Orm", "MySql" }.SelectMany(folder =>
                Directory.EnumerateFiles(Path.Combine(behaviour, folder), "*.cs")
            )
        )
        {
            if (serverWide.IsMatch(File.ReadAllText(file)))
                Assert.Contains(Path.GetFileName(file), allowed);
        }
    }

    [Fact]
    public async Task A45_no_drt_database_is_left_on_any_server_after_the_runs_of_this_process()
    {
        Assert.SkipUnless(Qa.MySqlServers().Count > 0, DatabaseServers.NotAnnounced);
        const string Schemata =
            "SELECT CAST(SCHEMA_NAME AS CHAR) FROM information_schema.SCHEMATA WHERE SCHEMA_NAME LIKE 'drt\\_%'";
        foreach (DatabaseServer server in Qa.MySqlServers())
        {
            MySqlSourceOptions options = MySqlServers.Options(server);
            options.Pooling = false;
            await using var home = new MySqlSource(options);

            // The drop every row relies on, checked on a scope of this test's own.
            string own;
            await using (ServerScope scope = await ServerScope.OpenAsync(server, CancellationToken.None))
            {
                own = scope.DatabaseName;
                Assert.Contains(own, (await QaScope.RowsAsync(home, Schemata)).Select(row => row[0]));
            }
            Assert.DoesNotContain(own, (await QaScope.RowsAsync(home, Schemata)).Select(row => row[0]));

            // Read the live set after the server: a database created between the two reads is in the set.
            List<string?[]> left = await QaScope.RowsAsync(home, Schemata);
            IReadOnlyCollection<string> open = MySqlServerScope.Open;
            Assert.DoesNotContain(left.Select(row => row[0]), name => !open.Contains(name!));
        }
    }
}
