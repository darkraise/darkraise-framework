using Darkraise.Remote.Ssh.Authentication;
using Darkraise.Remote.Ssh.Keys;
using Darkraise.Remote.Ssh.Transport;
using static Darkraise.Tests.Remote.Ssh.Authentication.LoginWire;

namespace Darkraise.Tests.Remote.Ssh.Authentication;

// The public key method (RFC 4252 section 7), with keys that the application has loaded.
public sealed class SshAuthenticatorKeyTests
{
    private const int Limit = 60_000;

    private static readonly Dictionary<string, SshPrivateKey> Keys = new()
    {
        ["ed25519"] = LoginKeys.Ed25519,
        ["p256"] = LoginKeys.P256,
        ["rsa"] = LoginKeys.Rsa,
    };

    [Theory(Timeout = Limit)]
    [InlineData("ed25519", "ssh-ed25519")]
    [InlineData("p256", "ecdsa-sha2-nistp256")]
    [InlineData("rsa", "rsa-sha2-512")]
    public async Task A_key_is_asked_about_and_then_signs_for_this_session(string name, string algorithm)
    {
        SshPrivateKey key = Keys[name];
        byte[] blob = key.PublicKey.Blob.ToArray();
        await using var login = new ScriptedLogin();

        string method = await login.RunAsync(
            [new SshPublicKeyAuthentication(key)],
            message =>
                message switch
                {
                    { Method: "publickey", IsFlagged: false } => [PublicKeyOk(message)],
                    { Method: "publickey" } => [Success],
                    _ => [Failure("publickey")],
                }
        );

        Assert.Equal("publickey", method);
        Assert.Equal(["none", $"query {name} {algorithm}", $"sign {name} {algorithm}"], login.Heard);
        byte[] start = [50, .. Field("user"), .. Field("ssh-connection"), .. Field("publickey")];
        byte[] query = [.. start, 0, .. Field(algorithm), .. Field(blob)];
        byte[] request = [.. start, 1, .. Field(algorithm), .. Field(blob)];
        Assert.Equal(query, login.Messages[2].Payload);
        Assert.Equal(request, login.Messages[3].SignedPart);
        byte[] signed = [.. Field(login.Link.SessionId.Span), .. request];
        Assert.True(SshSignatureAlgorithms.TryParse(algorithm, out SshSignatureAlgorithm kind));
        Assert.True(key.PublicKey.Verify(kind, signed, login.Messages[3].Signature));
    }

