using System.Buffers.Binary;
using System.Text;
using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.SqlServer;
using Darkraise.Data.Drivers.SqlServer.Types;
using Xunit;

namespace Darkraise.Tests.Data.Drivers.SqlServer;

public sealed class CodecTests
{
    // SQL_Latin1_General_CP437_CI_AS: LCID 1033, sort id 32.
    private static readonly byte[] Cp437Collation = [0x09, 0x04, 0xD0, 0x00, 0x20];

    // SQL_Latin1_General_CP1250_CI_AS: LCID 1033, sort id 82.
    private static readonly byte[] Cp1250Collation = [0x09, 0x04, 0xD0, 0x00, 0x52];

    // Japanese_CI_AS: LCID 1041, sort id 0.
    private static readonly byte[] JapaneseCollation = [0x11, 0x04, 0xD0, 0x00, 0x00];

    // Latin1_General_100_CI_AS_SC_UTF8: LCID 1033 with the UTF-8 flag (bit 26).
    private static readonly byte[] Utf8Collation = [0x09, 0x04, 0xD0, 0x04, 0x00];

    // LCID 1 names no code page.
    private static readonly byte[] UnknownCollation = [0x01, 0x00, 0xD0, 0x00, 0x00];

    [Fact]
    public async Task Decimal_reads()
    {
        await ReadRowAsync(
            [
                new ColumnSpec("wide", TdsTokenBuilder.Types.DecimalN, 17, 38, 30),
                new ColumnSpec("too_fine", TdsTokenBuilder.Types.DecimalN, 17, 38, 30),
                new ColumnSpec("too_big", TdsTokenBuilder.Types.DecimalN, 17, 38, 0),
                new ColumnSpec("negative", TdsTokenBuilder.Types.NumericN, 5, 9, 2),
            ],
            [
                DecimalData(15 * Pow10(29), positive: true),
                DecimalData(15 * Pow10(29) + 1, positive: true),
                DecimalData(Pow10(29), positive: true),
                DecimalData(12345, positive: false, length: 5),
            ],
            reader =>
            {
                Assert.Equal(1.5m, reader.GetDecimal(0));
                Assert.Contains("too_fine", Assert.Throws<InvalidCastException>(() => reader.GetDecimal(1)).Message);
                Assert.Contains("too_big", Assert.Throws<InvalidCastException>(() => reader.GetDecimal(2)).Message);
                Assert.Equal(-123.45m, reader.GetDecimal(3));
            }
        );
    }

    // Rounded half to even, once, from the exact value; a value too large for decimal still refuses.
    [Fact]
    public async Task Decimal_reads_rounded()
    {
        UInt128 tie = 2 * Pow10(29) + 50; // 0.2000…050 at scale 30: exactly half of the last digit kept
        await ReadRowAsync(
            [
                new ColumnSpec("fine", TdsTokenBuilder.Types.DecimalN, 17, 38, 30),
                new ColumnSpec("tie_to_even", TdsTokenBuilder.Types.DecimalN, 17, 38, 30),
                new ColumnSpec("above_the_tie", TdsTokenBuilder.Types.DecimalN, 17, 38, 30),
                new ColumnSpec("long", TdsTokenBuilder.Types.DecimalN, 17, 38, 18),
                new ColumnSpec("negative", TdsTokenBuilder.Types.DecimalN, 17, 38, 37),
                new ColumnSpec("too_big", TdsTokenBuilder.Types.DecimalN, 17, 38, 0),
            ],
            [
                DecimalData(15 * Pow10(29) + 49, positive: true),
                DecimalData(tie, positive: true),
                DecimalData(tie + 1, positive: true),
                DecimalData(12345 * Pow10(33) + 987654321, positive: true),
                DecimalData(2 * Pow10(37) / 3, positive: false),
                DecimalData(Pow10(29), positive: true),
            ],
            reader =>
            {
                Assert.Equal(1.5m, reader.GetDecimal(0));
                Assert.Equal(0.2m, reader.GetDecimal(1));
                Assert.Equal(0.2000000000000000000000000001m, reader.GetDecimal(2));
                Assert.Equal(12345000000000000000.000000001m, reader.GetDecimal(3));
                Assert.Equal(-0.6666666666666666666666666667m, reader.GetDecimal(4));
                Assert.Contains("too_big", Assert.Throws<InvalidCastException>(() => reader.GetDecimal(5)).Message);
            },
            connection => connection.RoundsDecimals = true
        );
    }

