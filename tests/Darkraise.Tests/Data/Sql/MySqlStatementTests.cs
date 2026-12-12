using Darkraise.Data;
using Darkraise.Data.ChangeTracking;
using Darkraise.Data.Drivers.MySql;
using Darkraise.Data.Query;

namespace Darkraise.Tests.Data.Sql;

public sealed class MySqlStatementTests
{
    [Fact]
    public void Select_insert_update_delete_texts()
    {
        using var context = new MySqlPeopleContext(MySqlOffline.Options<MySqlPeopleContext>());
        string name = "Ann";
        int age = 30;

        (string sql, IReadOnlyList<object?> values) = Statement(
            context,
            context.People.Where(p => p.Name == name && p.Age > age)
        );
        Assert.Equal(
            "SELECT `t0`.`Id`, `t0`.`Age`, `t0`.`Name` FROM `People` AS `t0` WHERE `t0`.`Name` = ? AND `t0`.`Age` > ?",
            sql
        );
        Assert.Equal(["Ann", 30], values);

        (string twice, IReadOnlyList<object?> both) = Statement(context, context.People.Where(p => p.Age > age && p.Age != age));
        Assert.EndsWith("WHERE `t0`.`Age` > ? AND `t0`.`Age` <> ?", twice, StringComparison.Ordinal);
        Assert.Equal([30, 30], both);

        context.People.Add(new MySqlPerson { Name = "Bob", Age = 41 });
        SaveCommand insert = Assert.Single(Commands(context));
        Assert.Equal("INSERT INTO `People` (`Age`, `Name`) VALUES (?, ?)", insert.Sql);
        Assert.DoesNotContain("RETURNING", insert.Sql, StringComparison.Ordinal);

        using var changes = new MySqlPeopleContext(MySqlOffline.Options<MySqlPeopleContext>());
        var renamed = new MySqlPerson
        {
            Id = 7,
            Name = "Cy",
            Age = 50,
        };
        changes.People.Attach(renamed);
        renamed.Name = "Cyd";
        SaveCommand update = Assert.Single(Commands(changes));
        Assert.Equal("UPDATE `People` SET `Name` = ? WHERE `Id` = ?", update.Sql);

        changes.Entry(renamed).State = EntityState.Deleted;
        SaveCommand delete = Assert.Single(Commands(changes));
        Assert.Equal("DELETE FROM `People` WHERE `Id` = ?", delete.Sql);
    }

    [Fact]
    public void Use_affected_rows_is_refused()
    {
        ArgumentException fromString = Assert.Throws<ArgumentException>(() =>
            new DbContextOptionsBuilder<MySqlPeopleContext>().UseMySql(
                "Server=offline.invalid;Database=affected" + Guid.NewGuid().ToString("N") + ";User ID=u;Use Affected Rows=true"
            )
        );
        Assert.Contains("Use Affected Rows", fromString.Message, StringComparison.Ordinal);

        var source = new MySqlSource(
            new MySqlSourceOptions
            {
                Server = "offline.invalid",
                Database = "offline",
                UserId = "u",
                UseAffectedRows = true,
            }
        );
        ArgumentException fromSource = Assert.Throws<ArgumentException>(() =>
            new DbContextOptionsBuilder<MySqlPeopleContext>().UseMySql(source)
        );
        Assert.Contains("Use Affected Rows", fromSource.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Sources_are_shared_and_not_disposed()
    {
        string text = "Server=offline.invalid;Database=shared" + Guid.NewGuid().ToString("N") + ";User ID=u";
        DbContextOptions<MySqlPeopleContext> first = new DbContextOptionsBuilder<MySqlPeopleContext>().UseMySql(text).Options;
        DbContextOptions<MySqlPeopleContext> second = new DbContextOptionsBuilder<MySqlPeopleContext>().UseMySql(text).Options;
        Assert.Same(first.Provider!.Source, second.Provider!.Source);
        Assert.IsType<MySqlSource>(first.Provider.Source);

        DbContextOptions<MySqlGuidContext> char36 = MySqlOffline.Options<MySqlGuidContext>();
        DbContextOptions<MySqlGuidContext> binary16 = MySqlOffline.Options<MySqlGuidContext>(MySqlGuidFormat.Binary16);
        Assert.NotEqual(char36.Provider!.ModelKey, binary16.Provider!.ModelKey);
        Assert.Equal(char36.Provider.ModelKey, MySqlOffline.Options<MySqlGuidContext>().Provider!.ModelKey);
        using (var a = new MySqlGuidContext(char36))
        using (var b = new MySqlGuidContext(binary16))
        using (var c = new MySqlGuidContext(MySqlOffline.Options<MySqlGuidContext>()))
        {
            Assert.NotSame(a.GetModel(), b.GetModel());
            Assert.Same(a.GetModel(), c.GetModel());
        }

        await using var own = new MySqlSource("Server=offline.invalid;Database=own;User ID=u");
        var context = new MySqlPeopleContext(new DbContextOptionsBuilder<MySqlPeopleContext>().UseMySql(own).Options);
        _ = context.GetModel();
        await context.DisposeAsync();
        // A disposed source throws ObjectDisposedException first; a live one goes on to see the cancelled token.
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await own.OpenConnectionAsync(cancelled.Token));
    }

    private static (string Sql, IReadOnlyList<object?> Values) Statement(DbContext context, IQueryable query) =>
        Assert.Single(context.QueryProvider.StatementsForTest(query.Expression, TerminalOperator.ToList));

    private static List<SaveCommand> Commands(DbContext context)
    {
        StateManager manager = context.StateManager;
        manager.DetectChanges();
        IReadOnlyList<InternalEntry> pending = manager.Pending();
        manager.PrepareAddedKeys();
        return SaveCommandBuilder.Build(context, pending);
    }
}

public sealed class MySqlPerson
{
    public int Id { get; set; }

    public string Name { get; set; } = "";

    public int Age { get; set; }
}

public sealed class MySqlPeopleContext(DbContextOptions options) : DbContext(options)
{
    public DbSet<MySqlPerson> People => Set<MySqlPerson>();
}

// A context type of its own, so the model cache entries these tests compare are theirs alone.
public sealed class MySqlGuidContext(DbContextOptions options) : DbContext(options)
{
    public DbSet<MySqlPerson> People => Set<MySqlPerson>();
}
