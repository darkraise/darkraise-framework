using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote.Ssh.Forwarding;

/// <summary>One connection that goes through a forward, from the program that made it to its target.</summary>
/// <remarks>Its members may be read from any thread, and also when it has ended.</remarks>
[Experimental("DRREMOTE001")]
public sealed class SshForwardConnection
{
    // Null for one that a test has made.
    private readonly SshForward? _forward;
    private volatile SshForwardAddress? _target;
    private long _bytesSent;
    private long _bytesReceived;

    /// <summary>Makes one without a forward, for a test of a handler. Its counts are 0.</summary>
    /// <param name="originator">Where the connection came from, as <see cref="Originator"/> says it.</param>
    /// <param name="target">Where it leads, or null when that is not known.</param>
    /// <exception cref="ArgumentNullException"><paramref name="originator"/> is null.</exception>
    public SshForwardConnection(string originator, SshForwardAddress? target)
    {
        ArgumentNullException.ThrowIfNull(originator);
        _target = target;
        Originator = originator;
    }

    // What it counts, the forward counts too.
    internal SshForwardConnection(SshForward forward, string originator, SshForwardAddress? target)
        : this(originator, target) => _forward = forward;

    /// <summary>
    /// The address and port the connection came from, such as <c>127.0.0.1:51234</c>, or an empty text when that was a Unix
    /// socket. Where the forward listens on the server it is what the server says, with its control characters escaped.
    /// </summary>
    public string Originator { get; }

    /// <summary>
    /// Where the connection leads. Null while a program that connected to a dynamic forward has not named its target yet.
    /// </summary>
    public SshForwardAddress? Target
    {
        get => _target;
        internal set => _target = value;
    }

    /// <summary>The bytes that went to the server.</summary>
    public long BytesSent => Interlocked.Read(ref _bytesSent);

    /// <summary>The bytes that came from the server.</summary>
    public long BytesReceived => Interlocked.Read(ref _bytesReceived);

    internal void CountSent(int bytes)
    {
        Interlocked.Add(ref _bytesSent, bytes);
        _forward?.CountSent(bytes);
    }

    internal void CountReceived(int bytes)
    {
        Interlocked.Add(ref _bytesReceived, bytes);
        _forward?.CountReceived(bytes);
    }
}
