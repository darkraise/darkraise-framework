using System.Diagnostics.CodeAnalysis;
using System.Diagnostics.Metrics;
using System.Globalization;
using Darkraise.Benchmarks.Data;
using Darkraise.Data;
using Darkraise.Data.Drivers;
using Darkraise.Data.Metadata.Builders;

namespace Darkraise.Benchmarks;

// The Darkraise side of the orm rows: the reference's units of work and queries (tools/benchmarks/efcore/OrmRows.cs),
// a new context per unit, each read row hashed in result order. PostgresOrmRows, MySqlOrmRows and SqlServerOrmRows name
// the rows and supply the provider.
internal static class OrmRows
{
    public const string CustomerTable = "bench_customer";
    public const string InsertTable = "bench_insert";
    public const string BlobTable = "bench_blob";

    private const string EmptyInsertTable = "TRUNCATE TABLE " + InsertTable;

    // Spec 3.2's pinned store types per provider, as the reference model sets them (tools/benchmarks/efcore/BenchContext.cs).
    private static readonly Dictionary<string, string[]> StoreTypes = new(StringComparer.Ordinal)
    {
        ["postgres"] =
        [
            "bigint",
            "varchar(64)",
            "varchar(128)",
            "char(2)",
            "boolean",
            "integer",
            "numeric(18,2)",
            "double precision",
            "timestamp with time zone",
            "uuid",
            "varchar(256)",
        ],
        ["mysql"] =
        [
            "bigint",
            "varchar(64)",
            "varchar(128)",
            "char(2)",
            "tinyint(1)",
            "int",
            "decimal(18,2)",
            "double",
            "datetime(6)",
            "char(36)",
            "varchar(256)",
        ],
        ["sqlserver"] =
        [
            "bigint",
            "nvarchar(64)",
            "nvarchar(128)",
            "nchar(2)",
            "bit",
            "int",
            "decimal(18,2)",
            "float",
            "datetime2",
            "uniqueidentifier",
            "nvarchar(256)",
        ],
    };

