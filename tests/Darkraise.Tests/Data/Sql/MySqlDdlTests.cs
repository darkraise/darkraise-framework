using Darkraise.Data;
using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.MySql;
using Darkraise.Data.Metadata;
using Darkraise.Data.Providers;
using Darkraise.Data.Providers.MySql;
using Darkraise.Data.Sql;
using Darkraise.Tests.Data.Drivers.MySql;

namespace Darkraise.Tests.Data.Sql;

public sealed class MySqlDdlTests
{
    public sealed class GoldenAuthor
    {
        public int Id { get; set; }

        public string Name { get; set; } = "";

        public string? Bio { get; set; }

        public bool Active { get; set; }

        public uint Version { get; set; }
    }

    public sealed class GoldenTag
    {
        public string Code { get; set; } = "";
    }

    public sealed class GoldenPost
    {
        public int AuthorId { get; set; }

        public int Number { get; set; }

        public string Title { get; set; } = "";

        public string? TagCode { get; set; }

        public short Rank { get; set; }

        public long Views { get; set; }

        public float Score { get; set; }

        public double Weight { get; set; }

        public decimal Price { get; set; }

        public byte[] Data { get; set; } = [];

        public byte[]? Hash { get; set; }

        public Guid Ref { get; set; }

        public DateOnly Day { get; set; }

        public TimeOnly At { get; set; }

        public TimeSpan Span { get; set; }

        public DateTime Created { get; set; }

        public DateTimeOffset Seen { get; set; }
    }

    public sealed class GoldenContext(DbContextOptions<GoldenContext> options) : DbContext(options)
    {
        public DbSet<GoldenAuthor> GoldenAuthor => Set<GoldenAuthor>();

        public DbSet<GoldenTag> GoldenTag => Set<GoldenTag>();

