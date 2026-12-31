using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace Darkraise.Pdf.Signatures;

/// <summary>The certificate and key a file is signed with.</summary>
public sealed class PdfSigner
{
    /// <summary>Signs with a certificate's key.</summary>
    /// <param name="certificate">The certificate.</param>
    /// <param name="key">
    /// The key, an <see cref="RSA"/> or an <see cref="ECDsa"/>, which may be one of a card or a service; null for the one the
    /// certificate has with it. It belongs to the caller.
    /// </param>
    /// <exception cref="ArgumentException">The key is of another kind, or there is none.</exception>
    public PdfSigner(X509Certificate2 certificate, AsymmetricAlgorithm? key = null)
    {
        ArgumentNullException.ThrowIfNull(certificate);
        Certificate = certificate;
        key ??= (AsymmetricAlgorithm?)certificate.GetRSAPrivateKey() ?? certificate.GetECDsaPrivateKey();
        Key = key is RSA or ECDsa
            ? key
            : throw new ArgumentException("The certificate has no RSA or ECDSA key to sign with.", nameof(certificate));
        Digest =
            Key is ECDsa { KeySize: > 384 } ? HashAlgorithmName.SHA512
            : Key is ECDsa { KeySize: > 256 } ? HashAlgorithmName.SHA384
            : HashAlgorithmName.SHA256;
    }

    /// <summary>The certificate.</summary>
    public X509Certificate2 Certificate { get; }

    /// <summary>The certificates between it and a root, which the file gets too.</summary>
    public IReadOnlyList<X509Certificate2> Chain { get; init; } = [];

    /// <summary>The digest that is signed: SHA-256, or more for longer ECDSA keys, unless set.</summary>
    /// <exception cref="ArgumentException">It is not SHA-256, SHA-384 or SHA-512.</exception>
    public HashAlgorithmName Digest
    {
        get;
        init
        {
            Cms.CmsAlgorithms.GetOid(value);
            field = value;
        }
    }

    /// <summary>Whether an RSA key signs with PSS padding: false unless set, because older programs do not know it.</summary>
    public bool UsesPss { get; init; }

    internal AsymmetricAlgorithm Key { get; }
}
