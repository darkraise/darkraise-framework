#if DATA_DRIVER_POSTGRES
using System.Data;
using Darkraise.Data.ChangeTracking;
using Darkraise.Data.Drivers;
using Darkraise.Data.Testing.Query;
using Bank = Darkraise.Data.Testing.Model.Concurrency;

namespace Darkraise.Data.Testing.Behaviour.Postgres;

// Saves that check concurrency tokens, over the bank model's seeded rows (BankOracle): the application-managed
// Account.Version, the row version Document.Version (PostgreSQL's xmin) and the nullable Document.Tag. Each row reads
// the table's state through its own query or a driver connection, never through the context under test.
public static class ConcurrencyTokens
{
    public static async Task Schema_and_round_trip(DatabaseServer server, CancellationToken cancellation)
    {
        await using BankOracle oracle = await BankOracle.CreateAsync(server, cancellation).ConfigureAwait(false);
        const string Columns =
            "SELECT count(*) FROM information_schema.columns WHERE table_schema = $1 AND table_name = 'Documents'";
        Check.Equal(
            0L,
            await ScalarAsync(oracle, Columns + " AND column_name = 'xmin'", p => p.Add(oracle.Scope.Schema), cancellation)
                .ConfigureAwait(false),
            "Documents has no xmin column of its own"
        );
        Check.Equal(
            1L,
            await ScalarAsync(oracle, Columns + " AND column_name = 'Title'", p => p.Add(oracle.Scope.Schema), cancellation)
                .ConfigureAwait(false),
            "the column query sees the table's own columns"
        );
        foreach (Bank.Document seeded in oracle.Documents)
        {
            Check.True(seeded.Version != 0, $"seeded document {seeded.Id}'s Version is not 0");
            Check.Equal(
                (long)seeded.Version,
                await XminAsync(oracle, seeded.Id, cancellation).ConfigureAwait(false),
                $"seeded document {seeded.Id}'s Version is the row's xmin"
            );
        }

        await using (Bank.BankContext bank = oracle.Bank())
        {
            var memo = new Bank.Document { Id = 10, Title = "Memo" };
            bank.Documents.Add(memo);
            await bank.SaveChangesAsync(cancellation).ConfigureAwait(false);
            uint inserted = memo.Version;
            Check.True(inserted != 0, "an inserted document's Version is not 0");
            Check.Equal(
                (long)inserted,
                await XminAsync(oracle, 10, cancellation).ConfigureAwait(false),
                "the inserted Version is the row's xmin"
            );

            memo.Title = "Memo, revised";
            await bank.SaveChangesAsync(cancellation).ConfigureAwait(false);
            Check.True(memo.Version != inserted, "an update changes the Version");
            Check.Equal(
                (long)memo.Version,
                await XminAsync(oracle, 10, cancellation).ConfigureAwait(false),
                "the updated Version is the row's xmin"
            );

            memo.Tag = "c";
            await bank.SaveChangesAsync(cancellation).ConfigureAwait(false);
            Check.Equal(
                (long)memo.Version,
                await XminAsync(oracle, 10, cancellation).ConfigureAwait(false),
                "a second save by the same context succeeds and reads the row's xmin back"
            );
        }

        await using (Bank.BankContext bank = oracle.Bank())
        {
            Bank.Document charter = await FindAsync(bank.Documents, 1, cancellation).ConfigureAwait(false);
            await using (
                IDbContextTransaction transaction = await bank.Database.BeginTransactionAsync(cancellation).ConfigureAwait(false)
            )
            {
                charter.Title = "Charter, first";
                await bank.SaveChangesAsync(cancellation).ConfigureAwait(false);
                charter.Title = "Charter, second";
                await bank.SaveChangesAsync(cancellation).ConfigureAwait(false);
                await transaction.CommitAsync(cancellation).ConfigureAwait(false);
            }
            Check.Equal(
                (long)charter.Version,
                await XminAsync(oracle, 1, cancellation).ConfigureAwait(false),
                "after two saves in one transaction the Version is the row's xmin"
            );
        }
        Check.Equal(
            "Charter, second",
            (await oracle.ReadDocumentsAsync(cancellation).ConfigureAwait(false))[0].Title,
            "both saves of the transaction are committed"
        );
    }

