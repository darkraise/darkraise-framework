namespace Darkraise.Net.Http.Auth;

public sealed class BasicAuthenticator : IAuthenticator
{
    private readonly string _username;
    private readonly string _password;

    public BasicAuthenticator(string username, string password)
    {
        if (username.Contains(':'))
            throw new ArgumentException("Username must not contain ':'.", nameof(username));
        _username = username;
        _password = password;
    }

    public ValueTask AuthenticateAsync(HttpRequestMessage request)
    {
        var credentials = Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes($"{_username}:{_password}"));
        request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Basic", credentials);
        return ValueTask.CompletedTask;
    }
}
