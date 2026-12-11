#if DATA_DRIVER_POSTGRES
using Darkraise.Data.Drivers;
using Darkraise.Data.Testing.Query;
using Led = Darkraise.Data.Testing.Model.Grouping;
using Rel = Darkraise.Data.Testing.Model.Relationships;

namespace Darkraise.Data.Testing.Behaviour.Postgres;

// Grouping, set operations and subqueries over the ledger model's seeded rows (LedgerOracle), each compared with LINQ to
// Objects over the same rows in memory. The golden SQL of each form is in the core suite's query tests.
public static class GroupingQueries
{
    // A28: with the session time zone set to Asia/Ho_Chi_Minh, every date and time member equals the C# member of the
    // value the module reads, and Date compares with a UTC value as LINQ to Objects does.
    public static async Task Query_dates_Members(DatabaseServer server, CancellationToken cancellation)
    {
        await using LedgerOracle oracle = await LedgerOracle.CreateAsync(server, cancellation).ConfigureAwait(false);
        await using Led.LedgerContext ledger = oracle.Ledger();
        await using IDbContextTransaction transaction = await ledger
            .Database.BeginTransactionAsync(cancellation)
            .ConfigureAwait(false);
        await ledger.Database.ExecuteSqlRawAsync("SET LOCAL TIME ZONE 'Asia/Ho_Chi_Minh'", cancellation).ConfigureAwait(false);
        await SessionZone(ledger, "before the queries", cancellation).ConfigureAwait(false);

        List<Led.Order> read = await ledger.Orders.AsNoTracking().ToListAsync(cancellation).ConfigureAwait(false);
        var placed = await Same(
                read.Select(o => new DateParts(
                    o.Id,
                    o.PlacedOn.Year,
                    o.PlacedOn.Month,
                    o.PlacedOn.Day,
                    o.PlacedOn.DayOfYear,
                    o.PlacedOn.DayOfWeek,
                    o.PlacedOn.Hour,
                    o.PlacedOn.Minute,
                    o.PlacedOn.Second,
                    o.PlacedOn.Date,
                    DateOnly.FromDateTime(o.PlacedOn)
                )),
                ledger.Orders.Select(o => new DateParts(
                    o.Id,
                    o.PlacedOn.Year,
                    o.PlacedOn.Month,
                    o.PlacedOn.Day,
                    o.PlacedOn.DayOfYear,
                    o.PlacedOn.DayOfWeek,
                    o.PlacedOn.Hour,
                    o.PlacedOn.Minute,
                    o.PlacedOn.Second,
                    o.PlacedOn.Date,
                    DateOnly.FromDateTime(o.PlacedOn)
                )),
                "the members of a timestamp with time zone read as DateTime",
                cancellation
            )
            .ConfigureAwait(false);
        Check.True(placed.All(x => x.Date.Kind == DateTimeKind.Utc), "PlacedOn.Date reads back as UTC");
        Check.True(placed.Any(x => x.DayOfWeek == DayOfWeek.Sunday), "DayOfWeek of the Sunday order is Sunday");
        await Same(
                read.Select(o => new DateParts(
                    o.Id,
                    o.LocalStamp.Year,
                    o.LocalStamp.Month,
                    o.LocalStamp.Day,
                    o.LocalStamp.DayOfYear,
                    o.LocalStamp.DayOfWeek,
                    o.LocalStamp.Hour,
                    o.LocalStamp.Minute,
                    o.LocalStamp.Second,
                    o.LocalStamp.Date,
                    DateOnly.FromDateTime(o.LocalStamp)
                )),
                ledger.Orders.Select(o => new DateParts(
                    o.Id,
                    o.LocalStamp.Year,
                    o.LocalStamp.Month,
                    o.LocalStamp.Day,
                    o.LocalStamp.DayOfYear,
                    o.LocalStamp.DayOfWeek,
                    o.LocalStamp.Hour,
                    o.LocalStamp.Minute,
                    o.LocalStamp.Second,
                    o.LocalStamp.Date,
                    DateOnly.FromDateTime(o.LocalStamp)
                )),
                "the members of a timestamp",
                cancellation
            )
            .ConfigureAwait(false);
        await Same(
                read.Select(o => new OffsetParts(
                    o.Id,
                    o.Stamped.Year,
                    o.Stamped.Month,
                    o.Stamped.Day,
                    o.Stamped.DayOfYear,
                    o.Stamped.DayOfWeek,
                    o.Stamped.Hour,
                    o.Stamped.Minute,
                    o.Stamped.Second,
                    o.Stamped.Date
                )),
                ledger.Orders.Select(o => new OffsetParts(
                    o.Id,
                    o.Stamped.Year,
                    o.Stamped.Month,
                    o.Stamped.Day,
                    o.Stamped.DayOfYear,
                    o.Stamped.DayOfWeek,
                    o.Stamped.Hour,
                    o.Stamped.Minute,
                    o.Stamped.Second,
                    o.Stamped.Date
                )),
                "the members of a timestamp with time zone read as DateTimeOffset",
                cancellation
            )
            .ConfigureAwait(false);
        await Same(
                read.Select(o => new DayParts(o.Id, o.Day.Year, o.Day.Month, o.Day.Day, o.Day.DayOfYear, o.Day.DayOfWeek)),
                ledger.Orders.Select(o => new DayParts(
                    o.Id,
                    o.Day.Year,
                    o.Day.Month,
                    o.Day.Day,
                    o.Day.DayOfYear,
                    o.Day.DayOfWeek
                )),
                "the members of a date",
                cancellation
            )
            .ConfigureAwait(false);
        await Same(
                read.Select(o => new TimeParts(o.Id, o.At.Hour, o.At.Minute, o.At.Second)),
                ledger.Orders.Select(o => new TimeParts(o.Id, o.At.Hour, o.At.Minute, o.At.Second)),
                "the members of a time",
                cancellation
            )
            .ConfigureAwait(false);
        DateTime value = new(2025, 3, 2, 0, 0, 0, DateTimeKind.Utc);
        await Same(
                read.Where(o => o.PlacedOn.Date == value).Select(o => o.Id),
                ledger.Orders.Where(o => o.PlacedOn.Date == value).Select(o => o.Id),
                "PlacedOn.Date compared with a UTC value",
                cancellation
            )
            .ConfigureAwait(false);
        await SessionZone(ledger, "after the queries", cancellation).ConfigureAwait(false);
    }

