#if DATA_DRIVER_POSTGRES || DATA_DRIVER_MYSQL || DATA_DRIVER_SQLSERVER
using Darkraise.Data.ChangeTracking;
using Darkraise.Data.Testing.Query;
using Bank = Darkraise.Data.Testing.Model.Concurrency;

namespace Darkraise.Data.Testing.Behaviour.Orm;

// Resolving a concurrency conflict over the bank model's seeded rows (BankOracle): the row's values read by key, a
// reload, and the three resolutions (client wins, database wins, merge) on an account, whose token the application
// increments, and on a document, whose token is the row version. A conflict names one entry, the first command that
// affected no row, so a save of several stale entities is resolved one conflict at a time.
public static class ConflictResolution
{
    public static async Task Client_wins(DatabaseServer server, CancellationToken cancellation)
    {
        await using BankOracle oracle = await BankOracle.CreateAsync(server, cancellation).ConfigureAwait(false);

        await using (Bank.BankContext second = oracle.Bank())
        {
            Bank.Account ann = await FindAsync(second.Accounts, 1, cancellation).ConfigureAwait(false);
            Bank.Document charter = await FindAsync(second.Documents, 1, cancellation).ConfigureAwait(false);
            await FirstWritesAsync(oracle, 1, 1, cancellation).ConfigureAwait(false);
            ann.Balance = 90m;
            ann.Note = "second";
            ann.Version++;
            charter.Title = "Charter, second";

            (int written, int conflicts) = await SaveResolvingAsync(
                    second,
                    async stale =>
                    {
                        PropertyValues database = await DatabaseValuesAsync(stale, cancellation).ConfigureAwait(false);
                        stale.OriginalValues.SetValues(database);
                        if (stale.Entity is Bank.Document document)
                        {
                            Check.Equal(
                                database.GetValue<uint>(nameof(Bank.Document.Version)),
                                document.Version,
                                "setting the original row version sets the entity's"
                            );
                        }
                        else
                            ann.Version = database.GetValue<int>(nameof(Bank.Account.Version)) + 1;
                    },
                    cancellation
                )
                .ConfigureAwait(false);
            Check.Equal((2, 2), (written, conflicts), "each stale entry conflicts once, then the save writes both");
            Check.Equal(
                (EntityState.Unchanged, EntityState.Unchanged),
                (second.Entry(ann).State, second.Entry(charter).State),
                "the resolved entries are saved"
            );
            Bank.Account row = (await oracle.ReadAccountsAsync(cancellation).ConfigureAwait(false))[0];
            Check.Equal(
                (90m, "second", 2),
                (row.Balance, row.Note, row.Version),
                "the account's row holds the second context's values"
            );
            Bank.Document saved = (await oracle.ReadDocumentsAsync(cancellation).ConfigureAwait(false))[0];
            Check.Equal(
                ("Charter, second", "a"),
                (saved.Title, saved.Tag),
                "the document's row holds the second context's title and tag"
            );
            Check.Equal(saved.Version, charter.Version, "the resolved document holds the row version its save read back");
        }

        await using (Bank.BankContext second = oracle.Bank())
        {
            Bank.Account bob = await FindAsync(second.Accounts, 2, cancellation).ConfigureAwait(false);
            Bank.Document minutes = await FindAsync(second.Documents, 3, cancellation).ConfigureAwait(false);
            await FirstWritesAsync(oracle, 2, 3, cancellation).ConfigureAwait(false);
            await FirstWritesAsync(oracle, 2, 3, cancellation).ConfigureAwait(false);
            bob.Balance = 5m;
            bob.Note = "second";
            bob.Version++;
            minutes.Title = "Minutes, second";
            uint read = minutes.Version;

            (int written, int conflicts) = await SaveResolvingAsync(
                    second,
                    async stale =>
                    {
                        PropertyValues proposed = stale.CurrentValues.Clone();
                        PropertyValues database = await DatabaseValuesAsync(stale, cancellation).ConfigureAwait(false);
                        stale.OriginalValues.SetValues(database);
                        foreach (string property in proposed.Properties)
                            stale.CurrentValues[property] = proposed[property];
                        if (stale.Entity is Bank.Document document)
                        {
                            Check.True(
                                document.Version != read
                                    && document.Version == database.GetValue<uint>(nameof(Bank.Document.Version)),
                                "assigning every current value does not move the row version the next save checks"
                            );
                        }
                        else
                        {
                            Check.Equal(1, bob.Version, "assigning every current value restores the proposed application token");
                            bob.Version = database.GetValue<int>(nameof(Bank.Account.Version)) + 1;
                        }
                    },
                    cancellation
                )
                .ConfigureAwait(false);
            Check.Equal((2, 2), (written, conflicts), "with the original values set first, each stale entry conflicts once");
            Bank.Account row = (await oracle.ReadAccountsAsync(cancellation).ConfigureAwait(false))[1];
            Check.Equal(
                (5m, "second", 3),
                (row.Balance, row.Note, row.Version),
                "the account's row holds the values the loop assigned"
            );
            Bank.Document saved = (await oracle.ReadDocumentsAsync(cancellation).ConfigureAwait(false))[2];
            Check.Equal(
                ("Minutes, second", "b"),
                (saved.Title, saved.Tag),
                "the document's row holds the title and tag the loop assigned"
            );
        }
    }

