using System.Diagnostics;
using Darkraise.Remote.Ssh.Agent;
using Darkraise.Remote.Ssh.Authentication;
using Darkraise.Remote.Ssh.Keys;
using Darkraise.Remote.Ssh.Transport;
using Darkraise.Remote.Testing;
using Darkraise.Tests.Remote.Ssh.Authentication;
using static Darkraise.Tests.Remote.Ssh.Agent.RecordedAgent;

namespace Darkraise.Tests.Remote.Ssh.Agent;

// The client against the ssh-agent that is installed, with keys that ssh-keygen makes for the run and ssh-add hands over. The
// folder of the test is the home of all three, so none of them sees a file or the agent of the user who runs the tests.
public sealed class SshAgentOpenSshTests : IDisposable
{
    // The path of a socket has room for about a hundred bytes, so the names are short.
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("dr-agent-");

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private string SocketPath => Path.Combine(_folder.FullName, "s");

    private (string Name, string? Value)[] Home => [("HOME", _folder.FullName), ("SSH_AUTH_SOCK", SocketPath)];

    public void Dispose() => _folder.Delete(recursive: true);

    private SshAgentEnvironmentConnector Connector => new(() => SocketPath, OperatingSystem.IsWindows());

    // `ssh-add -h` is why the connection to the agent is bound: such a key is listed to anybody on this machine, and signs only
    // over a connection that has proved which host it is for. To another host it is not even shown.
    [Fact(Timeout = 120_000)]
    public async Task A_key_that_was_added_for_one_host_signs_for_that_host_alone()
    {
        SkipOnWindows();
        LimitedProgram agent = LimitedProgram.Require("ssh-agent");
        LimitedProgram add = LimitedProgram.Require("ssh-add");
        LimitedProgram keygen = LimitedProgram.Require("ssh-keygen");
        string file = Path.Combine(_folder.FullName, "key");
        string hosts = Path.Combine(_folder.FullName, "hosts");
        await RunAsync(keygen, "-q", "-t", "ed25519", "-N", "", "-f", file);
        await File.WriteAllTextAsync(hosts, $"peer.test {PeerKeys.Ed25519Host.PublicKey}\n", Token);

        await agent.RunBesideAsync(["-D", "-a", SocketPath], CheckAsync, Home);

        async Task CheckAsync(Process process)
        {
            await WaitUntilItListensAsync(process);
            await RunAsync(add, "-q", "-H", hosts, "-h", "peer.test", file);

            // The same login each time, but for what the agent was told of the host.
            foreach (bool namesTheHost in new[] { false, true })
            {
                SshAuthenticationAttempt good = await LogInAsync(PeerKeys.Ed25519Host, namesTheHost);
                Assert.Equal(SshAuthenticationOutcome.Accepted, good.Outcome);
            }

            SshAuthenticationAttempt unbound = await LogInAsync(host: null, namesTheHost: false);
            Assert.Equal(SshAuthenticationOutcome.NotSigned, unbound.Outcome);
            Assert.NotNull(unbound.KeyFingerprint);
            Assert.Equal("The SSH agent refused the request.", unbound.WhyNotTried);

            SshAuthenticationAttempt elsewhere = await LogInAsync(PeerKeys.OtherEd25519Host, namesTheHost: false);
            Assert.Equal(SshAuthenticationOutcome.NotTried, elsewhere.Outcome);
            Assert.Equal("The SSH agent holds no key that may be used.", elsewhere.WhyNotTried);

            // And it is there still for the host that it is for.
            Assert.Equal(SshAuthenticationOutcome.Accepted, (await LogInAsync(PeerKeys.Ed25519Host, true)).Outcome);
        }
    }

    [Fact(Timeout = 120_000)]
    public async Task Keys_that_ssh_add_gave_to_ssh_agent_are_listed_and_sign()
    {
        SkipOnWindows();
        LimitedProgram agent = LimitedProgram.Require("ssh-agent");
        LimitedProgram add = LimitedProgram.Require("ssh-add");
        LimitedProgram keygen = LimitedProgram.Require("ssh-keygen");
        (string Type, string Bits)[] kinds = [("ed25519", "256"), ("ecdsa", "256"), ("rsa", "2048")];
        string[] files = [.. kinds.Select(kind => Path.Combine(_folder.FullName, kind.Type))];
        foreach (((string type, string bits), string file) in kinds.Zip(files))
        {
            await RunAsync(keygen, "-q", "-t", type, "-b", bits, "-N", "", "-C", $"the {type} key", "-f", file);
        }

        // In the foreground, so that it is the child of this process.
        await agent.RunBesideAsync(["-D", "-a", SocketPath], process => CheckAsync(process, add, files), Home);
    }

