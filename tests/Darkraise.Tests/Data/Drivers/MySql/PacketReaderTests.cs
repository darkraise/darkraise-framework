using System.Text;
using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.MySql.Protocol;
using static Darkraise.Tests.Data.Drivers.MySql.MySqlScriptedStream;

namespace Darkraise.Tests.Data.Drivers.MySql;

public sealed class PacketReaderTests
{
    private const int MaxPayload = 0xFFFFFF;

    [Fact]
    public async Task Reassembles_continued_packets()
    {
        byte[] payload = new byte[MaxPayload + 10];
        new Random(5).NextBytes(payload);
        byte[] stream = Join(
            Header(MaxPayload, 0),
            payload.AsSpan(0, MaxPayload).ToArray(),
            Header(10, 1),
            payload.AsSpan(MaxPayload).ToArray()
        );
        using var reader = new PacketReader(new MySqlScriptedStream(stream), new DatabaseLimits());

        ReadOnlyMemory<byte> read = await reader.ReadAsync(PacketKind.Row, CancellationToken.None);

        Assert.Equal(16_777_225, read.Length);
        Assert.True(read.Span.SequenceEqual(payload));
        Assert.Equal(2, reader.SequenceId);
    }

    [Fact]
    public async Task Wrong_sequence_id_breaks()
    {
        byte[] stream = Join(Packet(0, [0x00, 0x00, 0x00, 0x02, 0x00, 0x00, 0x00]), Packet(2, [0x01]));
        using var reader = new PacketReader(OneByteReads(stream), new DatabaseLimits());

        await reader.ReadAsync(PacketKind.Ok, CancellationToken.None);
        DatabaseProtocolException failure = await Assert.ThrowsAsync<DatabaseProtocolException>(async () =>
            await reader.ReadAsync(PacketKind.ResultSetHeader, CancellationToken.None)
        );

        Assert.Contains("sequence id 2", failure.Message, StringComparison.Ordinal);
        Assert.Contains("sequence id 1 was expected", failure.Message, StringComparison.Ordinal);
    }

    public static TheoryData<string> Caps => new() { "MaxMessageBytes", "MaxFieldBytes", "MaxColumns", "MaxRowBytes" };

    [Theory]
    [MemberData(nameof(Caps))]
    public async Task Limits_are_checked_before_allocation(string property)
    {
        // Byte caps sit above the reader's initial buffer, so honouring a declared size would need a larger request.
        const int byteCap = 100_000;
        const int columnCap = 1_000;
        (DatabaseLimits limits, int cap, byte[] stream, PacketKind kind) = property switch
        {
            "MaxMessageBytes" => (
                new DatabaseLimits { MaxMessageBytes = byteCap },
                byteCap,
                Header(byteCap + 1, 0),
                PacketKind.ResultSetHeader
            ),
            "MaxRowBytes" => (new DatabaseLimits { MaxRowBytes = byteCap }, byteCap, Header(byteCap + 1, 0), PacketKind.Row),
            "MaxFieldBytes" => (
                new DatabaseLimits { MaxFieldBytes = byteCap },
                byteCap,
                Packet(0, LengthEncoded(byteCap + 1), [1, 2, 3]),
                PacketKind.Row
            ),
            _ => (
                new DatabaseLimits { MaxColumns = columnCap },
                columnCap,
                Packet(0, LengthEncoded(columnCap + 1)),
                PacketKind.ResultSetHeader
            ),
        };
        using var reader = new PacketReader(new MySqlScriptedStream(stream), limits);
        var requested = new List<long>();
        DatabaseBuffers.RequestedForTests = requested.Add;
        try
        {
            DatabaseProtocolException failure = await Assert.ThrowsAsync<DatabaseProtocolException>(async () =>
            {
                ReadOnlyMemory<byte> payload = await reader.ReadAsync(kind, CancellationToken.None);
                if (property == "MaxFieldBytes")
                {
                    int position = 0;
                    PacketReader.ReadField(payload.Span, ref position, limits, kind, out _, out _);
                }
                else if (property == "MaxColumns")
                {
                    PacketReader.ReadResultSetHeader(payload.Span, limits, out _);
                }
            });

            Assert.Contains($"{property} is {cap};", failure.Message, StringComparison.Ordinal);
            Assert.Contains($"declared {cap + 1} ", failure.Message, StringComparison.Ordinal);
            Assert.DoesNotContain(requested, length => length >= cap + 1);
        }
        finally
        {
            DatabaseBuffers.RequestedForTests = null;
        }
    }

