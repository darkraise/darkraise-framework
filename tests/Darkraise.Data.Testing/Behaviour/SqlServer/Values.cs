#if DATA_DRIVER_SQLSERVER
using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.SqlServer;

namespace Darkraise.Data.Testing.Behaviour.SqlServer;

public static class Values
{
    private const string Text = "Grüße, 世界";
    private const decimal Money = 12345.6789m;
    private static readonly byte[] Bytes = [0, 1, 2, 255];
    private static readonly Guid Id = new("6F9619FF-8B86-D011-B42D-00C04FC964FF");
    private static readonly DateOnly Date = new(2026, 12, 12);
    private static readonly TimeOnly Time = new TimeOnly(13, 14, 15).Add(TimeSpan.FromTicks(1_234_567));
    private static readonly DateTime Stamp = new DateTime(2026, 12, 12, 13, 14, 15, DateTimeKind.Unspecified).AddTicks(1_234_567);
    private static readonly DateTimeOffset Offset = new(Stamp, TimeSpan.FromMinutes(330));
    private static readonly TimeSpan Span = TimeSpan.FromDays(1) - TimeSpan.FromTicks(1);

    private const string Columns =
        "bt bit, si smallint, i int, bi bigint, r real, f float, d decimal(29, 4), s nvarchar(100), b varbinary(100), "
        + "g uniqueidentifier, dt date, t time(7), d2 datetime2(7), o datetimeoffset(7), ts time(7)";

    private const string Names = "bt, si, i, bi, r, f, d, s, b, g, dt, t, d2, o, ts";

    private static readonly ScalarKind[] Kinds =
    [
        ScalarKind.Boolean,
        ScalarKind.Int16,
        ScalarKind.Int32,
        ScalarKind.Int64,
        ScalarKind.Single,
        ScalarKind.Double,
        ScalarKind.Decimal,
        ScalarKind.String,
        ScalarKind.Bytes,
        ScalarKind.Guid,
        ScalarKind.DateOnly,
        ScalarKind.TimeOnly,
        ScalarKind.DateTime,
        ScalarKind.DateTimeOffset,
        ScalarKind.TimeSpan,
    ];

