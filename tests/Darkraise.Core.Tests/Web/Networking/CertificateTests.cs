using System.Net.Security;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Darkraise.Tests.Net;
using Darkraise.Web.Networking;

namespace Darkraise.Tests.Web.Networking;

[Trait("Category", "Webview")]
public sealed class CertificateTests
{
    private static readonly DateTimeOffset Start = new(2026, 3, 1, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task A_certificate_that_the_system_does_not_trust_ends_the_request()
    {
        await using var sites = new PageSites { TrustsServers = false };
        sites.Serve("wiki.example", _ => PageSites.Reply(200), tls: true);

        using NetworkResponse otherName = await sites.GetAsync("https://wiki.example/");
        using NetworkResponse untrusted = await sites.GetAsync("https://203.0.113.1/");

        Assert.Equal(
            (NetworkFailure.Certificate, "The certificate that wiki.example sent is for another name."),
            (otherName.Failure, otherName.Reason)
        );
        Assert.Equal(NetworkFailure.Certificate, untrusted.Failure);
        Assert.Empty(sites.Asked);
    }

    [Fact]
    public async Task A_server_that_speaks_no_TLS_gives_no_secure_connection()
    {
        await using var sites = new PageSites();
        sites.Serve("wiki.example", connection => connection.SendAsync("HTTP/1.1 400 Bad Request\r\n\r\n"));

        using NetworkResponse answer = await sites.GetAsync("https://wiki.example/");

        Assert.Equal(
            (NetworkFailure.NoEncryption, "No secure connection to wiki.example could be made."),
            (answer.Failure, answer.Reason)
        );
    }

    [Fact]
    public async Task A_certificate_of_a_trusted_authority_is_taken()
    {
        using var authority = new Authority();
        await using var sites = new PageSites { TrustsServers = false, Authorities = [authority.Certificate] };
        sites.Serve("wiki.example", _ => PageSites.Reply(200), tls: true, certificate: authority.Issue("wiki.example"));
        sites.Names["other.example"] = sites.Names["wiki.example"];

        using NetworkResponse answer = await sites.GetAsync("https://wiki.example/");
        using NetworkResponse again = await sites.GetAsync("https://WIKI.example/a");
        using NetworkResponse otherName = await sites.GetAsync("https://other.example/");

        Assert.Equal((200, 200), (answer.Status, again.Status));
        Assert.Equal("The certificate that other.example sent is for another name.", otherName.Reason);
    }

    [Fact]
    public async Task The_addresses_in_a_certificate_are_not_asked()
    {
        // The certificate names the place of its issuer, which anybody who has a server can write into one.
        await using var router = new LoopbackServer(connection => connection.ReadRequestHeadAsync());
        using var authority = new Authority();
        await using var sites = new PageSites { TrustsServers = false };
        sites.Serve(
            "wiki.example",
            _ => PageSites.Reply(200),
            tls: true,
            certificate: authority.Issue("wiki.example", $"{router.Url}router/reboot?now=1")
        );

        using NetworkResponse answer = await sites.GetAsync("https://wiki.example/a.png", PageSites.Page("http://evil.example/"));

        Assert.Equal(
            (
                NetworkFailure.Certificate,
                "The certificate of wiki.example was not issued by an authority that this computer trusts."
            ),
            (answer.Failure, answer.Reason)
        );
        Assert.Equal(0, router.Connections);
    }

    [Theory]
    [InlineData(
        -1,
        SslPolicyErrors.RemoteCertificateChainErrors,
        X509ChainStatusFlags.NotTimeValid,
        "The certificate of a.example is not valid before 2026-03-01."
    )]
    [InlineData(
        40,
        SslPolicyErrors.RemoteCertificateChainErrors,
        X509ChainStatusFlags.UntrustedRoot,
        "The certificate of a.example expired on 2026-03-31."
    )]
    [InlineData(
        2,
        SslPolicyErrors.RemoteCertificateNameMismatch,
        X509ChainStatusFlags.UntrustedRoot,
        "The certificate that a.example sent is for another name."
    )]
    [InlineData(
        2,
        SslPolicyErrors.RemoteCertificateChainErrors,
        X509ChainStatusFlags.PartialChain,
        "The certificate of a.example was not issued by an authority that this computer trusts."
    )]
    [InlineData(
        2,
        SslPolicyErrors.RemoteCertificateChainErrors,
        X509ChainStatusFlags.NotTimeValid,
        "A certificate of the authority behind a.example has expired."
    )]
    [InlineData(
        2,
        SslPolicyErrors.RemoteCertificateChainErrors,
        X509ChainStatusFlags.Revoked,
        "The certificate of a.example was revoked."
    )]
    [InlineData(
        2,
        SslPolicyErrors.RemoteCertificateChainErrors,
        X509ChainStatusFlags.NotSignatureValid,
        "The certificate of a.example is not valid."
    )]
    [InlineData(2, SslPolicyErrors.RemoteCertificateNotAvailable, X509ChainStatusFlags.NoError, "a.example sent no certificate.")]
    public void The_sentence_says_what_is_wrong(int day, SslPolicyErrors errors, X509ChainStatusFlags faults, string sentence)
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using X509Certificate2 certificate = new CertificateRequest(
            "CN=a.example",
            key,
            HashAlgorithmName.SHA256
        ).CreateSelfSigned(Start, Start.AddDays(30));

        Assert.Equal(sentence, CertificateFault.Of("a.example", certificate, errors, faults, Start.AddDays(day).LocalDateTime));
    }

    private sealed class Authority : IDisposable
    {
        private readonly ECDsa _key = ECDsa.Create(ECCurve.NamedCurves.nistP256);

        public Authority()
        {
            var request = new CertificateRequest("CN=Authority", _key, HashAlgorithmName.SHA256);
            request.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
            request.CertificateExtensions.Add(new X509SubjectKeyIdentifierExtension(request.PublicKey, false));
            Certificate = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-2), DateTimeOffset.UtcNow.AddDays(2));
        }

        public X509Certificate2 Certificate { get; }

        public X509Certificate2 Issue(string name, string? issuer = null)
        {
            using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            var request = new CertificateRequest($"CN={name}", key, HashAlgorithmName.SHA256);
            var names = new SubjectAlternativeNameBuilder();
            names.AddDnsName(name);
            request.CertificateExtensions.Add(names.Build());
            request.CertificateExtensions.Add(
                X509AuthorityKeyIdentifierExtension.CreateFromCertificate(Certificate, true, false)
            );
            if (issuer is not null)
                request.CertificateExtensions.Add(new X509AuthorityInformationAccessExtension(null, [issuer]));
            using X509Certificate2 issued = request.Create(
                Certificate,
                DateTimeOffset.UtcNow.AddDays(-1),
                DateTimeOffset.UtcNow.AddDays(1),
                [1]
            );
            using X509Certificate2 whole = issued.CopyWithPrivateKey(key);
            // As LoopbackServer does for its own one: the TLS of Windows takes no key that lives in memory alone.
            return X509CertificateLoader.LoadPkcs12(whole.Export(X509ContentType.Pfx), null);
        }

        public void Dispose()
        {
            _key.Dispose();
            Certificate.Dispose();
        }
    }
}
