using System.Diagnostics.Metrics;
using Darkraise.Benchmarks.Data;
using Darkraise.Data;
using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.Postgres;
using Darkraise.Data.Metadata.Builders;

namespace Darkraise.Benchmarks;

// The Darkraise side of the PostgreSQL orm rows: the reference's units of work and queries
// (tools/benchmarks/efcore/OrmRows.cs), a new context per unit, each read row hashed in result order.
internal static class PostgresOrmRows
{
    public const string ColdStartId = "data.postgres.orm.coldstart";
    public const string ByKeyId = "data.postgres.orm.bykey";
    public const string ListId = "data.postgres.orm.list";
    public const string ListTrackedId = "data.postgres.orm.list-tracked";
    public const string PageId = "data.postgres.orm.page";
    public const string ProjectionId = "data.postgres.orm.projection";
    public const string InsertId = "data.postgres.orm.insert";

    public const string CustomerTable = "bench_customer";
    public const string InsertTable = "bench_insert";

    // The cold start is one launch timed by run.py up to the first-row line: the model is built, a connection opened and
    // one row read in this call, so passesMs stays empty.
    public static async Task<RowResult> ColdStartAsync(
        IReadOnlyList<byte[]> inputs,
        string options,
        int warmup,
        int passes,
        TextWriter stdout
    )
    {
        ArgumentNullException.ThrowIfNull(stdout);
        string expected = RowChecksum.Expected("orm.coldstart", options);
        await using var source = new PostgresSource(PostgresDriverRows.Options(Input(inputs)));
        long key = BenchDataset.Key(0);
        BenchCustomer? customer;
        await using (var context = new BenchContext(Options<BenchContext>(source)))
        {
            customer = await context.Customers.AsNoTracking().FirstOrDefaultAsync(c => c.Id == key).ConfigureAwait(false);
        }

        await stdout.WriteLineAsync("first-row").ConfigureAwait(false);
        await stdout.FlushAsync().ConfigureAwait(false);
        var state = new PostgresDriverRows.PassState();
        state.Checksum.AddCustomer(customer ?? throw new InvalidOperationException("row " + key + " is missing"));
        state.Verify(expected);
        return new RowResult([], state.Checksum.ToHex(), null);
    }

    // Every lookup after the warm-up must find its SQL text in the cache (spec R25): a timed pass that records a miss
    // fails the row.
    public static async Task<RowResult> ByKeyAsync(
        IReadOnlyList<byte[]> inputs,
        string options,
        int warmup,
        int passes,
        TextWriter stdout
    )
    {
        using var counters = new QueryCacheCounters(typeof(BenchContext).FullName!);
        return await RunAsync(
                inputs,
                options,
                warmup,
                passes,
                "orm.bykey",
                "lookups",
                static (create, state, units) => ByKeyEachAsync(create, state, units),
                counters
            )
            .ConfigureAwait(false);
    }

    public static Task<RowResult> ListAsync(
        IReadOnlyList<byte[]> inputs,
        string options,
        int warmup,
        int passes,
        TextWriter stdout
    )
    {
        int rows = PostgresDriverRows.Option(options, "rows");
        return RunAsync(
            inputs,
            options,
            warmup,
            passes,
            "orm.list",
            "queries",
            (create, state, units) => ListEachAsync(create, state, units, rows, tracked: false)
        );
    }

    public static Task<RowResult> ListTrackedAsync(
        IReadOnlyList<byte[]> inputs,
        string options,
        int warmup,
        int passes,
        TextWriter stdout
    )
    {
        int rows = PostgresDriverRows.Option(options, "rows");
        return RunAsync(
            inputs,
            options,
            warmup,
            passes,
            "orm.list-tracked",
            "queries",
            (create, state, units) => ListEachAsync(create, state, units, rows, tracked: true)
        );
    }

    public static Task<RowResult> PageAsync(
        IReadOnlyList<byte[]> inputs,
        string options,
        int warmup,
        int passes,
        TextWriter stdout
    )
    {
        int pageSize = PostgresDriverRows.Option(options, "pageSize");
        return RunAsync(
            inputs,
            options,
            warmup,
            passes,
            "orm.page",
            "pages",
            (create, state, units) => PageEachAsync(create, state, units, pageSize)
        );
    }

