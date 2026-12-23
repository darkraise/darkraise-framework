using System.Globalization;
using System.Text.Json;
using Darkraise.Benchmarks.Data;
using Darkraise.Data.Drivers;

namespace Darkraise.Benchmarks;

// The Darkraise side of the driver rows, for every driver: the reference's units of work and SQL
// (tools/benchmarks/efcore/DriverRows.cs), each unit on a newly opened connection, every column read with its getter.
// A driver supplies its source and its parameter placeholder (1-based position to text).
internal static class DriverRows
{
    public const string Columns = "id, name, email, country, is_active, visits, balance, score, created, external_id, notes";

    private const string InsertTable = "bench_insert";

    // After a single warm-up pass a tracked list's first timed pass is still 20 to 45 % slow. run.py's --warmup, which
    // the codec rows share, stays 1.
    private const int WarmupPasses = 3;

    public static Task<RowResult> ByKeyAsync(
        IReadOnlyList<byte[]> inputs,
        string options,
        int warmup,
        int passes,
        Func<byte[], DatabaseSource> source,
        Func<int, string> placeholder
    )
    {
        string sql = "SELECT " + Columns + " FROM bench_customer WHERE id = " + placeholder(1);
        return RunAsync(
            inputs,
            options,
            warmup,
            passes,
            source,
            "driver.bykey",
            "lookups",
            (opened, state, units) => QueryEachAsync(opened, state, units, sql, BenchDataset.Key)
        );
    }

    public static Task<RowResult> ListAsync(
        IReadOnlyList<byte[]> inputs,
        string options,
        int warmup,
        int passes,
        Func<byte[], DatabaseSource> source,
        Func<int, string> placeholder,
        bool top = false
    )
    {
        int rows = Option(options, "rows");
        string limit = rows.ToString(CultureInfo.InvariantCulture);
        string sql = top
            ? "SELECT TOP (" + limit + ") " + Columns + " FROM bench_customer WHERE id >= " + placeholder(1) + " ORDER BY id"
            : "SELECT " + Columns + " FROM bench_customer WHERE id >= " + placeholder(1) + " ORDER BY id LIMIT " + limit;
        return RunAsync(
            inputs,
            options,
            warmup,
            passes,
            source,
            "driver.list",
            "queries",
            (opened, state, units) => QueryEachAsync(opened, state, units, sql, BenchDataset.Start)
        );
    }

    // Each unit is one INSERT of `batch` parameterized rows on a newly opened connection; before each pass, untimed, the
    // table is read back against the dataset (after the first) and emptied.
    public static async Task<RowResult> InsertAsync(
        IReadOnlyList<byte[]> inputs,
        string options,
        int warmup,
        int passes,
        Func<byte[], DatabaseSource> source,
        Func<int, string> placeholder
    )
    {
        if (inputs.Count != 1)
        {
            throw new BenchUsageException("a driver row takes one input, the connection file");
        }

        int batches = Option(options, "batches");
        int batch = Option(options, "batch");
        string sql = InsertSql(batch, placeholder);
        string expected = RowChecksum.Expected("driver.insert", options);
        var state = new PassState();
        await using DatabaseSource opened = source(inputs[0]);
        TimedPasses timed = await BenchProtocol
            .TimeAsync(
                Warmup(warmup),
                passes,
                async () =>
                {
                    if (state.Ran)
                    {
                        await ReadBackAsync(opened, state, expected).ConfigureAwait(false);
                    }

                    await ExecuteAsync(opened, "TRUNCATE TABLE " + InsertTable).ConfigureAwait(false);
                    state.Checksum = default;
                    state.Ran = false;
                },
                () => InsertEachAsync(opened, state, sql, batches, batch)
            )
            .ConfigureAwait(false);
        await ReadBackAsync(opened, state, expected).ConfigureAwait(false);
        return new RowResult(
            timed.PassesMs,
            state.Checksum.ToHex(),
            null,
            (double)timed.AllocatedBytes / ((long)passes * batches),
            timed.WarmupMs
        );
    }

    // The connection file run.py writes (benchmark README, Connection file), checked for the driver's provider; the rows
    // measure the data path, so only tls off is accepted.
    public static JsonElement Connection(JsonDocument document, string provider)
    {
        ArgumentNullException.ThrowIfNull(document);
        JsonElement root = document.RootElement;
        if (root.GetProperty("provider").GetString() != provider)
        {
            throw new BenchUsageException("the connection file is not for provider " + provider);
        }

        if (root.GetProperty("tls").GetString() != "off")
        {
            throw new BenchUsageException("tls must be off: the driver rows run without TLS");
        }

        return root;
    }

