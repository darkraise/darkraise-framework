using Darkraise.Data;
using Darkraise.Data.ChangeTracking;
using Darkraise.Data.Metadata;
using Darkraise.Tests.Data.Saving.Fakes;
using Bank = Darkraise.Data.Testing.Model.Concurrency;

namespace Darkraise.Tests.Data.Saving;

public sealed class TokenOrderTests
{
    private const string FixReplaces =
        "UPDATE \"Documents\" SET \"ReplacesId\" = $1 WHERE \"Id\" = $2 AND \"xmin\" = $3::text::xid "
        + "AND \"Tag\" IS NOT DISTINCT FROM $4 RETURNING \"xmin\"::text::bigint";

    private const string DeleteDocument =
        "DELETE FROM \"Documents\" WHERE \"Id\" = $1 AND \"xmin\" = $2::text::xid AND \"Tag\" IS NOT DISTINCT FROM $3";

    [Fact]
    public async Task Delete_cycle_reads_the_fix_up_back()
    {
        var source = new ScriptedSource(
            ScriptStep.Rows(Read(720L), new StatementResult(1)),
            ScriptStep.Rows(new StatementResult(1)),
            ScriptStep.Ok()
        );
        await using var context = Context(source, chainedSaves: false);
        (Bank.Document first, Bank.Document second) = DeleteCycle(context);

        await context.SaveChangesAsync();

        Assert.Equal(["BEGIN", FixReplaces, DeleteDocument], source.Sent[0]);
        Assert.Equal([DeleteDocument], source.Sent[1]);
        Assert.Equal(["COMMIT"], source.Sent[2]);
        // The cycle is broken at the second document: its row is set free first, checked against what it was read with.
        Assert.Equal([null, second.Id, 710L, "b"], Values(source, 0));
        Assert.Equal([first.Id, 700L, "a"], Values(source, 1));
        // Its delete checks the row as the fix-up left it.
        Assert.Equal([second.Id, 720L, "b"], Values(source, 2));
        Assert.Equal(EntityState.Detached, context.Entry(second).State);
    }

    [Fact]
    public async Task Insert_cycle_reads_the_insert_back()
    {
        var source = new ScriptedSource(
            ScriptStep.Rows(Read(1, 800L)),
            ScriptStep.Rows(Read(2, 810L)),
            ScriptStep.Rows(Read(820L)),
            ScriptStep.Ok()
        );
        await using var context = Context(source, chainedSaves: false);
        var first = new Bank.Document { Title = "a", Tag = "x" };
        var second = new Bank.Document
        {
            Title = "b",
            Tag = "y",
            Replaces = first,
        };
        first.Replaces = second;
        context.Add(first);
        context.Add(second);

        await context.SaveChangesAsync();

        string[] sent = [.. source.Sent.SelectMany(batch => batch)];
        Assert.Equal(FixReplaces, sent[^2]);
        Assert.Equal("COMMIT", sent[^1]);
        // The graph inserts the second document first with its key NULL; the fix-up sets that key after the other
        // insert, and checks the row version the second's own insert read back and the Tag it wrote.
        Assert.Equal([2, 1, 800L, "y"], Values(source, source.Parameters.Count - 1));
        Assert.Equal((1, 820u, 2), (second.Id, second.Version, second.ReplacesId));
        Assert.Equal((2, 810u, 1), (first.Id, first.Version, first.ReplacesId));
    }

    [Fact]
    public async Task Two_cycles_chain_three_commands()
    {
        ScriptedSource source = TwoCyclesScript();
        await using var context = Context(source, chainedSaves: false);
        Bank.Document middle = TwoCycles(context);

        await context.SaveChangesAsync();

        // The middle document's row takes three commands: two fix-ups, one per cycle, in whichever order the graph
        // gives, then its delete. Each checks the row version the command before it read back.
        List<(string Sql, object?[] Values)> statements = Statements(source);
        (string Sql, object?[] Values)[] own =
        [
            .. statements.Where(statement => statement.Sql.StartsWith("UPDATE", StringComparison.Ordinal)),
            .. statements.Where(statement =>
                statement.Sql.StartsWith("DELETE", StringComparison.Ordinal) && Equals(statement.Values[0], middle.Id)
            ),
        ];
        Assert.Equal(3, own.Length);
        Assert.All(own[..2], statement => Assert.Equal(middle.Id, statement.Values[1]));
        Assert.Equal([700L, 720L, 730L], own.Select(statement => statement.Values[^2]));
        Assert.Equal(
            ["\"ReplacesId\"", "\"SeeAlsoId\""],
            own[..2].Select(statement => statement.Sql.Split(' ')[3]).Order(StringComparer.Ordinal)
        );
        // The partners' deletes check their original versions.
        Assert.Equal(
            [705L, 706L],
            statements
                .Where(statement =>
                    statement.Sql.StartsWith("DELETE", StringComparison.Ordinal) && !Equals(statement.Values[0], middle.Id)
                )
                .Select(statement => statement.Values[1])
        );
    }

