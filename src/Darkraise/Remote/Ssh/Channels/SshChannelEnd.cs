using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote.Ssh.Channels;

// Why the connection ended, for every call that comes after that. All of them throw the one exception, and a new task made of
// it for each call would keep the stack trace of the call before and add its own frames: a program that goes on calling, and
// logs what it gets, would log more each time. These tasks are made once and keep the trace that the exception had then.
[Experimental("DRREMOTE001")]
internal sealed class SshChannelEnd
{
    public SshChannelEnd(RemoteException cause)
    {
        Cause = cause;
        Opens = Failed<SshChannel>(cause);
        Reads = Failed<int>(cause);
        Sends = Failed<bool>(cause);
        Completions = Failed<TerminalExit>(cause);
        GlobalRequests = Failed<ReadOnlyMemory<byte>?>(cause);
    }

    public RemoteException Cause { get; }

    public Task<SshChannel> Opens { get; }

    public Task<int> Reads { get; }

    // For the writes and for the requests of a channel.
    public Task<bool> Sends { get; }

    // For a channel that was still open, and for one that is made of an offer after the end.
    public Task<TerminalExit> Completions { get; }

    public Task<ReadOnlyMemory<byte>?> GlobalRequests { get; }

    private static Task<T> Failed<T>(RemoteException cause)
    {
        Task<T> task = Task.FromException<T>(cause);

        // No call may ever come.
        _ = task.Exception;
        return task;
    }
}
