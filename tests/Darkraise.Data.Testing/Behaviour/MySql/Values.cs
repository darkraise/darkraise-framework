#if DATA_DRIVER_MYSQL
using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.MySql;

namespace Darkraise.Data.Testing.Behaviour.MySql;

// Every kind of spec §3.6 through a real server: written as a binary parameter into a column of the type it is sent
// as, then read back through the binary protocol (a prepared SELECT) and the text protocol (ForceTextProtocolForTest).
public static class Values
{
    private const string Columns = """
        id INT PRIMARY KEY,
        b TINYINT(1), bit1 BIT(1), i16 SMALLINT, i32 INT, i64 BIGINT, u32 INT UNSIGNED, y YEAR,
        f FLOAT, d DOUBLE, m DECIMAL(65,30), s VARCHAR(100), t TEXT, j JSON, e ENUM('a','b'), bin VARBINARY(100),
        g CHAR(36), dt DATE, tm TIME(6), ts TIME(6), dtm DATETIME(6), dto DATETIME(6)
        """;

    private const string Names = "b, bit1, i16, i32, i64, u32, y, f, d, m, s, t, j, e, bin, g, dt, tm, ts, dtm, dto";

    private static readonly Guid SampleGuid = Guid.Parse("0f8fad5b-d9cb-469f-a165-70867728950e");
    private static readonly byte[] SampleBytes = [0, 1, 254, 255];
    private static readonly TimeOnly SampleTime = new TimeOnly(13, 14, 15).Add(TimeSpan.FromTicks(1_234_560));
    private static readonly TimeSpan SampleSpan = -new TimeSpan(4, 4, 30, 15).Add(TimeSpan.FromTicks(10));
    private static readonly DateTime SampleDateTime = new DateTime(2026, 12, 9, 10, 11, 12).AddTicks(3_456_780);

