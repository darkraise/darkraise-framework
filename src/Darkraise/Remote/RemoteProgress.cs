using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote;

/// <summary>A step of a connect in progress: it has entered <paramref name="Phase"/>.</summary>
/// <remarks>
/// It may be reported from a thread that the connection needs, so an <see cref="IProgress{T}"/> that takes it must not block.
/// </remarks>
/// <param name="Phase">The phase the connect has entered.</param>
/// <param name="Endpoint">The host the phase is about, which on the way to the target may be a proxy or a jump host.</param>
[Experimental("DRREMOTE001")]
public readonly record struct RemoteProgress(RemotePhase Phase, RemoteEndpoint Endpoint);
