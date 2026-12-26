#if DATA_DRIVER_POSTGRES || DATA_DRIVER_MYSQL || DATA_DRIVER_SQLSERVER
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using Darkraise.Data.Drivers;
using Darkraise.Data.Metadata;
using Darkraise.Data.Testing.Model;
using static Darkraise.Data.Testing.Model.Entities;

namespace Darkraise.Data.Testing.Behaviour.Orm;

/// <summary>
/// The entity model's binders and materializer against each provider, through hand-written SQL on the context's own
/// connection, so values read back as a model read takes them (a MySQL DATETIME as Utc).
/// </summary>
public static class Model
{
    public static async Task Entities_round_trip_through_the_binders(DatabaseServer server, CancellationToken cancellation)
    {
        await using var scope = await ServerScope.OpenAsync(server, cancellation).ConfigureAwait(false);
        await using var context = new EveryKindContext(scope.Options<EveryKindContext>());
        RuntimeModel model = context.GetModel();
        var sql = new Sql(scope);
        DatabaseConnection connection = await context
            .Connection.RentAsync(nameof(Entities_round_trip_through_the_binders), cancellation)
            .ConfigureAwait(false);
        try
        {
            await RoundTripAsync(sql, connection, EntityType<Kinds>(model), cancellation).ConfigureAwait(false);
            await RoundTripAsync(sql, connection, EntityType<Enums>(model), cancellation).ConfigureAwait(false);
            await RoundTripAsync(sql, connection, EntityType<Seventy>(model), cancellation).ConfigureAwait(false);
            await RoundTripAsync(sql, connection, EntityType<Derived>(model), cancellation).ConfigureAwait(false);
        }
        finally
        {
            await context.Connection.ReturnAsync().ConfigureAwait(false);
        }
    }

