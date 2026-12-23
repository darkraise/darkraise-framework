using System.Diagnostics.CodeAnalysis;
using Darkraise.Logging;

namespace Darkraise.Remote.Connections;

/// <summary>What a <see cref="ConnectionRoute"/> is asked for: a stream that leads to <paramref name="Target"/>.</summary>
/// <remarks>
/// A route that dials something else on the way, as the proxy routes do, asks the next route with
/// <c>request with { Target = proxy }</c>, which keeps everything else of the request.
/// </remarks>
/// <param name="Target">The host and port the stream leads to.</param>
/// <exception cref="ArgumentNullException"><paramref name="Target"/> is null.</exception>
[Experimental("DRREMOTE001")]
public sealed record ConnectionRequest(RemoteEndpoint Target)
{
    /// <summary>The host and port the stream leads to.</summary>
    /// <exception cref="ArgumentNullException">The value is null.</exception>
    public RemoteEndpoint Target
    {
        get;
        init
        {
            ArgumentNullException.ThrowIfNull(value, nameof(Target));
            field = value;
        }
    } = Target ?? throw new ArgumentNullException(nameof(Target));

    /// <summary>The caps on what a proxy on the way may send. The default is <see cref="RemoteLimits.Default"/>.</summary>
    /// <exception cref="ArgumentNullException">The value is null.</exception>
    public RemoteLimits Limits
    {
        get;
        init
        {
            ArgumentNullException.ThrowIfNull(value, nameof(Limits));
            field = value;
        }
    } = RemoteLimits.Default;

    /// <summary>The logger a route writes to, or null for none.</summary>
    /// <remarks>A connection may call it from a thread that it needs itself, so it must not block.</remarks>
    public ISimpleLogger? Logger { get; init; }

    /// <summary>What is told of each phase as a route enters it, or null.</summary>
    /// <remarks>A connection may call it from a thread that it needs itself, so it must not block.</remarks>
    public IProgress<RemoteProgress>? Progress { get; init; }

    // The clock of the pause between two attempts.
    internal TimeProvider Time { get; init; } = TimeProvider.System;

    // The clock of the whole connect, which stands while a route asks the application something. Whoever sets it passes
    // its Token to OpenAsync. Null when an application calls a route itself.
    internal RemoteDeadline? Deadline { get; init; }

    // Moves the connect on to its next phase: what a timeout names, and what the application is told.
    internal void Enter(RemotePhase phase, RemoteEndpoint endpoint)
    {
        if (Deadline is { } deadline)
        {
            deadline.Phase = phase;
        }

        RemoteDiagnostics.Report(Progress, phase, endpoint);
    }

    // What leaves a route whose token was cancelled: the timeout when it was the deadline that ran out, else a cancellation
    // that carries the token the route was given and not one of its own making.
    internal Exception Cancelled(OperationCanceledException cancelled, CancellationToken cancellationToken)
    {
        if (Deadline is { Token.IsCancellationRequested: true } deadline)
        {
            return deadline.Translate(cancelled);
        }

        return cancelled.CancellationToken == cancellationToken
            ? cancelled
            : new OperationCanceledException(cancelled.Message, cancelled, cancellationToken);
    }
}
