using System.Data;
using System.Data.Common;
using System.Globalization;
using System.Text;
using Darkraise.Benchmarks;
using Darkraise.Benchmarks.Data;

namespace EfCoreBench;

internal static class DriverRows
{
    // EF Core's SQLite form of a DateTime stored as TEXT.
    private const string SqliteDateTime = "yyyy-MM-dd HH:mm:ss.FFFFFFF";

    // TRUNCATE leaves no dead rows behind on the servers' tmpfs; SQLite has no TRUNCATE and empties a table on an
    // unqualified DELETE.
    public static string EmptyInsertTable(string provider) =>
        (provider == "sqlite" ? "DELETE FROM " : "TRUNCATE TABLE ") + BenchContext.InsertTable;

    public static async Task<RowOutcome> RunAsync(string operation, RowContext row)
    {
        string provider = row.Connection.Provider;
        string connectionString = Providers.ConnectionString(row.Connection);
        var state = new PassState();
        Func<Task> pass;
        int units;
        bool insert = false;
        switch (operation)
        {
            case "driver.bykey":
                units = row.Option("lookups");
                string byKey = "SELECT " + BenchContext.Columns + " FROM " + BenchContext.CustomerTable + " WHERE id = @id";
                pass = () => ByKeyAsync(provider, connectionString, byKey, state, units);
                break;
            case "driver.list":
                units = row.Option("queries");
                string list = ListQuery(provider, row.Option("rows"));
                pass = () => ListAsync(provider, connectionString, list, state, units);
                break;
            case "driver.insert":
                units = row.Option("batches");
                int batch = row.Option("batch");
                string insertSql = InsertQuery(batch);
                insert = true;
                pass = () => InsertAsync(provider, connectionString, insertSql, state, units, batch);
                break;
            default:
                throw new ArgumentException("unknown operation " + operation, nameof(operation));
        }

        Func<Task> setup = insert
            ? async () =>
            {
                if (state.Ran)
                    await ReadBackAsync(provider, connectionString, state, row.Expected).ConfigureAwait(false);
                await ExecuteAsync(provider, connectionString, EmptyInsertTable(provider)).ConfigureAwait(false);
                state.Checksum = default;
                state.Ran = false;
            }
            : () =>
            {
                if (state.Ran)
                    state.Verify(row.Expected);
                state.Checksum = default;
                state.Ran = false;
                return Task.CompletedTask;
            };

        TimedPasses timed = await BenchProtocol
            .TimeAsync(row.Warmup, row.Passes, setup, pass, row.WarmupFloor)
            .ConfigureAwait(false);
        if (insert)
            await ReadBackAsync(provider, connectionString, state, row.Expected).ConfigureAwait(false);
        else
            state.Verify(row.Expected);
        return new RowOutcome(
            timed.PassesMs,
            state.Checksum.ToHex(),
            (double)timed.AllocatedBytes / (row.Passes * units),
            timed.WarmupMs,
            timed.WarmupCpuMs
        );
    }

    private static string ListQuery(string provider, int rows)
    {
        string limit = rows.ToString(CultureInfo.InvariantCulture);
        return provider == "sqlserver"
            ? "SELECT TOP ("
                + limit
                + ") "
                + BenchContext.Columns
                + " FROM "
                + BenchContext.CustomerTable
                + " WHERE id >= @start ORDER BY id"
            : "SELECT "
                + BenchContext.Columns
                + " FROM "
                + BenchContext.CustomerTable
                + " WHERE id >= @start ORDER BY id LIMIT "
                + limit;
    }

    private static string InsertQuery(int batch)
    {
        var sql = new StringBuilder("INSERT INTO " + BenchContext.InsertTable + " (" + BenchContext.Columns + ") VALUES ");
        for (int k = 0; k < batch; k++)
        {
            sql.Append(k == 0 ? "(" : ", (");
            for (int c = 0; c < 11; c++)
                sql.Append(c == 0 ? "" : ", ").Append(CultureInfo.InvariantCulture, $"@p{k * 11 + c}");
            sql.Append(')');
        }

        return sql.ToString();
    }

    private static async Task ByKeyAsync(string provider, string connectionString, string sql, PassState state, int lookups)
    {
        for (int i = 0; i < lookups; i++)
        {
            DbConnection connection = Providers.CreateConnection(provider, connectionString);
            await using (connection.ConfigureAwait(false))
            {
                await connection.OpenAsync().ConfigureAwait(false);
                DbCommand command = connection.CreateCommand();
                await using (command.ConfigureAwait(false))
                {
                    command.CommandText = sql;
                    AddParameter(command, "@id", BenchDataset.Key(i));
                    await ReadAsync(provider, command, state).ConfigureAwait(false);
                }
            }
        }

        state.Ran = true;
    }

    private static async Task ListAsync(string provider, string connectionString, string sql, PassState state, int queries)
    {
        for (int q = 0; q < queries; q++)
        {
            DbConnection connection = Providers.CreateConnection(provider, connectionString);
            await using (connection.ConfigureAwait(false))
            {
                await connection.OpenAsync().ConfigureAwait(false);
                DbCommand command = connection.CreateCommand();
                await using (command.ConfigureAwait(false))
                {
                    command.CommandText = sql;
                    AddParameter(command, "@start", BenchDataset.Start(q));
                    await ReadAsync(provider, command, state).ConfigureAwait(false);
                }
            }
        }

        state.Ran = true;
    }

