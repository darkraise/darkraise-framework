using Darkraise.Remote;
using Darkraise.Remote.Ssh.Agent;
using Darkraise.Remote.Ssh.Keys;
using Darkraise.Remote.Testing;
using static Darkraise.Tests.Remote.Ssh.Agent.RecordedAgent;

namespace Darkraise.Tests.Remote.Ssh.Agent;

// Certificates and security keys in an agent: what its list makes of them, and what it is asked to sign with. The certificate at
// index 3 of the recorded list is over the first of the recorded keys.
public sealed class SshAgentCertificateTests
{
    private const int Certificate = 3;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static SshPrivateKey Authority => PeerKeys.EcdsaP256Host;

    private static SshPublicKey LoginKey => PeerKeys.Ed25519User.PublicKey;

    // The agent finds the key by what it listed, so it is asked with the whole certificate. ssh-agent signed for the plain
    // key when it was recorded, and a certificate is signed for with the same key.
    [Fact]
    public async Task A_signature_is_asked_for_with_the_blob_that_the_agent_listed()
    {
        var stream = new AgentStream(request => request is [11] ? KeyList : [14, .. Field(Signature(Ed25519, 0))]);
        await using SshAgentClient client = await ConnectAsync(stream);
        SshAgentIdentity identity = (await client.GetIdentitiesAsync(Token))[Certificate];

        byte[] signature = await client.SignAsync(identity, SshSignatureAlgorithm.Ed25519, DataToSign, Token);

        byte[] requests = [.. Message([11]), .. Message(SignRequest(KeyBlob(Certificate), DataToSign, 0))];
        Assert.Equal(requests, stream.Written);
        Assert.True(identity.Key.Verify(SshSignatureAlgorithm.Ed25519, DataToSign, signature), "the signature does not hold");
    }

    // OpenSSH's agent looks at the flags for an RSA certificate as for an RSA key.
    [Theory]
    [InlineData(SshSignatureAlgorithm.RsaSha256, 2u)]
    [InlineData(SshSignatureAlgorithm.RsaSha512, 4u)]
    public async Task An_RSA_certificate_has_the_flags_of_its_key(SshSignatureAlgorithm algorithm, uint flags)
    {
        SshCertificate certificate = new CertificateBuilder(SshPublicKey.FromBlob(KeyBlob(Rsa)), Authority).Certificate();
        byte[] list = [12, .. Number(1), .. Field(certificate.Blob.Span), .. Field("rsa")];
        var stream = new AgentStream(request => request is [11] ? list : [14, .. Field(Signature(Rsa, flags))]);
        await using SshAgentClient client = await ConnectAsync(stream);
        SshAgentIdentity identity = Assert.Single(await client.GetIdentitiesAsync(Token));

        await client.SignAsync(identity, algorithm, DataToSign, Token);

        byte[] requests = [.. Message([11]), .. Message(SignRequest(certificate.Blob.ToArray(), DataToSign, flags))];
        Assert.Equal(requests, stream.Written);
    }

    // It cannot be used, and the application sees what its agent holds.
    [Fact]
    public async Task A_damaged_certificate_is_listed_as_a_key_that_cannot_be_used()
    {
        byte[] certificate = KeyBlob(Certificate);

        // The last byte belongs to the signature of the authority.
        byte[] damaged = [.. certificate[..^1], (byte)(certificate[^1] ^ 1)];
        byte[] list =
        [
            12,
            .. Number(2),
            .. Field(damaged),
            .. Field("damaged"),
            .. Field(certificate.AsSpan(..200)),
            .. Field("cut"),
        ];
        await using SshAgentClient client = await ConnectAsync(new AgentStream(_ => list));

        IReadOnlyList<SshAgentIdentity> identities = await client.GetIdentitiesAsync(Token);

        Assert.Equal(["damaged", "cut"], identities.Select(identity => identity.Comment));
        Assert.All(
            identities,
            identity =>
            {
                Assert.Null(identity.Certificate);
                Assert.False(identity.Key.IsSupported);
                Assert.Equal("ssh-ed25519-cert-v01@openssh.com", identity.Key.KeyType);
            }
        );
        Assert.Equal(damaged, identities[0].Blob.ToArray());
    }

