#if DATA_DRIVER_POSTGRES
#pragma warning disable CA1304, CA1309, CA1310, CA1311, CA1862 // the oracle compares ordinal strings and the translated side calls the culture members the module maps
using System.Globalization;
using Darkraise.Data.ChangeTracking;
using Darkraise.Data.Drivers;
using Darkraise.Data.Testing.Query;
using Darkraise.Logging;
using Led = Darkraise.Data.Testing.Model.Grouping;
using Rel = Darkraise.Data.Testing.Model.Relationships;

namespace Darkraise.Data.Testing.Behaviour.Postgres;

/// <summary>The ledger model under a context type of its own, so that the cache's once-per-shape Warning is this suite's.</summary>
public sealed class GsServerLedger(DbContextOptions<GsServerLedger> options) : DbContext(options)
{
    public DbSet<Led.Customer> Customers => Set<Led.Customer>();

    public DbSet<Led.Order> Orders => Set<Led.Order>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        modelBuilder.Entity<Led.Customer>().ToTable(nameof(Led.Customer));
        modelBuilder.Entity<Led.Order>().ToTable(nameof(Led.Order));
        modelBuilder.Entity<Led.Order>().HasOne(o => o.Customer).WithMany(c => c.Orders).HasForeignKey(o => o.CustomerId);
        modelBuilder.Entity<Led.Order>().HasOne(o => o.Backup).WithMany().HasForeignKey(o => o.BackupId);
        modelBuilder.Entity<Led.Order>().Property(o => o.LocalStamp).HasColumnType("timestamp");
    }
}

// Acceptance tests of docs/dforge/specs/2026-12-07-data-grouping-subqueries-design.md that need a server, written from
// its Acceptance section. Each runs over LedgerOracle's seeded rows and compares the query with the same operators
// applied to the oracle's in-memory rows by LINQ to Objects. No query here builds an anonymous type: the suite also runs
// as a NativeAOT app, so results are positional records.
public static class DataGroupingSubqueriesServerAcceptance
{
    // The warning is claimed once per text in the process, so the rows of two servers take turns and the first logs it.
    private static readonly SemaphoreSlim WarningTurn = new(1, 1);

    private static async Task Rows<T>(
        IEnumerable<T> expected,
        IQueryable<T> query,
        string what,
        CancellationToken cancellation
    ) => LedgerOracle.SameRows(expected, await query.ToListAsync(cancellation).ConfigureAwait(false), what);

    // ---- A1, A2, A3 ----

    // ---- A2 ----

    // ---- A3 ----

    // ---- A4 ----

    // ---- A6 ----

    // ---- A8 ----

    // ---- A9 ----

    // ---- A10, A11 ----

    // ---- A11 ----

    // ---- A12 ----

    // ---- A13 ----

    // ---- A14 ----

    // ---- A16 ----

    // ---- A18, A19, A20, A21, A22 ----

    // ---- A20 ----

    // ---- A22 ----

    // ---- A23 ----

    // ---- A24 ----

    // ---- A26 ----

    // ---- A28 ----

