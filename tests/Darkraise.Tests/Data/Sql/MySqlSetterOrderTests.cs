using System.ComponentModel.DataAnnotations;
using Darkraise.Data;
using Darkraise.Data.Drivers;
using Darkraise.Data.Providers.Postgres;
using Darkraise.Data.Sql;
using Darkraise.Tests.Data.Saving.Fakes;

namespace Darkraise.Tests.Data.Sql;

public sealed class MySqlSetterOrderTests
{
    [Fact]
    public async Task Orders_and_refusals()
    {
        int x = 7;
        int y = 100;
        var source = new ScriptedSource(Affected(1), Affected(1), Affected(1));
        await using (var context = new SetterContext(Scripted.Options<SetterContext>(source, mySql: true)))
        {
            await context
                .Cells.Where(c => c.Id > 0)
                .ExecuteUpdateAsync(s => s.SetProperty(c => c.B, c => c.C + x).SetProperty(c => c.A, c => c.B + y));
            await context
                .Cells.Where(c => c.Id > 0)
                .ExecuteUpdateAsync(s =>
                    s.SetProperty(c => c.C, x).SetProperty(c => c.B, c => c.C).SetProperty(c => c.A, c => c.B)
                );
            await context
                .Cells.Where(c => c.Id > 0)
                .ExecuteUpdateAsync(s =>
                    s.SetProperty(c => c.A, c => c.A + 1).SetProperty(c => c.B, c => c.B * 2).SetProperty(c => c.C, y)
                );
        }

        Assert.Equal(
            [
                "UPDATE `Cells` AS `t0` SET `A` = `t0`.`B` + ?, `B` = `t0`.`C` + ? WHERE `t0`.`Id` > ?",
                "UPDATE `Cells` AS `t0` SET `A` = `t0`.`B`, `B` = `t0`.`C`, `C` = ? WHERE `t0`.`Id` > ?",
                "UPDATE `Cells` AS `t0` SET `A` = `t0`.`A` + ?, `B` = `t0`.`B` * ?, `C` = ? WHERE `t0`.`Id` > ?",
            ],
            source.Sent.Select(Assert.Single)
        );
        Assert.Equal([(ScalarKind.Int32, (object?)100), (ScalarKind.Int32, 7), (ScalarKind.Int32, 0)], source.Parameters[0]);

        await using var offline = new SetterContext(MySqlOffline.Options<SetterContext>());
        for (int run = 0; run < 2; run++)
        {
            NotSupportedException swap = await Assert.ThrowsAsync<NotSupportedException>(() =>
                offline
                    .Cells.Where(c => c.Id > 0)
                    .ExecuteUpdateAsync(s => s.SetProperty(c => c.A, c => c.B).SetProperty(c => c.B, c => c.A))
            );
            Names(swap, "SetterCell.A", "SetterCell.B");
        }

        NotSupportedException rotation = await Assert.ThrowsAsync<NotSupportedException>(() =>
            offline.Cells.ExecuteUpdateAsync(s =>
                s.SetProperty(c => c.A, c => c.B).SetProperty(c => c.B, c => c.C).SetProperty(c => c.C, c => c.A)
            )
        );
        Assert.Contains("MySQL", rotation.Message, StringComparison.Ordinal);
        Assert.Equal(2, new[] { "SetterCell.A", "SetterCell.B", "SetterCell.C" }.Count(rotation.Message.Contains));

        NotSupportedException keyed = await Assert.ThrowsAsync<NotSupportedException>(() =>
            offline
                .Cells.OrderBy(c => c.Id)
                .Take(2)
                .ExecuteUpdateAsync(s => s.SetProperty(c => c.A, c => c.A + 1).SetProperty(c => c.B, c => c.A))
        );
        Names(keyed, "SetterCell.B", "SetterCell.A");
        Assert.Contains("two statements", keyed.Message, StringComparison.Ordinal);

        NotSupportedException version = await Assert.ThrowsAsync<NotSupportedException>(() =>
            offline.Counts.OrderBy(c => c.Id).Take(2).ExecuteUpdateAsync(s => s.SetProperty(c => c.A, c => c.Version > 5 ? 1 : 0))
        );
        Names(version, "SetterCount.A", "SetterCount.Version");
        Assert.Contains("tracked entities or raw SQL", version.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("two statements", version.Message, StringComparison.Ordinal);

        InvalidOperationException written = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            offline.Counts.ExecuteUpdateAsync(s => s.SetProperty(c => c.Version, 3u))
        );
        Assert.Equal("SetterCount.Version is the row version, which every update bumps.", written.Message);

        var bumped = new ScriptedSource(Affected(1));
        await using (var context = new SetterContext(Scripted.Options<SetterContext>(bumped, mySql: true)))
        {
            await context
                .Counts.Where(c => c.Id > 0)
                .ExecuteUpdateAsync(s => s.SetProperty(c => c.A, c => c.Version > 5 ? 1 : 0));
        }
        Assert.Equal(
            "UPDATE `Counts` AS `t0` SET `A` = CASE WHEN `t0`.`Version` > ? THEN ? ELSE ? END, `Version` = CASE WHEN "
                + "`t0`.`Version` = 4294967295 THEN 0 ELSE CAST(`t0`.`Version` AS SIGNED) + 1 END WHERE `t0`.`Id` > ?",
            Assert.Single(Assert.Single(bumped.Sent))
        );

        SqlColumnRef a = new("t0", "A", ScalarKind.Int32, "int", false);
        SqlColumnRef b = new("t0", "B", ScalarKind.Int32, "int", false);
        SqlSetter[] crossing =
        [
            new(new SqlColumn("A", "integer", ScalarKind.Int32), b, "SetterCell.A"),
            new(new SqlColumn("B", "integer", ScalarKind.Int32), a, "SetterCell.B"),
        ];
        var update = new UpdateExpression(new SqlTable(null, "Cells"), "t0", crossing);
        Assert.Same(crossing, PostgresSqlDialect.Instance.OrderSetters(update, keyed: false));
        Assert.Same(crossing, PostgresSqlDialect.Instance.OrderSetters(update, keyed: true));
    }

