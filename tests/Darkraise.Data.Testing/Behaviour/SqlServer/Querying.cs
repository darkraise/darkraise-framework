#if DATA_DRIVER_SQLSERVER
using Darkraise.Data.Testing.Behaviour.Orm;

namespace Darkraise.Data.Testing.Behaviour.SqlServer;

// Lists on both sides of the most parameters a statement takes, paging by nothing, and decimals.
public static class Querying
{
    // Projections by constructor: an anonymous type raises the trim warning IL2026 in the NativeAOT host.
    private sealed record KeyedCount(bool Key, int Count);

    private sealed record CountAndSum(int Count, int Sum);

    private sealed record Nullables(
        string? Text,
        byte[]? Bytes,
        DateTime? At,
        int? Number,
        Guid? Unique,
        decimal? Exact,
        bool? Flag
    );

    private sealed record PageOfBooks(int Count, bool Any, List<int> Books);

    private sealed record Computed(
        decimal Price,
        decimal Columns,
        decimal Nine,
        decimal Longer,
        decimal Quotient,
        decimal Sum,
        decimal Difference
    );

    private const int MostParameters = 2098;

    private static readonly DateTime Start = new(2026, 12, 17, 1, 2, 3, DateTimeKind.Utc);

    // A4: each list is compared with LINQ to Objects over the rows as the server holds them.
    public static Task Sqlserver_contains_lists(DatabaseServer server, CancellationToken cancellation) =>
        Strings.InBothCollationsAsync(server, scope => ListsAsync(scope, cancellation), cancellation);

