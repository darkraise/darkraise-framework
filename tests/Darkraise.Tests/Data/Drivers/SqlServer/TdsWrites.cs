namespace Darkraise.Tests.Data.Drivers.SqlServer;

// Reads the client's socket writes back as TDS packets and messages: a message ends with the packet whose status
// carries EndOfMessage.
internal static class TdsWrites
{
    public readonly record struct WrittenPacket(byte Type, byte Status, int Length, byte PacketId, ReadOnlyMemory<byte> Payload);

    public readonly record struct WrittenMessage(byte Type, byte FirstStatus, byte LastStatus, ReadOnlyMemory<byte> Payload);

    public static IReadOnlyList<WrittenPacket> Packets(IReadOnlyList<ReadOnlyMemory<byte>> writes)
    {
        byte[] bytes = SqlServerScriptedStream.Join([.. writes.Select(w => w.ToArray())]);
        var packets = new List<WrittenPacket>();
        int offset = 0;
        while (offset < bytes.Length)
        {
            Assert.True(bytes.Length - offset >= SqlServerScriptedStream.HeaderSize, "a packet header is cut short");
            int length = (bytes[offset + 2] << 8) | bytes[offset + 3];
            Assert.True(
                length >= SqlServerScriptedStream.HeaderSize && offset + length <= bytes.Length,
                $"packet length {length}"
            );
            packets.Add(
                new WrittenPacket(
                    bytes[offset],
                    bytes[offset + 1],
                    length,
                    bytes[offset + 6],
                    bytes.AsMemory(offset + SqlServerScriptedStream.HeaderSize, length - SqlServerScriptedStream.HeaderSize)
                )
            );
            offset += length;
        }

        return packets;
    }

    public static IReadOnlyList<WrittenMessage> Messages(IReadOnlyList<ReadOnlyMemory<byte>> writes)
    {
        var messages = new List<WrittenMessage>();
        var payload = new List<byte>();
        byte? firstStatus = null;
        byte type = 0;
        foreach (WrittenPacket packet in Packets(writes))
        {
            if (firstStatus is null)
            {
                firstStatus = packet.Status;
                type = packet.Type;
            }
            else
            {
                Assert.Equal(type, packet.Type);
            }

            payload.AddRange(packet.Payload.Span);
            if ((packet.Status & 0x01) != 0)
            {
                messages.Add(new WrittenMessage(type, firstStatus.Value, packet.Status, payload.ToArray()));
                payload.Clear();
                firstStatus = null;
            }
        }

        Assert.True(firstStatus is null, "the writes end inside a message");
        return messages;
    }
}
