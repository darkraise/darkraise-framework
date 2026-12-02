#if DATA_DRIVER_POSTGRES
using System.Security.Cryptography;
using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.Postgres;
using Darkraise.Data.Providers.Postgres;
using Darkraise.Data.Sql;

namespace Darkraise.Data.Testing.Behaviour.Postgres;

// Spec §3.12's riskiest assumption: the store type's name alone decides whether a parameter of the kind's written type
// needs a cast and whether the kind's getter reads the column. citext comes from the servers' init script.
public static class CastRule
{
    public static async Task Every_kind_round_trips_under_its_store_types(DatabaseServer server, CancellationToken cancellation)
    {
        // BehaviourIsolationTests recognises a test schema by the literal "drt_" prefix.
        string schema = "drt_" + "cast_" + RandomNumberGenerator.GetHexString(16, lowercase: true);
        await using var source = new PostgresSource(PostgresServers.Options(server));
        DatabaseConnection connection = await source.OpenConnectionAsync(cancellation).ConfigureAwait(false);
        await using (connection.ConfigureAwait(false))
        {
            await ExecuteAsync(connection, $"CREATE SCHEMA {schema}", cancellation).ConfigureAwait(false);
            try
            {
                await ExecuteAsync(connection, $"SET search_path TO {schema}, public", cancellation).ConfigureAwait(false);
                await ExecuteAsync(connection, $"CREATE DOMAIN {schema}.drt_text_domain AS text", cancellation)
                    .ConfigureAwait(false);
                await new Rows(connection, schema, cancellation).RunAsync().ConfigureAwait(false);
            }
            finally
            {
                await ExecuteAsync(connection, $"DROP SCHEMA {schema} CASCADE", CancellationToken.None).ConfigureAwait(false);
            }
        }
    }

    private sealed class Rows(DatabaseConnection connection, string schema, CancellationToken cancellation)
    {
        private int _tables;

        public async Task RunAsync()
        {
            var instant = new DateTime(2026, 11, 30, 1, 2, 3, 456, 789, DateTimeKind.Utc);
            var unspecified = new DateTime(1999, 12, 31, 23, 59, 59, 999, 999, DateTimeKind.Unspecified);
            var midnight = new DateTime(2026, 12, 2, 0, 0, 0, DateTimeKind.Unspecified);

            foreach (string type in (string[])["boolean", "bool"])
                await RowAsync(ScalarKind.Boolean, type, true, (p, v) => p.Add(v), r => r.GetBoolean(0)).ConfigureAwait(false);
            foreach (string type in (string[])["smallint", "int2"])
                await RowAsync(ScalarKind.Int16, type, short.MinValue, (p, v) => p.Add(v), r => r.GetInt16(0))
                    .ConfigureAwait(false);
            foreach (string type in (string[])["integer", "int4", "numeric(12,2)"])
                await RowAsync(ScalarKind.Int32, type, int.MaxValue, (p, v) => p.Add(v), r => r.GetInt32(0))
                    .ConfigureAwait(false);
            foreach (string type in (string[])["bigint", "int8"])
                await RowAsync(ScalarKind.Int64, type, long.MinValue, (p, v) => p.Add(v), r => r.GetInt64(0))
                    .ConfigureAwait(false);
            foreach (string type in (string[])["real", "float4"])
                await RowAsync(ScalarKind.Single, type, float.MaxValue, (p, v) => p.Add(v), r => r.GetSingle(0))
                    .ConfigureAwait(false);
            foreach (string type in (string[])["double precision", "float8"])
                await RowAsync(ScalarKind.Double, type, -1e300, (p, v) => p.Add(v), r => r.GetDouble(0)).ConfigureAwait(false);
            foreach (string type in (string[])["numeric", "decimal"])
                await RowAsync(ScalarKind.Decimal, type, decimal.MaxValue, (p, v) => p.Add(v), r => r.GetDecimal(0))
                    .ConfigureAwait(false);
            await RowAsync(ScalarKind.Decimal, "numeric(12,2)", 1234.56m, (p, v) => p.Add(v), r => r.GetDecimal(0))
                .ConfigureAwait(false);

            await RowAsync(ScalarKind.String, "text", "é😀", (p, v) => p.Add(v), r => r.GetString(0)).ConfigureAwait(false);
            // jsonb stores its own normal form, so the text read back differs from the text written.
            await RowAsync(ScalarKind.String, "jsonb", "{\"a\":1}", "{\"a\": 1}", (p, v) => p.Add(v), r => r.GetString(0))
                .ConfigureAwait(false);
            await RowAsync(ScalarKind.String, "citext", "MiXeD", (p, v) => p.Add(v), r => r.GetString(0)).ConfigureAwait(false);
            await RowAsync(ScalarKind.String, "character varying(50)", "abc", (p, v) => p.Add(v), r => r.GetString(0))
                .ConfigureAwait(false);
            await RowAsync(ScalarKind.String, "drt_text_domain", "domain", (p, v) => p.Add(v), r => r.GetString(0))
                .ConfigureAwait(false);

            await RowAsync(
                    ScalarKind.Bytes,
                    "bytea",
                    new byte[] { 0, 1, 255 },
                    (p, v) => p.Add(v),
                    r => r.GetBytes(0),
                    equal: (a, b) => a.AsSpan().SequenceEqual(b)
                )
                .ConfigureAwait(false);
            await RowAsync(
                    ScalarKind.Guid,
                    "uuid",
                    new Guid("00112233-4455-6677-8899-aabbccddeeff"),
                    (p, v) => p.Add(v),
                    r => r.GetGuid(0)
                )
                .ConfigureAwait(false);
            await RowAsync(ScalarKind.DateOnly, "date", new DateOnly(2026, 12, 2), (p, v) => p.Add(v), r => r.GetDateOnly(0))
                .ConfigureAwait(false);
            foreach (string type in (string[])["time without time zone", "time"])
                await RowAsync(
                        ScalarKind.TimeOnly,
                        type,
                        new TimeOnly(23, 59, 59, 999, 999),
                        (p, v) => p.Add(v),
                        r => r.GetTimeOnly(0)
                    )
                    .ConfigureAwait(false);

            static bool SameInstantAndKind(DateTime a, DateTime b) => a == b && a.Kind == b.Kind;
            foreach (string type in (string[])["timestamp with time zone", "timestamptz"])
                await RowAsync(
                        ScalarKind.DateTime,
                        type,
                        instant,
                        (p, v) => p.Add(v),
                        r => r.GetDateTime(0),
                        equal: SameInstantAndKind
                    )
                    .ConfigureAwait(false);
            foreach (string type in (string[])["timestamp without time zone", "timestamp"])
                await RowAsync(
                        ScalarKind.DateTime,
                        type,
                        unspecified,
                        (p, v) => p.Add(v),
                        r => r.GetDateTime(0),
                        equal: SameInstantAndKind
                    )
                    .ConfigureAwait(false);
            await RowAsync(
                    ScalarKind.DateTime,
                    "date",
                    midnight,
                    (p, v) => p.Add(v),
                    r => r.GetDateTime(0),
                    equal: SameInstantAndKind
                )
                .ConfigureAwait(false);

            foreach (string type in (string[])["timestamp with time zone", "timestamptz"])
                await RowAsync(
                        ScalarKind.DateTimeOffset,
                        type,
                        new DateTimeOffset(instant),
                        (p, v) => p.Add(v),
                        r => r.GetDateTimeOffset(0),
                        equal: (a, b) => a == b && b.Offset == TimeSpan.Zero
                    )
                    .ConfigureAwait(false);
            await RowAsync(
                    ScalarKind.TimeSpan,
                    "interval",
                    TimeSpan.FromDays(-3) + new TimeSpan(0, 1, 2, 3, 4, 5),
                    (p, v) => p.Add(v),
                    r => r.GetTimeSpan(0)
                )
                .ConfigureAwait(false);
        }

