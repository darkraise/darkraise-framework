using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace Darkraise.Tests.Web.Networking;

// An authority of the test's own, for PageSites.Authorities.
internal sealed class TestAuthority : IDisposable
{
    public TestAuthority(bool isRsa = false)
    {
        using AsymmetricAlgorithm key = NewKey(isRsa);
        CertificateRequest request = RequestOf("Authority", key);
        Certificate = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-2), DateTimeOffset.UtcNow.AddDays(2));
    }

    // One that another authority has made.
    public TestAuthority(TestAuthority above, string name, byte serial, string list)
    {
        using AsymmetricAlgorithm key = NewKey(above.Certificate.GetRSAPublicKey() is not null);
        CertificateRequest request = RequestOf(name, key);
        request.CertificateExtensions.Add(CertificateRevocationListBuilder.BuildCrlDistributionPointExtension([list]));
        Certificate = above.Sign(request, key, serial);
    }

    public X509Certificate2 Certificate { get; }

    public X509Certificate2 Issue(string name, string? issuer = null, byte serial = 1, string? list = null)
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest($"CN={name}", key, HashAlgorithmName.SHA256);
        var names = new SubjectAlternativeNameBuilder();
        names.AddDnsName(name);
        request.CertificateExtensions.Add(names.Build());
        request.CertificateExtensions.Add(X509AuthorityKeyIdentifierExtension.CreateFromCertificate(Certificate, true, false));
        if (issuer is not null)
            request.CertificateExtensions.Add(new X509AuthorityInformationAccessExtension(null, [issuer]));
        if (list is not null)
            request.CertificateExtensions.Add(CertificateRevocationListBuilder.BuildCrlDistributionPointExtension([list]));
        return Sign(request, key, serial);
    }

    // The list of the certificates it has revoked. What it holds besides them is put in by hand, where a test needs that.
    public byte[] ListOf(params byte[] serials) => ListOf(DateTimeOffset.UtcNow.AddDays(1), serials);

    public byte[] ListOf(DateTimeOffset ends, params byte[] serials)
    {
        var list = new CertificateRevocationListBuilder();
        foreach (byte serial in serials)
            list.AddEntry([serial]);
        return list.Build(Certificate, 1, ends, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1, ends.AddDays(-10));
    }

    public void Dispose() => Certificate.Dispose();

    private static AsymmetricAlgorithm NewKey(bool isRsa) =>
        isRsa ? RSA.Create(2048) : ECDsa.Create(ECCurve.NamedCurves.nistP256);

    private static CertificateRequest RequestOf(string name, AsymmetricAlgorithm key)
    {
        CertificateRequest request = key is RSA rsa
            ? new($"CN={name}", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1)
            : new($"CN={name}", (ECDsa)key, HashAlgorithmName.SHA256);
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
        request.CertificateExtensions.Add(new X509SubjectKeyIdentifierExtension(request.PublicKey, false));
        return request;
    }

    private X509Certificate2 Sign(CertificateRequest request, AsymmetricAlgorithm key, byte serial)
    {
        using RSA? rsa = Certificate.GetRSAPrivateKey();
        using ECDsa? curve = Certificate.GetECDsaPrivateKey();
        X509SignatureGenerator signer = rsa is null
            ? X509SignatureGenerator.CreateForECDsa(curve!)
            : X509SignatureGenerator.CreateForRSA(rsa, RSASignaturePadding.Pkcs1);
        using X509Certificate2 issued = request.Create(
            Certificate.SubjectName,
            signer,
            DateTimeOffset.UtcNow.AddDays(-1),
            DateTimeOffset.UtcNow.AddDays(1),
            [serial]
        );
        using X509Certificate2 whole = key is RSA own ? issued.CopyWithPrivateKey(own) : issued.CopyWithPrivateKey((ECDsa)key);
        // As LoopbackServer does for its own one: the TLS of Windows takes no key that lives in memory alone.
        return X509CertificateLoader.LoadPkcs12(whole.Export(X509ContentType.Pfx), null);
    }
}
