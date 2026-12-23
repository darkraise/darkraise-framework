using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote.Connections;

// One answer of a proxy, read from its bytes as they come. Wanted counts only bytes that belong to the answer for certain,
// so a route that reads no more than that leaves its stream at the first byte behind the answer, which is the tunnel's.
[Experimental("DRREMOTE001")]
internal abstract class ProxyAnswer(RemoteEndpoint proxy, RemoteEndpoint target, RemoteLimits limits, int wanted) : IDisposable
{
    private int _length;

    // How many bytes to read next at most; 0 once the answer is complete.
    public int Wanted { get; private set; } = wanted;

    // The bytes the reader of the answer still looks at.
    protected WireBuffer Kept { get; } = new(64);

    // Takes the answer's bytes from the front of what was received and returns how many they were. It throws as soon as the
    // bytes show that the proxy refuses, does not speak the protocol, or sends more than MaxProxyResponseLength.
    public int Take(ReadOnlySpan<byte> received)
    {
        int taken = 0;
        while (Wanted > 0 && taken < received.Length)
        {
            ReadOnlySpan<byte> part = received.Slice(taken, Math.Min(Wanted, received.Length - taken));
            taken += part.Length;
            _length += part.Length;
            Wanted = Read(part);
            if (_length + Wanted > limits.MaxProxyResponseLength)
            {
                throw RemoteProtocolException.Exceeds(
                    nameof(RemoteLimits.MaxProxyResponseLength),
                    limits.MaxProxyResponseLength,
                    proxy
                );
            }
        }

        return taken;
    }

    public void Dispose()
    {
        Kept.Dispose();
        GC.SuppressFinalize(this);
    }

    // Looks at the next bytes, at most Wanted of them, and returns how many the answer still has for certain.
    protected abstract int Read(ReadOnlySpan<byte> part);

    // `reason` is the proxy's own words, escaped, or its code in words.
    protected RemoteConnectionException Refused(string reason) =>
        new($"The proxy {proxy} refused a tunnel to {target}: {reason}.", isTransient: false, proxy)
        {
            Phase = RemotePhase.ProxyHandshake,
        };

    protected RemoteProtocolException Malformed(string fault) => new($"The proxy {proxy} {fault}.", proxy);
}
