namespace Darkraise.Net.Http.Auth;

public interface IAuthenticator
{
    ValueTask AuthenticateAsync(HttpRequestMessage request);
}
