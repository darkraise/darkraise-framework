using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Data.Drivers.MySql;

/// <summary>How a <see cref="Guid"/> parameter is sent and which columns read back as one.</summary>
[Experimental("DRDATA001")]
public enum MySqlGuidFormat
{
    /// <summary>A 36-character string such as <c>00000000-0000-0000-0000-000000000000</c>, stored in <c>CHAR(36)</c>. The default.</summary>
    Char36,

    /// <summary>The 16 bytes in RFC 4122 order, stored in <c>BINARY(16)</c>.</summary>
    Binary16,
}
