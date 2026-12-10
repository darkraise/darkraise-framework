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

    /// <summary>
    /// Whether the client's retry policy may send this request again after an attempt that may have reached
    /// the server. Null decides by the method: GET, HEAD, OPTIONS, TRACE, PUT and DELETE are replayed, any
    /// other method is not. True and false override the method.
    /// </summary>
    /// <remarks>
    /// A request marked false is still replayed on an outcome that proves it did nothing: a 429 answer, a
    /// failed name lookup or a refused connection. The rule is the retry policy's alone: the .NET handler
    /// may itself resend a request on a pooled connection that died before any response byte arrived.
    /// </remarks>
    public bool? SafeToRetry { get; init; }

    public RestRequest(HttpMethod method, string resource)
    {
        Method = method;
        Resource = resource;
    }
}
