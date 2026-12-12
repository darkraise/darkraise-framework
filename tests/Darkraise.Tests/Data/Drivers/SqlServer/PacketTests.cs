using System.Buffers.Binary;
using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.SqlServer.Protocol;
using static Darkraise.Tests.Data.Drivers.SqlServer.SqlServerScriptedStream;

namespace Darkraise.Tests.Data.Drivers.SqlServer;

public sealed class PacketTests
{
    private static byte[] Frame(TdsPacketWriter writer, byte[] payload, bool resetConnection = false, bool ignore = false)
    {
        writer.Begin(PacketType.SqlBatch, resetConnection);
        writer.Write(payload);
        return writer.Complete(ignore).ToArray();
    }

    [Fact]
    public void Writer_frames_at_packet_size()
    {
        byte[] payload = new byte[20_000];
        new Random(3).NextBytes(payload);
        using var writer = new TdsPacketWriter(8_000);

        byte[] framed = Frame(writer, payload);
        IReadOnlyList<TdsWrites.WrittenPacket> packets = TdsWrites.Packets([framed]);

        Assert.Equal([8_000, 8_000, 4_024], packets.Select(p => p.Length));
        Assert.All(packets, p => Assert.Equal(PacketType.SqlBatch, p.Type));
        Assert.Equal([1, 2, 3], packets.Select(p => (int)p.PacketId));
        Assert.Equal([0, 0, PacketStatus.EndOfMessage], packets.Select(p => p.Status));
        for (int i = 0, offset = 0; i < packets.Count; offset += packets[i].Length, i++)
        {
            Assert.Equal(0, BinaryPrimitives.ReadUInt16BigEndian(framed.AsSpan(offset + 4)));
            Assert.Equal(0, framed[offset + 7]);
        }
        TdsWrites.WrittenMessage message = Assert.Single(TdsWrites.Messages([framed]));
        Assert.True(message.Payload.Span.SequenceEqual(payload));

        IReadOnlyList<TdsWrites.WrittenPacket> reset = TdsWrites.Packets([Frame(writer, payload, resetConnection: true)]);
        Assert.Equal([PacketStatus.ResetConnection, 0, PacketStatus.EndOfMessage], reset.Select(p => p.Status));

        IReadOnlyList<TdsWrites.WrittenPacket> ignored = TdsWrites.Packets([Frame(writer, payload, ignore: true)]);
        Assert.Equal(0x03, ignored[^1].Status);
        Assert.Equal([0, 0], ignored.Take(2).Select(p => p.Status));
    }

    [Fact]
    public void Writer_fills_the_last_packet_exactly_and_wraps_packet_ids()
    {
        using var writer = new TdsPacketWriter(512);

        IReadOnlyList<TdsWrites.WrittenPacket> exact = TdsWrites.Packets([Frame(writer, new byte[2 * 504])]);
        IReadOnlyList<TdsWrites.WrittenPacket> many = TdsWrites.Packets([Frame(writer, new byte[300 * 504])]);

        Assert.Equal([512, 512], exact.Select(p => p.Length));
        Assert.Equal(PacketStatus.EndOfMessage, exact[1].Status);
        Assert.Equal(300, many.Count);
        Assert.Equal(255, many[254].PacketId);
        Assert.Equal(0, many[255].PacketId);
        Assert.Equal(1, many[256].PacketId);
    }