    private static async Task ListsAsync(ServerScope scope, CancellationToken cancellation)
    {
        bool binary = !scope.DatabaseName.EndsWith("_ci", StringComparison.Ordinal);
        await using var context = new KindContext(scope.Options<KindContext>());
        await context.Database.EnsureCreatedAsync(cancellation).ConfigureAwait(false);
        context.AddRange(Enumerable.Range(1, 8).Select(Row));
        await context.SaveChangesAsync(cancellation).ConfigureAwait(false);
        IQueryable<Kinds> source = context.Set<Kinds>().AsNoTracking();
        List<Kinds> rows = await source.OrderBy(k => k.Id).ToListAsync(cancellation).ConfigureAwait(false);

        await SameAsync("string", k => k.Name, i => "n" + i, (q, l) => q.Where(k => l.Contains(k.Name))).ConfigureAwait(false);
        await SameAsync("a long string", k => k.Text, i => "t" + i, (q, l) => q.Where(k => l.Contains(k.Text)))
            .ConfigureAwait(false);
        await SameAsync("varchar", k => k.Code, i => "n" + i, (q, l) => q.Where(k => l.Contains(k.Code))).ConfigureAwait(false);
        await SameAsync(
                "varchar with its collation",
                k => k.Collated,
                i => "n" + i,
                (q, l) => q.Where(k => l.Contains(k.Collated))
            )
            .ConfigureAwait(false);
        await SameAsync("string?", k => k.Nick, i => "n" + i, (q, l) => q.Where(k => l.Contains(k.Nick))).ConfigureAwait(false);

        // No collation decides the other kinds' comparisons.
        if (binary)
            await OthersAsync().ConfigureAwait(false);
        await PlacesAsync(context, rows, cancellation).ConfigureAwait(false);

        async Task OthersAsync()
        {
            await SameAsync("bool", k => k.Flag, i => true, (q, l) => q.Where(k => l.Contains(k.Flag))).ConfigureAwait(false);
            await SameAsync("short", k => k.Small, i => (short)(i + 100), (q, l) => q.Where(k => l.Contains(k.Small)))
                .ConfigureAwait(false);
            await SameAsync("int", k => k.Id, i => i + 100, (q, l) => q.Where(k => l.Contains(k.Id))).ConfigureAwait(false);
            await SameAsync("long", k => k.Big, i => i - (1L << 40), (q, l) => q.Where(k => l.Contains(k.Big)))
                .ConfigureAwait(false);
            await SameAsync("float", k => k.Real, i => i + 0.1f, (q, l) => q.Where(k => l.Contains(k.Real)))
                .ConfigureAwait(false);
            await SameAsync("double", k => k.Doubled, i => i / 7d * 1e200, (q, l) => q.Where(k => l.Contains(k.Doubled)))
                .ConfigureAwait(false);
            await SameAsync("decimal", k => k.Exact, Fine, (q, l) => q.Where(k => l.Contains(k.Exact))).ConfigureAwait(false);
            // Rounded to the column's two decimals, every filler would match row 3, which no list holds.
            await SameAsync(
                    "decimal(18,2)",
                    k => k.Price,
                    i => 3.01m + ((i + 1) / 10_000_000m),
                    (q, l) => q.Where(k => l.Contains(k.Price))
                )
                .ConfigureAwait(false);
            await SameAsync(
                    "byte[]",
                    k => Convert.ToHexString(k.Bytes),
                    i => Convert.ToHexString(BitConverter.GetBytes(i + 100)),
                    (q, l) =>
                    {
                        List<byte[]?> bytes = l.ConvertAll(hex => hex is null ? null : Convert.FromHexString(hex));
                        return q.Where(k => bytes.Contains(k.Bytes));
                    }
                )
                .ConfigureAwait(false);
            await SameAsync("Guid", k => k.Unique, i => Number(i + 100), (q, l) => q.Where(k => l.Contains(k.Unique)))
                .ConfigureAwait(false);
            await SameAsync("DateOnly", k => k.Day, i => DateOnly.MinValue.AddDays(i), (q, l) => q.Where(k => l.Contains(k.Day)))
                .ConfigureAwait(false);
            await SameAsync("TimeOnly", k => k.Clock, i => new TimeOnly(i + 1), (q, l) => q.Where(k => l.Contains(k.Clock)))
                .ConfigureAwait(false);
            await SameAsync("TimeSpan", k => k.Span, i => new TimeSpan(i + 1), (q, l) => q.Where(k => l.Contains(k.Span)))
                .ConfigureAwait(false);
            await SameAsync("DateTime", k => k.At, i => Start.AddTicks(i + 1), (q, l) => q.Where(k => l.Contains(k.At)))
                .ConfigureAwait(false);
            // Rounded to the column's three decimals, every filler would match row 3, which no list holds.
            await SameAsync(
                    "datetime2(3)",
                    k => k.Coarse,
                    i => Start.AddMilliseconds(2).AddTicks(i % 4000 + 1),
                    (q, l) => q.Where(k => l.Contains(k.Coarse))
                )
                .ConfigureAwait(false);
            await SameAsync(
                    "datetime",
                    k => k.Legacy,
                    i => new DateTime(1990, 1, 1).AddDays(i),
                    (q, l) => q.Where(k => l.Contains(k.Legacy))
                )
                .ConfigureAwait(false);
            await SameAsync(
                    "DateTimeOffset",
                    k => k.Offset,
                    i => new DateTimeOffset(Start).ToOffset(TimeSpan.FromHours(i % 14)).AddTicks(i + 1),
                    (q, l) => q.Where(k => l.Contains(k.Offset))
                )
                .ConfigureAwait(false);
            await SameAsync("an enum", k => k.Level, i => (Level)(i + 100), (q, l) => q.Where(k => l.Contains(k.Level)))
                .ConfigureAwait(false);
            await SameAsync("int?", k => k.Maybe, i => i + 100, (q, l) => q.Where(k => l.Contains(k.Maybe)))
                .ConfigureAwait(false);
            await SameAsync("int? not in", k => k.Maybe, i => i + 100, (q, l) => q.Where(k => !l.Contains(k.Maybe)), not: true)
                .ConfigureAwait(false);

            // No one decimal type holds both ends of C#'s range.
            decimal[] ends = [decimal.MaxValue, 0.0000000000000000000000000001m, 12345678901.0000000001m];
            List<decimal> wide = [.. ends, rows[0].Exact, .. Enumerable.Range(0, MostParameters).Select(Fine)];
            Check.Equal(
                1,
                await source.CountAsync(k => wide.Contains(k.Exact), cancellation).ConfigureAwait(false),
                "rows in a long list with the ends of decimal's range"
            );
        }

        async Task SameAsync<T>(
            string what,
            Func<Kinds, T> read,
            Func<int, T> filler,
            Func<IQueryable<Kinds>, List<T>, IQueryable<Kinds>> query,
            bool not = false
        )
        {
            foreach (int length in new[] { 0, 1, MostParameters, MostParameters + 1, 10_000 })
            {
                foreach (bool withNull in new[] { false, true })
                {
                    if (withNull && default(T) is not null)
                        continue;
                    // Every other row's value, the last one at the list's end.
                    List<T> list =
                    [
                        .. rows.Where(row => row.Id % 2 == 0).Select(read).Take(Math.Max(0, length - 1)),
                        .. Enumerable.Range(0, length).Select(filler),
                    ];
                    list.RemoveRange(length, list.Count - length);
                    if (length > 0)
                        list[^1] = read(rows[0]);
                    if (withNull)
                        list.Add(default!);
                    List<int> found = await query(source, list)
                        .OrderBy(k => k.Id)
                        .Select(k => k.Id)
                        .ToListAsync(cancellation)
                        .ConfigureAwait(false);
                    int[] expected = [.. rows.Where(row => list.Contains(read(row)) != not).Select(row => row.Id)];
                    Check.True(
                        found.SequenceEqual(expected),
                        $"{what}, {length} values{(withNull ? " and a null" : "")}: expected {string.Join(' ', expected)}, actual {string.Join(' ', found)}"
                    );
                }
            }
        }
    }

