using Darkraise.Remote;
using Darkraise.Remote.Ssh.Transport;

namespace Darkraise.Tests.Remote.Ssh.Authentication;

// The layer behind the login. A link tells its end to the layer that was attached last, so whether the login has handed the
// link on is certain once the link has closed.
internal sealed class NextLayer : ISshPacketHandler
{
    private readonly Lock _gate = new();
    private readonly List<byte> _numbers = [];
    private bool _wasAttached;

    public bool WasAttached
    {
        get
        {
            lock (_gate)
            {
                return _wasAttached;
            }
        }
    }

    // The numbers of the messages that reached it.
    public IEnumerable<byte> Numbers
    {
        get
        {
            lock (_gate)
            {
                return [.. _numbers];
            }
        }
    }

    public bool OnPacket(ReadOnlySpan<byte> payload)
    {
        lock (_gate)
        {
            _numbers.Add(payload[0]);
        }

        return true;
    }

    public int TakePacket(Span<byte> destination) => 0;

    public void OnClosed(RemoteException? cause)
    {
        lock (_gate)
        {
            _wasAttached = true;
        }
    }
}