    [Fact]
    public async Task Reader_reassembles_and_checks_headers()
    {
        byte[] payload = new byte[10_000];
        new Random(4).NextBytes(payload);
        byte[] stream = Packets(PacketType.TabularResult, payload, packetSize: 4_096);
        using (var reader = new TdsPacketReader(OneByteReads(stream), 4_096))
        {
            ReadOnlyMemory<byte> read = await reader.ReadMessageAsync(
                PacketType.TabularResult,
                20_000,
                long.MaxValue,
                CancellationToken.None
            );

            Assert.True(read.Span.SequenceEqual(payload));
            Assert.True(reader.MessageComplete);
        }

        // Read in steps that straddle every packet boundary: each step is contiguous in the buffer.
        using (var reader = new TdsPacketReader(new SqlServerScriptedStream(stream, maxRead: 1_000), 4_096))
        {
            reader.StartMessage(PacketType.TabularResult);
            int offset = 0;
            while (offset < payload.Length)
            {
                int step = Math.Min(777, payload.Length - offset);
                await reader.EnsureAsync(step, long.MaxValue, CancellationToken.None);
                Assert.True(reader.Payload[..step].SequenceEqual(payload.AsSpan(offset, step)));
                reader.Advance(step);
                offset += step;
            }

            Assert.True(reader.MessageComplete);
            await Assert.ThrowsAsync<DatabaseProtocolException>(async () =>
                await reader.EnsureAsync(1, long.MaxValue, CancellationToken.None)
            );
        }

        DatabaseProtocolException tooShort = await ReadFails(Join(Header(PacketType.TabularResult, 0x01, 7), new byte[8]));
        Assert.Contains("Packet Size", tooShort.Message, StringComparison.Ordinal);
        Assert.Contains("8000", tooShort.Message, StringComparison.Ordinal);
        Assert.Contains(" 7 bytes", tooShort.Message, StringComparison.Ordinal);

        DatabaseProtocolException tooLong = await ReadFails(Join(Header(PacketType.TabularResult, 0x01, 8_001), new byte[7_993]));
        Assert.Contains("Packet Size", tooLong.Message, StringComparison.Ordinal);
        Assert.Contains("8000", tooLong.Message, StringComparison.Ordinal);
        Assert.Contains("8001", tooLong.Message, StringComparison.Ordinal);

        DatabaseProtocolException wrongType = await ReadFails(
            Join(Packet(PacketType.TabularResult, 0x00, [1, 2]), Packet(PacketType.PreLogin, 0x01, [3]))
        );
        Assert.Contains("type 0x12", wrongType.Message, StringComparison.Ordinal);

        DatabaseProtocolException wrongFirstType = await ReadFails(Packet(PacketType.PreLogin, 0x01, [3]));
        Assert.Contains("type 0x12", wrongFirstType.Message, StringComparison.Ordinal);

        DatabaseProtocolException longMessage = await Assert.ThrowsAsync<DatabaseProtocolException>(async () =>
        {
            using var reader = new TdsPacketReader(new SqlServerScriptedStream(stream), 4_096);
            await reader.ReadMessageAsync(PacketType.TabularResult, 5_000, long.MaxValue, CancellationToken.None);
        });
        Assert.Contains("5000", longMessage.Message, StringComparison.Ordinal);

        await Assert.ThrowsAsync<DatabaseConnectionException>(async () =>
        {
            using var reader = new TdsPacketReader(new SqlServerScriptedStream(stream[..5_000]), 4_096);
            await reader.ReadMessageAsync(PacketType.TabularResult, 20_000, long.MaxValue, CancellationToken.None);
        });
    }

    private static Task<DatabaseProtocolException> ReadFails(byte[] stream) =>
        Assert.ThrowsAsync<DatabaseProtocolException>(async () =>
        {
            using var reader = new TdsPacketReader(new SqlServerScriptedStream(stream), 8_000);
            await reader.ReadMessageAsync(PacketType.TabularResult, 20_000, long.MaxValue, CancellationToken.None);
        });

