using System.ComponentModel.DataAnnotations;
using Darkraise.Data;
using Darkraise.Data.ChangeTracking;
using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.MySql;
using Darkraise.Data.Metadata;
using Darkraise.Data.Providers.MySql;
using Darkraise.Data.Query;
using Darkraise.Tests.Data.Saving.Fakes;
using Bank = Darkraise.Data.Testing.Model.Concurrency;

namespace Darkraise.Tests.Data.Saving;

public sealed class RowVersionCounterTests
{
    private const string InsertTally = "INSERT INTO `Tally` (`Id`, `Label`, `Version`) VALUES (?, ?, ?)";
    private const string UpdateTally = "UPDATE `Tally` SET `Label` = ?, `Version` = ? WHERE `Id` = ? AND `Version` = ?";
    private const string DeleteTally = "DELETE FROM `Tally` WHERE `Id` = ? AND `Version` = ?";

    [Fact]
    public async Task Statements()
    {
        var builder = new ModelBuilder();
        builder.Entity<Tally>();
        RuntimeModel model = builder.Build(
            typeof(CounterContext),
            MySqlStoreTypeMapping.For(MySqlGuidFormat.Char36),
            NullabilityReaders.Create()
        );
        Assert.Contains(
            SchemaOperations
                .Create(model, MySqlStoreTypeMapping.For(MySqlGuidFormat.Char36))
                .Select(MySqlSqlDialect.Instance.Generate),
            text =>
                text.StartsWith("CREATE TABLE `Tally` ", StringComparison.Ordinal)
                && text.Contains("`Version` int unsigned NOT NULL DEFAULT 0", StringComparison.Ordinal)
        );

        // An insert writes the property's own value and reads nothing back.
        var source = new ScriptedSource(Affected(1), Affected(1), Affected(1), Affected(1), Affected(1, lastInsertId: 4));
        await using var context = new CounterContext(Scripted.Options<CounterContext>(source, mySql: true));
        var tally = new Tally { Id = 1, Label = "a" };
        context.Add(tally);
        Assert.Equal(1, await context.SaveChangesAsync());
        Assert.Equal(0u, tally.Version);

        // An update writes the original value plus one and checks the original; the tracker takes the new value.
        tally.Label = "b";
        Assert.Equal(1, await context.SaveChangesAsync());
        Assert.Equal(1u, tally.Version);

        // From uint.MaxValue the counter wraps to 0.
        context.Entry(tally).Property(nameof(Tally.Version)).OriginalValue = uint.MaxValue;
        tally.Label = "c";
        Assert.Equal(1, await context.SaveChangesAsync());
        Assert.Equal(0u, tally.Version);

        // A delete checks the version and sets nothing.
        context.Remove(tally);
        Assert.Equal(1, await context.SaveChangesAsync());

        // A generated key is the insert's own answer: the version adds no select.
        var mark = new Mark { Text = "m", Version = 9 };
        context.Add(mark);
        Assert.Equal(1, await context.SaveChangesAsync());
        Assert.Equal((4, 9u), (mark.Id, mark.Version));

        Assert.Equal(
            [
                [InsertTally],
                [UpdateTally],
                [UpdateTally],
                [DeleteTally],
                ["INSERT INTO `Mark` (`Text`, `Version`) VALUES (?, ?)"],
            ],
            source.Sent
        );
        Assert.Equal([(ScalarKind.Int32, (object?)1), (ScalarKind.String, "a"), (ScalarKind.Int64, 0L)], source.Parameters[0]);
        Assert.Equal(
            [(ScalarKind.String, (object?)"b"), (ScalarKind.Int64, 1L), (ScalarKind.Int32, 1), (ScalarKind.Int64, 0L)],
            source.Parameters[1]
        );
        Assert.Equal(
            [
                (ScalarKind.String, (object?)"c"),
                (ScalarKind.Int64, 0L),
                (ScalarKind.Int32, 1),
                (ScalarKind.Int64, (long)uint.MaxValue),
            ],
            source.Parameters[2]
        );
        Assert.Equal([(ScalarKind.Int32, (object?)1), (ScalarKind.Int64, 0L)], source.Parameters[3]);
        Assert.Equal([(ScalarKind.String, (object?)"m"), (ScalarKind.Int64, 9L)], source.Parameters[4]);
    }