    [Fact]
    public async Task Continued_packets_are_checked_against_their_total()
    {
        const int cap = 20_000_000;
        byte[] stream = Join(Header(MaxPayload, 0), new byte[MaxPayload], Header(5_000_000, 1));
        using var reader = new PacketReader(new MySqlScriptedStream(stream), new DatabaseLimits { MaxMessageBytes = cap });
        var requested = new List<long>();
        DatabaseBuffers.RequestedForTests = requested.Add;
        try
        {
            DatabaseProtocolException failure = await Assert.ThrowsAsync<DatabaseProtocolException>(async () =>
                await reader.ReadAsync(PacketKind.ResultSetHeader, CancellationToken.None)
            );

            Assert.Contains($"MaxMessageBytes is {cap};", failure.Message, StringComparison.Ordinal);
            Assert.Contains($"declared {MaxPayload + 5_000_000} ", failure.Message, StringComparison.Ordinal);
            Assert.DoesNotContain(requested, length => length > cap);
        }
        finally
        {
            DatabaseBuffers.RequestedForTests = null;
        }
    }

    [Fact]
    public async Task Parses_ok_err_eof_and_session_state()
    {
        byte[] stateChange = [SessionTrack.StateChange, .. LengthEncoded((ulong)"1".Length + 1), .. LengthEncoded("1")];
        byte[] schema = [SessionTrack.Schema, .. LengthEncoded((ulong)"other".Length + 1), .. LengthEncoded("other")];
        byte[] stream = Join(
            // The protocol documentation's OK example: 07 00 00 02 00 00 00 02 00 00 00.
            [0x07, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x02, 0x00, 0x00, 0x00],
            Packet(
                1,
                [0x00, 0x03, 0x07],
                UInt16(ServerStatus.InTransaction | ServerStatus.SessionStateChanged),
                UInt16(2),
                LengthEncoded(""),
                LengthEncoded((ulong)(stateChange.Length + schema.Length)),
                stateChange,
                schema
            ),
            // The protocol documentation's ERR example: ff 48 04 23 48 59 30 30 30 "No tables used".
            Packet(2, [0xFF, 0x48, 0x04], Encoding.ASCII.GetBytes("#HY000No tables used")),
            Packet(3, [0xFF], UInt16(1062), Encoding.ASCII.GetBytes("#23000Duplicate entry")),
            Packet(4, [0xFF], UInt16(1040), Encoding.ASCII.GetBytes("Too many connections")),
            Packet(5, [0xFE, 0x00, 0x00], UInt16(ServerStatus.Autocommit), UInt16(0)),
            Packet(6, [0xFB], Encoding.ASCII.GetBytes("/etc/passwd"))
        );
        using var reader = new PacketReader(OneByteReads(stream), new DatabaseLimits());

        OkPacket documented = OkPacket.Parse((await reader.ReadAsync(PacketKind.Ok, CancellationToken.None)).Span);
        Assert.Equal(
            (0UL, 0UL, ServerStatus.Autocommit, (ushort)0),
            (documented.AffectedRows, documented.LastInsertId, documented.StatusFlags, documented.Warnings)
        );
        Assert.Empty(documented.SessionState);

        ReadOnlyMemory<byte> tracked = await reader.ReadAsync(PacketKind.ResultSetHeader, CancellationToken.None);
        Assert.Equal(ResultSetHeader.Ok, PacketReader.ReadResultSetHeader(tracked.Span, new DatabaseLimits(), out _));
        OkPacket ok = OkPacket.Parse(tracked.Span);
        Assert.Equal(3UL, ok.AffectedRows);
        Assert.Equal(7UL, ok.LastInsertId);
        Assert.Equal(ServerStatus.InTransaction | ServerStatus.SessionStateChanged, ok.StatusFlags);
        Assert.Equal(2, ok.Warnings);
        Assert.Equal([SessionTrack.StateChange, SessionTrack.Schema], ok.SessionState.Select(e => e.Type));
        Assert.Equal(["1", "other"], ok.SessionState.Select(e => e.ReadString()));

        ErrPacket noTables = ErrPacket.Parse((await reader.ReadAsync(PacketKind.Err, CancellationToken.None)).Span);
        Assert.Equal((1096, "HY000", "No tables used"), (noTables.ErrorNumber, noTables.SqlState, noTables.Message));

        ReadOnlyMemory<byte> duplicate = await reader.ReadAsync(PacketKind.ResultSetHeader, CancellationToken.None);
        Assert.Equal(ResultSetHeader.Error, PacketReader.ReadResultSetHeader(duplicate.Span, new DatabaseLimits(), out _));
        ErrPacket error = ErrPacket.Parse(duplicate.Span);
        Assert.Equal((1062, "23000", "Duplicate entry"), (error.ErrorNumber, error.SqlState, error.Message));

        ErrPacket unmarked = ErrPacket.Parse((await reader.ReadAsync(PacketKind.Handshake, CancellationToken.None)).Span);
        Assert.Equal((1040, "HY000", "Too many connections"), (unmarked.ErrorNumber, unmarked.SqlState, unmarked.Message));

        ReadOnlyMemory<byte> end = await reader.ReadAsync(PacketKind.Row, CancellationToken.None);
        Assert.True(PacketReader.IsEndOfRows(end.Span));
        OkPacket eof = OkPacket.Parse(end.Span);
        Assert.Equal(ServerStatus.Autocommit, eof.StatusFlags);

        ReadOnlyMemory<byte> infile = await reader.ReadAsync(PacketKind.ResultSetHeader, CancellationToken.None);
        Assert.Equal(ResultSetHeader.LocalInfile, PacketReader.ReadResultSetHeader(infile.Span, new DatabaseLimits(), out _));
    }

