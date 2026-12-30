using System.Net;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Darkraise.Net.Http.Auth;
using Darkraise.Net.Http.Retry;

namespace Darkraise.Net.Http;

/// <summary>
/// Settings for a <see cref="RestClient"/>. Only <see cref="Authenticator"/>, <see cref="BaseUrl"/> and, for a
/// request body built by <c>WithJsonBody</c>, <see cref="JsonSerializerOptions"/> and <see cref="TypeInfoResolver"/>
/// are read on every request; every other setting, and those two for response bodies, is read when the client is
/// constructed. <see cref="Retry"/> is read then too, but the members of the <see cref="RetryOptions"/> instance it
/// names are read on every request.
/// </summary>
public sealed class RestClientOptions
{
    /// <summary>
    /// What every resource is appended to, unless it begins with <c>http://</c> or <c>https://</c> itself. It also says where
    /// <see cref="Authenticator"/> is used.
    /// </summary>
    public Uri? BaseUrl { get; set; }

    /// <summary>
    /// How long one attempt may take, for a request that sets no <see cref="RestRequest.Timeout"/> of its own; 30 seconds by
    /// default. <see cref="System.Threading.Timeout.InfiniteTimeSpan"/> sets no limit; any other value is above zero and at most
    /// <see cref="int.MaxValue"/> milliseconds, or the client's constructor throws <see cref="ArgumentOutOfRangeException"/>.
    /// </summary>
    /// <remarks>
    /// <c>ExecuteAsync</c> has it for the headers and the body together, <c>OpenResponseAsync</c> and <c>DownloadStreamAsync</c>
    /// for the headers and then for each read. It bounds one attempt, not the call: with <see cref="Retry"/> a call lasts up to
    /// <see cref="RetryOptions.MaxRetries"/> + 1 of them and the waits between them.
    /// </remarks>
    public TimeSpan Timeout { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Headers that every request gets, unless it sets one of the same name. A <c>User-Agent</c> here replaces
    /// <see cref="UserAgent"/>. A header that belongs to a body, such as <c>Content-Type</c>, is ignored here.
    /// </summary>
    /// <remarks>
    /// They go to every host the client is sent to, by an absolute resource or by a redirect; only <c>Authorization</c>,
    /// <c>Proxy-Authorization</c>, <c>Cookie</c> and <c>Host</c> are dropped on the way, as <see cref="FollowRedirects"/> says. So
    /// a key in a header of another name follows a redirect to another host, and belongs into
    /// <see cref="Authenticator"/>. A name or value with a line break or a NUL character makes the client's constructor throw
    /// <see cref="ArgumentException"/>.
    /// </remarks>
    public Dictionary<string, string> DefaultHeaders { get; set; } = [];

    /// <summary>The <c>User-Agent</c> of every request, unless <see cref="DefaultHeaders"/> or the request holds one.</summary>
    public string UserAgent { get; set; } = NetConstants.DefaultUserAgent;

    /// <summary>
    /// The credentials of every request that brings no <see cref="RestRequest.Authenticator"/> of its own. With a
    /// <see cref="BaseUrl"/> they go to its scheme, host and port alone, and from <c>http</c> to <c>https</c> on the same host when
    /// both have their default port: a request for another origin is sent without them. A request that needs them elsewhere names
    /// them in <see cref="RestRequest.Authenticator"/>. What the authenticator adds to a request's headers is also dropped when a
    /// redirect leads to another origin, as <see cref="FollowRedirects"/> says.
    /// </summary>
    public IAuthenticator? Authenticator { get; set; }

    /// <summary>When and how a request is sent again; null sends each request once.</summary>
    public RetryOptions? Retry { get; set; }
    public JsonSerializerOptions? JsonSerializerOptions { get; set; }

    /// <summary>
    /// Supplies JSON metadata for request bodies and responses, ahead of the options' own resolver. Where reflection is
    /// off (NativeAOT), a type it does not list throws <see cref="NotSupportedException"/> at the call.
    /// </summary>
    public IJsonTypeInfoResolver? TypeInfoResolver { get; set; }
    public IWebProxy? Proxy { get; set; }

    /// <summary>
    /// Whether the client goes where a 300, 301, 302, 303, 307 or 308 response sends it, and never from <c>https</c> to
    /// <c>http</c>; true by default. <c>Authorization</c> and <c>Proxy-Authorization</c> are dropped at every step, and at a step to
    /// another scheme, host or port also <c>Cookie</c>, <c>Host</c> and the headers that an authenticator added or changed. A step
    /// from <c>http</c> to <c>https</c> on the same host, with the default port on both sides, keeps these. All other headers travel
    /// on.
    /// </summary>
    public bool FollowRedirects { get; set; } = true;

    /// <summary>The most steps that are followed for one request; the response after them is returned, whatever it is.</summary>
    public int MaxRedirects { get; set; } = 10;

    /// <summary>
    /// Whether the client keeps the cookies that servers set; true by default. A cookie that a server sets in answer to one call
    /// goes with every later call of the client to that server. A client whose calls are made for several users sets this to
    /// false, or what one of them is given is sent for the next.
    /// </summary>
    public bool UseCookies { get; set; } = true;
    public bool AutoDecompress { get; set; } = true;

    /// <summary>
    /// The most bytes <c>ExecuteAsync</c> buffers for one response body, counted after decompression; 64 MiB
    /// by default, and between 1 and <see cref="int.MaxValue"/>. A larger body is refused: the response keeps
    /// its status and headers, has no content and carries the <see cref="HttpRequestException"/> as its error.
    /// <c>OpenResponseAsync</c> and <c>DownloadStreamAsync</c> are not capped.
    /// </summary>
    public long MaxResponseBytes { get; set; } = 67_108_864;

    /// <summary>
    /// How long a pooled connection is kept before it is closed when the request on it ends, so a long-lived
    /// client follows DNS changes; two minutes by default. <see cref="System.Threading.Timeout.InfiniteTimeSpan"/>
    /// keeps connections as long as the server allows.
    /// </summary>
    public TimeSpan PooledConnectionLifetime { get; set; } = NetConstants.DefaultPooledConnectionLifetime;
}
