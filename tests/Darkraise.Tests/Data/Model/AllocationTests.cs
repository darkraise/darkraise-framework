using Darkraise.Data;
using Darkraise.Data.Drivers;
using Darkraise.Data.Metadata;
using Darkraise.Data.Providers.Postgres;
using Darkraise.Data.Testing.Model;
using Xunit;

namespace Darkraise.Tests.Data.Model;

public sealed class AllocationTests
{
    private const int Rows = 1_000;

    // While other tests run on other threads, the runtime can add a few hundred bytes (224 and 496 seen) to any pass on
    // the measuring thread, the budget's included. A pass matches its budget when they differ by less than Margin: an
    // allocation on every row adds at least 24 bytes to each of Rows rows, far above it, and a missing one removes as much.
    // A further attempt absorbs a larger one-time cost.
    private const long Margin = 1024;
    private const int Attempts = 3;

    // Every allocation of both passes is kept here, so neither the JIT's stack allocation nor dead-code removal elides one.
    private static object? sink;
    private static ScalarValue keySink;
    private static CompositeKey compositeSink;

    public sealed class ShopContext;

    public enum Colour
    {
        Red,
        Green,
    }

    public sealed class Every
    {
        public int Id { get; set; }

        public bool Flag { get; set; }

        public short Small { get; set; }

        public long Large { get; set; }

        public float Real { get; set; }

        public double Wide { get; set; }

        public decimal Money { get; set; }

        public Guid Token { get; set; }

        public DateOnly Day { get; set; }

        public TimeOnly Clock { get; set; }

        public DateTime Stamp { get; set; }

        public DateTimeOffset Offset { get; set; }

        public TimeSpan Span { get; set; }

        public string Name { get; set; } = "";

        public byte[] Data { get; set; } = [];

        public bool? NFlag { get; set; }

        public short? NSmall { get; set; }

        public int? NNumber { get; set; }

        public long? NLarge { get; set; }

        public float? NReal { get; set; }

        public double? NWide { get; set; }

        public decimal? NMoney { get; set; }

        public Guid? NToken { get; set; }

        public DateOnly? NDay { get; set; }

        public TimeOnly? NClock { get; set; }

        public DateTime? NStamp { get; set; }

        public DateTimeOffset? NOffset { get; set; }

        public TimeSpan? NSpan { get; set; }

        public string? Note { get; set; }

        public byte[]? NData { get; set; }

        public Colour Shade { get; set; }

        public Colour ShadeText { get; set; }

        public Colour? NShade { get; set; }

        public Colour? NShadeText { get; set; }
    }

    public sealed class Seventy
    {
        public int CustomerId { get; set; }

        public int Number { get; set; }

        public int P01 { get; set; }

        public int P02 { get; set; }

        public int P03 { get; set; }

        public int P04 { get; set; }

        public int P05 { get; set; }

        public int P06 { get; set; }

        public int P07 { get; set; }

        public int P08 { get; set; }

        public int P09 { get; set; }

        public int P10 { get; set; }

        public int P11 { get; set; }

        public int P12 { get; set; }

        public int P13 { get; set; }

        public int P14 { get; set; }

        public int P15 { get; set; }

        public int P16 { get; set; }

        public int P17 { get; set; }

        public int P18 { get; set; }

        public int P19 { get; set; }

        public int P20 { get; set; }

        public int P21 { get; set; }

        public int P22 { get; set; }

        public int P23 { get; set; }

        public int P24 { get; set; }

        public int P25 { get; set; }

        public int P26 { get; set; }

        public int P27 { get; set; }

        public int P28 { get; set; }

        public int P29 { get; set; }

        public int P30 { get; set; }

        public int P31 { get; set; }

        public int P32 { get; set; }

        public int P33 { get; set; }

        public int P34 { get; set; }

        public int P35 { get; set; }

        public int P36 { get; set; }

        public int P37 { get; set; }

        public int P38 { get; set; }

        public int P39 { get; set; }

        public int P40 { get; set; }

        public int P41 { get; set; }

        public int P42 { get; set; }

        public int P43 { get; set; }

        public int P44 { get; set; }

        public int P45 { get; set; }

        public int P46 { get; set; }

        public int P47 { get; set; }

        public int P48 { get; set; }

        public int P49 { get; set; }

        public int P50 { get; set; }

        public int P51 { get; set; }

        public int P52 { get; set; }

        public int P53 { get; set; }

        public int P54 { get; set; }

        public int P55 { get; set; }

        public int P56 { get; set; }

        public int P57 { get; set; }

        public int P58 { get; set; }

        public int P59 { get; set; }

        public int P60 { get; set; }

        public int P61 { get; set; }

        public int P62 { get; set; }

        public int P63 { get; set; }

        public int P64 { get; set; }

        public int P65 { get; set; }

        public int P66 { get; set; }

        public int P67 { get; set; }

        public int P68 { get; set; }
    }

    [Theory]
    [InlineData(nameof(Every))]
    [InlineData(nameof(Seventy))]
    public void Per_row_paths_allocate_only_the_budget(string entity)
    {
        RuntimeModel model = BuildModel();
        if (entity == nameof(Every))
            Check(Type<Every>(model), static () => new Every());
        else
            Check(Type<Seventy>(model), static () => new Seventy());
    }