    [Fact]
    public async Task Datetime2_reads_as_the_connections_kind()
    {
        // datetime2(0): three bytes of seconds since midnight, then three of days since 0001-01-01.
        byte[] datetime2 = [1, 0, 0, 1, 0, 0];
        byte[] datetime = [1, 0, 0, 0, 0, 0, 0, 0];
        foreach (DateTimeKind kind in (DateTimeKind[])[DateTimeKind.Unspecified, DateTimeKind.Utc])
        {
            await ReadRowAsync(
                [
                    new ColumnSpec("d2", TdsTokenBuilder.Types.DateTime2N, Scale: 0),
                    new ColumnSpec("d", TdsTokenBuilder.Types.DateTimN, 8),
                ],
                [datetime2, datetime],
                reader =>
                {
                    Assert.Equal(new DateTime(1, 1, 2, 0, 0, 1), reader.GetDateTime(0));
                    Assert.Equal(kind, reader.GetDateTime(0).Kind);
                    Assert.Equal(new DateTime(1900, 1, 2), reader.GetDateTime(1));
                    Assert.Equal(DateTimeKind.Unspecified, reader.GetDateTime(1).Kind);
                },
                connection => connection.DateTimeReadKind = kind
            );
        }
    }

    [Fact]
    public async Task Collation_code_pages()
    {
        string[] before = Encoding.GetEncodings().Select(e => e.Name).ToArray();
        await ReadRowAsync(
            [
                Varchar("cp437", Cp437Collation),
                Varchar("cp1250", Cp1250Collation),
                Varchar("japanese", JapaneseCollation),
                Varchar("utf8", Utf8Collation),
                Varchar("unknown", UnknownCollation),
                Varchar("invalid", JapaneseCollation),
            ],
            [
                new byte[] { 0x80, 0x41 },
                new byte[] { 0x8A },
                new byte[] { 0x82, 0xA0 },
                Encoding.UTF8.GetBytes("é€"),
                new byte[] { 0x41 },
                new byte[] { 0x81, 0x20 },
            ],
            reader =>
            {
                Assert.Equal("ÇA", reader.GetString(0));
                Assert.Equal("Š", reader.GetString(1));
                Assert.Equal("あ", reader.GetString(2));
                Assert.Equal("é€", reader.GetString(3));
                string unknown = Assert.Throws<InvalidCastException>(() => reader.GetString(4)).Message;
                Assert.Contains("unknown", unknown);
                Assert.Contains("LCID 1, sort id 0", unknown);
                string invalid = Assert.Throws<InvalidCastException>(() => reader.GetString(5)).Message;
                Assert.Contains("invalid", invalid);
                Assert.Contains("LCID 1041, sort id 0", invalid);
            }
        );
        Assert.Equal(before, Encoding.GetEncodings().Select(e => e.Name).ToArray());
    }

    // A datetime's day count is checked before it is multiplied: 20,656,804 and -18,391,935 days wrap to ticks inside
    // DateTime's range, and the first and last days DateTime holds still read.
    [Theory]
    [InlineData(20_656_804, false)]
    [InlineData(-18_391_935, false)]
    [InlineData(int.MaxValue, false)]
    [InlineData(int.MinValue, false)]
    [InlineData(2_958_463, true)]
    [InlineData(-693_595, true)]
    public void A_datetime_day_count_is_checked_before_it_wraps(int days, bool reads)
    {
        byte[] data = new byte[8];
        BinaryPrimitives.WriteInt32LittleEndian(data, days);
        Assert.Equal(reads, Codecs.TryReadLegacyDateTime(data, out DateTime value));
        if (reads)
        {
            Assert.Equal(new DateTime(1900, 1, 1).AddDays(days), value);
        }
    }

