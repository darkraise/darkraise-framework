#if DATA_DRIVER_POSTGRES || DATA_DRIVER_MYSQL || DATA_DRIVER_SQLSERVER
using System.Linq.Expressions;
using Darkraise.Data.Testing.Query;

namespace Darkraise.Data.Testing.Behaviour.Orm;

// Queries over the seeded Patrons table, each compared with the same operators applied to QuerySeed.Rows by LINQ to
// Objects over delegates (spec §3.11). No delegate here calls a member on a nullable column, so none needs a receiver
// guard; floating values are seeded exactly representable, so sums and averages compare exactly.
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
        await oracle
            .Scope.UnseenElsewhereAsync(
                "Patrons",
                async () =>
                {
                    await using QueryShop other = oracle.Context();
                    Check.Equal(
                        0,
                        await other.Patrons.CountAsync(p => p.Id == 99, cancellation).ConfigureAwait(false),
                        "another context's rows"
                    );
                },
                cancellation
            )
            .ConfigureAwait(false);

        await transaction.RollbackAsync(cancellation).ConfigureAwait(false);
        Check.Equal(
            0,
            await shop.Patrons.CountAsync(p => p.Id == 99, cancellation).ConfigureAwait(false),
            "rows after the rollback"
        );
    }

    public static async Task Operators_match_linq(DatabaseServer server, CancellationToken cancellation)
    {
        await using QueryOracle oracle = await QueryOracle.CreateAsync(server, cancellation).ConfigureAwait(false);
        await using QueryShop shop = oracle.Context();
        IQueryable<Patron> patrons = shop.Patrons;
        int age = 30;
        decimal balance = 21m;

        // Filters.
        QueryOracle.SameRows(
            Ids(Rows.Where(p => p.Age > age)),
            await IdsAsync(patrons.Where(p => p.Age > age), cancellation).ConfigureAwait(false),
            "Where over a captured value"
        );
        QueryOracle.SameRows(
            Ids(Rows.Where(p => p.IsActive && p.Balance >= balance)),
            await IdsAsync(patrons.Where(p => p.IsActive && p.Balance >= balance), cancellation).ConfigureAwait(false),
            "Where with && over a decimal"
        );
        QueryOracle.SameRows(
            Ids(Rows.Where(p => p.IsActive).Where(p => p.Qty < 6 || p.Points > 20_000)),
            await IdsAsync(patrons.Where(p => p.IsActive).Where(p => p.Qty < 6 || p.Points > 20_000), cancellation)
                .ConfigureAwait(false),
            "two Where calls, the second with ||"
        );
        QueryOracle.SameRows(
            Ids(Rows.Where(p => p.Score * 2 > p.Ratio + 5)),
            await IdsAsync(patrons.Where(p => p.Score * 2 > p.Ratio + 5), cancellation).ConfigureAwait(false),
            "Where over arithmetic"
        );
        QueryOracle.SameRows(
            Ids(Rows.Where(p => !p.IsActive)),
            await IdsAsync(patrons.Where(p => !p.IsActive), cancellation).ConfigureAwait(false),
            "Where over a negated bool column"
        );

        // Orderings, each ending on a unique key.
        QueryOracle.SameOrder(
            Ids(Rows.OrderBy(p => p.Age).ThenBy(p => p.Id)),
            await IdsAsync(patrons.OrderBy(p => p.Age).ThenBy(p => p.Id), cancellation).ConfigureAwait(false),
            "OrderBy then ThenBy"
        );
        QueryOracle.SameOrder(
            Ids(Rows.OrderByDescending(p => p.Age).ThenByDescending(p => p.Id)),
            await IdsAsync(patrons.OrderByDescending(p => p.Age).ThenByDescending(p => p.Id), cancellation).ConfigureAwait(false),
            "OrderByDescending then ThenByDescending"
        );
        QueryOracle.SameOrder(
            Ids(Rows.OrderBy(p => p.IsActive).ThenByDescending(p => p.Points)),
            await IdsAsync(patrons.OrderBy(p => p.IsActive).ThenByDescending(p => p.Points), cancellation).ConfigureAwait(false),
            "OrderBy a bool then ThenByDescending"
        );
        QueryOracle.SameOrder(
            Ids(Rows.OrderByDescending(p => p.Balance)),
            await IdsAsync(patrons.OrderByDescending(p => p.Balance), cancellation).ConfigureAwait(false),
            "OrderByDescending a decimal"
        );
        QueryOracle.SameOrder(
            Ids(Rows.OrderBy(p => p.Created)),
            await IdsAsync(patrons.OrderBy(p => p.Created), cancellation).ConfigureAwait(false),
            "OrderBy a timestamp"
        );
        QueryOracle.SameOrder(
            Ids(Rows.Where(p => p.Age > age).OrderBy(p => p.Id).Where(p => p.IsActive)),
            await IdsAsync(patrons.Where(p => p.Age > age).OrderBy(p => p.Id).Where(p => p.IsActive), cancellation)
                .ConfigureAwait(false),
            "Where after OrderBy keeps the order"
        );

        // Paging.
        QueryOracle.SameOrder(
            Ids(Rows.OrderBy(p => p.Id).Skip(2).Take(3)),
            await IdsAsync(patrons.OrderBy(p => p.Id).Skip(2).Take(3), cancellation).ConfigureAwait(false),
            "Skip then Take"
        );
        QueryOracle.SameOrder(
            Ids(Rows.OrderBy(p => p.Points).Take(2)),
            await IdsAsync(patrons.OrderBy(p => p.Points).Take(2), cancellation).ConfigureAwait(false),
            "OrderBy then Take"
        );
        QueryOracle.SameOrder(
            Ids(Rows.Where(p => p.IsActive).OrderByDescending(p => p.Id).Skip(1)),
            await IdsAsync(patrons.Where(p => p.IsActive).OrderByDescending(p => p.Id).Skip(1), cancellation)
                .ConfigureAwait(false),
            "Skip alone"
        );
        QueryOracle.Within(
            Ids(Rows),
            2,
            await IdsAsync(patrons.Take(2), cancellation).ConfigureAwait(false),
            "Take with no OrderBy"
        );
        QueryOracle.Within(
            Ids(Rows),
            Rows.Count - 4,
            await IdsAsync(patrons.Skip(4), cancellation).ConfigureAwait(false),
            "Skip with no OrderBy"
        );

        // Distinct.
        QueryOracle.SameRows(
            Rows.Select(p => p.Age).Distinct(),
            await patrons.Select(p => p.Age).Distinct().ToListAsync(cancellation).ConfigureAwait(false),
            "Distinct ages"
        );
        QueryOracle.SameRows(
            Rows.Select(p => p.IsActive).Distinct(),
            await patrons.Select(p => p.IsActive).Distinct().ToListAsync(cancellation).ConfigureAwait(false),
            "Distinct bools"
        );
        QueryOracle.SameRows(
            Ids(Rows.Distinct()),
            await IdsAsync(patrons.Distinct(), cancellation).ConfigureAwait(false),
            "Distinct entities"
        );

        // Buffered and streamed terminals.
        QueryOracle.SameRows(
            Ids(Rows.Where(p => p.Age < 40)),
            Ids(await patrons.Where(p => p.Age < 40).ToArrayAsync(cancellation).ConfigureAwait(false)),
            "ToArrayAsync"
        );
        List<int> streamed = [];
        await foreach (Patron patron in patrons.OrderBy(p => p.Id).AsAsyncEnumerable().WithCancellation(cancellation))
            streamed.Add(patron.Id);
        QueryOracle.SameOrder(Ids(Rows.OrderBy(p => p.Id)), streamed, "AsAsyncEnumerable");

        // Element terminals.
        Check.Equal(
            Rows.OrderBy(p => p.Age).ThenBy(p => p.Id).First().Id,
            (await patrons.OrderBy(p => p.Age).ThenBy(p => p.Id).FirstAsync(cancellation).ConfigureAwait(false)).Id,
            "FirstAsync"
        );
        Check.Equal(
            Rows.OrderBy(p => p.Id).First(p => p.Age > 40).Id,
            (await patrons.OrderBy(p => p.Id).FirstAsync(p => p.Age > 40, cancellation).ConfigureAwait(false)).Id,
            "FirstAsync with a predicate"
        );
        Check.True(
            await patrons.FirstOrDefaultAsync(p => p.Age > 100, cancellation).ConfigureAwait(false) is null,
            "FirstOrDefaultAsync with no match"
        );
        Check.Equal(
            Rows.Single(p => p.Id == 3).Name,
            (await patrons.SingleAsync(p => p.Id == 3, cancellation).ConfigureAwait(false)).Name,
            "SingleAsync with a predicate"
        );
        Check.True(
            await patrons.SingleOrDefaultAsync(p => p.Age > 100, cancellation).ConfigureAwait(false) is null,
            "SingleOrDefaultAsync with no match"
        );
        InvalidOperationException two = await Check
            .ThrowsAsync<InvalidOperationException>(
                () => patrons.Where(p => p.Age == 36).SingleAsync(cancellation),
                "SingleAsync over two rows"
            )
            .ConfigureAwait(false);
        Check.Equal("Sequence contains more than one element", two.Message, "SingleAsync's message");

        // Tests and counts.
        Check.Equal(Rows.Count > 0, await patrons.AnyAsync(cancellation).ConfigureAwait(false), "AnyAsync");
        Check.Equal(
            Rows.Any(p => p.Age > 60),
            await patrons.AnyAsync(p => p.Age > 60, cancellation).ConfigureAwait(false),
            "AnyAsync true"
        );
        Check.Equal(
            Rows.Any(p => p.Age > 100),
            await patrons.AnyAsync(p => p.Age > 100, cancellation).ConfigureAwait(false),
            "AnyAsync false"
        );
        Check.Equal(
            Rows.All(p => p.Age > 10),
            await patrons.AllAsync(p => p.Age > 10, cancellation).ConfigureAwait(false),
            "AllAsync true"
        );
        Check.Equal(
            Rows.All(p => p.IsActive),
            await patrons.AllAsync(p => p.IsActive, cancellation).ConfigureAwait(false),
            "AllAsync false"
        );
        Check.Equal(Rows.Count, await patrons.CountAsync(cancellation).ConfigureAwait(false), "CountAsync");
        Check.Equal(
            Rows.Count(p => p.IsActive),
            await patrons.CountAsync(p => p.IsActive, cancellation).ConfigureAwait(false),
            "CountAsync with a predicate"
        );
        Check.Equal(
            Rows.LongCount(p => p.Age >= 36),
            await patrons.LongCountAsync(p => p.Age >= 36, cancellation).ConfigureAwait(false),
            "LongCountAsync"
        );

        // Aggregates.
        Check.Equal(
            Rows.Sum(p => p.Age),
            await patrons.Select(p => p.Age).SumAsync(cancellation).ConfigureAwait(false),
            "Sum of int"
        );
        Check.Equal(
            Rows.Sum(p => p.Points),
            await patrons.SumAsync(p => p.Points, cancellation).ConfigureAwait(false),
            "Sum of long"
        );
        Check.Equal(
            Rows.Sum(p => p.Balance),
            await patrons.SumAsync(p => p.Balance, cancellation).ConfigureAwait(false),
            "Sum of decimal"
        );
        Check.Equal(
            Rows.Sum(p => p.Discount),
            await patrons.SumAsync(p => p.Discount, cancellation).ConfigureAwait(false),
            "Sum of decimal?"
        );
        Check.Equal(
            Rows.Sum(p => p.Score),
            await patrons.SumAsync(p => p.Score, cancellation).ConfigureAwait(false),
            "Sum of double"
        );
        Check.Equal(
            Rows.Sum(p => p.Ratio),
            await patrons.SumAsync(p => p.Ratio, cancellation).ConfigureAwait(false),
            "Sum of float"
        );
        Check.Equal(
            Rows.Where(p => p.Age > 100).Sum(p => p.Age),
            await patrons.Where(p => p.Age > 100).SumAsync(p => p.Age, cancellation).ConfigureAwait(false),
            "Sum of no rows"
        );
        Check.Equal(
            Rows.Average(p => p.Age),
            await patrons.AverageAsync(p => p.Age, cancellation).ConfigureAwait(false),
            "Average of int"
        );
        Check.Equal(
            Rows.Average(p => p.Balance),
            await patrons.AverageAsync(p => p.Balance, cancellation).ConfigureAwait(false),
            "Average of decimal"
        );
        Check.Equal(
            Rows.Average(p => p.Discount),
            await patrons.AverageAsync(p => p.Discount, cancellation).ConfigureAwait(false),
            "Average of decimal?"
        );
        Check.Equal(
            Rows.Average(p => p.Score),
            await patrons.AverageAsync(p => p.Score, cancellation).ConfigureAwait(false),
            "Average of double"
        );
        Check.Equal(Rows.Min(p => p.Age), await patrons.MinAsync(p => p.Age, cancellation).ConfigureAwait(false), "Min of int");
        Check.Equal(
            Rows.Max(p => p.Balance),
            await patrons.MaxAsync(p => p.Balance, cancellation).ConfigureAwait(false),
            "Max of decimal"
        );
        Check.Equal(
            Rows.Min(p => p.Discount),
            await patrons.MinAsync(p => p.Discount, cancellation).ConfigureAwait(false),
            "Min of decimal?"
        );
        Check.Equal(
            Rows.Max(p => p.Created),
            await patrons.MaxAsync(p => p.Created, cancellation).ConfigureAwait(false),
            "Max of timestamptz"
        );
        Check.Equal(
            Rows.Max(p => p.Stamp),
            await patrons.MaxAsync(p => p.Stamp, cancellation).ConfigureAwait(false),
            "Max of timestamp"
        );
        Check.Equal(
            Rows.Where(p => p.Age > 100).Max(p => (int?)p.Age),
            await patrons.Where(p => p.Age > 100).MaxAsync(p => (int?)p.Age, cancellation).ConfigureAwait(false),
            "Max of no rows into int?"
        );
        await Check
            .ThrowsAsync<InvalidOperationException>(
                () => patrons.Where(p => p.Age > 100).MinAsync(p => p.Age, cancellation),
                "Min of no rows into int"
            )
            .ConfigureAwait(false);
    }

    public static async Task Wrapped_queries_match_linq(DatabaseServer server, CancellationToken cancellation)
    {
        await using QueryOracle oracle = await QueryOracle.CreateAsync(server, cancellation).ConfigureAwait(false);
        await using QueryShop shop = oracle.Context();
        IQueryable<Patron> patrons = shop.Patrons;
        int a = 4;
        int b = 1;
        int n = 3;

        Check.Equal(
            Rows.Select(p => p.Age).Distinct().Count(),
            await patrons.Select(p => p.Age).Distinct().CountAsync(cancellation).ConfigureAwait(false),
            "Distinct().CountAsync()"
        );
        QueryOracle.SameOrder(
            Ids(Rows.OrderBy(p => p.Id).Take(n).Where(p => p.IsActive)),
            await IdsAsync(patrons.OrderBy(p => p.Id).Take(n).Where(p => p.IsActive), cancellation).ConfigureAwait(false),
            "OrderBy(Id).Take(n).Where(…)"
        );
        Check.Equal(
            Rows.OrderBy(p => p.Age).Skip(n).Count(),
            await patrons.OrderBy(p => p.Age).Skip(n).CountAsync(cancellation).ConfigureAwait(false),
            "OrderBy(…).Skip(n).CountAsync()"
        );
        QueryOracle.SameOrder(
            Rows.Select(p => p.Age).Distinct().OrderBy(age => age),
            await patrons.Select(p => p.Age).Distinct().OrderBy(age => age).ToListAsync(cancellation).ConfigureAwait(false),
            "Select(…).Distinct().OrderBy(…)"
        );
        QueryOracle.SameOrder(
            Ids(Rows.OrderBy(p => p.Id).Take(a).Skip(b)),
            await IdsAsync(patrons.OrderBy(p => p.Id).Take(a).Skip(b), cancellation).ConfigureAwait(false),
            "OrderBy(Id).Take(a).Skip(b)"
        );
        QueryOracle.SameOrder(
            Ids(Rows.OrderBy(p => p.Id).Skip(a).Skip(b)),
            await IdsAsync(patrons.OrderBy(p => p.Id).Skip(a).Skip(b), cancellation).ConfigureAwait(false),
            "OrderBy(Id).Skip(a).Skip(b)"
        );
        Check.Equal(
            Rows.OrderBy(p => p.Id).Take(n).First().Id,
            (await patrons.OrderBy(p => p.Id).Take(n).FirstAsync(cancellation).ConfigureAwait(false)).Id,
            "OrderBy(Id).Take(n).FirstAsync()"
        );
        QueryOracle.SameOrder(
            Rows.OrderBy(p => p.Id).Select(p => p.Name).Take(a).Skip(b),
            await patrons.OrderBy(p => p.Id).Select(p => p.Name).Take(a).Skip(b).ToListAsync(cancellation).ConfigureAwait(false),
            "OrderBy(Id).Select(Name).Take(a).Skip(b)"
        );
        QueryOracle.SameOrder(
            Rows.OrderBy(p => p.Id).Select(p => p.Name).Take(a).Where(name => name.Length > 3),
            await patrons
                .OrderBy(p => p.Id)
                .Select(p => p.Name)
                .Take(a)
                .Where(name => name.Length > 3)
                .ToListAsync(cancellation)
                .ConfigureAwait(false),
            "OrderBy(Id).Select(Name).Take(n).Where(…)"
        );
        // The ordering column is not projected: the derived table carries it as an extra column.
        QueryOracle.SameOrder(
            Rows.OrderBy(p => p.Points).Select(p => p.Id).Take(a).Skip(b),
            await patrons
                .OrderBy(p => p.Points)
                .Select(p => p.Id)
                .Take(a)
                .Skip(b)
                .ToListAsync(cancellation)
                .ConfigureAwait(false),
            "OrderBy(Points).Select(Id).Take(a).Skip(b)"
        );
        Check.Equal(
            Rows.Count,
            await patrons.OrderBy(p => p.Name).CountAsync(cancellation).ConfigureAwait(false),
            "OrderBy(Name).CountAsync()"
        );
    }

    public static async Task Negative_paging(DatabaseServer server, CancellationToken cancellation)
    {
        await using QueryOracle oracle = await QueryOracle.CreateAsync(server, cancellation).ConfigureAwait(false);
        await using QueryShop shop = oracle.Context();
        IQueryable<Patron> patrons = shop.Patrons;
        int negative = -1;

        QueryOracle.SameOrder(
            Ids(Rows.OrderBy(p => p.Id).Take(negative)),
            await IdsAsync(patrons.OrderBy(p => p.Id).Take(negative), cancellation).ConfigureAwait(false),
            "Take(-1)"
        );
        QueryOracle.SameOrder(
            Ids(Rows.OrderBy(p => p.Id).Skip(negative)),
            await IdsAsync(patrons.OrderBy(p => p.Id).Skip(negative), cancellation).ConfigureAwait(false),
            "Skip(-1)"
        );
        QueryOracle.SameOrder(
            Ids(Rows.OrderBy(p => p.Id).Skip(-1).Take(2)),
            await IdsAsync(patrons.OrderBy(p => p.Id).Skip(-1).Take(2), cancellation).ConfigureAwait(false),
            "Skip(-1).Take(2) with constants"
        );
        Check.Equal(
            Rows.Take(negative).Count(),
            await patrons.Take(negative).CountAsync(cancellation).ConfigureAwait(false),
            "Take(-1).CountAsync()"
        );
    }

    public static async Task Repeated_closures_match_linq(DatabaseServer server, CancellationToken cancellation)
    {
        await using QueryOracle oracle = await QueryOracle.CreateAsync(server, cancellation).ConfigureAwait(false);
        await using QueryShop shop = oracle.Context();
        IQueryable<Patron> patrons = shop.Patrons;
        int min = 30;
        Expression<Func<Patron, bool>> older = p => p.Age > min;

        QueryOracle.SameRows(
            Ids(Rows.Where(p => p.Age > 30).Where(p => p.Age > 30)),
            await IdsAsync(patrons.Where(older).Where(older), cancellation).ConfigureAwait(false),
            "one closure twice"
        );
        min = 50;
        QueryOracle.SameRows(
            Ids(Rows.Where(p => p.Age > 50)),
            await IdsAsync(patrons.Where(older).Where(older), cancellation).ConfigureAwait(false),
            "one closure twice after its variable changed"
        );
        QueryOracle.SameRows(
            Ids(Rows.Where(p => p.Age > 40).Where(p => p.Age > 20)),
            await IdsAsync(patrons.Where(AgeAbove(40)).Where(AgeAbove(20)), cancellation).ConfigureAwait(false),
            "two closures of one lambda"
        );
        QueryOracle.SameRows(
            Ids(Rows.Where(p => p.Age > 20).Where(p => p.Age > 60)),
            await IdsAsync(patrons.Where(AgeAbove(20)).Where(AgeAbove(60)), cancellation).ConfigureAwait(false),
            "two closures of one lambda, values swapped"
        );
    }

    public static async Task Null_semantics_match_linq(DatabaseServer server, CancellationToken cancellation)
    {
        await using QueryOracle oracle = await QueryOracle.CreateAsync(server, cancellation).ConfigureAwait(false);
        await using QueryShop shop = oracle.Context();
        IQueryable<Patron> patrons = shop.Patrons;
        string? noName = null;
        decimal? noDiscount = null;
        string?[] withNull = ["Eve", null];
        string?[] withoutNull = ["Eve", "a%b"];

        // Two nullable columns.
        QueryOracle.SameRows(
            Ids(Rows.Where(p => p.Nickname == p.Alias)),
            await IdsAsync(patrons.Where(p => p.Nickname == p.Alias), cancellation).ConfigureAwait(false),
            "== between two nullable columns"
        );
        QueryOracle.SameRows(
            Ids(Rows.Where(p => p.Nickname != p.Alias)),
            await IdsAsync(patrons.Where(p => p.Nickname != p.Alias), cancellation).ConfigureAwait(false),
            "!= between two nullable columns"
        );

        // A null parameter.
        QueryOracle.SameRows(
            Ids(Rows.Where(p => p.Discount == noDiscount)),
            await IdsAsync(patrons.Where(p => p.Discount == noDiscount), cancellation).ConfigureAwait(false),
            "== a null decimal?"
        );
        QueryOracle.SameRows(
            Ids(Rows.Where(p => p.Nickname != noName)),
            await IdsAsync(patrons.Where(p => p.Nickname != noName), cancellation).ConfigureAwait(false),
            "!= a null string"
        );
        QueryOracle.SameRows(
            Ids(Rows.Where(p => p.Name == noName)),
            await IdsAsync(patrons.Where(p => p.Name == noName), cancellation).ConfigureAwait(false),
            "a required column == a null string"
        );

        // Negations and ordering comparisons over a nullable column.
        QueryOracle.SameRows(
            Ids(Rows.Where(p => !(p.Nickname == "Eve"))),
            await IdsAsync(patrons.Where(p => !(p.Nickname == "Eve")), cancellation).ConfigureAwait(false),
            "! over == with a nullable column"
        );
        QueryOracle.SameRows(
            Ids(Rows.Where(p => !(p.Discount > 1m))),
            await IdsAsync(patrons.Where(p => !(p.Discount > 1m)), cancellation).ConfigureAwait(false),
            "! over > with a nullable column"
        );
        QueryOracle.SameRows(
            Ids(Rows.Where(p => p.Discount < 1m)),
            await IdsAsync(patrons.Where(p => p.Discount < 1m), cancellation).ConfigureAwait(false),
            "< with a nullable column"
        );

        // All over rows with NULLs.
        Check.Equal(
            Rows.All(p => p.Discount >= 0m),
            await patrons.AllAsync(p => p.Discount >= 0m, cancellation).ConfigureAwait(false),
            "AllAsync of >= over a nullable column"
        );
        Check.Equal(
            Rows.All(p => p.Nickname != "zzz"),
            await patrons.AllAsync(p => p.Nickname != "zzz", cancellation).ConfigureAwait(false),
            "AllAsync of != over a nullable column"
        );
        Check.Equal(
            Rows.All(p => p.Nickname == p.Alias || p.Nickname != p.Alias),
            await patrons.AllAsync(p => p.Nickname == p.Alias || p.Nickname != p.Alias, cancellation).ConfigureAwait(false),
            "AllAsync of == or != between two nullable columns"
        );

        // ?: over a nullable test, and a projected predicate.
        QueryOracle.SameRows(
            Ids(Rows.Where(p => (p.Discount > 1m ? p.Age : -p.Age) > 0)),
            await IdsAsync(patrons.Where(p => (p.Discount > 1m ? p.Age : -p.Age) > 0), cancellation).ConfigureAwait(false),
            "?: with a nullable test"
        );
        QueryOracle.SameRows(
            Rows.Select(p => p.Nickname == p.Alias ? 1 : 0),
            await patrons.Select(p => p.Nickname == p.Alias ? 1 : 0).ToListAsync(cancellation).ConfigureAwait(false),
            "projected ?: over two nullable columns"
        );
        QueryOracle.SameRows(
            Rows.Select(p => p.Discount > 1m),
            await patrons.Select(p => p.Discount > 1m).ToListAsync(cancellation).ConfigureAwait(false),
            "projected comparison with a nullable column"
        );

        // Contains with and without a null element.
        QueryOracle.SameRows(
            Ids(Rows.Where(p => withNull.Contains(p.Nickname))),
            await IdsAsync(patrons.Where(p => withNull.Contains(p.Nickname)), cancellation).ConfigureAwait(false),
            "Contains with a null element"
        );
        QueryOracle.SameRows(
            Ids(Rows.Where(p => !withNull.Contains(p.Nickname))),
            await IdsAsync(patrons.Where(p => !withNull.Contains(p.Nickname)), cancellation).ConfigureAwait(false),
            "!Contains with a null element over NULL rows"
        );
        QueryOracle.SameRows(
            Ids(Rows.Where(p => !withoutNull.Contains(p.Nickname))),
            await IdsAsync(patrons.Where(p => !withoutNull.Contains(p.Nickname)), cancellation).ConfigureAwait(false),
            "!Contains with no null element over NULL rows"
        );

        // NULL placement in orderings (decision 16): the string order itself follows the server's collation, so only
        // the positions of the NULL rows are compared for Nickname.
        QueryOracle.SameOrder(
            NullIds(Rows.OrderBy(p => p.Nickname).ThenBy(p => p.Id)),
            NullIds(await patrons.OrderBy(p => p.Nickname).ThenBy(p => p.Id).ToListAsync(cancellation).ConfigureAwait(false)),
            "NULL Nicknames ascending"
        );
        QueryOracle.SameOrder(
            NullIds(Rows.OrderByDescending(p => p.Nickname).ThenBy(p => p.Id)),
            NullIds(
                await patrons.OrderByDescending(p => p.Nickname).ThenBy(p => p.Id).ToListAsync(cancellation).ConfigureAwait(false)
            ),
            "NULL Nicknames descending"
        );
        QueryOracle.SameOrder(
            Ids(Rows.OrderBy(p => p.Discount).ThenBy(p => p.Id)),
            await IdsAsync(patrons.OrderBy(p => p.Discount).ThenBy(p => p.Id), cancellation).ConfigureAwait(false),
            "a nullable decimal ascending"
        );
        QueryOracle.SameOrder(
            Ids(Rows.OrderByDescending(p => p.Discount).ThenBy(p => p.Id)),
            await IdsAsync(patrons.OrderByDescending(p => p.Discount).ThenBy(p => p.Id), cancellation).ConfigureAwait(false),
            "a nullable decimal descending"
        );
        QueryOracle.SameOrder(
            Ids(Rows.OrderBy(p => p.Rank).ThenBy(p => p.Id)),
            await IdsAsync(patrons.OrderBy(p => p.Rank).ThenBy(p => p.Id), cancellation).ConfigureAwait(false),
            "a nullable integer enum ascending"
        );
    }

    // Every length from 0 to 1,024 (MySQL pads each to a power of two, PostgreSQL sends one array): lists with and without
    // nulls over a nullable and a non-nullable column, negated, two lists in one query, and a bulk delete.
    public static async Task Contains_lists(DatabaseServer server, CancellationToken cancellation)
    {
        await using QueryOracle oracle = await QueryOracle.CreateAsync(server, cancellation).ConfigureAwait(false);
        await using QueryShop shop = oracle.Context();
        IQueryable<Patron> patrons = shop.Patrons.AsNoTracking();
        int[] seeded = [.. Rows.Select(p => p.Id)];
        string[] names = [.. Rows.Select(p => p.Nickname ?? p.Name).Distinct()];
        for (int length = 0; length <= 1024; length++)
        {
            // Every other element names a seeded row, so the lengths match different rows.
            int[] ids = [.. Enumerable.Range(0, length).Select(i => i % 2 == 0 ? seeded[i / 2 % seeded.Length] : -i)];
            string?[] withNulls = [.. Enumerable.Range(0, length).Select(i => i % 3 == 2 ? null : names[i % names.Length])];
            string?[] withoutNulls = [.. withNulls.Where(name => name is not null)];
            int[] ages = [.. Enumerable.Range(0, length / 3).Select(i => Rows[i % Rows.Count].Age + (i % 2))];
            string what = $"a list of {length}";

            QueryOracle.SameRows(
                Ids(Rows.Where(p => ids.Contains(p.Id))),
                await IdsAsync(patrons.Where(p => ids.Contains(p.Id)), cancellation).ConfigureAwait(false),
                what + " over Id"
            );
            QueryOracle.SameRows(
                Ids(Rows.Where(p => withNulls.Contains(p.Nickname))),
                await IdsAsync(patrons.Where(p => withNulls.Contains(p.Nickname)), cancellation).ConfigureAwait(false),
                what + " with nulls over Nickname"
            );
            QueryOracle.SameRows(
                Ids(Rows.Where(p => !withoutNulls.Contains(p.Nickname))),
                await IdsAsync(patrons.Where(p => !withoutNulls.Contains(p.Nickname)), cancellation).ConfigureAwait(false),
                what + " without nulls, negated, over Nickname"
            );
            QueryOracle.SameRows(
                Ids(Rows.Where(p => withNulls.Contains(p.Name))),
                await IdsAsync(patrons.Where(p => withNulls.Contains(p.Name)), cancellation).ConfigureAwait(false),
                what + " with nulls over Name"
            );
            QueryOracle.SameRows(
                Ids(Rows.Where(p => ids.Contains(p.Id) || ages.Contains(p.Age))),
                await IdsAsync(patrons.Where(p => ids.Contains(p.Id) || ages.Contains(p.Age)), cancellation)
                    .ConfigureAwait(false),
                what + " and a list of " + ages.Length
            );
        }

        int[] doomed = [.. seeded.Where((_, i) => i % 3 == 0), -1, -2];
        int deleted = await shop.Patrons.Where(p => doomed.Contains(p.Id)).ExecuteDeleteAsync(cancellation).ConfigureAwait(false);
        Check.Equal(Rows.Count(p => doomed.Contains(p.Id)), deleted, "rows the list deleted");
        QueryOracle.SameRows(
            Ids(Rows.Where(p => !doomed.Contains(p.Id))),
            await IdsAsync(patrons, cancellation).ConfigureAwait(false),
            "rows after the delete"
        );
    }

    // One captured value, and one captured list, each used twice: MySQL binds a placeholder per occurrence.
    public static async Task Captured_value_twice(DatabaseServer server, CancellationToken cancellation)
    {
        await using QueryOracle oracle = await QueryOracle.CreateAsync(server, cancellation).ConfigureAwait(false);
        await using QueryShop shop = oracle.Context();
        IQueryable<Patron> patrons = shop.Patrons;
        int bound = Rows[Rows.Count / 2].Age;
        int[] ids = [.. Rows.Where((_, i) => i % 2 == 0).Select(p => p.Age)];

        QueryOracle.SameRows(
            Ids(Rows.Where(p => p.Age >= bound && p.Units < bound + p.Age)),
            await IdsAsync(patrons.Where(p => p.Age >= bound && p.Units < bound + p.Age), cancellation).ConfigureAwait(false),
            "a value compared twice"
        );
        QueryOracle.SameRows(
            Rows.Where(p => p.Age != bound).Select(p => p.Age - bound),
            await patrons.Where(p => p.Age != bound).Select(p => p.Age - bound).ToListAsync(cancellation).ConfigureAwait(false),
            "a value in the projection and the filter"
        );
        QueryOracle.SameRows(
            Ids(Rows.Where(p => ids.Contains(p.Age) || ids.Contains(p.Id))),
            await IdsAsync(patrons.Where(p => ids.Contains(p.Age) || ids.Contains(p.Id)), cancellation).ConfigureAwait(false),
            "a list tested twice"
        );
    }

    private static Expression<Func<Patron, bool>> AgeAbove(int min) => p => p.Age > min;

    private static IEnumerable<int> Ids(IEnumerable<Patron> rows) => rows.Select(p => p.Id);

    private static IEnumerable<int> NullIds(IEnumerable<Patron> rows) => rows.Select(p => p.Nickname is null ? p.Id : 0);

    private static async Task<List<int>> IdsAsync(IQueryable<Patron> query, CancellationToken cancellation) =>
        [.. Ids(await query.ToListAsync(cancellation).ConfigureAwait(false))];
}
#endif
