using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.SqlServer;
using Darkraise.Data.Drivers.SqlServer.Protocol;
using Xunit;
using static Darkraise.Tests.Data.Drivers.SqlServer.TdsWrites;

namespace Darkraise.Tests.Data.Drivers.SqlServer;

public sealed class CommandTests
{
    private const ushort More = 0x0001;
    private const ushort Count = 0x0010;
    private const ushort SelectCommand = 0xC1;
    private const ushort InsertCommand = 0xC3;
    private const ushort UpdateCommand = 0xC5;
    private const byte DoneProc = 0xFE;
    private const byte DoneInProc = 0xFF;

    // A RETURNVALUE token: ordinal 0, no name, status 1, user type 0, flags 0, INTN(4) holding 7.
    private static readonly byte[] ReturnValue = [0xAC, 0, 0, 0, 0x01, 0, 0, 0, 0, 0, 0, 0x26, 4, 4, 7, 0, 0, 0];

    [Fact]
    public async Task Request_shapes()
    {
        await using SqlServerScriptedServer server = await SqlServerScriptedServer.StartAsync(
            async (session, cancellation) =>
            {
                await session.AcceptLoginAsync(cancellationToken: cancellation);
                await session.ReadMessageAsync(cancellation);
                await session.SendAsync(new TdsTokenBuilder().ReturnStatus(0).Done(0, 0, kind: DoneProc), cancellation);
                await session.ReadMessageAsync(cancellation);
                await session.SendAsync(new TdsTokenBuilder().Done(0, 0), cancellation);
            }
        );
        var writes = new List<ReadOnlyMemory<byte>>();
        SqlServerSourceOptions options = Options(server.Port);
        options.WriteObserver = bytes => writes.Add(bytes.ToArray());
        await using (DatabaseConnection connection = await OpenAsync(options))
        {
            writes.Clear();
            DatabaseCommand command = connection.CreateCommand("SELECT @p0, @p1");
            command.Parameters.Add(7);
            command.Parameters.Add("x");
            Assert.Equal(0, await command.ExecuteAsync(TestContext.Current.CancellationToken));
            Assert.Equal(0, await connection.CreateCommand("SELECT 1").ExecuteAsync(TestContext.Current.CancellationToken));
        }

        await server.WhenScriptsCompleteAsync();
        IReadOnlyList<WrittenMessage> messages = Messages(writes);
        Assert.Equal(2, messages.Count);

        Assert.Equal(PacketType.Rpc, messages[0].Type);
        ReadOnlySpan<byte> rpc = messages[0].Payload.Span;
        int position = AllHeaders(rpc);
        Assert.Equal<byte>([0xFF, 0xFF, 0x0A, 0x00, 0x00, 0x00], rpc.Slice(position, 6).ToArray());
        position += 6;
        Assert.Equal(("", "SELECT @p0, @p1"), NVarCharParameter(rpc, ref position));
        Assert.Equal(("", "@p0 int,@p1 nvarchar(4000)"), NVarCharParameter(rpc, ref position));
        Assert.Equal("@p0", ParameterName(rpc, ref position));
        Assert.Equal<byte>([0x26, 4, 4, 7, 0, 0, 0], rpc.Slice(position, 7).ToArray());
        position += 7;
        Assert.Equal(("@p1", "x"), NVarCharParameter(rpc, ref position));
        Assert.Equal(rpc.Length, position);

        Assert.Equal(PacketType.SqlBatch, messages[1].Type);
        ReadOnlySpan<byte> batch = messages[1].Payload.Span;
        int text = AllHeaders(batch);
        Assert.Equal("SELECT 1", Encoding.Unicode.GetString(batch[text..]));
    }

