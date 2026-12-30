namespace Darkraise.Net.Watching;

/// <summary>
/// The data that the echo requests of one watcher or tracer carry, for as long as the system takes it.
/// </summary>
internal sealed class ProbePayload(byte[] payload)
{
    // An unprivileged process on Linux pings through the system's own program, which .NET gives no payload of ours. Null
    // from the first refusal on.
    private volatile byte[]? _accepted = payload;

    /// <summary>
    /// Sends one probe. Where the system refuses the payload, the probe is sent once more without one.
    /// </summary>
    /// <param name="send">Sends one echo request with the given data, or with the system's own when it is null.</param>
    /// <exception cref="PlatformNotSupportedException">The system refuses a request without a payload too.</exception>
    public async Task<PingProbe> SendAsync(Func<byte[]?, Task<PingProbe>> send)
    {
        if (_accepted is { } data)
        {
            try
            {
                return await send(data).ConfigureAwait(false);
            }
            catch (PlatformNotSupportedException)
            {
                _accepted = null;
            }
        }

        return await send(null).ConfigureAwait(false);
    }
}