    public static async Task Application_token_conflicts(DatabaseServer server, CancellationToken cancellation)
    {
        await using BankOracle oracle = await BankOracle.CreateAsync(server, cancellation).ConfigureAwait(false);
        await using Bank.BankContext first = oracle.Bank();
        await using Bank.BankContext second = oracle.Bank();
        Bank.Account ann = await FindAsync(first.Accounts, 1, cancellation).ConfigureAwait(false);
        Bank.Account stale = await FindAsync(second.Accounts, 1, cancellation).ConfigureAwait(false);

        ann.Balance = 150m;
        ann.Version++;
        await first.SaveChangesAsync(cancellation).ConfigureAwait(false);
        stale.Balance = 90m;
        stale.Note = "second";
        stale.Version++;
        DbUpdateConcurrencyException conflict = await Check
            .ThrowsAsync<DbUpdateConcurrencyException>(
                () => second.SaveChangesAsync(cancellation),
                "the second context's save of a changed account"
            )
            .ConfigureAwait(false);
        Check.True(
            conflict.Entries.Count == 1 && ReferenceEquals(conflict.Entries[0].Entity, stale),
            "the conflict's Entries is the second context's entry"
        );
        Bank.Account row = (await oracle.ReadAccountsAsync(cancellation).ConfigureAwait(false))[0];
        Check.Equal((150m, 1, "vip"), (row.Balance, row.Version, row.Note), "the row holds the first context's values");
        Check.Equal(EntityState.Modified, second.Entry(stale).State, "the conflicting entry stays Modified");
        Check.Equal((90m, 1, "second"), (stale.Balance, stale.Version, stale.Note), "the conflicting entry keeps its values");

        var entry = new Bank.Entry
        {
            Id = 50,
            AccountId = 1,
            Amount = 5m,
            At = BankOracle.CutOff,
        };
        second.Entries.Add(entry);
        await Check
            .ThrowsAsync<DbUpdateConcurrencyException>(
                () => second.SaveChangesAsync(cancellation),
                "a save of the stale account and a new entry"
            )
            .ConfigureAwait(false);
        Check.True(
            (await oracle.ReadEntriesAsync(cancellation).ConfigureAwait(false)).All(e => e.Id != 50),
            "the new entry of the conflicting save is not inserted"
        );
        Check.Equal(EntityState.Added, second.Entry(entry).State, "the new entry stays Added");

        await using (Bank.BankContext third = oracle.Bank())
        {
            Bank.Account dee = await FindAsync(third.Accounts, 4, cancellation).ConfigureAwait(false);
            Bank.Account outdated = await FindAsync(third.Accounts, 1, cancellation).ConfigureAwait(false);
            ann.Balance = 160m;
            ann.Version++;
            await first.SaveChangesAsync(cancellation).ConfigureAwait(false);

            await using (
                IDbContextTransaction transaction = await third.Database.BeginTransactionAsync(cancellation).ConfigureAwait(false)
            )
            {
                dee.Balance = 80m;
                dee.Version++;
                await third.SaveChangesAsync(cancellation).ConfigureAwait(false);
                outdated.Balance = 1m;
                outdated.Version++;
                await Check
                    .ThrowsAsync<DbUpdateConcurrencyException>(
                        () => third.SaveChangesAsync(cancellation),
                        "a conflicting save inside a user transaction"
                    )
                    .ConfigureAwait(false);
                third.Entry(outdated).State = EntityState.Detached;
                dee.Note = "after";
                dee.Version++;
                await third.SaveChangesAsync(cancellation).ConfigureAwait(false);
                await transaction.CommitAsync(cancellation).ConfigureAwait(false);
            }
        }
        List<Bank.Account> rows = await oracle.ReadAccountsAsync(cancellation).ConfigureAwait(false);
        Check.Equal(
            (80m, 2, "after"),
            (rows[3].Balance, rows[3].Version, rows[3].Note),
            "the commit keeps both saves around the conflict"
        );
        Check.Equal((160m, 2), (rows[0].Balance, rows[0].Version), "the conflict wrote nothing to the stale account");

        await using (Bank.BankContext fourth = oracle.Bank())
        {
            Bank.Account eve = await FindAsync(fourth.Accounts, 5, cancellation).ConfigureAwait(false);
            Bank.Account changed = await FindAsync(first.Accounts, 5, cancellation).ConfigureAwait(false);
            changed.Balance = 11m;
            changed.Version++;
            await first.SaveChangesAsync(cancellation).ConfigureAwait(false);
            fourth.Accounts.Remove(eve);
            DbUpdateConcurrencyException removal = await Check
                .ThrowsAsync<DbUpdateConcurrencyException>(
                    () => fourth.SaveChangesAsync(cancellation),
                    "removing an account whose Version is stale"
                )
                .ConfigureAwait(false);
            Check.True(
                removal.Entries.Count == 1 && ReferenceEquals(removal.Entries[0].Entity, eve),
                "the removal's conflict names the removed entry"
            );
            Check.Equal(EntityState.Deleted, fourth.Entry(eve).State, "the removed entry stays Deleted");
        }
        Check.Equal(
            11m,
            (await oracle.ReadAccountsAsync(cancellation).ConfigureAwait(false))[4].Balance,
            "the stale removal deleted nothing"
        );
    }

