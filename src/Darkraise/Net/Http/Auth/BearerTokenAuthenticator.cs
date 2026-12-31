using Darkraise.Net.Http.Internal;

namespace Darkraise.Net.Http.Auth;

public sealed class BearerTokenAuthenticator(string token) : IAuthenticator
{
    public ValueTask AuthenticateAsync(HttpRequestMessage request)
    {
        // .NET refuses such a token too, with an exception that names no header.
        HeaderLines.ThrowIfBroken("Authorization", token, nameof(request));
        request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);
        return ValueTask.CompletedTask;
    }
}
