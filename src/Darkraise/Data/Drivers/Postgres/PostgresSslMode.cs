using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Data.Drivers.Postgres;

/// <summary>Whether a connection uses TLS and how it validates the server's certificate.</summary>
[Experimental("DRDATA001")]
public enum PostgresSslMode
{
    /// <summary>Plaintext only; no <c>SSLRequest</c> is sent.</summary>
    Disable,

    /// <summary>TLS when the server accepts it, plaintext when it refuses; a certificate is validated whenever TLS is used.</summary>
    Prefer,

    /// <summary>TLS or fail; the certificate's chain and host name are validated. The default.</summary>
    Require,

    /// <summary>TLS or fail; the certificate's chain is validated, its host name is not.</summary>
    VerifyCA,

    /// <summary>TLS or fail; the certificate's chain and host name are validated.</summary>
    VerifyFull,
}