    [Fact]
    public void PreLogin_round_trip()
    {
        using var writer = new TdsPacketWriter(4_096);
        writer.Begin(PacketType.PreLogin);
        PreLoginMessage.Write(writer, EncryptionOption.On, "inst", 42, Guid.NewGuid(), Guid.NewGuid());

        TdsWrites.WrittenMessage message = Assert.Single(TdsWrites.Messages([writer.Complete().ToArray()]));
        Assert.Equal(PacketType.PreLogin, message.Type);
        ReadOnlySpan<byte> payload = message.Payload.Span;
        byte[] expectedOrder = [0x00, 0x01, 0x02, 0x03, 0x04, 0x05];
        int tableEnd = expectedOrder.Length * 5 + 1;
        Assert.Equal(0xFF, payload[tableEnd - 1]);
        var data = new Dictionary<byte, byte[]>();
        for (int i = 0; i < expectedOrder.Length; i++)
        {
            ReadOnlySpan<byte> entry = payload.Slice(i * 5, 5);
            Assert.Equal(expectedOrder[i], entry[0]);
            int offset = BinaryPrimitives.ReadUInt16BigEndian(entry[1..]);
            int length = BinaryPrimitives.ReadUInt16BigEndian(entry[3..]);
            Assert.InRange(offset, tableEnd, payload.Length - length);
            data[entry[0]] = payload.Slice(offset, length).ToArray();
        }

        Assert.Equal(6, data[0x00].Length);
        Assert.Equal([0x01], data[0x01]);
        Assert.Equal("inst\0"u8.ToArray(), data[0x02]);
        Assert.Equal(42u, BinaryPrimitives.ReadUInt32BigEndian(data[0x03]));
        Assert.Equal([0x00], data[0x04]);
        Assert.Equal(36, data[0x05].Length);

        PreLoginAnswer answer = PreLoginMessage.Parse(
            Answer((0x00, [0x10, 0x00, 0x10, 0x74, 0x00, 0x00]), (0x01, [0x01]), (0x02, [0x00])),
            strict: false
        );

        Assert.Equal(EncryptionOption.On, answer.Encryption);
        Assert.Equal(16, answer.Version!.Major);
        Assert.Equal(0, answer.Version.Minor);
        Assert.Equal(0x1074, answer.Version.Build);
        Assert.True(answer.InstanceAcknowledged);
    }

    [Fact]
    public void PreLogin_rejects_bad_answers()
    {
        byte[] version = [0x10, 0x00, 0x00, 0x00, 0x00, 0x00];

        byte[] outside = Answer((0x00, version), (0x01, [0x01]));
        outside[1] = 0x01;
        Assert.Contains("outside", Rejected(outside).Message, StringComparison.Ordinal);

        Assert.Contains(
            "twice",
            Rejected(Answer((0x00, version), (0x01, [0x01]), (0x01, [0x01]))).Message,
            StringComparison.Ordinal
        );
        Assert.Contains("encryption", Rejected(Answer((0x00, version))).Message, StringComparison.Ordinal);
        Assert.Contains("version", Rejected(Answer((0x01, [0x01]))).Message, StringComparison.Ordinal);
        Assert.Contains("terminator", Rejected([0x00, 0x00, 0x06, 0x00, 0x06]).Message, StringComparison.Ordinal);

        DatabaseProtocolException badByte = Rejected(Answer((0x00, version), (0x01, [0x04])));
        Assert.Contains("encryption byte is 4", badByte.Message, StringComparison.Ordinal);

        PreLoginAnswer strict = PreLoginMessage.Parse(Answer((0x00, version)), strict: true);
        Assert.Null(strict.Encryption);
        Assert.Throws<DatabaseProtocolException>(() => PreLoginMessage.Parse(Answer((0x01, [0x04])), strict: true));

        PreLoginAnswer notAcknowledged = PreLoginMessage.Parse(
            Answer((0x00, version), (0x01, [0x01]), (0x02, [0x01])),
            strict: false
        );
        Assert.False(notAcknowledged.InstanceAcknowledged);
    }

    private static DatabaseProtocolException Rejected(byte[] answer) =>
        Assert.Throws<DatabaseProtocolException>(() => PreLoginMessage.Parse(answer, strict: false));

    // A pre-login answer payload: the option table, its terminator, then each option's data in order.
    private static byte[] Answer(params (byte Token, byte[] Data)[] options)
    {
        int offset = options.Length * 5 + 1;
        var table = new List<byte>();
        var data = new List<byte>();
        foreach ((byte token, byte[] bytes) in options)
        {
            table.Add(token);
            table.AddRange(UInt16BigEndian((ushort)offset));
            table.AddRange(UInt16BigEndian((ushort)bytes.Length));
            data.AddRange(bytes);
            offset += bytes.Length;
        }

        table.Add(0xFF);
        return [.. table, .. data];
    }
}