    public static Task<RowResult> ProjectionAsync(
        IReadOnlyList<byte[]> inputs,
        string options,
        int warmup,
        int passes,
        TextWriter stdout
    )
    {
        int rows = PostgresDriverRows.Option(options, "rows");
        return RunAsync(
            inputs,
            options,
            warmup,
            passes,
            "orm.projection",
            "queries",
            (create, state, units) => ProjectionEachAsync(create, state, units, rows)
        );
    }

    // Each unit adds `batch` new entities to a new context and saves them; before each pass, untimed, the table is read
    // back against the dataset (after the first) and emptied.
    public static async Task<RowResult> InsertAsync(
        IReadOnlyList<byte[]> inputs,
        string options,
        int warmup,
        int passes,
        TextWriter stdout
    )
    {
        int batches = PostgresDriverRows.Option(options, "batches");
        int batch = PostgresDriverRows.Option(options, "batch");
        string expected = RowChecksum.Expected("orm.insert", options);
        var state = new PostgresDriverRows.PassState();
        await using var source = new PostgresSource(PostgresDriverRows.Options(Input(inputs)));
        DbContextOptions<BenchInsertContext> contextOptions = Options<BenchInsertContext>(source);
        BenchInsertContext Create() => new(contextOptions);
        TimedPasses timed = await BenchProtocol
            .TimeAsync(
                warmup,
                passes,
                async () =>
                {
                    if (state.Ran)
                    {
                        await ReadBackAsync(Create, state, expected).ConfigureAwait(false);
                    }

                    await EmptyInsertTableAsync(source).ConfigureAwait(false);
                    state.Checksum = default;
                    state.Ran = false;
                },
                () => InsertEachAsync(Create, state, batches, batch)
            )
            .ConfigureAwait(false);
        await ReadBackAsync(Create, state, expected).ConfigureAwait(false);
        return new RowResult(
            timed.PassesMs,
            state.Checksum.ToHex(),
            null,
            (double)timed.AllocatedBytes / ((long)passes * batches)
        );
    }

    // Spec 3.2's pinned store types, as the reference model sets them.
    internal static void Map(EntityTypeBuilder<BenchCustomer> entity, string table)
    {
        entity.ToTable(table);
        entity.HasKey(c => c.Id);
        entity.Property(c => c.Id).ValueGeneratedNever().HasColumnName("id").HasColumnType("bigint");
        entity.Property(c => c.Name).HasColumnName("name").HasColumnType("varchar(64)").IsRequired();
        entity.Property(c => c.Email).HasColumnName("email").HasColumnType("varchar(128)").IsRequired();
        entity.Property(c => c.Country).HasColumnName("country").HasColumnType("char(2)").IsRequired();
        entity.Property(c => c.IsActive).HasColumnName("is_active").HasColumnType("boolean");
        entity.Property(c => c.Visits).HasColumnName("visits").HasColumnType("integer");
        entity.Property(c => c.Balance).HasColumnName("balance").HasColumnType("numeric(18,2)");
        entity.Property(c => c.Score).HasColumnName("score").HasColumnType("double precision");
        entity.Property(c => c.Created).HasColumnName("created").HasColumnType("timestamp with time zone");
        entity.Property(c => c.ExternalId).HasColumnName("external_id").HasColumnType("uuid");
        entity.Property(c => c.Notes).HasColumnName("notes").HasColumnType("varchar(256)");
    }

