using Darkraise.Remote.Connections;

namespace Darkraise.Tests.Remote.Connections;

// Hands on to another route, and keeps what it was asked for and the stream it opened.
internal sealed class RecordingRoute(Func<ConnectionRequest, CancellationToken, Task<Stream>> open) : ConnectionRoute
{
    public RecordingRoute()
        : this(Direct.OpenAsync) { }

    public ConnectionRequest? Request { get; private set; }

    public Stream? Opened { get; private set; }

    public override async Task<Stream> OpenAsync(ConnectionRequest request, CancellationToken cancellationToken = default)
    {
        Request = request;
        Opened = await open(request, cancellationToken);
        return Opened;
    }
}
