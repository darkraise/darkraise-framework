namespace Darkraise.Net.Http.Middleware;

/// <summary>Sees every response of a client before the caller does.</summary>
/// <remarks>
/// The client waits until a middleware has ended, also when the request's timeout is over, so it has to end by itself.
/// </remarks>
public interface IResponseMiddleware
{
    /// <summary>Handles one response; called once for each attempt that was answered.</summary>
    ValueTask ProcessAsync(HttpResponseMessage response);
}
