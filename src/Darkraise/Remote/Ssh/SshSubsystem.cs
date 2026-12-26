using System.Diagnostics.CodeAnalysis;
using Darkraise.Remote.Ssh.Channels;

namespace Darkraise.Remote.Ssh;

/// <summary>
/// A subsystem of the server, a program it knows by a name such as <c>sftp</c>, as
/// <see cref="SshConnection.OpenSubsystemAsync(string, CancellationToken)"/> starts it.
/// </summary>
[Experimental("DRREMOTE001")]
public sealed class SshSubsystem : IAsyncDisposable
{
    private readonly SshChannel _channel;

    internal SshSubsystem(SshChannel channel)
    {
        _channel = channel;
        Stream = new SshChannelStream(channel, SshStreamKind.Tunnel);
    }

    /// <summary>
    /// What is written here goes to the subsystem, and what it writes is read here. The stream is asynchronous only, and one read
    /// and any number of writes may be under way at the same time. Its failures are <see cref="RemoteException"/>s, which are
    /// <see cref="IOException"/>s. Text that the server sends beside the subsystem's own output is dropped. Disposing the stream
    /// closes the subsystem and is the only way to end this side of it: a protocol in which one side closes its half and reads on
    /// cannot be spoken through it.
    /// </summary>
    public Stream Stream { get; }

    /// <summary>
    /// Completes when the server has closed the subsystem, with the status or the signal it reported, or with neither when it
    /// reported none. When the subsystem is disposed first, it completes at once with what the server had reported by then, as a
    /// rule neither. It faults with the <see cref="RemoteException"/> that ended the connection when that came first. An
    /// application that does not wait for it need not look at it.
    /// </summary>
    public Task<TerminalExit> Completion => _channel.Completion;

    /// <summary>
    /// Closes the subsystem. It does not wait for the server and never throws, and later calls do nothing.
    /// <see cref="Completion"/> completes at once.
    /// </summary>
    /// <returns>A task that is complete.</returns>
    public ValueTask DisposeAsync() => _channel.DisposeAsync();
}
