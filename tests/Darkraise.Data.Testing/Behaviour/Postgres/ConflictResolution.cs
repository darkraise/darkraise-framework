#if DATA_DRIVER_POSTGRES
using Darkraise.Data.ChangeTracking;
using Darkraise.Data.Testing.Query;
using Bank = Darkraise.Data.Testing.Model.Concurrency;

namespace Darkraise.Data.Testing.Behaviour.Postgres;

// Resolving a concurrency conflict over the bank model's seeded rows (BankOracle): the row's values read by key, a
// reload, and the three resolutions (client wins, database wins, merge) on an account, whose token the application
// increments, and on a document, whose token is the row version. A conflict names one entry, the first command that
// affected no row, so a save of several stale entities is resolved one conflict at a time.
public static class ConflictResolution
{
    public static async Task Database_values_and_reload(DatabaseServer server, CancellationToken cancellation)
    {
        await using BankOracle oracle = await BankOracle.CreateAsync(server, cancellation).ConfigureAwait(false);
        await using Bank.BankContext first = oracle.Bank();
        Bank.Branch north = await FindAsync(first.Branches, 1, cancellation).ConfigureAwait(false);
        Bank.Branch south = await FindAsync(first.Branches, 2, cancellation).ConfigureAwait(false);
        Bank.Account ann = await FindAsync(first.Accounts, 1, cancellation).ConfigureAwait(false);
        Bank.Account bob = await FindAsync(first.Accounts, 2, cancellation).ConfigureAwait(false);
        Bank.Account cid = await FindAsync(first.Accounts, 3, cancellation).ConfigureAwait(false);
        Bank.Account dee = await FindAsync(first.Accounts, 4, cancellation).ConfigureAwait(false);
        Bank.Account eve = await FindAsync(first.Accounts, 5, cancellation).ConfigureAwait(false);
        Check.True(
            ReferenceEquals(bob.Branch, north) && north.Accounts.Contains(bob) && !south.Accounts.Contains(bob),
            "the second account starts in the first branch"
        );

        await using (Bank.BankContext second = oracle.Bank())
        {
            Bank.Account changed = await FindAsync(second.Accounts, 1, cancellation).ConfigureAwait(false);
            changed.Balance = 150m;
            changed.Note = "second";
            changed.Version++;
            Bank.Account moved = await FindAsync(second.Accounts, 2, cancellation).ConfigureAwait(false);
            moved.BranchId = 2;
            moved.Version++;
            second.Accounts.Remove(await FindAsync(second.Accounts, 5, cancellation).ConfigureAwait(false));
            await second.SaveChangesAsync(cancellation).ConfigureAwait(false);
        }

        ann.Balance = 90m;
        EntityEntry<Bank.Account> entry = first.Entry(ann);
        PropertyValues database = await DatabaseValuesAsync(entry, cancellation).ConfigureAwait(false);
        Check.Equal(
            (150m, "second", 1),
            (
                database.GetValue<decimal>(nameof(Bank.Account.Balance)),
                database.GetValue<string?>(nameof(Bank.Account.Note)),
                database.GetValue<int>(nameof(Bank.Account.Version))
            ),
            "the database values are the other context's committed change"
        );
        Check.True(
            database.Properties.Contains("Region") && database["Region"] is null,
            "the database values hold the shadow property"
        );
        Check.Equal((90m, "vip", 0), (ann.Balance, ann.Note, ann.Version), "reading the database values leaves the entity");
        Check.Equal(
            (100m, 0),
            (
                entry.OriginalValues.GetValue<decimal>(nameof(Bank.Account.Balance)),
                entry.OriginalValues.GetValue<int>(nameof(Bank.Account.Version))
            ),
            "reading the database values leaves the original values"
        );
        Check.Equal(EntityState.Modified, entry.State, "reading the database values leaves the state");
        database[nameof(Bank.Account.Balance)] = 1m;
        Check.Equal(90m, ann.Balance, "the database values are detached from the entry");

        Check.True(
            await first.Entry(eve).GetDatabaseValuesAsync(cancellation).ConfigureAwait(false) is null,
            "the database values of a deleted row are null"
        );
        Check.Equal(EntityState.Unchanged, first.Entry(eve).State, "a null answer leaves the entry tracked");

        await using (
            IDbContextTransaction transaction = await first.Database.BeginTransactionAsync(cancellation).ConfigureAwait(false)
        )
        {
            Check.Equal(
                1,
                await first
                    .Database.ExecuteSqlRawAsync("UPDATE \"Accounts\" SET \"Balance\" = 81 WHERE \"Id\" = 4", cancellation)
                    .ConfigureAwait(false),
                "the transaction's own update writes one row"
            );
            PropertyValues uncommitted = await DatabaseValuesAsync(first.Entry(dee), cancellation).ConfigureAwait(false);
            Check.Equal(
                81m,
                uncommitted.GetValue<decimal>(nameof(Bank.Account.Balance)),
                "inside a user transaction the database values are that transaction's uncommitted row"
            );
            Check.Equal(
                75m,
                (await oracle.ReadAccountsAsync(cancellation).ConfigureAwait(false)).Single(a => a.Id == 4).Balance,
                "another session does not see the uncommitted update"
            );
            Check.Equal(75m, dee.Balance, "the entity keeps its value");
            await transaction.RollbackAsync(cancellation).ConfigureAwait(false);
        }
        Check.Equal(
            75m,
            (await DatabaseValuesAsync(first.Entry(dee), cancellation).ConfigureAwait(false)).GetValue<decimal>(
                nameof(Bank.Account.Balance)
            ),
            "after the rollback the database values are the committed row"
        );

        await entry.ReloadAsync(cancellation).ConfigureAwait(false);
        Check.Equal((150m, "second", 1), (ann.Balance, ann.Note, ann.Version), "a reloaded modified account holds the row");
        Check.Equal(
            (150m, "second", 1),
            (
                entry.OriginalValues.GetValue<decimal>(nameof(Bank.Account.Balance)),
                entry.OriginalValues.GetValue<string?>(nameof(Bank.Account.Note)),
                entry.OriginalValues.GetValue<int>(nameof(Bank.Account.Version))
            ),
            "a reloaded account's original values are the row's"
        );
        Check.Equal(EntityState.Unchanged, entry.State, "a reloaded modified account is Unchanged");

        await first.Entry(bob).ReloadAsync(cancellation).ConfigureAwait(false);
        Check.Equal((2, 1), (bob.BranchId, bob.Version), "a reload reads the foreign key another context changed");
        Check.True(ReferenceEquals(bob.Branch, south), "a reload re-points the reference to the new principal");
        Check.True(
            !north.Accounts.Contains(bob) && south.Accounts.Contains(bob),
            "a reload moves the account between the branches' collections"
        );
        Check.True(north.Accounts.Contains(ann), "the accounts that did not move stay in their branch's collection");

        first.Accounts.Remove(cid);
        Check.Equal(EntityState.Deleted, first.Entry(cid).State, "the removed account is Deleted");
        await first.Entry(cid).ReloadAsync(cancellation).ConfigureAwait(false);
        Check.Equal(EntityState.Unchanged, first.Entry(cid).State, "a reloaded removed account whose row exists is Unchanged");
        Check.Equal((0m, "dormant"), (cid.Balance, cid.Note), "the reloaded removed account holds the row");

        await first.Entry(eve).ReloadAsync(cancellation).ConfigureAwait(false);
        Check.Equal(EntityState.Detached, first.Entry(eve).State, "a reloaded account whose row is gone is Detached");

        var west = new Bank.Branch { Id = 9, Name = "West" };
        first.Branches.Add(west);
        await first.Entry(west).ReloadAsync(cancellation).ConfigureAwait(false);
        Check.Equal(EntityState.Added, first.Entry(west).State, "a reloaded Added branch with no row stays Added");
        Check.Equal("West", west.Name, "the Added branch keeps its values");
        first.Entry(west).State = EntityState.Detached;

        Check.Equal(
            0,
            await first.SaveChangesAsync(cancellation).ConfigureAwait(false),
            "after the reloads a save writes nothing"
        );
        List<Bank.Account> rows = await oracle.ReadAccountsAsync(cancellation).ConfigureAwait(false);
        BankOracle.SameRows(
            [(1, 150m), (2, 250.5m), (3, 0m), (4, 75m)],
            rows.Select(a => (a.Id, a.Balance)),
            "the rows after the reloads and the rolled back transaction"
        );
    }

    private static async Task<PropertyValues> DatabaseValuesAsync(EntityEntry entry, CancellationToken cancellation) =>
        await entry.GetDatabaseValuesAsync(cancellation).ConfigureAwait(false)
        ?? throw new BehaviourFailedException($"{entry.Entity.GetType().Name} has no row");

    private static async Task<TEntity> FindAsync<TEntity>(DbSet<TEntity> set, int id, CancellationToken cancellation)
        where TEntity : class =>
        await set.FindAsync([id], cancellation).ConfigureAwait(false)
        ?? throw new BehaviourFailedException($"{typeof(TEntity).Name} {id} is not found");
}
#endif