    public static async Task Row_version_conflicts(DatabaseServer server, CancellationToken cancellation)
    {
        await using BankOracle oracle = await BankOracle.CreateAsync(server, cancellation).ConfigureAwait(false);
        await using Bank.BankContext first = oracle.Bank();

        await using (Bank.BankContext second = oracle.Bank())
        {
            Bank.Document current = await FindAsync(first.Documents, 1, cancellation).ConfigureAwait(false);
            Bank.Document old = await FindAsync(second.Documents, 1, cancellation).ConfigureAwait(false);
            current.Title = "Charter, first";
            await first.SaveChangesAsync(cancellation).ConfigureAwait(false);
            old.Title = "Charter, second";
            DbUpdateConcurrencyException conflict = await Check
                .ThrowsAsync<DbUpdateConcurrencyException>(
                    () => second.SaveChangesAsync(cancellation),
                    "an update holding the old Version"
                )
                .ConfigureAwait(false);
            Check.True(
                conflict.Entries.Count == 1 && ReferenceEquals(conflict.Entries[0].Entity, old),
                "the update's conflict names its entry"
            );
            Check.Equal(
                "Charter, first",
                (await oracle.ReadDocumentsAsync(cancellation).ConfigureAwait(false))[0].Title,
                "the row holds the first context's title"
            );
        }

        await using (Bank.BankContext second = oracle.Bank())
        {
            Bank.Document old = await FindAsync(second.Documents, 2, cancellation).ConfigureAwait(false);
            Bank.Document current = await FindAsync(first.Documents, 2, cancellation).ConfigureAwait(false);
            current.Title = "Bylaws, revised";
            await first.SaveChangesAsync(cancellation).ConfigureAwait(false);
            second.Documents.Remove(old);
            await Check
                .ThrowsAsync<DbUpdateConcurrencyException>(
                    () => second.SaveChangesAsync(cancellation),
                    "a delete holding the old Version"
                )
                .ConfigureAwait(false);
            Check.True(
                (await oracle.ReadDocumentsAsync(cancellation).ConfigureAwait(false)).Any(d => d.Id == 2),
                "the conflicting delete removed nothing"
            );
        }

        Bank.Document minutes = await FindAsync(first.Documents, 3, cancellation).ConfigureAwait(false);
        uint seeded = minutes.Version;
        minutes.Title = "Minutes, revised";
        await first.SaveChangesAsync(cancellation).ConfigureAwait(false);
        await using (Bank.BankContext detached = oracle.Bank())
        {
            detached.Documents.Update(Minutes("Minutes, stale", seeded));
            await Check
                .ThrowsAsync<DbUpdateConcurrencyException>(
                    () => detached.SaveChangesAsync(cancellation),
                    "Update of a detached document carrying a stale Version"
                )
                .ConfigureAwait(false);
        }
        await using (Bank.BankContext detached = oracle.Bank())
        {
            detached.Documents.Update(Minutes("Minutes, fresh", minutes.Version));
            await detached.SaveChangesAsync(cancellation).ConfigureAwait(false);
        }
        Check.Equal(
            "Minutes, fresh",
            (await oracle.ReadDocumentsAsync(cancellation).ConfigureAwait(false))[2].Title,
            "Update of a detached document carrying the row's Version saves"
        );

        static Bank.Document Minutes(string title, uint version) =>
            new()
            {
                Id = 3,
                Title = title,
                Tag = "b",
                SeeAlsoId = 1,
                Version = version,
            };
    }