    [Fact]
    public async Task Reads_a_column_count_and_a_column_definition()
    {
        byte[] stream = Join(
            Packet(1, LengthEncoded(3UL)),
            Packet(
                2,
                LengthEncoded("def"),
                LengthEncoded("app"),
                LengthEncoded("t"),
                LengthEncoded("t"),
                LengthEncoded("prénom"),
                LengthEncoded("name"),
                LengthEncoded(0x0CUL),
                UInt16(255),
                UInt32(1020),
                [ColumnTypes.VarString],
                UInt16(ColumnFlags.Unsigned),
                [0x1F, 0x00, 0x00]
            )
        );
        using var reader = new PacketReader(new MySqlScriptedStream(stream), new DatabaseLimits()) { SequenceId = 1 };

        ReadOnlyMemory<byte> header = await reader.ReadAsync(PacketKind.ResultSetHeader, CancellationToken.None);
        Assert.Equal(ResultSetHeader.Columns, PacketReader.ReadResultSetHeader(header.Span, new DatabaseLimits(), out int count));
        Assert.Equal(3, count);

        ColumnDefinition column = ColumnDefinition.Parse(
            (await reader.ReadAsync(PacketKind.ColumnDefinition, CancellationToken.None)).Span
        );
        Assert.Equal("prénom", column.Name);
        Assert.Equal((ushort)255, column.CharacterSet);
        Assert.Equal(1020u, column.ColumnLength);
        Assert.Equal(ColumnTypes.VarString, column.Type);
        Assert.True(column.IsUnsigned);
        Assert.Equal((byte)0x1F, column.Decimals);
        Assert.Equal("VARCHAR", ColumnTypes.Describe(column.Type));
    }

