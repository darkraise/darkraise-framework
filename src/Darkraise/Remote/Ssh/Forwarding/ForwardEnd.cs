using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote.Ssh.Forwarding;

// Why there will be no connection any more, for every start that waits for one and every start that comes after that. All of
// them throw the one exception. The task is made once, because a new one for each call would add to the stack trace of the
// exception each time.
[Experimental("DRREMOTE001")]
internal sealed class ForwardEnd
{
    public ForwardEnd(Exception cause)
    {
        Starts = Task.FromException(cause);

        // No start may ever come.
        _ = Starts.Exception;
        Failure =
            cause as RemoteException
            ?? new RemoteConnectionException(
                "There is no connection any more, and none is made again.",
                isTransient: false,
                endpoint: null,
                cause
            );
    }

    // Has failed with the cause.
    public Task Starts { get; }

    // The same for SshForward.Failure, which holds failures of the module only.
    public RemoteException Failure { get; }
}