    private static async Task<RowResult> RunAsync(
        IReadOnlyList<byte[]> inputs,
        string options,
        int warmup,
        int passes,
        string operation,
        string unitOption,
        Func<Func<BenchContext>, PostgresDriverRows.PassState, int, Task> pass,
        QueryCacheCounters? counters = null
    )
    {
        int units = PostgresDriverRows.Option(options, unitOption);
        string expected = RowChecksum.Expected(operation, options);
        var state = new PostgresDriverRows.PassState();
        await using var source = new PostgresSource(PostgresDriverRows.Options(Input(inputs)));
        DbContextOptions<BenchContext> contextOptions = Options<BenchContext>(source);
        BenchContext Create() => new(contextOptions);
        Func<Task> setup = () =>
        {
            if (state.Ran)
            {
                state.Verify(expected);
            }

            state.Checksum = default;
            state.Ran = false;
            return Task.CompletedTask;
        };
        TimedPasses timed = counters is null
            ? await BenchProtocol.TimeAsync(warmup, passes, setup, () => pass(Create, state, units)).ConfigureAwait(false)
            : await counters.TimeAsync(warmup, passes, setup, () => pass(Create, state, units)).ConfigureAwait(false);
        state.Verify(expected);
        return new RowResult(timed.PassesMs, state.Checksum.ToHex(), null, (double)timed.AllocatedBytes / ((long)passes * units));
    }

    private static async Task ByKeyEachAsync(Func<BenchContext> create, PostgresDriverRows.PassState state, int lookups)
    {
        for (int i = 0; i < lookups; i++)
        {
            long key = BenchDataset.Key(i);
            await using (BenchContext context = create())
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

    private static async Task ListEachAsync(
        Func<BenchContext> create,
        PostgresDriverRows.PassState state,
        int queries,
        int rows,
        bool tracked
    )
    {
        for (int q = 0; q < queries; q++)
        {
            long start = BenchDataset.Start(q);
            await using (BenchContext context = create())
            {
                IQueryable<BenchCustomer> source = tracked ? context.Customers : context.Customers.AsNoTracking();
                List<BenchCustomer> list = await source
                    .Where(c => c.Id >= start)
                    .OrderBy(c => c.Id)
                    .Take(rows)
                    .ToListAsync()
                    .ConfigureAwait(false);
                foreach (BenchCustomer customer in list)
                {
                    state.Checksum.AddCustomer(customer);
                }
            }
        }

        state.Ran = true;
    }

    private static async Task ProjectionEachAsync(
        Func<BenchContext> create,
        PostgresDriverRows.PassState state,
        int queries,
        int rows
    )
    {
        for (int q = 0; q < queries; q++)
        {
            long start = BenchDataset.Start(q);
            await using (BenchContext context = create())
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
                {
                    state.Checksum.AddSummary(summary);
                }
            }
        }

        state.Ran = true;
    }

    private static async Task PageEachAsync(
        Func<BenchContext> create,
        PostgresDriverRows.PassState state,
        int pages,
        int pageSize
    )
    {
        for (int p = 0; p < pages; p++)
        {
            (string country, int page) = BenchDataset.Page(p);
            int skip = page * pageSize;
            await using (BenchContext context = create())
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
                {
                    state.Checksum.AddCustomer(customer);
                }
            }
        }

        state.Ran = true;
    }

    private static async Task InsertEachAsync(
        Func<BenchInsertContext> create,
        PostgresDriverRows.PassState state,
        int batches,
        int batch
    )
    {
        for (int b = 0; b < batches; b++)
        {
            await using (BenchInsertContext context = create())
            {
                var rows = new List<BenchCustomer>(batch);
                for (int k = 0; k < batch; k++)
                {
                    rows.Add(BenchDataset.InsertRow(b, k));
                }

                context.Inserts.AddRange(rows);
                await context.SaveChangesAsync().ConfigureAwait(false);
            }
        }

        state.Ran = true;
    }

    private static async Task ReadBackAsync(Func<BenchInsertContext> create, PostgresDriverRows.PassState state, string expected)
    {
        await using (BenchInsertContext context = create())
        {
            List<BenchCustomer> rows = await context
                .Inserts.AsNoTracking()
                .OrderBy(c => c.Id)
                .ToListAsync()
                .ConfigureAwait(false);
            state.Checksum = default;
            foreach (BenchCustomer customer in rows)
            {
                state.Checksum.AddCustomer(customer);
            }
        }

        state.Verify(expected);
    }

    private static async Task EmptyInsertTableAsync(PostgresSource source)
    {
        DatabaseConnection connection = await source.OpenConnectionAsync().ConfigureAwait(false);
        await using (connection.ConfigureAwait(false))
        {
            await connection.CreateCommand("TRUNCATE TABLE " + InsertTable).ExecuteAsync().ConfigureAwait(false);
        }
    }