    // A long list wherever a short one may stand: its text holds a subquery, which T-SQL refuses in some of these places.
    private static async Task PlacesAsync(KindContext context, List<Kinds> rows, CancellationToken cancellation)
    {
        IQueryable<Kinds> source = context.Set<Kinds>();
        foreach (int length in new[] { 10, MostParameters + 1 })
        {
            string what = $"{length} values";
            List<int> ids = [2, 3, 5, .. Enumerable.Range(100, length)];
            List<string> names = [rows[1].Name, rows[4].Name, .. Enumerable.Range(0, length / 2).Select(i => "x" + i)];
            int above = 2;
            Check.Equal(
                "5",
                string.Join(
                    ' ',
                    await source
                        .Where(k => ids.Contains(k.Id) && names.Contains(k.Name) && k.Id > above)
                        .Select(k => k.Id)
                        .ToListAsync(cancellation)
                        .ConfigureAwait(false)
                ),
                $"{what}: two lists and a value"
            );
            Check.Equal(
                "2 5",
                string.Join(
                    ' ',
                    await source
                        .Where(k => ids.Contains(k.Id) && (names.Contains(k.Name) || names.Contains(k.Code)))
                        .OrderBy(k => k.Id)
                        .Select(k => k.Id)
                        .ToListAsync(cancellation)
                        .ConfigureAwait(false)
                ),
                $"{what}: one list read twice"
            );
            var keyed = await source
                .GroupBy(k => ids.Contains(k.Id))
                .Select(g => new KeyedCount(g.Key, g.Count()))
                .OrderBy(g => g.Count)
                .ToListAsync(cancellation)
                .ConfigureAwait(false);
            Check.Equal("True:3 False:5", string.Join(' ', keyed.Select(g => $"{g.Key}:{g.Count}")), $"{what}: a grouping key");
            var counted = await source
                .GroupBy(k => k.Flag)
                .OrderBy(g => g.Key)
                .Select(g => new CountAndSum(g.Count(k => ids.Contains(k.Id)), g.Sum(k => ids.Contains(k.Id) ? k.Id : 0)))
                .ToListAsync(cancellation)
                .ConfigureAwait(false);
            Check.Equal("2:8 1:2", string.Join(' ', counted.Select(g => $"{g.Count}:{g.Sum}")), $"{what}: aggregates");
            Check.Equal(
                3,
                await source.SumAsync(k => ids.Contains(k.Id) ? 1 : 0, cancellation).ConfigureAwait(false),
                $"{what}: a sum"
            );
            Check.Equal(
                "2 3 5 1 4 6 7 8",
                string.Join(
                    ' ',
                    await source
                        .OrderByDescending(k => ids.Contains(k.Id))
                        .ThenBy(k => k.Id)
                        .Select(k => k.Id)
                        .ToListAsync(cancellation)
                        .ConfigureAwait(false)
                ),
                $"{what}: an ordering"
            );
            Check.Equal(
                3,
                await source
                    .Where(k => ids.Contains(k.Id))
                    .ExecuteUpdateAsync(set => set.SetProperty(k => k.Nick, "listed"), cancellation)
                    .ConfigureAwait(false),
                $"{what}: a bulk update"
            );
            Check.Equal(
                3,
                await source.CountAsync(k => k.Nick == "listed", cancellation).ConfigureAwait(false),
                $"{what}: the rows it changed"
            );
            await source
                .ExecuteUpdateAsync(set => set.SetProperty(k => k.Nick, (string?)null), cancellation)
                .ConfigureAwait(false);
        }

        List<int> gone = [1, 8, .. Enumerable.Range(100, 10_000)];
        Check.Equal(
            2,
            await source.Where(k => gone.Contains(k.Id)).ExecuteDeleteAsync(cancellation).ConfigureAwait(false),
            "a bulk delete by a long list"
        );
    }

    // Each column of a set operation has one type: a null beside a column, and columns of two lengths or scales.
    public static Task Sqlserver_set_operations(DatabaseServer server, CancellationToken cancellation) =>
        Strings.InBothCollationsAsync(server, scope => SetOperationsAsync(scope, cancellation), cancellation);