    [Fact]
    public async Task Parameter_checks()
    {
        await using SqlServerScriptedServer server = await SqlServerScriptedServer.StartAsync(
            async (session, cancellation) => await session.AcceptLoginAsync(cancellationToken: cancellation)
        );
        var writes = new List<ReadOnlyMemory<byte>>();
        SqlServerSourceOptions options = Options(server.Port);
        options.WriteObserver = bytes => writes.Add(bytes.ToArray());
        await using (DatabaseConnection connection = await OpenAsync(options))
        {
            writes.Clear();
            ParameterWriter parameters = connection.CreateCommand("SELECT @p0").Parameters;

            string local = Assert
                .Throws<ArgumentException>(() => parameters.Add(new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Local)))
                .Message;
            Assert.Contains("Local", local);
            Assert.Throws<ArgumentException>(() => parameters.Add(TimeSpan.FromDays(1)));
            Assert.Throws<ArgumentException>(() => parameters.Add(TimeSpan.FromTicks(-1)));
            parameters.Add(TimeSpan.FromDays(1) - TimeSpan.FromTicks(1));
            string array = Assert.Throws<NotSupportedException>(() => parameters.AddArray<int>([1, 2])).Message;
            Assert.Contains("table-valued", array);
            Assert.Empty(writes);
        }

        await server.WhenScriptsCompleteAsync();
    }

    private static ColumnSpec Varchar(string name, byte[] collation) =>
        new(name, TdsTokenBuilder.Types.BigVarChar, 100, Collation: collation);

    private static UInt128 Pow10(int exponent)
    {
        UInt128 value = 1;
        for (int i = 0; i < exponent; i++)
        {
            value *= 10;
        }

        return value;
    }

    // A decimal's data bytes: the sign byte, then the magnitude in length - 1 little-endian bytes.
    private static byte[] DecimalData(UInt128 magnitude, bool positive, int length = 17)
    {
        var data = new byte[17];
        data[0] = positive ? (byte)1 : (byte)0;
        BinaryPrimitives.WriteUInt64LittleEndian(data.AsSpan(1), (ulong)magnitude);
        BinaryPrimitives.WriteUInt64LittleEndian(data.AsSpan(9), (ulong)(magnitude >> 64));
        return data[..length];
    }

    // Reads one scripted row of the columns and hands the reader, on that row, to the check.
    private static async Task ReadRowAsync(
        ColumnSpec[] columns,
        object?[] values,
        Action<RowReader> check,
        Action<SqlServerConnection>? prepare = null
    )
    {
        await using SqlServerScriptedServer server = await SqlServerScriptedServer.StartAsync(
            async (session, cancellation) =>
            {
                await session.AcceptLoginAsync(cancellationToken: cancellation);
                await session.ReadMessageAsync(cancellation);
                await session.SendAsync(
                    new TdsTokenBuilder().ColMetadata(columns).Row(values).Done(0x0010, 1, 0xC1),
                    cancellation
                );
            }
        );
        await using (DatabaseConnection connection = await OpenAsync(Options(server.Port)))
        {
            prepare?.Invoke(SqlServerConnection.Of(connection)!);
            await using RowReader reader = await connection
                .CreateCommand("SELECT 1")
                .ExecuteReaderAsync(TestContext.Current.CancellationToken);
            Assert.True(await reader.ReadAsync(TestContext.Current.CancellationToken));
            check(reader);
            Assert.False(await reader.ReadAsync(TestContext.Current.CancellationToken));
        }

        await server.WhenScriptsCompleteAsync();
    }

    private static SqlServerSourceOptions Options(int port) =>
        new()
        {
            DataSource = $"127.0.0.1,{port}",
            UserId = "user",
            Password = "password",
            InitialCatalog = "darkraise",
            RootCertificate = SqlServerScriptedServer.RootPath,
            ConnectTimeout = TimeSpan.FromSeconds(10),
            Pooling = false,
        };

    private static async Task<DatabaseConnection> OpenAsync(SqlServerSourceOptions options)
    {
        await using var source = new SqlServerSource(options);
        return await source.OpenConnectionAsync(TestContext.Current.CancellationToken);
    }
}