    private static void Check<TEntity>(RuntimeEntityType<TEntity> entityType, Func<TEntity> create)
        where TEntity : class
    {
        TestRowReader reader = new(
            [.. entityType.Properties.Select(property => property.Column)],
            [.. Enumerable.Range(0, Rows).Select(row => Row(entityType, row))]
        );
        EntityMaterializer<TEntity> materializer = EntityMaterializer<TEntity>.For(entityType, reader);
        int[] byteOrdinals =
        [
            .. entityType.Properties.Where(property => property.Kind == ScalarKind.Bytes).Select(property => property.Index),
        ];

        Assert.Equal(0UL, Measured(entityType, reader, materializer, out _));
        Budget(entityType, reader, byteOrdinals, create);

        long measured = 0;
        long budget = 0;
        for (int attempt = 0; attempt < Attempts; attempt++)
        {
            Assert.Equal(0UL, Measured(entityType, reader, materializer, out measured));
            budget = Budget(entityType, reader, byteOrdinals, create);
            if (Math.Abs(measured - budget) < Margin)
                break;
        }
        Assert.InRange(measured, budget - Margin + 1, budget + Margin - 1);
    }

    // Materializes each row, writes every property, snapshots, compares and keys the entity, from the entity and from the
    // row; returns the change bits seen, which must be none.
    private static ulong Measured<TEntity>(
        RuntimeEntityType<TEntity> entityType,
        TestRowReader reader,
        EntityMaterializer<TEntity> materializer,
        out long allocated
    )
        where TEntity : class
    {
        CountingParameterWriter writer = new();
        IReadOnlyList<ColumnBinder<TEntity>> binders = entityType.Binders;
        Span<ulong> changed = stackalloc ulong[entityType.ChangeWords];
        ulong changes = 0;
        reader.Rewind();
        long before = GC.GetAllocatedBytesForCurrentThread();
        while (Next(reader))
        {
            TEntity entity = materializer.Materialize(reader);
            sink = entity;
            for (int i = 0; i < binders.Count; i++)
                binders[i].Write(entity, writer);
            ScalarValue[] snapshot = entityType.Snapshot(entity);
            sink = snapshot;
            entityType.Compare(entity, snapshot, changed);
            foreach (ulong word in changed)
                changes |= word;
            if (entityType.HasCompositeKey)
            {
                compositeSink = entityType.GetCompositeKey(entity);
                compositeSink = materializer.ReadCompositeKey(reader);
            }
            else
            {
                keySink = entityType.GetKey(entity);
                keySink = materializer.ReadKey(reader);
            }
        }
        allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        return changes;
    }

    // The same rows, allocating by hand what the paths may: the entity, the snapshot array, a copy of each byte array
    // and, for a composite key, one key array from the entity and one from the row.
    private static long Budget<TEntity>(
        RuntimeEntityType<TEntity> entityType,
        TestRowReader reader,
        int[] byteOrdinals,
        Func<TEntity> create
    )
        where TEntity : class
    {
        int count = entityType.Properties.Count;
        int keyCount = entityType.Key.Properties.Count;
        reader.Rewind();
        long before = GC.GetAllocatedBytesForCurrentThread();
        while (Next(reader))
        {
            sink = create();
            sink = new ScalarValue[count];
            foreach (int ordinal in byteOrdinals)
            {
                if (!reader.IsNull(ordinal))
                    sink = new byte[reader.GetBytes(ordinal).Length];
            }
            if (entityType.HasCompositeKey)
            {
                compositeSink = new CompositeKey(new ScalarValue[keyCount]);
                compositeSink = new CompositeKey(new ScalarValue[keyCount]);
            }
        }
        return GC.GetAllocatedBytesForCurrentThread() - before;
    }

    // TestRowReader completes every read synchronously, so the passes need no await.
    private static bool Next(TestRowReader reader)
    {
        ValueTask<bool> read = reader.ReadAsync();
        return read.IsCompleted ? read.Result : throw new InvalidOperationException("A test reader read did not complete.");
    }

    // Even rows hold NULL in every nullable column.
    private static object?[] Row(RuntimeEntityType entityType, int row) =>
        [
            .. entityType.Properties.Select(property =>
                property.IsNullable && row % 2 == 0 ? null
                : property.EnumAsString ? nameof(Colour.Green)
                : Value(property.Kind)
            ),
        ];

    private static object Value(ScalarKind kind) =>
        kind switch
        {
            ScalarKind.Boolean => true,
            ScalarKind.Int16 => (short)1,
            ScalarKind.Int32 => 1,
            ScalarKind.Int64 => 1L,
            ScalarKind.Single => 1.5f,
            ScalarKind.Double => 1.5,
            ScalarKind.Decimal => 1.5m,
            ScalarKind.String => "text",
            ScalarKind.Bytes => new byte[] { 1, 2 },
            ScalarKind.Guid => new Guid([1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16]),
            ScalarKind.DateOnly => new DateOnly(2026, 12, 2),
            ScalarKind.TimeOnly => new TimeOnly(10, 30),
            ScalarKind.DateTime => new DateTime(2026, 12, 2, 10, 30, 0, DateTimeKind.Utc),
            ScalarKind.DateTimeOffset => new DateTimeOffset(2026, 12, 2, 10, 30, 0, TimeSpan.FromHours(1)),
            ScalarKind.TimeSpan => TimeSpan.FromMinutes(5),
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };

    private static RuntimeEntityType<TEntity> Type<TEntity>(RuntimeModel model)
        where TEntity : class => Assert.IsType<RuntimeEntityType<TEntity>>(model.FindEntityType(typeof(TEntity)));

    private static RuntimeModel BuildModel()
    {
        ModelBuilder model = new();
        model.Entity<Every>(every =>
        {
            every.Property(e => e.ShadeText).HasConversion<string>();
            every.Property(e => e.NShade);
            every.Property(e => e.NShadeText).HasConversion<string>();
        });
        model.Entity<Seventy>().HasKey(nameof(Seventy.CustomerId), nameof(Seventy.Number));
        return model.Build(typeof(ShopContext), PostgresStoreTypeMapping.Instance, NullabilityReaders.Create());
    }
}
