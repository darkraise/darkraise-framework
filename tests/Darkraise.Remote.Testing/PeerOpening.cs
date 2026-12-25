using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote.Testing;

// A channel that the scripted server opens: what it is, what runs on it, and how it went.
[Experimental("DRREMOTE001")]
internal sealed class PeerOpening(string type, Func<PeerSession, Task> program)
{
    private readonly TaskCompletionSource<bool> _over = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public string Type => type;

    public Func<PeerSession, Task> Program => program;

    // What SshServerPeer.OpenAsync returns.
    public Task<bool> Over => _over.Task;

    // True: the program has returned and both sides have closed the channel. False: the client has refused it.
    public void End(bool wasOpened) => _over.TrySetResult(wasOpened);

    // The connection ended before it was one or the other.
    public void Fail()
    {
        if (_over.TrySetException(new IOException("The connection ended before the channel was closed.")))
        {
            // Nobody may be waiting for it.
            _ = _over.Task.Exception;
        }
    }
}
