#if DATA_DRIVER_POSTGRES || DATA_DRIVER_MYSQL || DATA_DRIVER_SQLSERVER
using Darkraise.Data.Testing.Behaviour.Orm;
using Darkraise.Logging;
using Led = Darkraise.Data.Testing.Model.Grouping;

namespace Darkraise.Data.Testing.Query;

/// <summary>
/// A server scope holding the ledger model's tables and the view <c>OrderView</c>, seeded through a context with the same rows
/// this oracle holds in memory with their navigations set, for the grouping, set operation and subquery rows to compare
/// with LINQ to Objects. The rows hold a customer with no order, one with exactly one and one with four; orders with no
/// customer; duplicate and NULL notes; a total held twice by one customer; instants 30 minutes either side of a UTC
/// midnight, on a Sunday, with fractional seconds, in two years and three months; an order whose customer is its backup
/// and one with neither.
/// </summary>
public sealed class LedgerOracle : IAsyncDisposable
{
#if DATA_DRIVER_POSTGRES
    private const string OfflineConnection = "Host=localhost;Username=none;Database=none";
#endif

    private LedgerOracle(ServerScope scope)
    {
        Scope = scope;
        Customers =
        [
            new()
            {
                Id = 1,
                Name = "Ann",
                MinTotal = 20m,
            },
            new()
            {
                Id = 2,
                Name = "Bob",
                MinTotal = 10m,
            },
            new()
            {
                Id = 3,
                Name = "Cid",
                MinTotal = 0m,
            },
            new()
            {
                Id = 4,
                Name = "Dee",
                MinTotal = 30m,
            },
        ];
        // (customer, backup, total, placed on in UTC, status, note)
        (int? Customer, int? Backup, decimal Total, DateTime PlacedOn, Led.OrderStatus Status, string? Note)[] orders =
        [
            (1, null, 25m, Utc(2025, 3, 1, 23, 30), Led.OrderStatus.Open, "rush"),
            (1, 1, 25m, Utc(2025, 3, 2, 0, 30), Led.OrderStatus.Paid, "rush"),
            (1, 2, 40m, Utc(2025, 1, 15, 10, 15).AddTicks(305_123_450), Led.OrderStatus.Void, null),
            (1, null, 5.5m, Utc(2026, 12, 1, 8, 0), Led.OrderStatus.Paid, null),
            (2, null, 12m, Utc(2026, 1, 20, 14, 45).AddTicks(105_000_000), Led.OrderStatus.Open, "gift"),
            (null, null, 30m, Utc(2026, 12, 5, 18, 0), Led.OrderStatus.Open, null),
            (null, 4, 8m, Utc(2025, 1, 31, 0, 0).AddTicks(10), Led.OrderStatus.Paid, "gift"),
            (4, null, 60m, Utc(2026, 3, 10, 12, 0), Led.OrderStatus.Paid, "late"),
            (4, 1, 45m, Utc(2026, 3, 11, 23, 59).AddTicks(599_999_990), Led.OrderStatus.Void, null),
        ];
        // MySQL's datetime(6) and SQL Server's datetime2 columns hold UTC: the wall clock goes in as the same value of Kind Utc.
        DateTimeKind wallClockKind = scope.By(
            postgres: DateTimeKind.Unspecified,
            mysql: DateTimeKind.Utc,
            sqlserver: DateTimeKind.Utc
        );
        Orders =
        [
            .. orders.Select(
                (o, i) =>
                    new Led.Order
                    {
                        Id = i + 1,
                        CustomerId = o.Customer,
                        Customer = o.Customer is { } c ? Customers[c - 1] : null,
                        BackupId = o.Backup,
                        Backup = o.Backup is { } b ? Customers[b - 1] : null,
                        Total = o.Total,
                        PlacedOn = o.PlacedOn,
                        LocalStamp = DateTime.SpecifyKind(o.PlacedOn.AddHours(7), wallClockKind),
                        Stamped = new DateTimeOffset(o.PlacedOn),
                        Day = DateOnly.FromDateTime(o.PlacedOn),
                        At = TimeOnly.FromDateTime(o.PlacedOn),
                        Status = o.Status,
                        Note = o.Note,
                        Reference = new Guid($"00000000-0000-4000-8000-{i + 1:D12}"),
                    }
            ),
        ];
        foreach (Led.Order order in Orders)
            order.Customer?.Orders.Add(order);
        // (order, quantity, price)
        (int Order, int Quantity, decimal Price)[] lines =
        [
            (1, 2, 10m),
            (1, 1, 5m),
            (2, 5, 5m),
            (3, 1, 40m),
            (3, 3, 0m),
            (3, 2, 0.25m),
            (5, 4, 3m),
            (8, 6, 10m),
            (8, 1, 0m),
        ];
        Lines =
        [
            .. lines.Select(
                (l, i) =>
                    new Led.Line
                    {
                        Id = i + 1,
                        OrderId = l.Order,
                        Order = Orders[l.Order - 1],
                        Quantity = l.Quantity,
                        Price = l.Price,
                    }
            ),
        ];
        foreach (Led.Line line in Lines)
            line.Order.Lines.Add(line);
    }

