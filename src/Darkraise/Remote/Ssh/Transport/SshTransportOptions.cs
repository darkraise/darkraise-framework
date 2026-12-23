using System.Diagnostics.CodeAnalysis;
using Darkraise.Logging;
using Darkraise.Remote.Ssh.Keys;

namespace Darkraise.Remote.Ssh.Transport;

// What a transport is told. Whoever makes it has checked the values: a time is above zero and one that a timer takes, or
// Timeout.InfiniteTimeSpan for none.
[Experimental("DRREMOTE001")]
internal sealed class SshTransportOptions
{
    // The host the connection leads to, by the name the user gave. Every failure carries it, and the verifier is asked about it.
    public required RemoteEndpoint Endpoint { get; init; }

    public required IHostKeyVerifier HostKeyVerifier { get; init; }

    public SshAlgorithms Algorithms { get; init; } = SshAlgorithms.Modern;

    public RemoteLimits Limits { get; init; } = RemoteLimits.Default;

    // The keys are replaced once either direction has carried so many bytes under them, or once they are so old.
    public long RekeyAfterBytes { get; init; } = 1024L * 1024 * 1024;

    public TimeSpan RekeyAfter { get; init; } = TimeSpan.FromHours(1);

    // How long a later key exchange may take, from the moment it is due.
    public TimeSpan RekeyTimeout { get; init; } = TimeSpan.FromSeconds(60);

    // How long a silent server is left alone before it is asked whether it is still there. Zero turns that off.
    public TimeSpan KeepAliveInterval { get; init; }

    public int KeepAliveMaxUnanswered { get; init; } = 3;

    // Both may be called from a loop of the connection, so neither may block.
    public ISimpleLogger? Logger { get; init; }

    public IProgress<RemoteProgress>? Progress { get; init; }

    public TimeProvider Time { get; init; } = TimeProvider.System;
}
