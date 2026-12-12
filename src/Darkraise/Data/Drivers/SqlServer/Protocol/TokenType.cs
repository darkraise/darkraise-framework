using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Data.Drivers.SqlServer.Protocol;

// The token types of a TDS 7.4 response the driver reads (MS-TDS 2.2.7); any other is malformed.
[Experimental("DRDATA001")]
internal static class TokenType
{
    public const byte ReturnStatus = 0x79;
    public const byte ColMetadata = 0x81;
    public const byte Order = 0xA9;
    public const byte Error = 0xAA;
    public const byte Info = 0xAB;
    public const byte ReturnValue = 0xAC;
    public const byte LoginAck = 0xAD;
    public const byte FeatureExtAck = 0xAE;
    public const byte Row = 0xD1;
    public const byte NbcRow = 0xD2;
    public const byte EnvChange = 0xE3;
    public const byte Sspi = 0xED;
    public const byte Done = 0xFD;
    public const byte DoneProc = 0xFE;
    public const byte DoneInProc = 0xFF;

    public static string Name(byte type) =>
        type switch
        {
            ReturnStatus => "RETURNSTATUS",
            ColMetadata => "COLMETADATA",
            Order => "ORDER",
            Error => "ERROR",
            Info => "INFO",
            ReturnValue => "RETURNVALUE",
            LoginAck => "LOGINACK",
            FeatureExtAck => "FEATUREEXTACK",
            Row => "ROW",
            NbcRow => "NBCROW",
            EnvChange => "ENVCHANGE",
            Sspi => "SSPI",
            Done => "DONE",
            DoneProc => "DONEPROC",
            DoneInProc => "DONEINPROC",
            _ => "unknown",
        };
}

// The status bits of DONE, DONEPROC and DONEINPROC (MS-TDS 2.2.7.6).
[Experimental("DRDATA001")]
internal static class DoneStatus
{
    public const ushort More = 0x0001;
    public const ushort Error = 0x0002;
    public const ushort Count = 0x0010;
    public const ushort Attention = 0x0020;
}
