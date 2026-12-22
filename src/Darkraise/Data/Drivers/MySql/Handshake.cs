using System.Buffers.Binary;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text;
using Darkraise.Data.Drivers.MySql.Protocol;

namespace Darkraise.Data.Drivers.MySql;

// The server's HandshakeV10 and the client's HandshakeResponse41 (spec §3.2). Check refuses MariaDB, a version below
// 8 and a server missing a capability the driver relies on, before anything is sent.
[Experimental("DRDATA001")]
internal sealed class Handshake
{
    internal const byte ProtocolVersion = 10;

    // utf8mb4_0900_ai_ci.
    internal const byte Collation = 255;

    // The largest packet the client accepts, as MySqlConnector announces it; the server's max_allowed_packet governs.
    private const uint MaxClientPacket = 0x4000_0000;
    private const int FillerLength = 23;
    private const int ReservedLength = 10;
    private const int NoncePart1Length = 8;
    private const int MinNoncePart2Length = 13;
    private const int MaxVersionChars = 64;

    private static readonly (uint Flag, string Name)[] Required =
    [
        (CapabilityFlags.Protocol41, "CLIENT_PROTOCOL_41"),
        (CapabilityFlags.PluginAuth, "CLIENT_PLUGIN_AUTH"),
        (CapabilityFlags.DeprecateEof, "CLIENT_DEPRECATE_EOF"),
        (CapabilityFlags.SessionTrack, "CLIENT_SESSION_TRACK"),
    ];

    private Handshake(string serverVersion, uint connectionId, uint capabilities, byte[] pluginData, string plugin)
    {
        ServerVersion = serverVersion;
        ConnectionId = connectionId;
        Capabilities = capabilities;
        PluginData = pluginData;
        Plugin = plugin;
    }

    public string ServerVersion { get; }

    public uint ConnectionId { get; }

    public uint Capabilities { get; }

    // Both parts of the nonce as sent: 8 bytes, then at least 13, the last usually the NUL ending the nonce.
    public byte[] PluginData { get; }

    // Empty when the server does not offer CLIENT_PLUGIN_AUTH.
    public string Plugin { get; }

    // The first byte is the protocol version; the caller tells an ERR packet apart first.
    public static Handshake Parse(ReadOnlySpan<byte> payload)
    {
        if (payload.IsEmpty || payload[0] != ProtocolVersion)
        {
            throw PacketReader.Malformed(
                PacketKind.Handshake,
                payload.IsEmpty ? "it is empty" : $"its protocol version is {payload[0]}, not {ProtocolVersion}"
            );
        }

        int position = 1;
        int versionEnd = payload[position..].IndexOf((byte)0);
        if (versionEnd < 0)
        {
            throw PacketReader.Malformed(PacketKind.Handshake, "its server version is not NUL-terminated");
        }

        string version = Encoding.UTF8.GetString(payload.Slice(position, versionEnd));
        position += versionEnd + 1;
        if (payload.Length - position < 4 + NoncePart1Length + 1 + 2)
        {
            throw PacketReader.Malformed(PacketKind.Handshake, "it ends before its capability flags");
        }

        uint connectionId = BinaryPrimitives.ReadUInt32LittleEndian(payload[position..]);
        position += 4;
        ReadOnlySpan<byte> part1 = payload.Slice(position, NoncePart1Length);
        position += NoncePart1Length + 1;
        uint capabilities = BinaryPrimitives.ReadUInt16LittleEndian(payload[position..]);
        position += 2;
        if (position == payload.Length)
        {
            return new Handshake(version, connectionId, capabilities, part1.ToArray(), "");
        }

        if (payload.Length - position < 1 + 2 + 2 + 1 + ReservedLength)
        {
            throw PacketReader.Malformed(PacketKind.Handshake, "it ends inside its upper capability flags");
        }

        // The character set and the status flags are not used: the response chooses the collation.
        position += 1 + 2;
        capabilities |= (uint)BinaryPrimitives.ReadUInt16LittleEndian(payload[position..]) << 16;
        position += 2;
        int pluginDataLength = payload[position];
        position += 1 + ReservedLength;

        // MySQL writes the nonce's second part whatever CLIENT_SECURE_CONNECTION says, which MySQL 8 deprecates.
        int part2Length = Math.Max(MinNoncePart2Length, pluginDataLength - NoncePart1Length);
        if (payload.Length - position < part2Length)
        {
            throw PacketReader.Malformed(PacketKind.Handshake, "its nonce overruns the packet");
        }

        byte[] pluginData = [.. part1, .. payload.Slice(position, part2Length)];
        position += part2Length;
        string plugin = "";
        if ((capabilities & CapabilityFlags.PluginAuth) != 0)
        {
            ReadOnlySpan<byte> rest = payload[position..];
            int end = rest.IndexOf((byte)0);
            ReadOnlySpan<byte> name = end < 0 ? rest : rest[..end];
            if (!Ascii.IsValid(name))
            {
                throw PacketReader.Malformed(PacketKind.Handshake, "its authentication plugin name is not ASCII");
            }

            plugin = Encoding.ASCII.GetString(name);
        }

        return new Handshake(version, connectionId, capabilities, pluginData, plugin);
    }

