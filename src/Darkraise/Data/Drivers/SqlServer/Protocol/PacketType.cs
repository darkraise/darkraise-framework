using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Data.Drivers.SqlServer.Protocol;

// The type byte of a TDS packet header (MS-TDS 2.2.3.1.1).
[Experimental("DRDATA001")]
internal static class PacketType
{
    public const byte SqlBatch = 0x01;
    public const byte Rpc = 0x03;
    public const byte TabularResult = 0x04;
    public const byte Attention = 0x06;
    public const byte Login7 = 0x10;
    public const byte Sspi = 0x11;
    public const byte PreLogin = 0x12;
}

// The status bits of a TDS packet header (MS-TDS 2.2.3.1.2).
[Experimental("DRDATA001")]
internal static class PacketStatus
{
    public const byte EndOfMessage = 0x01;
    public const byte Ignore = 0x02;
    public const byte ResetConnection = 0x08;
}
