using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Data.Drivers.SqlServer.Protocol;

// The ENVCHANGE types (MS-TDS 2.2.7.9).
[Experimental("DRDATA001")]
internal static class EnvChangeType
{
    public const byte Database = 1;
    public const byte Language = 2;
    public const byte CharacterSet = 3;
    public const byte PacketSize = 4;
    public const byte UnicodeSortLocale = 5;
    public const byte UnicodeComparisonFlags = 6;
    public const byte Collation = 7;
    public const byte BeginTransaction = 8;
    public const byte CommitTransaction = 9;
    public const byte RollbackTransaction = 10;
    public const byte EnlistDtcTransaction = 11;
    public const byte DefectTransaction = 12;
    public const byte MirroringPartner = 13;
    public const byte PromoteTransaction = 15;
    public const byte TransactionManagerAddress = 16;
    public const byte TransactionEnded = 17;
    public const byte ResetAck = 18;
    public const byte UserInstance = 19;
    public const byte Routing = 20;
}

// One ENVCHANGE as the server sent it. Text types carry NewText and OldText; the transaction types carry the 8-byte
// descriptors (0 when absent); Collation carries the new collation; the DTC types (11, 12, 15, 16) are Unsupported,
// and routing (20) only names its type. The reader surfaces these values and never acts on them.
[Experimental("DRDATA001")]
internal readonly record struct EnvChange(
    byte Type,
    string? NewText,
    string? OldText,
    long NewTransaction,
    long OldTransaction,
    Collation? NewCollation
)
{
    public bool Unsupported =>
        Type
            is EnvChangeType.EnlistDtcTransaction
                or EnvChangeType.DefectTransaction
                or EnvChangeType.PromoteTransaction
                or EnvChangeType.TransactionManagerAddress;
}
