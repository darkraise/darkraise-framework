#if DATA_DRIVER_POSTGRES
using System.Data;
using Darkraise.Data.ChangeTracking;
using Darkraise.Data.Testing.Behaviour.Orm;

namespace Darkraise.Data.Testing.Behaviour.Postgres;

public sealed class LevelProbe
{
    public int Id { get; set; }

    // Null until the save reads the column's default (the transaction's isolation level) back.
    public string Level { get; set; } = null!;
}

public sealed class TransactionContext(DbContextOptions<TransactionContext> options) : DbContext(options)
{
    public DbSet<LevelProbe> LevelProbe => Set<LevelProbe>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        modelBuilder.Entity<LevelProbe>(probe =>
            probe.Property(p => p.Level).HasDefaultValueSql("current_setting('transaction_isolation')")
        );
    }
}

// User transactions of DbContext against the server; the driver's own transaction rows are in Transactions.
public static class ContextTransactions
{
    public static async Task Isolation_level_and_outcomes(DatabaseServer server, CancellationToken cancellation)
    {
        await using SchemaScope scope = await SchemaScope.CreateAsync(server, cancellation).ConfigureAwait(false);
        await scope
            .ExecuteAsync(
                $"CREATE TABLE {scope.Schema}.\"LevelProbe\" (\"Id\" serial PRIMARY KEY, "
                    + "\"Level\" text NOT NULL DEFAULT current_setting('transaction_isolation'))",
                cancellation
            )
            .ConfigureAwait(false);
        await using var context = new TransactionContext(scope.Options<TransactionContext>());

        LevelProbe serializable = await ProbeAsync(context, IsolationLevel.Serializable, Outcome.Commit, cancellation)
            .ConfigureAwait(false);
        Check.Equal("serializable", serializable.Level, "the level read back inside a Serializable transaction");
        LevelProbe repeatable = await ProbeAsync(context, IsolationLevel.RepeatableRead, Outcome.Commit, cancellation)
            .ConfigureAwait(false);
        Check.Equal("repeatable read", repeatable.Level, "the level read back inside a RepeatableRead transaction");
        LevelProbe rolledBack = await ProbeAsync(context, IsolationLevel.ReadCommitted, Outcome.Rollback, cancellation)
            .ConfigureAwait(false);
        LevelProbe disposed = await ProbeAsync(context, IsolationLevel.ReadCommitted, Outcome.Dispose, cancellation)
            .ConfigureAwait(false);

        await using (var other = new TransactionContext(scope.Options<TransactionContext>()))
        {
            Check.True(
                await FoundAsync(other, serializable, cancellation).ConfigureAwait(false),
                "a committed save is on the server"
            );
            Check.True(
                await FoundAsync(other, repeatable, cancellation).ConfigureAwait(false),
                "a committed save is on the server"
            );
            Check.True(
                !await FoundAsync(other, rolledBack, cancellation).ConfigureAwait(false),
                "a rolled-back save is not on the server"
            );
            Check.True(
                !await FoundAsync(other, disposed, cancellation).ConfigureAwait(false),
                "a save in a transaction disposed without a commit is not on the server"
            );
        }

        IDbContextTransaction open = await context.Database.BeginTransactionAsync(cancellation).ConfigureAwait(false);
        await using (open.ConfigureAwait(false))
        {
            await Check
                .ThrowsAsync<InvalidOperationException>(
                    () => context.Database.BeginTransactionAsync(cancellation),
                    "a second begin while a transaction is open"
                )
                .ConfigureAwait(false);
            Check.True(ReferenceEquals(open, context.Database.CurrentTransaction), "the first transaction stays current");
        }
    }

    public static async Task Failed_save_in_transaction_rolls_back_to_savepoint(
        DatabaseServer server,
        CancellationToken cancellation
    )
    {
        await using SchemaScope scope = await SchemaScope.CreateAsync(server, cancellation).ConfigureAwait(false);
        await scope
            .ExecuteAsync(
                $"CREATE TABLE {scope.Schema}.\"Coded\" (\"Id\" int PRIMARY KEY, \"Code\" text NOT NULL UNIQUE)",
                cancellation
            )
            .ConfigureAwait(false);
        await scope.ExecuteAsync("INSERT INTO \"Coded\" VALUES (1, 'taken')", cancellation).ConfigureAwait(false);
        await using var context = new SavingContext(scope.Options<SavingContext>());

        IDbContextTransaction transaction = await context.Database.BeginTransactionAsync(cancellation).ConfigureAwait(false);
        await using (transaction.ConfigureAwait(false))
        {
            var inserted = new Coded { Id = 10, Code = "p" };
            var missing = new Coded { Id = 99, Code = "z" };
            context.Coded.Add(inserted);
            context.Coded.Attach(missing);
            missing.Code = "zz";
            await Check
                .ThrowsAsync<DbUpdateConcurrencyException>(
                    () => context.SaveChangesAsync(cancellation),
                    "an insert plus a zero-row update"
                )
                .ConfigureAwait(false);
            context.Entry(inserted).State = EntityState.Detached;
            context.Entry(missing).State = EntityState.Detached;

            var clash = new Coded { Id = 11, Code = "taken" };
            context.Coded.Add(clash);
            DbUpdateException violation = await Check
                .ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync(cancellation), "a unique violation")
                .ConfigureAwait(false);
            Check.True(violation is not DbUpdateConcurrencyException, "a unique violation is not a concurrency failure");
            context.Entry(clash).State = EntityState.Detached;

            context.Coded.AddRange(new Coded { Id = 12, Code = "q" }, new Coded { Id = 13, Code = "r" });
            Check.Equal(2, await context.SaveChangesAsync(cancellation).ConfigureAwait(false), "the further save");
            await transaction.CommitAsync(cancellation).ConfigureAwait(false);
        }

        string rows = await SavingFailures
            .ScalarAsync(
                scope,
                "SELECT string_agg(\"Id\" || ':' || \"Code\", ',' ORDER BY \"Id\") FROM \"Coded\"",
                r => r.GetString(0),
                cancellation
            )
            .ConfigureAwait(false);
        Check.Equal("1:taken,12:q,13:r", rows, "the server holds the further save's rows once each");
    }

    private enum Outcome
    {
        Commit,
        Rollback,
        Dispose,
    }

    private static async Task<LevelProbe> ProbeAsync(
        TransactionContext context,
        IsolationLevel level,
        Outcome outcome,
        CancellationToken cancellation
    )
    {
        var probe = new LevelProbe();
        IDbContextTransaction transaction = await context
            .Database.BeginTransactionAsync(level, cancellation)
            .ConfigureAwait(false);
        await using (transaction.ConfigureAwait(false))
        {
            context.LevelProbe.Add(probe);
            await context.SaveChangesAsync(cancellation).ConfigureAwait(false);
            Check.True(probe.Id > 0, $"the key is read back inside a {level} transaction");
            if (outcome == Outcome.Commit)
                await transaction.CommitAsync(cancellation).ConfigureAwait(false);
            else if (outcome == Outcome.Rollback)
                await transaction.RollbackAsync(cancellation).ConfigureAwait(false);
        }
        Check.True(context.Database.CurrentTransaction is null, $"no transaction is open after the {outcome} probe");
        return probe;
    }

    private static async Task<bool> FoundAsync(TransactionContext other, LevelProbe probe, CancellationToken cancellation) =>
        await other.LevelProbe.FindAsync([probe.Id], cancellation).ConfigureAwait(false) is not null;
}
#endif