    // The cold start is one launch timed by run.py up to the first-row line: the model is built, a connection opened and
    // one row read in this call, so passesMs stays empty.
    public static async Task<RowResult> ColdStartAsync(
        IReadOnlyList<byte[]> inputs,
        string options,
        int warmup,
        int passes,
        TextWriter stdout,
        OrmProvider provider
    )
    {
        ArgumentNullException.ThrowIfNull(stdout);
        string expected = RowChecksum.Expected("orm.coldstart", options);
        await using DatabaseSource source = provider.CreateSource(Input(inputs));
        long key = BenchDataset.Key(0);
        BenchCustomer? customer;
        await using (BenchContext context = provider.CustomerContexts(source)())
        {
            customer = await context.Customers.AsNoTracking().FirstOrDefaultAsync(c => c.Id == key).ConfigureAwait(false);
        }

        await stdout.WriteLineAsync("first-row").ConfigureAwait(false);
        await stdout.FlushAsync().ConfigureAwait(false);
        var state = new DriverRows.PassState();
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
        TextWriter stdout,
        OrmProvider provider
    )
    {
        using var counters = new QueryCacheCounters(typeof(BenchContext).FullName!);
        return await RunAsync(
                inputs,
                options,
                warmup,
                passes,
                provider,
                provider.CustomerContexts,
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
        TextWriter stdout,
        OrmProvider provider
    )
    {
        int rows = DriverRows.Option(options, "rows");
        return RunAsync(
            inputs,
            options,
            warmup,
            passes,
            provider,
            provider.CustomerContexts,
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
        TextWriter stdout,
        OrmProvider provider
    )
    {
        int rows = DriverRows.Option(options, "rows");
        return RunAsync(
            inputs,
            options,
            warmup,
            passes,
            provider,
            provider.CustomerContexts,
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
        TextWriter stdout,
        OrmProvider provider
    )
    {
        int pageSize = DriverRows.Option(options, "pageSize");
        return RunAsync(
            inputs,
            options,
            warmup,
            passes,
            provider,
            provider.CustomerContexts,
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
        TextWriter stdout,
        OrmProvider provider
    )
    {
        int rows = DriverRows.Option(options, "rows");
        return RunAsync(
            inputs,
            options,
            warmup,
            passes,
            provider,
            provider.CustomerContexts,
            "orm.projection",
            "queries",
            (create, state, units) => ProjectionEachAsync(create, state, units, rows)
        );
    }

    public static Task<RowResult> ProjectionWideAsync(
        IReadOnlyList<byte[]> inputs,
        string options,
        int warmup,
        int passes,
        TextWriter stdout,
        OrmProvider provider
    )
    {
        int rows = DriverRows.Option(options, "rows");
        return RunAsync(
            inputs,
            options,
            warmup,
            passes,
            provider,
            provider.CustomerContexts,
            "orm.projection-wide",
            "queries",
            (create, state, units) => ProjectionWideEachAsync(create, state, units, rows)
        );
    }

    // Each unit loads the arrays into a new context that tracks them and saves it without a change.
    public static Task<RowResult> BlobAsync(
        IReadOnlyList<byte[]> inputs,
        string options,
        int warmup,
        int passes,
        TextWriter stdout,
        OrmProvider provider
    )
    {
        int rows = DriverRows.Option(options, "rows");
        return RunAsync(
            inputs,
            options,
            warmup,
            passes,
            provider,
            provider.BlobContexts,
            "orm.blob",
            "queries",
            (create, state, units) => BlobEachAsync(create, state, units, rows)
        );
    }

    // Each unit adds `batch` new entities to a new context and saves them.
    public static Task<RowResult> InsertAsync(
        IReadOnlyList<byte[]> inputs,
        string options,
        int warmup,
        int passes,
        TextWriter stdout,
        OrmProvider provider
    ) => SaveAsync(inputs, options, warmup, passes, provider, "orm.insert", static _ => [EmptyInsertTable], InsertEachAsync);

    // Each unit loads `batch` rows of bench_insert into a new context, changes one column of each and saves them; the
    // rows are copied from bench_customer.
    public static Task<RowResult> UpdateAsync(
        IReadOnlyList<byte[]> inputs,
        string options,
        int warmup,
        int passes,
        TextWriter stdout,
        OrmProvider provider
    ) =>
        SaveAsync(
            inputs,
            options,
            warmup,
            passes,
            provider,
            "orm.update",
            static rows =>
                [
                    EmptyInsertTable,
                    "INSERT INTO "
                        + InsertTable
                        + " ("
                        + DriverRows.Columns
                        + ") SELECT "
                        + DriverRows.Columns
                        + " FROM "
                        + CustomerTable
                        + " WHERE id <= "
                        + rows.ToString(CultureInfo.InvariantCulture),
                ],
            UpdateEachAsync
        );

    // Before each pass, untimed, bench_insert is read back against the dataset (after the first) and filled again by the
    // statements `prepare` gives for the number of rows a pass saves.
    private static async Task<RowResult> SaveAsync(
        IReadOnlyList<byte[]> inputs,
        string options,
        int warmup,
        int passes,
        OrmProvider provider,
        string operation,
        Func<int, string[]> prepare,
        Func<Func<BenchInsertContext>, DriverRows.PassState, int, int, Task> pass
    )
    {
        int batches = DriverRows.Option(options, "batches");
        int batch = DriverRows.Option(options, "batch");
        string expected = RowChecksum.Expected(operation, options);
        string[] statements = prepare(batches * batch);
        var state = new DriverRows.PassState();
        await using DatabaseSource source = provider.CreateSource(Input(inputs));
        Func<BenchInsertContext> create = provider.InsertContexts(source);
        TimedPasses timed = await BenchProtocol
            .TimeAsync(
                DriverRows.Warmup(warmup),
                passes,
                async () =>
                {
                    if (state.Ran)
                    {
                        await ReadBackAsync(create, state, expected).ConfigureAwait(false);
                    }

                    await ExecuteAsync(source, statements).ConfigureAwait(false);
                    state.Checksum = default;
                    state.Ran = false;
                },
                () => pass(create, state, batches, batch)
            )
            .ConfigureAwait(false);
        await ReadBackAsync(create, state, expected).ConfigureAwait(false);
        return new RowResult(
            timed.PassesMs,
            state.Checksum.ToHex(),
            null,
            (double)timed.AllocatedBytes / ((long)passes * batches),
            timed.WarmupMs
        );
    }

    internal static void Map(EntityTypeBuilder<BenchCustomer> entity, string table, string provider)
    {
        string[] types = StoreTypes[provider];
        entity.ToTable(table);
        entity.HasKey(c => c.Id);
        entity.Property(c => c.Id).ValueGeneratedNever().HasColumnName("id").HasColumnType(types[0]);
        entity.Property(c => c.Name).HasColumnName("name").HasColumnType(types[1]).IsRequired();
        entity.Property(c => c.Email).HasColumnName("email").HasColumnType(types[2]).IsRequired();
        entity.Property(c => c.Country).HasColumnName("country").HasColumnType(types[3]).IsRequired();
        entity.Property(c => c.IsActive).HasColumnName("is_active").HasColumnType(types[4]);
        entity.Property(c => c.Visits).HasColumnName("visits").HasColumnType(types[5]);
        entity.Property(c => c.Balance).HasColumnName("balance").HasColumnType(types[6]);
        entity.Property(c => c.Score).HasColumnName("score").HasColumnType(types[7]);
        entity.Property(c => c.Created).HasColumnName("created").HasColumnType(types[8]);
        entity.Property(c => c.ExternalId).HasColumnName("external_id").HasColumnType(types[9]);
        entity.Property(c => c.Notes).HasColumnName("notes").HasColumnType(types[10]);
    }

    private static async Task<RowResult> RunAsync<TContext>(
        IReadOnlyList<byte[]> inputs,
        string options,
        int warmup,
        int passes,
        OrmProvider provider,
        Func<DatabaseSource, Func<TContext>> contexts,
        string operation,
        string unitOption,
        Func<Func<TContext>, DriverRows.PassState, int, Task> pass,
        QueryCacheCounters? counters = null
    )
    {
        int units = DriverRows.Option(options, unitOption);
        string expected = RowChecksum.Expected(operation, options);
        var state = new DriverRows.PassState();
        await using DatabaseSource source = provider.CreateSource(Input(inputs));
        Func<TContext> create = contexts(source);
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
        warmup = DriverRows.Warmup(warmup);
        TimedPasses timed = counters is null
            ? await BenchProtocol.TimeAsync(warmup, passes, setup, () => pass(create, state, units)).ConfigureAwait(false)
            : await counters.TimeAsync(warmup, passes, setup, () => pass(create, state, units)).ConfigureAwait(false);
        state.Verify(expected);
        return new RowResult(
            timed.PassesMs,
            state.Checksum.ToHex(),
            null,
            (double)timed.AllocatedBytes / ((long)passes * units),
            timed.WarmupMs
        );
    }

    private static async Task ByKeyEachAsync(Func<BenchContext> create, DriverRows.PassState state, int lookups)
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
        DriverRows.PassState state,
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

    private static async Task ProjectionEachAsync(Func<BenchContext> create, DriverRows.PassState state, int queries, int rows)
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

    [UnconditionalSuppressMessage(
        "Trimming",
        "IL2026",
        Justification = "The projection binds the constructor of the anonymous type that the query tree references."
    )]
    private static async Task ProjectionWideEachAsync(
        Func<BenchContext> create,
        DriverRows.PassState state,
        int queries,
        int rows
    )
    {
        for (int q = 0; q < queries; q++)
        {
            long start = BenchDataset.Start(q);
            await using (BenchContext context = create())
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
                {
                    state.Checksum.AddWide(c.Id, c.Name, c.IsActive, c.Visits, c.Balance, c.Score, c.Created, c.ExternalId);
                }
            }
        }

        state.Ran = true;
    }

    private static async Task BlobEachAsync(Func<BenchBlobContext> create, DriverRows.PassState state, int queries, int rows)
    {
        for (int q = 0; q < queries; q++)
        {
            await using (BenchBlobContext context = create())
            {
                List<BenchBlob> list = await context.Blobs.OrderBy(b => b.Id).Take(rows).ToListAsync().ConfigureAwait(false);
                foreach (BenchBlob blob in list)
                {
                    state.Checksum.AddBlob(blob);
                }

                int saved = await context.SaveChangesAsync().ConfigureAwait(false);
                if (saved != 0)
                {
                    throw new InvalidOperationException(saved + " unchanged arrays were saved");
                }
            }
        }

        state.Ran = true;
    }

    private static async Task PageEachAsync(Func<BenchContext> create, DriverRows.PassState state, int pages, int pageSize)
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

    private static async Task InsertEachAsync(Func<BenchInsertContext> create, DriverRows.PassState state, int batches, int batch)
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

    private static async Task UpdateEachAsync(Func<BenchInsertContext> create, DriverRows.PassState state, int batches, int batch)
    {
        for (int b = 0; b < batches; b++)
        {
            long start = 1L + b * batch;
            await using (BenchInsertContext context = create())
            {
                List<BenchCustomer> rows = await context
                    .Inserts.Where(c => c.Id >= start)
                    .OrderBy(c => c.Id)
                    .Take(batch)
                    .ToListAsync()
                    .ConfigureAwait(false);
                foreach (BenchCustomer customer in rows)
                {
                    customer.Visits++;
                }

                await context.SaveChangesAsync().ConfigureAwait(false);
            }
        }

        state.Ran = true;
    }

    private static async Task ReadBackAsync(Func<BenchInsertContext> create, DriverRows.PassState state, string expected)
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

    private static async Task ExecuteAsync(DatabaseSource source, string[] statements)
    {
        DatabaseConnection connection = await source.OpenConnectionAsync().ConfigureAwait(false);
        await using (connection.ConfigureAwait(false))
        {
            foreach (string statement in statements)
            {
                await connection.CreateCommand(statement).ExecuteAsync().ConfigureAwait(false);
            }
        }
    }

    private static byte[] Input(IReadOnlyList<byte[]> inputs) =>
        inputs.Count == 1 ? inputs[0] : throw new BenchUsageException("an orm row takes one input, the connection file");
}

// The provider an orm row runs on: its source from the connection file and the three contexts' options over that source.
internal sealed record OrmProvider(
    string Name,
    Func<byte[], DatabaseSource> CreateSource,
    Func<DatabaseSource, DbContextOptions<BenchContext>> CustomerOptions,
    Func<DatabaseSource, DbContextOptions<BenchInsertContext>> InsertOptions,
    Func<DatabaseSource, DbContextOptions<BenchBlobContext>> BlobOptions
)
{
    public Func<BenchContext> CustomerContexts(DatabaseSource source)
    {
        DbContextOptions<BenchContext> options = CustomerOptions(source);
        return () => new BenchContext(options, Name);
    }

    public Func<BenchInsertContext> InsertContexts(DatabaseSource source)
    {
        DbContextOptions<BenchInsertContext> options = InsertOptions(source);
        return () => new BenchInsertContext(options, Name);
    }

    public Func<BenchBlobContext> BlobContexts(DatabaseSource source)
    {
        DbContextOptions<BenchBlobContext> options = BlobOptions(source);
        return () => new BenchBlobContext(options, Name);
    }
}

// The model of bench_customer; bench_insert has the same columns, so the insert row's context maps the same type there.
// The store types follow the provider name, and the model cache keys on the provider, so one cached model per provider
// stays right.
internal sealed class BenchContext(DbContextOptions<BenchContext> options, string provider) : DbContext(options)
{
    public DbSet<BenchCustomer> Customers => Set<BenchCustomer>();

    protected override void OnModelCreating(ModelBuilder modelBuilder) =>
        OrmRows.Map(modelBuilder.Entity<BenchCustomer>(), OrmRows.CustomerTable, provider);
}

internal sealed class BenchInsertContext(DbContextOptions<BenchInsertContext> options, string provider) : DbContext(options)
{
    public DbSet<BenchCustomer> Inserts => Set<BenchCustomer>();

    protected override void OnModelCreating(ModelBuilder modelBuilder) =>
        OrmRows.Map(modelBuilder.Entity<BenchCustomer>(), OrmRows.InsertTable, provider);
}

internal sealed class BenchBlobContext(DbContextOptions<BenchBlobContext> options, string provider) : DbContext(options)
{
    public DbSet<BenchBlob> Blobs => Set<BenchBlob>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        // MySQL's blob ends one byte short of an array's 64 KiB.
        string content = provider switch
        {
            "postgres" => "bytea",
            "mysql" => "mediumblob",
            _ => "varbinary(max)",
        };
        EntityTypeBuilder<BenchBlob> entity = modelBuilder.Entity<BenchBlob>();
        entity.ToTable(OrmRows.BlobTable);
        entity.HasKey(b => b.Id);
        entity.Property(b => b.Id).ValueGeneratedNever().HasColumnName("id").HasColumnType("bigint");
        entity.Property(b => b.Content).HasColumnName("content").HasColumnType(content).IsRequired();
    }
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