    // The fewest of 9, 19 and 29 digits that hold the value and its scale.
    [Theory]
    [InlineData("0", "decimal(9,0)", 5)]
    [InlineData("1.005", "decimal(9,3)", 5)]
    [InlineData("-999999999", "decimal(9,0)", 5)]
    [InlineData("1000000000", "decimal(19,0)", 9)]
    [InlineData("0.0000000001", "decimal(19,10)", 9)]
    [InlineData("9999999999999999999", "decimal(19,0)", 9)]
    [InlineData("10000000000000000000", "decimal(29,0)", 17)]
    [InlineData("0.00000000000000000001", "decimal(29,20)", 17)]
    [InlineData("79228162514264337593543950335", "decimal(29,0)", 17)]
    public void Decimal_declarations(string text, string declaration, byte length)
    {
        decimal value = decimal.Parse(text, CultureInfo.InvariantCulture);
        var parameters = new SqlServerParameterWriter();
        parameters.Add(value);
        var writes = new MemoryStream();
        using var writer = new TdsPacketWriter(8000);
        RequestWriter.WriteRpc(writer, 0, new Collation(0x00D00409, 0x34), "SELECT @p0", parameters);

        ReadOnlySpan<byte> rpc = writer.Complete().Span;

        int named = rpc.IndexOf(Encoding.Unicode.GetBytes("@p0 " + declaration));
        Assert.True(named > 0, declaration);
        // The value ends the request: a length byte, a sign byte and the magnitude, little-endian.
        ReadOnlySpan<byte> data = rpc[^(length + 1)..];
        Assert.Equal(length, data[0]);
        Assert.Equal(value < 0 ? 0 : 1, data[1]);
        Span<byte> magnitude = stackalloc byte[16];
        data[2..].CopyTo(magnitude);
        var digits = new UInt128(
            BinaryPrimitives.ReadUInt64LittleEndian(magnitude[8..]),
            BinaryPrimitives.ReadUInt64LittleEndian(magnitude)
        );
        Assert.Equal(
            text.Replace(".", "", StringComparison.Ordinal).TrimStart('-').TrimStart('0'),
            digits == 0 ? "" : digits.ToString(CultureInfo.InvariantCulture)
        );
    }

    [Fact]
    public void Declaration_allocates_nothing()
    {
        var parameters = new SqlServerParameterWriter();
        parameters.Add(42);
        parameters.Add("value");
        var collation = new Collation(0x00D00409, 0x34);
        using var writer = new TdsPacketWriter(8000);
        RequestWriter.WriteRpc(writer, 0, collation, "SELECT @p0, @p1", parameters);
        writer.Complete();

        long before = GC.GetAllocatedBytesForCurrentThread();
        RequestWriter.WriteRpc(writer, 0, collation, "SELECT @p0, @p1", parameters);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.Equal(0, allocated);
    }

    [Fact]
    public async Task Last_insert_id_is_zero()
    {
        await using SqlServerScriptedServer server = await SqlServerScriptedServer.StartAsync(
            async (session, cancellation) =>
            {
                await session.AcceptLoginAsync(cancellationToken: cancellation);
                await session.ReadMessageAsync(cancellation);
                await session.SendAsync(new TdsTokenBuilder().Done(Count, 1, InsertCommand), cancellation);
            }
        );
        await using (DatabaseConnection connection = await OpenAsync(Options(server.Port)))
        {
            await using RowReader reader = await connection
                .CreateCommand("INSERT INTO t VALUES (1)")
                .ExecuteReaderAsync(TestContext.Current.CancellationToken);
            Assert.False(await reader.ReadAsync(TestContext.Current.CancellationToken));
            Assert.False(await reader.NextResultAsync(TestContext.Current.CancellationToken));
            Assert.Equal(1, reader.RecordsAffected);
            Assert.Equal(0, reader.LastInsertId);
        }

        await server.WhenScriptsCompleteAsync();
    }

