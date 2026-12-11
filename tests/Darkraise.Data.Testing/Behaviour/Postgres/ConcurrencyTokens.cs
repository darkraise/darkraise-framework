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
            await ScalarAsync(
                    oracle,
                    Columns + " AND column_name = 'xmin'",
                    p => p.Add(oracle.PostgresScope.Schema),
                    cancellation
                )
                .ConfigureAwait(false),
            "Documents has no xmin column of its own"
        );
        Check.Equal(
            1L,
            await ScalarAsync(
                    oracle,
                    Columns + " AND column_name = 'Title'",
                    p => p.Add(oracle.PostgresScope.Schema),
                    cancellation
                )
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