    /// <summary>The scope the tables are in.</summary>
    public ServerScope Scope { get; }

    /// <summary>The seeded customers, with their orders.</summary>
    public IReadOnlyList<Led.Customer> Customers { get; }

    /// <summary>The seeded orders, with their customers, backups and lines.</summary>
    public IReadOnlyList<Led.Order> Orders { get; }

    /// <summary>The seeded lines, with their orders.</summary>
    public IReadOnlyList<Led.Line> Lines { get; }

    /// <summary>Creates the scope, its tables and the view, and saves every seeded row.</summary>
    public static async Task<LedgerOracle> CreateAsync(DatabaseServer server, CancellationToken cancellationToken)
    {
        var oracle = new LedgerOracle(await ServerScope.OpenAsync(server, cancellationToken).ConfigureAwait(false));
        try
        {
            await oracle.SeedAsync(cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            await oracle.DisposeAsync().ConfigureAwait(false);
            throw;
        }
        return oracle;
    }

    /// <summary>A new ledger context over the scope, with a log when given.</summary>
    public Led.LedgerContext Ledger(ISimpleLogger? log = null) =>
        new(
            Scope.Options<Led.LedgerContext>(builder =>
            {
                if (log is not null)
                    builder.UseLogger(log);
            })
        );

#if DATA_DRIVER_POSTGRES
    /// <summary>A PostgreSQL ledger context that never connects, for the golden tests.</summary>
    public static Led.LedgerContext Offline() =>
        new(new DbContextOptionsBuilder<Led.LedgerContext>().UsePostgres(OfflineConnection).Options);
#endif

    /// <summary>The same elements, each as many times, in any order.</summary>
    public static void SameRows<T>(IEnumerable<T> expected, IEnumerable<T> actual, string what) =>
        QueryOracle.SameRows(expected, actual, what);

    /// <summary>The same elements in the same order.</summary>
    public static void SameOrder<T>(IEnumerable<T> expected, IEnumerable<T> actual, string what) =>
        QueryOracle.SameOrder(expected, actual, what);

    public ValueTask DisposeAsync() => Scope.DisposeAsync();

    private static DateTime Utc(int year, int month, int day, int hour, int minute) =>
        new(year, month, day, hour, minute, 0, DateTimeKind.Utc);

    private async Task SeedAsync(CancellationToken cancellation)
    {
        await using (Led.LedgerContext ledger = Ledger())
        {
            await ledger.Database.EnsureCreatedAsync(cancellation).ConfigureAwait(false);
            ledger.Customers.AddRange(Customers);
            ledger.Orders.AddRange(Orders);
            ledger.Lines.AddRange(Lines);
            await ledger.SaveChangesAsync(cancellation).ConfigureAwait(false);
        }
        await Scope
            .ExecuteAsync(
                Scope.Ddl(
                    "CREATE VIEW \"OrderView\" AS SELECT \"Id\", \"Total\" FROM \"Order\"",
                    "CREATE VIEW `OrderView` AS SELECT `Id`, `Total` FROM `Order`",
                    "CREATE VIEW [OrderView] AS SELECT [Id], [Total] FROM [Order]"
                ),
                cancellation
            )
            .ConfigureAwait(false);
    }
}
#endif