    public static async Task Database_wins(DatabaseServer server, CancellationToken cancellation)
    {
        await using BankOracle oracle = await BankOracle.CreateAsync(server, cancellation).ConfigureAwait(false);
        await using Bank.BankContext second = oracle.Bank();
        Bank.Account ann = await FindAsync(second.Accounts, 1, cancellation).ConfigureAwait(false);
        Bank.Document charter = await FindAsync(second.Documents, 1, cancellation).ConfigureAwait(false);
        await FirstWritesAsync(oracle, 1, 1, cancellation).ConfigureAwait(false);
        List<Bank.Account> accounts = await oracle.ReadAccountsAsync(cancellation).ConfigureAwait(false);
        List<Bank.Document> documents = await oracle.ReadDocumentsAsync(cancellation).ConfigureAwait(false);
        ann.Balance = 90m;
        ann.Note = "second";
        ann.Version++;
        charter.Title = "Charter, second";

        (int written, int conflicts) = await SaveResolvingAsync(second, stale => stale.ReloadAsync(cancellation), cancellation)
            .ConfigureAwait(false);
        Check.Equal((0, 2), (written, conflicts), "after a reload of each stale entry the save writes nothing");
        Check.Equal(
            (EntityState.Unchanged, EntityState.Unchanged),
            (second.Entry(ann).State, second.Entry(charter).State),
            "the reloaded entries are Unchanged"
        );
        Check.Equal((150m, "first", 1), (ann.Balance, ann.Note, ann.Version), "the account holds the first context's values");
        Check.Equal(
            ("Charter, first", "first", documents[0].Version),
            (charter.Title, charter.Tag, charter.Version),
            "the document holds the first context's values"
        );
        BankOracle.SameRows(
            accounts.Select(a => (a.Id, a.Balance, a.Note, a.Version)),
            (await oracle.ReadAccountsAsync(cancellation).ConfigureAwait(false)).Select(a =>
                (a.Id, a.Balance, a.Note, a.Version)
            ),
            "the accounts after the database won"
        );
        BankOracle.SameRows(
            documents.Select(d => (d.Id, d.Title, d.Tag, d.Version)),
            (await oracle.ReadDocumentsAsync(cancellation).ConfigureAwait(false)).Select(d => (d.Id, d.Title, d.Tag, d.Version)),
            "the documents after the database won"
        );

        ann.Balance = 91m;
        ann.Version++;
        charter.Title = "Charter, third";
        Check.Equal(
            2,
            await second.SaveChangesAsync(cancellation).ConfigureAwait(false),
            "the reloaded entries save a later change"
        );
    }

