#if DATA_DRIVER_POSTGRES
using Darkraise.Data.Testing.Query;
using Led = Darkraise.Data.Testing.Model.Grouping;

namespace Darkraise.Data.Testing.Behaviour.Postgres;

// Grouping, set operations and subqueries over the ledger model's seeded rows (LedgerOracle), each compared with LINQ to
// Objects over the same rows in memory. The golden SQL of each form is in the core suite's query tests.
public static class GroupingQueries
{
    // The seed reads back member by member, holds every case the later rows rely on, and the view reads its table.
    public static async Task Ledger_seed_round_trips(DatabaseServer server, CancellationToken cancellation)
    {
        await using LedgerOracle oracle = await LedgerOracle.CreateAsync(server, cancellation).ConfigureAwait(false);
        await using Led.LedgerContext ledger = oracle.Ledger();

        List<Led.Order> orders = await ledger.Orders.OrderBy(o => o.Id).ToListAsync(cancellation).ConfigureAwait(false);
        LedgerOracle.SameOrder(oracle.Orders.Select(OrderText), orders.Select(OrderText), "the orders, member by member");
        Check.True(orders.All(o => o.PlacedOn.Kind == DateTimeKind.Utc), "PlacedOn reads back as UTC");
        Check.True(orders.All(o => o.LocalStamp.Kind == DateTimeKind.Unspecified), "LocalStamp reads back unspecified");
        Check.True(orders.All(o => o.Stamped.Offset == TimeSpan.Zero), "Stamped reads back with offset zero");
        Check.True(orders.Any(o => o.Note is null), "a NULL note reads back as null");

        LedgerOracle.SameOrder(
            oracle.Customers.Select(CustomerText),
            (await ledger.Customers.OrderBy(c => c.Id).ToListAsync(cancellation).ConfigureAwait(false)).Select(CustomerText),
            "the customers, member by member"
        );
        LedgerOracle.SameOrder(
            oracle.Lines.Select(LineText),
            (await ledger.Lines.OrderBy(l => l.Id).ToListAsync(cancellation).ConfigureAwait(false)).Select(LineText),
            "the lines, member by member"
        );
        Check.Equal(
            oracle.Orders.Count,
            await ledger.OrderViews.CountAsync(cancellation).ConfigureAwait(false),
            "the view holds every order"
        );

        IReadOnlyList<Led.Customer> customers = oracle.Customers;
        IReadOnlyList<Led.Order> seeded = oracle.Orders;
        Check.True(customers.Any(c => c.Orders.Count == 0), "a customer with no order");
        Check.True(seeded.Any(o => o.CustomerId is null), "an order with no customer");
        Check.True(customers.Any(c => c.Orders.Count == 1), "a customer with exactly one order");
        Check.True(customers.Any(c => c.Orders.Count >= 3), "a customer with three or more orders");
        Check.True(
            seeded.Where(o => o.Note is not null).GroupBy(o => o.Note).Any(g => g.Count() > 1),
            "a note held by two orders"
        );
        Check.True(seeded.Any(o => o.Note is null), "an order with no note");
        Check.True(
            customers.Any(c => c.Orders.GroupBy(o => o.Total).Any(g => g.Count() > 1)),
            "a total held twice by one customer"
        );
        Check.True(
            seeded.Any(before =>
                before.PlacedOn.TimeOfDay == new TimeSpan(23, 30, 0)
                && seeded.Any(after => after.PlacedOn == before.PlacedOn.AddHours(1))
            ),
            "instants 30 minutes either side of a UTC midnight"
        );
        Check.True(seeded.Any(o => o.PlacedOn.DayOfWeek == DayOfWeek.Sunday), "an order placed on a Sunday");
        Check.True(seeded.Any(o => o.PlacedOn.Ticks % TimeSpan.TicksPerSecond != 0), "an instant with fractional seconds");
        Check.True(seeded.Select(o => o.PlacedOn.Year).Distinct().Count() >= 2, "instants in two years");
        Check.True(seeded.Select(o => o.PlacedOn.Month).Distinct().Count() >= 3, "instants in three months");
        Check.True(
            seeded.Any(o => o.CustomerId is not null && o.CustomerId == o.BackupId),
            "an order whose customer is its backup"
        );
        Check.True(seeded.Any(o => o.CustomerId is null && o.BackupId is null), "an order with neither customer nor backup");
    }

    private static string OrderText(Led.Order o) =>
        string.Join(
            "|",
            o.Id,
            o.CustomerId,
            o.BackupId,
            o.Total.ToString("G29", System.Globalization.CultureInfo.InvariantCulture),
            o.PlacedOn.ToString("O", System.Globalization.CultureInfo.InvariantCulture),
            o.LocalStamp.ToString("O", System.Globalization.CultureInfo.InvariantCulture),
            o.Stamped.ToString("O", System.Globalization.CultureInfo.InvariantCulture),
            o.Day,
            o.At.Ticks,
            o.Status,
            o.Note ?? "null",
            o.Reference
        );

    private static string CustomerText(Led.Customer c) =>
        $"{c.Id}|{c.Name}|{c.MinTotal.ToString("G29", System.Globalization.CultureInfo.InvariantCulture)}";

    private static string LineText(Led.Line l) =>
        $"{l.Id}|{l.OrderId}|{l.Quantity}|{l.Price.ToString("G29", System.Globalization.CultureInfo.InvariantCulture)}";
}
#endif
