using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Data.Drivers.SqlServer;

/// <summary>
/// How a connection to SQL Server is encrypted: Microsoft.Data.SqlClient's <c>Encrypt</c> values. Whenever TLS is used
/// the server's certificate is validated unless <c>TrustServerCertificate</c> is set.
/// </summary>
[Experimental("DRDATA001")]
public enum SqlServerEncrypt
{
    /// <summary>
    /// The whole session is encrypted: the TLS handshake runs inside the pre-login exchange, and a server that does not
    /// agree fails the connection before the login is sent. The default; <c>true</c> and <c>yes</c> mean the same.
    /// </summary>
    Mandatory,

    /// <summary>
    /// The session is encrypted when the server asks for it; otherwise only the login message is, and the rest of the
    /// session is plaintext. A server that supports no encryption fails the connection, so the password never travels
    /// without TLS. <c>false</c> and <c>no</c> mean the same.
    /// </summary>
    Optional,

    /// <summary>
    /// TDS 8.0: TLS first, before any TDS message, with the certificate always validated. It cannot be combined with
    /// <c>TrustServerCertificate</c>.
    /// </summary>
    Strict,
}