    [Fact]
    public async Task Row_before_column_metadata_fails()
    {
        await using SqlServerScriptedServer server = await SqlServerScriptedServer.StartAsync(
            async (session, cancellation) =>
            {
                await session.AcceptLoginAsync(cancellationToken: cancellation);
                await session.ReadMessageAsync(cancellation);
                // The token reader keeps the last metadata it read, the login's session check of one int column, so
                // the stray ROW is shaped to it: the token reads whole and the row reader's own check refuses it.
                await session.SendAsync(new TdsTokenBuilder().Raw(0xD1, 4, 1, 0, 0, 0).Done(0, 0), cancellation);
            }
        );
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        await using (DatabaseConnection connection = await OpenAsync(Options(server.Port)))
        {
            DatabaseProtocolException failure = await Assert.ThrowsAsync<DatabaseProtocolException>(async () =>
            {
                await using RowReader reader = await connection
                    .CreateCommand("SELECT a FROM t")
                    .ExecuteReaderAsync(cancellationToken);
                await reader.ReadAsync(cancellationToken);
            });
            Assert.Contains("before the column metadata", failure.Message, StringComparison.Ordinal);
        }

        await server.WhenScriptsCompleteAsync();
    }

    [Fact]
    public async Task Result_rule()
    {
        await using SqlServerScriptedServer server = await SqlServerScriptedServer.StartAsync(
            async (session, cancellation) =>
            {
                await session.AcceptLoginAsync(cancellationToken: cancellation);
                await session.ReadMessageAsync(cancellation);
                await session.SendAsync(
                    new TdsTokenBuilder()
                        .Done((ushort)(More | Count), 3, UpdateCommand, DoneInProc)
                        .ColMetadata(new ColumnSpec("a", TdsTokenBuilder.Types.IntN, 4))
                        .Row(1)
                        .Row(2)
                        .Done((ushort)(More | Count), 2, SelectCommand, DoneInProc)
                        .ColMetadata(new ColumnSpec("b", TdsTokenBuilder.Types.NVarChar, 200))
                        .Row("x")
                        .ReturnStatus(0)
                        .Raw(ReturnValue)
                        .Done(0, 0, kind: DoneProc),
                    cancellation
                );
                await session.ReadMessageAsync(cancellation);
                await session.SendAsync(
                    new TdsTokenBuilder()
                        .Done((ushort)(More | Count), 2, UpdateCommand, DoneInProc)
                        .ReturnStatus(0)
                        .Done(0, 0, kind: DoneProc),
                    cancellation
                );
                await session.ReadMessageAsync(cancellation);
                await session.SendAsync(new TdsTokenBuilder().Done(0, 0), cancellation);
                await session.ReadMessageAsync(cancellation);
                await session.SendAsync(new TdsTokenBuilder().Done(0, 0), cancellation);
            }
        );
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        await using (DatabaseConnection connection = await OpenAsync(Options(server.Port)))
        {
            DatabaseCommand two = connection.CreateCommand("UPDATE t SET v = v; SELECT a FROM t; SELECT b FROM u");
            two.Parameters.Add(1);
            await using (RowReader reader = await two.ExecuteReaderAsync(cancellationToken))
            {
                Assert.Equal(1, reader.FieldCount);
                Assert.Equal("a", reader.GetFieldName(0));
                Assert.True(await reader.ReadAsync(cancellationToken));
                Assert.Equal(1, reader.GetInt32(0));
                Assert.True(await reader.ReadAsync(cancellationToken));
                Assert.Equal(2, reader.GetInt32(0));
                Assert.False(await reader.ReadAsync(cancellationToken));
                Assert.Equal(3, reader.RecordsAffected);
                Assert.Equal("a", reader.GetFieldName(0));

                Assert.True(await reader.NextResultAsync(cancellationToken));
                Assert.Equal("b", reader.GetFieldName(0));
                Assert.True(await reader.ReadAsync(cancellationToken));
                Assert.Equal("x", reader.GetString(0));
                Assert.False(await reader.ReadAsync(cancellationToken));
                Assert.Equal(-1, reader.RecordsAffected);
                Assert.False(await reader.NextResultAsync(cancellationToken));
            }

            DatabaseCommand update = connection.CreateCommand("UPDATE t SET v = @p0");
            update.Parameters.Add(1);
            await using (RowReader reader = await update.ExecuteReaderAsync(cancellationToken))
            {
                Assert.Equal(0, reader.FieldCount);
                Assert.False(await reader.ReadAsync(cancellationToken));
                Assert.Equal(2, reader.RecordsAffected);
                Assert.False(await reader.NextResultAsync(cancellationToken));
            }

            await using (
                RowReader reader = await connection.CreateCommand("SET XACT_ABORT ON").ExecuteReaderAsync(cancellationToken)
            )
            {
                Assert.False(await reader.ReadAsync(cancellationToken));
                Assert.Equal(-1, reader.RecordsAffected);
            }

            Assert.Equal(0, await connection.CreateCommand("SET XACT_ABORT ON").ExecuteAsync(cancellationToken));
        }

        await server.WhenScriptsCompleteAsync();
    }

