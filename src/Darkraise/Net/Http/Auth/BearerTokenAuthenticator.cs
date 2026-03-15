namespace Darkraise.Net.Http.Auth;

public sealed class BearerTokenAuthenticator(string token) : IAuthenticator
{
    public ValueTask AuthenticateAsync(HttpRequestMessage request)
    {
        request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);
        return ValueTask.CompletedTask;
    }
}