    // A13: every kind of spec §3.6 and NULL through a parameter and a column of its declared type, read back by a
    // parameterless and a parameterized command; every type a getter reads; AddNull() into four column types.
    public static async Task Sqlserver_values_round_trips(DatabaseServer server, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(server);
        await using var source = new SqlServerSource(Unpooled(server));
        DatabaseConnection connection = await source.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using (connection.ConfigureAwait(false))
        {
            await Execute(connection, $"CREATE TABLE #v (id int, {Columns})", cancellationToken).ConfigureAwait(false);
            DatabaseCommand insert = connection.CreateCommand(
                "INSERT INTO #v VALUES (1, @p0, @p1, @p2, @p3, @p4, @p5, @p6, @p7, @p8, @p9, @p10, @p11, @p12, @p13, @p14)"
            );
            AddValues(insert.Parameters, Stamp);
            Check.Equal(1L, await insert.ExecuteAsync(cancellationToken).ConfigureAwait(false), "the values row's count");

            DatabaseCommand nulls = connection.CreateCommand(
                "INSERT INTO #v VALUES (2, @p0, @p1, @p2, @p3, @p4, @p5, @p6, @p7, @p8, @p9, @p10, @p11, @p12, @p13, @p14)"
            );
            foreach (ScalarKind kind in Kinds)
            {
                nulls.Parameters.AddNull(kind);
            }

            Check.Equal(1L, await nulls.ExecuteAsync(cancellationToken).ConfigureAwait(false), "the NULL row's count");

            DatabaseCommand utc = connection.CreateCommand("INSERT INTO #v (id, d2) VALUES (3, @p0)");
            utc.Parameters.Add(DateTime.SpecifyKind(Stamp, DateTimeKind.Utc));
            await utc.ExecuteAsync(cancellationToken).ConfigureAwait(false);

            await ReadValuesAsync(
                    connection.CreateCommand($"SELECT {Names} FROM #v WHERE id IN (1, 2) ORDER BY id"),
                    "a parameterless SELECT",
                    cancellationToken
                )
                .ConfigureAwait(false);
            DatabaseCommand filtered = connection.CreateCommand($"SELECT {Names} FROM #v WHERE id IN (@p0, @p1) ORDER BY id");
            filtered.Parameters.Add(1);
            filtered.Parameters.Add(2);
            await ReadValuesAsync(filtered, "a parameterized SELECT", cancellationToken).ConfigureAwait(false);

            DatabaseCommand echo = connection.CreateCommand(
                "SELECT @p0, @p1, @p2, @p3, @p4, @p5, @p6, @p7, @p8, @p9, @p10, @p11, @p12, @p13, @p14"
            );
            AddValues(echo.Parameters, Stamp);
            await using (RowReader echoed = await echo.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
            {
                Check.True(await echoed.ReadAsync(cancellationToken).ConfigureAwait(false), "the echo returns a row");
                CheckValues(echoed, "the echoed parameters");
            }

            await using (
                RowReader reader = await connection
                    .CreateCommand("SELECT d2 FROM #v WHERE id = 3")
                    .ExecuteReaderAsync(cancellationToken)
                    .ConfigureAwait(false)
            )
            {
                Check.True(await reader.ReadAsync(cancellationToken).ConfigureAwait(false), "the Utc row returns");
                DateTime read = reader.GetDateTime(0);
                Check.Equal(Stamp, read, "a Utc DateTime stored as its wall clock");
                Check.Equal(DateTimeKind.Unspecified, read.Kind, "GetDateTime's kind");
            }

            await ReadWidenedAsync(connection, cancellationToken).ConfigureAwait(false);
            await ReadDecimalLimitsAsync(connection, cancellationToken).ConfigureAwait(false);

            await Execute(
                    connection,
                    "CREATE TABLE #n (i int, d2 datetime2(7), g uniqueidentifier, s nvarchar(10))",
                    cancellationToken
                )
                .ConfigureAwait(false);
            DatabaseCommand untyped = connection.CreateCommand("INSERT INTO #n VALUES (@p0, @p1, @p2, @p3)");
            for (int i = 0; i < 4; i++)
            {
                untyped.Parameters.AddNull();
            }

            Check.Equal(1L, await untyped.ExecuteAsync(cancellationToken).ConfigureAwait(false), "AddNull() into four columns");
            await using (
                RowReader reader = await connection
                    .CreateCommand("SELECT i, d2, g, s FROM #n")
                    .ExecuteReaderAsync(cancellationToken)
                    .ConfigureAwait(false)
            )
            {
                Check.True(await reader.ReadAsync(cancellationToken).ConfigureAwait(false), "the AddNull() row returns");
                for (int i = 0; i < 4; i++)
                {
                    Check.True(reader.IsNull(i), $"AddNull() stored NULL in column {i}");
                }
            }
        }
    }

    // A14: a getter on a type it does not read and a typed getter on NULL name the column and the server type;
    // AddNull() into varbinary fails with 257.
    public static async Task Sqlserver_values_rejections(DatabaseServer server, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(server);
        await using var source = new SqlServerSource(Unpooled(server));
        DatabaseConnection connection = await source.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using (connection.ConfigureAwait(false))
        {
            await using (
                RowReader reader = await connection
                    .CreateCommand("SELECT CAST(1 AS bit) AS flag, CAST(NULL AS datetime2(3)) AS missing, N'x' AS word")
                    .ExecuteReaderAsync(cancellationToken)
                    .ConfigureAwait(false)
            )
            {
                Check.True(await reader.ReadAsync(cancellationToken).ConfigureAwait(false), "the row returns");
                Rejected(() => reader.GetInt32(0), "flag", "bit", "GetInt32 on a bit");
                Rejected(() => reader.GetDateTime(1), "missing", "datetime2(3)", "GetDateTime on NULL");
                Rejected(() => reader.GetGuid(2), "word", "nvarchar(1)", "GetGuid on an nvarchar");
            }

            await Execute(connection, "CREATE TABLE #b (b varbinary(10))", cancellationToken).ConfigureAwait(false);
            DatabaseCommand insert = connection.CreateCommand("INSERT INTO #b VALUES (@p0)");
            insert.Parameters.AddNull();
            DatabaseServerException refused = await Check
                .ThrowsAsync<DatabaseServerException>(
                    async () => await insert.ExecuteAsync(cancellationToken).ConfigureAwait(false),
                    "AddNull() into varbinary"
                )
                .ConfigureAwait(false);
            Check.Equal<int?>(257, refused.ErrorNumber, "AddNull() into varbinary's error number");
        }
    }

    // A15: 10 MiB (max) values round-trip whole; varchar under four collations reads back what was written; on 2025 a
    // json column reads through GetString.
    public static async Task Sqlserver_values_large_and_collated(DatabaseServer server, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(server);
        await using var source = new SqlServerSource(Unpooled(server));
        DatabaseConnection connection = await source.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using (connection.ConfigureAwait(false))
        {
            string large = string.Create(5 * 1024 * 1024, 0, (chars, _) => FillText(chars));
            byte[] blob = new byte[10 * 1024 * 1024];
            for (int i = 0; i < blob.Length; i++)
            {
                blob[i] = (byte)(i * 31 + 7);
            }

            await Execute(connection, "CREATE TABLE #l (s nvarchar(max), b varbinary(max))", cancellationToken)
                .ConfigureAwait(false);
            DatabaseCommand insert = connection.CreateCommand("INSERT INTO #l VALUES (@p0, @p1)");
            insert.Parameters.Add(large);
            insert.Parameters.Add(blob);
            await insert.ExecuteAsync(cancellationToken).ConfigureAwait(false);
            await using (
                RowReader reader = await connection
                    .CreateCommand("SELECT s, b, DATALENGTH(s), DATALENGTH(b) FROM #l")
                    .ExecuteReaderAsync(cancellationToken)
                    .ConfigureAwait(false)
            )
            {
                Check.True(await reader.ReadAsync(cancellationToken).ConfigureAwait(false), "the large row returns");
                Check.Equal(10L * 1024 * 1024, reader.GetInt64(2), "the stored nvarchar(max)'s bytes");
                Check.Equal(10L * 1024 * 1024, reader.GetInt64(3), "the stored varbinary(max)'s bytes");
                Check.True(reader.GetString(0) == large, "a 10 MiB nvarchar(max) read back whole");
                Check.True(reader.GetBytes(1).AsSpan().SequenceEqual(blob), "a 10 MiB varbinary(max) read back whole");
            }

            (string Collation, string Value)[] collated =
            [
                ("Latin1_General_100_CI_AS_SC_UTF8", Text),
                ("Latin1_General_CI_AS", "Grüße, ¼"),
                ("SQL_Latin1_General_CP437_CI_AS", "Ç½░"),
                ("Japanese_CI_AS", "日本語のテキスト"),
            ];
            string definitions = string.Join(", ", collated.Select((c, i) => $"c{i} varchar(100) COLLATE {c.Collation}"));
            await Execute(connection, $"CREATE TABLE #k ({definitions})", cancellationToken).ConfigureAwait(false);
            DatabaseCommand fill = connection.CreateCommand("INSERT INTO #k VALUES (@p0, @p1, @p2, @p3)");
            foreach ((string _, string value) in collated)
            {
                fill.Parameters.Add(value);
            }

            await fill.ExecuteAsync(cancellationToken).ConfigureAwait(false);
            await using (
                RowReader reader = await connection
                    .CreateCommand("SELECT c0, c1, c2, c3 FROM #k")
                    .ExecuteReaderAsync(cancellationToken)
                    .ConfigureAwait(false)
            )
            {
                Check.True(await reader.ReadAsync(cancellationToken).ConfigureAwait(false), "the collated row returns");
                for (int i = 0; i < collated.Length; i++)
                {
                    Check.Equal(collated[i].Value, reader.GetString(i), $"varchar under {collated[i].Collation}");
                }
            }

            if (server.Version == "2025")
            {
                await Execute(connection, "CREATE TABLE #j (j json); INSERT INTO #j VALUES (N'{\"a\":1}')", cancellationToken)
                    .ConfigureAwait(false);
                await using RowReader reader = await connection
                    .CreateCommand("SELECT j FROM #j")
                    .ExecuteReaderAsync(cancellationToken)
                    .ConfigureAwait(false);
                Check.True(await reader.ReadAsync(cancellationToken).ConfigureAwait(false), "the json row returns");
                Check.Equal("{\"a\":1}", reader.GetString(0), "a json column through GetString");
            }
        }
    }

    // A45: a row of int, xml, sql_variant, geography and text reads the int; every getter on the others names the
    // column and the server type; the connection runs SELECT 1 next.
    public static async Task Sqlserver_values_unsupported_types_skipped(
        DatabaseServer server,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(server);
        await using var source = new SqlServerSource(Unpooled(server));
        DatabaseConnection connection = await source.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using (connection.ConfigureAwait(false))
        {
            await Execute(connection, "CREATE TABLE #u (t text)", cancellationToken).ConfigureAwait(false);
            await Execute(connection, "INSERT INTO #u VALUES ('abc')", cancellationToken).ConfigureAwait(false);
            await using (
                RowReader reader = await connection
                    .CreateCommand(
                        "SELECT CAST(7 AS int) AS n, CAST(N'<a/>' AS xml) AS x, CAST(1 AS sql_variant) AS v, "
                            + "geography::Point(47.65, -122.34, 4326) AS g, t FROM #u"
                    )
                    .ExecuteReaderAsync(cancellationToken)
                    .ConfigureAwait(false)
            )
            {
                Check.True(await reader.ReadAsync(cancellationToken).ConfigureAwait(false), "the unsupported row returns");
                Check.Equal(7, reader.GetInt32(0), "the int beside unsupported types");
                (int Ordinal, string Name, string Type)[] unsupported =
                [
                    (1, "x", "xml"),
                    (2, "v", "sql_variant"),
                    (3, "g", "a CLR type"),
                    (4, "t", "text"),
                ];
                foreach ((int ordinal, string name, string type) in unsupported)
                {
                    foreach ((string getter, Action<RowReader, int> read) in Getters)
                    {
                        Rejected(() => read(reader, ordinal), name, type, $"{getter} on {type}");
                    }
                }

                Check.True(
                    !await reader.ReadAsync(cancellationToken).ConfigureAwait(false),
                    "the unsupported row is the only row"
                );
            }

            await using RowReader next = await connection
                .CreateCommand("SELECT 1")
                .ExecuteReaderAsync(cancellationToken)
                .ConfigureAwait(false);
            Check.True(await next.ReadAsync(cancellationToken).ConfigureAwait(false), "SELECT 1 after the unsupported row");
            Check.Equal(1, next.GetInt32(0), "SELECT 1 after the unsupported row");
        }
    }

    private static readonly (string Getter, Action<RowReader, int> Read)[] Getters =
    [
        ("GetBoolean", (r, i) => r.GetBoolean(i)),
        ("GetInt16", (r, i) => r.GetInt16(i)),
        ("GetInt32", (r, i) => r.GetInt32(i)),
        ("GetInt64", (r, i) => r.GetInt64(i)),
        ("GetSingle", (r, i) => r.GetSingle(i)),
        ("GetDouble", (r, i) => r.GetDouble(i)),
        ("GetDecimal", (r, i) => r.GetDecimal(i)),
        ("GetString", (r, i) => r.GetString(i)),
        ("GetBytes", (r, i) => r.GetBytes(i)),
        ("GetGuid", (r, i) => r.GetGuid(i)),
        ("GetDateOnly", (r, i) => r.GetDateOnly(i)),
        ("GetTimeOnly", (r, i) => r.GetTimeOnly(i)),
        ("GetDateTime", (r, i) => r.GetDateTime(i)),
        ("GetDateTimeOffset", (r, i) => r.GetDateTimeOffset(i)),
        ("GetTimeSpan", (r, i) => r.GetTimeSpan(i)),
    ];

    private static SqlServerSourceOptions Unpooled(DatabaseServer server)
    {
        SqlServerSourceOptions options = SqlServerServers.Options(server);
        options.Pooling = false;
        return options;
    }

    private static async Task Execute(DatabaseConnection connection, string sql, CancellationToken cancellationToken) =>
        await connection.CreateCommand(sql).ExecuteAsync(cancellationToken).ConfigureAwait(false);

    private static void AddValues(ParameterWriter parameters, DateTime stamp)
    {
        parameters.Add(true);
        parameters.Add((short)-12345);
        parameters.Add(-42);
        parameters.Add(1L << 40);
        parameters.Add(1.25f);
        parameters.Add(Math.PI);
        parameters.Add(Money);
        parameters.Add(Text);
        parameters.Add(Bytes);
        parameters.Add(Id);
        parameters.Add(Date);
        parameters.Add(Time);
        parameters.Add(stamp);
        parameters.Add(Offset);
        parameters.Add(Span);
    }

    private static void CheckValues(RowReader reader, string what)
    {
        Check.Equal(true, reader.GetBoolean(0), $"bit through {what}");
        Check.Equal((short)-12345, reader.GetInt16(1), $"smallint through {what}");
        Check.Equal(-42, reader.GetInt32(2), $"int through {what}");
        Check.Equal(1L << 40, reader.GetInt64(3), $"bigint through {what}");
        Check.Equal(1.25f, reader.GetSingle(4), $"real through {what}");
        Check.Equal(Math.PI, reader.GetDouble(5), $"float through {what}");
        Check.Equal(Money, reader.GetDecimal(6), $"decimal through {what}");
        Check.Equal(Text, reader.GetString(7), $"nvarchar through {what}");
        Check.True(reader.GetBytes(8).AsSpan().SequenceEqual(Bytes), $"varbinary through {what}");
        Check.Equal(Id, reader.GetGuid(9), $"uniqueidentifier through {what}");
        Check.Equal(Date, reader.GetDateOnly(10), $"date through {what}");
        Check.Equal(Time, reader.GetTimeOnly(11), $"time through {what}");
        Check.Equal(Stamp, reader.GetDateTime(12), $"datetime2 through {what}");
        DateTimeOffset offset = reader.GetDateTimeOffset(13);
        Check.Equal(Offset, offset, $"datetimeoffset through {what}");
        Check.Equal(Offset.Offset, offset.Offset, $"the datetimeoffset's stored offset through {what}");
        Check.Equal(Span, reader.GetTimeSpan(14), $"time as TimeSpan through {what}");
    }

    private static async Task ReadValuesAsync(DatabaseCommand command, string what, CancellationToken cancellationToken)
    {
        RowReader reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        await using (reader.ConfigureAwait(false))
        {
            Check.True(await reader.ReadAsync(cancellationToken).ConfigureAwait(false), $"{what} returns the values row");
            CheckValues(reader, what);
            Check.True(await reader.ReadAsync(cancellationToken).ConfigureAwait(false), $"{what} returns the NULL row");
            for (int i = 0; i < Kinds.Length; i++)
            {
                Check.True(reader.IsNull(i), $"AddNull({Kinds[i]}) stored NULL, read through {what}");
            }

            Check.True(!await reader.ReadAsync(cancellationToken).ConfigureAwait(false), $"{what} returns two rows");
        }
    }

    // The other types each getter reads (spec §3.6's third column).
    private static async Task ReadWidenedAsync(DatabaseConnection connection, CancellationToken cancellationToken)
    {
        RowReader reader = await connection
            .CreateCommand(
                "SELECT CAST(200 AS tinyint), CAST(2.5 AS real), CAST(12.3456 AS numeric(10, 4)), CAST(922337203685477.5807 AS money), "
                    + "CAST(-214748.3648 AS smallmoney), CAST(N'ab' AS nchar(3)), CAST('cd' AS varchar(5)), CAST('ef' AS char(3)), "
                    + "CAST(0x0102 AS binary(3)), CAST('2026-12-12T13:14:15.997' AS datetime), "
                    + "CAST('2026-12-12T13:14:00' AS smalldatetime), CAST('2026-12-12' AS date), CAST(0x0102030405060708 AS rowversion)"
            )
            .ExecuteReaderAsync(cancellationToken)
            .ConfigureAwait(false);
        await using (reader.ConfigureAwait(false))
        {
            Check.True(await reader.ReadAsync(cancellationToken).ConfigureAwait(false), "the widened row returns");
            Check.Equal((short)200, reader.GetInt16(0), "a tinyint through GetInt16");
            Check.Equal(2.5, reader.GetDouble(1), "a real through GetDouble");
            Check.Equal(12.3456m, reader.GetDecimal(2), "a numeric through GetDecimal");
            Check.Equal(922337203685477.5807m, reader.GetDecimal(3), "a money through GetDecimal");
            Check.Equal(-214748.3648m, reader.GetDecimal(4), "a smallmoney through GetDecimal");
            Check.Equal("ab ", reader.GetString(5), "an nchar through GetString");
            Check.Equal("cd", reader.GetString(6), "a varchar through GetString");
            Check.Equal("ef ", reader.GetString(7), "a char through GetString");
            Check.True(reader.GetBytes(8).AsSpan().SequenceEqual(new byte[] { 1, 2, 0 }), "a binary through GetBytes");
            Check.Equal(new DateTime(2026, 12, 12, 13, 14, 15, 997), reader.GetDateTime(9), "a datetime through GetDateTime");
            Check.Equal(new DateTime(2026, 12, 12, 13, 14, 0), reader.GetDateTime(10), "a smalldatetime through GetDateTime");
            Check.Equal(new DateTime(2026, 12, 12), reader.GetDateTime(11), "a date through GetDateTime");
            Check.True(
                reader.GetBytes(12).AsSpan().SequenceEqual(new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 }),
                "a rowversion through GetBytes"
            );
        }
    }

