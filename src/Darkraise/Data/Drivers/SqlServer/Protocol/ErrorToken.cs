using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Data.Drivers.SqlServer.Protocol;

// An ERROR or INFO token (MS-TDS 2.2.7.10 and 2.2.7.13).
[Experimental("DRDATA001")]
internal sealed record ErrorToken(
    int Number,
    byte State,
    byte Class,
    string Message,
    string ServerName,
    string ProcedureName,
    int LineNumber
);