    // The policy, what the server announces in server-sig-algs (`-` for nothing), and the algorithms that an RSA key is offered
    // with while the server refuses each. `-` there is a key that is not tried. The server names no RSA algorithm for its host key;
    // what it shows with one is in LegacyLoginTests.
    [Theory(Timeout = Limit)]
    [InlineData("rsa-sha2-512,rsa-sha2-256", "-", "rsa-sha2-512,rsa-sha2-256")]
    [InlineData("rsa-sha2-256,rsa-sha2-512", "-", "rsa-sha2-512,rsa-sha2-256")]
    [InlineData("rsa-sha2-512,rsa-sha2-256", "ssh-ed25519,rsa-sha2-256,rsa-sha2-512", "rsa-sha2-512")]
    [InlineData("rsa-sha2-512,rsa-sha2-256", "ssh-ed25519,rsa-sha2-256", "rsa-sha2-256")]
    [InlineData("rsa-sha2-512,rsa-sha2-256", "ssh-ed25519,ecdsa-sha2-nistp256", "-")]
    [InlineData("rsa-sha2-512,rsa-sha2-256", "ssh-ed25519,ssh-rsa", "rsa-sha2-512")]
    [InlineData("rsa-sha2-512,rsa-sha2-256", "", "-")]
    [InlineData("rsa-sha2-256", "-", "rsa-sha2-256")]
    [InlineData("rsa-sha2-256", "rsa-sha2-512,rsa-sha2-256", "rsa-sha2-256")]
    [InlineData("rsa-sha2-512", "rsa-sha2-256", "-")]
    [InlineData("rsa-sha2-512,rsa-sha2-256,ssh-rsa", "-", "rsa-sha2-512,rsa-sha2-256,ssh-rsa")]
    [InlineData("ssh-rsa,rsa-sha2-256", "ssh-ed25519,ssh-rsa", "rsa-sha2-256,ssh-rsa")]
    [InlineData("rsa-sha2-512,rsa-sha2-256,ssh-rsa", "ssh-rsa,rsa-sha2-256", "rsa-sha2-256")]
    [InlineData("rsa-sha2-512,ssh-rsa", "ssh-rsa,rsa-sha2-256", "ssh-rsa")]
    [InlineData("ssh-rsa", "-", "ssh-rsa")]
    [InlineData("ssh-rsa", "rsa-sha2-256", "-")]
    [InlineData("ssh-ed25519", "-", "-")]
    public async Task An_rsa_key_is_offered_as_the_policy_and_the_server_allow(string policy, string announced, string offered)
    {
        await using var login = new ScriptedLogin(new SshAlgorithms { UserKeys = [.. policy.Split(',').Select(Parse)] });
        if (announced != "-")
        {
            login.Link.Extensions = new SshServerExtensions
            {
                SignatureAlgorithms = announced.Split(',', StringSplitOptions.RemoveEmptyEntries),
            };
        }

        SshAuthenticationException error = await Assert.ThrowsAsync<SshAuthenticationException>(() =>
            login.RunAsync([new SshPublicKeyAuthentication(LoginKeys.Rsa)], _ => [Failure("publickey")])
        );

        string[] algorithms = offered == "-" ? [] : offered.Split(',');
        Assert.Equal(["none", .. algorithms.Select(algorithm => $"query rsa {algorithm}")], login.Heard);
        SshAuthenticationAttempt attempt = Assert.Single(error.Attempts);
        Assert.Equal(offered == "-" ? SshAuthenticationOutcome.NotTried : SshAuthenticationOutcome.Refused, attempt.Outcome);
        Assert.Equal(LoginKeys.Rsa.PublicKey.Fingerprint, attempt.KeyFingerprint);
    }

    // OpenSSH 7.2 and 7.3 announce the two RSA algorithms alone, and take the other keys all the same.
    [Fact(Timeout = Limit)]
    public async Task A_key_with_one_algorithm_is_offered_whatever_the_server_announces()
    {
        await using var login = new ScriptedLogin();
        login.Link.Extensions = new SshServerExtensions { SignatureAlgorithms = ["rsa-sha2-256", "rsa-sha2-512"] };

        await Assert.ThrowsAsync<SshAuthenticationException>(() =>
            login.RunAsync(
                [new SshPublicKeyAuthentication(LoginKeys.Ed25519, LoginKeys.P256, LoginKeys.Rsa)],
                _ => [Failure("publickey")]
            )
        );

        Assert.Equal(
            ["none", "query ed25519 ssh-ed25519", "query p256 ecdsa-sha2-nistp256", "query rsa rsa-sha2-512"],
            login.Heard
        );
    }

    // The policy for login keys is a list of its own: the one for host keys does not touch it.
    [Fact(Timeout = Limit)]
    public async Task A_key_goes_by_the_list_for_login_keys()
    {
        var policy = new SshAlgorithms
        {
            HostKeys = [SshSignatureAlgorithm.Ed25519],
            UserKeys = [SshSignatureAlgorithm.EcdsaNistP256],
        };
        await using var login = new ScriptedLogin(policy);

        SshAuthenticationException error = await Assert.ThrowsAsync<SshAuthenticationException>(() =>
            login.RunAsync([new SshPublicKeyAuthentication(LoginKeys.Ed25519, LoginKeys.P256)], _ => [Failure("publickey")])
        );

        Assert.Equal(["none", "query p256 ecdsa-sha2-nistp256"], login.Heard);
        Assert.Equal(SshAuthenticationOutcome.NotTried, error.Attempts[0].Outcome);
        Assert.Equal(SshAuthenticationOutcome.Refused, error.Attempts[1].Outcome);
    }