    public static JsonDocument Parse(byte[] connectionFile)
    {
        ArgumentNullException.ThrowIfNull(connectionFile);
        try
        {
            return JsonDocument.Parse(connectionFile);
        }
        catch (JsonException)
        {
            throw new BenchUsageException("the connection file is not JSON");
        }
    }

    internal static int Warmup(int asked) => Math.Max(asked, WarmupPasses);

    internal static int Option(string options, string name)
    {
        using JsonDocument document = JsonDocument.Parse(options);
        return document.RootElement.TryGetProperty(name, out JsonElement value) && value.TryGetInt32(out int number) && number > 0
            ? number
            : throw new BenchUsageException("option " + name + " must be a positive integer");
    }

    private static async Task<RowResult> RunAsync(
        IReadOnlyList<byte[]> inputs,
        string options,
        int warmup,
        int passes,
        Func<byte[], DatabaseSource> source,
        string operation,
        string unitOption,
        Func<DatabaseSource, PassState, int, Task> pass
    )
    {
        if (inputs.Count != 1)
        {
            throw new BenchUsageException("a driver row takes one input, the connection file");
        }

        int units = Option(options, unitOption);
        string expected = RowChecksum.Expected(operation, options);
        var state = new PassState();
        await using DatabaseSource opened = source(inputs[0]);
        TimedPasses timed = await BenchProtocol
            .TimeAsync(
                Warmup(warmup),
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
                () => pass(opened, state, units)
            )
            .ConfigureAwait(false);
        state.Verify(expected);
        return new RowResult(
            timed.PassesMs,
            state.Checksum.ToHex(),
            null,
            (double)timed.AllocatedBytes / ((long)passes * units),
            timed.WarmupMs
        );
    }

    private static async Task QueryEachAsync(DatabaseSource source, PassState state, int units, string sql, Func<int, long> key)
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

    private static string InsertSql(int batch, Func<int, string> placeholder)
    {
        var sql = new System.Text.StringBuilder("INSERT INTO " + InsertTable + " (" + Columns + ") VALUES ");
        for (int k = 0; k < batch; k++)
        {
            sql.Append(k == 0 ? "(" : ", (");
            for (int c = 0; c < 11; c++)
            {
                sql.Append(c == 0 ? "" : ", ").Append(placeholder(k * 11 + c + 1));
            }

            sql.Append(')');
        }

        return sql.ToString();
    }

    private static async Task InsertEachAsync(DatabaseSource source, PassState state, string sql, int batches, int batch)
    {
        for (int b = 0; b < batches; b++)
        {
            DatabaseConnection connection = await source.OpenConnectionAsync().ConfigureAwait(false);
            await using (connection.ConfigureAwait(false))
            {
                DatabaseCommand command = connection.CreateCommand(sql);
                for (int k = 0; k < batch; k++)
                {
                    AddRow(command.Parameters, BenchDataset.InsertRow(b, k));
                }

                await command.ExecuteAsync().ConfigureAwait(false);
            }
        }

        state.Ran = true;
    }

    private static void AddRow(ParameterWriter parameters, BenchCustomer row)
    {
        parameters.Add(row.Id);
        parameters.Add(row.Name);
        parameters.Add(row.Email);
        parameters.Add(row.Country);
        parameters.Add(row.IsActive);
        parameters.Add(row.Visits);
        parameters.Add(row.Balance);
        parameters.Add(row.Score);
        parameters.Add(row.Created);
        parameters.Add(row.ExternalId);
        if (row.Notes is null)
        {
            parameters.AddNull(ScalarKind.String);
        }
        else
        {
            parameters.Add(row.Notes);
        }
    }

    private static async Task ReadBackAsync(DatabaseSource source, PassState state, string expected)
    {
        DatabaseConnection connection = await source.OpenConnectionAsync().ConfigureAwait(false);
        await using (connection.ConfigureAwait(false))
        {
            RowReader reader = await connection
                .CreateCommand("SELECT " + Columns + " FROM " + InsertTable + " ORDER BY id")
                .ExecuteReaderAsync()
                .ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                state.Checksum = default;
                while (await reader.ReadAsync().ConfigureAwait(false))
                {
                    Hash(reader, ref state.Checksum);
                }
            }
        }

        state.Verify(expected);
    }

    private static async Task ExecuteAsync(DatabaseSource source, string sql)
    {
        DatabaseConnection connection = await source.OpenConnectionAsync().ConfigureAwait(false);
        await using (connection.ConfigureAwait(false))
        {
            await connection.CreateCommand(sql).ExecuteAsync().ConfigureAwait(false);
        }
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

    internal sealed class PassState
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