    public static async Task Merge(DatabaseServer server, CancellationToken cancellation)
    {
        await using BankOracle oracle = await BankOracle.CreateAsync(server, cancellation).ConfigureAwait(false);
        await using Bank.BankContext second = oracle.Bank();
        Bank.Account ann = await FindAsync(second.Accounts, 1, cancellation).ConfigureAwait(false);
        Bank.Document charter = await FindAsync(second.Documents, 1, cancellation).ConfigureAwait(false);
        await FirstWritesAsync(oracle, 1, 1, cancellation).ConfigureAwait(false);
        ann.Balance = 90m;
        ann.Note = "second";
        ann.Status = Bank.AccountStatus.Frozen;
        ann.Version++;
        charter.Title = "Charter, second";
        charter.Tag = "second";

        (int written, int conflicts) = await SaveResolvingAsync(
                second,
                async stale =>
                {
                    PropertyValues database = await DatabaseValuesAsync(stale, cancellation).ConfigureAwait(false);
                    string kept = stale.Entity is Bank.Document ? nameof(Bank.Document.Tag) : nameof(Bank.Account.Note);
                    stale.CurrentValues[kept] = database[kept];
                    stale.OriginalValues.SetValues(database);
                    if (stale.Entity is Bank.Account)
                        ann.Version = database.GetValue<int>(nameof(Bank.Account.Version)) + 1;
                },
                cancellation
            )
            .ConfigureAwait(false);
        Check.Equal((2, 2), (written, conflicts), "each merged entry conflicts once, then the save writes both");
        Check.Equal(
            ("first", "first"),
            (ann.Note, charter.Tag),
            "the merged entities hold the database's value of the kept property"
        );
        Bank.Account row = (await oracle.ReadAccountsAsync(cancellation).ConfigureAwait(false))[0];
        Check.Equal(
            (90m, "first", Bank.AccountStatus.Frozen, 2),
            (row.Balance, row.Note, row.Status, row.Version),
            "the account's row keeps the database's note and takes the other values"
        );
        Bank.Document saved = (await oracle.ReadDocumentsAsync(cancellation).ConfigureAwait(false))[0];
        Check.Equal(
            ("Charter, second", "first"),
            (saved.Title, saved.Tag),
            "the document's row keeps the database's tag and takes the title"
        );
    }

    // The resolution EF Core documents, with the two edits of the porting guide; its save is the guarded one, because a
    // conflict names one entry at a time.
    public static async Task The_documented_loop(DatabaseServer server, CancellationToken cancellation)
    {
        await using BankOracle oracle = await BankOracle.CreateAsync(server, cancellation).ConfigureAwait(false);
        await using Bank.BankContext context = oracle.Bank();
        Bank.Account ann = await FindAsync(context.Accounts, 1, cancellation).ConfigureAwait(false);
        Bank.Account eve = await FindAsync(context.Accounts, 5, cancellation).ConfigureAwait(false);
        Bank.Document charter = await FindAsync(context.Documents, 1, cancellation).ConfigureAwait(false);
        await FirstWritesAsync(oracle, 1, 1, cancellation).ConfigureAwait(false);
        await using (Bank.BankContext other = oracle.Bank())
        {
            other.Accounts.Remove(await FindAsync(other.Accounts, 5, cancellation).ConfigureAwait(false));
            await other.SaveChangesAsync(cancellation).ConfigureAwait(false);
        }
        ann.Balance = 90m;
        ann.Version++;
        eve.Balance = 11m;
        eve.Version++;
        charter.Title = "Charter, second";

        int conflicts = 0;
        bool saved = false;
        while (!saved)
        {
            try
            {
                await context.SaveChangesAsync(cancellation).ConfigureAwait(false);
                saved = true;
            }
            catch (DbUpdateConcurrencyException conflict)
            {
                Check.True(++conflicts <= 3, "the loop meets at most one conflict per stale entry");
                foreach (EntityEntry entry in conflict.Entries)
                {
                    PropertyValues proposed = entry.CurrentValues;
                    PropertyValues? database = await entry.GetDatabaseValuesAsync(cancellation).ConfigureAwait(false);
                    if (database is null)
                    {
                        entry.State = EntityState.Detached;
                        continue;
                    }
                    foreach (string property in proposed.Properties)
                    {
                        proposed[property] =
                            property == nameof(Bank.Account.Version) && database[property] is int version
                                ? version + 1
                                : proposed[property];
                    }
                    entry.OriginalValues.SetValues(database);
                }
            }
        }

        Check.Equal(3, conflicts, "the two stale entries and the deleted row conflict once each");
        Check.Equal(EntityState.Detached, context.Entry(eve).State, "the entry whose row is deleted is detached");
        Check.Equal(
            (EntityState.Unchanged, EntityState.Unchanged),
            (context.Entry(ann).State, context.Entry(charter).State),
            "the other entries are saved"
        );
        List<Bank.Account> rows = await oracle.ReadAccountsAsync(cancellation).ConfigureAwait(false);
        Check.True(rows.All(a => a.Id != 5), "the deleted row stays deleted");
        Check.Equal(
            (90m, "vip", 2),
            (rows[0].Balance, rows[0].Note, rows[0].Version),
            "the account's row holds the proposed balance and note and the next version"
        );
        Bank.Document document = (await oracle.ReadDocumentsAsync(cancellation).ConfigureAwait(false))[0];
        Check.Equal(("Charter, second", "a"), (document.Title, document.Tag), "the document's row holds the proposed values");
    }