    // Any update moves xmin, so the conflicts of read documents alone cannot tell the Tag condition from the row version's;
    // the detached updates carry the row's present Version, so only Tag differs.
    public static async Task Nullable_token(DatabaseServer server, CancellationToken cancellation)
    {
        await using BankOracle oracle = await BankOracle.CreateAsync(server, cancellation).ConfigureAwait(false);

        await using (Bank.BankContext reader = oracle.Bank())
        {
            Bank.Document bylaws = await FindAsync(reader.Documents, 2, cancellation).ConfigureAwait(false);
            Check.Equal(null, bylaws.Tag, "the document is read with a NULL Tag");
            bylaws.Title = "Bylaws, revised";
            await reader.SaveChangesAsync(cancellation).ConfigureAwait(false);
        }
        await ConflictsAfterAsync(oracle, 2, "set", "a NULL Tag read, then set by another context", cancellation)
            .ConfigureAwait(false);
        uint present = (uint)await XminAsync(oracle, 2, cancellation).ConfigureAwait(false);
        await DetachedAsync(oracle, Bylaws(null, present), conflicts: true, "a NULL Tag against the row's value", cancellation)
            .ConfigureAwait(false);
        await DetachedAsync(oracle, Bylaws("set", present), conflicts: false, "the row's Tag and Version", cancellation)
            .ConfigureAwait(false);

        await ConflictsAfterAsync(oracle, 3, null, "a Tag read with a value, then set to NULL", cancellation)
            .ConfigureAwait(false);
        present = (uint)await XminAsync(oracle, 3, cancellation).ConfigureAwait(false);
        await DetachedAsync(oracle, Minutes("b", present), conflicts: true, "a Tag value against the row's NULL", cancellation)
            .ConfigureAwait(false);
        await DetachedAsync(oracle, Minutes(null, present), conflicts: false, "a NULL Tag against the row's NULL", cancellation)
            .ConfigureAwait(false);

        static Bank.Document Bylaws(string? tag, uint version) =>
            new()
            {
                Id = 2,
                Title = "Bylaws, detached",
                Tag = tag,
                ReplacesId = 1,
                Version = version,
            };

        static Bank.Document Minutes(string? tag, uint version) =>
            new()
            {
                Id = 3,
                Title = "Minutes, detached",
                Tag = tag,
                SeeAlsoId = 1,
                Version = version,
            };
    }

