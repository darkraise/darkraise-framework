using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote.Ssh.Authentication;

// What a login needs besides the link, from which it has the endpoint, the limits, the algorithms, the logger and the clock.
[Experimental("DRREMOTE001")]
internal sealed class SshAuthenticationOptions
{
    public required string UserName { get; init; }

    public required IReadOnlyList<SshAuthenticationMethod> Methods { get; init; }

    // For each round trip to the server, or Timeout.InfiniteTimeSpan for no limit.
    public required TimeSpan RoundTripTimeout { get; init; }

    // Shows a banner of the server, which is untrusted text.
    public Action<string>? Banner { get; init; }

    // Whether this system makes signatures with SHA-1, for RsaSha1Signatures. Null asks the system.
    public Func<bool>? SystemSignsSha1 { get; init; }

    // Runs the callbacks and whatever else takes its time beside the walk. The thread pool keeps a callback that blocks its
    // thread from holding the connect up. The fuzz target gives a scheduler that runs everything on the thread that asks.
    public TaskScheduler Scheduler { get; init; } = TaskScheduler.Default;
}