    private static async Task SetOperationsAsync(ServerScope scope, CancellationToken cancellation)
    {
        await using var context = new KindContext(scope.Options<KindContext>());
        await context.Database.EnsureCreatedAsync(cancellation).ConfigureAwait(false);
        Kinds row = Row(3);
        context.Add(row);
        await context.SaveChangesAsync(cancellation).ConfigureAwait(false);
        IQueryable<Kinds> source = context.Set<Kinds>();

        var nulls = await source
            .Select(k => new Nullables(k.Text, k.Bytes, k.At, k.Id, k.Unique, k.Exact, k.Flag))
            .Concat(
                source.Select(k => new Nullables(
                    k.Id < 0 ? k.Text : null,
                    k.Id < 0 ? k.Bytes : null,
                    k.Id < 0 ? k.At : null,
                    k.Id < 0 ? k.Id : null,
                    k.Id < 0 ? k.Unique : null,
                    k.Id < 0 ? k.Exact : null,
                    k.Id < 0 ? k.Flag : null
                ))
            )
            .OrderByDescending(k => k.Number)
            .ToListAsync(cancellation)
            .ConfigureAwait(false);
        Check.Equal(2, nulls.Count, "rows of a concatenation with nulls");
        var full = nulls[0];
        Check.Equal(
            (row.Text, 3, (DateTime?)row.At, (int?)3, (Guid?)row.Unique, (decimal?)row.Exact, (bool?)false),
            (full.Text, full.Bytes?.Length, full.At, full.Number, full.Unique, full.Exact, full.Flag),
            "the row of values"
        );
        Check.True(nulls[1] is { Text: null, Bytes: null, At: null, Number: null, Exact: null, Flag: null }, "the row of nulls");

        List<string> texts = await source
            .Select(k => k.Name)
            .Union(source.Select(k => k.Text))
            .ToListAsync(cancellation)
            .ConfigureAwait(false);
        Check.True(texts.Order(StringComparer.Ordinal).SequenceEqual([row.Name, row.Text]), "texts of two lengths");
        List<decimal> numbers = await source
            .Select(k => k.Price)
            .Union(source.Select(k => k.Exact))
            .ToListAsync(cancellation)
            .ConfigureAwait(false);
        Check.True(numbers.Order().SequenceEqual([row.Price, row.Exact]), "decimals of two scales");
    }

    // FETCH refuses 0 rows, and smalldatetime rounds a parameter cast to it.
    public static Task Sqlserver_paging(DatabaseServer server, CancellationToken cancellation) =>
        Strings.InBothCollationsAsync(server, scope => PagingAsync(scope, cancellation), cancellation);

    private static async Task PagingAsync(ServerScope scope, CancellationToken cancellation)
    {
        await using var context = new PageContext(scope.Options<PageContext>());
        await context.Database.EnsureCreatedAsync(cancellation).ConfigureAwait(false);
        var minute = new DateTime(2026, 12, 17, 10, 11, 0);
        for (int i = 1; i <= 3; i++)
        {
            context.Add(
                new Shelf
                {
                    Id = i,
                    Stamped = minute.AddMinutes(i),
                    Books = [.. Enumerable.Range(1, 4).Select(n => new Book { Id = (i * 10) + n })],
                }
            );
        }
        await context.SaveChangesAsync(cancellation).ConfigureAwait(false);

        IQueryable<Shelf> shelves = context.Set<Shelf>().AsNoTracking().OrderBy(s => s.Id);
        foreach ((int skip, int take) in new[] { (1, 0), (1, -1), (0, 0), (0, -1), (1, 1), (1, 10), (9, 1), (-1, 2) })
        {
            string what = $"Skip({skip}).Take({take})";
            int[] ids = [1, 2, 3];
            string expected = string.Join(' ', ids.Skip(skip).Take(take));
            Check.Equal(expected, Ids(await shelves.Skip(skip).Take(take).ToListAsync(cancellation).ConfigureAwait(false)), what);
            List<Shelf> unordered = await context
                .Set<Shelf>()
                .AsNoTracking()
                .Skip(skip)
                .Take(take)
                .ToListAsync(cancellation)
                .ConfigureAwait(false);
            Check.Equal(ids.Skip(skip).Take(take).Count(), unordered.Count, $"{what} without an order");
            Check.Equal(
                ids.Skip(skip).Take(take).Count(),
                await shelves.Skip(skip).Take(take).CountAsync(cancellation).ConfigureAwait(false),
                $"{what}, counted"
            );
            foreach (bool split in new[] { false, true })
            {
                IQueryable<Shelf> including = shelves.Include(s => s.Books).Skip(skip).Take(take);
                List<Shelf> read = await (split ? including.AsSplitQuery() : including.AsSingleQuery())
                    .ToListAsync(cancellation)
                    .ConfigureAwait(false);
                Check.Equal(expected, Ids(read), $"{what} with {(split ? "a split" : "an")} Include");
                Check.True(read.All(s => s.Books.Count == 4), $"{what}: the books of each shelf, split {split}");
            }

            int[] books = [.. Enumerable.Range(11, 4).Skip(skip).Take(take)];
            var first = await shelves
                .Where(s => s.Id == 1)
                .Select(s => new PageOfBooks(
                    s.Books.OrderBy(b => b.Id).Skip(skip).Take(take).Count(),
                    s.Books.OrderBy(b => b.Id).Skip(skip).Take(take).Any(),
                    s.Books.OrderBy(b => b.Id).Skip(skip).Take(take).Select(b => b.Id).ToList()
                ))
                .SingleAsync(cancellation)
                .ConfigureAwait(false);
            Check.Equal((books.Length, books.Length > 0), (first.Count, first.Any), $"{what} in a subquery");
            Check.Equal(string.Join(' ', books), string.Join(' ', first.Books), $"{what} in a collection");
            List<int> paged = await shelves
                .SelectMany(s => s.Books.OrderBy(b => b.Id).Skip(skip).Take(take), (s, b) => b.Id)
                .ToListAsync(cancellation)
                .ConfigureAwait(false);
            Check.Equal(books.Length * 3, paged.Count, $"{what} in a SelectMany");
        }

        Check.Equal(
            0,
            await shelves.Select(s => s.Id).Distinct().Skip(1).Take(0).CountAsync(cancellation).ConfigureAwait(false),
            "a distinct select paged by nothing"
        );

        int[] many = [1, 3, .. Enumerable.Range(100, 10_000)];
        List<Shelf> listed = await shelves
            .Where(s => many.Contains(s.Id))
            .Include(s => s.Books)
            .AsSplitQuery()
            .ToListAsync(cancellation)
            .ConfigureAwait(false);
        Check.Equal("1 3", Ids(listed), "a split query filtered by a long list");
        Check.True(listed.All(s => s.Books.Count == 4), "the books of each shelf a long list names");

        // 40 seconds round up to the next minute, 10 down to this one.
        DateTime late = minute.AddMinutes(1).AddSeconds(40);
        DateTime early = minute.AddMinutes(2).AddSeconds(10);
        Check.Equal(
            "2 3",
            Ids(await shelves.Where(s => s.Stamped > late).ToListAsync(cancellation).ConfigureAwait(false)),
            "a range over a smalldatetime column, from 40 seconds past a minute"
        );
        Check.Equal(
            "1 2",
            Ids(await shelves.Where(s => s.Stamped < early).ToListAsync(cancellation).ConfigureAwait(false)),
            "a range over a smalldatetime column, to 10 seconds past a minute"
        );
        DateTime exact = minute.AddMinutes(2);
        Check.Equal(
            "2",
            Ids(await shelves.Where(s => s.Stamped == exact).ToListAsync(cancellation).ConfigureAwait(false)),
            "equality with a smalldatetime column"
        );
    }