    [Theory(Timeout = Limit)]
    [InlineData(1024, true, true)]
    [InlineData(1025, false, true)]
    [InlineData(2048, false, true)]
    [InlineData(2049, false, false)]
    public async Task An_rsa_key_below_the_least_size_is_not_offered(int least, bool offersSmall, bool offersOther)
    {
        await using var login = new ScriptedLogin(
            new SshAlgorithms { MinimumRsaKeySize = least, UserKeys = [SshSignatureAlgorithm.RsaSha512] }
        );

        await Assert.ThrowsAsync<SshAuthenticationException>(() =>
            login.RunAsync([new SshPublicKeyAuthentication(LoginKeys.SmallRsa, LoginKeys.Rsa)], _ => [Failure("publickey")])
        );

        List<string> expected = ["none"];
        if (offersSmall)
        {
            expected.Add("query rsa1024 rsa-sha2-512");
        }

        if (offersOther)
        {
            expected.Add("query rsa rsa-sha2-512");
        }

        Assert.Equal(expected, login.Heard);
    }

    // Some servers name the type of the key where the algorithm of the request belongs.
    [Fact(Timeout = Limit)]
    public async Task An_ok_goes_by_the_key_and_not_by_the_name_of_the_algorithm()
    {
        await using var login = new ScriptedLogin();

        await login.RunAsync(
            [new SshPublicKeyAuthentication(LoginKeys.Rsa)],
            message =>
                message switch
                {
                    { Method: "publickey", IsFlagged: false } =>
                    [
                        [60, .. Field("ssh-rsa"), .. Field(message.Blob)],
                    ],
                    { Method: "publickey" } => [Success],
                    _ => [Failure("publickey")],
                }
        );

        Assert.Equal(["none", "query rsa rsa-sha2-512", "sign rsa rsa-sha2-512"], login.Heard);
    }

    // The server has said that it takes the key this way, so another algorithm would cost a try and mend nothing.
    [Fact(Timeout = Limit)]
    public async Task A_refused_signature_is_the_end_of_the_key()
    {
        await using var login = new ScriptedLogin();

        string method = await login.RunAsync(
            [new SshPublicKeyAuthentication(LoginKeys.Rsa, LoginKeys.Ed25519)],
            message =>
                message switch
                {
                    { Method: "publickey", IsFlagged: false } => [PublicKeyOk(message)],
                    { Method: "publickey", Algorithm: "ssh-ed25519" or "rsa-sha2-256" } => [Success],
                    _ => [Failure("publickey")],
                }
        );

        Assert.Equal("publickey", method);
        Assert.Equal(
            ["none", "query rsa rsa-sha2-512", "sign rsa rsa-sha2-512", "query ed25519 ssh-ed25519", "sign ed25519 ssh-ed25519"],
            login.Heard
        );
    }

    // An application disposes its key when the connect has ended, and no login does it for the application.
    [Fact(Timeout = Limit)]
    public async Task A_key_stays_the_callers()
    {
        using SshPrivateKey key = LoginKeys.NewEd25519();
        await using var login = new ScriptedLogin();

        await login.RunAsync(
            [new SshPublicKeyAuthentication(key)],
            message =>
                message switch
                {
                    { Method: "publickey", IsFlagged: false } => [PublicKeyOk(message)],
                    { Method: "publickey" } => [Success],
                    _ => [Failure("publickey")],
                }
        );

        Assert.NotEmpty(key.Sign(SshSignatureAlgorithm.Ed25519, "still there"u8));
    }

    [Fact(Timeout = Limit)]
    public async Task A_key_that_was_disposed_ends_the_login_and_signs_nothing()
    {
        SshPrivateKey key = LoginKeys.NewEd25519();
        await using var login = new ScriptedLogin();
        Task<string> running = login.Start([new SshPublicKeyAuthentication(key, LoginKeys.P256)]);
        await login.GreetAsync("publickey");
        LoginMessage query = await login.ReceiveAsync();

        key.Dispose();
        login.Send(PublicKeyOk(query));

        await Assert.ThrowsAsync<ObjectDisposedException>(() => login.EndAsync(running));
        Assert.Equal(["none", "query file ssh-ed25519"], login.Heard);
    }

    private static SshSignatureAlgorithm Parse(string name)
    {
        Assert.True(SshSignatureAlgorithms.TryParse(name, out SshSignatureAlgorithm algorithm));
        return algorithm;
    }
}
