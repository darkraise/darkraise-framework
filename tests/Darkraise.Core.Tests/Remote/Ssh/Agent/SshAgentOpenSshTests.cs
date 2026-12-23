using System.Diagnostics;
using Darkraise.Remote.Ssh.Agent;
using Darkraise.Remote.Ssh.Keys;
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

    [Fact(Timeout = 120_000)]
    public async Task Keys_that_ssh_add_gave_to_ssh_agent_are_listed_and_sign()
    {
        Assert.SkipWhen(
            OperatingSystem.IsWindows(),
            "On Windows ssh-agent is a system service, or listens on a socket that only Cygwin's programs can open."
        );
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
        // It listens before it prints where.
        string line = await agent.StandardOutput.ReadLineAsync(Token) ?? await agent.StandardError.ReadToEndAsync(Token);
        Assert.Contains("SSH_AUTH_SOCK=", line, StringComparison.Ordinal);

        await RunAsync(add, files);
        var connector = new SshAgentEnvironmentConnector(() => SocketPath, OperatingSystem.IsWindows());
        await using SshAgentClient client = await SshAgentClient.ConnectAsync(connector, cancellationToken: Token);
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

    private async Task RunAsync(LimitedProgram program, params string[] arguments)
    {
        LimitedProgramResult result = await program.RunAsync([], arguments, Home);
        Assert.True(result.ExitCode == 0, $"{Path.GetFileName(program.Path)}: {result.Text}");
    }
}
