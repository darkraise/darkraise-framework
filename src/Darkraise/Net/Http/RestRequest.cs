using Darkraise.Net.Http.Auth;

namespace Darkraise.Net.Http;

public sealed class RestRequest
{
    public HttpMethod Method { get; }
    public string Resource { get; }
    public Dictionary<string, string> Headers { get; init; } = [];
    public Dictionary<string, string> QueryParameters { get; init; } = [];
    public byte[]? BodyBytes { get; init; }
    public string? BodyContentType { get; init; }
    public IAuthenticator? Authenticator { get; init; }
    public TimeSpan? Timeout { get; init; }

    public RestRequest(HttpMethod method, string resource)
    {
        Method = method;
        Resource = resource;
    }
}