        private Task RowAsync<T>(
            ScalarKind kind,
            string storeType,
            T value,
            Action<ParameterWriter, T> add,
            Func<RowReader, T> get,
            Func<T, T, bool>? equal = null
        ) => RowAsync(kind, storeType, value, value, add, get, equal);

        // One table per row, written with the dialect's parameter cast and read with its select-column cast.
        private async Task RowAsync<T>(
            ScalarKind kind,
            string storeType,
            T value,
            T want,
            Action<ParameterWriter, T> add,
            Func<RowReader, T> get,
            Func<T, T, bool>? equal = null
        )
        {
            PostgresSqlDialect dialect = PostgresSqlDialect.Instance;
            var column = new SqlColumn("c", storeType, kind);
            string name = "t" + _tables++;
            string table = dialect.Table(new SqlTable(schema, name));
            string what = $"{kind} under {storeType}";
            try
            {
                await ExecuteAsync(connection, $"CREATE TABLE {schema}.{name} (c {storeType})", cancellation)
                    .ConfigureAwait(false);
                DatabaseCommand insert = connection.CreateCommand(
                    $"INSERT INTO {table} (c) VALUES ({dialect.Placeholder(1)}{dialect.ParameterCast(column)})"
                );
                add(insert.Parameters, value);
                Check.Equal(1L, await insert.ExecuteAsync(cancellation).ConfigureAwait(false), $"{what}: rows inserted");

                RowReader reader = await connection
                    .CreateCommand($"SELECT {dialect.SelectColumn(column)} FROM {table}")
                    .ExecuteReaderAsync(cancellation)
                    .ConfigureAwait(false);
                await using (reader.ConfigureAwait(false))
                {
                    Check.True(await reader.ReadAsync(cancellation).ConfigureAwait(false), $"{what}: the row reads back");
                    T read = get(reader);
                    Check.True(
                        equal?.Invoke(want, read) ?? EqualityComparer<T>.Default.Equals(want, read),
                        $"{what}: expected {want}, actual {read}"
                    );
                }
            }
            catch (Exception error) when (error is not BehaviourFailedException and not OperationCanceledException)
            {
                throw new BehaviourFailedException($"{what}: {error.GetType().Name}: {error.Message}");
            }
        }
    }

    private static async Task ExecuteAsync(DatabaseConnection connection, string sql, CancellationToken cancellation) =>
        await connection.CreateCommand(sql).ExecuteAsync(cancellation).ConfigureAwait(false);
}
#endif
