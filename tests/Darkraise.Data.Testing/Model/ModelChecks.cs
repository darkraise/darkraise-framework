using System.Diagnostics.CodeAnalysis;
using Darkraise.Data.ChangeTracking;
using Darkraise.Data.Drivers;
using Darkraise.Data.Metadata;
#if DATA_DRIVER_POSTGRES
using Darkraise.Data.Providers.Postgres;
using static Darkraise.Data.Testing.Model.Entities;
#endif

namespace Darkraise.Data.Testing.Model;

/// <summary>
/// Server-less checks of the entity model, run in both hosts as rows of server <c>local</c>. Every check that builds a
/// model needs the PostgreSQL provider; <see cref="Scalar_values"/> needs none.
/// </summary>
public static class ModelChecks
{
#if DATA_DRIVER_POSTGRES
    private const string ConnectionString = "Host=localhost;Username=none;Database=none";

    public static async Task Every_kind_model(DatabaseServer server, CancellationToken cancellation)
    {
        RuntimeModel model = new EveryKindContext(Options<EveryKindContext>()).GetModel();
        Check.Equal(4, model.EntityTypes.Count, "entity types");
        string debug = model.ToDebugString();
        Check.True(
            debug.Contains("  Property NText column NText text null kind String", StringComparison.Ordinal),
            "a string? property's column is null"
        );
        Check.True(
            debug.Contains("  Property Text column Text text not null kind String", StringComparison.Ordinal),
            "a string property's column is not null"
        );

        await EntityRoundTrips(Type<Kinds>(model), cancellation).ConfigureAwait(false);
        await EntityRoundTrips(Type<Enums>(model), cancellation).ConfigureAwait(false);
        await EntityRoundTrips(Type<Seventy>(model), cancellation).ConfigureAwait(false);
        await EntityRoundTrips(Type<Derived>(model), cancellation).ConfigureAwait(false);

        RuntimeEntityType<Kinds> kinds = Type<Kinds>(model);
        Kinds inPlace = new() { Blob = [1, 2] };
        ScalarValue[] snapshot = kinds.Snapshot(inPlace);
        inPlace.Blob[0]++;
        ulong[] changed = new ulong[kinds.ChangeWords];
        kinds.Compare(inPlace, snapshot, changed);
        Check.True(OnlyBit(changed, Index(kinds, nameof(Kinds.Blob))), "a byte array changed in place is one change");

        PropertyValuesOf(kinds, Sample(), "set");
        PropertyValuesOf(kinds, new Kinds { Text = "t", Blob = [] }, "null");
    }