    // The flags of the response (spec §3.2); CLIENT_SSL is added by the TLS request.
    public static uint ClientFlags(MySqlSourceOptions options)
    {
        uint flags =
            CapabilityFlags.Protocol41
            | CapabilityFlags.PluginAuth
            | CapabilityFlags.DeprecateEof
            | CapabilityFlags.SessionTrack
            | CapabilityFlags.SecureConnection
            | CapabilityFlags.LongPassword
            | CapabilityFlags.LongFlag
            | CapabilityFlags.Transactions
            | CapabilityFlags.MultiResults
            | CapabilityFlags.PsMultiResults
            | CapabilityFlags.PluginAuthLenencClientData
            | CapabilityFlags.ConnectAttrs;
        if (!string.IsNullOrEmpty(options.Database))
        {
            flags |= CapabilityFlags.ConnectWithDb;
        }

        if (!options.UseAffectedRows)
        {
            flags |= CapabilityFlags.FoundRows;
        }

        return flags;
    }

    public void Check()
    {
        if (ServerVersion.Contains("MariaDB", StringComparison.OrdinalIgnoreCase))
        {
            throw Refused($"The server's version {Version()} is MariaDB, which this driver does not support.");
        }

        int digits = 0;
        while (digits < ServerVersion.Length && char.IsAsciiDigit(ServerVersion[digits]))
        {
            digits++;
        }

        if (digits is 0 or > 4 || int.Parse(ServerVersion.AsSpan(0, digits), CultureInfo.InvariantCulture) < 8)
        {
            throw Refused($"The server's version {Version()} is not supported: this driver needs MySQL 8.0 or later.");
        }

        foreach ((uint flag, string name) in Required)
        {
            if ((Capabilities & flag) == 0)
            {
                throw Refused($"The server does not offer {name}, which this driver requires.");
            }
        }
    }

    // The short SSLRequest: the response's fixed head alone, flags carrying CLIENT_SSL. TLS starts after it.
    public static void WriteSslRequest(PacketWriter writer, uint flags)
    {
        writer.BeginPacket();
        WriteHead(writer, flags);
        writer.EndPacket();
    }

    public void WriteResponse(PacketWriter writer, MySqlSourceOptions options, uint flags, ReadOnlySpan<byte> authData)
    {
        writer.BeginPacket();
        WriteHead(writer, flags);
        WriteText(writer, options.UserId!, "User ID");
        writer.WriteByte(0);
        List<(byte[] Key, byte[] Value)> attributes = Attributes(options);
        ulong attributeBytes = 0;
        foreach ((byte[] key, byte[] value) in attributes)
        {
            attributeBytes += LengthEncodedSize((ulong)key.Length) + (ulong)key.Length;
            attributeBytes += LengthEncodedSize((ulong)value.Length) + (ulong)value.Length;
        }

        writer.Reserve(
            (long)LengthEncodedSize((ulong)authData.Length)
                + authData.Length
                + Encoding.UTF8.GetByteCount(options.Database ?? "")
                + 1
                + Plugin.Length
                + 1
                + (long)LengthEncodedSize(attributeBytes)
                + (long)attributeBytes
        );
        writer.WriteLengthEncodedInteger((ulong)authData.Length);
        writer.WriteBytes(authData);
        if ((flags & CapabilityFlags.ConnectWithDb) != 0)
        {
            WriteText(writer, options.Database!, "Database");
            writer.WriteByte(0);
        }

        writer.WriteBytes(Encoding.ASCII.GetBytes(Plugin));
        writer.WriteByte(0);
        writer.WriteLengthEncodedInteger(attributeBytes);
        foreach ((byte[] key, byte[] value) in attributes)
        {
            writer.WriteLengthEncodedInteger((ulong)key.Length);
            writer.WriteBytes(key);
            writer.WriteLengthEncodedInteger((ulong)value.Length);
            writer.WriteBytes(value);
        }

        writer.EndPacket();
    }

    private static void WriteHead(PacketWriter writer, uint flags)
    {
        writer.WriteUInt32(flags);
        writer.WriteUInt32(MaxClientPacket);
        writer.WriteByte(Collation);
        writer.WriteBytes(stackalloc byte[FillerLength]);
    }

    private static List<(byte[] Key, byte[] Value)> Attributes(MySqlSourceOptions options)
    {
        string version = typeof(Handshake).Assembly.GetName().Version?.ToString() ?? "0";
        List<(byte[] Key, byte[] Value)> attributes =
        [
            ("_client_name"u8.ToArray(), "Darkraise.Data"u8.ToArray()),
            ("_client_version"u8.ToArray(), Encoding.UTF8.GetBytes(version)),
        ];
        if (!string.IsNullOrEmpty(options.ApplicationName))
        {
            attributes.Add(("program_name"u8.ToArray(), Encoding.UTF8.GetBytes(options.ApplicationName)));
        }

        return attributes;
    }

    private static ulong LengthEncodedSize(ulong value) =>
        value switch
        {
            < 0xFB => 1,
            <= 0xFFFF => 3,
            <= 0xFFFFFF => 4,
            _ => 9,
        };

    // A NUL-terminated field: a NUL inside the text would end it early and send another name.
    private static void WriteText(PacketWriter writer, string text, string keyword)
    {
        if (text.Contains('\0', StringComparison.Ordinal))
        {
            throw new DatabaseConnectionException(
                $"{keyword} holds a NUL character, which the handshake cannot carry.",
                isTransient: false,
                outcomeUnknown: false
            );
        }

        writer.WriteBytes(Encoding.UTF8.GetBytes(text));
    }

    private string Version()
    {
        var text = new StringBuilder();
        LogText.Append(text, ServerVersion, MaxVersionChars);
        return text.ToString();
    }

    private static DatabaseConnectionException Refused(string message) => new(message, isTransient: false, outcomeUnknown: false);
}
