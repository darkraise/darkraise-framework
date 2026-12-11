#if DATA_DRIVER_POSTGRES
using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.Postgres;

namespace Darkraise.Data.Testing.Behaviour.Postgres;

public static class Values
{
    public static async Task Every_kind_and_null_round_trip(DatabaseServer server, CancellationToken cancellation)
    {
        await using var source = new PostgresSource(PostgresServers.Options(server));
        DatabaseConnection connection = await source.OpenConnectionAsync(cancellation).ConfigureAwait(false);
        await using (connection.ConfigureAwait(false))
        {
            var instant = new DateTime(2026, 11, 30, 1, 2, 3, 456, 789, DateTimeKind.Utc);
            var local = new DateTime(1999, 12, 31, 23, 59, 59, 999, 999, DateTimeKind.Unspecified);
            await KindAsync(
                    connection,
                    ScalarKind.Boolean,
                    "boolean",
                    true,
                    (p, v) => p.Add(v),
                    r => r.GetBoolean(0),
                    cancellation
                )
                .ConfigureAwait(false);
            await KindAsync(
                    connection,
                    ScalarKind.Int16,
                    "smallint",
                    short.MinValue,
                    (p, v) => p.Add(v),
                    r => r.GetInt16(0),
                    cancellation
                )
                .ConfigureAwait(false);
            await KindAsync(
                    connection,
                    ScalarKind.Int32,
                    "integer",
                    int.MaxValue,
                    (p, v) => p.Add(v),
                    r => r.GetInt32(0),
                    cancellation
                )
                .ConfigureAwait(false);
            await KindAsync(
                    connection,
                    ScalarKind.Int64,
                    "bigint",
                    long.MinValue,
                    (p, v) => p.Add(v),
                    r => r.GetInt64(0),
                    cancellation
                )
                .ConfigureAwait(false);
            await KindAsync(
                    connection,
                    ScalarKind.Single,
                    "real",
                    float.MaxValue,
                    (p, v) => p.Add(v),
                    r => r.GetSingle(0),
                    cancellation
                )
                .ConfigureAwait(false);
            await KindAsync(
                    connection,
                    ScalarKind.Double,
                    "double precision",
                    -1e300,
                    (p, v) => p.Add(v),
                    r => r.GetDouble(0),
                    cancellation
                )
                .ConfigureAwait(false);
            await KindAsync(
                    connection,
                    ScalarKind.Decimal,
                    "numeric",
                    decimal.MaxValue,
                    (p, v) => p.Add(v),
                    r => r.GetDecimal(0),
                    cancellation
                )
                .ConfigureAwait(false);
            await KindAsync(
                    connection,
                    ScalarKind.Decimal,
                    "numeric",
                    -0.0001m,
                    (p, v) => p.Add(v),
                    r => r.GetDecimal(0),
                    cancellation
                )
                .ConfigureAwait(false);
            await KindAsync(connection, ScalarKind.String, "text", "é😀", (p, v) => p.Add(v), r => r.GetString(0), cancellation)
                .ConfigureAwait(false);
            await KindAsync(
                    connection,
                    ScalarKind.Bytes,
                    "bytea",
                    new byte[] { 0, 1, 255 },
                    (p, v) => p.Add(v),
                    r => r.GetBytes(0),
                    cancellation,
                    (a, b) => a.AsSpan().SequenceEqual(b)
                )
                .ConfigureAwait(false);
            await KindAsync(
                    connection,
                    ScalarKind.Guid,
                    "uuid",
                    new Guid("00112233-4455-6677-8899-aabbccddeeff"),
                    (p, v) => p.Add(v),
                    r => r.GetGuid(0),
                    cancellation
                )
                .ConfigureAwait(false);
            await KindAsync(
                    connection,
                    ScalarKind.DateOnly,
                    "date",
                    new DateOnly(1, 1, 1),
                    (p, v) => p.Add(v),
                    r => r.GetDateOnly(0),
                    cancellation
                )
                .ConfigureAwait(false);
            await KindAsync(
                    connection,
                    ScalarKind.TimeOnly,
                    "time without time zone",
                    new TimeOnly(23, 59, 59, 999, 999),
                    (p, v) => p.Add(v),
                    r => r.GetTimeOnly(0),
                    cancellation
                )
                .ConfigureAwait(false);
            await KindAsync(
                    connection,
                    ScalarKind.TimeSpan,
                    "interval",
                    TimeSpan.FromDays(-3) + new TimeSpan(0, 1, 2, 3, 4, 5),
                    (p, v) => p.Add(v),
                    r => r.GetTimeSpan(0),
                    cancellation
                )
                .ConfigureAwait(false);
            await KindAsync(
                    connection,
                    ScalarKind.DateTime,
                    "timestamp with time zone",
                    instant,
                    (p, v) => p.Add(v),
                    r => r.GetDateTime(0),
                    cancellation,
                    (a, b) => a == b && a.Kind == b.Kind
                )
                .ConfigureAwait(false);
            await KindAsync(
                    connection,
                    ScalarKind.DateTime,
                    "timestamp without time zone",
                    local,
                    (p, v) => p.Add(v),
                    r => r.GetDateTime(0),
                    cancellation,
                    (a, b) => a == b && a.Kind == b.Kind
                )
                .ConfigureAwait(false);
            await KindAsync(
                    connection,
                    ScalarKind.DateTimeOffset,
                    "timestamp with time zone",
                    new DateTimeOffset(instant),
                    (p, v) => p.Add(v),
                    r => r.GetDateTimeOffset(0),
                    cancellation,
                    (a, b) => a == b && b.Offset == TimeSpan.Zero
                )
                .ConfigureAwait(false);

            DatabaseCommand texts = connection.CreateCommand("SELECT $1::varchar, $1::bpchar, $1::json, $1::jsonb");
            texts.Parameters.Add("{\"a\": 1}");
            await RowAsync(
                    texts,
                    reader =>
                    {
                        for (int i = 0; i < 4; i++)
                        {
                            Check.Equal(
                                "{\"a\": 1}",
                                reader.GetString(i),
                                $"String from column {i} of varchar, bpchar, json, jsonb"
                            );
                        }
                    },
                    cancellation
                )
                .ConfigureAwait(false);

            await RowAsync(
                    connection.CreateCommand("SELECT (-7)::int2, 2147483647::int4"),
                    reader =>
                    {
                        Check.Equal(-7L, reader.GetInt64(0), "Int64 from int2");
                        Check.Equal(2147483647L, reader.GetInt64(1), "Int64 from int4");
                    },
                    cancellation
                )
                .ConfigureAwait(false);
        }
    }