    // DSA's went and others will come. Nothing here knows which key such a certificate is over.
    [Theory]
    [InlineData("ssh-dss-cert-v01@openssh.com")]
    [InlineData("ssh-mldsa44-ed25519-cert-v01@openssh.com")]
    public async Task A_certificate_of_a_type_that_is_not_known_here_is_listed_as_a_key_that_cannot_be_used(string type)
    {
        byte[] unknown = [.. Field(type), .. Field("whatever stands behind the type")];
        byte[] list =
        [
            12,
            .. Number(2),
            .. Field(unknown),
            .. Field("unknown"),
            .. Field(KeyBlob(Certificate)),
            .. Field("known"),
        ];
        await using SshAgentClient client = await ConnectAsync(new AgentStream(_ => list));

        IReadOnlyList<SshAgentIdentity> identities = await client.GetIdentitiesAsync(Token);

        Assert.Equal(["unknown", "known"], identities.Select(identity => identity.Comment));
        Assert.Null(identities[0].Certificate);
        Assert.False(identities[0].Key.IsSupported);
        Assert.Equal(type, identities[0].Key.KeyType);
        Assert.Equal(unknown, identities[0].Blob.ToArray());
        Assert.NotNull(identities[1].Certificate);
    }

    // The caps on a certificate hold for an agent's too.
    [Fact]
    public async Task A_certificate_over_a_limit_is_listed_as_a_key_that_cannot_be_used()
    {
        byte[] certificate = new CertificateBuilder(LoginKey, Authority) { Principals = ["one", "two", "three"] }.Blob();
        byte[] list = [12, .. Number(1), .. Field(certificate), .. Field("")];
        foreach (int most in (int[])[3, 2])
        {
            var limits = new RemoteLimits { MaxCertificateEntries = most };
            await using SshAgentClient client = await ConnectAsync(new AgentStream(_ => list), limits);

            SshAgentIdentity identity = Assert.Single(await client.GetIdentitiesAsync(Token));

            Assert.Equal(most == 3, identity.Certificate is not null);
            Assert.Equal(most == 3, identity.Key.IsSupported);
        }
    }

    // Nobody logs in with it, which is for the login to say. It is listed as what it is.
    [Fact]
    public async Task The_certificate_of_a_host_is_listed_with_its_role()
    {
        byte[] certificate = new CertificateBuilder(LoginKey, Authority) { Role = 2 }.Blob();
        byte[] list = [12, .. Number(1), .. Field(certificate), .. Field("a host")];
        await using SshAgentClient client = await ConnectAsync(new AgentStream(_ => list));

        SshAgentIdentity identity = Assert.Single(await client.GetIdentitiesAsync(Token));

        Assert.Equal(SshCertificateRole.Host, identity.Certificate?.Role);
        Assert.Equal(LoginKey, identity.Key);
        Assert.Equal(certificate, identity.Blob.ToArray());
    }

