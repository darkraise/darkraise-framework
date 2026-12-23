using Darkraise.Remote.Connections;

namespace Darkraise.Tests.Remote.Telnet;

// Leads to the stream it was given, whatever the target is, and keeps what it was asked for.
internal sealed class StreamRoute(Stream stream) : ConnectionRoute
{
    public ConnectionRequest? Request { get; private set; }

    public override Task<Stream> OpenAsync(ConnectionRequest request, CancellationToken cancellationToken = default)
    {
        Request = request;
        return Task.FromResult(stream);
    }
}