    // What the first context commits before the second saves: an account's balance, note and version, a document's
    // title and tag.
    private static async Task FirstWritesAsync(BankOracle oracle, int account, int document, CancellationToken cancellation)
    {
        await using Bank.BankContext first = oracle.Bank();
        Bank.Account changed = await FindAsync(first.Accounts, account, cancellation).ConfigureAwait(false);
        changed.Balance = 150m;
        changed.Note = "first";
        changed.Version++;
        Bank.Document revised = await FindAsync(first.Documents, document, cancellation).ConfigureAwait(false);
        revised.Title = revised.Title.Split(',')[0] + ", first";
        revised.Tag = "first";
        await first.SaveChangesAsync(cancellation).ConfigureAwait(false);
    }

    // Saves until no conflict is left, resolving each conflict's entries; what the last save wrote, and the conflicts met.
    private static async Task<(int Written, int Conflicts)> SaveResolvingAsync(
        Bank.BankContext bank,
        Func<EntityEntry, Task> resolve,
        CancellationToken cancellation
    )
    {
        for (int conflicts = 0; ; conflicts++)
        {
            Check.True(conflicts <= 4, "the resolution ends the conflicts");
            try
            {
                return (await bank.SaveChangesAsync(cancellation).ConfigureAwait(false), conflicts);
            }
            catch (DbUpdateConcurrencyException conflict)
            {
                Check.Equal(1, conflict.Entries.Count, "a conflict names one entry");
                foreach (EntityEntry entry in conflict.Entries)
                    await resolve(entry).ConfigureAwait(false);
            }
        }
    }

    private static async Task<PropertyValues> DatabaseValuesAsync(EntityEntry entry, CancellationToken cancellation) =>
        await entry.GetDatabaseValuesAsync(cancellation).ConfigureAwait(false)
        ?? throw new BehaviourFailedException($"{entry.Entity.GetType().Name} has no row");

    private static async Task<TEntity> FindAsync<TEntity>(DbSet<TEntity> set, int id, CancellationToken cancellation)
        where TEntity : class =>
        await set.FindAsync([id], cancellation).ConfigureAwait(false)
        ?? throw new BehaviourFailedException($"{typeof(TEntity).Name} {id} is not found");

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
                    .Database.ExecuteSqlRawAsync(
                        oracle.Scope.Ddl(
                            "UPDATE \"Accounts\" SET \"Balance\" = 81 WHERE \"Id\" = 4",
                            "UPDATE `Accounts` SET `Balance` = 81 WHERE `Id` = 4",
                            "UPDATE [Accounts] SET [Balance] = 81 WHERE [Id] = 4"
                        ),
                        cancellation
                    )
                    .ConfigureAwait(false),
                "the transaction's own update writes one row"
            );
            PropertyValues uncommitted = await DatabaseValuesAsync(first.Entry(dee), cancellation).ConfigureAwait(false);
            Check.Equal(
                81m,
                uncommitted.GetValue<decimal>(nameof(Bank.Account.Balance)),
                "inside a user transaction the database values are that transaction's uncommitted row"
            );
            await oracle
                .Scope.UnseenElsewhereAsync(
                    "Accounts",
                    async () =>
                        Check.Equal(
                            75m,
                            (await oracle.ReadAccountsAsync(cancellation).ConfigureAwait(false)).Single(a => a.Id == 4).Balance,
                            "another session does not see the uncommitted update"
                        ),
                    cancellation
                )
                .ConfigureAwait(false);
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
}
#endif