    public static async Task Timestamps_ignore_the_session_time_zone(DatabaseServer server, CancellationToken cancellation)
    {
        await using var source = new PostgresSource(PostgresServers.Options(server));
        DatabaseConnection connection = await source.OpenConnectionAsync(cancellation).ConfigureAwait(false);
        await using (connection.ConfigureAwait(false))
        {
            var utc = new DateTime(2026, 6, 1, 12, 0, 0, DateTimeKind.Utc);
            var unspecified = new DateTime(2026, 6, 1, 12, 0, 0, DateTimeKind.Unspecified);
            await connection.CreateCommand("SET TIME ZONE 'America/New_York'").ExecuteAsync(cancellation).ConfigureAwait(false);
            await connection
                .CreateCommand("CREATE TEMP TABLE drt_times (a timestamptz, b timestamp)")
                .ExecuteAsync(cancellation)
                .ConfigureAwait(false);
            DatabaseCommand insert = connection.CreateCommand("INSERT INTO drt_times VALUES ($1, $2)");
            insert.Parameters.Add(utc);
            insert.Parameters.Add(unspecified);
            Check.Equal(1L, await insert.ExecuteAsync(cancellation).ConfigureAwait(false), "rows inserted");

            await RowAsync(
                    connection.CreateCommand("SELECT a, b, (a AT TIME ZONE 'UTC')::text, b::text FROM drt_times"),
                    reader =>
                    {
                        DateTime a = reader.GetDateTime(0);
                        DateTime b = reader.GetDateTime(1);
                        Check.Equal(utc, a, "the timestamptz column");
                        Check.Equal(DateTimeKind.Utc, a.Kind, "the timestamptz column's Kind");
                        Check.Equal(unspecified, b, "the timestamp column");
                        Check.Equal(DateTimeKind.Unspecified, b.Kind, "the timestamp column's Kind");
                        Check.Equal("2026-06-01 12:00:00", reader.GetString(2), "the stored instant in UTC");
                        Check.Equal("2026-06-01 12:00:00", reader.GetString(3), "the stored timestamp");
                    },
                    cancellation
                )
                .ConfigureAwait(false);
        }
    }

