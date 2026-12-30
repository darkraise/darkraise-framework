using System.Globalization;
using Darkraise.Benchmarks;
using Darkraise.Benchmarks.Data;
using Microsoft.EntityFrameworkCore;

namespace EfCoreBench;

// The checksum lives in a class field so an async pass can hash into it without copying the struct.
internal sealed class PassState
{
    public RowChecksum Checksum;
    public bool Ran;

    public void Verify(string expected)
    {
        string actual = Checksum.ToHex();
        if (actual != expected)
            throw new ChecksumMismatchException(expected, actual);
    }
}

internal static class OrmRows
{
    public static async Task<RowOutcome> RunAsync(string operation, RowContext row)
    {
        string provider = row.Connection.Provider;
        if (operation == "orm.coldstart")
            return await ColdStartAsync(row).ConfigureAwait(false);

        DbContextOptions<BenchContext> options = Providers.Options<BenchContext>(row.Connection);
        var state = new PassState();
        BenchContext Context() => new(options, provider);
        Func<Task> pass;
        int units;
        string[] prepare = [];
        switch (operation)
        {
            case "orm.bykey":
                units = row.Option("lookups");
                pass = () => ByKeyAsync(Context, state, units);
                break;
            case "orm.list" or "orm.list-tracked" or "orm.projection" or "orm.projection-wide":
                units = row.Option("queries");
                int rows = row.Option("rows");
                pass = operation switch
                {
                    "orm.list" => () => ListAsync(Context, state, units, rows, tracked: false),
                    "orm.list-tracked" => () => ListAsync(Context, state, units, rows, tracked: true),
                    "orm.projection" => () => ProjectionAsync(Context, state, units, rows),
                    _ => () => WideProjectionAsync(Context, state, units, rows),
                };
                break;
            case "orm.page":
                units = row.Option("pages");
                int pageSize = row.Option("pageSize");
                pass = () => PageAsync(Context, state, units, pageSize);
                break;
            case "orm.insert" or "orm.update":
                units = row.Option("batches");
                int batch = row.Option("batch");
                if (operation == "orm.insert")
                {
                    prepare = [DriverRows.EmptyInsertTable(provider)];
                    pass = () => InsertAsync(Context, state, units, batch);
                }
                else
                {
                    prepare = [DriverRows.EmptyInsertTable(provider), CopyCustomers(units * batch)];
                    pass = () => UpdateAsync(Context, state, units, batch);
                }

                break;
            case "orm.blob":
                units = row.Option("queries");
                int blobs = row.Option("rows");
                DbContextOptions<BenchBlobContext> blobOptions = Providers.Options<BenchBlobContext>(row.Connection);
                pass = () => BlobAsync(() => new(blobOptions, provider), state, units, blobs);
                break;
            default:
                throw new ArgumentException("unknown operation " + operation, nameof(operation));
        }

        bool writes = prepare.Length > 0;
        Func<Task> setup = writes
            ? async () =>
            {
                if (state.Ran)
                    await ReadBackAsync(Context, state, row.Expected).ConfigureAwait(false);
                var context = Context();
                await using (context.ConfigureAwait(false))
                {
                    foreach (string statement in prepare)
                        await context.Database.ExecuteSqlRawAsync(statement).ConfigureAwait(false);
                }

                state.Checksum = default;
                state.Ran = false;
            }
            : () =>
            {
                if (state.Ran)
                    state.Verify(row.Expected);
                state.Checksum = default;
                state.Ran = false;
                return Task.CompletedTask;
            };

        TimedPasses timed = await BenchProtocol
            .TimeAsync(row.Warmup, row.Passes, setup, pass, row.WarmupFloor)
            .ConfigureAwait(false);
        if (writes)
            await ReadBackAsync(Context, state, row.Expected).ConfigureAwait(false);
        else
            state.Verify(row.Expected);
        return new RowOutcome(
            timed.PassesMs,
            state.Checksum.ToHex(),
            (double)timed.AllocatedBytes / (row.Passes * units),
            timed.WarmupMs,
            timed.WarmupCpuMs
        );
    }