        public DbSet<GoldenPost> GoldenPost => Set<GoldenPost>();

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<GoldenAuthor>(a =>
            {
                a.Property(x => x.Bio).HasDefaultValueSql("'none'");
                a.Property(x => x.Active).HasDefaultValueSql("1");
                a.Property(x => x.Version).IsRowVersion();
                a.HasIndex(x => x.Name).IsUnique();
            });
            modelBuilder.Entity<GoldenTag>().HasKey(t => t.Code);
            modelBuilder.Entity<GoldenPost>(p =>
            {
                p.HasKey(x => new { x.AuthorId, x.Number });
                p.Property(x => x.Title).HasMaxLength(40);
                p.Property(x => x.Hash).HasMaxLength(32);
                p.Property(x => x.Created).HasDefaultValueSql("UTC_TIMESTAMP(6)");
                p.HasIndex(x => x.Title);
                p.HasOne<GoldenAuthor>().WithMany().HasForeignKey(x => x.AuthorId).OnDelete(DeleteBehavior.Cascade);
                p.HasOne<GoldenTag>().WithMany().HasForeignKey(x => x.TagCode).OnDelete(DeleteBehavior.SetNull);
            });
        }
    }

    // A5: every store type of spec §3.3's table, AUTO_INCREMENT, keys, indexes, foreign keys and DEFAULT (…) where a
    // bare literal is refused (a TEXT column) or the default is an expression.
    [Fact]
    public void Golden_ddl()
    {
        using var context = new GoldenContext(MySqlOffline.Options<GoldenContext>());
        DatabaseProvider provider = context.Options.Provider!;

        string[] ddl = [.. SchemaOperations.Create(context.GetModel(), provider.Mapping).Select(provider.Dialect.Generate)];

        Assert.Equal(
            [
                "CREATE TABLE `GoldenAuthor` (`Id` int NOT NULL AUTO_INCREMENT, `Active` tinyint(1) NOT NULL DEFAULT 1, "
                    + "`Bio` longtext DEFAULT ('none'), `Name` varchar(255) NOT NULL, "
                    + "`Version` int unsigned NOT NULL DEFAULT 0, CONSTRAINT `PK_GoldenAuthor` PRIMARY KEY (`Id`))",
                "CREATE TABLE `GoldenPost` (`AuthorId` int NOT NULL, `Number` int NOT NULL, `At` time(6) NOT NULL, "
                    + "`Created` datetime(6) NOT NULL DEFAULT (UTC_TIMESTAMP(6)), `Data` longblob NOT NULL, "
                    + "`Day` date NOT NULL, `Hash` varbinary(32), `Price` decimal(65,28) NOT NULL, "
                    + "`Rank` smallint NOT NULL, `Ref` char(36) NOT NULL, `Score` float NOT NULL, "
                    + "`Seen` datetime(6) NOT NULL, `Span` time(6) NOT NULL, `TagCode` varchar(255), "
                    + "`Title` varchar(40) NOT NULL, `Views` bigint NOT NULL, `Weight` double NOT NULL, "
                    + "CONSTRAINT `PK_GoldenPost` PRIMARY KEY (`AuthorId`, `Number`))",
                "CREATE TABLE `GoldenTag` (`Code` varchar(255) NOT NULL, CONSTRAINT `PK_GoldenTag` PRIMARY KEY (`Code`))",
                "CREATE UNIQUE INDEX `IX_GoldenAuthor_Name` ON `GoldenAuthor` (`Name`)",
                "CREATE INDEX `IX_GoldenPost_Title` ON `GoldenPost` (`Title`)",
                "CREATE INDEX `IX_GoldenPost_TagCode` ON `GoldenPost` (`TagCode`)",
                "ALTER TABLE `GoldenPost` ADD CONSTRAINT `FK_GoldenPost_GoldenAuthor_AuthorId` FOREIGN KEY (`AuthorId`) "
                    + "REFERENCES `GoldenAuthor` (`Id`) ON DELETE CASCADE",
                "ALTER TABLE `GoldenPost` ADD CONSTRAINT `FK_GoldenPost_GoldenTag_TagCode` FOREIGN KEY (`TagCode`) "
                    + "REFERENCES `GoldenTag` (`Code`) ON DELETE SET NULL",
            ],
            ddl
        );
    }

    // A46: session locks are server-wide, so a name holds the database; it fits MySQL's 64 characters.
    [Fact]
    public void Lock_names()
    {
        using var context = new GoldenContext(MySqlOffline.Options<GoldenContext>());
        var schema = Assert.IsAssignableFrom<SessionLockedSchema>(context.Options.Provider!.Schema);
        SqlTable[] tables = [new("s2", "B"), new(null, "A"), new("s1", "C"), new("s2", "D")];

        IReadOnlyList<long> keys = SchemaManager.LockKeys(tables);

        Assert.Equal([SchemaManager.SchemaLockKey("s1"), SchemaManager.SchemaLockKey("s2"), SchemaManager.LockKey(tables)], keys);
        string[] inOne = [.. keys.Select(key => schema.LockName(key, "tenant_one"))];
        string[] inTwo = [.. keys.Select(key => schema.LockName(key, "tenant_two"))];
        foreach (string name in inOne.Concat(inTwo))
        {
            Assert.StartsWith("darkraise_schema_", name, StringComparison.Ordinal);
            Assert.Equal(64, name.Length);
        }
        Assert.Equal(3, inOne.Distinct(StringComparer.Ordinal).Count());
        for (int i = 0; i < keys.Count; i++)
            Assert.NotEqual(inOne[i], inTwo[i]);
        Assert.Equal(inOne[2], schema.LockName(SchemaManager.LockKey([.. tables.Reverse()]), "tenant_one"));
        Assert.Equal($"SELECT GET_LOCK('{inOne[0]}', 29)", schema.AcquireLock(inOne[0], schema.LockWaitSeconds));
        Assert.Equal("SELECT RELEASE_ALL_LOCKS()", schema.ReleaseLocks);
    }

    [Fact]
    public void Expression_defaults()
    {
        // MySQL refuses a bare default on a TEXT, BLOB or JSON column: those take an expression default.
        Assert.Equal(
            "CREATE TABLE `Memo` (`Remark` longtext NOT NULL DEFAULT ('none'), `Notes` mediumblob DEFAULT (0x00), "
                + "`Doc` json DEFAULT ('{}'), `Level` int NOT NULL DEFAULT 5, `Name` varchar(20) DEFAULT 'x', "
                + "`Stamp` datetime(6) NOT NULL DEFAULT (UTC_TIMESTAMP(6)), `Ref` char(36) DEFAULT (UUID()))",
            MySqlSqlDialect.Instance.Generate(
                new CreateTableOperation(
                    new SqlTable(null, "Memo"),
                    [
                        new DdlColumn("Remark", "longtext", Nullable: false, Identity: false, DefaultSql: "'none'"),
                        new DdlColumn("Notes", "mediumblob", Nullable: true, Identity: false, DefaultSql: "0x00"),
                        new DdlColumn("Doc", "json", Nullable: true, Identity: false, DefaultSql: "'{}'"),
                        new DdlColumn("Level", "int", Nullable: false, Identity: false, DefaultSql: "5"),
                        new DdlColumn("Name", "varchar(20)", Nullable: true, Identity: false, DefaultSql: "'x'"),
                        new DdlColumn("Stamp", "datetime(6)", Nullable: false, Identity: false, DefaultSql: "UTC_TIMESTAMP(6)"),
                        new DdlColumn("Ref", "char(36)", Nullable: true, Identity: false, DefaultSql: "UUID()"),
                    ],
                    null
                )
            )
        );
    }

    // A connection whose locks may still be held is broken, so the pool closes it on return instead of renting it out.
    [Fact]
    public async Task Unreleased_locks_break_the_connection()
    {
        using var context = new GoldenContext(MySqlOffline.Options<GoldenContext>());
        var schema = (SessionLockedSchema)context.Options.Provider!.Schema;
        await using var connection = MySqlConnection.ForStream(
            new MySqlScriptedStream([]),
            new MySqlSourceOptions
            {
                Server = "localhost",
                UserId = "u",
                SslMode = MySqlSslMode.None,
            }
        );
        Assert.False(connection.IsBroken);

        schema.LocksNotReleased(connection);

        Assert.True(connection.IsBroken);
    }

    // A context with a logger hands the schema operation its logging wrapper, not the driver's connection.
    [Fact]
    public async Task Unreleased_locks_break_a_logged_connection()
    {
        using var context = new GoldenContext(MySqlOffline.Options<GoldenContext>());
        var schema = (SessionLockedSchema)context.Options.Provider!.Schema;
        await using var connection = MySqlConnection.ForStream(
            new MySqlScriptedStream([]),
            new MySqlSourceOptions
            {
                Server = "localhost",
                UserId = "u",
                SslMode = MySqlSslMode.None,
            }
        );
        DatabaseConnection logged = new ContextLog(new AqLog(), sensitive: false).Wrap(connection);

        schema.LocksNotReleased(logged);

        Assert.True(connection.IsBroken);
        Assert.True(logged.IsBroken);
    }

    // A schema is the same database from any connection: only an unqualified table's lock holds the default database.
    [Fact]
    public void Session_lock_names_hold_the_database_only_for_unqualified_tables()
    {
        using var context = new GoldenContext(MySqlOffline.Options<GoldenContext>());
        var schema = (SessionLockedSchema)context.Options.Provider!.Schema;
        SqlTable[] mixed = [new("s1", "B"), new(null, "A")];
        SqlTable[] qualified = [new("s1", "B"), new("s2", "A")];

        IReadOnlyList<string> mixedOne = SchemaManager.SessionLockNames(schema, mixed, "tenant_one");
        IReadOnlyList<string> mixedTwo = SchemaManager.SessionLockNames(schema, mixed, "tenant_two");
        Assert.Equal(mixedOne[0], mixedTwo[0]);
        Assert.Equal(schema.LockName(SchemaManager.SchemaLockKey("s1"), null), mixedOne[0]);
        Assert.NotEqual(mixedOne[^1], mixedTwo[^1]);
        Assert.Equal(schema.LockName(SchemaManager.LockKey(mixed), "tenant_one"), mixedOne[^1]);

        Assert.Equal(
            SchemaManager.SessionLockNames(schema, qualified, "tenant_one"),
            SchemaManager.SessionLockNames(schema, qualified, "tenant_two")
        );
        Assert.Equal(3, SchemaManager.SessionLockNames(schema, qualified, null).Count);
    }

    [Theory]
    [InlineData(30.0, 29)]
    [InlineData(1.5, 1)]
    [InlineData(1.0, 1)]
    [InlineData(0.0, -1)]
    public void Lock_wait(double commandTimeoutSeconds, int expected) =>
        Assert.Equal(expected, SessionLockedSchema.LockWait(TimeSpan.FromSeconds(commandTimeoutSeconds)));
}