    // An agent that reaches the device through the interface of a browser signs with a name of its own. The signature goes to the
    // server as it is, so its name is looked at and no more.
    [Theory]
    [InlineData(SshSignatureAlgorithm.SecurityKeyEcdsaNistP256, "webauthn-sk-ecdsa-sha2-nistp256@openssh.com", true)]
    [InlineData(SshSignatureAlgorithm.SecurityKeyEcdsaNistP256, "sk-ecdsa-sha2-nistp256@openssh.com", true)]
    [InlineData(SshSignatureAlgorithm.SecurityKeyEcdsaNistP256, "ecdsa-sha2-nistp256", false)]
    [InlineData(SshSignatureAlgorithm.SecurityKeyEcdsaNistP256, "sk-ecdsa-sha2-nistp256-cert-v01@openssh.com", false)]
    [InlineData(SshSignatureAlgorithm.SecurityKeyEd25519, "sk-ssh-ed25519@openssh.com", true)]
    [InlineData(SshSignatureAlgorithm.SecurityKeyEd25519, "webauthn-sk-ecdsa-sha2-nistp256@openssh.com", false)]
    [InlineData(SshSignatureAlgorithm.SecurityKeyEd25519, "webauthn-sk-ssh-ed25519@openssh.com", false)]
    [InlineData(SshSignatureAlgorithm.EcdsaNistP256, "webauthn-sk-ecdsa-sha2-nistp256@openssh.com", false)]
    public async Task A_browsers_signature_is_taken_for_that_of_an_ECDSA_security_key_alone(
        SshSignatureAlgorithm algorithm,
        string name,
        bool isTaken
    )
    {
        byte[] signature = [.. Field(name), .. Field("whatever the device said"), 5, 0, 0, 0, 9];
        await using SshAgentClient client = await ConnectAsync(new AgentStream(_ => [14, .. Field(signature)]));
        var identity = new SshAgentIdentity(LoginKey, "");
        Task<byte[]> signing = client.SignAsync(identity, algorithm, DataToSign, Token);

        if (isTaken)
        {
            Assert.Equal(signature, await signing);
        }
        else
        {
            SshAgentException error = await Assert.ThrowsAsync<SshAgentException>(() => signing);
            Assert.Equal(SshAgentError.Malformed, error.Reason);
            Assert.Contains($"'{name}'", error.Message, StringComparison.Ordinal);
        }
    }

    // It holds what the browser says of the page, so it is longer than any other. The limit is that of every signature.
    [Theory]
    [InlineData(4_096, true)]
    [InlineData(4_097, false)]
    public async Task A_browsers_signature_has_a_limit_too(int length, bool isTaken)
    {
        byte[] name = Field("webauthn-sk-ecdsa-sha2-nistp256@openssh.com");
        byte[] signature = [.. name, .. new byte[length - name.Length]];
        await using SshAgentClient client = await ConnectAsync(new AgentStream(_ => [14, .. Field(signature)]));
        Task<byte[]> signing = client.SignAsync(
            new SshAgentIdentity(LoginKey, ""),
            SshSignatureAlgorithm.SecurityKeyEcdsaNistP256,
            DataToSign,
            Token
        );

        if (isTaken)
        {
            Assert.Equal(signature, await signing);
        }
        else
        {
            SshAgentException error = await Assert.ThrowsAsync<SshAgentException>(() => signing);
            Assert.Equal(SshAgentError.Malformed, error.Reason);
            Assert.Contains("too long", error.Message, StringComparison.Ordinal);
        }
    }

    // As a login takes over the connection that was bound for it.
    [Fact]
    public async Task A_client_over_an_open_connection_uses_it_and_closes_it()
    {
        var stream = new AgentStream(Answer);
        var limits = new RemoteLimits { MaxAgentIdentities = 3 };
        SshAgentClient client = SshAgentClient.Over(stream, limits);

        SshAgentException error = await Assert.ThrowsAsync<SshAgentException>(() => client.GetIdentitiesAsync(Token));

        Assert.Contains("MaxAgentIdentities is 3", error.Message, StringComparison.Ordinal);
        Assert.Equal(Message([11]), stream.Written);

        var other = new AgentStream(Answer);
        SshAgentClient unlimited = SshAgentClient.Over(other, RemoteLimits.Default);
        Assert.Equal(4, (await unlimited.GetIdentitiesAsync(Token)).Count);
        Assert.False(other.Closed.IsCompleted);
        await unlimited.DisposeAsync();
        Assert.True(other.Closed.IsCompleted);
        await client.DisposeAsync();
    }

    private static Task<SshAgentClient> ConnectAsync(AgentStream stream, RemoteLimits? limits = null) =>
        SshAgentClient.ConnectAsync(new StubConnector(stream), limits, Token);
}
