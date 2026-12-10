using Darkraise.Data;
using Darkraise.Data.ChangeTracking;
using Darkraise.Data.Drivers;
using Darkraise.Data.Providers.MySql;
using Darkraise.Data.Sql;
using Darkraise.Tests.Data.Saving.Fakes;
using Darkraise.Tests.Data.Sql;

namespace Darkraise.Tests.Data.Saving;

public sealed class MySqlSaveTests
{
    private const string InsertMemo = "INSERT INTO `Memo` (`Body`) VALUES (?)";
    private const string SelectMemo = "SELECT `Id`, `Created`, `Remark` FROM `Memo` WHERE `Id` = LAST_INSERT_ID()";
    private const string InsertBadge = "INSERT INTO `Badge` (`Code`, `Body`) VALUES (?, ?)";
    private const string SelectBadge = "SELECT `Remark` FROM `Badge` WHERE `Code` = ?";

    private static readonly DateTime Created = new(2026, 12, 11, 8, 30, 0, DateTimeKind.Utc);

    [Fact]
    public async Task Read_back_pair()
    {
        // A lone insert with values to read back is not a lone statement: the pair runs in the save's transaction.
        var source = new ScriptedSource(
            ScriptStep.Rows(
                new StatementResult(1, LastInsertId: 5),
                new StatementResult(
                    0,
                    [
                        [5, Created, "none"],
                    ]
                )
            ),
            ScriptStep.Ok()
        );
        await using (var context = new MySqlSaveContext(Scripted.Options<MySqlSaveContext>(source, mySql: true)))
        {
            var memo = new Memo { Body = "a" };
            context.Add(memo);

            Assert.Equal(1, await context.SaveChangesAsync());

            Assert.Equal(
                [
                    ["BEGIN", InsertMemo, SelectMemo],
                    ["COMMIT"],
                ],
                source.Sent
            );
            Assert.Equal([(ScalarKind.String, (object?)"a")], source.Parameters[0]);
            Assert.Empty(source.Parameters[1]);
            Assert.Equal((5, Created, "none"), (memo.Id, memo.Created, memo.Remark));
            Assert.Equal(EntityState.Unchanged, context.Entry(memo).State);
        }

        // A client key finds its row by the key's parameter; a key the insert generates alone is the statement's answer.
        source = new ScriptedSource(
            ScriptStep.Rows(
                new StatementResult(1),
                new StatementResult(
                    0,
                    [
                        ["kept"],
                    ]
                ),
                new StatementResult(1, LastInsertId: 9)
            ),
            ScriptStep.Ok()
        );
        await using (var context = new MySqlSaveContext(Scripted.Options<MySqlSaveContext>(source, mySql: true)))
        {
            var badge = new Badge { Code = 7, Body = "b" };
            var shelf = new Shelf { Name = "s" };
            context.AddRange(badge, shelf);

            Assert.Equal(2, await context.SaveChangesAsync());

            Assert.Equal(
                [
                    ["BEGIN", InsertBadge, SelectBadge, "INSERT INTO `Shelf` (`Name`) VALUES (?)"],
                    ["COMMIT"],
                ],
                source.Sent
            );
            Assert.Equal([(ScalarKind.Int32, (object?)7)], source.Parameters[1]);
            Assert.Equal(("kept", 9), (badge.Remark, shelf.Id));
        }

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

    [Fact]
    public async Task Update_read_back_finds_its_row_by_the_key_parameter()
    {
        var source = new ScriptedSource(
            ScriptStep.Rows(
                new StatementResult(1),
                new StatementResult(
                    0,
                    [
                        [2L],
                    ]
                )
            ),
            ScriptStep.Ok()
        );
        await using var context = new MySqlSaveContext(Scripted.Options<MySqlSaveContext>(source, mySql: true));
        var counter = new Counter
        {
            Id = 3,
            Label = "a",
            Version = 1,
        };
        context.Attach(counter);
        counter.Label = "b";

        Assert.Equal(1, await context.SaveChangesAsync());

        Assert.Equal(
            [
                ["BEGIN", "UPDATE `Counter` SET `Label` = ? WHERE `Id` = ?", "SELECT `Version` FROM `Counter` WHERE `Id` = ?"],
                ["COMMIT"],
            ],
            source.Sent
        );
        Assert.Equal([(ScalarKind.Int32, (object?)3)], source.Parameters[1]);
        Assert.Equal(2L, counter.Version);
    }

    [Fact]
    public async Task Read_back_select_that_finds_no_row_rolls_back()
    {
        var source = new ScriptedSource(
            ScriptStep.Rows(new StatementResult(1, LastInsertId: 5), new StatementResult(0)),
            ScriptStep.Ok()
        );
        await using var context = new MySqlSaveContext(Scripted.Options<MySqlSaveContext>(source, mySql: true));
        var memo = new Memo { Body = "a" };
        context.Add(memo);

        DbUpdateException failure = await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync());

        Assert.Contains("Memo", failure.Message, StringComparison.Ordinal);
        Assert.Same(memo, Assert.Single(failure.Entries).Entity);
        Assert.Equal(["ROLLBACK"], source.Sent[^1]);
        Assert.Equal((0, EntityState.Added), (memo.Id, context.Entry(memo).State));
    }