    private static string Ids(IEnumerable<Shelf> shelves) => string.Join(' ', shelves.Select(s => s.Id));

    // A14, owner decision 2: a decimal without a type is stored with 18 decimals, and the server keeps at least 6 in a
    // product or quotient of two such columns, 8 against a value of up to 9 digits.
    public static async Task Sqlserver_values_decimals(DatabaseServer server, CancellationToken cancellation)
    {
        await using ServerScope scope = await ServerScope.OpenAsync(server, cancellation).ConfigureAwait(false);
        await using var context = new AmountContext(scope.Options<AmountContext>());
        await context.Database.EnsureCreatedAsync(cancellation).ConfigureAwait(false);
        decimal left = 1234567.123456789012345678m;
        decimal right = 2.987654321098765432m;
        decimal price = 12.3456m;
        context.Add(
            new Amount
            {
                Id = 1,
                Left = left,
                Right = right,
                Price = price,
                Product = 1.005m,
            }
        );
        await context.SaveChangesAsync(cancellation).ConfigureAwait(false);
        IQueryable<Amount> amounts = context.Set<Amount>().AsNoTracking();

        Amount stored = await amounts.SingleAsync(a => a.Left == left, cancellation).ConfigureAwait(false);
        Check.Equal((left, right, 1.005m), (stored.Left, stored.Right, stored.Product), "values of 18 decimals read back");

        decimal percent = 1.005m;
        decimal seven = 1.23456789m;
        decimal ten = 1.0987654321m;
        var computed = await amounts
            .Select(a => new Computed(
                a.Price * percent,
                a.Left * a.Right,
                a.Left * seven,
                a.Left * ten,
                a.Left / a.Right,
                a.Left + a.Right,
                a.Left - a.Right
            ))
            .SingleAsync(cancellation)
            .ConfigureAwait(false);
        Check.Equal(price * percent, computed.Price, "a decimal(18,4) column times 1.005");
        Check.Equal(left + right, computed.Sum, "a sum keeps every decimal");
        Check.Equal(left - right, computed.Difference, "a difference keeps every decimal");
        Within(left * right, computed.Columns, 0.000001m, "the product of two columns");
        Within(left * seven, computed.Nine, 0.00000001m, "a column times a value of 9 digits");
        Within(left * ten, computed.Longer, 0.000001m, "a column times a value of 11 digits");
        Within(left / right, computed.Quotient, 0.000001m, "the quotient of two columns");

        await context
            .Set<Amount>()
            .ExecuteUpdateAsync(set => set.SetProperty(a => a.Product, a => a.Left * seven), cancellation)
            .ConfigureAwait(false);
        Within(
            left * seven,
            await amounts.Select(a => a.Product).SingleAsync(cancellation).ConfigureAwait(false),
            0.00000001m,
            "a product stored by a bulk update"
        );
        Check.Equal(
            left,
            await amounts.SumAsync(a => a.Left, cancellation).ConfigureAwait(false),
            "the sum of a column keeps every decimal"
        );

        static void Within(decimal expected, decimal actual, decimal tolerance, string what) =>
            Check.True(Math.Abs(expected - actual) <= tolerance, $"{what}: expected {expected}, actual {actual}");
    }

