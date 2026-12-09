using System.Buffers.Binary;
using System.Diagnostics.CodeAnalysis;
using System.Text;

namespace Darkraise.Data.Drivers.MySql.Protocol;

// An OK packet under CLIENT_PROTOCOL_41 and CLIENT_SESSION_TRACK, with the 0x00 header or, ending a result set under
// CLIENT_DEPRECATE_EOF, the 0xFE header. The session-state entries are copied out of the packet, so they outlive the
// reader's next read.
[Experimental("DRDATA001")]
internal readonly struct OkPacket
{
    private OkPacket(
        ulong affectedRows,
        ulong lastInsertId,
        ushort statusFlags,
        ushort warnings,
        IReadOnlyList<SessionStateEntry> sessionState
    )
    {
        AffectedRows = affectedRows;
        LastInsertId = lastInsertId;
        StatusFlags = statusFlags;
        Warnings = warnings;
        SessionState = sessionState;
    }

    public ulong AffectedRows { get; }

    public ulong LastInsertId { get; }

    public ushort StatusFlags { get; }

    public ushort Warnings { get; }

    public IReadOnlyList<SessionStateEntry> SessionState { get; }

    public static OkPacket Parse(ReadOnlySpan<byte> payload)
    {
        if (payload.IsEmpty || payload[0] is not (PacketHeaders.Ok or PacketHeaders.Eof))
        {
            throw PacketReader.Malformed(PacketKind.Ok, "its header is not 0x00 or 0xFE");
        }

        int position = 1;
        ulong affectedRows = PacketReader.ReadLengthEncodedInteger(payload, ref position, PacketKind.Ok);
        ulong lastInsertId = PacketReader.ReadLengthEncodedInteger(payload, ref position, PacketKind.Ok);
        if (payload.Length - position < 4)
        {
            throw PacketReader.Malformed(PacketKind.Ok, "its status and warning count are missing");
        }

        ushort status = BinaryPrimitives.ReadUInt16LittleEndian(payload[position..]);
        ushort warnings = BinaryPrimitives.ReadUInt16LittleEndian(payload[(position + 2)..]);
        position += 4;

        // The server writes the info string only when it is not empty or session state follows.
        IReadOnlyList<SessionStateEntry> entries = [];
        if (position < payload.Length)
        {
            PacketReader.ReadLengthEncodedBytes(payload, ref position, PacketKind.Ok);
            if ((status & ServerStatus.SessionStateChanged) != 0 && position < payload.Length)
            {
                entries = ReadSessionState(PacketReader.ReadLengthEncodedBytes(payload, ref position, PacketKind.Ok));
            }
        }

        return new OkPacket(affectedRows, lastInsertId, status, warnings, entries);
    }

    private static SessionStateEntry[] ReadSessionState(ReadOnlySpan<byte> state)
    {
        var entries = new List<SessionStateEntry>();
        int position = 0;
        while (position < state.Length)
        {
            byte type = state[position++];
            ReadOnlySpan<byte> data = PacketReader.ReadLengthEncodedBytes(state, ref position, PacketKind.Ok);
            entries.Add(new SessionStateEntry(type, data.ToArray()));
        }

        return [.. entries];
    }
}

// One session-state entry: its SESSION_TRACK_* type and its data as sent.
[Experimental("DRDATA001")]
internal readonly record struct SessionStateEntry(byte Type, ReadOnlyMemory<byte> Data)
{
    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    // The first length-encoded string of the data: the value of a schema or transaction-state entry, the variable
    // name of a system-variable entry. A state-change entry's data is the single byte '1', not a length-encoded string.
    public string ReadString()
    {
        int position = 0;
        ReadOnlySpan<byte> text = PacketReader.ReadLengthEncodedBytes(Data.Span, ref position, PacketKind.Ok);
        try
        {
            return StrictUtf8.GetString(text);
        }
        catch (ArgumentException)
        {
            throw PacketReader.Malformed(PacketKind.Ok, "a session-state value is not UTF-8");
        }
    }
}
