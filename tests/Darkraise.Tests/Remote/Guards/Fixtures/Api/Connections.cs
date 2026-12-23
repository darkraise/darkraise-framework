using Darkraise.Remote.Connections;

namespace Darkraise.Tests.Remote.Guards.Fixtures.Api.Connections;

// A namespace without a rule for its names, but for that of a route: none of these may be reported.
public sealed class Request;

public sealed class TunnelRoute : ConnectionRoute
{
    public override Task<Stream> OpenAsync(ConnectionRequest request, CancellationToken cancellationToken = default) =>
        Task.FromResult(Stream.Null);
}