    public static async Task Mysql_values_every_kind_both_protocols(DatabaseServer server, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(server);
        string table = $"values_{Guid.NewGuid():N}";
        await using var source = new MySqlSource(MySqlServers.Options(server));
        await ScriptAsync(source, $"CREATE TABLE {table} ({Columns})", cancellationToken).ConfigureAwait(false);
        try
        {
            DatabaseConnection connection = await source.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
            await using (connection.ConfigureAwait(false))
            {
                DatabaseCommand insert = connection.CreateCommand(
                    $"INSERT INTO {table} (id, {Names}) VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?)"
                );
                insert.Parameters.Add(1);
                insert.Parameters.Add(true);
                insert.Parameters.Add(true);
                insert.Parameters.Add((short)-2);
                insert.Parameters.Add(70_000);
                insert.Parameters.Add(9_000_000_000L);
                insert.Parameters.Add(4_000_000_000L);
                insert.Parameters.Add((short)2026);
                insert.Parameters.Add(1234567f);
                insert.Parameters.Add(0.25);
                insert.Parameters.Add(1.5m);
                insert.Parameters.Add("é ü");
                insert.Parameters.Add("long text");
                insert.Parameters.Add("""{"a": 1}""");
                insert.Parameters.Add("b");
                insert.Parameters.Add(SampleBytes);
                insert.Parameters.Add(SampleGuid);
                insert.Parameters.Add(new DateOnly(2026, 12, 9));
                insert.Parameters.Add(SampleTime);
                insert.Parameters.Add(SampleSpan);
                insert.Parameters.Add(SampleDateTime);
                insert.Parameters.Add(new DateTimeOffset(2026, 12, 9, 10, 0, 0, TimeSpan.FromHours(7)));
                Check.Equal(
                    1L,
                    await insert.ExecuteAsync(cancellationToken).ConfigureAwait(false),
                    "rows the full insert affects"
                );

                DatabaseCommand nulls = connection.CreateCommand(
                    $"INSERT INTO {table} (id, {Names}) VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?)"
                );
                nulls.Parameters.Add(2);
                foreach (
                    ScalarKind kind in (ScalarKind[])
                        [
                            ScalarKind.Boolean,
                            ScalarKind.Boolean,
                            ScalarKind.Int16,
                            ScalarKind.Int32,
                            ScalarKind.Int64,
                            ScalarKind.Int64,
                            ScalarKind.Int16,
                            ScalarKind.Single,
                            ScalarKind.Double,
                            ScalarKind.Decimal,
                            ScalarKind.String,
                            ScalarKind.String,
                            ScalarKind.String,
                            ScalarKind.String,
                            ScalarKind.Bytes,
                            ScalarKind.Guid,
                            ScalarKind.DateOnly,
                            ScalarKind.TimeOnly,
                            ScalarKind.TimeSpan,
                            ScalarKind.DateTime,
                            ScalarKind.DateTimeOffset,
                        ]
                )
                    nulls.Parameters.AddNull(kind);
                await nulls.ExecuteAsync(cancellationToken).ConfigureAwait(false);

                await connection
                    .ExecuteScriptAsync($"INSERT INTO {table} (id, m) VALUES (3, 0.{new string('0', 28)}1)", cancellationToken)
                    .ConfigureAwait(false);
            }

            await ReadAsync(server, table, text: false, cancellationToken).ConfigureAwait(false);
            await ReadAsync(server, table, text: true, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            await ScriptAsync(source, $"DROP TABLE IF EXISTS {table}", CancellationToken.None).ConfigureAwait(false);
        }
    }

    public static async Task Mysql_values_guid_formats_and_offsets(DatabaseServer server, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(server);
        string table = $"guids_{Guid.NewGuid():N}";
        string text = SampleGuid.ToString("D");
        await using var source = new MySqlSource(MySqlServers.Options(server));
        MySqlSourceOptions binaryOptions = MySqlServers.Options(server);
        binaryOptions.GuidFormat = MySqlGuidFormat.Binary16;
        await using var binarySource = new MySqlSource(binaryOptions);
        await ScriptAsync(
                source,
                $"CREATE TABLE {table} (id INT PRIMARY KEY, g36 CHAR(36), g16 BINARY(16), at DATETIME(6))",
                cancellationToken
            )
            .ConfigureAwait(false);
        try
        {
            DatabaseConnection connection = await source.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
            await using (connection.ConfigureAwait(false))
            {
                DatabaseCommand insert = connection.CreateCommand($"INSERT INTO {table} (id, g36, at) VALUES (1, ?, ?)");
                insert.Parameters.Add(SampleGuid);
                insert.Parameters.Add(new DateTimeOffset(2026, 12, 9, 10, 0, 0, TimeSpan.FromHours(7)));
                await insert.ExecuteAsync(cancellationToken).ConfigureAwait(false);
            }

            DatabaseConnection binary = await binarySource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
            await using (binary.ConfigureAwait(false))
            {
                DatabaseCommand update = binary.CreateCommand($"UPDATE {table} SET g16 = ? WHERE id = 1");
                update.Parameters.Add(SampleGuid);
                await update.ExecuteAsync(cancellationToken).ConfigureAwait(false);
            }

            DatabaseConnection reader = await source.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                RowReader row = await reader
                    .CreateCommand($"SELECT g36, g36 = '{text}', g16 = UUID_TO_BIN('{text}'), g16, at FROM {table} WHERE id = 1")
                    .ExecuteReaderAsync(cancellationToken)
                    .ConfigureAwait(false);
                await using (row.ConfigureAwait(false))
                {
                    Check.True(await row.ReadAsync(cancellationToken).ConfigureAwait(false), "the GUID row is read");
                    Check.Equal(text, row.GetString(0), "GuidFormat=Char36 stores the D text in CHAR(36)");
                    Check.Equal(1L, row.GetInt64(1), "the CHAR(36) value equals the D text");
                    Check.Equal(1L, row.GetInt64(2), "GuidFormat=Binary16 stores UUID_TO_BIN(<text>) in BINARY(16)");
                    Check.Equal(SampleGuid, row.GetGuid(0), "GetGuid on CHAR(36)");
                    Check.Equal(SampleGuid, row.GetGuid(3), "GetGuid on BINARY(16)");
                    DateTimeOffset at = row.GetDateTimeOffset(4);
                    Check.Equal(new DateTimeOffset(2026, 12, 9, 3, 0, 0, TimeSpan.Zero), at, "the UTC instant in DATETIME");
                    Check.Equal(TimeSpan.Zero, at.Offset, "a DateTimeOffset reads with offset zero");
                }
            }
        }
        finally
        {
            await ScriptAsync(source, $"DROP TABLE IF EXISTS {table}", CancellationToken.None).ConfigureAwait(false);
        }
    }