    private async Task CheckAsync(Process agent, LimitedProgram add, string[] files)
    {
        await WaitUntilItListensAsync(agent);
        await RunAsync(add, files);
        await using SshAgentClient client = await SshAgentClient.ConnectAsync(Connector, cancellationToken: Token);
        IReadOnlyList<SshAgentIdentity> identities = await client.GetIdentitiesAsync(Token);

        string[] comments = ["the ed25519 key", "the ecdsa key", "the rsa key"];
        Assert.Equal(comments, identities.Select(identity => identity.Comment));
        var signed = new List<SshSignatureAlgorithm>();
        foreach (SshAgentIdentity identity in identities)
        {
            foreach (SshSignatureAlgorithm algorithm in identity.Key.SignatureAlgorithms)
            {
                byte[] signature = await client.SignAsync(identity, algorithm, DataToSign, Token);
                Assert.True(identity.Key.Verify(algorithm, DataToSign, signature), $"the signature of {algorithm}");
                signed.Add(algorithm);
            }
        }

        SshSignatureAlgorithm[] all =
        [
            SshSignatureAlgorithm.Ed25519,
            SshSignatureAlgorithm.EcdsaNistP256,
            SshSignatureAlgorithm.RsaSha512,
            SshSignatureAlgorithm.RsaSha256,
            SshSignatureAlgorithm.RsaSha1,
        ];
        Assert.Equal(all, signed);

        // An agent that has lost one key says no, and goes on with the others.
        await RunAsync(add, "-d", files[0]);
        SshAgentException refused = await Assert.ThrowsAsync<SshAgentException>(() =>
            client.SignAsync(identities[0], SshSignatureAlgorithm.Ed25519, DataToSign, Token)
        );
        Assert.Equal(SshAgentError.Refused, refused.Reason);
        Assert.Equal(2, (await client.GetIdentitiesAsync(Token)).Count);

        // And one that has ended is not there.
        await LimitedProgram.EndAsync(agent);
        SshAgentException gone = await Assert.ThrowsAsync<SshAgentException>(() => client.GetIdentitiesAsync(Token));
        Assert.Equal(SshAgentError.Unavailable, gone.Reason);
    }

    private static void SkipOnWindows() =>
        Assert.SkipWhen(
            OperatingSystem.IsWindows(),
            "On Windows ssh-agent is a system service, or listens on a socket that only Cygwin's programs can open."
        );

    // It listens before it prints where.
    private static async Task WaitUntilItListensAsync(Process agent)
    {
        string line = await agent.StandardOutput.ReadLineAsync(Token) ?? await agent.StandardError.ReadToEndAsync(Token);
        Assert.Contains("SSH_AUTH_SOCK=", line, StringComparison.Ordinal);
    }

    // The one attempt of a login with the agent at a server that takes every key which signs. The host has signed the session, as
    // in a key exchange. Null: there was none, and the connection to the agent is not bound.
    private async Task<SshAuthenticationAttempt> LogInAsync(SshPrivateKey? host, bool namesTheHost)
    {
        await using var login = new ScriptedLogin();
        if (host is not null)
        {
            login.Link.HostKeyBlob = host.PublicKey.Blob;
            login.Link.HostKeySignature = host.Sign(SshSignatureAlgorithm.Ed25519, login.Link.SessionId.Span);
        }

        login.Link.Extensions = new SshServerExtensions { HostBoundPublicKey = namesTheHost };
        IReadOnlyList<SshAuthenticationAttempt> attempts;
        try
        {
            await login.RunAsync([new SshAgentAuthentication(Connector)], Answer);
            attempts = login.Attempts!;
            LoginMessage request = login.Messages[^1];
            Assert.Equal(namesTheHost ? host!.PublicKey.Blob.ToArray() : [], request.HostKey);
            byte[] signed = [.. Field(login.Link.SessionId.Span), .. request.SignedPart];
            SshPublicKey key = SshPublicKey.FromBlob(request.Blob);
            Assert.True(key.Verify(SshSignatureAlgorithm.Ed25519, signed, request.Signature), "the signature does not hold");
        }
        catch (SshAuthenticationException error)
        {
            attempts = error.Attempts;
        }

        return Assert.Single(attempts);

        static byte[][] Answer(LoginMessage message) =>
            message.Method == "none" ? [LoginWire.Failure("publickey")]
            : message.IsFlagged ? [LoginWire.Success]
            : [LoginWire.PublicKeyOk(message)];
    }

    private async Task RunAsync(LimitedProgram program, params string[] arguments)
    {
        LimitedProgramResult result = await program.RunAsync([], arguments, Home);
        Assert.True(result.ExitCode == 0, $"{Path.GetFileName(program.Path)}: {result.Text}");
    }
}
