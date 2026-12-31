using Darkraise.Net.Http.Auth;

namespace Darkraise.Net.Http;

public sealed class RestRequest
{
    public HttpMethod Method { get; }
    public string Resource { get; }

    /// <summary>The headers of this request; the default dictionary compares their names without case.</summary>
    /// <remarks>
    /// A header that belongs to a body, such as <c>Content-Type</c> or <c>Content-Language</c>, goes to the body and replaces what
    /// the body has of that name; without a body it is left out. <c>Content-Length</c> is always left out, since the body gives
    /// it, and so is a <c>Content-Type</c> beside a <see cref="BodyContentType"/> that is a <c>multipart</c> one with a boundary,
    /// since only that one says where the parts end. A name that is no header name is dropped; a name or value with a line break
    /// or a NUL character makes the call throw <see cref="ArgumentException"/>, which names the header and not its value. When a redirect leads to another origin, only <c>Authorization</c>,
    /// <c>Proxy-Authorization</c>, <c>Cookie</c> and <c>Host</c> are dropped, and every other header set
    /// here travels on: a credential in one belongs into an <see cref="Authenticator"/>, whose headers are dropped too.
    /// </remarks>
    public Dictionary<string, string> Headers { get; init; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, string> QueryParameters { get; init; } = [];
    public byte[]? BodyBytes { get; init; }

    /// <summary>The <c>Content-Type</c> of <see cref="BodyBytes"/>; when null, the body is sent without one.</summary>
    public string? BodyContentType { get; init; }

    /// <summary>
    /// The credentials of this request, in place of <see cref="RestClientOptions.Authenticator"/>. They are used whatever host the
    /// request goes to, but do not follow a redirect to another origin.
    /// </summary>
    public IAuthenticator? Authenticator { get; init; }

    /// <summary>
    /// How long one attempt of this request may take, in place of <see cref="RestClientOptions.Timeout"/>, be it longer or
    /// shorter. <see cref="System.Threading.Timeout.InfiniteTimeSpan"/> sets no limit at all, on the headers, the body or a read
    /// of it. Any other value is above zero and at most <see cref="int.MaxValue"/> milliseconds, or the call throws
    /// <see cref="ArgumentOutOfRangeException"/>.
    /// </summary>
    public TimeSpan? Timeout { get; init; }

    /// <summary>
    /// Whether the client's retry policy may send this request again after an attempt that may have reached
    /// the server. Null decides by the method: GET, HEAD, OPTIONS, TRACE, PUT and DELETE are replayed, any
    /// other method is not. True and false override the method.
    /// </summary>
    /// <remarks>
    /// A request marked false is still replayed on an outcome that proves it did nothing: a 429 answer, a
    /// failed name lookup or a refused connection. It is not once a server has answered it with a 300, 301, 302 or 303, whatever
    /// the page behind that says. The rule is the retry policy's alone: the .NET handler
    /// may itself resend a request on a pooled connection that died before any response byte arrived.
    /// </remarks>
    public bool? SafeToRetry { get; init; }

    public RestRequest(HttpMethod method, string resource)
    {
        Method = method;
        Resource = resource;
    }
}