    [Fact]
    public async Task Bulk_update_bumps_the_counter()
    {
        var source = new ScriptedSource(Affected(2));
        await using var context = new CounterContext(Scripted.Options<CounterContext>(source, mySql: true));

        Assert.Equal(
            2,
            await context.Set<Tally>().Where(t => t.Label == "a").ExecuteUpdateAsync(s => s.SetProperty(t => t.Label, "b"))
        );

        Assert.Equal(
            "UPDATE `Tally` AS `t0` SET `Label` = ?, `Version` = CASE WHEN `t0`.`Version` = 4294967295 THEN 0 "
                + "ELSE CAST(`t0`.`Version` AS SIGNED) + 1 END WHERE `t0`.`Label` = ?",
            Assert.Single(Assert.Single(source.Sent))
        );
    }

    [Fact]
    public async Task Applied_after_commit()
    {
        var source = new ScriptedSource(
            ScriptStep.Fail(Errors.Server("23505", statementIndex: 1), completedStatements: 1),
            ScriptStep.Ok(),
            Counts(1, 1),
            ScriptStep.Ok()
        );
        await using var context = new CounterContext(Scripted.Options<CounterContext>(source, mySql: true));
        var first = new Tally
        {
            Id = 1,
            Label = "a",
            Version = 7,
        };
        var second = new Tally
        {
            Id = 2,
            Label = "a",
            Version = 3,
        };
        context.Attach(first);
        context.Attach(second);
        first.Label = "b";
        second.Label = "b";

        await Assert.ThrowsAnyAsync<DbUpdateException>(() => context.SaveChangesAsync());

        // The failed save committed nothing, so the tracker keeps the versions it read.
        Assert.Equal(["ROLLBACK"], source.Sent[1]);
        Assert.Equal((7u, 3u), (first.Version, second.Version));
        Assert.Equal((object)7u, context.Entry(first).Property(nameof(Tally.Version)).OriginalValue);
        Assert.Equal(EntityState.Modified, context.Entry(first).State);

        // A replay writes the same values again, and the tracker takes them after the commit.
        Assert.Equal(2, await context.SaveChangesAsync());

        Assert.Equal(source.Sent[0], source.Sent[2]);
        Assert.Equal(["COMMIT"], source.Sent[3]);
        Assert.Equal(source.Parameters[0], source.Parameters[2]);
        Assert.Equal(source.Parameters[1], source.Parameters[3]);
        Assert.Equal(
            [(ScalarKind.String, (object?)"b"), (ScalarKind.Int64, 8L), (ScalarKind.Int32, 1), (ScalarKind.Int64, 7L)],
            source.Parameters[2]
        );
        Assert.Equal((8u, 4u), (first.Version, second.Version));
        Assert.Equal(EntityState.Unchanged, context.Entry(first).State);
    }

    // A fix-up after its row's own insert has no original values: it checks the version the insert wrote and bumps it.
    [Fact]
    public async Task Fix_up_after_an_insert_bumps_the_version_the_insert_wrote()
    {
        var source = new ScriptedSource(Affected(1, lastInsertId: 1), Affected(1, lastInsertId: 2), Affected(1), ScriptStep.Ok());
        await using var context = new Bank.BankContext(Scripted.Options<Bank.BankContext>(source, mySql: true));
        var first = new Bank.Document
        {
            Title = "a",
            Tag = "x",
            Version = 3,
        };
        var second = new Bank.Document
        {
            Title = "b",
            Tag = "y",
            Version = 5,
            Replaces = first,
        };
        first.Replaces = second;
        context.Add(first);
        context.Add(second);

        await context.SaveChangesAsync();

        Assert.Equal(
            "UPDATE `Documents` SET `ReplacesId` = ?, `Version` = ? WHERE `Id` = ? AND `Version` = ? AND `Tag` <=> ?",
            Assert.Single(source.Sent[2])
        );
        Assert.Equal([2, 6L, 1, 5L, "y"], source.Parameters[2].Select(p => p.Value));
        Assert.Equal((6u, 3u), (second.Version, first.Version));
    }

    private static ScriptStep Affected(long rows, long lastInsertId = 0) =>
        ScriptStep.Rows(new StatementResult(rows, LastInsertId: lastInsertId));

    private static ScriptStep Counts(params long[] rows) =>
        ScriptStep.Rows([.. rows.Select(count => new StatementResult(count))]);

    public sealed class Tally
    {
        public int Id { get; set; }

        public string Label { get; set; } = "";

        [Timestamp]
        public uint Version { get; set; }
    }

    public sealed class Mark
    {
        public int Id { get; set; }

        public string Text { get; set; } = "";

        [Timestamp]
        public uint Version { get; set; }
    }

    public sealed class CounterContext(DbContextOptions options) : DbContext(options)
    {
        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            ArgumentNullException.ThrowIfNull(modelBuilder);
            modelBuilder.Entity<Tally>().Property(t => t.Id).ValueGeneratedNever();
            modelBuilder.Entity<Mark>();
        }
    }
}
