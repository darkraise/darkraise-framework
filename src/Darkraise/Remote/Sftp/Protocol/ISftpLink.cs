using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote.Sftp.Protocol;

// What a session writes to: the channel of a subsystem, in tests a scripted server or the streams of a program. What the server
// sends goes to the sink that the link was opened with. Disposing closes it for both sides, and after that the sink may hear one
// more call, the one that the receive loop was about to make.
[Experimental("DRREMOTE001")]
internal interface ISftpLink : IAsyncDisposable
{
    // How the server's program ended, once the link has ended for whatever reason. It faults when the connection was lost.
    Task<TerminalExit> Completion { get; }

    // Overlapping calls are written in their order, and the memory is read until its own task is done. There is no token, for a
    // write that was cut short would leave half a message behind.
    ValueTask WriteAsync(ReadOnlyMemory<byte> data);
}
