#if DATA_DRIVER_MYSQL
using Darkraise.Data.Testing.Behaviour.Orm;

namespace Darkraise.Data.Testing.Behaviour.MySql;

// The row-version counter the save bumps on MySQL (owner decision 4): an int unsigned column the ORM writes, so a
// change made outside the ORM that leaves it alone is not detected.
public static class RowVersions
{
    private const string Table =
        "CREATE TABLE `Ticket` (`Id` int NOT NULL PRIMARY KEY, `Title` longtext NOT NULL, "
        + "`Version` int unsigned NOT NULL DEFAULT 0)";

    // A12: every save of a change and every bulk update moves the counter by one, wrapping to 0; a stale version is a
    // conflict.
    public static async Task Mysql_row_versions_counter_bumps_and_conflicts(DatabaseServer server, CancellationToken cancellation)
    {
        await using var scope = await ServerScope.OpenAsync(server, cancellation).ConfigureAwait(false);
        await scope.ExecuteAsync(Table, cancellation).ConfigureAwait(false);

        await using (var writer = new TicketContext(scope.Options<TicketContext>()))
        {
            var ticket = new Ticket { Id = 1, Title = "a" };
            writer.Ticket.Add(ticket);
            await writer.SaveChangesAsync(cancellation).ConfigureAwait(false);
            Check.Equal((0L, "a"), await StoredAsync(scope, cancellation).ConfigureAwait(false), "the inserted row");

            ticket.Title = "b";
            await writer.SaveChangesAsync(cancellation).ConfigureAwait(false);
            ticket.Title = "c";
            await writer.SaveChangesAsync(cancellation).ConfigureAwait(false);
            Check.Equal((2L, "c"), await StoredAsync(scope, cancellation).ConfigureAwait(false), "after two updates");
            Check.Equal(2u, ticket.Version, "the tracked version after two updates");

            await using var stale = new TicketContext(scope.Options<TicketContext>());
            Ticket other = await FindAsync(stale, cancellation).ConfigureAwait(false);
            ticket.Title = "d";
            await writer.SaveChangesAsync(cancellation).ConfigureAwait(false);
            other.Title = "lost";
            await Check
                .ThrowsAsync<DbUpdateConcurrencyException>(
                    () => stale.SaveChangesAsync(cancellation),
                    "an update checking a version another save moved"
                )
                .ConfigureAwait(false);
            Check.Equal((3L, "d"), await StoredAsync(scope, cancellation).ConfigureAwait(false), "after the conflict");
            Check.Equal(2u, other.Version, "the conflicting entity keeps the version it read");
        }

        await using (var bulk = new TicketContext(scope.Options<TicketContext>()))
        {
            int changed = await bulk
                .Ticket.Where(t => t.Title == "d")
                .ExecuteUpdateAsync(s => s.SetProperty(t => t.Title, "bulk"), cancellation)
                .ConfigureAwait(false);
            Check.Equal(1, changed, "rows the bulk update changed");
            Check.Equal((4L, "bulk"), await StoredAsync(scope, cancellation).ConfigureAwait(false), "after a bulk update");

            await scope.ExecuteAsync("UPDATE `Ticket` SET `Version` = 4294967295", cancellation).ConfigureAwait(false);
            await bulk
                .Ticket.Where(t => t.Id == 1)
                .ExecuteUpdateAsync(s => s.SetProperty(t => t.Title, "wrapped"), cancellation)
                .ConfigureAwait(false);
            Check.Equal(
                (0L, "wrapped"),
                await StoredAsync(scope, cancellation).ConfigureAwait(false),
                "a bulk update at uint.MaxValue"
            );
        }

        await using (var remover = new TicketContext(scope.Options<TicketContext>()))
        {
            remover.Ticket.Remove(new Ticket { Id = 1, Version = 5 });
            await Check
                .ThrowsAsync<DbUpdateConcurrencyException>(
                    () => remover.SaveChangesAsync(cancellation),
                    "a delete checking a version the row does not hold"
                )
                .ConfigureAwait(false);
        }
        await using (var remover = new TicketContext(scope.Options<TicketContext>()))
        {
            remover.Ticket.Remove(await FindAsync(remover, cancellation).ConfigureAwait(false));
            await remover.SaveChangesAsync(cancellation).ConfigureAwait(false);
        }
        IReadOnlyList<object?[]> rows = await scope
            .ReadAsync("SELECT count(*) FROM `Ticket`", cancellation)
            .ConfigureAwait(false);
        Check.Equal(0L, (long)rows[0][0]!, "rows after the delete");
    }

    // A13: a raw update that leaves the counter alone is the documented blind spot.
    public static async Task Mysql_row_versions_raw_update_is_not_detected(DatabaseServer server, CancellationToken cancellation)
    {
        await using var scope = await ServerScope.OpenAsync(server, cancellation).ConfigureAwait(false);
        await scope.ExecuteAsync(Table, cancellation).ConfigureAwait(false);
        await scope.ExecuteAsync("INSERT INTO `Ticket` (`Id`, `Title`) VALUES (1, 'a')", cancellation).ConfigureAwait(false);

        await using var context = new TicketContext(scope.Options<TicketContext>());
        Ticket ticket = await FindAsync(context, cancellation).ConfigureAwait(false);
        await scope.ExecuteAsync("UPDATE `Ticket` SET `Title` = 'raw' WHERE `Id` = 1", cancellation).ConfigureAwait(false);
        ticket.Title = "orm";
        Check.Equal(1, await context.SaveChangesAsync(cancellation).ConfigureAwait(false), "rows the save wrote");

        Check.Equal(
            (1L, "orm"),
            await StoredAsync(scope, cancellation).ConfigureAwait(false),
            "the save overwrote the raw change"
        );
    }