    private static DbContextOptions<TContext> Options<
        [System.Diagnostics.CodeAnalysis.DynamicallyAccessedMembers(
            System.Diagnostics.CodeAnalysis.DynamicallyAccessedMemberTypes.PublicProperties
        )]
            TContext
    >(PostgresSource source)
        where TContext : DbContext => new DbContextOptionsBuilder<TContext>().UsePostgres(source).Options;

    private static byte[] Input(IReadOnlyList<byte[]> inputs) =>
        inputs.Count == 1 ? inputs[0] : throw new BenchUsageException("an orm row takes one input, the connection file");
}

// The model of bench_customer; bench_insert has the same columns, so the insert row's context maps the same type there.
internal sealed class BenchContext(DbContextOptions<BenchContext> options) : DbContext(options)
{
    public DbSet<BenchCustomer> Customers => Set<BenchCustomer>();

    protected override void OnModelCreating(ModelBuilder modelBuilder) =>
        PostgresOrmRows.Map(modelBuilder.Entity<BenchCustomer>(), PostgresOrmRows.CustomerTable);
}

internal sealed class BenchInsertContext(DbContextOptions<BenchInsertContext> options) : DbContext(options)
{
    public DbSet<BenchCustomer> Inserts => Set<BenchCustomer>();

    protected override void OnModelCreating(ModelBuilder modelBuilder) =>
        PostgresOrmRows.Map(modelBuilder.Entity<BenchCustomer>(), PostgresOrmRows.InsertTable);
}

// The SQL cache's counters as an application reads them, through the public instruments of the meter Darkraise.Data
// (darkraise-bench has no internals access), summed over the caches tagged with one context type.
internal sealed class QueryCacheCounters : IDisposable
{
    public const string HitsName = "darkraise.data.query.cache_hits";
    public const string MissesName = "darkraise.data.query.cache_misses";

    private readonly MeterListener _listener = new();
    private readonly string _contextType;
    private long _hits;
    private long _misses;

    public QueryCacheCounters(string contextType)
    {
        _contextType = contextType;
        _listener.InstrumentPublished = (instrument, listener) =>
        {
            if (instrument.Meter.Name == "Darkraise.Data" && instrument.Name is HitsName or MissesName)
            {
                listener.EnableMeasurementEvents(instrument);
            }
        };
        _listener.SetMeasurementEventCallback<long>(OnMeasurement);
        _listener.Start();
    }

    public (long Hits, long Misses) Read()
    {
        _hits = 0;
        _misses = 0;
        _listener.RecordObservableInstruments();
        return (_hits, _misses);
    }

    // BenchProtocol.TimeAsync, failing the row when a timed pass records a cache miss; the counters are read in the
    // untimed setup around each pass.
    public async Task<TimedPasses> TimeAsync(int warmup, int passes, Func<Task> setup, Func<Task> pass)
    {
        ArgumentNullException.ThrowIfNull(setup);
        int index = -1;
        long before = 0;
        void CheckPrevious()
        {
            if (index < warmup)
            {
                return;
            }

            long missed = Read().Misses - before;
            if (missed > 0)
            {
                throw new InvalidOperationException(
                    "timed pass "
                        + (index - warmup + 1)
                        + " recorded "
                        + missed
                        + " query cache miss(es): every timed lookup must find its SQL text in the cache"
                );
            }
        }

        TimedPasses timed = await BenchProtocol
            .TimeAsync(
                warmup,
                passes,
                async () =>
                {
                    CheckPrevious();
                    await setup().ConfigureAwait(false);
                    index++;
                    before = Read().Misses;
                },
                pass
            )
            .ConfigureAwait(false);
        CheckPrevious();
        return timed;
    }

    public void Dispose() => _listener.Dispose();

    private void OnMeasurement(Instrument instrument, long value, ReadOnlySpan<KeyValuePair<string, object?>> tags, object? state)
    {
        foreach (KeyValuePair<string, object?> tag in tags)
        {
            if (tag.Key == "db.context.type" && (string?)tag.Value == _contextType)
            {
                if (instrument.Name == HitsName)
                {
                    _hits += value;
                }
                else
                {
                    _misses += value;
                }
            }
        }
    }
}