    private static string CopyCustomers(int count) =>
        "INSERT INTO "
        + BenchContext.InsertTable
        + " ("
        + BenchContext.Columns
        + ") SELECT "
        + BenchContext.Columns
        + " FROM "
        + BenchContext.CustomerTable
        + " WHERE id <= "
        + count.ToString(CultureInfo.InvariantCulture);

    private static async Task<RowOutcome> ColdStartAsync(RowContext row)
    {
        DbContextOptions<BenchContext> options = Providers.Options<BenchContext>(row.Connection);
        long key = BenchDataset.Key(0);
        var context = new BenchContext(options, row.Connection.Provider);
        BenchCustomer? customer;
        await using (context.ConfigureAwait(false))
            customer = await context.Customers.AsNoTracking().FirstOrDefaultAsync(c => c.Id == key).ConfigureAwait(false);
        await Console.Out.WriteLineAsync("first-row").ConfigureAwait(false);
        await Console.Out.FlushAsync().ConfigureAwait(false);
        var state = new PassState();
        state.Checksum.AddCustomer(customer ?? throw new InvalidOperationException("row " + key + " is missing"));
        state.Verify(row.Expected);
        return new RowOutcome([], state.Checksum.ToHex(), null, [], []);
    }

    private static async Task ByKeyAsync(Func<BenchContext> create, PassState state, int lookups)
    {
        for (int i = 0; i < lookups; i++)
        {
            long key = BenchDataset.Key(i);
            BenchContext context = create();
            await using (context.ConfigureAwait(false))
            {
                BenchCustomer? customer = await context
                    .Customers.AsNoTracking()
                    .FirstOrDefaultAsync(c => c.Id == key)
                    .ConfigureAwait(false);
                state.Checksum.AddCustomer(customer ?? throw new InvalidOperationException("row " + key + " is missing"));
            }
        }

        state.Ran = true;
    }

    private static async Task ListAsync(Func<BenchContext> create, PassState state, int queries, int rows, bool tracked)
    {
        for (int q = 0; q < queries; q++)
        {
            long start = BenchDataset.Start(q);
            BenchContext context = create();
            await using (context.ConfigureAwait(false))
            {
                IQueryable<BenchCustomer> source = tracked ? context.Customers : context.Customers.AsNoTracking();
                List<BenchCustomer> list = await source
                    .Where(c => c.Id >= start)
                    .OrderBy(c => c.Id)
                    .Take(rows)
                    .ToListAsync()
                    .ConfigureAwait(false);
                foreach (BenchCustomer customer in list)
                    state.Checksum.AddCustomer(customer);
            }
        }

        state.Ran = true;
    }

    private static async Task ProjectionAsync(Func<BenchContext> create, PassState state, int queries, int rows)
    {
        for (int q = 0; q < queries; q++)
        {
            long start = BenchDataset.Start(q);
            BenchContext context = create();
            await using (context.ConfigureAwait(false))
            {
                List<CustomerSummary> list = await context
                    .Customers.AsNoTracking()
                    .Where(c => c.Id >= start)
                    .OrderBy(c => c.Id)
                    .Take(rows)
                    .Select(c => new CustomerSummary(c.Id, c.Name, c.Balance))
                    .ToListAsync()
                    .ConfigureAwait(false);
                foreach (CustomerSummary summary in list)
                    state.Checksum.AddSummary(summary);
            }
        }

        state.Ran = true;
    }

