using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Data.Drivers.MySql.Protocol;

// The packet the caller expects next. It selects the size cap a packet is held to (MaxRowBytes for a row,
// MaxMessageBytes otherwise) and names the packet in a refusal.
[Experimental("DRDATA001")]
internal enum PacketKind
{
    Handshake,
    Authentication,
    Ok,
    Err,
    ResultSetHeader,
    ColumnDefinition,
    Row,
    PrepareOk,
}

// What the first packet of a command's answer announces.
[Experimental("DRDATA001")]
internal enum ResultSetHeader
{
    Ok,
    Error,
    LocalInfile,
    Columns,
}

// The capability flags of the handshake the driver reads or sets (protocol documentation, Capabilities Flags).
[Experimental("DRDATA001")]
internal static class CapabilityFlags
{
    public const uint LongPassword = 1;
    public const uint FoundRows = 1 << 1;
    public const uint LongFlag = 1 << 2;
    public const uint ConnectWithDb = 1 << 3;
    public const uint Compress = 1 << 5;
    public const uint LocalFiles = 1 << 7;
    public const uint Protocol41 = 1 << 9;
    public const uint Ssl = 1 << 11;
    public const uint Transactions = 1 << 13;

    // CLIENT_RESERVED2 since MySQL 8, deprecated; set by the client, not required of the server.
    public const uint SecureConnection = 1 << 15;
    public const uint MultiStatements = 1 << 16;
    public const uint MultiResults = 1 << 17;
    public const uint PsMultiResults = 1 << 18;
    public const uint PluginAuth = 1 << 19;
    public const uint ConnectAttrs = 1 << 20;
    public const uint PluginAuthLenencClientData = 1 << 21;
    public const uint SessionTrack = 1 << 23;
    public const uint DeprecateEof = 1 << 24;
    public const uint ZstdCompressionAlgorithm = 1 << 26;
}

// The SERVER_STATUS_* flags of an OK packet.
[Experimental("DRDATA001")]
internal static class ServerStatus
{
    public const ushort InTransaction = 0x0001;
    public const ushort Autocommit = 0x0002;
    public const ushort MoreResultsExist = 0x0008;
    public const ushort NoBackslashEscapes = 0x0200;
    public const ushort PsOutParams = 0x1000;
    public const ushort InTransactionReadOnly = 0x2000;
    public const ushort SessionStateChanged = 0x4000;
}

// The SESSION_TRACK_* entry types of an OK packet's session-state information.
[Experimental("DRDATA001")]
internal static class SessionTrack
{
    public const byte SystemVariables = 0;
    public const byte Schema = 1;
    public const byte StateChange = 2;
    public const byte Gtids = 3;
    public const byte TransactionCharacteristics = 4;
    public const byte TransactionState = 5;
}

// The column definition flags the driver reads.
[Experimental("DRDATA001")]
internal static class ColumnFlags
{
    public const ushort NotNull = 0x0001;
    public const ushort Unsigned = 0x0020;
    public const ushort Binary = 0x0080;
}

// The first byte of a packet that tells its kind apart.
[Experimental("DRDATA001")]
internal static class PacketHeaders
{
    public const byte Ok = 0x00;
    public const byte LocalInfile = 0xFB;
    public const byte Eof = 0xFE;
    public const byte Err = 0xFF;

    // A length-encoded value starting with this byte is NULL (text rows).
    public const byte Null = 0xFB;
}