    private static async Task ReadAsync(DatabaseServer server, string table, bool text, CancellationToken cancellationToken)
    {
        string protocol = text ? "text" : "binary";
        MySqlSourceOptions options = MySqlServers.Options(server);
        options.ForceTextProtocolForTest = text;
        await using var source = new MySqlSource(options);
        DatabaseConnection connection = await source.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using (connection.ConfigureAwait(false))
        {
            RowReader row = await connection
                .CreateCommand($"SELECT {Names} FROM {table} ORDER BY id")
                .ExecuteReaderAsync(cancellationToken)
                .ConfigureAwait(false);
            await using (row.ConfigureAwait(false))
            {
                Check.True(await row.ReadAsync(cancellationToken).ConfigureAwait(false), $"{protocol}: the values row");
                Check.Equal(true, row.GetBoolean(0), $"{protocol}: TINYINT(1)");
                Check.Equal(true, row.GetBoolean(1), $"{protocol}: BIT(1)");
                Check.Equal((short)-2, row.GetInt16(2), $"{protocol}: SMALLINT");
                Check.Equal(70_000, row.GetInt32(3), $"{protocol}: INT");
                Check.Equal(9_000_000_000L, row.GetInt64(4), $"{protocol}: BIGINT");
                Check.Equal(4_000_000_000L, row.GetInt64(5), $"{protocol}: INT UNSIGNED as Int64");
                Check.Equal((short)2026, row.GetInt16(6), $"{protocol}: YEAR");
                Check.Equal(text ? 1234570f : 1234567f, row.GetSingle(7), $"{protocol}: FLOAT 1234567");
                Check.Equal(0.25, row.GetDouble(8), $"{protocol}: DOUBLE");
                Check.Equal(1.5m, row.GetDecimal(9), $"{protocol}: DECIMAL(65,30)");
                Check.Equal("é ü", row.GetString(10), $"{protocol}: VARCHAR");
                Check.Equal("long text", row.GetString(11), $"{protocol}: TEXT");
                Check.Equal("""{"a": 1}""", row.GetString(12), $"{protocol}: JSON");
                Check.Equal("b", row.GetString(13), $"{protocol}: ENUM");
                Check.Equal(Convert.ToHexString(SampleBytes), Convert.ToHexString(row.GetBytes(14)), $"{protocol}: VARBINARY");
                Check.Equal(SampleGuid, row.GetGuid(15), $"{protocol}: CHAR(36) GUID");
                Check.Equal(new DateOnly(2026, 12, 9), row.GetDateOnly(16), $"{protocol}: DATE");
                Check.Equal(SampleTime, row.GetTimeOnly(17), $"{protocol}: TIME as TimeOnly");
                Check.Equal(SampleSpan, row.GetTimeSpan(18), $"{protocol}: TIME beyond 24 h as TimeSpan");
                DateTime dateTime = row.GetDateTime(19);
                Check.Equal(SampleDateTime, dateTime, $"{protocol}: DATETIME(6)");
                Check.Equal(DateTimeKind.Unspecified, dateTime.Kind, $"{protocol}: DATETIME reads as Unspecified");
                Check.Equal(
                    new DateTimeOffset(2026, 12, 9, 3, 0, 0, TimeSpan.Zero),
                    row.GetDateTimeOffset(20),
                    $"{protocol}: DateTimeOffset as the UTC wall clock"
                );

                Check.True(await row.ReadAsync(cancellationToken).ConfigureAwait(false), $"{protocol}: the NULL row");
                for (int i = 0; i < row.FieldCount; i++)
                    Check.True(row.IsNull(i), $"{protocol}: column {row.GetFieldName(i)} of the NULL row is NULL");
                await Check
                    .ThrowsAsync<InvalidCastException>(
                        () => Task.FromResult(row.GetInt32(3)),
                        $"{protocol}: a typed getter on NULL"
                    )
                    .ConfigureAwait(false);

                Check.True(await row.ReadAsync(cancellationToken).ConfigureAwait(false), $"{protocol}: the scale-29 row");
                InvalidCastException scale = await Check
                    .ThrowsAsync<InvalidCastException>(
                        () => Task.FromResult(row.GetDecimal(9)),
                        $"{protocol}: a DECIMAL needing scale 29"
                    )
                    .ConfigureAwait(false);
                Check.True(!scale.Message.Contains("0001", StringComparison.Ordinal), $"{protocol}: the refusal omits the value");
                Check.True(!await row.ReadAsync(cancellationToken).ConfigureAwait(false), $"{protocol}: three rows");
            }
        }
    }

    private static async Task ScriptAsync(MySqlSource source, string sql, CancellationToken cancellationToken)
    {
        DatabaseConnection connection = await source.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using (connection.ConfigureAwait(false))
            await connection.ExecuteScriptAsync(sql, cancellationToken).ConfigureAwait(false);
    }
}
#endif
