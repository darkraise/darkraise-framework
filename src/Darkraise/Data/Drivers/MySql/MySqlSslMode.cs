using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Data.Drivers.MySql;

/// <summary>
/// Whether a connection uses TLS and how it validates the server's certificate. The names are MySqlConnector's, but
/// <see cref="Preferred"/> and <see cref="Required"/> validate the certificate here, where MySqlConnector's do not.
/// </summary>
[Experimental("DRDATA001")]
public enum MySqlSslMode
{
    /// <summary>Plaintext only; TLS is never requested.</summary>
    None,

    /// <summary>TLS when the server offers it, plaintext when it does not; a certificate is validated whenever TLS is used.</summary>
    Preferred,

    /// <summary>TLS or fail; the certificate's chain and host name are validated. The default.</summary>
    Required,

    /// <summary>TLS or fail; the certificate's chain is validated, its host name is not.</summary>
    VerifyCA,

    /// <summary>TLS or fail; the certificate's chain and host name are validated.</summary>
    VerifyFull,
}
