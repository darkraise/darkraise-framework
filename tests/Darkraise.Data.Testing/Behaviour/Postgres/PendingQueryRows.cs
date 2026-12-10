#if DATA_DRIVER_POSTGRES
#pragma warning disable CA1304, CA1309, CA1310, CA1311, CA1862 // the oracle compares ordinal strings and the translated side calls the culture members the module maps
using Darkraise.Data.Testing.Query;

namespace Darkraise.Data.Testing.Behaviour.Postgres;

// The QueryOracle rows not yet provider-neutral: a save inside a user transaction (MySQL savepoints, Task 15). Their
// classes' other rows are in Behaviour/Orm under the same names.
public static class Querying
{
    private static IReadOnlyList<Patron> Rows => QuerySeed.Rows;

    public static async Task Sees_uncommitted_rows(DatabaseServer server, CancellationToken cancellation)
    {
        await using QueryOracle oracle = await QueryOracle.CreateAsync(server, cancellation).ConfigureAwait(false);
        await using QueryShop shop = oracle.Context();
        await using IDbContextTransaction transaction = await shop
            .Database.BeginTransactionAsync(cancellation)
            .ConfigureAwait(false);
        Patron added = oracle.Stored(Rows[0]);
        added.Id = 99;
        added.Name = "Uncommitted";
        shop.Patrons.Add(added);
        await shop.SaveChangesAsync(cancellation).ConfigureAwait(false);

        List<Patron> found = await shop
            .Patrons.AsNoTracking()
            .Where(p => p.Id == 99)
            .ToListAsync(cancellation)
            .ConfigureAwait(false);
        Check.Equal(1, found.Count, "rows the transaction inserted");
        Check.Equal("Uncommitted", found[0].Name, "the uncommitted row's name");
        Check.Equal(Rows.Count + 1, await shop.Patrons.CountAsync(cancellation).ConfigureAwait(false), "rows in the transaction");
        await using (QueryShop other = oracle.Context())
        {
            Check.Equal(
                0,
                await other.Patrons.CountAsync(p => p.Id == 99, cancellation).ConfigureAwait(false),
                "another context's rows"
            );
        }

        await transaction.RollbackAsync(cancellation).ConfigureAwait(false);
        Check.Equal(
            0,
            await shop.Patrons.CountAsync(p => p.Id == 99, cancellation).ConfigureAwait(false),
            "rows after the rollback"
        );
    }
}

public static class LinqQueriesServerAcceptance
{
    private static IReadOnlyList<Patron> Rows => QuerySeed.Rows;

    public static async Task a21_a_query_in_a_user_transaction_sees_the_rows_the_transaction_inserted(
        DatabaseServer server,
        CancellationToken cancellation
    )
    {
        await using QueryOracle oracle = await QueryOracle.CreateAsync(server, cancellation).ConfigureAwait(false);
        await using QueryShop shop = oracle.Context();
        await using (
            IDbContextTransaction transaction = await shop.Database.BeginTransactionAsync(cancellation).ConfigureAwait(false)
        )
        {
            Patron added = oracle.Stored(Rows[0]);
            added.Id = 500;
            added.Name = "NotYetCommitted";
            shop.Patrons.Add(added);
            await shop.SaveChangesAsync(cancellation).ConfigureAwait(false);

            Check.Equal(
                1,
                await shop.Patrons.CountAsync(p => p.Name == "NotYetCommitted", cancellation).ConfigureAwait(false),
                "the transaction's own query sees its uncommitted row"
            );
            await using (QueryShop other = oracle.Context())
                Check.Equal(
                    0,
                    await other.Patrons.CountAsync(p => p.Id == 500, cancellation).ConfigureAwait(false),
                    "another connection does not"
                );
            await transaction.RollbackAsync(cancellation).ConfigureAwait(false);
        }
        Check.Equal(
            0,
            await shop.Patrons.CountAsync(p => p.Id == 500, cancellation).ConfigureAwait(false),
            "the row is gone after the rollback"
        );
    }
}
#endif