    // Properties whose store type is not their kind's own: the server would compute, read or compare them otherwise.
    public static async Task Sqlserver_values_mapped_types(DatabaseServer server, CancellationToken cancellation)
    {
        await using ServerScope scope = await ServerScope.OpenAsync(server, cancellation).ConfigureAwait(false);
        await using var context = new MappedContext(scope.Options<MappedContext>());
        await context.Database.EnsureCreatedAsync(cancellation).ConfigureAwait(false);
        string body = new('x', 9000);
        var late = new DateTimeOffset(2026, 12, 17, 23, 30, 0, TimeSpan.FromMinutes(330));
        context.AddRange(
            NewMapped(1, 5, 1.25m, 1.3333m, late, body + "1"),
            NewMapped(2, 4, 2.5m, 1.3333m, late.AddDays(1), body + "2"),
            NewMapped(3, 7, 3.75m, 1.3334m, late.AddHours(-1), "short")
        );
        await context.SaveChangesAsync(cancellation).ConfigureAwait(false);
        IQueryable<Mapped> rows = context.Set<Mapped>().AsNoTracking();

        List<int> above = await rows.Where(m => m.Whole / m.Part > 2.1m)
            .OrderBy(m => m.Id)
            .Select(m => m.Id)
            .ToListAsync(cancellation)
            .ConfigureAwait(false);
        Check.Equal("1 3", string.Join(' ', above), "quotients of int columns above 2.1");
        Check.Equal(16m, await rows.SumAsync(m => m.Whole, cancellation).ConfigureAwait(false), "a sum over an int column");
        Near(16m / 3, await rows.AverageAsync(m => m.Whole, cancellation).ConfigureAwait(false), "an average over an int column");
        Check.Equal(7.5m, await rows.SumAsync(m => m.Real, cancellation).ConfigureAwait(false), "a sum over a float column");
        Check.Equal(
            2.5m,
            await rows.AverageAsync(m => m.Real, cancellation).ConfigureAwait(false),
            "an average over a float column"
        );
        Near(4m / 3, await rows.AverageAsync(m => m.Cash, cancellation).ConfigureAwait(false), "an average over a money column");
        decimal ends = await rows.GroupBy(m => m.Part)
            .Select(g => g.Max(m => m.Whole) / g.Min(m => m.Part))
            .SingleAsync(cancellation)
            .ConfigureAwait(false);
        Check.Equal(3.5m, ends, "a quotient of two aggregates over int columns");
        // Row 3's value is money, the others' have more decimals than money holds.
        decimal rate = 1.00001m;
        Check.Equal(
            1.3333m * rate * 2 + 1.3334m,
            await rows.Select(m => new Chosen(m.Id, m.Id == 3 ? m.Cash : m.Cash * rate))
                .Distinct()
                .SumAsync(c => c.Value, cancellation)
                .ConfigureAwait(false),
            "a sum over a money column or its product"
        );
        decimal half = 0.5m;
        Check.Equal(
            11.5m,
            await rows.Select(m => new Chosen(m.Id, m.Id == 1 ? half : m.Whole))
                .Distinct()
                .SumAsync(c => c.Value, cancellation)
                .ConfigureAwait(false),
            "a sum over a value or an int column"
        );

        DateTime day = await rows.Where(m => m.Id == 1).Select(m => m.Seen.Date).SingleAsync(cancellation).ConfigureAwait(false);
        Check.Equal((late.Date, DateTimeKind.Unspecified), (day, day.Kind), "a DateTimeOffset's own date");
        Check.Equal(
            2,
            await rows.CountAsync(m => m.Seen.Date == day, cancellation).ConfigureAwait(false),
            "rows of the date that was read"
        );
        List<DateTime> days = await rows.Select(m => m.Seen.Date)
            .Distinct()
            .OrderBy(d => d)
            .ToListAsync(cancellation)
            .ConfigureAwait(false);
        Check.True(days.SequenceEqual([late.Date, late.Date.AddDays(1)]), $"the distinct dates: {string.Join(' ', days)}");
        List<DateTime> grouped = await rows.GroupBy(m => m.Seen.Date)
            .OrderBy(g => g.Key)
            .Select(g => g.Key)
            .ToListAsync(cancellation)
            .ConfigureAwait(false);
        Check.True(grouped.SequenceEqual(days), $"the grouped dates: {string.Join(' ', grouped)}");
        DateTime last = await rows.MaxAsync(m => m.Seen.Date, cancellation).ConfigureAwait(false);
        Check.True(
            days.Concat(grouped).Append(last).All(d => d.Kind == DateTimeKind.Unspecified),
            "every date read is of unspecified kind"
        );

        // Row 1 is the date, the others are the other branch, whose time of day must survive every form.
        DateTime captured = new(2026, 7, 8, 9, 10, 11, DateTimeKind.Utc);
        DateTime wall = DateTime.SpecifyKind(captured, DateTimeKind.Unspecified);
        await KeepsTimeAsync(rows.Select(m => m.Id == 1 ? m.Seen.Date : m.At), Stamp, "a date or a datetime2")
            .ConfigureAwait(false);
        await KeepsTimeAsync(rows.Select(m => m.Id != 1 ? m.At : m.Seen.Date), Stamp, "a datetime2 or a date")
            .ConfigureAwait(false);
        await KeepsTimeAsync(rows.Select(m => m.Id == 1 ? m.Seen.Date : captured), captured, "a date or a UTC value")
            .ConfigureAwait(false);
        await KeepsTimeAsync(rows.Select(m => m.Id == 1 ? m.Seen.Date : wall), captured, "a date or an unspecified value")
            .ConfigureAwait(false);
        DateTime legacy = DateTime.SpecifyKind(Stamp, DateTimeKind.Unspecified);
        await KeepsTimeAsync(rows.Select(m => m.Id == 1 ? m.Seen.Date : m.Legacy), legacy, "a date or a datetime")
            .ConfigureAwait(false);

        async Task KeepsTimeAsync(IQueryable<DateTime> query, DateTime other, string what)
        {
            IQueryable<DateTime>[] forms =
            [
                query.Distinct(),
                query.OrderBy(d => d).Take(5).Distinct(),
                query.Distinct().OrderBy(d => d).Take(5),
            ];
            List<DateTime> direct = await query.ToListAsync(cancellation).ConfigureAwait(false);
            Check.Equal(3, direct.Count, what + ", selected");
            foreach (IQueryable<DateTime> form in forms)
            {
                List<DateTime> read = await form.ToListAsync(cancellation).ConfigureAwait(false);
                Check.Equal(2, read.Count, what + ", distinct");
                direct.AddRange(read);
            }
            Check.Equal(4, direct.Count(d => d == late.Date), what + ": the dates read");
            Check.Equal(5, direct.Count(d => d == other), what + ": the other values read");
            Check.True(direct.All(d => d.Kind == other.Kind), what + $": every value is of Kind {other.Kind}");
        }

        string wanted = body + "1";
        Check.Equal(
            1,
            await rows.CountAsync(m => m.Body == wanted, cancellation).ConfigureAwait(false),
            "rows equal to a text longer than 8,000 bytes"
        );
        foreach (int length in new[] { 1, MostParameters + 1 })
        {
            string[] bodies = [wanted, .. Enumerable.Range(1, length).Select(i => "n" + i)];
            Check.Equal(
                1,
                await rows.CountAsync(m => bodies.Contains(m.Body), cancellation).ConfigureAwait(false),
                $"rows in a list of {length} texts and a longer one"
            );
        }
        Mapped changed = await context.Set<Mapped>().SingleAsync(m => m.Id == 1, cancellation).ConfigureAwait(false);
        changed.Whole = 6;
        Check.Equal(1, await context.SaveChangesAsync(cancellation).ConfigureAwait(false), "an update checked by the long text");

        static void Near(decimal expected, decimal actual, string what) =>
            Check.True(Math.Abs(expected - actual) <= 0.000001m, $"{what}: expected {expected}, actual {actual}");
    }

