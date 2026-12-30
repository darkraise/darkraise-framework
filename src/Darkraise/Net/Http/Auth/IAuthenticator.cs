namespace Darkraise.Net.Http.Auth;

/// <summary>Puts credentials into a request before it is sent.</summary>
/// <remarks>
/// The client notes which headers an authenticator adds or changes, and takes them off again when a redirect leads to another
/// origin. The request's timeout and the caller's token bound the authenticator too: one that has not ended by then is left
/// behind, runs on by itself, and what becomes of it is not reported.
/// </remarks>
public interface IAuthenticator
{
    /// <summary>Puts the credentials into <paramref name="request"/>; called once for each attempt.</summary>
    ValueTask AuthenticateAsync(HttpRequestMessage request);
}
