#if DATA_DRIVER_POSTGRES || DATA_DRIVER_MYSQL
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
}
#endif