    public static async Task Row_version_in_queries(DatabaseServer server, CancellationToken cancellation)
    {
        await using BankOracle oracle = await BankOracle.CreateAsync(server, cancellation).ConfigureAwait(false);
        await using Bank.BankContext bank = oracle.Bank();
        // The seed's documents share the xmin of the one transaction that inserted them; a save of its own gives document 1
        // a value no other row holds.
        await using (Bank.BankContext writer = oracle.Bank())
        {
            (await FindAsync(writer.Documents, 1, cancellation).ConfigureAwait(false)).Title = "Charter, revised";
            await writer.SaveChangesAsync(cancellation).ConfigureAwait(false);
        }
        uint v = (uint)await XminAsync(oracle, 1, cancellation).ConfigureAwait(false);

        List<Bank.Document> matched = await bank
            .Documents.Where(d => d.Version == v)
            .ToListAsync(cancellation)
            .ConfigureAwait(false);
        Check.True(matched.Count == 1 && matched[0].Id == 1, "Where(d => d.Version == v) returns the document");
        Check.Equal(
            v,
            await bank.Documents.Where(d => d.Id == 1).Select(d => d.Version).SingleAsync(cancellation).ConfigureAwait(false),
            "Select(d => d.Version) reads the row's xmin"
        );
        Check.Equal(v, (await FindAsync(bank.Documents, 1, cancellation).ConfigureAwait(false)).Version, "FindAsync reads it");
        Check.Equal(
            v,
            (await bank.Documents.AsNoTracking().Where(d => d.Id == 1).SingleAsync(cancellation).ConfigureAwait(false)).Version,
            "an AsNoTracking query reads it"
        );

        await using Bank.BankContext raw = oracle.Bank();
        List<Bank.Document> withXmin = await raw
            .Documents.FromSql($"SELECT *, xmin FROM \"Documents\"")
            .ToListAsync(cancellation)
            .ConfigureAwait(false);
        Check.Equal(v, withXmin.Single(d => d.Id == 1).Version, "a raw root selecting *, xmin reads it");
        InvalidOperationException missing = await Check
            .ThrowsAsync<InvalidOperationException>(
                () => raw.Documents.FromSql($"SELECT * FROM \"Documents\"").ToListAsync(cancellation),
                "a raw root selecting * alone, not composed"
            )
            .ConfigureAwait(false);
        Check.True(
            missing.Message.Contains("column named xmin", StringComparison.Ordinal),
            $"the refusal names xmin: {missing.Message}"
        );
        DatabaseException composed = await Check
            .ThrowsAsync<DatabaseException>(
                () => raw.Documents.FromSql($"SELECT * FROM \"Documents\"").Where(d => d.Id == 1).ToListAsync(cancellation),
                "a raw root selecting * alone, composed"
            )
            .ConfigureAwait(false);
        Check.Equal("42703", ServerError(composed).SqlState, "the composed root's SQLSTATE (undefined column)");
    }