    private static async Task WideProjectionAsync(Func<BenchContext> create, PassState state, int queries, int rows)
    {
        for (int q = 0; q < queries; q++)
        {
            long start = BenchDataset.Start(q);
            BenchContext context = create();
            await using (context.ConfigureAwait(false))
            {
                var list = await context
                    .Customers.AsNoTracking()
                    .Where(c => c.Id >= start)
                    .OrderBy(c => c.Id)
                    .Take(rows)
                    .Select(c => new
                    {
                        c.Id,
                        c.Name,
                        c.IsActive,
                        c.Visits,
                        c.Balance,
                        c.Score,
                        c.Created,
                        c.ExternalId,
                    })
                    .ToListAsync()
                    .ConfigureAwait(false);
                foreach (var c in list)
                    state.Checksum.AddWide(c.Id, c.Name, c.IsActive, c.Visits, c.Balance, c.Score, c.Created, c.ExternalId);
            }
        }

        state.Ran = true;
    }

    private static async Task BlobAsync(Func<BenchBlobContext> create, PassState state, int queries, int rows)
    {
        for (int q = 0; q < queries; q++)
        {
            BenchBlobContext context = create();
            await using (context.ConfigureAwait(false))
            {
                List<BenchBlob> list = await context.Blobs.OrderBy(b => b.Id).Take(rows).ToListAsync().ConfigureAwait(false);
                foreach (BenchBlob blob in list)
                    state.Checksum.AddBlob(blob);
                int saved = await context.SaveChangesAsync().ConfigureAwait(false);
                if (saved != 0)
                    throw new InvalidOperationException(saved + " unchanged arrays were saved");
            }
        }

        state.Ran = true;
    }

    private static async Task PageAsync(Func<BenchContext> create, PassState state, int pages, int pageSize)
    {
        for (int p = 0; p < pages; p++)
        {
            (string country, int page) = BenchDataset.Page(p);
            int skip = page * pageSize;
            BenchContext context = create();
            await using (context.ConfigureAwait(false))
            {
                List<BenchCustomer> list = await context
                    .Customers.AsNoTracking()
                    .Where(c => c.Country == country && c.IsActive)
                    .OrderByDescending(c => c.Created)
                    .ThenBy(c => c.Id)
                    .Skip(skip)
                    .Take(pageSize)
                    .ToListAsync()
                    .ConfigureAwait(false);
                foreach (BenchCustomer customer in list)
                    state.Checksum.AddCustomer(customer);
            }
        }

        state.Ran = true;
    }

    private static async Task InsertAsync(Func<BenchContext> create, PassState state, int batches, int batch)
    {
        for (int b = 0; b < batches; b++)
        {
            BenchContext context = create();
            await using (context.ConfigureAwait(false))
            {
                var rows = new List<BenchCustomer>(batch);
                for (int k = 0; k < batch; k++)
                    rows.Add(BenchDataset.InsertRow(b, k));
                context.Inserts.AddRange(rows);
                await context.SaveChangesAsync().ConfigureAwait(false);
            }
        }

        state.Ran = true;
    }

    private static async Task UpdateAsync(Func<BenchContext> create, PassState state, int batches, int batch)
    {
        for (int b = 0; b < batches; b++)
        {
            long start = 1L + b * batch;
            BenchContext context = create();
            await using (context.ConfigureAwait(false))
            {
                List<BenchCustomer> rows = await context
                    .Inserts.Where(c => c.Id >= start)
                    .OrderBy(c => c.Id)
                    .Take(batch)
                    .ToListAsync()
                    .ConfigureAwait(false);
                foreach (BenchCustomer customer in rows)
                    customer.Visits++;
                await context.SaveChangesAsync().ConfigureAwait(false);
            }
        }

        state.Ran = true;
    }

    private static async Task ReadBackAsync(Func<BenchContext> create, PassState state, string expected)
    {
        BenchContext context = create();
        await using (context.ConfigureAwait(false))
        {
            List<BenchCustomer> rows = await context
                .Inserts.AsNoTracking()
                .OrderBy(c => c.Id)
                .ToListAsync()
                .ConfigureAwait(false);
            state.Checksum = default;
            foreach (BenchCustomer customer in rows)
                state.Checksum.AddCustomer(customer);
        }

        state.Verify(expected);
    }
}