    [Fact]
    public async Task A_foreign_key_token_follows_what_was_written()
    {
        var deleted = new ScriptedSource(
            ScriptStep.Rows(new StatementResult(1), new StatementResult(1), new StatementResult(1)),
            ScriptStep.Ok()
        );
        await using (var context = WardContext(deleted))
        {
            var keeper = new Keeper
            {
                Id = 1,
                Name = "k",
                WardId = 5,
            };
            var ward = new Ward { Id = 5, KeeperId = 1 };
            context.Attach(keeper);
            context.Attach(ward);
            context.Remove(keeper);
            context.Remove(ward);

            await context.SaveChangesAsync();

            Assert.Equal(
                [
                    "BEGIN",
                    "UPDATE \"Keepers\" SET \"WardId\" = $1 WHERE \"Id\" = $2 AND \"WardId\" IS NOT DISTINCT FROM $3",
                    "DELETE FROM \"Wards\" WHERE \"Id\" = $1",
                    "DELETE FROM \"Keepers\" WHERE \"Id\" = $1 AND \"WardId\" IS NOT DISTINCT FROM $2",
                ],
                deleted.Sent[0]
            );
            Assert.Equal([null, 1, 5], Values(deleted, 0));
            Assert.Equal([5], Values(deleted, 1));
            Assert.Equal([1, null], Values(deleted, 2));
        }

        var inserted = new ScriptedSource(
            ScriptStep.Rows(new StatementResult(1), new StatementResult(1), new StatementResult(1)),
            ScriptStep.Ok()
        );
        await using (var context = WardContext(inserted))
        {
            context.Add(
                new Keeper
                {
                    Id = 2,
                    Name = "k",
                    WardId = 6,
                }
            );
            context.Add(new Ward { Id = 6, KeeperId = 2 });

            await context.SaveChangesAsync();

            Assert.Equal(
                "UPDATE \"Keepers\" SET \"WardId\" = $1 WHERE \"Id\" = $2 AND \"WardId\" IS NOT DISTINCT FROM $3",
                inserted.Sent[0][^1]
            );
            Assert.StartsWith("INSERT INTO \"Keepers\"", inserted.Sent[0][1], StringComparison.Ordinal);
            Assert.Contains(null, Values(inserted, 0));
            Assert.DoesNotContain(6, Values(inserted, 0));
            Assert.Equal([6, 2, null], Values(inserted, 2));
        }
    }

    [Fact]
    public async Task A_chain_holds_one_command_per_row()
    {
        ScriptedSource unchained = TwoCyclesScript();
        await using (var context = Context(unchained, chainedSaves: false))
        {
            TwoCycles(context);
            await context.SaveChangesAsync();
        }

        ScriptedSource chained = TwoCyclesScript();
        await using (var context = Context(chained, chainedSaves: true))
        {
            TwoCycles(context);
            await context.SaveChangesAsync();
        }

        Assert.DoesNotContain(chained.Sent.SelectMany(batch => batch), text => text.StartsWith("WITH", StringComparison.Ordinal));
        Assert.Equal(unchained.Sent, chained.Sent);
        Assert.Equal(Statements(unchained).Select(s => s.Values), Statements(chained).Select(s => s.Values));
    }

    [Fact]
    public async Task A_stale_row_still_conflicts()
    {
        var source = new ScriptedSource(ScriptStep.Rows(new StatementResult(0), new StatementResult(1)), ScriptStep.Ok());
        await using var context = Context(source, chainedSaves: false);
        (_, Bank.Document second) = DeleteCycle(context);

        DbUpdateConcurrencyException error = await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() =>
            context.SaveChangesAsync()
        );

        Assert.Same(second, Assert.Single(error.Entries).Entity);
        Assert.StartsWith("The UPDATE of Document affected 0 rows", error.Message, StringComparison.Ordinal);
        Assert.EndsWith(" Concurrency tokens checked: Version, Tag.", error.Message, StringComparison.Ordinal);
        Assert.Equal(EntityState.Deleted, context.Entry(second).State);
        Assert.Equal(710u, second.Version);

        // A later command of the row that conflicts names what it sent, under sensitive data logging.
        var later = new ScriptedSource(
            ScriptStep.Rows(Read(720L), new StatementResult(1)),
            ScriptStep.Rows(new StatementResult(0)),
            ScriptStep.Ok()
        );
        await using var logged = Context(later, chainedSaves: false, sensitiveDataLogging: true);
        (_, Bank.Document shown) = DeleteCycle(logged);