    public static async Task Cycles_of_row_versioned_rows(DatabaseServer server, CancellationToken cancellation)
    {
        await using BankOracle oracle = await BankOracle.CreateAsync(server, cancellation).ConfigureAwait(false);
        foreach ((bool chained, int at) in new[] { (true, 100), (false, 200) })
        {
            string how = chained ? "chained" : "a round trip per level";

            await using (Bank.BankContext bank = oracle.Bank(chained))
            {
                var a = new Bank.Document { Id = at + 1, Title = "a" };
                var b = new Bank.Document
                {
                    Id = at + 2,
                    Title = "b",
                    Replaces = a,
                };
                a.Replaces = b;
                bank.Documents.AddRange(a, b);
                await bank.SaveChangesAsync(cancellation).ConfigureAwait(false);
            }
            await RemoveAsync(oracle, chained, [at + 1, at + 2], $"two documents naming each other, {how}", cancellation)
                .ConfigureAwait(false);

            await using (Bank.BankContext bank = oracle.Bank(chained))
            {
                var hub = new Bank.Document { Id = at + 3, Title = "hub" };
                var replacing = new Bank.Document
                {
                    Id = at + 4,
                    Title = "replacing",
                    Replaces = hub,
                };
                var seeing = new Bank.Document
                {
                    Id = at + 5,
                    Title = "seeing",
                    SeeAlso = hub,
                };
                hub.Replaces = replacing;
                hub.SeeAlso = seeing;
                bank.Documents.AddRange(hub, replacing, seeing);
                await bank.SaveChangesAsync(cancellation).ConfigureAwait(false);
            }
            await RemoveAsync(oracle, chained, [at + 3, at + 4, at + 5], $"a document in two cycles, {how}", cancellation)
                .ConfigureAwait(false);

            await using (Bank.BankContext bank = oracle.Bank(chained))
            {
                var p = new Bank.Document { Id = at + 6, Title = "p" };
                var q = new Bank.Document
                {
                    Id = at + 7,
                    Title = "q",
                    Replaces = p,
                };
                p.Replaces = q;
                bank.Documents.AddRange(p, q);
                await bank.SaveChangesAsync(cancellation).ConfigureAwait(false);
            }
            await using (Bank.BankContext reader = oracle.Bank(chained))
            {
                Bank.Document p = await FindAsync(reader.Documents, at + 6, cancellation).ConfigureAwait(false);
                Bank.Document q = await FindAsync(reader.Documents, at + 7, cancellation).ConfigureAwait(false);
                await using (Bank.BankContext other = oracle.Bank(chained))
                {
                    (await FindAsync(other.Documents, at + 6, cancellation).ConfigureAwait(false)).Title = "p, changed";
                    await other.SaveChangesAsync(cancellation).ConfigureAwait(false);
                }
                reader.Documents.RemoveRange(p, q);
                DbUpdateConcurrencyException conflict = await Check
                    .ThrowsAsync<DbUpdateConcurrencyException>(
                        () => reader.SaveChangesAsync(cancellation),
                        $"removing a cycle one of whose documents changed, {how}"
                    )
                    .ConfigureAwait(false);
                Check.True(
                    conflict.Entries.Count == 1 && ReferenceEquals(conflict.Entries[0].Entity, p),
                    $"the conflict names the changed document, {how}"
                );
            }
            Check.Equal(
                2,
                (await oracle.ReadDocumentsAsync(cancellation).ConfigureAwait(false)).Count(d =>
                    d.Id >= at + 6 && d.Id <= at + 7
                ),
                $"the conflicting removal removed nothing, {how}"
            );
        }
    }

    public static async Task Repeatable_read_is_a_failed_save(DatabaseServer server, CancellationToken cancellation)
    {
        await using BankOracle oracle = await BankOracle.CreateAsync(server, cancellation).ConfigureAwait(false);
        await using Bank.BankContext bank = oracle.Bank();
        await using IDbContextTransaction transaction = await bank
            .Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellation)
            .ConfigureAwait(false);
        Bank.Account bob = await FindAsync(bank.Accounts, 2, cancellation).ConfigureAwait(false);
        await using (Bank.BankContext other = oracle.Bank())
        {
            Bank.Account changed = await FindAsync(other.Accounts, 2, cancellation).ConfigureAwait(false);
            changed.Balance = 300m;
            changed.Version++;
            await other.SaveChangesAsync(cancellation).ConfigureAwait(false);
        }