    private static async Task InsertAsync(
        string provider,
        string connectionString,
        string sql,
        PassState state,
        int batches,
        int batch
    )
    {
        for (int b = 0; b < batches; b++)
        {
            DbConnection connection = Providers.CreateConnection(provider, connectionString);
            await using (connection.ConfigureAwait(false))
            {
                await connection.OpenAsync().ConfigureAwait(false);
                DbCommand command = connection.CreateCommand();
                await using (command.ConfigureAwait(false))
                {
                    command.CommandText = sql;
                    for (int k = 0; k < batch; k++)
                        AddRow(provider, command, k * 11, BenchDataset.InsertRow(b, k));
                    await command.ExecuteNonQueryAsync().ConfigureAwait(false);
                }
            }
        }

        state.Ran = true;
    }

    private static async Task ReadBackAsync(string provider, string connectionString, PassState state, string expected)
    {
        DbConnection connection = Providers.CreateConnection(provider, connectionString);
        await using (connection.ConfigureAwait(false))
        {
            await connection.OpenAsync().ConfigureAwait(false);
            DbCommand command = connection.CreateCommand();
            await using (command.ConfigureAwait(false))
            {
                command.CommandText = "SELECT " + BenchContext.Columns + " FROM " + BenchContext.InsertTable + " ORDER BY id";
                state.Checksum = default;
                await ReadAsync(provider, command, state).ConfigureAwait(false);
            }
        }

        state.Verify(expected);
    }

    private static async Task ExecuteAsync(string provider, string connectionString, string sql)
    {
        DbConnection connection = Providers.CreateConnection(provider, connectionString);
        await using (connection.ConfigureAwait(false))
        {
            await connection.OpenAsync().ConfigureAwait(false);
            DbCommand command = connection.CreateCommand();
            await using (command.ConfigureAwait(false))
            {
                command.CommandText = sql;
                await command.ExecuteNonQueryAsync().ConfigureAwait(false);
            }
        }
    }

    private static async Task ReadAsync(string provider, DbCommand command, PassState state)
    {
        DbDataReader reader = await command.ExecuteReaderAsync().ConfigureAwait(false);
        await using (reader.ConfigureAwait(false))
        {
            while (await reader.ReadAsync().ConfigureAwait(false))
                Hash(provider, reader, state);
        }
    }

    // Hashes the 11 columns in declared order, converting SQLite's TEXT forms (spec 3.2) first; MySql.Data already
    // reads a char(36) column as a Guid.
    private static void Hash(string provider, DbDataReader reader, PassState state)
    {
        bool sqlite = provider == "sqlite";
        state.Checksum.Add(reader.GetInt64(0));
        state.Checksum.Add(reader.GetString(1));
        state.Checksum.Add(reader.GetString(2));
        state.Checksum.Add(reader.GetString(3));
        state.Checksum.Add(reader.GetBoolean(4));
        state.Checksum.Add(reader.GetInt32(5));
        state.Checksum.Add(sqlite ? decimal.Parse(reader.GetString(6), CultureInfo.InvariantCulture) : reader.GetDecimal(6));
        state.Checksum.Add(reader.GetDouble(7));
        state.Checksum.Add(
            sqlite
                ? DateTime.ParseExact(reader.GetString(8), SqliteDateTime, CultureInfo.InvariantCulture)
                : reader.GetDateTime(8)
        );
        state.Checksum.Add(sqlite ? Guid.Parse(reader.GetString(9)) : reader.GetGuid(9));
        state.Checksum.Add(reader.IsDBNull(10) ? null : reader.GetString(10));
    }

    private static void AddRow(string provider, DbCommand command, int first, BenchCustomer row)
    {
        bool sqlite = provider == "sqlite";
        AddParameter(command, Name(first), row.Id);
        AddParameter(command, Name(first + 1), row.Name);
        AddParameter(command, Name(first + 2), row.Email);
        AddParameter(command, Name(first + 3), row.Country);
        AddParameter(command, Name(first + 4), row.IsActive);
        AddParameter(command, Name(first + 5), row.Visits);
        AddParameter(command, Name(first + 6), sqlite ? row.Balance.ToString(CultureInfo.InvariantCulture) : row.Balance);
        AddParameter(command, Name(first + 7), row.Score);
        DbParameter created = AddParameter(
            command,
            Name(first + 8),
            sqlite ? row.Created.ToString(SqliteDateTime, CultureInfo.InvariantCulture) : row.Created
        );
        // SqlClient sends a DateTime as datetime (1/300 s) unless told otherwise; the column is datetime2.
        if (provider == "sqlserver")
            created.DbType = DbType.DateTime2;
        object externalId = provider switch
        {
            "sqlite" => row.ExternalId.ToString().ToUpperInvariant(),
            "mysql" => row.ExternalId.ToString(),
            _ => row.ExternalId,
        };
        AddParameter(command, Name(first + 9), externalId);
        AddParameter(command, Name(first + 10), (object?)row.Notes ?? DBNull.Value);
    }

    private static string Name(int index) => "@p" + index.ToString(CultureInfo.InvariantCulture);

    private static DbParameter AddParameter(DbCommand command, string name, object value)
    {
        DbParameter parameter = command.CreateParameter();
        parameter.ParameterName = name;
        parameter.Value = value;
        command.Parameters.Add(parameter);
        return parameter;
    }
}