    // A43: inside a transaction at MySQL's default REPEATABLE READ a reload reads the transaction's snapshot, so the
    // documented conflict loop does not converge; begun at READ COMMITTED, the reload sees the other session's row.
    public static async Task Mysql_row_versions_reload_in_repeatable_read(DatabaseServer server, CancellationToken cancellation)
    {
        await using var scope = await ServerScope.OpenAsync(server, cancellation).ConfigureAwait(false);
        await scope.ExecuteAsync(Table, cancellation).ConfigureAwait(false);
        await scope.ExecuteAsync("INSERT INTO `Ticket` (`Id`, `Title`) VALUES (1, 'a')", cancellation).ConfigureAwait(false);

        await using (var context = new TicketContext(scope.Options<TicketContext>()))
        {
            IDbContextTransaction transaction = await context.Database.BeginTransactionAsync(cancellation).ConfigureAwait(false);
            await using (transaction.ConfigureAwait(false))
            {
                Ticket ticket = await FindAsync(context, cancellation).ConfigureAwait(false);
                await ChangeElsewhereAsync(scope, "other", cancellation).ConfigureAwait(false);
                ticket.Title = "mine";
                await Check
                    .ThrowsAsync<DbUpdateConcurrencyException>(
                        () => context.SaveChangesAsync(cancellation),
                        "a save over a row another session moved"
                    )
                    .ConfigureAwait(false);
                await context.Entry(ticket).ReloadAsync(cancellation).ConfigureAwait(false);
                Check.Equal((0u, "a"), (ticket.Version, ticket.Title), "the reload reads the transaction's snapshot");
                ticket.Title = "mine";
                await Check
                    .ThrowsAsync<DbUpdateConcurrencyException>(
                        () => context.SaveChangesAsync(cancellation),
                        "the save after the reload in REPEATABLE READ"
                    )
                    .ConfigureAwait(false);
                await transaction.RollbackAsync(cancellation).ConfigureAwait(false);
            }
        }
        Check.Equal(
            (1L, "other"),
            await StoredAsync(scope, cancellation).ConfigureAwait(false),
            "after the rolled back transaction"
        );

        await using (var context = new TicketContext(scope.Options<TicketContext>()))
        {
            IDbContextTransaction transaction = await context
                .Database.BeginTransactionAsync(System.Data.IsolationLevel.ReadCommitted, cancellation)
                .ConfigureAwait(false);
            await using (transaction.ConfigureAwait(false))
            {
                Ticket ticket = await FindAsync(context, cancellation).ConfigureAwait(false);
                await ChangeElsewhereAsync(scope, "again", cancellation).ConfigureAwait(false);
                ticket.Title = "mine";
                await Check
                    .ThrowsAsync<DbUpdateConcurrencyException>(
                        () => context.SaveChangesAsync(cancellation),
                        "a save over a row another session moved"
                    )
                    .ConfigureAwait(false);
                await context.Entry(ticket).ReloadAsync(cancellation).ConfigureAwait(false);
                Check.Equal((2u, "again"), (ticket.Version, ticket.Title), "the reload in READ COMMITTED sees the other row");
                ticket.Title = "mine";
                Check.Equal(1, await context.SaveChangesAsync(cancellation).ConfigureAwait(false), "the save after the reload");
                await transaction.CommitAsync(cancellation).ConfigureAwait(false);
            }
        }
        Check.Equal(
            (3L, "mine"),
            await StoredAsync(scope, cancellation).ConfigureAwait(false),
            "after the committed transaction"
        );
    }

    // Another session's ORM save of ticket 1, which moves its counter.
    private static async Task ChangeElsewhereAsync(ServerScope scope, string title, CancellationToken cancellation)
    {
        await using var other = new TicketContext(scope.Options<TicketContext>());
        Ticket ticket = await FindAsync(other, cancellation).ConfigureAwait(false);
        ticket.Title = title;
        await other.SaveChangesAsync(cancellation).ConfigureAwait(false);
    }

    private static async Task<(long Version, string Title)> StoredAsync(ServerScope scope, CancellationToken cancellation)
    {
        IReadOnlyList<object?[]> rows = await scope
            .ReadAsync("SELECT `Version`, `Title` FROM `Ticket` WHERE `Id` = 1", cancellation)
            .ConfigureAwait(false);
        Check.Equal(1, rows.Count, "rows with Id 1");
        return ((long)rows[0][0]!, (string)rows[0][1]!);
    }

    private static async Task<Ticket> FindAsync(TicketContext context, CancellationToken cancellation) =>
        await context.Ticket.FindAsync([1], cancellation).ConfigureAwait(false)
        ?? throw new BehaviourFailedException("ticket 1 is not found");

    public sealed class Ticket
    {
        public int Id { get; set; }

        public string Title { get; set; } = "";

        public uint Version { get; set; }
    }

    public sealed class TicketContext(DbContextOptions<TicketContext> options) : DbContext(options)
    {
        public DbSet<Ticket> Ticket => Set<Ticket>();

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            ArgumentNullException.ThrowIfNull(modelBuilder);
            modelBuilder.Entity<Ticket>(ticket =>
            {
                ticket.Property(t => t.Id).ValueGeneratedNever();
                ticket.Property(t => t.Version).IsRowVersion();
            });
        }
    }
}
#endif