    [Fact]
    public async Task Keyed_texts()
    {
        var source = new ScriptedSource(Affected(2), Affected(1), Affected(2), Affected(1));
        await using (var context = new SetterContext(Scripted.Options<SetterContext>(source, mySql: true)))
        {
            await context.Cells.OrderBy(c => c.Id).Take(2).ExecuteUpdateAsync(s => s.SetProperty(c => c.A, c => c.A + 1));
            await context
                .Cells.Where(c => c.Group!.Bonus > 0)
                .ExecuteUpdateAsync(s => s.SetProperty(c => c.A, c => c.A + 1).SetProperty(c => c.B, c => c.Group!.Bonus));
            await context.Cells.OrderBy(c => c.Id).Take(2).ExecuteDeleteAsync();
            await context.Counts.OrderBy(c => c.Id).Take(1).ExecuteUpdateAsync(s => s.SetProperty(c => c.A, c => c.A + 1));
        }

        Assert.Equal(
            [
                "UPDATE `Cells` AS `u` INNER JOIN (SELECT `t0`.`Id` AS `k0` FROM `Cells` AS `t0` ORDER BY `t0`.`Id` LIMIT ?) "
                    + "AS `s` ON `u`.`Id` = `s`.`k0` SET `u`.`A` = `u`.`A` + ?",
                "UPDATE `Cells` AS `u` INNER JOIN (SELECT `t0`.`Id` AS `k0`, `t1`.`Bonus` AS `v0` FROM `Cells` AS `t0` "
                    + "INNER JOIN `Groups` AS `t1` ON `t0`.`GroupId` = `t1`.`Id` WHERE `t1`.`Bonus` > ?) AS `s` "
                    + "ON `u`.`Id` = `s`.`k0` SET `u`.`A` = `u`.`A` + ?, `u`.`B` = `s`.`v0`",
                "DELETE `u` FROM `Cells` AS `u` INNER JOIN (SELECT `t0`.`Id` AS `k0` FROM `Cells` AS `t0` ORDER BY `t0`.`Id` "
                    + "LIMIT ?) AS `s` ON `u`.`Id` = `s`.`k0`",
                "UPDATE `Counts` AS `u` INNER JOIN (SELECT `t0`.`Id` AS `k0` FROM `Counts` AS `t0` ORDER BY `t0`.`Id` "
                    + "LIMIT ?) AS `s` ON `u`.`Id` = `s`.`k0` SET `u`.`A` = `u`.`A` + ?, `u`.`Version` = CASE WHEN "
                    + "`u`.`Version` = 4294967295 THEN 0 ELSE CAST(`u`.`Version` AS SIGNED) + 1 END",
            ],
            source.Sent.Select(Assert.Single)
        );
        Assert.Equal(
            [
                [(ScalarKind.Int64, (object?)2L), (ScalarKind.Int32, 1)],
                [(ScalarKind.Int32, 0), (ScalarKind.Int32, 1)],
                [(ScalarKind.Int64, 2L)],
                [(ScalarKind.Int64, 1L), (ScalarKind.Int32, 1)],
            ],
            source.Parameters
        );
    }

    private static void Names(NotSupportedException refusal, string assigned, string read)
    {
        Assert.Contains(assigned, refusal.Message, StringComparison.Ordinal);
        Assert.Contains(read, refusal.Message, StringComparison.Ordinal);
        Assert.Contains("MySQL", refusal.Message, StringComparison.Ordinal);
    }

    private static ScriptStep Affected(long rows) => ScriptStep.Rows(new StatementResult(rows));

    public sealed class SetterGroup
    {
        public int Id { get; set; }

        public int Bonus { get; set; }
    }

    public sealed class SetterCell
    {
        public int Id { get; set; }

        public int A { get; set; }

        public int B { get; set; }

        public int C { get; set; }

        public int GroupId { get; set; }

        public SetterGroup? Group { get; set; }
    }

    public sealed class SetterCount
    {
        public int Id { get; set; }

        public int A { get; set; }

        [Timestamp]
        public uint Version { get; set; }
    }

    public sealed class SetterContext(DbContextOptions options) : DbContext(options)
    {
        public DbSet<SetterCell> Cells => Set<SetterCell>();

        public DbSet<SetterGroup> Groups => Set<SetterGroup>();

        public DbSet<SetterCount> Counts => Set<SetterCount>();

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            ArgumentNullException.ThrowIfNull(modelBuilder);
            modelBuilder.Entity<SetterCell>().HasOne(c => c.Group).WithMany().HasForeignKey(c => c.GroupId);
        }
    }
}
