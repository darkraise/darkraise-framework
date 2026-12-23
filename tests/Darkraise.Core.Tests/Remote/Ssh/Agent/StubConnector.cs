using Darkraise.Remote.Ssh.Agent;

namespace Darkraise.Tests.Remote.Ssh.Agent;

// Reaches whatever a test gives it.
internal sealed class StubConnector(Func<CancellationToken, Task<Stream>> connect) : SshAgentConnector
{
    public StubConnector(Stream stream)
        : this(_ => Task.FromResult(stream)) { }

    public override Task<Stream> ConnectAsync(CancellationToken cancellationToken = default) => connect(cancellationToken);
}