    // PropertyValues over every scalar kind and its nullable form: GetValue<T>, ToObject, both SetValues and Clone.
    private static void PropertyValuesOf(RuntimeEntityType<Kinds> kinds, Kinds sample, string what)
    {
        PropertyValues values = new ArrayPropertyValues(kinds, [.. kinds.Properties.Select(property => Default(property))]);
        values.SetValues(sample);
        Kinds read = (Kinds)values.ToObject();
        Check.True(!ReferenceEquals(read, sample), $"{what}: ToObject returns a new entity");
        foreach (Kinds entity in (Kinds[])[sample, read])
        {
            Same(values, nameof(Kinds.Id), entity.Id, what);
            Same(values, nameof(Kinds.Flag), entity.Flag, what);
            Same(values, nameof(Kinds.Small), entity.Small, what);
            Same(values, nameof(Kinds.Large), entity.Large, what);
            Same(values, nameof(Kinds.Real), entity.Real, what);
            Same(values, nameof(Kinds.Wide), entity.Wide, what);
            Same(values, nameof(Kinds.Money), entity.Money, what);
            Same(values, nameof(Kinds.Token), entity.Token, what);
            Same(values, nameof(Kinds.Day), entity.Day, what);
            Same(values, nameof(Kinds.Clock), entity.Clock, what);
            Same(values, nameof(Kinds.Stamp), entity.Stamp, what);
            Same(values, nameof(Kinds.Offset), entity.Offset, what);
            Same(values, nameof(Kinds.Span), entity.Span, what);
            Same(values, nameof(Kinds.Text), entity.Text, what);
            Same(values, nameof(Kinds.Blob), entity.Blob, what);
            Same(values, nameof(Kinds.NFlag), entity.NFlag, what);
            Same(values, nameof(Kinds.NSmall), entity.NSmall, what);
            Same(values, nameof(Kinds.NNumber), entity.NNumber, what);
            Same(values, nameof(Kinds.NLarge), entity.NLarge, what);
            Same(values, nameof(Kinds.NReal), entity.NReal, what);
            Same(values, nameof(Kinds.NWide), entity.NWide, what);
            Same(values, nameof(Kinds.NMoney), entity.NMoney, what);
            Same(values, nameof(Kinds.NToken), entity.NToken, what);
            Same(values, nameof(Kinds.NDay), entity.NDay, what);
            Same(values, nameof(Kinds.NClock), entity.NClock, what);
            Same(values, nameof(Kinds.NStamp), entity.NStamp, what);
            Same(values, nameof(Kinds.NOffset), entity.NOffset, what);
            Same(values, nameof(Kinds.NSpan), entity.NSpan, what);
            Same(values, nameof(Kinds.NText), entity.NText, what);
            Same(values, nameof(Kinds.NBlob), entity.NBlob, what);
        }

        Dictionary<string, object?> named = values.Properties.ToDictionary(name => name, name => values[name]);
        PropertyValues copied = new ArrayPropertyValues(kinds, [.. kinds.Properties.Select(property => Default(property))]);
        copied.SetValues(named);
        foreach (string name in values.Properties)
            Check.True(Same(values[name], copied[name]), $"{what}: {name} written back from a dictionary");

        PropertyValues clone = values.Clone();
        foreach (string name in values.Properties)
            Check.True(Same(values[name], clone[name]), $"{what}: {name} cloned");
        foreach (string name in (string[])[nameof(Kinds.Blob), nameof(Kinds.NBlob)])
        {
            if (clone[name] is not byte[] { Length: > 0 } cloned)
                continue;
            byte[] before = [.. (byte[])values[name]!];
            cloned[0]++;
            Check.True(Same(before, values[name]), $"{what}: {name} changed in place in the clone stays as it was in the source");
        }
    }

