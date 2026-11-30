#if DATA_DRIVER_POSTGRES
using System.Globalization;
using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.Postgres;

namespace Darkraise.Data.Testing.Behaviour.Postgres;

public static class Arrays
{
    public static async Task Every_kind_through_unnest_and_any(DatabaseServer server, CancellationToken cancellation)
    {
        await using var source = new PostgresSource(PostgresServers.Options(server));
        DatabaseConnection connection = await source.OpenConnectionAsync(cancellation).ConfigureAwait(false);
        await using (connection.ConfigureAwait(false))
        {
            var utc = new DateTime(2026, 11, 30, 1, 2, 3, 456, 789, DateTimeKind.Utc);
            await UnnestAsync<bool?>(connection, [true, null], r => r.GetBoolean(0), cancellation).ConfigureAwait(false);
            await UnnestAsync<short?>(connection, [short.MinValue, null], r => r.GetInt16(0), cancellation).ConfigureAwait(false);
            await UnnestAsync<int?>(connection, [int.MaxValue, null], r => r.GetInt32(0), cancellation).ConfigureAwait(false);
            await UnnestAsync<long?>(connection, [long.MinValue, null], r => r.GetInt64(0), cancellation).ConfigureAwait(false);
            await UnnestAsync<float?>(connection, [1.5f, null], r => r.GetSingle(0), cancellation).ConfigureAwait(false);
            await UnnestAsync<double?>(connection, [-1e300, null], r => r.GetDouble(0), cancellation).ConfigureAwait(false);
            await UnnestAsync<decimal?>(connection, [-0.0001m, null], r => r.GetDecimal(0), cancellation).ConfigureAwait(false);
            await UnnestAsync<string?>(connection, ["é😀", null], r => r.GetString(0), cancellation).ConfigureAwait(false);
            await UnnestAsync<byte[]?>(
                    connection,
                    [
                        [0, 1, 255],
                        null,
                    ],
                    r => r.GetBytes(0),
                    cancellation,
                    (a, b) => a!.AsSpan().SequenceEqual(b!)
                )
                .ConfigureAwait(false);
            await UnnestAsync<Guid?>(
                    connection,
                    [Guid.Parse("00112233-4455-6677-8899-aabbccddeeff"), null],
                    r => r.GetGuid(0),
                    cancellation
                )
                .ConfigureAwait(false);
            await UnnestAsync<DateOnly?>(connection, [new DateOnly(1, 1, 1), null], r => r.GetDateOnly(0), cancellation)
                .ConfigureAwait(false);
            await UnnestAsync<TimeOnly?>(
                    connection,
                    [new TimeOnly(23, 59, 59, 999, 999), null],
                    r => r.GetTimeOnly(0),
                    cancellation
                )
                .ConfigureAwait(false);
            await UnnestAsync<TimeSpan?>(connection, [TimeSpan.FromDays(-3), null], r => r.GetTimeSpan(0), cancellation)
                .ConfigureAwait(false);
            await UnnestAsync<DateTime?>(
                    connection,
                    [utc, null],
                    r => r.GetDateTime(0),
                    cancellation,
                    (a, b) => a == b && a!.Value.Kind == b!.Value.Kind
                )
                .ConfigureAwait(false);
            await UnnestAsync<DateTime?>(
                    connection,
                    [new DateTime(2026, 11, 30, 1, 2, 3, DateTimeKind.Unspecified), null],
                    r => r.GetDateTime(0),
                    cancellation,
                    (a, b) => a == b && a!.Value.Kind == b!.Value.Kind
                )
                .ConfigureAwait(false);
            await UnnestAsync<DateTimeOffset?>(
                    connection,
                    [new DateTimeOffset(utc), null],
                    r => r.GetDateTimeOffset(0),
                    cancellation
                )
                .ConfigureAwait(false);
            await UnnestAsync<int>(connection, [3, 4], r => r.GetInt32(0), cancellation).ConfigureAwait(false);

            await connection
                .CreateCommand("CREATE TEMP TABLE drt_items (id int, name text)")
                .ExecuteAsync(cancellation)
                .ConfigureAwait(false);
            await connection
                .CreateCommand("INSERT INTO drt_items VALUES (1, 'a'), (2, 'b'), (3, 'c')")
                .ExecuteAsync(cancellation)
                .ConfigureAwait(false);
            DatabaseCommand byId = connection.CreateCommand("SELECT id FROM drt_items WHERE id = ANY($1) ORDER BY id");
            byId.Parameters.AddArray<int>([1, 3]);
            Check.Equal(
                "1,3",
                await JoinAsync(byId, r => r.GetInt32(0).ToString(CultureInfo.InvariantCulture), cancellation)
                    .ConfigureAwait(false),
                "id = ANY(int[])"
            );
            DatabaseCommand byName = connection.CreateCommand("SELECT id FROM drt_items WHERE name = ANY($1) ORDER BY id");
            byName.Parameters.AddArray<string?>(["b", null]);
            Check.Equal(
                "2",
                await JoinAsync(byName, r => r.GetInt32(0).ToString(CultureInfo.InvariantCulture), cancellation)
                    .ConfigureAwait(false),
                "name = ANY(text[])"
            );

            const string json = "{\"a\": [1, 2]}";
            await connection
                .CreateCommand("CREATE TEMP TABLE drt_docs (doc jsonb)")
                .ExecuteAsync(cancellation)
                .ConfigureAwait(false);
            DatabaseCommand insert = connection.CreateCommand("INSERT INTO drt_docs VALUES ($1::jsonb)");
            insert.Parameters.Add(json);
            await insert.ExecuteAsync(cancellation).ConfigureAwait(false);
            Check.Equal(
                json,
                await JoinAsync(connection.CreateCommand("SELECT doc FROM drt_docs"), r => r.GetString(0), cancellation)
                    .ConfigureAwait(false),
                "a string into jsonb through $1::jsonb"
            );
        }
    }

