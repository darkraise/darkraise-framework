#pragma warning disable CA1859, CA2000, CA1812, CA1822, CA1002, CA2227, CA1819, CS8618 // test contexts and entities are disposed by their scopes
using System.Globalization;
using System.Text;
using Darkraise.Data;
using Darkraise.Data.ChangeTracking;
using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.MySql;
using Darkraise.Data.Metadata;
using Darkraise.Data.Testing;
using Darkraise.Data.Testing.Behaviour.MySql;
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
        if (create)
        {
            string clause = collation is null ? "" : " COLLATE " + collation;
            await HomeAsync(server, $"CREATE DATABASE `{database}` DEFAULT CHARACTER SET utf8mb4{clause}");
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