    [Fact]
    public async Task Read_back_select_failure_names_its_entry()
    {
        var source = new ScriptedSource(
            ScriptStep.Fail(Errors.Server("42S22", statementIndex: 1), completedStatements: 1),
            ScriptStep.Ok()
        );
        await using var context = new MySqlSaveContext(Scripted.Options<MySqlSaveContext>(source, mySql: true));
        var badge = new Badge { Code = 7, Body = "b" };
        var memo = new Memo { Body = "a" };
        context.AddRange(badge, memo);

        DbUpdateException failure = await Assert.ThrowsAnyAsync<DbUpdateException>(() => context.SaveChangesAsync());

        // Statement 1 of [badge insert, badge select, memo insert, memo select] is the badge's select, not the memo's insert.
        Assert.Equal(["BEGIN", InsertBadge, SelectBadge, InsertMemo, SelectMemo], source.Sent[0]);
        Assert.Same(badge, Assert.Single(failure.Entries).Entity);
        Assert.Equal(["ROLLBACK"], source.Sent[^1]);
    }

    [Fact]
    public async Task One_batch_per_level()
    {
        var source = new ScriptedSource(
            ScriptStep.Rows(Inserted(1), Inserted(2), Inserted(3)),
            ScriptStep.Rows([.. Enumerable.Range(10, 6).Select(Inserted)]),
            ScriptStep.Ok()
        );
        await using var context = new MySqlSaveContext(Scripted.Options<MySqlSaveContext>(source, mySql: true));
        Shelf[] shelves =
        [
            .. Enumerable
                .Range(0, 3)
                .Select(s => new Shelf
                {
                    Name = $"s{s}",
                    Books = [new Book { Title = $"b{s}a" }, new Book { Title = $"b{s}b" }],
                }),
        ];
        context.AddRange(shelves);

        Assert.Equal(9, await context.SaveChangesAsync());

        Assert.Equal(3, source.RoundTrips);
        Assert.Equal("BEGIN", source.Sent[0][0]);
        Assert.Equal(3, source.Sent[0].Count(sql => sql.StartsWith("INSERT INTO `Shelf`", StringComparison.Ordinal)));
        Assert.Equal(4, source.Sent[0].Count);
        Assert.Equal(6, source.Sent[1].Count);
        Assert.All(source.Sent[1], sql => Assert.StartsWith("INSERT INTO `Book`", sql, StringComparison.Ordinal));
        Assert.Equal(["COMMIT"], source.Sent[2]);

        // The second batch carries the principals' generated keys as parameters.
        Assert.Equal([1, 1, 2, 2, 3, 3], source.Parameters.Skip(3).Select(line => (int)line[0].Value!).Order());
        Assert.Equal([1, 2, 3], shelves.Select(s => s.Id));
        Assert.All(shelves, s => Assert.All(s.Books, b => Assert.Equal(s.Id, b.ShelfId)));
        Assert.Equal([10, 11, 12, 13, 14, 15], shelves.SelectMany(s => s.Books).Select(b => b.Id).Order());
    }

    private static StatementResult Inserted(int key) => new(1, LastInsertId: key);
}

public sealed class Memo
{
    public int Id { get; set; }

    public string Body { get; set; } = "";

    public DateTime Created { get; set; }

    public string? Remark { get; set; }
}

public sealed class Badge
{
    public int Code { get; set; }

    public string Body { get; set; } = "";

    public string? Remark { get; set; }
}

public sealed class Counter
{
    public int Id { get; set; }

    public string Label { get; set; } = "";

    public long Version { get; set; }
}

public sealed class Shelf
{
    public int Id { get; set; }

    public string Name { get; set; } = "";

    public List<Book> Books { get; set; } = [];
}

public sealed class Book
{
    public int Id { get; set; }

    public int ShelfId { get; set; }

    public Shelf Shelf { get; set; } = null!;

    public string Title { get; set; } = "";
}

public sealed class MySqlSaveContext(DbContextOptions options) : DbContext(options)
{
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        modelBuilder.Entity<Memo>(memo =>
        {
            memo.Property(m => m.Created).HasDefaultValueSql("(UTC_TIMESTAMP(6))");
            memo.Property(m => m.Remark).HasDefaultValueSql("'none'");
        });
        modelBuilder.Entity<Badge>(badge =>
        {
            badge.HasKey(b => b.Code);
            badge.Property(b => b.Code).ValueGeneratedNever();
            badge.Property(b => b.Remark).HasDefaultValueSql("'none'");
        });
        modelBuilder.Entity<Counter>(counter =>
        {
            counter.Property(c => c.Id).ValueGeneratedNever();
            counter.Property(c => c.Version).ValueGeneratedOnAddOrUpdate().HasDefaultValueSql("1");
        });
        modelBuilder.Entity<Shelf>().HasMany(s => s.Books).WithOne(b => b.Shelf).HasForeignKey(b => b.ShelfId);
    }
}