    // SELECT unnest($1) returns the elements in order, a NULL element as a NULL row.
    private static async Task UnnestAsync<T>(
        DatabaseConnection connection,
        T[] values,
        Func<RowReader, T> get,
        CancellationToken cancellation,
        Func<T, T, bool>? equal = null
    )
    {
        DatabaseCommand command = connection.CreateCommand("SELECT unnest($1)");
        command.Parameters.AddArray<T>(values);
        RowReader reader = await command.ExecuteReaderAsync(cancellation).ConfigureAwait(false);
        await using (reader.ConfigureAwait(false))
        {
            foreach (T value in values)
            {
                Check.True(await reader.ReadAsync(cancellation).ConfigureAwait(false), $"{typeof(T)}[]: a row per element");
                if (value is null)
                {
                    Check.True(reader.IsNull(0), $"{typeof(T)}[]: a NULL element");
                    continue;
                }

                T read = get(reader);
                Check.True(
                    equal?.Invoke(value, read) ?? EqualityComparer<T>.Default.Equals(value, read),
                    $"{typeof(T)}[]: expected {value}, actual {read}"
                );
            }

            Check.True(!await reader.ReadAsync(cancellation).ConfigureAwait(false), $"{typeof(T)}[]: no more rows");
        }
    }

    private static async Task<string> JoinAsync(
        DatabaseCommand command,
        Func<RowReader, string> get,
        CancellationToken cancellation
    )
    {
        var values = new List<string>();
        RowReader reader = await command.ExecuteReaderAsync(cancellation).ConfigureAwait(false);
        await using (reader.ConfigureAwait(false))
        {
            while (await reader.ReadAsync(cancellation).ConfigureAwait(false))
            {
                values.Add(get(reader));
            }
        }

        return string.Join(',', values);
    }
}
#endif