    // A declaration of up to 29 digits holds every System.Decimal: the largest, the smallest and the finest echo unchanged.
    private static async Task ReadDecimalLimitsAsync(DatabaseConnection connection, CancellationToken cancellationToken)
    {
        decimal fine = 0.0000000000000000000000000001m;
        DatabaseCommand echo = connection.CreateCommand("SELECT @p0, @p1, @p2");
        echo.Parameters.Add(decimal.MaxValue);
        echo.Parameters.Add(decimal.MinValue);
        echo.Parameters.Add(fine);
        RowReader reader = await echo.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        await using (reader.ConfigureAwait(false))
        {
            Check.True(await reader.ReadAsync(cancellationToken).ConfigureAwait(false), "the decimal limits return");
            Check.Equal(decimal.MaxValue, reader.GetDecimal(0), "decimal.MaxValue echoed");
            Check.Equal(decimal.MinValue, reader.GetDecimal(1), "decimal.MinValue echoed");
            Check.Equal(fine, reader.GetDecimal(2), "a scale-28 decimal echoed");
        }
    }

    private static void Rejected(Action read, string column, string type, string what)
    {
        try
        {
            read();
        }
        catch (InvalidCastException e)
        {
            Check.True(e.Message.Contains(column, StringComparison.Ordinal), $"{what}: the message names column {column}");
            Check.True(e.Message.Contains(type, StringComparison.Ordinal), $"{what}: the message names the type {type}");
            return;
        }

        throw new BehaviourFailedException($"{what}: expected InvalidCastException, nothing thrown");
    }

    private static void FillText(Span<char> chars)
    {
        const string Pattern = "Grüße, 世界 0123456789 ";
        for (int i = 0; i < chars.Length; i++)
        {
            chars[i] = Pattern[i % Pattern.Length];
        }
    }
}
#endif
