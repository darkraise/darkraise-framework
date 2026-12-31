using Darkraise.Logging;
using Darkraise.Remote;
using Darkraise.Remote.Ssh.Transport;

namespace Darkraise.Tests.Remote.Ssh.Authentication;

// A link without loops. The test calls the handler by itself, so nothing leaves and nothing arrives but when it says so.
internal sealed class ManualLink(TimeProvider time) : ISshPacketLink, IDisposable
{
    private readonly SemaphoreSlim _requests = new(0);
    private ISshPacketHandler? _handler;

    public ReadOnlyMemory<byte> SessionId { get; } = new byte[32];

    public RemoteEndpoint Endpoint { get; } = new("peer.test", 22);

    public RemoteLimits Limits => RemoteLimits.Default;

    public SshAlgorithms Algorithms => SshAlgorithms.Modern;

    public ISimpleLogger? Logger => null;

    public TimeProvider Time => time;

    public SshServerExtensions Extensions => SshServerExtensions.None;

    public int MaxPayloadLength => 32_777;

    public Task Closed => Task.CompletedTask;

    public ISshPacketHandler Handler => _handler ?? throw new InvalidOperationException("No handler is attached.");

    // What a handler finds as soon as it is attached.
    public Action<ISshPacketHandler>? Waiting { get; init; }

    public void Attach(ISshPacketHandler handler)
    {
        _handler = handler;
        Waiting?.Invoke(handler);
    }

    public void RequestSend() => _requests.Release();

    public void Abort(RemoteException cause) { }

    // Returns when the handler has asked to send.
    public Task WaitForRequestAsync(CancellationToken cancellationToken) => _requests.WaitAsync(cancellationToken);

    // The handler's next message, or null when it has none.
    public LoginMessage? Take()
    {
        byte[] buffer = new byte[MaxPayloadLength];
        int length = Handler.TakePacket(buffer);
        return length == 0 ? null : new LoginMessage(buffer[..length]);
    }

    public void Dispose() => _requests.Dispose();
}
