using System.Diagnostics.CodeAnalysis;
using Darkraise.Remote.Ssh;

namespace Darkraise.Remote.Sftp.Protocol;

// The link of a session over SSH: a subsystem that was opened with the session as its sink, so that its stream only writes.
[Experimental("DRREMOTE001")]
internal sealed class SshSubsystemLink(SshSubsystem subsystem) : ISftpLink
{
    public Task<TerminalExit> Completion => subsystem.Completion;

    public ValueTask WriteAsync(ReadOnlyMemory<byte> data) => subsystem.Stream.WriteAsync(data);

    public ValueTask DisposeAsync() => subsystem.DisposeAsync();
}
