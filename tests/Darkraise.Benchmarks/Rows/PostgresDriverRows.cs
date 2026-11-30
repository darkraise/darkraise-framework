using System.Text.Json;
using Darkraise.Benchmarks.Data;
using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.Postgres;

namespace Darkraise.Benchmarks;

// The Darkraise side of the PostgreSQL driver rows: the reference's units of work and SQL
// (tools/benchmarks/efcore/DriverRows.cs), each unit on a newly opened connection, every column read with its getter.
internal static class PostgresDriverRows
{
    public const string ByKeyId = "data.postgres.driver.bykey";
    public const string ListId = "data.postgres.driver.list";

    private const string Columns = "id, name, email, country, is_active, visits, balance, score, created, external_id, notes";
    private const string ByKeySql = "SELECT " + Columns + " FROM bench_customer WHERE id = $1";

    public static Task<RowResult> ByKeyAsync(
        IReadOnlyList<byte[]> inputs,
        string options,
        int warmup,
        int passes,
        TextWriter stdout
    ) =>
        RunAsync(
            inputs,
            options,
            warmup,
            passes,
            "driver.bykey",
            "lookups",
            static (source, state, units) => QueryEachAsync(source, state, units, ByKeySql, BenchDataset.Key)
        );

    public static Task<RowResult> ListAsync(
        IReadOnlyList<byte[]> inputs,
        string options,
        int warmup,
        int passes,
        TextWriter stdout
    )
    {
        int rows = Option(options, "rows");
        string sql =
            "SELECT "
            + Columns
            + " FROM bench_customer WHERE id >= $1 ORDER BY id LIMIT "
            + rows.ToString(System.Globalization.CultureInfo.InvariantCulture);
        return RunAsync(
            inputs,
            options,
            warmup,
            passes,
            "driver.list",
            "queries",
            (source, state, units) => QueryEachAsync(source, state, units, sql, BenchDataset.Start)
        );
    }

    // The connection file run.py writes (benchmark README, Connection file); the rows measure the data path, so only
    // tls off is accepted.
    public static PostgresSourceOptions Options(byte[] connectionFile)
    {
        ArgumentNullException.ThrowIfNull(connectionFile);
        using JsonDocument document = JsonDocument.Parse(connectionFile);
        JsonElement root = document.RootElement;
        if (root.GetProperty("provider").GetString() != "postgres")
        {
            throw new BenchUsageException("the connection file is not for provider postgres");
        }

        if (root.GetProperty("tls").GetString() != "off")
        {
            throw new BenchUsageException("tls must be off: the driver rows run with SSL Mode=Disable");
        }

        return new PostgresSourceOptions
        {
            Host = root.GetProperty("host").GetString(),
            Port = root.GetProperty("port").GetInt32(),
            Username = root.GetProperty("user").GetString(),
            Password = root.GetProperty("password").GetString(),
            Database = root.GetProperty("database").GetString(),
            SslMode = PostgresSslMode.Disable,
        };
    }

    private static async Task<RowResult> RunAsync(
        IReadOnlyList<byte[]> inputs,
        string options,
        int warmup,
        int passes,
        string operation,
        string unitOption,
        Func<PostgresSource, PassState, int, Task> pass
    )
    {
        if (inputs.Count != 1)
        {
            throw new BenchUsageException("a driver row takes one input, the connection file");
        }

        int units = Option(options, unitOption);
        string expected = RowChecksum.Expected(operation, options);
        var state = new PassState();
        await using var source = new PostgresSource(Options(inputs[0]));
        TimedPasses timed = await BenchProtocol
            .TimeAsync(
                warmup,
                passes,
                () =>
                {
                    if (state.Ran)
                    {
                        state.Verify(expected);
                    }

                    state.Checksum = default;
                    state.Ran = false;
                    return Task.CompletedTask;
                },
                () => pass(source, state, units)
            )
            .ConfigureAwait(false);
        state.Verify(expected);
        return new RowResult(timed.PassesMs, state.Checksum.ToHex(), null, (double)timed.AllocatedBytes / ((long)passes * units));
    }

    private static async Task QueryEachAsync(PostgresSource source, PassState state, int units, string sql, Func<int, long> key)
    {
        for (int i = 0; i < units; i++)
        {
            DatabaseConnection connection = await source.OpenConnectionAsync().ConfigureAwait(false);
            await using (connection.ConfigureAwait(false))
            {
                DatabaseCommand command = connection.CreateCommand(sql);
                command.Parameters.Add(key(i));
                RowReader reader = await command.ExecuteReaderAsync().ConfigureAwait(false);
                await using (reader.ConfigureAwait(false))
                {
                    while (await reader.ReadAsync().ConfigureAwait(false))
                    {
                        Hash(reader, ref state.Checksum);
                    }
                }
            }
        }

        state.Ran = true;
    }

    private static void Hash(RowReader reader, ref RowChecksum checksum)
    {
        checksum.Add(reader.GetInt64(0));
        checksum.Add(reader.GetString(1));
        checksum.Add(reader.GetString(2));
        checksum.Add(reader.GetString(3));
        checksum.Add(reader.GetBoolean(4));
        checksum.Add(reader.GetInt32(5));
        checksum.Add(reader.GetDecimal(6));
        checksum.Add(reader.GetDouble(7));
        checksum.Add(reader.GetDateTime(8));
        checksum.Add(reader.GetGuid(9));
        checksum.Add(reader.IsNull(10) ? null : reader.GetString(10));
    }

    private static int Option(string options, string name)
    {
        using JsonDocument document = JsonDocument.Parse(options);
        return document.RootElement.TryGetProperty(name, out JsonElement value) && value.TryGetInt32(out int number) && number > 0
            ? number
            : throw new BenchUsageException("option " + name + " must be a positive integer");
    }

    private sealed class PassState
    {
        public RowChecksum Checksum;

        public bool Ran;

        public void Verify(string expected)
        {
            string actual = Checksum.ToHex();
            if (actual != expected)
            {
                throw new InvalidOperationException(
                    "checksum differs from the dataset: expected " + expected + ", got " + actual
                );
            }
        }
    }
}