    private static readonly DateTime Stamp = new(2026, 5, 6, 13, 14, 15, DateTimeKind.Utc);

    private static Mapped NewMapped(int id, decimal whole, decimal real, decimal cash, DateTimeOffset seen, string body) =>
        new()
        {
            Id = id,
            Whole = whole,
            Part = 2,
            Real = real,
            Cash = cash,
            Seen = seen,
            At = Stamp,
            Legacy = DateTime.SpecifyKind(Stamp, DateTimeKind.Unspecified),
            Body = body,
        };

    private static Kinds Row(int i) =>
        new()
        {
            Id = i,
            Flag = i % 2 == 0,
            Small = (short)-i,
            Big = long.MinValue + i,
            Real = i / 3f,
            Doubled = i / 3d * 1e-200,
            Exact = i + 0.123456789012345678m,
            Price = i + 0.01m,
            Name = "name " + i,
            Text = new string('x', 4000) + i + "\"\\\u0001\ud83d\ude00/é",
            Code = "code" + i,
            Collated = "ключ" + i,
            Bytes = i == 1 ? [] : [.. Enumerable.Range(0, i == 2 ? 9000 : i).Select(b => (byte)b)],
            Unique = Number(i),
            Day = new DateOnly(2026, 12, i),
            Clock = new TimeOnly(23, 59, 59).Add(TimeSpan.FromTicks(i)),
            Span = new TimeSpan(i, 0, 0),
            At = Start.AddTicks(-i),
            Coarse = Start.AddMilliseconds(i - 1),
            Legacy = new DateTime(2026, 12, i, 3, 4, 5).AddMilliseconds(i * 111),
            Offset = new DateTimeOffset(2026, 12, 17, 1, 2, i, TimeSpan.FromMinutes(330)),
            Level = (Level)i,
            Maybe = i is 4 or 5 ? null : i,
            Nick = i is 4 or 5 ? null : "nick" + i,
        };