    [Fact]
    public async Task Parameter_limit()
    {
        await using SqlServerScriptedServer server = await SqlServerScriptedServer.StartAsync(
            async (session, cancellation) =>
            {
                await session.AcceptLoginAsync(cancellationToken: cancellation);
                await session.ReadMessageAsync(cancellation);
                await session.SendAsync(new TdsTokenBuilder().ReturnStatus(0).Done(0, 0, kind: DoneProc), cancellation);
            }
        );
        var writes = new List<ReadOnlyMemory<byte>>();
        SqlServerSourceOptions options = Options(server.Port);
        options.WriteObserver = bytes => writes.Add(bytes.ToArray());
        await using (DatabaseConnection connection = await OpenAsync(options))
        {
            writes.Clear();
            DatabaseCommand tooMany = connection.CreateCommand("SELECT 1");
            for (int i = 0; i < 2_099; i++)
            {
                tooMany.Parameters.Add(i);
            }

            ArgumentException refused = await Assert.ThrowsAsync<ArgumentException>(async () =>
                await tooMany.ExecuteAsync(TestContext.Current.CancellationToken)
            );
            Assert.Contains("2,098", refused.Message, StringComparison.Ordinal);
            Assert.Empty(writes);

            DatabaseCommand most = connection.CreateCommand("SELECT 1");
            for (int i = 0; i < 2_098; i++)
            {
                most.Parameters.Add(i);
            }

            Assert.Equal(0, await most.ExecuteAsync(TestContext.Current.CancellationToken));
            Assert.Equal(PacketType.Rpc, Assert.Single(Messages(writes)).Type);
        }

        await server.WhenScriptsCompleteAsync();
    }

    // ALL_HEADERS with the transaction descriptor header alone: descriptor 0, one outstanding request.
    private static int AllHeaders(ReadOnlySpan<byte> payload)
    {
        Assert.Equal(22, BinaryPrimitives.ReadInt32LittleEndian(payload));
        Assert.Equal(18, BinaryPrimitives.ReadInt32LittleEndian(payload[4..]));
        Assert.Equal(2, BinaryPrimitives.ReadUInt16LittleEndian(payload[8..]));
        Assert.Equal(0, BinaryPrimitives.ReadInt64LittleEndian(payload[10..]));
        Assert.Equal(1, BinaryPrimitives.ReadInt32LittleEndian(payload[18..]));
        return 22;
    }

    private static string ParameterName(ReadOnlySpan<byte> payload, ref int position)
    {
        int characters = payload[position];
        string name = Encoding.Unicode.GetString(payload.Slice(position + 1, 2 * characters));
        position += 1 + 2 * characters;
        Assert.Equal(0, payload[position]);
        position++;
        return name;
    }

    // A parameter declared nvarchar(4000): name, status, NVARCHAR with a byte length of 8000 and a collation, the value.
    private static (string Name, string Value) NVarCharParameter(ReadOnlySpan<byte> payload, ref int position)
    {
        string name = ParameterName(payload, ref position);
        Assert.Equal(0xE7, payload[position]);
        Assert.Equal(8000, BinaryPrimitives.ReadUInt16LittleEndian(payload[(position + 1)..]));
        position += 3 + 5;
        int length = BinaryPrimitives.ReadUInt16LittleEndian(payload[position..]);
        string value = Encoding.Unicode.GetString(payload.Slice(position + 2, length));
        position += 2 + length;
        return (name, value);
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