    private static Kinds Sample() =>
        new()
        {
            Id = 3,
            Flag = true,
            Small = 2,
            Large = 5_000_000_000,
            Real = 1.5f,
            Wide = 2.5,
            Money = 3.25m,
            Token = new Guid(7, 0, 0, new byte[8]),
            Day = new DateOnly(2026, 12, 8),
            Clock = new TimeOnly(9, 15),
            Stamp = new DateTime(2026, 12, 8, 9, 15, 0, DateTimeKind.Utc),
            Offset = new DateTimeOffset(2026, 12, 8, 9, 15, 0, TimeSpan.FromHours(2)),
            Span = TimeSpan.FromMinutes(7),
            Text = "text",
            Blob = [1, 2],
            NFlag = false,
            NSmall = 4,
            NNumber = 6,
            NLarge = 8,
            NReal = 0.5f,
            NWide = 0.25,
            NMoney = 1.75m,
            NToken = new Guid(9, 0, 0, new byte[8]),
            NDay = new DateOnly(2026, 1, 2),
            NClock = new TimeOnly(1, 2),
            NStamp = new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc),
            NOffset = new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero),
            NSpan = TimeSpan.FromSeconds(3),
            NText = "n",
            NBlob = [3],
        };

    // A value the property accepts: its CLR default, or an empty string or array for a non-nullable reference type.
    private static object? Default(RuntimeProperty property) =>
        property.ClrType == typeof(string) && !property.IsNullable ? ""
        : property.ClrType == typeof(byte[]) && !property.IsNullable ? Array.Empty<byte>()
        : null;

    private static void Same<T>(PropertyValues values, string name, T expected, string what) =>
        Check.True(Same(expected, values.GetValue<T>(name)), $"{what}: GetValue<{typeof(T).Name}>({name})");

    public static Task Startup_failures_under_aot(DatabaseServer server, CancellationToken cancellation)
    {
        FailureLine(new GetOnlyContext(Options<GetOnlyContext>()), "GetOnly.Count", ["private set;", "[NotMapped]"]);
        FailureLine(new UnnamedShadeContext(Options<UnnamedShadeContext>()), "UnnamedShade.Shade", ["Property(e => e.Shade)"]);
        FailureLine(
            new FlagsTextContext(Options<FlagsTextContext>()),
            "FlagsText.Choice",
            ["[Flags]", "remove HasConversion<string>()"]
        );
        FailureLine(
            new NullSetContext(Options<NullSetContext>()),
            "NullSetContext.KindRows",
            ["=> Set<Kinds>()", "KindRows = Set<Kinds>();"]
        );

        RuntimeEntityType derived = Type<Derived>(new PrivateSetContext(Options<PrivateSetContext>()).GetModel());
        Check.Equal(
            "Id, Code, Name",
            string.Join(", ", derived.Properties.Select(property => property.Name)),
            "a base class's private set properties are mapped"
        );
        return Task.CompletedTask;
    }

    [UnconditionalSuppressMessage(
        "Trimming",
        "IL2026",
        Justification = "A3: the one anonymous-type HasKey case the data test app publishes"
    )]
    public static Task Anonymous_key(DatabaseServer server, CancellationToken cancellation)
    {
        ModelBuilder anonymous = new();
        anonymous.Entity<Pair>().HasKey(pair => new { pair.A, pair.B });
        ModelBuilder named = new();
        named.Entity<Pair>().HasKey(nameof(Pair.A), nameof(Pair.B));

        Check.Equal(Build(named).ToDebugString(), Build(anonymous).ToDebugString(), "the anonymous-type key");
        return Task.CompletedTask;
    }

    // Materializes two rows, writes every property and compares what arrived with the row, keys the entity as its row,
    // then reads each column of the second row into an entity of the first and finds exactly that property changed.
    private static async Task EntityRoundTrips<
        [DynamicallyAccessedMembers(
            DynamicallyAccessedMemberTypes.PublicProperties | DynamicallyAccessedMemberTypes.PublicParameterlessConstructor
        )]
            TEntity
    >(RuntimeEntityType<TEntity> entityType, CancellationToken cancellation)
        where TEntity : class
    {
        string entity = typeof(TEntity).Name;
        string[] columns = [.. entityType.Properties.Select(property => property.Column)];
        object?[][] rows = [Row(entityType, 0), Row(entityType, 1)];

        TestRowReader reader = new(columns, rows);
        EntityMaterializer<TEntity> materializer = EntityMaterializer<TEntity>.For(entityType, reader);
        foreach (object?[] row in rows)
        {
            Check.True(await reader.ReadAsync(cancellation).ConfigureAwait(false), $"{entity}: the reader has its row");
            TEntity read = materializer.Materialize(reader);
            RecordingParameterWriter writer = new();
            foreach (ColumnBinder<TEntity> binder in entityType.Binders)
                binder.Write(read, writer);
            for (int i = 0; i < row.Length; i++)
            {
                string property = $"{entity}.{entityType.Properties[i].Name}";
                Check.Equal(entityType.Properties[i].Kind, writer.Written[i].Kind, $"{property}: written kind");
                Check.True(Same(row[i], writer.Written[i].Value), $"{property}: written value");
            }
            Check.True(
                entityType.HasCompositeKey
                    ? entityType.GetCompositeKey(read) == materializer.ReadCompositeKey(reader)
                    : entityType.GetKey(read) == materializer.ReadKey(reader),
                $"{entity}: the entity's key is its row's key"
            );
        }

        TestRowReader first = new(columns, [rows[0]]);
        TestRowReader second = new(columns, [rows[1]]);
        Check.True(await first.ReadAsync(cancellation).ConfigureAwait(false), $"{entity}: the first row");
        Check.True(await second.ReadAsync(cancellation).ConfigureAwait(false), $"{entity}: the second row");
        TEntity changing = EntityMaterializer<TEntity>.For(entityType, first).Materialize(first);
        ScalarValue[] snapshot = entityType.Snapshot(changing);
        ulong[] changed = new ulong[entityType.ChangeWords];
        entityType.Compare(changing, snapshot, changed);
        Check.True(changed.All(word => word == 0), $"{entity}: an unchanged entity reports no change");
        for (int i = 0; i < columns.Length; i++)
        {
            entityType.Binders[i].Read(second, i, changing);
            entityType.Compare(changing, snapshot, changed);
            Check.True(OnlyBit(changed, i), $"{entity}.{entityType.Properties[i].Name}: one change, one bit");
            entityType.Binders[i].Read(first, i, changing);
        }
    }

    // Row 0 holds a value in every column; row 1 another value, and NULL in every nullable column.
    private static object?[] Row(RuntimeEntityType entityType, int row) =>
        [
            .. entityType.Properties.Select(property =>
                property.IsNullable && row == 1 ? null
                : property.EnumAsString ? (row == 0 ? "Red" : "Green")
                : Value(property.Kind, row)
            ),
        ];

    private static object Value(ScalarKind kind, int row) =>
        kind switch
        {
            ScalarKind.Boolean => row == 0,
            ScalarKind.Int16 => (short)(1 + row),
            ScalarKind.Int32 => 1 + row,
            ScalarKind.Int64 => 1L + row,
            ScalarKind.Single => 1.5f + row,
            ScalarKind.Double => 1.5 + row,
            ScalarKind.Decimal => 1.5m + row,
            ScalarKind.String => $"text{row}",
            ScalarKind.Bytes => new byte[] { 1, (byte)row },
            ScalarKind.Guid => new Guid(1 + row, 0, 0, new byte[8]),
            ScalarKind.DateOnly => new DateOnly(2026, 12, 2 + row),
            ScalarKind.TimeOnly => new TimeOnly(10, 30 + row),
            ScalarKind.DateTime => new DateTime(2026, 12, 2 + row, 10, 30, 0, DateTimeKind.Utc),
            ScalarKind.DateTimeOffset => new DateTimeOffset(2026, 12, 2, 10, 30, 0, TimeSpan.FromHours(1 + row)),
            ScalarKind.TimeSpan => TimeSpan.FromMinutes(5 + row),
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };

    private static bool Same(object? expected, object? actual) =>
        expected is byte[] bytes && actual is byte[] other ? bytes.AsSpan().SequenceEqual(other) : Equals(expected, actual);

    private static bool OnlyBit(ulong[] changed, int index)
    {
        for (int word = 0; word < changed.Length; word++)
        {
            ulong expected = word == index / 64 ? 1UL << (index % 64) : 0;
            if (changed[word] != expected)
                return false;
        }
        return true;
    }

    private static int Index(RuntimeEntityType entityType, string property) =>
        entityType.Properties.Single(mapped => mapped.Name == property).Index;

    private static void FailureLine(DbContext context, string member, string[] fixes)
    {
        string contextName = context.GetType().Name;
        string? message = null;
        try
        {
            context.GetModel();
        }
        catch (InvalidOperationException exception)
        {
            message = exception.Message;
        }
        Check.True(message is not null, $"{contextName}: the model build fails");
        string prefix = $"- {contextName}: {member}: ";
        string[] lines = [.. message!.Split('\n').Where(line => line.StartsWith(prefix, StringComparison.Ordinal))];
        Check.Equal(1, lines.Length, $"{contextName}: failure lines starting {prefix}");
        foreach (string fix in fixes)
            Check.True(lines[0].Contains(fix, StringComparison.Ordinal), $"{member}: the failure line names {fix}");
    }

    private static RuntimeEntityType<TEntity> Type<
        [DynamicallyAccessedMembers(
            DynamicallyAccessedMemberTypes.PublicProperties | DynamicallyAccessedMemberTypes.PublicParameterlessConstructor
        )]
            TEntity
    >(RuntimeModel model)
        where TEntity : class =>
        model.FindEntityType(typeof(TEntity)) as RuntimeEntityType<TEntity>
        ?? throw new BehaviourFailedException($"{typeof(TEntity).Name}: not in the model");

    private static RuntimeModel Build(ModelBuilder model) =>
        model.Build(typeof(ModelChecks), PostgresStoreTypeMapping.Instance, NullabilityReaders.Create());

    private static DbContextOptions<TContext> Options<
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] TContext
    >()
        where TContext : DbContext => new DbContextOptionsBuilder<TContext>().UsePostgres(ConnectionString).Options;