        DbUpdateConcurrencyException revealed = await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() =>
            logged.SaveChangesAsync()
        );

        Assert.Same(shown, Assert.Single(revealed.Entries).Entity);
        Assert.StartsWith("The DELETE of Document affected 0 rows", revealed.Message, StringComparison.Ordinal);
        Assert.EndsWith(
            " Concurrency tokens checked: Version, Tag. Token values sent: Version(720), Tag('b').",
            revealed.Message,
            StringComparison.Ordinal
        );
        Assert.Equal(710u, shown.Version);
    }

    // Two tracked documents replacing each other, both removed: the graph breaks the cycle with a fix-up of the second.
    private static (Bank.Document First, Bank.Document Second) DeleteCycle(DbContext context)
    {
        var first = new Bank.Document
        {
            Id = 1,
            Title = "a",
            Tag = "a",
            Version = 700,
            ReplacesId = 2,
        };
        var second = new Bank.Document
        {
            Id = 2,
            Title = "b",
            Tag = "b",
            Version = 710,
            ReplacesId = 1,
        };
        context.Attach(first);
        context.Attach(second);
        context.Remove(first);
        context.Remove(second);
        return (first, second);
    }

    // A document in two delete cycles, through ReplacesId with one partner and SeeAlsoId with another; all three removed.
    private static Bank.Document TwoCycles(DbContext context)
    {
        var replaced = new Bank.Document
        {
            Id = 1,
            Title = "r",
            Version = 705,
            ReplacesId = 3,
        };
        var seen = new Bank.Document
        {
            Id = 2,
            Title = "s",
            Version = 706,
            SeeAlsoId = 3,
        };
        var middle = new Bank.Document
        {
            Id = 3,
            Title = "m",
            Version = 700,
            ReplacesId = 1,
            SeeAlsoId = 2,
        };
        context.Attach(replaced);
        context.Attach(seen);
        context.Attach(middle);
        context.Remove(replaced);
        context.Remove(seen);
        context.Remove(middle);
        return middle;
    }

    private static ScriptedSource TwoCyclesScript() =>
        new(
            ScriptStep.Rows(Read(720L), new StatementResult(1)),
            ScriptStep.Rows(Read(730L), new StatementResult(1)),
            ScriptStep.Rows(new StatementResult(1)),
            ScriptStep.Ok()
        );

    private static List<(string Sql, object?[] Values)> Statements(ScriptedSource source)
    {
        string[] sent =
        [
            .. source.Sent.SelectMany(batch => batch).Where(text => text is not ("BEGIN" or "COMMIT" or "ROLLBACK")),
        ];
        return [.. sent.Select((sql, i) => (sql, Values(source, i)))];
    }

    private static Bank.BankContext Context(ScriptedSource source, bool chainedSaves, bool sensitiveDataLogging = false) =>
        new(
            new DbContextOptionsBuilder<Bank.BankContext>()
                .UseProvider(new ScriptedProvider(source) { Chained = chainedSaves })
                .EnableSensitiveDataLogging(sensitiveDataLogging)
                .Options
        );

    private static KeeperContext WardContext(ScriptedSource source) =>
        new(new DbContextOptionsBuilder<KeeperContext>().UseProvider(new ScriptedProvider(source)).Options);

    private static object?[] Values(ScriptedSource source, int statement) =>
        [.. source.Parameters[statement].Select(p => p.Value)];

    private static StatementResult Read(params object?[] values) => new(1, [values]);

    public sealed class Keeper
    {
        public int Id { get; set; }

        public string Name { get; set; } = "";

        public int? WardId { get; set; }

        public Ward? Ward { get; set; }
    }

    public sealed class Ward
    {
        public int Id { get; set; }

        public int KeeperId { get; set; }

        public Keeper Keeper { get; set; } = null!;
    }

    // Keeper.WardId is the cycle's only optional foreign key, and a concurrency token.
    public sealed class KeeperContext(DbContextOptions options) : DbContext(options)
    {
        public DbSet<Keeper> Keepers => Set<Keeper>();

        public DbSet<Ward> Wards => Set<Ward>();

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<Keeper>(keeper =>
            {
                keeper.Property(k => k.Id).ValueGeneratedNever();
                keeper.Property(k => k.WardId).IsConcurrencyToken();
                keeper.HasOne(k => k.Ward).WithMany().HasForeignKey(k => k.WardId).OnDelete(DeleteBehavior.ClientSetNull);
            });
            modelBuilder.Entity<Ward>(ward =>
            {
                ward.Property(w => w.Id).ValueGeneratedNever();
                ward.HasOne(w => w.Keeper).WithMany().HasForeignKey(w => w.KeeperId);
            });
        }
    }
}
