using System.Buffers.Binary;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text;

namespace Darkraise.Data.Drivers.SqlServer.Protocol;

// The ENCRYPTION option's values (MS-TDS 2.2.6.5).
[Experimental("DRDATA001")]
internal enum EncryptionOption : byte
{
    Off = 0,
    On = 1,
    NotSupported = 2,
    Required = 3,
}

// What the server's pre-login answer says. Under TDS 7.4 framing Version and Encryption are always present; under
// Strict either may be missing. InstanceAcknowledged is true only for an INSTOPT answer of 0.
[Experimental("DRDATA001")]
internal readonly record struct PreLoginAnswer(Version? Version, EncryptionOption? Encryption, bool InstanceAcknowledged);

// The PRELOGIN message (MS-TDS 2.2.6.5): an option table of (token, big-endian offset, big-endian length) entries ended
// by 0xFF, then the option data, offsets counted from the start of the payload.
[Experimental("DRDATA001")]
internal static class PreLoginMessage
{
    public const byte VersionOption = 0x00;
    public const byte EncryptionOptionToken = 0x01;
    public const byte InstanceOption = 0x02;
    public const byte ThreadIdOption = 0x03;
    public const byte MarsOption = 0x04;
    public const byte TraceIdOption = 0x05;
    public const byte Terminator = 0xFF;

    private const int OptionEntrySize = 5;
    private const int TraceIdSize = 36;
    private const int HighestKnownOption = 0x07;

    // The driver's own version in the VERSION option: 1.0.0, sub-build 0.
    private static ReadOnlySpan<byte> ClientVersion => [0x01, 0x00, 0x00, 0x00, 0x00, 0x00];

    public static void Write(
        TdsPacketWriter writer,
        EncryptionOption encryption,
        string instance,
        uint threadId,
        Guid connectionId,
        Guid activityId
    )
    {
        int instanceLength = Encoding.UTF8.GetByteCount(instance) + 1;
        Span<int> lengths = [ClientVersion.Length, 1, instanceLength, 4, 1, TraceIdSize];
        ReadOnlySpan<byte> tokens =
        [
            VersionOption,
            EncryptionOptionToken,
            InstanceOption,
            ThreadIdOption,
            MarsOption,
            TraceIdOption,
        ];

        Span<byte> table = stackalloc byte[tokens.Length * OptionEntrySize + 1];
        int offset = table.Length;
        for (int i = 0; i < tokens.Length; i++)
        {
            Span<byte> entry = table.Slice(i * OptionEntrySize, OptionEntrySize);
            entry[0] = tokens[i];
            BinaryPrimitives.WriteUInt16BigEndian(entry[1..], (ushort)offset);
            BinaryPrimitives.WriteUInt16BigEndian(entry[3..], (ushort)lengths[i]);
            offset += lengths[i];
        }

        table[^1] = Terminator;
        writer.Write(table);
        writer.Write(ClientVersion);
        writer.WriteByte((byte)encryption);
        byte[] instanceBytes = new byte[instanceLength];
        Encoding.UTF8.GetBytes(instance, instanceBytes);
        writer.Write(instanceBytes);

        Span<byte> trailer = stackalloc byte[4 + 1 + TraceIdSize];
        BinaryPrimitives.WriteUInt32BigEndian(trailer, threadId);
        trailer[4] = 0;
        connectionId.TryWriteBytes(trailer.Slice(5, 16));
        activityId.TryWriteBytes(trailer.Slice(21, 16));
        BinaryPrimitives.WriteUInt32LittleEndian(trailer[37..], 0);
        writer.Write(trailer);
    }

    public static PreLoginAnswer Parse(ReadOnlySpan<byte> payload, bool strict)
    {
        Version? version = null;
        EncryptionOption? encryption = null;
        bool instanceAcknowledged = false;
        Span<bool> seen = stackalloc bool[HighestKnownOption + 1];
        int position = 0;
        while (true)
        {
            if (position >= payload.Length)
            {
                throw Malformed("the option table has no terminator");
            }

            byte token = payload[position];
            if (token == Terminator)
            {
                break;
            }

            if (payload.Length - position < OptionEntrySize)
            {
                throw Malformed("an option entry is cut short");
            }

            position += OptionEntrySize;
            if (token <= HighestKnownOption)
            {
                if (seen[token])
                {
                    throw Malformed(string.Create(CultureInfo.InvariantCulture, $"option {token} appears twice"));
                }

                seen[token] = true;
            }
        }

        int tableEnd = position + 1;
        for (int entry = 0; entry < tableEnd - 1; entry += OptionEntrySize)
        {
            byte token = payload[entry];
            int offset = BinaryPrimitives.ReadUInt16BigEndian(payload[(entry + 1)..]);
            int length = BinaryPrimitives.ReadUInt16BigEndian(payload[(entry + 3)..]);
            if (offset < tableEnd || offset + length > payload.Length)
            {
                throw Malformed(
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $"option {token} points at {length} bytes at offset {offset}, outside the {payload.Length}-byte answer"
                    )
                );
            }

            ReadOnlySpan<byte> data = payload.Slice(offset, length);
            switch (token)
            {
                case VersionOption:
                    if (length != 6)
                    {
                        throw Malformed(string.Create(CultureInfo.InvariantCulture, $"the version option has {length} bytes"));
                    }

                    version = new Version(data[0], data[1], BinaryPrimitives.ReadUInt16BigEndian(data[2..]));
                    break;
                case EncryptionOptionToken:
                    if (length != 1)
                    {
                        throw Malformed(string.Create(CultureInfo.InvariantCulture, $"the encryption option has {length} bytes"));
                    }

                    if (data[0] > (byte)EncryptionOption.Required)
                    {
                        throw Malformed(string.Create(CultureInfo.InvariantCulture, $"the encryption byte is {data[0]}"));
                    }

                    encryption = (EncryptionOption)data[0];
                    break;
                case InstanceOption:
                    instanceAcknowledged = length >= 1 && data[0] == 0;
                    break;
            }
        }

        if (!strict && (version is null || encryption is null))
        {
            throw Malformed(version is null ? "it has no version option" : "it has no encryption option");
        }

        return new PreLoginAnswer(version, encryption, instanceAcknowledged);
    }

    private static DatabaseProtocolException Malformed(string fault) =>
        new($"The server sent a malformed pre-login answer: {fault}.");
}