#endif

    public static Task Scalar_values(DatabaseServer server, CancellationToken cancellation)
    {
        DateTime utcMax = DateTime.SpecifyKind(DateTime.MaxValue, DateTimeKind.Utc);
        DateTimeOffset offset = new(2026, 12, 2, 10, 30, 0, TimeSpan.FromMinutes(330));
        Guid guid = new([1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16]);
        Check.Equal(true, ScalarValue.From(true).AsBoolean(), "Boolean");
        Check.Equal(short.MinValue, ScalarValue.From(short.MinValue).AsInt16(), "Int16");
        Check.Equal(int.MinValue, ScalarValue.From(int.MinValue).AsInt32(), "Int32");
        Check.Equal(long.MaxValue, ScalarValue.From(long.MaxValue).AsInt64(), "Int64");
        Check.Equal(float.Epsilon, ScalarValue.From(float.Epsilon).AsSingle(), "Single");
        Check.Equal(-double.MaxValue, ScalarValue.From(-double.MaxValue).AsDouble(), "Double");
        Check.Equal(decimal.MaxValue, ScalarValue.From(decimal.MaxValue).AsDecimal(), "Decimal");
        Check.Equal("é", ScalarValue.From("é").AsString(), "String");
        Check.True(ScalarValue.From(new byte[] { 0, 255 }).AsBytes().AsSpan().SequenceEqual(new byte[] { 0, 255 }), "Bytes");
        Check.Equal(guid, ScalarValue.From(guid).AsGuid(), "Guid");
        Check.Equal(DateOnly.MaxValue, ScalarValue.From(DateOnly.MaxValue).AsDateOnly(), "DateOnly");
        Check.Equal(TimeOnly.MaxValue, ScalarValue.From(TimeOnly.MaxValue).AsTimeOnly(), "TimeOnly");
        DateTime readMax = ScalarValue.From(utcMax).AsDateTime();
        Check.Equal((utcMax.Ticks, utcMax.Kind), (readMax.Ticks, readMax.Kind), "DateTime");
        DateTimeOffset readOffset = ScalarValue.From(offset).AsDateTimeOffset();
        Check.Equal((offset.Ticks, offset.Offset), (readOffset.Ticks, readOffset.Offset), "DateTimeOffset");
        Check.Equal(TimeSpan.MinValue, ScalarValue.From(TimeSpan.MinValue).AsTimeSpan(), "TimeSpan");

        foreach (ScalarKind kind in Enum.GetValues<ScalarKind>())
        {
            ScalarValue none = ScalarValue.Null(kind);
            Check.True(none.IsNull && none.Kind == kind, $"{kind}: the null keeps its kind");
        }
        Check.True(Throws(() => ScalarValue.From(1).AsInt64()), "As of another kind throws");
        Check.True(Throws(() => ScalarValue.Null(ScalarKind.Int32).AsInt32()), "As of a null throws");

        Check.True(Same(ScalarValue.From(1.0m), ScalarValue.From(1.00m)), "1.0m equals 1.00m");
        Check.True(
            Same(
                ScalarValue.From(new DateTime(2026, 12, 2, 0, 0, 0, DateTimeKind.Utc)),
                ScalarValue.From(new DateTime(2026, 12, 2, 0, 0, 0, DateTimeKind.Local))
            ),
            "a DateTime's Kind is ignored"
        );
        Check.True(Same(ScalarValue.From(double.NaN), ScalarValue.From(double.NaN)), "NaN equals NaN");
        Check.True(Same(ScalarValue.From(new byte[] { 1, 2 }), ScalarValue.From(new byte[] { 1, 2 })), "bytes by content");
        Check.True(ScalarValue.From(new byte[] { 1, 2 }) != ScalarValue.From(new byte[] { 1, 3 }), "other bytes differ");
        Check.True(Same(ScalarValue.Null(ScalarKind.Int32), ScalarValue.Null(ScalarKind.Int32)), "a null equals its kind's");
        Check.True(ScalarValue.Null(ScalarKind.Int32) != ScalarValue.Null(ScalarKind.Int64), "nulls of two kinds differ");
        Check.True(ScalarValue.Null(ScalarKind.Int32) != ScalarValue.From(0), "a null differs from zero");

        CompositeKey key = new([ScalarValue.From(7), ScalarValue.From(new byte[] { 1, 2 }), ScalarValue.From(1.0m)]);
        CompositeKey same = new([ScalarValue.From(7), ScalarValue.From(new byte[] { 1, 2 }), ScalarValue.From(1.00m)]);
        Dictionary<CompositeKey, int> keys = new() { [key] = 1 };
        Check.True(key == same && key.GetHashCode() == same.GetHashCode(), "composite keys over equal values are equal");
        Check.True(keys.TryGetValue(same, out int found) && found == 1, "a composite key finds its entry");
        return Task.CompletedTask;
    }

    private static bool Same(ScalarValue left, ScalarValue right) =>
        left == right && left.Equals((object)right) && left.GetHashCode() == right.GetHashCode();

    private static bool Throws(Action action)
    {
        try
        {
            action();
            return false;
        }
        catch (InvalidOperationException)
        {
            return true;
        }
    }
}