    public static async Task Narrowing_enums_out_of_range_throw(DatabaseServer server, CancellationToken cancellation)
    {
        await using var scope = await ServerScope.OpenAsync(server, cancellation).ConfigureAwait(false);
        await using var context = new EveryKindContext(scope.Options<EveryKindContext>());
        RuntimeEntityType<Enums> enums = EntityType<Enums>(context.GetModel());
        var sql = new Sql(scope);
        (string Property, string Value)[] cases =
        [
            (nameof(Enums.EByte), "300"),
            (nameof(Enums.ESByte), "-200"),
            (nameof(Enums.EUShort), "70000"),
            (nameof(Enums.EUInt), "5000000000"),
        ];
        DatabaseConnection connection = await context
            .Connection.RentAsync(nameof(Narrowing_enums_out_of_range_throw), cancellation)
            .ConfigureAwait(false);
        try
        {
            Enums[] valid = Entities(enums, rows: 1);
            await CreateAsync(sql, connection, enums, cancellation).ConfigureAwait(false);
            for (int i = 0; i < cases.Length; i++)
            {
                await InsertAsync(sql, connection, enums, valid[0], cancellation).ConfigureAwait(false);
                // Each row is inserted with the valid entity's key, then moved to its own key with one column out of range.
                await connection
                    .CreateCommand(
                        string.Create(
                            CultureInfo.InvariantCulture,
                            $"UPDATE {sql.Table(enums)} SET {sql.Quote(cases[i].Property)} = {cases[i].Value}, {sql.Quote("Id")} = {i + 1} WHERE {sql.Quote("Id")} = {valid[0].Id}"
                        )
                    )
                    .ExecuteAsync(cancellation)
                    .ConfigureAwait(false);
            }

            RowReader reader = await SelectAsync(sql, connection, enums, cancellation).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                EntityMaterializer<Enums> materializer = EntityMaterializer<Enums>.For(enums, reader);
                foreach ((string property, string value) in cases)
                {
                    Check.True(await reader.ReadAsync(cancellation).ConfigureAwait(false), $"the row of {property}");
                    InvalidOperationException thrown = await Check
                        .ThrowsAsync<InvalidOperationException>(
                            () =>
                            {
                                materializer.Materialize(reader);
                                return Task.CompletedTask;
                            },
                            $"{property} holding {value}"
                        )
                        .ConfigureAwait(false);
                    Check.True(
                        thrown.Message.Contains($"{nameof(Enums)}.{property}", StringComparison.Ordinal),
                        $"{property}: the message names the entity and the property"
                    );
                    Check.True(
                        !thrown.Message.Contains(value.TrimStart('-'), StringComparison.Ordinal),
                        $"{property}: the message does not carry the value"
                    );
                }
                Check.True(!await reader.ReadAsync(cancellation).ConfigureAwait(false), "one row per case");
            }
        }
        finally
        {
            await context.Connection.ReturnAsync().ConfigureAwait(false);
        }
    }

    // Two entities per type, made by materializing in-memory rows: the first with a value in every column, the second
    // with other values and NULL in every nullable column. Each is inserted through its binders, read back through the
    // materializer, and every property compared with what was written.
    private static async Task RoundTripAsync<
        [DynamicallyAccessedMembers(
            DynamicallyAccessedMemberTypes.PublicProperties | DynamicallyAccessedMemberTypes.PublicParameterlessConstructor
        )]
            TEntity
    >(Sql sql, DatabaseConnection connection, RuntimeEntityType<TEntity> entityType, CancellationToken cancellation)
        where TEntity : class
    {
        string entity = typeof(TEntity).Name;
        TEntity[] written = Entities(entityType, rows: 2);
        await CreateAsync(sql, connection, entityType, cancellation).ConfigureAwait(false);
        foreach (TEntity row in written)
            await InsertAsync(sql, connection, entityType, row, cancellation).ConfigureAwait(false);

        RowReader reader = await SelectAsync(sql, connection, entityType, cancellation).ConfigureAwait(false);
        await using (reader.ConfigureAwait(false))
        {
            EntityMaterializer<TEntity> materializer = EntityMaterializer<TEntity>.For(entityType, reader);
            bool[] found = new bool[written.Length];
            for (int i = 0; i < written.Length; i++)
            {
                Check.True(await reader.ReadAsync(cancellation).ConfigureAwait(false), $"{entity}: row {i} reads back");
                TEntity read = materializer.Materialize(reader);
                // The rows come back in key order, which need not be the order written.
                int row = Array.FindIndex(written, candidate => SameKey(entityType, candidate, read));
                Check.True(row >= 0 && !found[row], $"{entity}: the row read back has the key of a row written once");
                found[row] = true;
                IReadOnlyList<(ScalarKind Kind, object? Value)> expected = Written(entityType, written[row]);
                IReadOnlyList<(ScalarKind Kind, object? Value)> actual = Written(entityType, read);
                for (int column = 0; column < expected.Count; column++)
                {
                    string property = $"{entity}.{entityType.Properties[column].Name} (row {row})";
                    Check.Equal(expected[column].Kind, actual[column].Kind, $"{property}: kind");
                    Check.True(
                        Same(expected[column].Value, actual[column].Value),
                        $"{property}: the value read back is the value written"
                    );
                }
            }
            Check.True(!await reader.ReadAsync(cancellation).ConfigureAwait(false), $"{entity}: two rows only");
        }
    }

    private static TEntity[] Entities<
        [DynamicallyAccessedMembers(
            DynamicallyAccessedMemberTypes.PublicProperties | DynamicallyAccessedMemberTypes.PublicParameterlessConstructor
        )]
            TEntity
    >(RuntimeEntityType<TEntity> entityType, int rows)
        where TEntity : class
    {
        object?[][] values = [.. Enumerable.Range(0, rows).Select(row => Row(entityType, row))];
        TestRowReader reader = new([.. entityType.Properties.Select(property => property.Column)], values);
        EntityMaterializer<TEntity> materializer = EntityMaterializer<TEntity>.For(entityType, reader);
        TEntity[] entities = new TEntity[rows];
        for (int row = 0; row < rows; row++)
        {
            Check.True(reader.ReadAsync().AsTask().GetAwaiter().GetResult(), "the in-memory row");
            entities[row] = materializer.Materialize(reader);
        }
        return entities;
    }

    private static object?[] Row(RuntimeEntityType entityType, int row) =>
        [
            .. entityType.Properties.Select(property =>
                property.IsNullable && row == 1 ? null
                : property.EnumAsString ? (row == 0 ? "Red" : "Green")
                : (Nullable.GetUnderlyingType(property.ClrType) ?? property.ClrType) is { IsEnum: true } enumType
                    ? EnumValue(Enum.GetUnderlyingType(enumType), property.Kind, row)
                : row == 0 ? Edge(property.Kind, property.StoreType)
                : Ordinary(property.Kind)
            ),
        ];

    // Row 0 holds the edge of each width the widening must carry: a byte over 127, an unsigned value over the signed
    // range. The value is of the widened kind, as the column holds it.
    private static object EnumValue(Type underlying, ScalarKind kind, int row) =>
        row == 1
            ? kind switch
            {
                ScalarKind.Int16 => (object)(short)1,
                ScalarKind.Int32 => (object)1,
                _ => (object)1L,
            }
            : Type.GetTypeCode(underlying) switch
            {
                TypeCode.Byte => (object)(short)200,
                TypeCode.SByte => (object)(short)-100,
                TypeCode.Int16 => (object)short.MinValue,
                TypeCode.UInt16 => (object)60000,
                TypeCode.Int32 => (object)int.MinValue,
                TypeCode.UInt32 => (object)4_000_000_000L,
                _ => (object)long.MinValue,
            };

    // The edges Values.Every_kind_and_null_round_trip already sends.
    private static object Edge(ScalarKind kind, string storeType) =>
        kind switch
        {
            ScalarKind.Boolean => true,
            ScalarKind.Int16 => short.MinValue,
            ScalarKind.Int32 => int.MaxValue,
            ScalarKind.Int64 => long.MinValue,
            ScalarKind.Single => float.MaxValue,
            ScalarKind.Double => -1e300,
            // 29 digits; SQL Server's decimal(38,18) holds 20 of them before the point.
            ScalarKind.Decimal when storeType == "decimal(38,18)" => decimal.MaxValue / 1_000_000_000m,
            ScalarKind.Decimal => decimal.MaxValue,
            ScalarKind.String => "é😀",
            ScalarKind.Bytes => new byte[] { 0, 1, 255 },
            ScalarKind.Guid => new Guid("00112233-4455-6677-8899-aabbccddeeff"),
            ScalarKind.DateOnly => new DateOnly(1, 1, 1),
            ScalarKind.TimeOnly => new TimeOnly(23, 59, 59, 999, 999),
            ScalarKind.DateTime => new DateTime(2026, 11, 30, 1, 2, 3, 456, 789, DateTimeKind.Utc),
            ScalarKind.DateTimeOffset => new DateTimeOffset(2026, 11, 30, 1, 2, 3, 456, 789, TimeSpan.Zero),
            // SQL Server's time(7) holds less than one day.
            ScalarKind.TimeSpan when storeType == "time(7)" => TimeSpan.FromDays(1) - TimeSpan.FromTicks(1),
            ScalarKind.TimeSpan => TimeSpan.FromDays(-3) + new TimeSpan(0, 1, 2, 3, 4, 5),
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };

    private static object Ordinary(ScalarKind kind) =>
        kind switch
        {
            ScalarKind.Boolean => false,
            ScalarKind.Int16 => (short)-7,
            ScalarKind.Int32 => 42,
            ScalarKind.Int64 => 42L,
            ScalarKind.Single => 1.5f,
            ScalarKind.Double => 2.25,
            ScalarKind.Decimal => -0.0001m,
            ScalarKind.String => "",
            ScalarKind.Bytes => Array.Empty<byte>(),
            ScalarKind.Guid => Guid.Empty,
            ScalarKind.DateOnly => new DateOnly(2026, 12, 2),
            ScalarKind.TimeOnly => new TimeOnly(10, 30),
            ScalarKind.DateTime => new DateTime(2026, 12, 2, 10, 30, 0, DateTimeKind.Utc),
            ScalarKind.DateTimeOffset => new DateTimeOffset(2026, 12, 2, 10, 30, 0, TimeSpan.Zero),
            ScalarKind.TimeSpan => TimeSpan.FromMinutes(5),
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };

    private static IReadOnlyList<(ScalarKind Kind, object? Value)> Written<
        [DynamicallyAccessedMembers(
            DynamicallyAccessedMemberTypes.PublicProperties | DynamicallyAccessedMemberTypes.PublicParameterlessConstructor
        )]
            TEntity
    >(RuntimeEntityType<TEntity> entityType, TEntity entity)
        where TEntity : class
    {
        RecordingParameterWriter writer = new();
        foreach (ColumnBinder<TEntity> binder in entityType.Binders)
            binder.Write(entity, writer);
        return writer.Written;
    }

    private static bool SameKey<
        [DynamicallyAccessedMembers(
            DynamicallyAccessedMemberTypes.PublicProperties | DynamicallyAccessedMemberTypes.PublicParameterlessConstructor
        )]
            TEntity
    >(RuntimeEntityType<TEntity> entityType, TEntity left, TEntity right)
        where TEntity : class =>
        entityType.HasCompositeKey
            ? entityType.GetCompositeKey(left) == entityType.GetCompositeKey(right)
            : entityType.GetKey(left) == entityType.GetKey(right);

    // A DateTime keeps its Kind and a DateTimeOffset its offset only if both are compared: Equals ignores them.
    private static bool Same(object? expected, object? actual) =>
        (expected, actual) switch
        {
            (byte[] bytes, byte[] other) => bytes.AsSpan().SequenceEqual(other),
            (DateTime time, DateTime other) => time == other && time.Kind == other.Kind,
            (DateTimeOffset time, DateTimeOffset other) => time == other && time.Offset == other.Offset,
            _ => Equals(expected, actual),
        };

    private static async Task CreateAsync(
        Sql sql,
        DatabaseConnection connection,
        RuntimeEntityType entityType,
        CancellationToken cancellation
    )
    {
        IEnumerable<string> columns = entityType.Properties.Select(property =>
            $"{sql.Quote(property.Column)} {property.StoreType}{(property.IsNullable ? "" : " NOT NULL")}"
        );
        string key = string.Join(", ", entityType.RequiredKey.Properties.Select(property => sql.Quote(property.Column)));
        await connection
            .CreateCommand(
                $"CREATE {sql.Temporary} TABLE {sql.Table(entityType)} ({string.Join(", ", columns)}, PRIMARY KEY ({key}))"
            )
            .ExecuteAsync(cancellation)
            .ConfigureAwait(false);
    }

    private static async Task InsertAsync<
        [DynamicallyAccessedMembers(
            DynamicallyAccessedMemberTypes.PublicProperties | DynamicallyAccessedMemberTypes.PublicParameterlessConstructor
        )]
            TEntity
    >(
        Sql sql,
        DatabaseConnection connection,
        RuntimeEntityType<TEntity> entityType,
        TEntity entity,
        CancellationToken cancellation
    )
        where TEntity : class
    {
        string columns = string.Join(", ", entityType.Properties.Select(property => sql.Quote(property.Column)));
        string values = string.Join(", ", entityType.Properties.Select(property => sql.Placeholder(property.Index + 1)));
        DatabaseCommand insert = connection.CreateCommand($"INSERT INTO {sql.Table(entityType)} ({columns}) VALUES ({values})");
        foreach (ColumnBinder<TEntity> binder in entityType.Binders)
            binder.Write(entity, insert.Parameters);
        Check.Equal(1L, await insert.ExecuteAsync(cancellation).ConfigureAwait(false), $"{entityType.Table}: one row inserted");
    }

    private static ValueTask<RowReader> SelectAsync(
        Sql sql,
        DatabaseConnection connection,
        RuntimeEntityType entityType,
        CancellationToken cancellation
    )
    {
        string columns = string.Join(", ", entityType.Properties.Select(property => sql.Quote(property.Column)));
        string key = string.Join(", ", entityType.RequiredKey.Properties.Select(property => sql.Quote(property.Column)));
        return connection
            .CreateCommand($"SELECT {columns} FROM {sql.Table(entityType)} ORDER BY {key}")
            .ExecuteReaderAsync(cancellation);
    }

    // The hand-written SQL's provider forms: quoting, placeholders and the temporary table keyword.
    private sealed class Sql(ServerScope scope)
    {
        public string Temporary { get; } = scope.Ddl("TEMP", "TEMPORARY", "");

        // A SQL Server temporary table is one whose name starts with #.
        public string Table(RuntimeEntityType entityType) =>
            Quote(scope.Ddl(entityType.Table, entityType.Table, "#" + entityType.Table));

        public string Quote(string identifier) =>
            scope.Ddl(
                $"\"{identifier.Replace("\"", "\"\"", StringComparison.Ordinal)}\"",
                $"`{identifier.Replace("`", "``", StringComparison.Ordinal)}`",
                $"[{identifier.Replace("]", "]]", StringComparison.Ordinal)}]"
            );

        public string Placeholder(int ordinal) =>
            scope.Ddl(
                string.Create(CultureInfo.InvariantCulture, $"${ordinal}"),
                "?",
                string.Create(CultureInfo.InvariantCulture, $"@p{ordinal - 1}")
            );
    }

    private static RuntimeEntityType<TEntity> EntityType<
        [DynamicallyAccessedMembers(
            DynamicallyAccessedMemberTypes.PublicProperties | DynamicallyAccessedMemberTypes.PublicParameterlessConstructor
        )]
            TEntity
    >(RuntimeModel model)
        where TEntity : class =>
        model.FindEntityType(typeof(TEntity)) as RuntimeEntityType<TEntity>
        ?? throw new BehaviourFailedException($"{typeof(TEntity).Name}: not in the model");
}
#endif