    public static async Task a28_date_and_time_members_under_a_non_utc_session_zone(
        DatabaseServer server,
        CancellationToken cancellation
    )
    {
        await using LedgerOracle oracle = await LedgerOracle.CreateAsync(server, cancellation).ConfigureAwait(false);
        await using Led.LedgerContext db = oracle.Ledger();
        await using IDbContextTransaction transaction = await db
            .Database.BeginTransactionAsync(cancellation)
            .ConfigureAwait(false);
        await db.Database.ExecuteSqlRawAsync("SET LOCAL TIME ZONE 'Asia/Ho_Chi_Minh'", cancellation).ConfigureAwait(false);

        List<Led.Order> read = await db.Orders.AsNoTracking().ToListAsync(cancellation).ConfigureAwait(false);
        List<StampParts> placed = await db
            .Orders.Select(o => new StampParts(
                o.Id,
                o.PlacedOn.Year,
                o.PlacedOn.Month,
                o.PlacedOn.Day,
                o.PlacedOn.DayOfYear,
                o.PlacedOn.DayOfWeek,
                o.PlacedOn.Hour,
                o.PlacedOn.Minute,
                o.PlacedOn.Second,
                o.PlacedOn.Date
            ))
            .ToListAsync(cancellation)
            .ConfigureAwait(false);
        LedgerOracle.SameRows(
            read.Select(o => new StampParts(
                o.Id,
                o.PlacedOn.Year,
                o.PlacedOn.Month,
                o.PlacedOn.Day,
                o.PlacedOn.DayOfYear,
                o.PlacedOn.DayOfWeek,
                o.PlacedOn.Hour,
                o.PlacedOn.Minute,
                o.PlacedOn.Second,
                o.PlacedOn.Date
            )),
            placed,
            "the members of a timestamp with time zone read as DateTime"
        );
        Check.True(placed.Any(x => x.DayOfWeek == DayOfWeek.Sunday), "a Sunday reads back as DayOfWeek.Sunday");

        LedgerOracle.SameRows(
            read.Select(o => new StampParts(
                o.Id,
                o.LocalStamp.Year,
                o.LocalStamp.Month,
                o.LocalStamp.Day,
                o.LocalStamp.DayOfYear,
                o.LocalStamp.DayOfWeek,
                o.LocalStamp.Hour,
                o.LocalStamp.Minute,
                o.LocalStamp.Second,
                o.LocalStamp.Date
            )),
            await db
                .Orders.Select(o => new StampParts(
                    o.Id,
                    o.LocalStamp.Year,
                    o.LocalStamp.Month,
                    o.LocalStamp.Day,
                    o.LocalStamp.DayOfYear,
                    o.LocalStamp.DayOfWeek,
                    o.LocalStamp.Hour,
                    o.LocalStamp.Minute,
                    o.LocalStamp.Second,
                    o.LocalStamp.Date
                ))
                .ToListAsync(cancellation)
                .ConfigureAwait(false),
            "the members of a timestamp"
        );
        LedgerOracle.SameRows(
            read.Select(o => new StampParts(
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
            await db
                .Orders.Select(o => new StampParts(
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
                ))
                .ToListAsync(cancellation)
                .ConfigureAwait(false),
            "the members of a timestamp with time zone read as DateTimeOffset"
        );
        LedgerOracle.SameRows(
            read.Select(o => new DayParts(o.Id, o.Day.Year, o.Day.Month, o.Day.Day, o.Day.DayOfYear, o.Day.DayOfWeek)),
            await db
                .Orders.Select(o => new DayParts(o.Id, o.Day.Year, o.Day.Month, o.Day.Day, o.Day.DayOfYear, o.Day.DayOfWeek))
                .ToListAsync(cancellation)
                .ConfigureAwait(false),
            "the members of a date"
        );
        LedgerOracle.SameRows(
            read.Select(o => new TimeParts(o.Id, o.At.Hour, o.At.Minute, o.At.Second)),
            await db
                .Orders.Select(o => new TimeParts(o.Id, o.At.Hour, o.At.Minute, o.At.Second))
                .ToListAsync(cancellation)
                .ConfigureAwait(false),
            "the members of a time"
        );

        // Date compared with a value of the kind the result's store type takes.
        DateTime utcDay = new(2025, 3, 2, 0, 0, 0, DateTimeKind.Utc);
        await Rows(
                read.Where(o => o.PlacedOn.Date == utcDay).Select(o => o.Id),
                db.Orders.Where(o => o.PlacedOn.Date == utcDay).Select(o => o.Id),
                "PlacedOn.Date against a UTC value",
                cancellation
            )
            .ConfigureAwait(false);
        DateTime wallDay = new(2025, 3, 2, 0, 0, 0, DateTimeKind.Unspecified);
        await Rows(
                read.Where(o => o.LocalStamp.Date == wallDay).Select(o => o.Id),
                db.Orders.Where(o => o.LocalStamp.Date == wallDay).Select(o => o.Id),
                "LocalStamp.Date against an unspecified value",
                cancellation
            )
            .ConfigureAwait(false);
        await Rows(
                read.Where(o => o.Stamped.Date == wallDay).Select(o => o.Id),
                db.Orders.Where(o => o.Stamped.Date == wallDay).Select(o => o.Id),
                "Stamped.Date against an unspecified value",
                cancellation
            )
            .ConfigureAwait(false);
        await Check
            .ThrowsAsync<ArgumentException>(
                async () =>
                    await db
                        .Orders.Where(o => o.PlacedOn.Date == wallDay)
                        .Select(o => o.Id)
                        .ToListAsync(cancellation)
                        .ConfigureAwait(false),
                "PlacedOn.Date against a value of the other kind"
            )
            .ConfigureAwait(false);
        await Check
            .ThrowsAsync<ArgumentException>(
                async () =>
                    await db
                        .Orders.Where(o => o.LocalStamp.Date == utcDay)
                        .Select(o => o.Id)
                        .ToListAsync(cancellation)
                        .ConfigureAwait(false),
                "LocalStamp.Date against a value of the other kind"
            )
            .ConfigureAwait(false);
    }

    // ---- A29 ----

    // ---- A35 ----

    private sealed record StampParts(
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