        bob.Note = "repeatable";
        bob.Version++;
        DbUpdateException failure = await Check
            .ThrowsAsync<DbUpdateException>(
                () => bank.SaveChangesAsync(cancellation),
                "a save in a repeatable read transaction after a concurrent commit"
            )
            .ConfigureAwait(false);
        Check.True(failure is not DbUpdateConcurrencyException, "the failure is not a concurrency conflict");
        DatabaseServerException reported = ServerError(failure);
        Check.Equal("40001", reported.SqlState, "the inner failure is a serialization failure");
        Check.True(reported.IsTransient, "the serialization failure is transient");
        await transaction.RollbackAsync(cancellation).ConfigureAwait(false);
    }

    private static async Task ConflictsAfterAsync(
        BankOracle oracle,
        int id,
        string? tag,
        string what,
        CancellationToken cancellation
    )
    {
        await using Bank.BankContext reader = oracle.Bank();
        Bank.Document read = await FindAsync(reader.Documents, id, cancellation).ConfigureAwait(false);
        await using (Bank.BankContext other = oracle.Bank())
        {
            (await FindAsync(other.Documents, id, cancellation).ConfigureAwait(false)).Tag = tag;
            await other.SaveChangesAsync(cancellation).ConfigureAwait(false);
        }
        read.Title += ", conflicting";
        await Check
            .ThrowsAsync<DbUpdateConcurrencyException>(() => reader.SaveChangesAsync(cancellation), what)
            .ConfigureAwait(false);
    }

    private static async Task DetachedAsync(
        BankOracle oracle,
        Bank.Document document,
        bool conflicts,
        string what,
        CancellationToken cancellation
    )
    {
        await using Bank.BankContext bank = oracle.Bank();
        bank.Documents.Update(document);
        if (conflicts)
        {
            await Check
                .ThrowsAsync<DbUpdateConcurrencyException>(() => bank.SaveChangesAsync(cancellation), what)
                .ConfigureAwait(false);
            return;
        }
        await bank.SaveChangesAsync(cancellation).ConfigureAwait(false);
        Check.Equal(
            document.Title,
            (await oracle.ReadDocumentsAsync(cancellation).ConfigureAwait(false)).Single(d => d.Id == document.Id).Title,
            what + " saves"
        );
    }

    private static async Task RemoveAsync(BankOracle oracle, bool chained, int[] ids, string what, CancellationToken cancellation)
    {
        await using (Bank.BankContext bank = oracle.Bank(chained))
        {
            foreach (int id in ids)
                bank.Documents.Remove(await FindAsync(bank.Documents, id, cancellation).ConfigureAwait(false));
            await bank.SaveChangesAsync(cancellation).ConfigureAwait(false);
        }
        Check.True(
            (await oracle.ReadDocumentsAsync(cancellation).ConfigureAwait(false)).All(d => !ids.Contains(d.Id)),
            what + ": added in one save and removed in one save"
        );
    }

    private static async Task<TEntity> FindAsync<TEntity>(DbSet<TEntity> set, int id, CancellationToken cancellation)
        where TEntity : class =>
        await set.FindAsync([id], cancellation).ConfigureAwait(false)
        ?? throw new BehaviourFailedException($"{typeof(TEntity).Name} {id} is not found");

    private static async Task<long> XminAsync(BankOracle oracle, int id, CancellationToken cancellation) =>
        await ScalarAsync(oracle, "SELECT xmin::text::bigint FROM \"Documents\" WHERE \"Id\" = $1", p => p.Add(id), cancellation)
            .ConfigureAwait(false);

    private static async Task<long> ScalarAsync(
        BankOracle oracle,
        string sql,
        Action<ParameterWriter> bind,
        CancellationToken cancellation
    )
    {
        DatabaseConnection connection = await oracle.Connection(cancellation).ConfigureAwait(false);
        await using (connection.ConfigureAwait(false))
        {
            DatabaseCommand command = connection.CreateCommand(sql);
            bind(command.Parameters);
            RowReader reader = await command.ExecuteReaderAsync(cancellation).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                Check.True(await reader.ReadAsync(cancellation).ConfigureAwait(false), $"{sql} returns a row");
                return reader.GetInt64(0);
            }
        }
    }

    private static DatabaseServerException ServerError(Exception error)
    {
        for (Exception? current = error; current is not null; current = current.InnerException)
        {
            if (current is DatabaseServerException server)
                return server;
        }
        throw new BehaviourFailedException($"{error.GetType().Name} carries no server error: {error.Message}");
    }
}
#endif