    // SELECT $1 returns the value from a column of the type the kind writes; its NULL is written with the same type.
    private static async Task KindAsync<T>(
        DatabaseConnection connection,
        ScalarKind kind,
        string typeName,
        T value,
        Action<ParameterWriter, T> add,
        Func<RowReader, T> get,
        CancellationToken cancellation,
        Func<T, T, bool>? equal = null
    )
    {
        DatabaseCommand command = connection.CreateCommand("SELECT $1, pg_typeof($1)::text");
        add(command.Parameters, value);
        await RowAsync(
                command,
                reader =>
                {
                    T read = get(reader);
                    Check.True(
                        equal?.Invoke(value, read) ?? EqualityComparer<T>.Default.Equals(value, read),
                        $"{kind}: expected {value}, actual {read}"
                    );
                    Check.Equal(typeName, reader.GetString(1), $"{kind}: the written type");
                },
                cancellation
            )
            .ConfigureAwait(false);

        // AddNull(DateTime) has no Kind to go by and writes timestamptz (spec §3.5).
        string nullTypeName = kind == ScalarKind.DateTime ? "timestamp with time zone" : typeName;
        DatabaseCommand nullCommand = connection.CreateCommand("SELECT $1, pg_typeof($1)::text");
        nullCommand.Parameters.AddNull(kind);
        await RowAsync(
                nullCommand,
                reader =>
                {
                    Check.True(reader.IsNull(0), $"{kind}: AddNull reads back NULL");
                    Check.Equal(nullTypeName, reader.GetString(1), $"{kind}: the type AddNull writes");
                },
                cancellation
            )
            .ConfigureAwait(false);
    }

    public static async Task Untyped_null_is_inferred(DatabaseServer server, CancellationToken cancellation)
    {
        await using var source = new PostgresSource(PostgresServers.Options(server));
        DatabaseConnection connection = await source.OpenConnectionAsync(cancellation).ConfigureAwait(false);
        await using (connection.ConfigureAwait(false))
        {
            DatabaseCommand cast = connection.CreateCommand("SELECT $1::int IS NULL");
            cast.Parameters.AddNull();
            await RowAsync(cast, reader => Check.True(reader.GetBoolean(0), "an untyped NULL cast to int is NULL"), cancellation)
                .ConfigureAwait(false);

            DatabaseCommand coalesce = connection.CreateCommand("SELECT coalesce($1, 7)");
            coalesce.Parameters.AddNull();
            await RowAsync(coalesce, reader => Check.Equal(7, reader.GetInt32(0), "coalesce infers int"), cancellation)
                .ConfigureAwait(false);

            DatabaseCommand derived = connection.CreateCommand("SELECT * FROM (SELECT $1 AS v) t WHERE v IS NULL");
            derived.Parameters.AddNull();
            await RowAsync(derived, reader => Check.True(reader.IsNull(0), "the derived column is NULL"), cancellation)
                .ConfigureAwait(false);
        }
    }

    private static async Task RowAsync(DatabaseCommand command, Action<RowReader> check, CancellationToken cancellation)
    {
        RowReader reader = await command.ExecuteReaderAsync(cancellation).ConfigureAwait(false);
        await using (reader.ConfigureAwait(false))
        {
            Check.True(await reader.ReadAsync(cancellation).ConfigureAwait(false), "the query returns a row");
            check(reader);
            Check.True(!await reader.ReadAsync(cancellation).ConfigureAwait(false), "the query returns one row");
        }
    }
}
#endif
