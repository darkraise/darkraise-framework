using Darkraise.Remote.Connections;

namespace Darkraise.Tests.Remote.Guards.Fixtures.Api.Ssh;

// The names of S11 under Ssh. The first three break it.
public sealed class Connection;

public interface IForward;

public sealed class SshJump : ConnectionRoute
{
    public override Task<Stream> OpenAsync(ConnectionRequest request, CancellationToken cancellationToken = default) =>
        Task.FromResult(Stream.Null);
}

public sealed class SshCommand;

public interface ISshForward;

public sealed class HostCertificate;