    private static decimal Fine(int i) => 1 + (i / 1_000_000_000m);

    private static Guid Number(int i) => new(i, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10);

    public enum Level { }

    public sealed class Kinds
    {
        public int Id { get; set; }

        public bool Flag { get; set; }

        public short Small { get; set; }

        public long Big { get; set; }

        public float Real { get; set; }

        public double Doubled { get; set; }

        public decimal Exact { get; set; }

        public decimal Price { get; set; }

        public string Name { get; set; } = "";

        public string Text { get; set; } = "";

        public string Code { get; set; } = "";

        public string Collated { get; set; } = "";

        public byte[] Bytes { get; set; } = [];

        public Guid Unique { get; set; }

        public DateOnly Day { get; set; }

        public TimeOnly Clock { get; set; }

        public TimeSpan Span { get; set; }

        public DateTime At { get; set; }

        public DateTime Coarse { get; set; }

        public DateTime Legacy { get; set; }

        public DateTimeOffset Offset { get; set; }

        public Level Level { get; set; }

        public int? Maybe { get; set; }

        public string? Nick { get; set; }
    }

    public sealed class KindContext(DbContextOptions<KindContext> options) : DbContext(options)
    {
        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            ArgumentNullException.ThrowIfNull(modelBuilder);
            modelBuilder.Entity<Kinds>(kinds =>
            {
                kinds.Property(k => k.Id).ValueGeneratedNever();
                kinds.Property(k => k.Price).HasColumnType("decimal(18,2)");
                kinds.Property(k => k.Name).HasMaxLength(50);
                kinds.Property(k => k.Code).HasColumnType("varchar(20)");
                kinds.Property(k => k.Collated).HasColumnType("varchar(20)").UseCollation("Cyrillic_General_CI_AS");
                kinds.Property(k => k.Coarse).HasColumnType("datetime2(3)");
                kinds.Property(k => k.Legacy).HasColumnType("datetime");
            });
        }
    }

    public sealed class Shelf
    {
        public int Id { get; set; }

        public DateTime Stamped { get; set; }

        public List<Book> Books { get; set; } = [];
    }

    public sealed class Book
    {
        public int Id { get; set; }

        public int ShelfId { get; set; }

        public Shelf? Shelf { get; set; }
    }

    public sealed class PageContext(DbContextOptions<PageContext> options) : DbContext(options)
    {
        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            ArgumentNullException.ThrowIfNull(modelBuilder);
            modelBuilder.Entity<Shelf>(shelf =>
            {
                shelf.Property(s => s.Id).ValueGeneratedNever();
                shelf.Property(s => s.Stamped).HasColumnType("smalldatetime");
            });
            modelBuilder.Entity<Book>().Property(b => b.Id).ValueGeneratedNever();
        }
    }

    public sealed class Amount
    {
        public int Id { get; set; }

        public decimal Left { get; set; }

        public decimal Right { get; set; }

        public decimal Price { get; set; }

        public decimal Product { get; set; }
    }

    private sealed record Chosen(int Id, decimal Value);

    public sealed class Mapped
    {
        public int Id { get; set; }

        public decimal Whole { get; set; }

        public decimal Part { get; set; }

        public decimal Real { get; set; }

        public decimal Cash { get; set; }

        public DateTimeOffset Seen { get; set; }

        public DateTime At { get; set; }

        public DateTime Legacy { get; set; }

        public string Body { get; set; } = "";
    }

    public sealed class MappedContext(DbContextOptions<MappedContext> options) : DbContext(options)
    {
        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            ArgumentNullException.ThrowIfNull(modelBuilder);
            modelBuilder.Entity<Mapped>(mapped =>
            {
                mapped.Property(m => m.Id).ValueGeneratedNever();
                mapped.Property(m => m.Whole).HasColumnType("int");
                mapped.Property(m => m.Part).HasColumnType("int");
                mapped.Property(m => m.Real).HasColumnType("float");
                mapped.Property(m => m.Cash).HasColumnType("money");
                mapped.Property(m => m.Legacy).HasColumnType("datetime");
                mapped
                    .Property(m => m.Body)
                    .HasColumnType("varchar(max)")
                    .UseCollation("Latin1_General_CI_AS")
                    .IsConcurrencyToken();
            });
        }
    }

    public sealed class AmountContext(DbContextOptions<AmountContext> options) : DbContext(options)
    {
        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            ArgumentNullException.ThrowIfNull(modelBuilder);
            modelBuilder.Entity<Amount>(amount =>
            {
                amount.Property(a => a.Id).ValueGeneratedNever();
                amount.Property(a => a.Price).HasColumnType("decimal(18,4)");
            });
        }
    }
}
#endif
