namespace Darkraise.Net.Http.Middleware;

/// <summary>Sees, and may change, every request of a client right after the authenticator and before it is sent.</summary>
/// <remarks>
/// The client waits until a middleware has ended, also when the request's timeout is over, so it has to end by itself. A header that a middleware adds is not known as a credential, so it
/// travels on when a redirect leads to another origin; what must not belongs into an
/// <see cref="Auth.IAuthenticator"/>.
/// </remarks>
public interface IRequestMiddleware
{
    /// <summary>Handles one request; called once for each attempt.</summary>
    ValueTask ProcessAsync(HttpRequestMessage request);
}