    public static TheoryData<byte[], ulong> EncodedIntegers =>
        new()
        {
            { [0xFA], 250UL },
            { [0xFC, 0x01, 0x02], 513UL },
            { [0xFD, 0x01, 0x02, 0x03], 0x030201UL },
            { [0xFE, 0x01, 0x02, 0x03, 0x04, 0x05, 0x06, 0x07, 0x88], 0x8807060504030201UL },
        };

    [Theory]
    [MemberData(nameof(EncodedIntegers))]
    public void Length_encoded_integers(byte[] encoded, ulong expected)
    {
        int position = 0;

        Assert.Equal(expected, PacketReader.ReadLengthEncodedInteger(encoded, ref position, PacketKind.Row));
        Assert.Equal(encoded.Length, position);
    }

    public static TheoryData<byte[]> MalformedIntegers =>
        new() { new byte[] { 0xFF }, new byte[] { 0xFC, 0x01 }, new byte[] { 0xFE, 1, 2, 3 } };

    [Theory]
    [MemberData(nameof(MalformedIntegers))]
    public void A_0xFF_or_truncated_length_is_a_protocol_error(byte[] encoded)
    {
        int position = 0;

        Assert.Throws<DatabaseProtocolException>(() =>
            PacketReader.ReadLengthEncodedInteger(encoded, ref position, PacketKind.Row)
        );
    }

    [Fact]
    public void A_text_row_field_reads_null_and_refuses_an_overrun()
    {
        byte[] row = [0xFB, 0x02, (byte)'h', (byte)'i', 0x05, (byte)'x'];
        int position = 0;

        Assert.False(PacketReader.ReadField(row, ref position, new DatabaseLimits(), PacketKind.Row, out _, out _));
        Assert.True(
            PacketReader.ReadField(row, ref position, new DatabaseLimits(), PacketKind.Row, out int start, out int length)
        );
        Assert.Equal("hi", Encoding.ASCII.GetString(row, start, length));
        Assert.Throws<DatabaseProtocolException>(() =>
            PacketReader.ReadField(row, ref position, new DatabaseLimits(), PacketKind.Row, out _, out _)
        );
    }

    [Fact]
    public async Task Writer_numbers_packets_and_splits_at_16_MiB_minus_one()
    {
        byte[] large = new byte[MaxPayload + 3];
        new Random(7).NextBytes(large);
        using var writer = new PacketWriter();
        writer.BeginCommand();
        writer.BeginPacket();
        writer.WriteByte(0x03);
        writer.WriteBytes("SELECT 1"u8);
        writer.EndPacket();
        writer.BeginPacket();
        writer.WriteBytes(large);
        writer.EndPacket();
        writer.BeginPacket();
        writer.WriteBytes(new byte[MaxPayload]);
        writer.EndPacket();

        byte[] written = writer.Written.ToArray();
        Assert.Equal(Join(Header(9, 0), [0x03], "SELECT 1"u8.ToArray()), written[..13]);
        Assert.Equal(13 + 4 + MaxPayload + 4 + 3 + 4 + MaxPayload + 4, written.Length);
        Assert.Equal(Header(MaxPayload, 1), written[13..17]);
        Assert.Equal(Header(3, 2), written[(17 + MaxPayload)..(21 + MaxPayload)]);
        Assert.Equal(Header(MaxPayload, 3), written[(24 + MaxPayload)..(28 + MaxPayload)]);
        Assert.Equal(Header(0, 4), written[^4..]);
        Assert.Equal(5, writer.SequenceId);

        using var reader = new PacketReader(new MySqlScriptedStream(written), new DatabaseLimits());
        Assert.Equal(
            "\u0003SELECT 1",
            Encoding.ASCII.GetString((await reader.ReadAsync(PacketKind.Row, CancellationToken.None)).Span)
        );
        Assert.True((await reader.ReadAsync(PacketKind.Row, CancellationToken.None)).Span.SequenceEqual(large));
        Assert.Equal(MaxPayload, (await reader.ReadAsync(PacketKind.Row, CancellationToken.None)).Length);
    }
}