    // The query's rows equal the expected rows in any order; returns them for further checks.
    private static async Task<List<T>> Same<T>(
        IEnumerable<T> expected,
        IQueryable<T> query,
        string what,
        CancellationToken cancellation
    )
    {
        List<T> actual = await query.ToListAsync(cancellation).ConfigureAwait(false);
        LedgerOracle.SameRows(expected, actual, what);
        return actual;
    }

    private static async Task SessionZone(Led.LedgerContext ledger, string when, CancellationToken cancellation)
    {
        List<string> zone = await ledger
            .Database.SqlQueryRaw<string>("select current_setting('TimeZone') as \"Value\"")
            .ToListAsync(cancellation)
            .ConfigureAwait(false);
        Check.Equal("Asia/Ho_Chi_Minh", zone.Single(), $"the session time zone {when}");
    }

    private sealed record DateParts(
        int Id,
        int Year,
        int Month,
        int Day,
        int DayOfYear,
        DayOfWeek DayOfWeek,
        int Hour,
        int Minute,
        int Second,
        DateTime Date,
        DateOnly Only
    );

    private sealed record OffsetParts(
        int Id,
        int Year,
        int Month,
        int Day,
        int DayOfYear,
        DayOfWeek DayOfWeek,
        int Hour,
        int Minute,
        int Second,
        DateTime Date
    );

    private sealed record DayParts(int Id, int Year, int Month, int Day, int DayOfYear, DayOfWeek DayOfWeek);

    private sealed record TimeParts(int Id, int Hour, int Minute, int Second);
}
#endif
