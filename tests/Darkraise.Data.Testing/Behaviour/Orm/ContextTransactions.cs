#if DATA_DRIVER_POSTGRES || DATA_DRIVER_MYSQL || DATA_DRIVER_SQLSERVER
using Darkraise.Data.ChangeTracking;
using static Darkraise.Data.Testing.Behaviour.Orm.SavingFailures;

namespace Darkraise.Data.Testing.Behaviour.Orm;

// User transactions of DbContext against each provider: a save inside one takes its own savepoint.
public static class ContextTransactions
{
    private static string CodedTable(ServerScope scope) =>
        scope.Ddl(
            "CREATE TABLE \"Coded\" (\"Id\" int PRIMARY KEY, \"Code\" text NOT NULL UNIQUE)",
            "CREATE TABLE `Coded` (`Id` int PRIMARY KEY, `Code` varchar(255) NOT NULL UNIQUE)",
            "CREATE TABLE [Coded] ([Id] int PRIMARY KEY, [Code] nvarchar(255) NOT NULL UNIQUE)"
        );

    public static async Task Failed_save_in_transaction_rolls_back_to_savepoint(
        DatabaseServer server,
        CancellationToken cancellation
    )
    {
        await using var scope = await ServerScope.OpenAsync(server, cancellation).ConfigureAwait(false);
        await scope.ExecuteAsync(CodedTable(scope), cancellation).ConfigureAwait(false);
        await scope.ExecuteAsync($"INSERT INTO {Q(scope, "Coded")} VALUES (1, 'taken')", cancellation).ConfigureAwait(false);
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

        Check.Equal(
            "1,12,13",
            await IdsAsync(scope, "Coded", cancellation).ConfigureAwait(false),
            "the server holds the further save's rows once each"
        );
    }

    // A16: a constraint failure undoes only its own save; the save before it and the one after it commit.
    public static async Task Constraint_failure_keeps_transaction(DatabaseServer server, CancellationToken cancellation)
    {
        await using var scope = await ServerScope.OpenAsync(server, cancellation).ConfigureAwait(false);
        await scope.ExecuteAsync(CodedTable(scope), cancellation).ConfigureAwait(false);
        await scope.ExecuteAsync($"INSERT INTO {Q(scope, "Coded")} VALUES (1, 'taken')", cancellation).ConfigureAwait(false);
        await using var context = new SavingContext(scope.Options<SavingContext>());

        IDbContextTransaction transaction = await context.Database.BeginTransactionAsync(cancellation).ConfigureAwait(false);
        await using (transaction.ConfigureAwait(false))
        {
            context.Coded.Add(new Coded { Id = 2, Code = "before" });
            Check.Equal(1, await context.SaveChangesAsync(cancellation).ConfigureAwait(false), "the save before the failure");

            var fine = new Coded { Id = 3, Code = "undone" };
            var clash = new Coded { Id = 4, Code = "taken" };
            context.Coded.AddRange(fine, clash);
            DbUpdateException violation = await Check
                .ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync(cancellation), "a unique violation")
                .ConfigureAwait(false);
            Check.True(
                violation.Entries.Count == 1 && ReferenceEquals(clash, violation.Entries[0].Entity),
                "the failure names the violating insert"
            );
            Check.Equal(
                (EntityState.Added, EntityState.Added),
                (context.Entry(fine).State, context.Entry(clash).State),
                "the failed save's entries stay Added"
            );
            context.Entry(fine).State = EntityState.Detached;
            context.Entry(clash).State = EntityState.Detached;

            context.Coded.Add(new Coded { Id = 5, Code = "after" });
            Check.Equal(1, await context.SaveChangesAsync(cancellation).ConfigureAwait(false), "the save after the failure");
            Check.Equal(
                3,
                await context.Coded.CountAsync(cancellation).ConfigureAwait(false),
                "rows the transaction sees: the seed and the two saves, nothing of the failed one"
            );
            await transaction.CommitAsync(cancellation).ConfigureAwait(false);
        }

        Check.Equal("1,2,5", await IdsAsync(scope, "Coded", cancellation).ConfigureAwait(false), "the committed rows");
    }
}
#endif
